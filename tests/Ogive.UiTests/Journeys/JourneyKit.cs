using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests.Journeys;

/// <summary>What a whole-task test needs to behave like a person. A <see cref="Home"/> is one
/// computer's worth of folders (Ogive's settings, the Loads folder, the user database, a place to save to); a
/// <see cref="Run"/> is one start of Ogive on it, made the way <c>App.OnFrameworkInitializationCompleted</c> makes it:
/// settings read from the file, the language and theme from them, the real <see cref="MainWindow"/> on a view model,
/// the first-run tour. Quitting closes the window (asking first, as a person's close would) and a second
/// <see cref="Home.Start"/> on the same home finds what the first left on disk, nothing else.</summary>
public sealed class Home : IDisposable
{
    readonly string? _dataWas = Environment.GetEnvironmentVariable("OGIVE_DATA");
    public string Root { get; } = TestHome.NewFolder("journey");
    public string Data { get; }
    public string Loads { get; }
    public string UserDb { get; }
    public string Out { get; }
    /// <summary>The folder Ogive "lives in" (its executable's folder); the database is looked for beside it.</summary>
    public string BaseDir { get; }

    public Home()
    {
        Data = Directory.CreateDirectory(System.IO.Path.Combine(Root, "ogive-data")).FullName;
        Loads = Directory.CreateDirectory(System.IO.Path.Combine(Root, "Loads")).FullName;
        UserDb = Directory.CreateDirectory(System.IO.Path.Combine(Root, "userdb")).FullName;
        Out = Directory.CreateDirectory(System.IO.Path.Combine(Root, "out")).FullName;
        BaseDir = Directory.CreateDirectory(System.IO.Path.Combine(Root, "app")).FullName;
        // Prefs.Load / Save read OGIVE_DATA at each call; the tests run one at a time (DisableTestParallelization)
        Environment.SetEnvironmentVariable("OGIVE_DATA", Data);
    }

    /// <summary>Settings an earlier session left (the tour seen, imperial or metric, a language …).</summary>
    public Home Seed(Action<Prefs> set)
    {
        Environment.SetEnvironmentVariable("OGIVE_DATA", Data);
        var p = Prefs.Load();
        set(p);
        p.Save();
        return this;
    }

    public string PrefsFile => System.IO.Path.Combine(Data, "prefs.json");

    /// <summary>A copy of one of GMP's example loads, put where a person would keep it (the Loads folder), under its own name.</summary>
    public string CopyExample(string name, string? folder = null)
    {
        string to = System.IO.Path.Combine(folder ?? Loads, name);
        File.Copy(GmpLoads.Path_(name), to, overwrite: true);
        return to;
    }

    /// <summary>One start of Ogive. <paramref name="database"/>: an explicit database path (like <c>--db</c>); null looks
    /// beside <see cref="BaseDir"/> and in the chosen folder, as the app does.</summary>
    public Run Start(string? database = null, double width = 1440, double height = 900, string? file = null)
    {
        Environment.SetEnvironmentVariable("OGIVE_DATA", Data);
        var prefs = Prefs.Load();
        Loc.Use(prefs.Language);
        var shell = new ShellViewModel(prefs, ReloadingDb.Open(""), Loads, new UserDb(UserDb));
        var run = new Run(this, shell);
        // the window first, the database next (off the UI thread, as in the app)
        run.DatabaseReady = shell.OpenDatabaseLater(() => Ogive.Core.Database.Open(database, BaseDir, prefs.ChosenDatabase));
        run.Window = new MainWindow { DataContext = shell, Width = width, Height = height };
        run.Window.Show();
        run.Settle();
        run.Host = new ScriptedHost(run.Window);
        shell.Host = run.Host;
        if (file != null && File.Exists(file)) shell.OpenPath(file);
        shell.FirstRun();
        run.Settle();
        return run;
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("OGIVE_DATA", _dataWas);
        Loc.Use("en");
        try { Directory.Delete(Root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The system's own dialogs, answered the way the test's person answers them.</summary>
public sealed class ScriptedHost(IShellHost real) : IShellHost
{
    public Queue<string?> SaveAnswers { get; } = new();
    public Queue<string?> TableAnswers { get; } = new();
    public Queue<string?> CardAnswers { get; } = new();
    public Queue<string?> FolderAnswers { get; } = new();
    public Queue<IReadOnlyList<string>> OpenAnswers { get; } = new();
    public string? Clipboard { get; private set; }
    public List<string> Asked { get; } = [];

    static T? Next<T>(Queue<T?> q) => q.Count > 0 ? q.Dequeue() : default;
    public Task<IReadOnlyList<string>> PickOpenAsync() { Asked.Add("open"); return Task.FromResult(OpenAnswers.Count > 0 ? OpenAnswers.Dequeue() : []); }
    public Task<string?> PickSaveAsync(string suggestedName) { Asked.Add("save:" + suggestedName); return Task.FromResult(Next(SaveAnswers)); }
    public Task<string?> PickSaveTableAsync(string suggestedName) { Asked.Add("table:" + suggestedName); return Task.FromResult(Next(TableAnswers)); }
    public Task<string?> PickSaveCardAsync(string suggestedName) { Asked.Add("card:" + suggestedName); return Task.FromResult(Next(CardAnswers)); }
    public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) => real.SaveCard(card, path, paper);
    public Task CopyTextAsync(string text) { Clipboard = text; return Task.CompletedTask; }
    public void ApplyTheme(bool dark) => real.ApplyTheme(dark);
    public void ApplyMotion(bool on) => real.ApplyMotion(on);
    public Task<string?> PickFolderAsync(string title) { Asked.Add("folder"); return Task.FromResult(Next(FolderAnswers)); }
}

/// <summary>One start of Ogive on a <see cref="Home"/>.</summary>
public sealed class Run(Home home, ShellViewModel shell) : IDisposable
{
    public Home Home => home;
    public ShellViewModel Shell => shell;
    public MainWindow Window { get; set; } = null!;
    public ScriptedHost Host { get; set; } = null!;
    public Task DatabaseReady { get; set; } = Task.CompletedTask;
    public bool Quit { get; private set; }

    /// <summary>Lets the window do what it posted, and the load's background run land.</summary>
    public void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>Waits (the UI thread keeps pumping) until <paramref name="done"/> holds, or fails after <paramref name="seconds"/>.</summary>
    public async Task Until(Func<bool> done, string what, double seconds = 20)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "timed out waiting for " + what);
            Settle();
            await Task.Delay(10);
        }
        Settle();
    }

    /// <summary>The load's first result has landed on screen.</summary>
    public async Task Computed() => await Until(() => Shell.Session is { Latest: not null, UpToDate: true } && Shell.Canvas.HasResult, "the load's result");

    /// <summary>Makes a change, then waits for the background run it started to land on the canvas (the run is a new
    /// <c>Latest</c>; a drag of several changes lands on the newest).</summary>
    public async Task Recomputed(Action change)
    {
        var before = Shell.Session!.Latest;
        change();
        // the newest change's own result, not the first of several (a run of key presses queues one more behind it)
        await Until(() => !ReferenceEquals(Shell.Session.Latest, before) && Shell.Session is { Latest: not null, UpToDate: true }, "the load to be run again");
    }

    // ── keys, as a person presses them ───────────────────────────────────────────────────────────────────────

    public static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    public void Press(PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, mods);
        Window.KeyReleaseQwerty(key, mods);
        Settle();
    }

    public void Chord(PhysicalKey key, RawInputModifiers more = RawInputModifiers.None) => Press(key, Command | more);
    public void Type(string text) { Window.KeyTextInput(text); Settle(); }
    public void Tab(bool back = false) => Press(PhysicalKey.Tab, back ? RawInputModifiers.Shift : RawInputModifiers.None);

    public IInputElement? Focused => Window.FocusManager!.GetFocusedElement();

    // ── the mouse, as a person points ────────────────────────────────────────────────────────────────────────

    /// <summary>The first control of type <typeparamref name="T"/> the window shows that satisfies <paramref name="where"/>.</summary>
    public T Find<T>(Func<T, bool> where, string what) where T : Control =>
        Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && where(c))
        ?? throw new Xunit.Sdk.XunitException($"{what} is not on screen");

    /// <summary>The middle of <paramref name="c"/> in the window, scrolled into view; fails when something else (a sheet, a
    /// scrim) is on top of it there, because a person's click would land on that instead.</summary>
    Point Middle(Control c, string what)
    {
        c.BringIntoView();
        // where it is once layout has settled (a card that follows what it points at moves after a step)
        Point? at = null, was;
        for (int i = 0; i < 10; i++)
        {
            Settle();
            Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();   // the pointer finds what was last drawn, as on a screen
            Settle();
            was = at;
            at = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)
                ?? throw new Xunit.Sdk.XunitException($"{what} is not in the window");
            if (at == was) break;
        }
        var hit = Window.InputHitTest(at!.Value) as Visual;
        Assert.True(hit != null && (ReferenceEquals(hit, c) || hit.GetVisualAncestors().Contains(c)),
            $"a click on {what} lands on {hit?.GetType().Name ?? "nothing"}");
        return at.Value;
    }

    /// <summary>A left click on the middle of <paramref name="c"/>.</summary>
    public void Click(Control c, string what)
    {
        var at = Middle(c, what);
        Window.MouseMove(at);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Settle();
    }

    /// <summary>Presses on <paramref name="c"/>, drags <paramref name="dx"/> pixels sideways in small moves, and lets go.</summary>
    public void Drag(Control c, double dx, string what)
    {
        var at = Middle(c, what);
        Window.MouseMove(at);
        Window.MouseDown(at, MouseButton.Left);
        for (int i = 1; i <= 4; i++) Window.MouseMove(at + new Point(dx * i / 4, 0), RawInputModifiers.LeftMouseButton);
        Window.MouseUp(at + new Point(dx, 0), MouseButton.Left);
        Settle();
    }

    /// <summary>Closes the window as a person's close would (asking about unsaved work first); true when it went.</summary>
    public async Task<bool> QuitAsync()
    {
        if (Shell.MustAskToQuit && !await Shell.CanQuitAsync()) return false;
        Settle();
        Window.Close();
        Settle();
        Quit = true;
        Shell.Dispose();
        return true;
    }

    public void Dispose()
    {
        if (Quit) return;
        try { Window.Close(); } catch (Exception e) when (e is InvalidOperationException) { }
        Shell.Dispose();
        Quit = true;
    }
}
