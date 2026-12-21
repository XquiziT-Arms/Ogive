using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Ogive.Core;
using Ogive.Features.SecondOpinion;
using Ogive.Features.Shell;

namespace Ogive.Features.Screens;

/// <summary>The one place that owns Ogive's other windows: the popped-out tiles and the wall view. It
/// builds them from <see cref="ScreenTiles"/>, puts them where they were on this monitor setup (on screen whatever
/// happened to the monitors since), keeps them live with the open load, saves their places, closes them with the main
/// window, and steps the keys between all of Ogive's windows. A feature with a chart or table to pop out adds a tile to
/// <see cref="ScreenTiles"/> and nothing here.</summary>
public sealed partial class ScreenWindows : ObservableObject, IPopOuts, IDisposable
{
    readonly Window _main;
    readonly ShellViewModel _shell;
    readonly IScreenList _screens;
    readonly List<ScreenWindow> _open = [];
    readonly DispatcherTimer _ladderTimer, _opinionTimer;
    SecondOpinionViewModel? _opinion;
    LoadSession? _heard;
    TabViewModel? _tab;
    Window? _current;
    bool _closing, _disposed;

    public ScreenWindows(Window main, ShellViewModel shell, IScreenList? screens = null)
    {
        _main = main;
        _shell = shell;
        _screens = screens ?? new AvaloniaScreens(main);
        _current = main;
        // not the constructor that takes the tick: that one starts the timer at once, and the ladder would run with
        // nothing popped out
        _ladderTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _ladderTimer.Tick += (_, _) => { _ladderTimer.Stop(); RefreshLadder(); };
        _opinionTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
        _opinionTimer.Tick += (_, _) => { _opinionTimer.Stop(); RunOpinion(); };
        main.Closed += OnMainClosed;
        main.Activated += OnActivated;
        main.ActualThemeVariantChanged += OnTheme;
        if (main.Screens is { } s) s.Changed += OnScreensChanged;
        shell.PropertyChanged += OnShell;
        Loc.Changed += OnLoc;
        Listen();
    }

    /// <summary>The open windows, oldest first.</summary>
    public IReadOnlyList<ScreenWindow> Windows => _open;
    public int Count => _open.Count;
    /// <summary>The Ogive window that last had the keys (the main window at first).</summary>
    public Window? Current => _current;
    /// <summary>The open load's title, as every window's bar shows it.</summary>
    public string LoadTitle => _shell.Session?.Title ?? "";
    /// <summary>The monitors as this service sees them (tests give a list of their own).</summary>
    public IReadOnlyList<ScreenInfo> Screens => _screens.All;
    /// <summary>The window of that id, when it is open.</summary>
    public ScreenWindow? Find(string id) => _open.FirstOrDefault(w => w.Id == id);

    /// <summary>The second opinion of the popped-out windows: a model of their own, so the sheet in the main window is
    /// left as it is (and its result is not dropped when the sheet is shut). Run on the open load when first asked for.</summary>
    public SecondOpinionViewModel Opinion()
    {
        if (_opinion == null)
        {
            _opinion = new SecondOpinionViewModel { RunWork = _shell.SecondOpinion.RunWork };
            RunOpinion();
        }
        return _opinion;
    }

    // ── opening ──────────────────────────────────────────────────────────────────────────────────────────────────

    public void PopOut(string tileId)
    {
        if (_disposed || ScreenTiles.Find(tileId) is not { } tile) return;
        if (Find(tileId) is { } open) { Bring(open); return; }
        var model = new ScreenWindowModel(tile.Id, () => tile.Title);
        var window = Make(model, tile.Width, tile.Height);
        window.Shown = Card(tile.Build(new TileContext(_shell, this)));
        if (tile.Id.StartsWith("ladder.", StringComparison.Ordinal)) RefreshLadder();
        Show(window);
    }

    public void ShowWall()
    {
        if (_disposed) return;
        if (Find(ScreenTiles.WallId) is { } open) { Bring(open); return; }
        var model = new ScreenWindowModel(ScreenTiles.WallId, () => Loc.T("Screens.Wall"));
        var kept = ScreenTiles.Wall(_shell.Prefs.WallTiles).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var tile in ScreenTiles.All) model.Choices.Add(new WallChoice(tile, kept.Contains(tile.Id), c => OnWallChoice(model, c)));
        // the wall view's first place is a whole screen: the largest one other than the main window's
        var window = Make(model, 1600, 1000, wall: true);
        BuildWall(window);
        Show(window);
    }

    /// <summary>The main window's classes a popped-out window takes too: motion and the reading look (typeface,
    /// spacing, click targets; <c>Design/Access.axaml</c> styles any window that has them).</summary>
    static readonly string[] LookClasses = ["motion", "easyread", "widespace", "bigtargets"];

    void CopyLook(Window window)
    {
        foreach (var c in LookClasses) window.Classes.Set(c, _main.Classes.Contains(c));
    }

    /// <summary>Every open window takes the main window's look again (motion or an Accessibility option changed).</summary>
    public void ApplyLook()
    {
        foreach (var w in _open) CopyLook(w);
    }

    ScreenWindow Make(ScreenWindowModel model, double width, double height, bool wall = false)
    {
        var window = new ScreenWindow { DataContext = model, RequestedThemeVariant = _main.RequestedThemeVariant };
        CopyLook(window);
        model.LoadTitle = LoadTitle;
        model.ToggleFull = window.ToggleFullScreen;
        window.StepKeys = back => Step(window, back);
        window.Place(PlaceFor(model.Id, width, height, wall));
        window.Activated += OnActivated;
        window.Activated += OnFirstActivated;
        window.Closing += OnWindowClosing;
        window.Closed += OnWindowClosed;
        Note(window);
        return window;
    }

    void Show(ScreenWindow window)
    {
        bool full = _pendingFull;
        _pendingFull = false;
        _open.Add(window);
        OnPropertyChanged(nameof(Count));
        window.Show();
        if (full) window.WindowState = WindowState.FullScreen;
        KeysIn(window);   // Opened is activated
        _current = window;
    }

    bool _pendingFull;

    /// <summary>Where a window opens: where it was on this monitor setup; else on the other screen (the largest one the
    /// main window is not on), in its middle; with one screen, a step down and right of the main window. Always passed
    /// through <see cref="ScreenFit.Fit"/>, so it never opens off screen.</summary>
    internal WindowPlace PlaceFor(string id, double width, double height, bool wall = false)
    {
        var screens = _screens.All;
        var kept = ScreenFit.Recall(_shell.Prefs.WindowPlaces, ScreenFit.SetupKey(screens), id);
        WindowPlace place;
        if (kept != null) place = kept;
        else
        {
            var main = MainPlace();
            var other = screens.Count > 1 ? ScreenFit.Other(main, screens) : null;
            if (other != null && wall) place = new WindowPlace { X = other.WorkArea.X, Y = other.WorkArea.Y, Width = other.WorkArea.Width / ScreenFit.Scale(other), Height = other.WorkArea.Height / ScreenFit.Scale(other) };
            else if (other != null) place = ScreenFit.Centered(other, width, height);
            else
            {
                double scale = screens.Count > 0 ? ScreenFit.Scale(ScreenFit.ScreenOf(main, screens) ?? ScreenFit.Primary(screens)!) : 1;
                int step = (int)Math.Round(40 * scale * (_open.Count + 1));
                place = new WindowPlace { X = main.X + step, Y = main.Y + step, Width = width, Height = height };
            }
        }
        var fitted = ScreenFit.Fit(place, screens);
        _pendingFull = fitted.FullScreen;
        fitted.FullScreen = false;
        return fitted;
    }

    WindowPlace MainPlace()
    {
        var size = _main.ClientSize;
        return new WindowPlace
        {
            X = _main.Position.X, Y = _main.Position.Y,
            Width = size.Width > 0 ? size.Width : 1200, Height = size.Height > 0 ? size.Height : 800,
        };
    }

    /// <summary>Puts every open window back on screen (the monitors changed: one unplugged, moved or rescaled).</summary>
    public void Refit()
    {
        var screens = _screens.All;
        if (screens.Count == 0) return;
        foreach (var w in _open)
        {
            if (w.WindowState is WindowState.Minimized) continue;
            var now = w.NormalPlace;
            var fitted = ScreenFit.Fit(now, screens);
            if (fitted.X != now.X || fitted.Y != now.Y || fitted.Width != now.Width || fitted.Height != now.Height)
            {
                bool full = w.WindowState == WindowState.FullScreen;
                if (full) w.WindowState = WindowState.Normal;
                w.Place(fitted);
                if (full) w.WindowState = WindowState.FullScreen;
            }
        }
    }

    // ── the wall ─────────────────────────────────────────────────────────────────────────────────────────────────

    void OnWallChoice(ScreenWindowModel model, WallChoice changed)
    {
        var on = model.Choices.Where(c => c.IsOn).Select(c => c.Id).ToList();
        if (on.Count == 0) { changed.IsOn = true; return; }   // the wall keeps at least one tile
        _shell.Prefs.WallTiles = on;
        _shell.Prefs.Save();
        if (Find(ScreenTiles.WallId) is { } wall) BuildWall(wall);
    }

    /// <summary>The wall's columns for that many tiles: one, then two, three, four across.</summary>
    public static int WallColumns(int tiles) => tiles switch { <= 1 => 1, <= 4 => 2, <= 9 => 3, _ => 4 };

    void BuildWall(ScreenWindow window)
    {
        var tiles = ScreenTiles.Wall(_shell.Prefs.WallTiles);
        var grid = new UniformGrid { Columns = WallColumns(tiles.Count) };
        var context = new TileContext(_shell, this);
        foreach (var tile in tiles) grid.Children.Add(Card(tile.Build(context), new Thickness(6)));
        if (tiles.Any(t => t.Id.StartsWith("ladder.", StringComparison.Ordinal))) RefreshLadder();
        window.Shown = grid;
        Note(window);
    }

    static Border Card(Control tile, Thickness? margin = null)
    {
        var card = new Border { Child = tile, Padding = new Thickness(0), Margin = margin ?? new Thickness(0), ClipToBounds = true };
        card.Classes.Add("card");
        return card;
    }

    // ── live with the load ───────────────────────────────────────────────────────────────────────────────────────

    void Listen()
    {
        if (_heard != null) _heard.InputsChanged -= OnInputs;
        if (_tab != null) _tab.PropertyChanged -= OnTab;
        _heard = _shell.Session;
        _tab = _shell.ActiveTab;
        if (_heard != null) _heard.InputsChanged += OnInputs;
        if (_tab != null) _tab.PropertyChanged += OnTab;
    }

    void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.Session):
                Listen();
                Retitle();
                if (HasLadder) RefreshLadder();
                if (_opinion != null) RunOpinion();
                break;
            case nameof(ShellViewModel.Imperial):
                _opinion?.SetUnits(_shell.Units);
                break;
            case nameof(ShellViewModel.Bnp1) or nameof(ShellViewModel.HeatLoss) or nameof(ShellViewModel.Covolume):
                if (_opinion != null) OpinionSoon();
                break;
            case nameof(ShellViewModel.MotionOn) or nameof(ShellViewModel.ReduceMotion):
                ApplyLook();
                break;
            case nameof(ShellViewModel.Page):
                if (HasLadder && _shell.Page != Shell.Page.Ladder) LadderSoon();
                break;
        }
    }

    void OnTab(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabViewModel.Title)) Retitle();
    }

    void OnInputs(string section, string name)
    {
        Retitle();
        // the shell runs the ladder again only while the ladder page shows; a ladder popped out follows the load anyway
        if (HasLadder && _shell.Page != Shell.Page.Ladder) LadderSoon();
        if (_opinion != null && Find("second.compare") != null) OpinionSoon();
    }

    bool HasLadder => _open.Any(w => w.Id.StartsWith("ladder.", StringComparison.Ordinal)
        || (w.Id == ScreenTiles.WallId && ScreenTiles.Wall(_shell.Prefs.WallTiles).Any(t => t.Id.StartsWith("ladder.", StringComparison.Ordinal))));

    /// <summary>A ladder or second-opinion run is waiting for its short pause (the typing to stop).</summary>
    internal bool Waiting => _ladderTimer.IsEnabled || _opinionTimer.IsEnabled;

    /// <summary>Runs whatever is waiting now, without the pause (the tests: a headless run has no timer ticks).</summary>
    internal void RunWaiting()
    {
        if (_ladderTimer.IsEnabled) { _ladderTimer.Stop(); RefreshLadder(); }
        if (_opinionTimer.IsEnabled) { _opinionTimer.Stop(); RunOpinion(); }
    }

    void LadderSoon() { _ladderTimer.Stop(); _ladderTimer.Start(); }
    void OpinionSoon() { _opinionTimer.Stop(); _opinionTimer.Start(); }

    void RefreshLadder()
    {
        if (_shell.Session != null) _shell.Ladder.Refresh();
    }

    void RunOpinion()
    {
        if (_opinion == null) return;
        if (_shell.Session == null) { _opinion.Close(); return; }
        _shell.RunOpinion(_opinion);
    }

    void Retitle()
    {
        OnPropertyChanged(nameof(LoadTitle));
        foreach (var w in _open)
        {
            if (w.Model is { } m) m.LoadTitle = LoadTitle;
            Note(w);
        }
    }

    /// <summary>A tile that needs a load says so while none is open (the wall: when all its tiles need one).</summary>
    void Note(ScreenWindow w)
    {
        if (w.Model is not { } m) return;
        bool needs = m.IsWall ? ScreenTiles.Wall(_shell.Prefs.WallTiles).All(t => t.NeedsLoad) : ScreenTiles.Find(m.Id)?.NeedsLoad ?? false;
        m.Note = needs && _shell.Session == null ? Loc.T("Screens.NoLoad") : "";
    }

    void OnLoc()
    {
        _opinion?.Relocalize();
        foreach (var w in _open)
        {
            w.Model?.Relocalize();
            Note(w);
            w.InvalidateVisual();
        }
    }

    void OnTheme(object? sender, EventArgs e)
    {
        foreach (var w in _open) w.RequestedThemeVariant = _main.RequestedThemeVariant;
    }

    void OnScreensChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refit);

    // ── the keys between windows ─────────────────────────────────────────────────────────────────────────────────

    void OnActivated(object? sender, EventArgs e) { if (sender is Window w) _current = w; }

    /// <summary>The next Ogive window from the one with the keys (the main window, then each popped-out window in the
    /// order they opened, round again); the previous one when <paramref name="back"/>.</summary>
    public void Step(bool back) => Step(_current ?? _main, back);

    public void Step(Window from, bool back)
    {
        var all = new List<Window> { _main };
        all.AddRange(_open);
        if (all.Count < 2) return;
        int i = Math.Max(0, all.IndexOf(from));
        Bring(all[(i + (back ? all.Count - 1 : 1)) % all.Count]);
    }

    void Bring(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        _current = w;
        if (w is ScreenWindow pop) KeysIn(pop);
    }

    readonly HashSet<ScreenWindow> _keyed = [];

    /// <summary>A popped-out window's first activation puts the keys on its first stop, quietly (no ring
    /// until Tab is pressed), so Tab and Enter work in it at once; later ones leave them where the user left them, and
    /// a window that already holds the keys keeps them where they are.</summary>
    void KeysIn(ScreenWindow w)
    {
        if (!_keyed.Add(w)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_open.Contains(w)) return;
            if (w.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } now && w.IsVisualAncestorOf(now)) return;
            if (FocusManager.FindFirstFocusableElement(w) is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } first
                && w.IsVisualAncestorOf(first))
                first.Focus(NavigationMethod.Unspecified);
        }, DispatcherPriority.Input);
    }

    void OnFirstActivated(object? sender, EventArgs e)
    {
        if (sender is not ScreenWindow w) return;
        w.Activated -= OnFirstActivated;
        KeysIn(w);
    }

    // ── closing ──────────────────────────────────────────────────────────────────────────────────────────────────

    void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (sender is ScreenWindow w) Keep(w, save: !_closing);
    }

    void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not ScreenWindow w) return;
        w.Activated -= OnActivated;
        w.Activated -= OnFirstActivated;
        _keyed.Remove(w);
        w.Closing -= OnWindowClosing;
        w.Closed -= OnWindowClosed;
        _open.Remove(w);
        w.Shown = null;   // the tile's bindings let go of the shell's view models
        if (_current == w) _current = _main;
        if (w.Id == "second.compare" && _opinion != null) { _opinion.Close(); _opinion = null; }
        OnPropertyChanged(nameof(Count));
    }

    void Keep(ScreenWindow w, bool save)
    {
        if (w.WindowState == WindowState.Minimized) return;
        ScreenFit.Remember(_shell.Prefs.WindowPlaces, ScreenFit.SetupKey(_screens.All), w.Id, w.Kept());
        if (save) _shell.Prefs.Save();
    }

    /// <summary>Closes every popped-out window, keeping their places (the main window closed).</summary>
    public void CloseAll()
    {
        // nothing popped out: nothing to keep, and prefs.json is not written (another shell on the same folder may
        // have saved since this one read it)
        if (_open.Count == 0) return;
        _closing = true;
        try
        {
            foreach (var w in _open.ToList()) Keep(w, save: false);
            _shell.Prefs.Save();
            foreach (var w in _open.ToList()) w.Close();
        }
        finally { _closing = false; }
    }

    void OnMainClosed(object? sender, EventArgs e)
    {
        CloseAll();
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ladderTimer.Stop();
        _opinionTimer.Stop();
        _main.Closed -= OnMainClosed;
        _main.Activated -= OnActivated;
        _main.ActualThemeVariantChanged -= OnTheme;
        if (_main.Screens is { } s) s.Changed -= OnScreensChanged;
        _shell.PropertyChanged -= OnShell;
        Loc.Changed -= OnLoc;
        if (_heard != null) _heard.InputsChanged -= OnInputs;
        if (_tab != null) _tab.PropertyChanged -= OnTab;
        _opinion?.Close();
    }
}
