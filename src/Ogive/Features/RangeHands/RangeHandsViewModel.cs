using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.RangeHands;

public sealed partial class HandsTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>One of the voice's rates.</summary>
public sealed partial class HandsRate(int value, string key) : ObservableObject
{
    public int Value { get; } = value;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>An action on the Keys tab: its key, whether it is waiting for a key, and whether the test press reached it.</summary>
public sealed partial class HandsKeyRow(string action) : ObservableObject
{
    public string Action { get; } = action;
    public string Title => HandsActions.Title(Action);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _keyText = "";
    [ObservableProperty] bool _hasKey;
    [ObservableProperty] bool _capturing;
    [ObservableProperty] bool _tested;
    public string Spoken => $"{Title}, {KeyText}";
    public string SetKeyName => Loc.F("RangeHands.SetKeyFor", Title);
    public void Relocalize() { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Spoken)); OnPropertyChanged(nameof(SetKeyName)); }
}

/// <summary>A logged shot as the bench lists it.</summary>
public sealed record HandsShotRow(string N, string Speed, string Wait, string Barrel)
{
    public string Spoken => string.Join(", ", new[] { N, Speed, Wait, Barrel }.Where(s => s.Length > 0));
}

/// <summary>The Hands-free range sheet. Three tabs. Voice: Windows' own offline voice reads each
/// shot's speed and the string's SD and ES (GMP's numbers, <see cref="Spoken"/>); where no voice is there for the language
/// the option is off and says why. Keys: an action for each key of a USB number pad or a foot pedal, and a test press that
/// shows what a key would do. At the bench: shots logged by key or button with the wait since the shot before and an
/// optional barrel temperature beside each, a cool-down that counts down after a shot or a string and is said when it
/// runs out. Settings are in range-hands.json, the bench in range-waits.json (side files, <see cref="SideStore"/>). Range
/// mode is wired to the same pieces.</summary>
public sealed partial class RangeHandsViewModel : ObservableObject
{
    public const string VoiceTab = "voice", KeysTab = "keys", BenchTab = "bench";
    /// <summary>The speed the voice test reads (m/s).</summary>
    public const double TestSpeedMs = 853.6;

    SideBook<RangeHandsFile>? _hands;
    SideBook<RangeWaitsFile>? _waits;
    IVoice? _voice;
    UnitSet _units = UnitSet.Metric;
    readonly CoolDown _cool = new();
    string? _capture;
    bool _loading;
    int _at;
    string _newKey = "b1";

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Makes the voice the first time it is needed (tests and the Mac's screenshots give a fake one).</summary>
    public Func<IVoice> MakeVoice { get; set; } = Voices.System;
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public IReadOnlyList<HandsTab> Tabs { get; } =
        [new(VoiceTab, "RangeHands.Tab.Voice"), new(KeysTab, "RangeHands.Tab.Keys"), new(BenchTab, "RangeHands.Tab.Bench")];
    public IReadOnlyList<HandsRate> Rates { get; } =
        [new(RangeHandsStore.Slow, "RangeHands.Rate.Slow"), new(0, "RangeHands.Rate.Normal"), new(RangeHandsStore.Fast, "RangeHands.Rate.Fast")];
    public IReadOnlyList<HandsKeyRow> KeyRows { get; } = HandsActions.All.Select(a => new HandsKeyRow(a)).ToList();
    public ObservableCollection<HandsShotRow> Shots { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _tab = BenchTab;

    // the voice
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Speaking))] bool _voiceReady;
    [ObservableProperty] string _voiceState = "";
    [ObservableProperty] bool _sayShots = true;
    [ObservableProperty] bool _sayStats = true;
    [ObservableProperty] bool _sayCoolDone = true;
    bool _voiceOn;

    // the keys
    [ObservableProperty] bool _testing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTestLine))] string _testLine = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasKeysNote))] string _keysNote = "";
    [ObservableProperty] bool _keysNoteBad;

    // the bench
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty] bool _canLog;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VelocityBad))] string _velocityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BarrelBad))] string _barrelText = "";
    [ObservableProperty] string _stringTitle = "";
    [ObservableProperty] string _statsLine = "";
    [ObservableProperty] bool _hasShots;
    [ObservableProperty] bool _canPrev;
    [ObservableProperty] bool _canTakeBack;
    [ObservableProperty] string _coolText = "";
    [ObservableProperty] bool _coolRunning;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CoolShotBad))] string _coolShotText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CoolStringBad))] string _coolStringText = "";

    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasTestLine => TestLine.Length > 0;
    public bool HasKeysNote => KeysNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool IsVoiceTab => Tab == VoiceTab;
    public bool IsKeysTab => Tab == KeysTab;
    public bool IsBenchTab => Tab == BenchTab;
    public string SpeedUnit => Format.Label(SpeedDef);
    public string TemperatureUnit => Format.Label(TempDef);
    public bool VelocityBad => VelocityText.Trim().Length > 0 && ReadSpeed(VelocityText) == null;
    public bool BarrelBad => BarrelText.Trim().Length > 0 && ReadBarrel(BarrelText) == null;
    public bool CoolShotBad => CoolDown.Parse(CoolShotText, CoolDown.MaxShotS) == null;
    public bool CoolStringBad => CoolDown.Parse(CoolStringText, CoolDown.MaxStringS) == null;

    /// <summary>The voice speaks: turned on, and a voice is there for the language. Off and greyed out where none is.</summary>
    public bool Speaking
    {
        get => _voiceOn && VoiceReady;
        set
        {
            if (!VoiceReady || _loading || value == _voiceOn) { OnPropertyChanged(); return; }
            WriteHands(f => f.Voice = value);
        }
    }

    UnitDef SpeedDef => _units.Result(Quantity.Velocity);
    UnitDef TempDef => RangeDays.TemperatureUnit(_units);
    IVoice Voice => _voice ??= MakeVoice();
    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The settings as they are now (tests).</summary>
    public RangeHandsFile? Settings => _hands?.Data;
    /// <summary>The bench's file as it is now (tests).</summary>
    public RangeWaitsFile? Waits => _waits?.Data;
    /// <summary>The keys in use.</summary>
    public IReadOnlyList<HandsBinding> Bindings => _hands is { } h ? RangeHandsStore.Bindings(h.Data) : RangeKeys.Defaults;
    /// <summary>The cool-down's seconds left (0: none running).</summary>
    public int CoolLeftS => _cool.LeftS(Now());
    /// <summary>An action is waiting for its key.</summary>
    public bool Capturing => _capture != null;

    partial void OnTabChanged(string value)
    {
        foreach (var t in Tabs) t.On = t.Id == value;
        OnPropertyChanged(nameof(IsVoiceTab));
        OnPropertyChanged(nameof(IsKeysTab));
        OnPropertyChanged(nameof(IsBenchTab));
        EndCapture();
        Testing = false;
    }

    partial void OnSayShotsChanged(bool value) { if (!_loading) WriteHands(f => f.SayShots = value); }
    partial void OnSayStatsChanged(bool value) { if (!_loading) WriteHands(f => f.SayStats = value); }
    partial void OnSayCoolDoneChanged(bool value) { if (!_loading) WriteHands(f => f.SayCoolDone = value); }
    partial void OnTestingChanged(bool value)
    {
        foreach (var r in KeyRows) r.Tested = false;
        TestLine = value ? Loc.T("RangeHands.TestStart") : "";
        if (value) EndCapture();
    }

    public RangeHandsViewModel() => Tabs[2].On = true;

    [RelayCommand]
    public void ChooseTab(HandsTab tab) => Tab = tab.Id;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        EnsureBooks();
        CheckVoice();
        _at = int.MaxValue;   // the load's last string
        Reload();
        IsOpen = true;
    }

    void EnsureBooks()
    {
        if (_hands != null) return;
        var store = Store();
        _hands = RangeHandsStore.Open(store);
        _waits = RangeWaitsStore.Open(store);
        ReadOnly = _hands.ReadOnly || _waits.ReadOnly;
        var notices = new[] { _hands.Notice, _waits.Notice }.OfType<string>().ToList();
        FileNote = string.Join(" ", notices);
        foreach (var n in notices) SayProblem?.Invoke(n, null);
    }

    /// <summary>The settings' book range mode shares with this sheet (read the first time), so the two never hold
    /// different copies of range-hands.json.</summary>
    public SideBook<RangeHandsFile> HandsBook { get { EnsureBooks(); return _hands!; } }
    /// <summary>The bench's book range mode logs its waits in (range-waits.json).</summary>
    public SideBook<RangeWaitsFile> WaitsBook { get { EnsureBooks(); return _waits!; } }
    /// <summary>The one voice, shared with range mode (made the first time it is needed).</summary>
    public IVoice SharedVoice => Voice;

    [RelayCommand]
    public void Close()
    {
        // The cool-down typed is written on Close (Esc, a click outside, quit), as every sheet's Close does;
        // a length that does not read keeps the one saved
        if (IsOpen) CommitCool();
        EndCapture();
        Testing = false;
        _cool.Stop();
        _voice?.Stop();
        IsOpen = false;
    }

    /// <summary>Esc: stops waiting for a key, then the test press, then closes the sheet.</summary>
    public void Escape()
    {
        if (_capture != null) { EndCapture(); KeysNote = Loc.T("RangeHands.KeyCancelled"); KeysNoteBad = false; return; }
        if (Testing) { Testing = false; return; }
        Close();
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        foreach (var r in Rates) r.Relocalize();
        foreach (var r in KeyRows) r.Relocalize();
        if (Testing) TestLine = Loc.T("RangeHands.TestStart");
        KeysNote = "";
        if (IsOpen) { CheckVoice(); Reload(); }
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(SpeedUnit));
        OnPropertyChanged(nameof(TemperatureUnit));
        OnPropertyChanged(nameof(VelocityBad));
        OnPropertyChanged(nameof(BarrelBad));
    }

    // ── the voice ───────────────────────────────────────────────────────────────────────────────────────────

    string LanguageName => Loc.Languages.FirstOrDefault(l => l.Code == Loc.Language).Name ?? Loc.Language;

    void CheckVoice()
    {
        var c = Voice.Check(Loc.Culture);
        VoiceReady = c.Ok;
        VoiceState = c.Gap switch
        {
            VoiceGap.None => Loc.F("RangeHands.VoiceUses", c.Name, LanguageName),
            VoiceGap.NotWindows => Loc.T("RangeHands.VoiceNotWindows"),
            VoiceGap.NoEngine => Loc.T("RangeHands.VoiceNoEngine"),
            _ => Loc.F("RangeHands.VoiceNoLanguage", LanguageName),
        };
        OnPropertyChanged(nameof(Speaking));
    }

    int Rate => _hands?.Data.Rate ?? 0;

    void Speak(string? text)
    {
        if (Speaking && text is { Length: > 0 }) Voice.Speak(text, Loc.Culture, Rate);
    }

    [RelayCommand]
    public void ChooseRate(HandsRate rate) => WriteHands(f => f.Rate = rate.Value);

    /// <summary>Says a sample shot, so the voice and its rate can be heard (whether or not it is turned on).</summary>
    [RelayCommand]
    public void TestVoice()
    {
        if (!VoiceReady) return;
        Voice.Speak(Loc.T("RangeHands.SayTest") + ". " + Spoken.Shot(1, TestSpeedMs, _units), Loc.Culture, Rate);
    }

    // ── the keys ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The next key pressed is given to <paramref name="row"/>'s action (Esc stops waiting).</summary>
    [RelayCommand]
    public void SetKey(HandsKeyRow row)
    {
        if (ReadOnly) return;
        Testing = false;
        EndCapture();
        _capture = row.Action;
        row.Capturing = true;
        KeysNote = Loc.F("RangeHands.PressFor", row.Title);
        KeysNoteBad = false;
        OnPropertyChanged(nameof(Capturing));
    }

    [RelayCommand]
    public void ClearKey(HandsKeyRow row)
    {
        EndCapture();
        if (WriteHands(f => RangeHandsStore.SetBindings(f, RangeKeys.With(RangeHandsStore.Bindings(f), row.Action, null))))
            KeysNote = "";
    }

    [RelayCommand]
    public void ResetKeys()
    {
        EndCapture();
        if (WriteHands(f => { f.KeysSet = false; f.Keys = []; })) { KeysNote = Loc.T("RangeHands.KeysReset"); KeysNoteBad = false; }
    }

    [RelayCommand]
    public void ToggleTest() => Testing = !Testing;

    void EndCapture()
    {
        _capture = null;
        foreach (var r in KeyRows) r.Capturing = false;
        OnPropertyChanged(nameof(Capturing));
    }

    /// <summary>A key went down while the sheet is open (the view passes every key but Tab and Esc). Waiting for a key: the
    /// key is given to the action, or refused with the reason. Test press: shows what the key would do. At the bench: runs
    /// the key's action. True when the key was used.</summary>
    public bool Press(string key, HandsMods mods)
    {
        if (!IsOpen) return false;
        if (_capture is { } action)
        {
            var bindings = Bindings;
            var why = RangeKeys.Refusal(bindings, action, key, mods);
            if (why == KeyRefusal.None)
            {
                if (WriteHands(f => RangeHandsStore.SetBindings(f, RangeKeys.With(RangeHandsStore.Bindings(f), action, key, mods))))
                {
                    KeysNote = Loc.F("RangeHands.KeySet", RangeKeys.Show(key, RangeKeys.Held(mods)), HandsActions.Title(action));
                    KeysNoteBad = false;
                }
                EndCapture();
            }
            else
            {
                string other = why == KeyRefusal.Taken && RangeKeys.Resolve(bindings, key, RangeKeys.Held(mods)) is { } a ? HandsActions.Title(a) : "";
                KeysNote = Refused(why, RangeKeys.Show(key, mods), other);
                KeysNoteBad = true;
            }
            return true;
        }
        if (Testing)
        {
            var a = RangeKeys.Resolve(Bindings, key, mods);
            string shown = RangeKeys.Show(key, mods);
            TestLine = a == null ? Loc.F("RangeHands.TestNone", shown) : Loc.F("RangeHands.TestHit", shown, HandsActions.Title(a));
            if (a != null) foreach (var r in KeyRows) if (r.Action == a) r.Tested = true;
            return true;
        }
        if (IsBenchTab && RangeKeys.Resolve(Bindings, key, mods) is { } act)
        {
            Run(act);
            return true;
        }
        return false;
    }

    static string Refused(KeyRefusal why, string key, string other) => why switch
    {
        KeyRefusal.Taken => Loc.F("RangeHands.RefuseTaken", key, other),
        KeyRefusal.ModifierOnly => Loc.T("RangeHands.RefuseModifier"),
        KeyRefusal.Typing => Loc.F("RangeHands.RefuseTyping", key),
        KeyRefusal.Shortcut => Loc.F("RangeHands.RefuseShortcut", key),
        KeyRefusal.NumLock => Loc.T("RangeHands.RefuseNumLock"),
        _ => Loc.F("RangeHands.RefuseReserved", key),
    };

    /// <summary>Runs an action at the bench, as its key would.</summary>
    public void Run(string action)
    {
        switch (action)
        {
            case HandsActions.Enter: LogShot(); break;
            case HandsActions.Undo: TakeBack(); break;
            case HandsActions.Next: NextString(); break;
            case HandsActions.Prev: PrevString(); break;
            case HandsActions.Save: Say?.Invoke(Loc.T("RangeHands.SaveNote")); break;
            case HandsActions.Cool: StartCool(); break;
            case HandsActions.Say: SayStatsNow(); break;
        }
    }

    // ── the bench ───────────────────────────────────────────────────────────────────────────────────────────

    double? ReadSpeed(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && SpeedDef.ToBase(v) is var ms && RangeWaitsStore.VelocityOk(ms) ? ms : null;
    double? ReadBarrel(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && TempDef.ToBase(v) is var c && RangeWaitsStore.BarrelOk(c) ? c : null;

    List<WaitString> Strings() => _waits != null && Link is { } link && RangeWaitsStore.LoadOf(_waits.Data, link) is { } l ? l.Strings : [];

    (string Key, string Title, WaitString? String) Current()
    {
        var all = Strings();
        if (_at < all.Count) return (all[_at].Key, all[_at].Title, all[_at]);
        return (_newKey, Loc.F("RangeHands.StringN", all.Count + 1), null);
    }

    /// <summary>Logs a shot in the string shown: the typed speed (may be empty: the chronograph keeps it) and barrel
    /// temperature with it, the wait since the load's shot before; then a cool-down starts and the voice speaks.</summary>
    [RelayCommand]
    public void LogShot()
    {
        if (ReadOnly || _waits == null) return;
        if (Link is not { } link) { Say?.Invoke(LoadNote); return; }
        double? speed = null, barrel = null;
        if (VelocityText.Trim().Length > 0 && (speed = ReadSpeed(VelocityText)) == null)
        {
            Say?.Invoke(Loc.F("RangeHands.BadSpeed", VelocityText.Trim()));
            return;
        }
        if (BarrelText.Trim().Length > 0 && (barrel = ReadBarrel(BarrelText)) == null)
        {
            Say?.Invoke(Loc.F("RangeHands.BadBarrel", BarrelText.Trim()));
            return;
        }
        var (key, title, _) = Current();
        var now = Now();
        WaitShot? shot = null;
        if (!WriteWaits(f => shot = RangeWaitsStore.Log(f, link, key, title, now, barrel, speed))) return;
        if (shot == null) { Say?.Invoke(Loc.F("RangeHands.Full", RangeWaitsStore.MaxShots)); Reload(); return; }
        (VelocityText, BarrelText) = ("", "");
        if (_hands?.Data.CoolShotS is int s && s > 0) _cool.Start(now, s); else _cool.Stop();
        _at = Strings().FindIndex(x => x.Key == key);
        Reload();
        var speeds = (Current().String?.Shots ?? []).Select(x => x.VelocityMs).OfType<double>().ToList();
        Speak(Spoken.AfterShot(speeds, shot.N, shot.VelocityMs, SayShots, SayStats, _units));
    }

    /// <summary>Takes back the last shot of the string shown.</summary>
    [RelayCommand]
    public void TakeBack()
    {
        if (ReadOnly || Link is not { } link || Current() is not { String.Shots.Count: > 0 } cur) return;
        if (WriteWaits(f => RangeWaitsStore.TakeBack(f, link, cur.Key))) Say?.Invoke(Loc.F("RangeHands.TookBack", cur.String!.Shots.Count + 1));
        Reload();
    }

    /// <summary>The next string (a new one after the last that has shots); its cool-down starts.</summary>
    [RelayCommand]
    public void NextString()
    {
        var all = Strings();
        if (_at >= all.Count) { Say?.Invoke(Loc.T("RangeHands.EmptyString")); return; }
        _at++;
        if (_at >= all.Count) _newKey = NewKey(all);
        if (_hands?.Data.CoolStringS is int s && s > 0) _cool.Start(Now(), s);
        Reload();
    }

    [RelayCommand]
    public void PrevString()
    {
        if (_at <= 0) return;
        _at = Math.Min(_at, Strings().Count) - 1;
        Reload();
    }

    static string NewKey(List<WaitString> all)
    {
        int n = all.Count + 1;
        while (all.Any(s => s.Key == "b" + n)) n++;
        return "b" + n;
    }

    /// <summary>Starts (or starts again) the cool-down between shots.</summary>
    [RelayCommand]
    public void StartCool()
    {
        int s = _hands?.Data.CoolShotS ?? 0;
        if (s <= 0) { Say?.Invoke(Loc.T("RangeHands.NoCoolSet")); return; }
        _cool.Start(Now(), s);
        Tick();
    }

    [RelayCommand]
    public void StopCool()
    {
        _cool.Stop();
        Tick();
    }

    /// <summary>Says the string's SD and ES again.</summary>
    [RelayCommand]
    public void SayStatsNow()
    {
        var speeds = (Current().String?.Shots ?? []).Select(x => x.VelocityMs).OfType<double>().ToList();
        string text = Spoken.StatsLine(Spoken.Stats(speeds), _units) ?? Loc.T("RangeHands.NoStats");
        if (Speaking) Speak(text); else Say?.Invoke(text);
    }

    /// <summary>The view's clock (about four times a second while the sheet is open): the countdown, and the voice once it
    /// has run out.</summary>
    public void Tick()
    {
        var now = Now();
        if (_cool.Tick(now))
        {
            CoolRunning = false;
            CoolText = Loc.T("RangeHands.CoolDone");
            if (SayCoolDone) Speak(Loc.T("RangeHands.SayReady"));
            return;
        }
        CoolRunning = _cool.Running;
        if (_cool.Running) CoolText = Loc.F("RangeHands.CoolLeft", CoolDown.Show(_cool.LeftS(now)));
        else if (CoolText != Loc.T("RangeHands.CoolDone")) CoolText = Loc.T("RangeHands.CoolIdle");
    }

    /// <summary>Writes the cool-down lengths typed (as a box is left); a length that does not read stays marked.</summary>
    public bool CommitCool()
    {
        if (ReadOnly || _hands == null) return true;
        var shot = CoolDown.Parse(CoolShotText, CoolDown.MaxShotS);
        var str = CoolDown.Parse(CoolStringText, CoolDown.MaxStringS);
        if (shot is { } a && str is { } b && (a != _hands.Data.CoolShotS || b != _hands.Data.CoolStringS))
            WriteHands(f => (f.CoolShotS, f.CoolStringS) = (a, b));
        return shot != null && str != null;
    }

    // ── files ───────────────────────────────────────────────────────────────────────────────────────────────

    bool WriteHands(Action<RangeHandsFile> edit) => Write(_hands, edit);
    bool WriteWaits(Action<RangeWaitsFile> edit) => Write(_waits, edit);

    bool Write<T>(SideBook<T>? book, Action<T> edit) where T : SideDoc, new()
    {
        if (book == null || ReadOnly) return false;
        bool done = book.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("RangeHands.NotWritten"), problem);
        if (book.Notice is { } n && !FileNote.Contains(n, StringComparison.Ordinal))
        {
            FileNote = FileNote.Length > 0 ? FileNote + " " + n : n;
            SayProblem?.Invoke(n, null);
        }
        Reload();
        return done;
    }

    string ShowSpeed(double ms) => Format.In(ms, SpeedDef, 1);

    void Reload()
    {
        if (_hands == null || _waits == null) return;
        _loading = true;
        try
        {
            var h = _hands.Data;
            _voiceOn = h.Voice;
            OnPropertyChanged(nameof(Speaking));
            (SayShots, SayStats, SayCoolDone) = (h.SayShots, h.SayStats, h.SayCoolDone);
            foreach (var r in Rates) r.On = r.Value == h.Rate;
            var bindings = RangeHandsStore.Bindings(h);
            foreach (var row in KeyRows)
            {
                var b = bindings.FirstOrDefault(x => x.Action == row.Action);
                row.HasKey = b != null;
                row.KeyText = b != null ? RangeKeys.Show(b.Key, b.Mods) : Loc.T("RangeHands.NoKey");
            }
            if (CoolDown.Parse(CoolShotText, CoolDown.MaxShotS) is not { } typedShot || typedShot != h.CoolShotS) CoolShotText = h.CoolShotS > 0 ? CoolDown.Show(h.CoolShotS) : "";
            if (CoolDown.Parse(CoolStringText, CoolDown.MaxStringS) is not { } typedStr || typedStr != h.CoolStringS) CoolStringText = h.CoolStringS > 0 ? CoolDown.Show(h.CoolStringS) : "";

            var s = CurrentLoad();
            var link = Link;
            LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("RangeHands.Unsaved");
            LoadNote = s == null ? Loc.T("RangeHands.NoLoad") : link == null ? Loc.T("RangeHands.NotSaved") : "";
            CanLog = link != null && CanEdit;
            var all = Strings();
            if (_at > all.Count) _at = Math.Max(0, all.Count - 1);
            if (_at >= all.Count) _newKey = NewKey(all);
            var (_, title, cur) = Current();
            StringTitle = Loc.F("RangeHands.StringOf", title.Length > 0 ? title : Loc.F("RangeHands.StringN", _at + 1), _at + 1, Math.Max(all.Count, _at + 1));
            CanPrev = _at > 0;
            Shots.Clear();
            foreach (var x in cur?.Shots ?? [])
                Shots.Add(new HandsShotRow(Loc.F("RangeHands.ShotN", x.N),
                    x.VelocityMs is { } v ? ShowSpeed(v) + " " + SpeedUnit : "",
                    x.WaitS is { } w ? Loc.F("RangeHands.WaitAfter", CoolDown.Show((int)w)) : "",
                    x.BarrelC is { } c ? Loc.F("RangeHands.BarrelShown", Format.In(c, TempDef, 1), TemperatureUnit) : ""));
            HasShots = Shots.Count > 0;
            CanTakeBack = HasShots && CanEdit;
            var speeds = (cur?.Shots ?? []).Select(x => x.VelocityMs).OfType<double>().ToList();
            var st = Spoken.Stats(speeds);
            StatsLine = st.Shots >= 2 && st.VelocityMs is { } mean && st.SdMs is { } sd && st.EsMs is { } es
                ? Loc.F("RangeHands.StatsLine", st.Shots, ShowSpeed(mean), ShowSpeed(sd), ShowSpeed(es), SpeedUnit)
                : Loc.F("RangeHands.StatsFew", st.Shots);
        }
        finally { _loading = false; }
        Tick();
    }
}
