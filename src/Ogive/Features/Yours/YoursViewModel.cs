using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Features.Yours;

/// <summary>What the sheet asks of the shell: the prefs, and putting a change on screen at once.</summary>
public interface IYoursHost
{
    Prefs Prefs { get; }
    double TextScale { get; }
    double EffectiveScale { get; }
    void SetTextScale(double value, bool say = false);
    CanvasLayout CanvasLayout { get; }
    void SetCanvasLayout(CanvasLayout layout);
    void UseLayout(ScreenLayout layout);
    void SavePrefs();
    KeyMap Keys { get; }
    void SetKeys(string id, IReadOnlyList<KeyChord>? keys);
    void ResetKeys();
    void ToggleFavourite(string table, string key);
    void Say(string text);
}

/// <summary>Make it yours. The text size, the canvas's result tiles and panels, saved layouts, the shortcut
/// keys and the favourite powders and bullets. Every change is kept at once and shows at once; nothing here changes a
/// load.</summary>
public sealed partial class YoursViewModel : ObservableObject
{
    IYoursHost? _host;
    bool _loading;

    [ObservableProperty] bool _isOpen;

    public ObservableCollection<OrderRow> Tiles { get; } = [];
    public ObservableCollection<OrderRow> Panels { get; } = [];
    public ObservableCollection<LayoutRow> Layouts { get; } = [];
    public ObservableCollection<KeyRow> KeyRows { get; } = [];
    /// <summary>The keys a sheet keeps for itself (range mode, Enter that adds a row), listed under the commands.</summary>
    public ObservableCollection<FixedKeyRow> FixedRows { get; } = [];
    public ObservableCollection<FavouriteRow> Powders { get; } = [];
    public ObservableCollection<FavouriteRow> Bullets { get; } = [];

    public void Open(IYoursHost host)
    {
        _host = host;
        Reload();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        StopCapture();
        KeyMessage = "";
        IsOpen = false;
    }

    public void Relocalize() => Reload();

    /// <summary>Reads everything again from the prefs (opened, a layout used, a favourite changed elsewhere).</summary>
    public void Reload()
    {
        if (_host == null) return;
        _loading = true;
        try
        {
            _scale = _host.TextScale;
            var layout = _host.CanvasLayout;
            Tiles.Clear();
            foreach (string id in layout.Tiles.Concat(ResultTiles.Offered.Except(layout.Tiles)))
                Tiles.Add(new OrderRow(this, id, ResultTiles.Label(id), true) { Shown = layout.Tiles.Contains(id) });
            Panels.Clear();
            foreach (string id in layout.Panels)
                Panels.Add(new OrderRow(this, id, CanvasPanels.Label(id), CanvasPanels.Hideable.Contains(id)) { Shown = layout.Shows(id) });
            InspectorShown = layout.Shows(CanvasPanels.Inspector);
            InspectorRight = layout.InspectorRight;
            Steps(Tiles);
            Steps(Panels);
            Layouts.Clear();
            foreach (var l in _host.Prefs.Layouts) Layouts.Add(new LayoutRow(this, l));
            ShowKeys();
            Powders.Clear();
            foreach (string key in _host.Prefs.FavPowders) Powders.Add(new FavouriteRow(this, "propellant", key));
            Bullets.Clear();
            foreach (string key in _host.Prefs.FavBullets) Bullets.Add(new FavouriteRow(this, "projectile", key));
        }
        finally { _loading = false; }
        OnPropertyChanged(string.Empty);
        Reloaded?.Invoke();
    }

    /// <summary>The lists were built again (the view keeps the keys in the sheet when their control went away).</summary>
    public event Action? Reloaded;

    // ── the text size ────────────────────────────────────────────────────────────────────────────────────────

    double _scale = 1;
    /// <summary>The slider: 1 (100 %) to 2 (200 %) in 5 % steps.</summary>
    public double Scale
    {
        get => _scale;
        set
        {
            value = TextScale.Clean(value);
            if (!SetProperty(ref _scale, value)) return;
            OnPropertyChanged(nameof(ScaleText));
            OnPropertyChanged(nameof(ScalePercent));
            if (!_loading) _host?.SetTextScale(value);
            ShowScale();
        }
    }

    public string ScaleText => TextScale.Percent(Scale);
    /// <summary>The slider in whole percents (100 to 200), so a screen reader says 105, as the
    /// screen shows 105 %, not 1.05.</summary>
    public double ScalePercent
    {
        get => Math.Round(Scale * 100);
        set => Scale = value / 100;
    }
    public double ScalePercentMin => TextScale.Min * 100;
    public double ScalePercentMax => TextScale.Max * 100;
    public double ScalePercentStep => TextScale.Step * 100;

    /// <summary>Said while the window is too small for the chosen size: the size it is drawn at instead.</summary>
    public string ScaleNote => _host is { } h && h.EffectiveScale < h.TextScale - 0.001
        ? Loc.F("Yours.ScaleHeld", Loc.F("Common.Percent", (h.EffectiveScale * 100).ToString("0", Loc.Culture))) : "";   // May be under 100 %
    public bool HasScaleNote => ScaleNote.Length > 0;

    /// <summary>The shell's size changed (keys, a layout) or the window's room did.</summary>
    public void ShowScale()
    {
        if (_host != null && Math.Abs(_host.TextScale - _scale) > 1e-9)
        {
            _loading = true;
            try { Scale = _host.TextScale; } finally { _loading = false; }
        }
        OnPropertyChanged(nameof(ScaleNote));
        OnPropertyChanged(nameof(HasScaleNote));
    }

    [RelayCommand] void Smaller() => Scale = TextScale.Next(Scale, -1);
    [RelayCommand] void Bigger() => Scale = TextScale.Next(Scale, 1);
    [RelayCommand] void ResetScale() => Scale = 1;

    // ── the canvas: tiles and panels ─────────────────────────────────────────────────────────────────────────

    [ObservableProperty] bool _inspectorShown = true;
    [ObservableProperty] bool _inspectorRight;
    partial void OnInspectorShownChanged(bool value) => ApplyCanvas();
    partial void OnInspectorRightChanged(bool value) => ApplyCanvas();

    internal void Move(OrderRow row, int by)
    {
        var list = Tiles.Contains(row) ? Tiles : Panels;
        int at = list.IndexOf(row), to = at + by;
        if (at < 0 || to < 0 || to >= list.Count) return;
        list.Move(at, to);
        Steps(list);
        ApplyCanvas();
        // Where it went, said; the view keeps the keys on the row's arrow
        _host?.Say(Loc.F("Yours.MovedTo", row.Label, (to + 1).ToString(Loc.Culture), list.Count.ToString(Loc.Culture)));
    }

    internal void Shown(OrderRow row)
    {
        if (_loading) return;
        // a canvas with no tile at all is the tiles panel hidden: the last tile stays
        if (Tiles.Contains(row) && !Tiles.Any(t => t.Shown))
        {
            _loading = true;
            try { row.Shown = true; } finally { _loading = false; }
            _host?.Say(Loc.T("Yours.OneTileStays"));
            return;
        }
        ApplyCanvas();
    }

    static void Steps(IList<OrderRow> list)
    {
        for (int i = 0; i < list.Count; i++) { list[i].CanUp = i > 0; list[i].CanDown = i < list.Count - 1; }
    }

    /// <summary>The canvas as the sheet now has it.</summary>
    public CanvasLayout Current()
    {
        var hidden = Panels.Where(p => p.CanHide && !p.Shown).Select(p => p.Id).ToList();
        if (!InspectorShown) hidden.Add(CanvasPanels.Inspector);
        return CanvasLayout.From(Tiles.Where(t => t.Shown).Select(t => t.Id), Panels.Select(p => p.Id), hidden, InspectorRight);
    }

    void ApplyCanvas()
    {
        if (_loading || _host == null) return;
        _host.SetCanvasLayout(Current());
        OnPropertyChanged(nameof(IsTodaysLook));
    }

    public bool IsTodaysLook => _host?.CanvasLayout.IsToday ?? true;

    [RelayCommand]
    void TodaysLook()
    {
        if (_host == null) return;
        _host.SetCanvasLayout(CanvasLayout.Today);
        Reload();
        _host.Say(Loc.T("Yours.TodaysLookBack"));
    }

    // ── layouts ──────────────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty] string _layoutName = "";
    [ObservableProperty] bool _keepTextSize;
    public bool HasLayouts => Layouts.Count > 0;
    public bool NoLayouts => Layouts.Count == 0;
    public string LayoutCount => Loc.F("Yours.LayoutCount", Layouts.Count.ToString(Loc.Culture), ScreenLayout.MaxLayouts.ToString(Loc.Culture));

    /// <summary>Keeps the canvas as it is now under the name typed (a layout of that name is replaced).</summary>
    [RelayCommand]
    public void SaveLayout()
    {
        if (_host == null) return;
        string name = (LayoutName ?? "").Trim();
        if (name.Length == 0) { _host.Say(Loc.T("Yours.LayoutNeedsName")); return; }
        if (name.Length > ScreenLayout.MaxName) name = name[..ScreenLayout.MaxName];
        var list = _host.Prefs.Layouts;
        int at = list.FindIndex(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (at < 0 && list.Count >= ScreenLayout.MaxLayouts) { _host.Say(Loc.F("Yours.LayoutsFull", ScreenLayout.MaxLayouts.ToString(Loc.Culture))); return; }
        var now = _host.CanvasLayout;   // the canvas as it is now, whatever changed it
        var layout = new ScreenLayout(name, [.. now.Tiles], [.. now.Panels], [.. now.Hidden], now.InspectorRight, KeepTextSize ? _host.TextScale : null);
        if (at >= 0) list[at] = layout; else list.Add(layout);
        _host.SavePrefs();
        LayoutName = "";
        Reload();
        _host.Say(Loc.F(at >= 0 ? "Yours.LayoutReplaced" : "Yours.LayoutSaved", name));
    }

    internal void Use(LayoutRow row)
    {
        _host?.UseLayout(row.Layout);
    }

    internal void Delete(LayoutRow row)
    {
        if (_host == null) return;
        _host.Prefs.Layouts.RemoveAll(l => l.Name == row.Layout.Name);
        _host.SavePrefs();
        Reload();
        _host.Say(Loc.F("Yours.LayoutDeleted", row.Layout.Name));
    }

    // ── the keys ─────────────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty] KeyRow? _capturing;
    [ObservableProperty] string _keyMessage = "";
    public bool HasKeyMessage => KeyMessage.Length > 0;
    partial void OnKeyMessageChanged(string value) => OnPropertyChanged(nameof(HasKeyMessage));
    public bool IsCapturing => Capturing != null;
    partial void OnCapturingChanged(KeyRow? value) => OnPropertyChanged(nameof(IsCapturing));
    public bool AnyKeyChanged => _host?.Prefs.KeyOverrides.Count > 0;

    static bool Mac => OperatingSystem.IsMacOS();

    /// <summary>A command's name inside a sentence: without the "…" a menu line ends in, so no sentence ends "….".</summary>
    static string Said(string label) => Loc.T(label).TrimEnd('…', '.', ' ');

    void ShowKeys()
    {
        if (_host == null) return;
        var map = _host.Keys;
        if (KeyRows.Count != KeyMap.Commands.Count)
        {
            KeyRows.Clear();
            foreach (var c in KeyMap.Commands) KeyRows.Add(new KeyRow(this, c));
        }
        foreach (var row in KeyRows) row.Show(map, Mac);
        FixedRows.Clear();
        foreach (var k in KeyMap.Fixed) FixedRows.Add(new FixedKeyRow(k, Mac));
        OnPropertyChanged(nameof(AnyKeyChanged));
    }

    internal void StartCapture(KeyRow row)
    {
        StopCapture();
        Capturing = row;
        row.IsCapturing = true;
        KeyMessage = Loc.F("Yours.PressKeys", Said(row.Command.Label), Mac ? "⌘" : "Ctrl");
    }

    void StopCapture()
    {
        if (Capturing is { } row) row.IsCapturing = false;
        Capturing = null;
    }

    /// <summary>A key pressed while a command waits for its new keys (MainWindow hands every key here first). Esc stops
    /// waiting, Backspace or Delete takes the command's keys away; a key needs the command key with it. True when the
    /// press was taken.</summary>
    public bool CaptureKey(Key key, bool command, bool shift, bool alt)
    {
        if (Capturing is not { } row || _host == null) return false;
        if (key == Key.Escape && !command) { StopCapture(); KeyMessage = ""; return true; }
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.None or Key.System) return true;
        if (key is Key.Back or Key.Delete && !command)
        {
            _host.SetKeys(row.Command.Id, []);
            StopCapture();
            ShowKeys();
            KeyMessage = Loc.F("Yours.KeyCleared", Said(row.Command.Label));
            return true;
        }
        if (key == Key.Tab) return false;   // Tab still moves on: waiting stops when the button loses the keys
        if (!command) { KeyMessage = Loc.F("Yours.NeedCommandKey", Mac ? "⌘" : "Ctrl"); return true; }
        var g = new KeyChord(key, shift, alt);
        if (KeyMap.Reserved(g)) { KeyMessage = Loc.F("Yours.KeyReserved", g.Text(Mac)); return true; }
        var owner = _host.Keys.Owner(g);
        _host.SetKeys(row.Command.Id, [g]);
        StopCapture();
        ShowKeys();
        KeyMessage = owner != null && owner.Id != row.Command.Id
            ? Loc.F("Yours.KeyMoved", g.Text(Mac), Said(owner.Label), Said(row.Command.Label))
            : Loc.F("Yours.KeySet", g.Text(Mac), Said(row.Command.Label));
        return true;
    }

    internal void CancelCapture(KeyRow row)
    {
        if (Capturing != row) return;
        StopCapture();
        KeyMessage = "";
    }

    internal void ResetKey(KeyRow row)
    {
        if (_host == null) return;
        StopCapture();
        _host.SetKeys(row.Command.Id, null);
        ShowKeys();
        KeyMessage = Loc.F("Yours.KeyBack", Said(row.Command.Label));
    }

    /// <summary>Asks the user (the shell's question: title, text, primary and secondary texts; "primary", "secondary" or
    /// "cancel"). Null: nothing is asked (tests that set no shell).</summary>
    public Func<string, string, string, string, Task<string>>? Ask { get; set; }

    /// <summary>All keys as usual. With keys changed, one question first, since a dozen moved keys
    /// go back on one click.</summary>
    [RelayCommand]
    async Task ResetAllKeys()
    {
        if (_host == null) return;
        StopCapture();
        if (Ask != null && AnyKeyChanged
            && await Ask(Loc.T("Yours.ResetAllAsk"), Loc.T("Yours.ResetAllAskText"), Loc.T("Yours.ResetAllKeys"), "") != "primary") return;
        if (_host == null || !IsOpen) return;
        _host.ResetKeys();
        ShowKeys();
        KeyMessage = Loc.T("Yours.KeysAllBack");
    }

    // ── favourites ───────────────────────────────────────────────────────────────────────────────────────────

    public bool NoPowders => Powders.Count == 0;
    public bool NoBullets => Bullets.Count == 0;

    internal void Remove(FavouriteRow row) => _host?.ToggleFavourite(row.Table, row.Key);
}

/// <summary>A tile or panel in the sheet's list: shown or not, and moved up or down.</summary>
public sealed partial class OrderRow(YoursViewModel owner, string id, string label, bool canHide) : ObservableObject
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    public bool CanHide { get; } = canHide;
    [ObservableProperty] bool _shown = true;
    [ObservableProperty] bool _canUp;
    [ObservableProperty] bool _canDown;
    partial void OnShownChanged(bool value) => owner.Shown(this);
    public string UpName => Loc.F("Yours.MoveUp", Label);
    public string DownName => Loc.F("Yours.MoveDown", Label);
    [RelayCommand] void Up() => owner.Move(this, -1);
    [RelayCommand] void Down() => owner.Move(this, 1);
}

/// <summary>A saved layout in the sheet.</summary>
public sealed partial class LayoutRow(YoursViewModel owner, ScreenLayout layout) : ObservableObject
{
    public ScreenLayout Layout { get; } = layout;
    public string Name => Layout.Name;
    public string Detail => Layout.TextScale is { } s ? Loc.F("Yours.LayoutTextSize", TextScale.Percent(s)) : Loc.T("Yours.LayoutNoTextSize");
    public string UseName => Loc.F("Yours.UseLayout", Name);
    public string DeleteName => Loc.F("Yours.DeleteLayout", Name);
    [RelayCommand] void Use() => owner.Use(this);
    [RelayCommand] void Delete() => owner.Delete(this);
}

/// <summary>A command in the shortcut editor: its keys, a button to give it others, and one to give it its own back.</summary>
public sealed partial class KeyRow(YoursViewModel owner, KeyCommand command) : ObservableObject
{
    public KeyCommand Command { get; } = command;
    public string Label => Loc.T(Command.Label);
    [ObservableProperty] string _keysText = "";
    [ObservableProperty] bool _isChanged;
    [ObservableProperty] bool _isCapturing;
    public string ChangeText => IsCapturing ? Loc.T("Yours.Waiting") : Loc.T("Yours.Change");
    partial void OnIsCapturingChanged(bool value) => OnPropertyChanged(nameof(ChangeText));
    /// <summary>Says the keys it has now, or that it has none.</summary>
    public string ChangeName => Loc.F("Yours.ChangeKeysNow", Loc.F("Yours.ChangeKeysOf", Label), SaidKeys);
    string SaidKeys { get; set; } = "";
    partial void OnKeysTextChanged(string value) => OnPropertyChanged(nameof(ChangeName));
    public string ResetName => Loc.F("Yours.ResetKeysOf", Label);

    internal void Show(KeyMap map, bool mac)
    {
        var keys = map.Keys(Command.Id);
        SaidKeys = keys.Count == 0 ? Loc.T("Yours.NoKeys") : string.Join(", ", keys.Select(g => g.Text(mac)));
        KeysText = keys.Count == 0 ? Loc.T("Yours.NoKeys") : string.Join("  ", keys.Select(g => g.Text(mac)));
        IsChanged = !map.IsDefault(Command.Id);
        OnPropertyChanged(nameof(Label));
    }

    [RelayCommand] void Change() { if (IsCapturing) owner.CancelCapture(this); else owner.StartCapture(this); }
    [RelayCommand] void Reset() => owner.ResetKey(this);
    internal void LostKeys() => owner.CancelCapture(this);
}

/// <summary>A key a sheet keeps for itself: what it does, in which sheet, and its keys (read only).</summary>
public sealed class FixedKeyRow(FixedKey key, bool mac)
{
    public FixedKey Key { get; } = key;
    public string Label { get; } = Loc.T(key.Label);
    public string Sheet { get; } = Loc.T(key.Sheet);
    public string KeysText { get; } = key.Keys(mac);
    public string Spoken => $"{Sheet}: {Label}, {KeysText}";
}

/// <summary>A favourite powder or bullet in the sheet, with its remove button.</summary>
public sealed partial class FavouriteRow(YoursViewModel owner, string table, string key) : ObservableObject
{
    public string Table { get; } = table;
    public string Key { get; } = key;
    public string Label => Favourites.Label(Key);
    public string RemoveName => Loc.F("Yours.RemoveFavourite", Label);
    [RelayCommand] void Remove() => owner.Remove(this);
}
