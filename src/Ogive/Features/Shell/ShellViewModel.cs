using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;
using Ogive.Features.Library;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

public enum Page { Library, Canvas, Ladder, Measured }

/// <summary>What the shell needs from the window it lives in.</summary>
public interface IShellHost
{
    Task<IReadOnlyList<string>> PickOpenAsync();
    Task<string?> PickSaveAsync(string suggestedName);
    /// <summary>Asks where to save a table (a .csv file); null when cancelled.</summary>
    Task<string?> PickSaveTableAsync(string suggestedName);
    /// <summary>Asks where to save a load card (a .pdf or .png file); null when cancelled.</summary>
    Task<string?> PickSaveCardAsync(string suggestedName);
    /// <summary>Draws the card to the file: a vector PDF on the given paper when the name ends in .pdf, a PNG otherwise.</summary>
    void SaveCard(Features.Card.LoadCardModel card, string path, Features.Card.CardPaper paper);
    Task CopyTextAsync(string text);
    void ApplyTheme(bool dark);
    /// <summary>Motion on or off: with it off every transition and tween snaps to its end.</summary>
    void ApplyMotion(bool on);
    /// <summary>The window's reading look (typeface, spacing, click targets); a host that cannot does nothing.</summary>
    void ApplyAccess(Features.Access.AccessLook look) { }
    /// <summary>Asks for a folder (the title says what for); null when cancelled or when this host cannot ask.</summary>
    Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    /// <summary>Asks for one file of a kind (its extensions without the dot) to open; null when cancelled or when this
    /// host cannot ask.</summary>
    Task<string?> PickOpenFileAsync(string title, string kind, params string[] extensions) => Task.FromResult<string?>(null);
    /// <summary>The same for several files (the chronograph import); empty when cancelled or when this host cannot ask.</summary>
    Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, string kind, params string[] extensions) => Task.FromResult<IReadOnlyList<string>>([]);
    /// <summary>Asks where to save a file of one of the kinds (name and extension without the dot); null when cancelled.</summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, params (string Kind, string Extension)[] kinds) => Task.FromResult<string?>(null);
    /// <summary>A result's pressure and velocity charts as a PNG of that size, on light paper; null when it cannot.</summary>
    byte[]? DrawCharts(Controls.ChartModel pressure, Controls.ChartModel velocity, int width, int height) => null;
    /// <summary>The window full screen, or back as it was; a host that cannot does nothing.</summary>
    void SetFullScreen(bool on) { }
    /// <summary>Closes the window (it asked first) and starts Ogive again in another profile; a
    /// host that cannot does nothing.</summary>
    void Restart() { }
}

/// <summary>One open load as a tab: its session, what the strip shows of it, and what the canvas should come back to
/// (the page it was on, its pinned variants).</summary>
public sealed partial class TabViewModel(LoadSession session, Action<TabViewModel> activate, Action<TabViewModel> close) : ObservableObject
{
    public LoadSession Session => session;
    public Page Page { get; set; } = Page.Canvas;
    public List<PinViewModel> Pins { get; set; } = [];
    [ObservableProperty] string _title = session.Title;
    [ObservableProperty] bool _changed = session.Changed;
    [ObservableProperty] bool _isActive;
    [ObservableProperty] string _tip = "";
    [ObservableProperty] string _spokenName = "";
    /// <summary>The tab's own model and Kolbe options while "Model applies to: This tab
    /// only" is on; null when it runs the app's model.</summary>
    public ModelChoice? Model { get; set; }
    /// <summary>The small "Kolbe" tag beside the name when this tab runs Kolbe's model ("" for none).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasModelTag))] string _modelTag = "";
    public bool HasModelTag => ModelTag.Length > 0;
    [RelayCommand] void Activate() => activate(this);
    [RelayCommand] void Close() => close(this);

    public void Refresh()
    {
        Title = session.Title;
        Changed = session.Changed;
        Tip = session.Path ?? Loc.T("Shell.NotSavedYet");
        if (session.WhatIfOf != null) Tip = Title + "\n" + Tip;   // A scratch copy's longer title, whole
        SpokenName = (Changed ? Loc.F("Shell.UnsavedChanges", Title) : Title)
            + (ModelTag.Length > 0 ? ", " + Loc.T("W79Model.KolbesModel") : "");
    }

    partial void OnModelTagChanged(string value) => Refresh();
}

/// <summary>The app's one state: the open loads (tabs) and the one shown, the page shown, units, theme, and the overlays. Features hang off it
/// (Canvas, Ladder, Library, Palette); each has its own folder and view model and talks to the load only through
/// <see cref="LoadSession"/>.</summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    string _loadsFolder;   // A loads folder moved in "in place" replaces it (ShellViewModel.MoveIn.cs)
    DispatcherTimer? _toastTimer, _ladderTimer;
    TaskCompletionSource<string>? _confirm;
    bool _guiding;

    public ShellViewModel(Prefs prefs, ReloadingDb db, string loadsFolder, UserDb? user = null, EngineModel? model = null)
    {
        Prefs = prefs;
        Loader = path => LoadSession.Open(path, Settings, Post);
        Group.Prefs = prefs;
        Group.PickPhoto = () => Host?.PickOpenFileAsync(Loc.T("Group.LoadPhoto"), Loc.T("Group.PhotoFiles"), "png", "jpg", "jpeg") ?? Task.FromResult<string?>(null);
        Db = db;
        User = user ?? new UserDb(UserEntries.Folder);
        _folderFixed = user == null ? UserEntries.Fixed : null;
        _userChoice = user == null && UserEntries.Choice is { } found ? found
            : new(System.IO.Path.GetDirectoryName(User.PathOf("caliber")) ?? "", UserFolderSource.Explicit);
        // the BNP1 powders sit next to the user database the shell was given, as GMP keeps them; two shells with their
        // own user folders never share a store file (a test's burn-rate save leaked into another's numbers)
        Model = model ?? new EngineModel(user == null ? null : System.IO.Path.Combine(User.Folder, "bnp1-powders.json"));
        _bnp1 = prefs.Bnp1Model;
        _heatLoss = EngineModel.HeatLoss(prefs.Bnp1HeatLoss);
        _covolume = prefs.Bnp1Covolume;
        _compare = prefs.CompareGordon;
        _modelPerTab = prefs.ModelPerTab;
        _verifyNotice = prefs.VerifyNotice;
        Settings = Model.Build(_bnp1, _heatLoss, _covolume, _compare, prefs.HalfNodes);
        foreach (double step in EngineModel.HeatLossSteps)
            HeatChoices.Add(new(HeatLabel(step), step, v => HeatLoss = v) { On = step == _heatLoss });
        Canvas.Keep = KeepEntry;
        Canvas.UnlockJump = AskPrimerJump;
        Canvas.OpenBore = OpenBore;
        Canvas.SwitchUnit = SwitchFieldUnit;   // A click on a field's unit, as in Gordon's
        Entries.SwitchUnit = SwitchFieldUnit;
        Ladder.SwitchUnit = SwitchFieldUnit;
        Canvas.OpenAssist = OpenAssist;
        Canvas.BurnRateText = s => s.Settings.Model == Grt.Engine.InteriorModel.Bnp1 ? Core.BurnRate.Summary(Model.Store, s.Doc) : null;   // The load's model
        Canvas.OpenBurnRate = OpenBurnRate;
        Synth.OpenLoad = (load, hit) => OpenSynthLoad(load, hit, false);
        Synth.SavePowder = (load, hit) => OpenSynthLoad(load, hit, true);
        Synth.Ask = async (text, go) => await ConfirmAsync(Loc.T("Synth.Title"), text, go, "", Loc.T("Synth.Back")) == "primary";
        WireCalSynth();
        Bnp1List.Pick = PickBnp1Powder;
        BurnRate.OpenList = OpenBnp1List;
        BurnRate.Changed = text =>
        {
            foreach (var tab in Tabs) tab.Session.Recompute();
            Canvas.RefreshBurnRate();
            Canvas.RefreshZonesSoon();
            if (Page == Page.Ladder) RefreshLadderSoon();
            Say(text);
        };
        _entryCache = new UserEntryCache(User);
        Canvas.EntryState = (table, s) => UserEntries.State(_entryCache.Entries(table), table, s.Doc);
        Entry.Exists = (table, maker, name, lot) => UserEntries.Exists(User, table, maker, name, lot, EntryOrg(table));
        Entry.InLibrary = (table, maker, name, lot) => UserEntries.InLibrary(Db, table, maker, name, lot, EntryOrg(table));
        Entry.Save = SaveEntry;
        Entry.Closed = () => _entryFor = null;   // A closed sheet keeps no load alive
        Entry.Remove = (table, maker, name, lot) => _ = RemoveEntryAsync(table, maker, name, lot, EntryOrg(table));
        Entries.Say = Say;
        Entries.Fail = SayProblem;
        Entries.PickPicture = async () => Host == null ? null : await Host.PickOpenFileAsync(Loc.T("Entries.Pic.ChooseFile"), "picture", "png", "jpg", "jpeg", "gif", "bmp", "webp");
        Entries.Ask = async (title, text, yes, no) => await ConfirmAsync(title, text, yes, "", no, danger: true) == "primary";
        Entries.Changed = () => { Canvas.ShowEntryStates(); ShowOwnCounts(); };
        Entries.ChooseDatabase = ChooseDatabaseAsync;
        // 13.18: Your entries' filters stay as set for the run; a new start is All, unless
        // Remember my settings is ticked, which keeps them in prefs.json
        DbFilters.Load(prefs.DbFiltersRemember, prefs.DbFilters);
        DbFilters.Changed += () =>
        {
            Prefs.DbFiltersRemember = DbFilters.Remember;
            Prefs.DbFilters = DbFilters.Saved(DbFilters.Remember);
            Prefs.Save();
        };
        Entries.KeepFilters(DbFilters);
        ShowSource();
        Canvas.HalfNodes = prefs.HalfNodes;
        Ladder.HalfNodes = prefs.HalfNodes;
        Canvas.ShowAll = prefs.AllInputsOpen;
        Canvas.ShowAllChanged = open => { Prefs.AllInputsOpen = open; Prefs.Save(); };
        // The half-nodes choice is in the engine's settings too, so every open load runs again
        Canvas.HalfNodesChanged = on => { Prefs.HalfNodes = on; Ladder.HalfNodes = on; ApplyModel(); };
        Canvas.Refused = Say;
        // the pages are disabled while a sheet holds the load (MainWindow binds to this), so neither Tab nor a screen
        // reader's object navigation reaches the load behind the sheet
        foreach (var sheet in Assists.Cast<System.ComponentModel.INotifyPropertyChanged>()
                     .Concat([Synth, Group, Notes, CardExtra, Imports, Calib, AutoFit, BurnRate, Bnp1List, Bore, Jump, Brass, Cases, Plan, Stock, Conditions, Spreads, Explorer, Downrange, Traces, Batch, Manual, YourData, GroupStats, FlatSpots, Learn, Lots, Insights, Barrel, Workup, Rifles, Bullets, Cast, RangeMode, Yours, PaperSheet, Typo, MoveIn, EditHistory, RangeHands, Handguns, Equipment, Weather, Optics, Privacy, SecondOpinion, Wildcat, BulletDrag, Checklists, Match, Suppressor, Find, Trust, Season, DbChange, Profiles, Transfer]))
            sheet.PropertyChanged += (who, e) =>
            {
                if (e.PropertyName is not ("IsOpen" or null or "")) return;
                OnPropertyChanged(nameof(SheetHoldsLoad));
                CrashLog.NoteSheet(Page.ToString(), who);   // the last screen, for a crash report
            };
        WireLessons();
        WireAccess();
        WireTransfer();   // The move-to-another-computer sheet
        WatchPrefsSaves();   // A setting that could not be written is said
        _loadsFolder = loadsFolder;
        _imperial = prefs.Imperial;
        Ogive.Core.Batch.Workers = prefs.EngineWorkers;   // Engine runs at once (0: half the cores)
        _dark = prefs.Theme != "light";
        // the system's setting is asked off the UI thread; until it answers, Ogive keeps still
        _reduceMotion = prefs.ReduceMotion ?? OsMotion.Known ?? true;
        Design.Tokens.Motion = Design.Tokens.MotionAllowed && !_reduceMotion;
        if (prefs.ReduceMotion == null && OsMotion.Known == null)
            OsMotion.ReadAsync().ContinueWith(t => { if (t.IsCompletedSuccessfully) Post(() => SystemMotion(t.Result)); }, TaskScheduler.Default);
        Canvas.Pick = scope => ShowPalette(scope);
        Ladder.Say = Say;
        WireFit();
        WireEditing();
        WireCases();
        WireBrassLife();
        RegisterCommands();
        Palette.Source = PaletteSource;
        Palette.EmptyReason = (q, scope) => scope.Length > 0 && !Db.Available
            && !HasUserEntries(scope)
            ? Loc.T(DatabaseLoading ? "Shell.OpeningTheDatabase" : "Shell.TheDatabaseOfGordonsReloading")
            : q.Length == 0 ? Loc.T("Shell.NothingToShow") : Loc.F("Shell.NothingMatches0", q);
        Palette.Dismissed = () => _guiding = false;
        ShowLibrary();
        ShowOwnCounts();
        _languageTold = ListenForLanguage(this);
    }

    /// <summary>Loc's event is static, so it holds the shell only weakly. A static method, so the handler's closure
    /// is its own: made in the constructor, it shared the constructor's closure, which holds the shell itself, and
    /// every shell ever made stayed alive.</summary>
    static Action ListenForLanguage(ShellViewModel shell)
    {
        var me = new WeakReference<ShellViewModel>(shell);
        Action? told = null;
        told = () =>
        {
            if (!me.TryGetTarget(out var s) || s._disposed) { Loc.Changed -= told; return; }
            if (s._languageScope == null || ReferenceEquals(s._languageScope, LanguageScope.Value)) s.Relocalize();
        };
        Loc.Changed += told;
        return told;
    }

    /// <summary>Tests only: the language is one for the whole process and tests run side by side, so
    /// a test that switched it had every other test's shell lay its canvas out again on the switching test's thread,
    /// while that shell was laying it out itself ("Collection was modified" in <c>RefreshInputs</c>, a load that did not
    /// open). A shell made while this is set hears only the switches made where it is set (one test's flow). The app
    /// never sets it, so its shell hears every switch.</summary>
    internal static readonly AsyncLocal<object?> LanguageScope = new();
    readonly object? _languageScope = LanguageScope.Value;

    readonly Action _languageTold;

    // ── the language ─────────────────────────────────────────────────────────────────────────────────────────

    bool _disposed;
    static string NameOf(string code) => Loc.Languages.First(l => l.Code == code).Name;
    /// <summary>The language in use, in its own name; "System language (…)" while it follows the system.</summary>
    public string LanguageName => Prefs.Language.Length == 0 ? Loc.F("About.SystemLanguage0", NameOf(Loc.Language)) : NameOf(Loc.Language);

    [RelayCommand] void ChooseLanguage() => ShowPalette("language");

    /// <summary>Picks a language ("" follows the system) and keeps it; everything on screen changes at once.</summary>
    public void UseLanguage(string code)
    {
        Prefs.Language = code;
        Prefs.Save();
        Loc.Use(code);
        Fonts.UseLogged(Loc.Language);   // the new language's font fallbacks (Core/Fonts.cs); false headless without fonts
        OnPropertyChanged(nameof(LanguageName));
    }

    IReadOnlyList<PaletteItem> LanguageLines(string query)
    {
        string group = Loc.T("Shell.Languages"), mark = "✓";
        var list = new List<PaletteItem>();
        if (PaletteViewModel.Score(Loc.T("About.SystemLanguage"), query) >= 0)
            list.Add(new("info", Loc.T("About.SystemLanguage"), NameOf(Loc.Match(System.Globalization.CultureInfo.InstalledUICulture)), Prefs.Language.Length == 0 ? mark : "", group,
                () => { UseLanguage(""); AboutOpen = true; }));
        foreach (var (code, name) in Loc.Languages)
            if (PaletteViewModel.Score(name, query) >= 0 || code.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                list.Add(new("info", name, "", Prefs.Language == code ? mark : "", group, () => { UseLanguage(code); AboutOpen = true; }));
        return list;
    }

    /// <summary>The language changed: every text a view model made itself is made again.</summary>
    void Relocalize()
    {
        HeatChoices.Clear();
        foreach (double step in EngineModel.HeatLossSteps) HeatChoices.Add(new(HeatLabel(step), step, v => HeatLoss = v) { On = step == HeatLoss });
        RefreshTags();   // The tags' words
        foreach (var t in Tabs) t.Refresh();
        foreach (var r in UnitRowChoices) r.Refresh();
        Canvas.Relocalize();
        Ladder.Relocalize();
        RelocalizeFit();
        ShowLibrary();
        ShowOwnCounts();
        Entries.Relocalize();
        foreach (var vm in new ObservableObject[] { Entry, Jump, Bore, Synth, Group, Notes, CardExtra, Imports, BurnRate, Bnp1List, Palette, Library, Brass, Cases, Plan, Stock, Conditions, Spreads, Explorer, Downrange, Traces, Batch, Manual, YourData, GroupStats, FlatSpots, Learn, Lots, Insights, Barrel, Workup, Rifles, Bullets, Cast, RangeMode, Yours, PaperSheet, Typo, MoveIn, EditHistory, RangeHands, Handguns, Equipment, Weather, Optics, Privacy, SecondOpinion, Wildcat, BulletDrag, Checklists, Match, Suppressor, Find, Trust, Season, DbChange, Profiles, Transfer }.Concat(Assists)) Tell(vm);
        Bnp1List.Relocalize();
        Brass.Relocalize();
        Cases.Relocalize();
        Plan.Relocalize();
        Stock.Relocalize();
        Conditions.Relocalize();
        Equipment.Relocalize();
        Spreads.Relocalize();
        Explorer.Relocalize();
        Downrange.Relocalize();
        Lots.Relocalize();
        Insights.Relocalize();
        Weather.Relocalize();
        Barrel.Relocalize();
        Traces.Relocalize();
        Handguns.Relocalize();
        Find.Relocalize();
        Optics.Relocalize();
        Privacy.Relocalize();
        Transfer.Relocalize();
        Profiles.Relocalize();
        Batch.Relocalize();
        Manual.Relocalize();
        YourData.Relocalize();
        GroupStats.Relocalize();
        FlatSpots.Relocalize();
        Learn.Relocalize();
        Workup.Relocalize();
        RangeMode.Relocalize();
        PaperSheet.Relocalize();
        Rifles.Relocalize();
        Yours.Relocalize();
        Bullets.Relocalize();
        Typo.Relocalize();
        Trust.Relocalize();
        MoveIn.Relocalize();
        EditHistory.Relocalize();
        RangeHands.Relocalize();
        Cast.Relocalize();
        Tell(Lessons);
        Lessons.Relocalize();
        Access.Relocalize();
        SecondOpinion.Relocalize();
        Wildcat.Relocalize();
        BulletDrag.Relocalize();
        Checklists.Relocalize();
        Match.Relocalize();
        Suppressor.Relocalize();
        Season.Relocalize();
        DbChange.Relocalize();
        foreach (var row in Synth.Rows) Tell(row);
        Tell(this);
    }

    static readonly System.Reflection.MethodInfo Raise = typeof(ObservableObject).GetMethod("OnPropertyChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(System.ComponentModel.PropertyChangedEventArgs)])!;
    /// <summary>Tells a view model's views that every property may read differently.</summary>
    static void Tell(ObservableObject vm) => Raise.Invoke(vm, [new System.ComponentModel.PropertyChangedEventArgs(string.Empty)]);

    public Prefs Prefs { get; }
    public ReloadingDb Db { get; private set; }
    /// <summary>The user's own cartridges, bullets and powders: GMP's user database.</summary>
    public UserDb User { get; private set; }
    UserEntryCache _entryCache;
    UserFolderChoice _userChoice;
    /// <summary>The folder OGIVE_USERDB named when this shell was built: it wins, so Choose database… refuses.</summary>
    readonly string? _folderFixed;
    /// <summary>Gordon's Reloading Tool's own user folder, seeded from as GMP does (tests: a folder of their own).</summary>
    internal string? GrtUserFolder { get; set; }
    public Entry.EntryViewModel Entry { get; } = new();
    public Entries.EntriesViewModel Entries { get; } = new();
    /// <summary>13.18: Your entries' filters as left this run, and its "Remember my settings".</summary>
    public Entries.DbFilterPrefs DbFilters { get; } = new();
    public Jump.JumpViewModel Jump { get; } = new();
    public Bore.BoreViewModel Bore { get; } = new();
    /// <summary>GMP's five ★ assistants.</summary>
    public Assist.PcdViewModel AssistPcd { get; } = new();
    public Assist.ChargeViewModel AssistCharge { get; } = new();
    public Assist.StartPressureViewModel AssistStartPressure { get; } = new();
    public Assist.TempCoeffViewModel AssistTempCoeff { get; } = new();
    public Assist.TailViewModel AssistTail { get; } = new();
    IEnumerable<Assist.AssistSheet> Assists => [AssistPcd, AssistCharge, AssistStartPressure, AssistTempCoeff, AssistTail];
    public Synth.SynthViewModel Synth { get; } = new();
    public Group.GroupViewModel Group { get; } = new();
    /// <summary>The load's notebook sheet.</summary>
    public Notes.NotesViewModel Notes { get; } = new();
    /// <summary>The Brass sheet: the user's lots of cases, kept in a side file.</summary>
    public Brass.BrassViewModel Brass { get; } = new();
    /// <summary>The Test plan sheet: a printable range plan for the open load, kept in a side file.</summary>
    public Plan.PlanViewModel Plan { get; } = new();
    /// <summary>The Stock sheet: components on hand and the cost of a round, kept in a side file.</summary>
    public Stock.StockViewModel Stock { get; } = new();
    /// <summary>The Range days sheet: the conditions of days at the range, kept in a side file.</summary>
    public Conditions.ConditionsViewModel Conditions { get; } = new();
    public Spreads.SpreadsViewModel Spreads { get; } = new();
    public CardExtra.CardExtraViewModel CardExtra { get; } = new();
    public BurnRate.BurnRateViewModel BurnRate { get; } = new();
    public Bnp1List.Bnp1ListViewModel Bnp1List { get; } = new();
    public IShellHost? Host { get; set; }
    public CanvasViewModel Canvas { get; } = new();
    public LadderViewModel Ladder { get; } = new();
    public LibraryViewModel Library { get; } = new();
    public PaletteViewModel Palette { get; } = new();
    /// <summary>The open loads, in the order of the tab strip.</summary>
    public ObservableCollection<TabViewModel> Tabs { get; } = [];
    public TabViewModel? ActiveTab { get; private set; }
    /// <summary>The load shown: the active tab's.</summary>
    public LoadSession? Session => ActiveTab?.Session;
    public bool AnyChanged => Tabs.Any(t => t.Session.Changed);
    /// <summary>The display units: the all-switch, the Units panel's rows and the fields given their own unit
    /// (<see cref="UnitRows.Build"/>).</summary>
    public UnitSet Units => _unitSet ??= UnitRows.Build(Imperial, Prefs.UnitChoices, Prefs.UnitFields);
    UnitSet? _unitSet;
    /// <summary>GMP's engine settings every load is run with.</summary>
    public Grt.Engine.Settings Settings { get; private set; }
    /// <summary>Which of GMP's models the loads run with, and GMP's BNP1 powder store.</summary>
    public EngineModel Model { get; }
    /// <summary>GMP's steps for the BNP1 heat loss.</summary>
    public ObservableCollection<HeatChoice> HeatChoices { get; } = [];

    public static string Version => typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    public static bool Mac => OperatingSystem.IsMacOS();
    public static string Key(string k) => Mac ? "⌘" + k : "Ctrl+" + k;
    public static string ShiftKey(string k) => Mac ? "⇧⌘" + k : "Ctrl+Shift+" + k;
    public string PaletteKey => Key("K");
    public string VersionText => Loc.F("Shell.Version0", Version);
    /// <summary>Where the source code of this version is, said in About.</summary>
    public string SourceText => Loc.F("Release.Source0", Version);
    /// <summary>The licence line, naming this system's program (the licence files are beside Ogive.app on a Mac).</summary>
    public string LicenceText => Platform.ProgramName.In(Loc.T("Release.Licence"));

    /// <summary>The version of GMP whose engine runs inside this build (noted by the build from GMP's checkout).</summary>
    public static string EngineVersion { get; } = typeof(ShellViewModel).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false).OfType<System.Reflection.AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GmpVersion")?.Value ?? "";
    public string EngineText => EngineVersion.Length == 0 ? "" : Loc.F("About.Engine0", EngineVersion);

    // ── about: the database as it was found ──────────────────────────────────────────────────────────────────

    public bool HasDatabase => Db.Available;
    /// <summary>The database file or folder, by name; its whole path is the tooltip.</summary>
    public string DatabaseName => Db.Source is { Length: > 0 } source ? System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(source)) : "";
    public string DatabasePath => Db.Source ?? "";
    int[]? _counts;
    /// <summary>"Cartridges: 412 · Bullets: 3,100 · Powders: 280", counted once when the page first opens.</summary>
    public string DatabaseText
    {
        get
        {
            if (!Db.Available) return Loc.T(DatabaseLoading ? "Shell.OpeningTheDatabase" : "Shell.TheDatabaseOfGordonsReloading");
            _counts ??= UserEntries.Tables.Select(t => { try { return Db.Search(t, "", 1_000_000).Count(i => !i.IsUser); } catch (Exception) { return 0; } }).ToArray();
            return string.Join("  ·  ", UserEntries.Tables.Select((t, i) => Loc.F("Library.KindCount", Loc.T("Kinds." + t), _counts[i].ToString("N0", Loc.Culture))));
        }
    }
    [RelayCommand] void RevealDatabase() { if (DatabasePath.Length > 0) Reveal.InFolder(DatabasePath); }
    [RelayCommand] void ShortcutsFromAbout() { AboutOpen = false; ShowShortcuts(); }

    [ObservableProperty] Page _page = Page.Library;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _hasTabs;
    [ObservableProperty] bool _dropOpen;
    [ObservableProperty] bool _changed;
    [ObservableProperty] bool _imperial;
    [ObservableProperty] bool _dark;
    [ObservableProperty] bool _aboutOpen;
    [ObservableProperty] bool _shortcutsOpen;
    [ObservableProperty] bool _modelOpen;
    /// <summary>GMP's BNP1 model instead of the model of Gordon's Reloading Tool.</summary>
    [ObservableProperty] bool _bnp1;
    /// <summary>The share of the BNP1 model's heat loss that is used, 0 to 1 (GMP's Bnp1HeatLoss).</summary>
    [ObservableProperty] double _heatLoss = 1;
    /// <summary>The BNP1 model with its covolume term (GMP's Bnp1Covolume).</summary>
    [ObservableProperty] bool _covolume = true;
    /// <summary>GMP's "compare": with BNP1 on, the load also runs in the model of Gordon's Reloading Tool and its
    /// curve is drawn over BNP1's. Kept while BNP1 is off, used only while it is on.</summary>
    [ObservableProperty] bool _compare;
    [ObservableProperty] bool _toastOpen;
    [ObservableProperty] string _toast = "";
    [ObservableProperty] bool _confirmOpen;
    [ObservableProperty] string _confirmTitle = "";
    /// <summary>The question as a screen reader is told it: the title and the text in one.</summary>
    [ObservableProperty] string _confirmSpoken = "";
    [ObservableProperty] string _confirmText = "";
    [ObservableProperty] string _confirmPrimary = "";
    [ObservableProperty] string _confirmSecondary = "";

    public bool IsLibrary => Page == Page.Library;
    public bool IsCanvas => Page == Page.Canvas;
    public bool IsLadder => Page == Page.Ladder;
    public bool Metric => !Imperial;
    public bool Light => !Dark;
    public string ThemeIcon => Dark ? "sun" : "moon";
    /// <summary>Any overlay is open: a sheet, a question, Your entries, New entry, the tour, the search box, About,
    /// Shortcuts or the model panel. Nothing the user did not just ask for opens or changes the load under one.</summary>
    public bool AnyOverlay => Palette.IsOpen || AboutOpen || ConfirmOpen || Entry.IsOpen || Entries.IsOpen || Jump.IsOpen || Bore.IsOpen || Assists.Any(a => a.IsOpen) || Synth.IsOpen || Group.IsOpen || Notes.IsOpen || CardExtra.IsOpen || Imports.IsOpen || BurnRate.IsOpen || Bnp1List.IsOpen || Calib.IsOpen || AutoFit.IsOpen || Brass.IsOpen || Cases.IsOpen || Plan.IsOpen || Stock.IsOpen || Conditions.IsOpen || Spreads.IsOpen || Explorer.IsOpen || Downrange.IsOpen || Traces.IsOpen || Batch.IsOpen || Manual.IsOpen || YourData.IsOpen || GroupStats.IsOpen || FlatSpots.IsOpen || Learn.IsOpen || Lots.IsOpen || Insights.IsOpen || Barrel.IsOpen || Workup.IsOpen || Rifles.IsOpen || Bullets.IsOpen || Cast.IsOpen || RangeMode.IsOpen || Yours.IsOpen || PaperSheet.IsOpen || Typo.IsOpen || MoveIn.IsOpen || EditHistory.IsOpen || RangeHands.IsOpen || Handguns.IsOpen || Equipment.IsOpen || Weather.IsOpen || Lessons.IsOpen || Access.IsOpen || Optics.IsOpen || Privacy.IsOpen || SecondOpinion.IsOpen || Wildcat.IsOpen || BulletDrag.IsOpen || Checklists.IsOpen || Match.IsOpen || Suppressor.IsOpen || Find.IsOpen || Trust.IsOpen || Season.IsOpen || DbChange.IsOpen || Profiles.IsOpen || Transfer.IsOpen || ModelOpen || ShortcutsOpen || TourOpen || UpdateOpen;
    /// <summary>A sheet that holds the active load is open (the assistants, synthesis, shot groups, card extras,
    /// calibration, Auto Fit, burn rate, bore, primer jump). Such a sheet is modal, as GMP's dialogs and windows are: no
    /// tab switch, tab close, new, open, palette or undo/redo runs behind it, so what it writes is always the load shown.</summary>
    public bool SheetHoldsLoad => Assists.Any(a => a.IsOpen) || Synth.IsOpen || Group.IsOpen || Notes.IsOpen || CardExtra.IsOpen || Imports.IsOpen || Calib.IsOpen
        || AutoFit.IsOpen || BurnRate.IsOpen || Bnp1List.IsOpen || Bore.IsOpen || Jump.IsOpen || Brass.IsOpen || Cases.IsOpen || Plan.IsOpen || Stock.IsOpen || Conditions.IsOpen || Spreads.IsOpen || Explorer.IsOpen || Downrange.IsOpen || Traces.IsOpen || Batch.IsOpen || Manual.IsOpen || YourData.IsOpen || GroupStats.IsOpen || FlatSpots.IsOpen || Learn.IsOpen || Lots.IsOpen || Insights.IsOpen || Barrel.IsOpen || Workup.IsOpen || Rifles.IsOpen || Bullets.IsOpen || Cast.IsOpen || RangeMode.IsOpen || Yours.IsOpen || PaperSheet.IsOpen || Typo.IsOpen || MoveIn.IsOpen || EditHistory.IsOpen || RangeHands.IsOpen || Handguns.IsOpen || Equipment.IsOpen || Weather.IsOpen || Lessons.IsOpen || Access.IsOpen || Optics.IsOpen || Privacy.IsOpen || SecondOpinion.IsOpen || Wildcat.IsOpen || BulletDrag.IsOpen || Checklists.IsOpen || Match.IsOpen || Suppressor.IsOpen || Find.IsOpen || Trust.IsOpen || Season.IsOpen || DbChange.IsOpen || Profiles.IsOpen || Transfer.IsOpen;
    /// <summary>A sheet that holds the load, or New entry / Your entries, is open. New entry saves
    /// the load it was opened on, so no tab switch, new, open, close, undo, pin or handed-over file runs behind it.</summary>
    public bool HoldsLoadOrEntry => SheetHoldsLoad || Entry.IsOpen || Entries.IsOpen;
    public bool Gordon => !Bnp1;
    public bool NoCovolume => !Covolume;
    public bool NoCompare => !Compare;
    public string ModelName => Bnp1 ? Loc.T("W79Model.Kolbes") : Loc.T("W79Model.Gordons");   // GMP's model names
    public string ModelTip => Bnp1 ? Loc.T("Shell.TheLoadsRunWithGmps") : Loc.T("Shell.TheLoadsRunWithThe");
    public string ModelAbout => Bnp1
        ? Loc.T("Shell.GmpsBnp1ModelAPowder")
        : Loc.T("Shell.TheModelOfGordonsReloading");

    static string HeatLabel(double step) => step >= 1 ? Loc.T("Shell.Full") : step <= 0 ? Loc.T("Shell.None") : Loc.F("Common.Percent", (step * 100).ToString("0", Loc.Culture));

    partial void OnBnp1Changed(bool value)
    {
        OnPropertyChanged(nameof(Gordon));
        OnPropertyChanged(nameof(ModelName));
        OnPropertyChanged(nameof(ModelTip));
        OnPropertyChanged(nameof(ModelAbout));
        ModelChanged();
    }

    partial void OnHeatLossChanged(double value)
    {
        foreach (var c in HeatChoices) c.On = c.Value == value;
        ModelChanged();
    }

    partial void OnCompareChanged(bool value)
    {
        OnPropertyChanged(nameof(NoCompare));
        ModelChanged();
    }

    partial void OnCovolumeChanged(bool value)
    {
        OnPropertyChanged(nameof(NoCovolume));
        ModelChanged();
    }

    /// <summary>The model or one of its options changed: GMP's settings are built again (as its own app does), every
    /// open load runs with them, and what hangs off a result is worked out again. Pins stay as they were, so a pin
    /// taken before the switch compares the two models.</summary>
    /// <remarks>The app's model is the one kept in the settings; with
    /// <paramref name="fromPanel"/> the panel's values become it first. A tab with its own model ("This tab only") runs
    /// that model over the rebuilt settings (<see cref="SettingsOf"/>).</remarks>
    void ApplyModel(bool fromPanel = true)
    {
        if (fromPanel)
        {
            Prefs.Bnp1Model = Bnp1;
            Prefs.Bnp1HeatLoss = HeatLoss;
            Prefs.Bnp1Covolume = Covolume;
            Prefs.CompareGordon = Compare;
            Prefs.Save();
        }
        Settings = Model.Build(Prefs.Bnp1Model, EngineModel.HeatLoss(Prefs.Bnp1HeatLoss), Prefs.Bnp1Covolume, Prefs.CompareGordon, Prefs.HalfNodes);
        foreach (var tab in Tabs) tab.Session.Settings = SettingsOf(tab);
        if (ModelPerTab && ActiveTab is { } shown) Model.Store.SeedSettings = shown.Session.Settings;
        RefreshTags();
        RefreshAfterModel();
    }

    /// <summary>What hangs off a result is worked out again after a model change.</summary>
    void RefreshAfterModel()
    {
        if (Session == null) return;
        Canvas.RefreshBurnRate();
        Canvas.RefreshZonesSoon();
        if (Page == Page.Ladder) RefreshLadderSoon();
        if (Page == Page.Measured) Measure.Refresh();
    }

    partial void OnPageChanged(Page value)
    {
        CrashLog.Screen = value.ToString();
        if (_toastHere) CloseToast();
        OnPropertyChanged(nameof(IsLibrary));
        OnPropertyChanged(nameof(IsCanvas));
        OnPropertyChanged(nameof(IsLadder));
        PageChangedFit(value);
        if (value != Page.Library && ActiveTab is { } tab) tab.Page = value;
        if (value == Page.Ladder) Ladder.Refresh();
        if (value == Page.Library) { ShowLibrary(); ShowOwnCounts(); }
    }

    /// <summary>The all-switch changed: every row but the case capacity follows it.</summary>
    partial void OnImperialChanged(bool value)
    {
        Prefs.Imperial = value;
        Prefs.UnitChoices = Prefs.UnitChoices.Where(p => p.Key == UnitRows.Capacity).ToDictionary(p => p.Key, p => p.Value);
        Prefs.Save();
        UnitsChanged();
    }

    /// <summary>The units shown changed (the all-switch or one row): every place shows the new units.</summary>
    void UnitsChanged()
    {
        _unitSet = null;
        OnPropertyChanged(nameof(Metric));
        OnPropertyChanged(nameof(AllImperial));
        OnPropertyChanged(nameof(AllMetric));
        foreach (var r in UnitRowChoices) r.Refresh();
        OnPropertyChanged(nameof(FieldUnitCount));
        OnPropertyChanged(nameof(HasFieldUnits));
        OnPropertyChanged(nameof(FieldUnitsText));
        OnPropertyChanged(nameof(Units));
        Canvas.SetUnits(Units);
        Entries.SetUnits(Units);
        Ladder.SetUnits(Units);
        Brass.SetUnits(Units);
        Cases.SetUnits(Units);
        Plan.SetUnits(Units);
        Stock.SetUnits(Units);
        Conditions.SetUnits(Units);
        Equipment.SetUnits(Units);
        Spreads.SetUnits(Units);
        Explorer.SetUnits(Units);
        Downrange.SetUnits(Units);
        Lots.SetUnits(Units);
        Insights.SetUnits(Units);
        Weather.SetUnits(Units);
        Barrel.SetUnits(Units);
        Typo.SetUnits(Units);
        Trust.SetUnits(Units);
        Workup.SetUnits(Units);
        RangeMode.SetUnits(Units);
        Batch.SetUnits(Units);
        Manual.SetUnits(Units);
        PaperSheet.SetUnits(Units);
        Traces.SetUnits(Units);
        Handguns.SetUnits(Units);
        Find.SetUnits(Units);
        Optics.SetUnits(Units);
        Batch.SetUnits(Units);
        Manual.SetUnits(Units);
        YourData.SetUnits(Units);
        GroupStats.SetUnits(Units);
        FlatSpots.SetUnits(Units);
        Learn.SetUnits(Units);
        Rifles.SetUnits(Units);
        Bullets.SetUnits(Units);
        RangeHands.SetUnits(Units);
        Cast.SetUnits(Units);
        Lessons.SetUnits(Units);
        SecondOpinion.SetUnits(Units);
        Wildcat.SetUnits(Units);
        BulletDrag.SetUnits(Units);
        Match.SetUnits(Units);
        Suppressor.SetUnits(Units);
        Season.SetUnits(Units);
        DbChange.SetUnits(Units);
        UnitsChangedFit();
        ShowLibrary();
    }

    partial void OnDarkChanged(bool value)
    {
        OnPropertyChanged(nameof(Light));
        OnPropertyChanged(nameof(ThemeIcon));
        Prefs.Theme = _followed ? Design.SystemLook.Follow : value ? "dark" : "light";   // Following stays
        Prefs.Save();
        Host?.ApplyTheme(value);
        if (!_followed) ThemeSettingChanged?.Invoke();
    }

    // ── navigation and small switches ────────────────────────────────────────────────────────────────────────

    // The toolbar runs the command registry's commands (the places stay put while a sheet is open)
    [RelayCommand] void GoLibrary() => RunCommand("library");
    [RelayCommand] void GoCanvas() => RunCommand("canvas");
    [RelayCommand] void GoLadder() => RunCommand("ladder");
    /// <summary>A sheet, a question, the tour, About, the keyboard sheet or the model panel is open, so
    /// the top bar's places, About and the model pill do nothing (the search box is a way to them, so it does not
    /// count). Units and theme still work, as their keys do over a sheet.</summary>
    public bool PlacesShut => AnyOverlay && !Palette.IsOpen;
    [RelayCommand] void UseImperial() => SetAllUnits(true);
    [RelayCommand] void UseMetric() => SetAllUnits(false);
    [RelayCommand] public void ToggleUnits() => RunCommand("units");
    [RelayCommand] public void ToggleTheme() => RunCommand("theme");
    [RelayCommand] public void ToggleReduceMotion() => ReduceMotion = !ReduceMotion;

    /// <summary>Less motion: starts as the system has it, and is the user's own once they switch it.</summary>
    [ObservableProperty] bool _reduceMotion;
    public bool MotionOn => Design.Tokens.MotionAllowed && !ReduceMotion;

    partial void OnReduceMotionChanged(bool value)
    {
        if (!_systemMotion) { Prefs.ReduceMotion = value; Prefs.Save(); }
        Design.Tokens.Motion = MotionOn;
        Host?.ApplyMotion(MotionOn);
    }

    /// <summary>The system's answer, come back from <see cref="OsMotion.ReadAsync"/>: followed unless the user has
    /// made their own choice meanwhile. It is not the user's choice, so nothing is saved.</summary>
    internal void SystemMotion(bool reduced)
    {
        if (_disposed || Prefs.ReduceMotion != null) return;
        _systemMotion = true;
        try { ReduceMotion = reduced; }
        finally { _systemMotion = false; }
        Design.Tokens.Motion = MotionOn;
    }
    bool _systemMotion;
    [RelayCommand] void ShowAbout() { if (!PlacesShut) AboutOpen = true; }
    [RelayCommand] void CloseShortcuts() => ShortcutsOpen = false;
    [RelayCommand] public void ShowShortcuts()
    {
        // Not under a sheet, Your entries, New entry, a question or the tour, where it would open
        // hidden and Esc would close the sheet under it instead
        if (ConfirmOpen || TourOpen || SheetHoldsLoad || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        ShortcutsOpen = true;
    }
    /// <summary>The keyboard sheet's lines; read when it opens, so they follow the language.</summary>
    public IReadOnlyList<ShortcutGroup> ShortcutGroups => Shortcuts.Groups(Mac, Keys);
    public IReadOnlyList<ShortcutColumn> ShortcutColumns
    {
        // The lines the filter keeps; a group with none left is not drawn
        get { var g = ShortcutsShown; return [new([.. new[] { g[0], g[2] }.Where(x => x.Lines.Count > 0)]), new([.. new[] { g[1], g[3] }.Where(x => x.Lines.Count > 0)])]; }
    }
    [RelayCommand] void CloseAbout() => AboutOpen = false;

    // ---- the tour: shown once on the first start, and again from About or the search box ----

    /// <summary>Every stop in order. The tour walks the ones whose target is on screen (<see cref="TourDrop"/> takes
    /// out one that is not); the last, the search box, carries the note and ends the tour.</summary>
    public static readonly string[] TourAll = ["pick", "drag", "assist", "pin", "ladder", "measured", "card", "find"];
    List<string> _tourPlan = [..TourAll];
    int _tourDir = 1;
    Page _tourFrom = Page.Canvas;

    public int TourSteps => _tourPlan.Count;
    /// <summary>The step on screen, 1 to <see cref="TourSteps"/>; 0 when the tour is not running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TourOpen), nameof(TourLast), nameof(TourCanGoBack), nameof(TourTitle), nameof(TourText), nameof(TourCount), nameof(TourNextText), nameof(TourId), nameof(AnyOverlay))]
    int _tourStep;
    public bool TourOpen => TourStep > 0;
    public bool TourLast => TourStep == TourSteps;
    public bool TourCanGoBack => TourStep > 1;
    /// <summary>What the step points at: one of <see cref="TourAll"/>; empty when the tour is not running.</summary>
    public string TourId => TourStep > 0 && TourStep <= _tourPlan.Count ? _tourPlan[TourStep - 1] : "";
    public string TourCount => Loc.F("Tour.StepOf", TourStep, TourSteps);
    public string TourTitle => TourId switch
    {
        "pick" => Loc.T("Tour.PickTitle"),
        "drag" => Loc.T("Tour.DragTitle"),
        "assist" => Loc.T("Tour.AssistTitle"),
        "pin" => Loc.T("Tour.PinTitle"),
        "ladder" => Loc.T("Tour.LadderTitle"),
        "measured" => Loc.T("Tour.MeasuredTitle"),
        "card" => Loc.T("Tour.CardTitle"),
        "find" => Loc.F("Tour.FindTitle", Key("K")),
        _ => "",
    };
    public string TourText => TourId switch
    {
        "pick" => Loc.T("Tour.PickText"),
        "drag" => Loc.T("Tour.DragText"),
        "assist" => Loc.T("Tour.AssistText"),
        "pin" => Loc.F("Tour.PinText", Key("D")),
        "ladder" => Loc.T("Tour.LadderText"),
        "measured" => Loc.T("Tour.MeasuredText"),
        "card" => Loc.F("Tour.CardText", Key("P")),
        "find" => Loc.T("Tour.FindText") + " " + Loc.T("Tour.FindHelp"),   // And where the help is
        _ => "",
    };
    public string TourNextText => TourLast ? Loc.T("Tour.IUnderstand") : Loc.T("Tour.Next");

    /// <summary>The page a step is about. The tour only moves between pages; it never changes the load.</summary>
    static Page TourPageOf(string id) => id switch { "ladder" => Page.Ladder, "measured" => Page.Measured, _ => Page.Canvas };

    partial void OnTourStepChanged(int value)
    {
        if (value > 0 && TourId is { Length: > 0 } id) Page = TourPageOf(id);
    }

    /// <summary>Starts the tour on the canvas. With no load open it opens an empty one, so there is something to point at.</summary>
    [RelayCommand]
    public void StartTour()
    {
        if (ConfirmOpen || SheetHoldsLoad) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        _tourTab = null;
        if (Session == null) { AddTab(LoadSession.New(Settings, Post)); _tourTab = ActiveTab; }
        _tourPlan = [..TourAll];
        _tourDir = 1;
        _tourFrom = Page == Page.Library ? Page.Canvas : Page;
        TourStep = 0;
        TourStep = 1;
        OnPropertyChanged(nameof(TourSteps));
    }
    /// <summary>The first launch: the tour, once.</summary>
    public void FirstRun()
    {
        SayPrefsProblem();
        if (Prefs.TourDone) return;
        // An existing GMP or Gordon's Reloading Tool setup is offered first; the tour follows the wizard
        if (!ConfirmOpen && MoveInFirst()) return;
        // With damaged prefs the notice is open first; the tour starts once it is closed
        if (ConfirmOpen) _tourAfterNotice = true; else StartTour();
    }

    bool _tourAfterNotice;

    /// <summary>A preferences file that could not be used is said once, calmly, at the start.</summary>
    void SayPrefsProblem()
    {
        var problem = Prefs.Problem;
        Prefs.Problem = PrefsProblem.None;
        if (problem == PrefsProblem.Damaged)
            SayProblem(Loc.F("Shell.PrefsDamaged0", Prefs.BadCopy.Length > 0 ? System.IO.Path.GetFileName(Prefs.BadCopy) : System.IO.Path.GetFileName(Prefs.DefaultFile)));
        else if (problem == PrefsProblem.Unreadable) SayProblem(Loc.T("Shell.PrefsUnreadable"));
    }
    /// <summary>On. The last step only ends on its own button: "I understand".</summary>
    [RelayCommand]
    public void TourNext()
    {
        if (!TourOpen) return;
        if (!TourLast) { _tourDir = 1; TourStep++; return; }
        TourFinish();
    }
    [RelayCommand] public void TourBack() { if (TourStep > 1) { _tourDir = -1; TourStep--; } }
    /// <summary>Skips the steps, never the note: it goes to the last step.</summary>
    [RelayCommand] public void TourSkip() { if (TourOpen) { _tourDir = 1; TourStep = TourSteps; } }

    /// <summary>Ends the tour, remembers it was seen and goes back to the page it began on.</summary>
    public void TourFinish()
    {
        if (!TourOpen) return;
        TourStep = 0;
        // A tour that began with nothing open ends on Home ("Welcome to Ogive"); the empty load
        // it opened to point at goes again, unless it was changed
        var own = _tourTab;
        _tourTab = null;
        if (own != null && Tabs.Contains(own) && !own.Session.Changed)
        {
            _ = CloseTabAsync(own);
            Page = Page.Library;
        }
        else if (Session != null) Page = _tourFrom;
        if (!Prefs.TourDone) { Prefs.TourDone = true; Prefs.Save(); }
    }

    /// <summary>The empty load the tour opened because nothing was open, or null.</summary>
    TabViewModel? _tourTab;

    /// <summary>The window found nothing on screen for the current step: it is left out, and the tour goes on in the
    /// direction it was going (the steps are renumbered, so "3 of 7" stays true).</summary>
    public void TourDrop()
    {
        if (!TourOpen || TourLast) return;
        _tourPlan.RemoveAt(TourStep - 1);
        int step = _tourDir < 0 ? Math.Max(1, TourStep - 1) : TourStep;
        OnPropertyChanged(nameof(TourSteps));
        if (step != TourStep) { TourStep = step; return; }
        // the same number now means another stop, so what depends on it is announced by hand
        foreach (var n in new[] { nameof(TourLast), nameof(TourCanGoBack), nameof(TourTitle), nameof(TourText), nameof(TourCount), nameof(TourNextText), nameof(TourId) }) OnPropertyChanged(n);
        OnTourStepChanged(step);
    }
    [RelayCommand] void ShowModel() { if (PlacesShut && !ModelOpen) return; AboutOpen = false; ModelOpen = !ModelOpen; }
    [RelayCommand] void CloseModel() => ModelOpen = false;
    [RelayCommand] void UseGordon() => Bnp1 = false;
    [RelayCommand] void UseBnp1() => Bnp1 = true;
    [RelayCommand] void CovolumeOn() => Covolume = true;
    [RelayCommand] void CovolumeOff() => Covolume = false;
    [RelayCommand] void CompareOn() => Compare = true;
    [RelayCommand] void CompareOff() => Compare = false;

    /// <summary>GMP's Ctrl+Shift+B: the compare switch, only while BNP1 is on.</summary>
    public void ToggleCompare()
    {
        if (!Bnp1) { Say(Loc.T("Shell.ComparingWithGordonsReloadingTool")); return; }
        Compare = !Compare;
        Say(Compare ? Loc.T("Shell.TheDottedCurveIsThe") : Loc.T("Shell.ComparisonOff"));
    }
    [RelayCommand] void OpenPalette() { if (!Palette.IsOpen) RunCommand("palette"); }
    [RelayCommand] void Pin() => PinVariant();
    /// <summary>Makes the ladder's selected step the load's. A step at or over the limit is never one click: it asks
    /// first, and the answer that goes on is not the highlighted one.</summary>
    [RelayCommand] public async Task ApplyLadderStep()
    {
        // never behind an overlay (a grid cell's peer Invoke still reaches the page under Your entries or About)
        if (AnyOverlay) return;
        // the step is taken down before the question: what is applied afterwards is the step the question named,
        // never whatever is selected by then, and nothing at all when the ladder was run again meanwhile
        if (Ladder.TwoInputs)
        {
            if (Ladder.TwoWay.Picked() is not { } cell) return;
            if (cell.OverLimit)
            {
                var (t, q) = Ladder.TwoWay.OverLimitQuestion(cell);
                if (await ConfirmAsync(t, q, "", Loc.T("Ladder.SetItAnyway")) != "secondary") return;
            }
            if (Ladder.TwoWay.Apply(cell, cell.OverLimit)) Ladder.Refresh();
            return;
        }
        if (Ladder.Picked() is not { } step) return;
        if (step.OverLimit)
        {
            var (title, text) = Ladder.OverLimitQuestion(step);
            if (await ConfirmAsync(title, text, "", Loc.T("Ladder.SetItAnyway")) != "secondary") return;
        }
        if (Ladder.Apply(step, step.OverLimit)) Ladder.Refresh();
    }
    [RelayCommand] Task CopyLadder() => CopyLadderAsync();
    [RelayCommand] Task ExportLadder() => ExportLadderAsync();
    [RelayCommand] void AnswerPrimary() => Answer("primary");
    [RelayCommand] void AnswerSecondary() => Answer("secondary");
    [RelayCommand] void AnswerCancel() => Answer("cancel");

    public void ShowPalette(string scope = "")
    {
        // not over a sheet that holds the load, nor over Your entries or New entry: the search box is drawn under
        // them, and its items could reload the sheet and drop typed edits
        if (SheetHoldsLoad || Entries.IsOpen || Entry.IsOpen) return;
        AboutOpen = ModelOpen = false;
        Palette.Open(scope);
    }

    /// <summary>Escape: closes the top overlay. False when there was none.</summary>
    public bool Escape()
    {
        if (ConfirmOpen) { Answer("cancel"); return true; }
        if (TourOpen) { if (TourLast) TourFinish(); else TourSkip(); return true; }
        if (UpdateOpen) { UpdateOpen = false; return true; }   // Over every sheet
        if (Entry.IsOpen) { Entry.Close(); return true; }
        if (Entries.IsOpen) { _ = Entries.Close(); return true; }
        if (Jump.IsOpen) { Jump.Close(); return true; }
        if (Bore.IsOpen) { Bore.Close(); return true; }
        if (Assists.FirstOrDefault(a => a.IsOpen) is { } open) { open.Close(); return true; }
        if (Synth.IsOpen) { Synth.Close(); return true; }
        if (Group.IsOpen) { Group.Close(); return true; }
        if (Notes.IsOpen) { Notes.Close(); return true; }
        if (CardExtra.IsOpen) { CardExtra.Close(); return true; }
        if (Imports.IsOpen) { Imports.Close(); return true; }
        if (BurnRate.IsOpen) { BurnRate.Close(); return true; }
        if (Bnp1List.IsOpen) { if (!Bnp1List.BackFromAsk()) Bnp1List.Close(); return true; }
        if (Brass.IsOpen) { Brass.Close(); return true; }
        if (Cases.IsOpen) { Cases.Close(); return true; }
        if (Plan.IsOpen) { Plan.Close(); return true; }
        if (Stock.IsOpen) { Stock.Close(); return true; }
        if (Conditions.IsOpen) { Conditions.Close(); return true; }
        if (Equipment.IsOpen) { Equipment.Close(); return true; }
        if (Spreads.IsOpen) { Spreads.Close(); return true; }
        if (Explorer.IsOpen) { Explorer.Close(); return true; }
        if (Downrange.IsOpen) { Downrange.Close(); return true; }
        if (Lots.IsOpen) { Lots.Close(); return true; }
        if (Insights.IsOpen) { Insights.Close(); return true; }
        if (Weather.IsOpen) { Weather.Close(); return true; }
        if (Barrel.IsOpen) { Barrel.Close(); return true; }
        if (Typo.IsOpen) { Typo.Close(); return true; }
        if (Trust.IsOpen) { Trust.Close(); return true; }
        if (RangeMode.IsOpen) { RangeMode.Close(); return true; }
        if (PaperSheet.IsOpen) { PaperSheet.Close(); return true; }
        if (Workup.IsOpen) { Workup.Close(); return true; }
        if (Traces.IsOpen) { Traces.Close(); return true; }
        if (Handguns.IsOpen) { Handguns.Close(); return true; }
        if (Find.IsOpen) { Find.Close(); return true; }
        if (Optics.IsOpen) { Optics.Close(); return true; }
        if (Privacy.IsOpen) { Privacy.Close(); return true; }
        if (Transfer.IsOpen) { Transfer.Close(); return true; }
        if (Profiles.IsOpen) { Profiles.Close(); return true; }
        if (Batch.IsOpen) { Batch.Close(); return true; }
        if (Manual.IsOpen) { _ = Manual.TryClose(); return true; }   // A typed row is asked about
        if (YourData.IsOpen) { YourData.Close(); return true; }
        if (GroupStats.IsOpen) { GroupStats.Close(); return true; }
        if (FlatSpots.IsOpen) { FlatSpots.Close(); return true; }
        if (Learn.IsOpen) { if (!Learn.EscapeSearch()) Learn.Close(); return true; }   // A filled search box empties first
        if (Rifles.IsOpen) { Rifles.Close(); return true; }
        if (Bullets.IsOpen) { Bullets.Close(); return true; }
        if (Yours.IsOpen) { Yours.Close(); return true; }
        if (MoveIn.IsOpen) { MoveIn.Close(); return true; }
        if (EditHistory.IsOpen) { EditHistory.Close(); return true; }
        if (RangeHands.IsOpen) { RangeHands.Escape(); return true; }
        if (Cast.IsOpen) { Cast.Close(); return true; }
        if (Lessons.IsOpen) { Lessons.Close(); return true; }
        if (Access.IsOpen) { Access.Close(); return true; }
        if (SecondOpinion.IsOpen) { SecondOpinion.Close(); return true; }
        if (Wildcat.IsOpen) { Wildcat.Close(); return true; }
        if (BulletDrag.IsOpen) { BulletDrag.Close(); return true; }
        if (Checklists.IsOpen) { Checklists.Close(); return true; }
        if (Match.IsOpen) { Match.Close(); return true; }
        if (Suppressor.IsOpen) { Suppressor.Close(); return true; }
        if (Season.IsOpen) { Season.Close(); return true; }
        if (DbChange.IsOpen) { DbChange.Close(); return true; }
        if (EscapeFit()) return true;
        if (Palette.IsOpen) { Palette.Dismiss(); return true; }
        if (ShortcutsOpen) { if (!EscapeShortcutFilter()) ShortcutsOpen = false; return true; }   // A filled filter empties first
        if (Canvas.HasExplain) { Canvas.Explained = null; return true; }
        if (AboutOpen) { AboutOpen = false; return true; }
        if (ModelOpen) { ModelOpen = false; return true; }
        return false;
    }

    /// <summary>A short message at the foot of the window. It is read out (a polite live region in
    /// MainWindow), stays longer the longer it is (<see cref="ToastTime"/>), and waits while it is held: the pointer is
    /// on it or the window is not the active one (<see cref="ToastHeld"/>). Problems go to <see cref="SayProblem"/>.</summary>
    public void Say(string text) => Say(text, here: false);

    /// <summary>With <paramref name="here"/>, a message about the page shown, which goes when another page is.</summary>
    public void Say(string text, bool here)
    {
        _toastHere = here;
        _toastSaidHeld = ToastHeld;
        // open first, so the text lands in the automation tree; the same text again is cleared first, so it is a change
        // the live region reads out again
        ToastOpen = true;
        if (Toast == text) Toast = "";
        Toast = text;
        _toastTimer ??= new DispatcherTimer(DispatcherPriority.Background);
        _toastTimer.Tick -= ToastTick;
        _toastTimer.Tick += ToastTick;
        _toastTimer.Stop();
        _toastTimer.Interval = ToastTime(text);
        _toastTimer.Start();
    }

    void ToastTick(object? sender, EventArgs e)
    {
        if (ToastHeld) return;   // looked at, or the window is in the background: it waits
        CloseToast();
    }

    /// <summary>The message goes now (a click on it, its time is up, or its page is left).</summary>
    public void CloseToast()
    {
        _toastTimer?.Stop();
        ToastOpen = false;
    }

    /// <summary>How long a message stays: two and a half seconds, longer for a long one, five at most (it was
    /// four to ten).</summary>
    public static TimeSpan ToastTime(string text) => TimeSpan.FromSeconds(Math.Clamp(1.5 + 0.03 * text.Length, 2.5, 5));

    /// <summary>What is left of a message that was seen before it was held, once it is let go.</summary>
    internal static readonly TimeSpan ToastRest = TimeSpan.FromSeconds(1);

    bool _toastHere, _toastSaidHeld;

    /// <summary>The message is held open (the pointer is on it, or the window is in the background). Let go, it goes
    /// after <see cref="ToastRest"/>; one said while the window was in the background gets its full time.</summary>
    [ObservableProperty] bool _toastHeld;
    partial void OnToastHeldChanged(bool value)
    {
        if (value || !ToastOpen || _toastTimer == null) return;
        _toastTimer.Stop();
        _toastTimer.Interval = _toastSaidHeld ? ToastTime(Toast) : ToastRest;
        _toastSaidHeld = false;
        _toastTimer.Start();
    }

    /// <summary>A notice waiting for or showing in the question box. <see cref="Tick"/> is the text of a tick box under
    /// the text ("Don't show this again"); with it ticked when the box is closed, <see cref="TurnOff"/> runs.</summary>
    sealed record Notice(string Title, string Text, string? Report, string? Tick = null, Action? TurnOff = null);
    readonly List<Notice> _notices = [];
    Notice? _notice;

    /// <summary>A problem (a file that could not be saved, a database that could not be changed)
    /// is shown in the question box over everything, with only Close, until it is closed; never only in a message that
    /// fades. The system's own text, if any, is the details line, and goes to the log. One that comes while a question
    /// is open waits for it.</summary>
    public void SayProblem(string text, Exception? e = null) => SayProblem(text, e, null);

    /// <summary>As above; <paramref name="report"/> is the kept report of a caught bug, which the notice offers to show.</summary>
    public void SayProblem(string text, Exception? e, string? report)
    {
        if (e != null) Trouble.Log(text, e);
        _notices.Add(new(text, e == null ? "" : Trouble.Details(e), report));
        NextNotice();
    }

    static async Task RevealWhenAsked(Task<string> asked, string report)
    {
        if (await asked == "primary") Reveal.InFolder(File.Exists(report) ? report : Path.GetDirectoryName(report)!);
    }

    void NextNotice()
    {
        if (ConfirmOpen || _notices.Count == 0) return;
        var n = _notices[0];
        _notices.RemoveAt(0);
        // 1.1: a notice about a caught bug (the report of it was kept) offers the folder, as the crash notice does
        var asked = n.Report == null ? ConfirmAsync(n.Title, n.Text, "", "", Loc.T("About.Close"), tick: n.Tick)
            : ConfirmAsync(n.Title, n.Text, Loc.T("Shell.OpenCrashFolder"), "", Loc.T("About.Close"));
        _notice = n;
        if (n.Report is { } report) _ = RevealWhenAsked(asked, report);
    }

    public void PinVariant()
    {
        if (Session == null || HoldsLoadOrEntry) return;
        if (Canvas.Pins.Count >= 3) { Say(Loc.T("Shell.ThreeVariantsArePinnedRemove")); return; }
        if (Canvas.PinCurrent()) { Page = Page.Canvas; Say(Loc.T("Shell.PinnedChangeTheLoadAnd")); }
    }

    // ── the load ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens a session as a new tab and shows it.</summary>
    void AddTab(LoadSession session, Page page = Page.Canvas)
    {
        session.Bnp1Store = Model.Store;
        WatchNewLoad(session);   // A new load's picks
        var tab = new TabViewModel(session, t => Activate(t), t => _ = CloseTabAsync(t));
        NoteDisk(session);   // A save asks before writing over a file changed outside Ogive
        // With "This tab only" a load runs the model it remembers, else the panel's; with "All
        // load tabs" a remembered model is ignored
        if (ModelPerTab) Give(tab, LoadModel.Read(session.Doc.Snapshot()) ?? Choice, switched: false);
        tab.Refresh();
        Tabs.Add(tab);
        HasTabs = true;
        RefreshTags();
        Activate(tab, page);
    }

    /// <summary>Shows a tab's load. The tab left keeps its session, page and pins; nothing is closed.</summary>
    public void Activate(TabViewModel tab, Page? page = null)
    {
        if (!Tabs.Contains(tab)) return;
        if (ActiveTab != tab && SheetHoldsLoad) return;   // modal: the sheet's load stays the one shown
        if (ActiveTab != tab)
        {
            Leave();
            ActiveTab = tab;
            tab.IsActive = true;
            var session = tab.Session;
            session.Simulated += OnSimulated;
            session.InputsChanged += OnInputsChanged;
            Canvas.Attach(session, Units, tab.Pins);
            Ladder.Attach(session, Units);
            Measure.Attach(session, Units);
            FlatSpots.Refresh();
            ShowTab(tab);   // With "This tab only" the panel shows this tab's model
            HasLoad = true;
            OnPropertyChanged(nameof(Session));
            OnSimulated(session.Latest ?? session.RunNow());
        }
        Page = page ?? tab.Page;
        if (Page == Page.Ladder) Ladder.Refresh();
        ShowTitle();
    }

    /// <summary>Steps away from the active tab, keeping what it needs to come back as it was.</summary>
    void Leave()
    {
        if (ActiveTab is not { } old) return;
        old.Session.Simulated -= OnSimulated;
        old.Session.InputsChanged -= OnInputsChanged;
        old.Pins = Canvas.Pins.ToList();
        old.IsActive = false;
        ActiveTab = null;
    }

    /// <summary>Closes a tab, asking first when its load has unsaved changes. False when the user cancelled.</summary>
    public async Task<bool> CloseTabAsync(TabViewModel? tab = null)
    {
        tab ??= ActiveTab;
        if (tab == null || !Tabs.Contains(tab) || HoldsLoadOrEntry) return false;
        if (tab.Session.Changed && !_closeWithoutAsking.Contains(tab))   // A what-if kept or thrown away
        {
            Activate(tab, Page == Page.Library ? Page.Library : null);
            if (!await CanLeaveAsync(tab)) return false;
        }
        int index = Tabs.IndexOf(tab);
        if (index < 0) return false;
        bool wasActive = tab == ActiveTab;
        if (wasActive) Leave();
        Tabs.RemoveAt(index);
        ForgetWhatIfOf(tab.Session);
        tab.Session.Dispose();
        HasTabs = Tabs.Count > 0;
        RefreshTags();   // A tab went, so the others' model tags may change
        if (!wasActive) return true;
        if (Tabs.Count > 0) Activate(Tabs[Math.Min(index, Tabs.Count - 1)], Page == Page.Library ? Page.Library : null);
        else
        {
            Canvas.Attach(null, Units);
            Ladder.Attach(null, Units);
            Measure.Attach(null, Units);
            HasLoad = false;
            OnPropertyChanged(nameof(Session));
            Page = Page.Library;
            ShowTitle();
        }
        return true;
    }

    /// <summary>The next tab (by = 1) or the one before (by = -1), round the ends.</summary>
    public void StepTab(int by)
    {
        if (Tabs.Count < 2 || ActiveTab == null || HoldsLoadOrEntry) return;
        int i = ((Tabs.IndexOf(ActiveTab) + by) % Tabs.Count + Tabs.Count) % Tabs.Count;
        Activate(Tabs[i], Page == Page.Library ? Page.Canvas : null);
    }

    /// <summary>Moves a tab to another place in the strip.</summary>
    public void MoveTab(TabViewModel tab, int to)
    {
        int from = Tabs.IndexOf(tab);
        to = Math.Clamp(to, 0, Tabs.Count - 1);
        if (from >= 0 && from != to) Tabs.Move(from, to);
    }

    /// <summary>Moves the active tab one place left (-1) or right (1).</summary>
    public void NudgeTab(int by) { if (ActiveTab is { } t && !HoldsLoadOrEntry) MoveTab(t, Tabs.IndexOf(t) + by); }

    void OnSimulated(Simulation sim) { Canvas.Show(sim); TypoSimulated(sim); TrustSimulated(sim); }

    void OnInputsChanged(string section, string name)
    {
        Canvas.RefreshInputs();
        if (Grt.Core.Measured.IsMark(name)) { ShowTitle(); return; }   // A verify mark moves no number
        if (!(section == "propellant" && name == "mc")) Canvas.RefreshZonesSoon();
        ShowTitle();
        if (Page == Page.Ladder) RefreshLadderSoon();
        FlatSpots.Refresh();   // A measured sheet written by Groups, range mode or the Measured page
    }

    /// <summary>The ladder's table on the clipboard, tab-separated so it pastes into a spreadsheet as columns.</summary>
    public async Task CopyLadderAsync()
    {
        if (Ladder.Tabbed() is not { } text) { Say(Loc.T("Shell.NothingToCopyYet")); return; }
        if (Host == null) return;
        await Host.CopyTextAsync(text);
        Say(Loc.T("Shell.LadderTableCopied"));
    }

    /// <summary>The ladder's table as a CSV file.</summary>
    public async Task ExportLadderAsync()
    {
        if (Ladder.Csv() is not { } text || Session is not { } s) { Say(Loc.T("Shell.NothingToExportYet")); return; }
        if (Host == null) return;
        string name = Format.FileName(Loc.F("Ladder.ExportName", s.Title, Ladder.Title.ToLower(Loc.Culture))) + ".csv";
        if (await Host.PickSaveTableAsync(name) is not { } path) return;
        try
        {
            AtomicFile.WriteAllText(path, text, new System.Text.UTF8Encoding(true));   // GMP's way: the old file stays whole if this fails (I8)
            Say(Loc.F("Shell.Saved0", System.IO.Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SayProblem(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    /// <summary>The printable card of the load on screen; null while there is no result to print. With
    /// <paramref name="measurements"/> or <paramref name="shotGroup"/>, it carries the load's measurements summary or
    /// shot group when the load has them.</summary>
    public Features.Card.LoadCardModel? LoadCard(bool measurements = false, bool shotGroup = false, CardPick? pick = null)
    {
        if (Session is not { } s || s.Latest is not { HasNumbers: true } sim || !Canvas.HasResult) return null;
        var c = Canvas;
        var groups = c.Groups.Select(g => new Features.Card.CardGroup(g.Title.ToUpper(Loc.Culture), g.Name,
            g.Fields.Where(f => f.IsOpen).Select(f => new Features.Card.CardRow(f.Label, f.Text, f.UnitLabel)).ToList())).ToList();
        bool limit = sim.MaxAllowedBar > 0;
        return new()
        {
            Title = s.Title,
            Subtitle = string.Join("  ·  ", c.Groups.Where(g => g.HasName).Select(g => g.Name)),
            VelocityText = c.VelocityText, VelocityUnit = c.VelocityUnit, EnergyText = c.EnergyText,
            PressureText = c.PressureText, PressureUnit = c.PressureUnit,
            LimitText = limit ? Format.Pressure(sim.MaxAllowedBar, Units) : "–", HasLimit = limit,
            PercentText = limit ? c.PercentText : "–",
            LevelText = c.LevelText, LevelTone = c.LevelTone, LevelIcon = c.LevelIcon, Ratio = c.PressureRatio, Level = c.Level,
            ChargeText = c.ChargeText, ChargeUnit = c.ChargeUnit, FillText = c.FillText, BurntText = c.BurntText, BarrelTimeText = c.BarrelTimeText,
            // the load's own curves only: a pinned variant has no name on paper
            PressureChart = c.PressureChart with { Overlays = [] }, VelocityChart = c.VelocityChart with { Overlays = [] },
            PressureCaption = c.PressureChartCaption, VelocityCaption = c.VelocityChartCaption,
            Left = groups.Where((_, i) => i % 2 == 0).ToList(), Right = groups.Where((_, i) => i % 2 == 1).ToList(),
            ModelLine = Loc.T("Shell.Model") + ": " + (Bnp1 ? (c.ModelText.Length > 0 ? c.ModelText : Loc.T("W79Model.KolbesModel")) : "Gordon's"),
            MadeLine = "Ogive " + Version + "  ·  " + EngineText,
            DateText = DateTime.Now.ToString("d", Loc.Culture),
            Measurements = measurements ? CardExtras.Measurements(s.Doc, Units, pick) : null,
            ShotGroup = shotGroup ? CardExtras.ShotGroup(s.Doc, Units, pick) : null,
            Notes = pick?.Notes == true ? CardExtras.NotesFor(s.Doc) : null,
        };
    }

    /// <summary>Opens the card sheet: paper, what else goes on the card, then Save or Print. It carries the simulation
    /// stamp, the pressure limit and the share of it; it is a record of a simulation, not a recipe.</summary>
    [RelayCommand]
    public Task SaveCardAsync() => CardAsync(false);

    /// <summary>Prints the card: straight away on the remembered paper when the load has nothing extra to ask about
    /// (no measurements, shot groups or notes), else through the card sheet.</summary>
    public Task PrintCardAsync() => CardAsync(true);

    async Task CardAsync(bool direct)
    {
        if (ConfirmOpen || TourOpen || SheetHoldsLoad) return;
        if (LoadCard() is not { } card) { Say(Loc.T("Card.NothingYet")); return; }
        if (Host == null) return;
        // the measurements summary and the shot group: a tick box each, asked only when the load has them
        var charges = CardExtras.ChargeChoices(Session!.Doc, Units);
        var groupChoices = CardExtras.GroupChoices(Session.Doc);
        CardExtra.HasNotes = Ogive.Core.Notes.List(Session.Doc).Count > 0;
        bool measured = charges.Count > 0, grouped = groupChoices.Count > 0;
        var paper = Features.Card.CardPapers.Parse(Prefs.CardPaper);
        if (direct && !measured && !grouped && !CardExtra.HasNotes)   // notes are a tick box too
        {
            // A second Ctrl+P while the first card is still being made is not a second job
            if (!CardWork.IsCompleted) return;
            CardWork = PrintCardNow(card, paper);
            await CardWork;
            return;
        }
        CardExtra.Open(charges, groupChoices, paper, (m, g, pick, chosen, print) =>
        {
            Prefs.CardPaper = Features.Card.CardPapers.Key(chosen);
            Prefs.Save();
            if (!CardWork.IsCompleted) { Say(Loc.T("Card.StillWriting")); return; }
            if (LoadCard(m, g, pick) is not { } extra) return;
            CardWork = print ? PrintCardNow(extra, chosen) : SaveCardFileAsync(extra, chosen);
        }, (m, g, pick, _) => LoadCard(m, g, pick));
        await Task.CompletedTask;
    }

    /// <summary>The card save or print last started: a print asked for while it runs is ignored, and quitting waits for
    /// it, so a half-written file never takes the place of the user's old one (tests await it too).</summary>
    public Task CardWork { get; private set; } = Task.CompletedTask;

    async Task SaveCardFileAsync(Features.Card.LoadCardModel card, Features.Card.CardPaper paper)
    {
        if (Host == null) return;
        if (await Host.PickSaveCardAsync(Format.FileName(Loc.F("Card.FileName", card.Title)) + ".pdf") is not { } path) return;
        try
        {
            var host = Host;
            await Task.Run(() => host.SaveCard(card, path, paper));   // the file is written off the screen's thread
            Say(Loc.F("Shell.Saved0", System.IO.Path.GetFileName(path)));
        }
        // The work runs off the screen's thread and nothing else watches it, so every failure is
        // said here, as a notice in the user's language with the system's words in its details line
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem(Loc.F("Shell.CouldntSave0", CardTrouble(e)), e); }
    }

    /// <summary>Why a card could not be written: a file's trouble in its own words; anything else (the picture could not
    /// be made) is not the file being damaged, so it is "something unexpected".</summary>
    static string CardTrouble(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Security.SecurityException ? Trouble.Reason(e) : Loc.T("Common.Trouble.Other");

    /// <summary>Makes the card's PDF in a new temp folder of its own and hands it to the system: Windows prints it, the other
    /// platforms open it. The status line says which.</summary>
    async Task PrintCardNow(Features.Card.LoadCardModel card, Features.Card.CardPaper paper)
    {
        try
        {
            string path = Features.Card.CardPdf.PrintPath(Format.FileName(Loc.F("Card.FileName", card.Title)) + ".pdf");
            await Task.Run(() => Features.Card.CardPdf.Write(card, path, paper));   // off the screen's thread
            switch (Features.Card.CardPrinter.Print(path))
            {
                case Features.Card.PrintResult.Printed: Say(Loc.T("Card.SentToPrinter")); break;
                case Features.Card.PrintResult.Opened: Say(Loc.T("Card.OpenedToPrint")); break;
                default: SayProblem(Loc.T("Card.CouldNotPrint")); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem(Loc.F("Card.CouldNotPrint0", CardTrouble(e)), e); }
    }

    void RefreshLadderSoon()
    {
        _ladderTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(160), DispatcherPriority.Background, (_, _) => { _ladderTimer!.Stop(); Ladder.Refresh(); });
        _ladderTimer.Stop();
        _ladderTimer.Start();
    }

    void ShowTitle()
    {
        ActiveTab?.Refresh();
        Title = Session?.Title ?? "";
        Changed = Session?.Changed == true;
        OnPropertyChanged(nameof(IsWhatIf));
        OnPropertyChanged(nameof(WhatIfBanner));
    }

    void Remember(LoadSession? saved = null)
    {
        if ((saved ?? Session) is not { Path: not null } s) return;
        Prefs.Remember(Prefs.Card(s, s.Latest));
        Prefs.Save();
        RecentChanged?.Invoke();   // The taskbar's jump list
    }

    [RelayCommand]
    public async Task NewLoadAsync()
    {
        if (HoldsLoadOrEntry) return;
        AddTab(LoadSession.New(Settings, Post));
        _guiding = true;
        var made = Session;
        await WhileDatabaseOpens();
        // the user may have moved on while the database opened: the search box never opens over another tab or a sheet
        if (Session != made || AnyOverlay) return;
        if (Db.Available) ShowPalette("caliber");
        else Say(Loc.T("Shell.NewLoadWithoutADatabase"));
    }

    [RelayCommand]
    public async Task OpenAsync()
    {
        if (Host == null || HoldsLoadOrEntry) return;
        OpenPaths(await Host.PickOpenAsync());
    }

    [RelayCommand]
    public async Task OpenRecentAsync(string? path)
    {
        await Task.CompletedTask;
        if (path != null && !HoldsLoadOrEntry) OpenPath(path);
    }

    /// <summary>Opens several load files, each in its own tab (dropped on the window, or picked together). Returns
    /// how many opened.</summary>
    public int OpenPaths(IEnumerable<string> paths)
    {
        int opened = 0, failed = 0;
        string? bad = null;
        _openError = null;
        if (HoldsLoadOrEntry) return 0;
        _fresh = [];   // One note about values not verified yet, after the last of them
        try
        {
            foreach (var path in paths)
            {
                if (OpenPath(path, quiet: true)) opened++;
                else { failed++; bad ??= path; }
            }
        }
        finally { TellOpened(); }
        if (failed == 1) SayProblem(CouldntOpen(bad!, _openError), _openError);
        else if (failed > 1) SayProblem(Loc.F("Shell.FilesCouldntBeOpened", failed));
        return opened;
    }

    /// <summary>Opens a load file in a new tab, or shows its tab when it is open already. Says so when it can't be
    /// read; the loads that were open stay.</summary>
    public bool OpenPath(string path, Page page = Page.Canvas, bool quiet = false, bool tell = true)
    {
        if (_fresh != null) return OpenOne(path, page, quiet);   // inside OpenPaths: its one note comes after the last
        _fresh = [];
        try { return OpenOne(path, page, quiet); }
        finally { if (tell) TellOpened(); else _fresh = null; }
    }

    bool OpenOne(string path, Page page, bool quiet)
    {
        bool NotALoad()
        {
            _openError = null;
            if (!quiet) SayProblem(CouldntOpen(path, null));
            return false;
        }
        string full;
        try { full = System.IO.Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return NotALoad(); }   // no name, or one no system has
        try
        {
            if (Tabs.FirstOrDefault(t => t.Session.Path is { } p && string.Equals(System.IO.Path.GetFullPath(p), full, StringComparison.OrdinalIgnoreCase)) is { } open)
            {
                Activate(open, page);
                return true;
            }
            if (PlainFile.IsSomethingElse(full)) return NotALoad();   // a folder, a pipe, a device
            var opened = Loader(path);
            AddTab(opened, page);
            _fresh?.Add(opened);
            if (!DataRefused()) KeepVersion(opened, Core.Store.LoadHistory.HowOpened);   // The file as it was opened is the first version (not on a stick that cannot be written)
            Remember();
            return true;
        }
        catch (Exception e) when (Trouble.IsFileProblem(e))
        {
            Trouble.Log("open " + System.IO.Path.GetFileName(path), e);
            _openError = e;
            if (!quiet) SayProblem(CouldntOpen(path, e), e);
            return false;
        }
        // Anything else is a bug, in GMP's reader or in Ogive. It is not hidden as a bad file (it
        // is reported the way a crash is, with the same privacy rules), but it does not end the app and take the other
        // unsaved loads with it: this load does not open, the other tabs are not touched, Ogive keeps running.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("open " + System.IO.Path.GetFileName(path) + " (a bug)", e);
            string? report = CrashLog.WriteCaught(e, CrashFolder);
            _openError = e;
            if (!quiet) SayProblem(Loc.F("Shell.CouldntOpen0Because1", System.IO.Path.GetFileName(path), Loc.T("Common.Trouble.Other")), null, report);
            return false;
        }
    }

    Exception? _openError;

    /// <summary>What reads a load file into a session (GMP's reader). A seam for the tests: a reader bug is made by
    /// putting a reader here that throws what no bad file does.</summary>
    internal Func<string, LoadSession> Loader { get; set; }

    /// <summary>Where a caught error's report goes; null: beside the settings, as a crash's. A seam for the tests.</summary>
    internal string? CrashFolder { get; set; }

    /// <summary>Why a load could not be opened, in calm words: a file that is not a load says so; a file that is
    /// locked, gone or not allowed says that.</summary>
    static string CouldntOpen(string path, Exception? e)
    {
        string name = System.IO.Path.GetFileName(path);
        return e == null || Trouble.Kind(e) is "Damaged" or "Other"
            ? Loc.F("Shell.CouldntOpen0ItDoesnt", name)
            : Loc.F("Shell.CouldntOpen0Because1", name, Trouble.Reason(e));
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        if (Session is { } s) await SaveSessionAsync(s);
    }

    async Task SaveSessionAsync(LoadSession s)
    {
        if (s.WhatIfOf != null && !await SaveWhatIfAsync(s)) return;   // A scratch copy is kept, or saved as new
        if (s.Path == null) { await SaveSessionAsAsync(s); return; }
        if (await MayWriteOverAsync(s, s.Path) is { } path) Write(s, path);   // Never a silent overwrite
    }

    [RelayCommand]
    public async Task SaveAsAsync()
    {
        if (Session is { } s) await SaveSessionAsAsync(s);
    }

    async Task SaveSessionAsAsync(LoadSession s)
    {
        if (Host == null) return;
        if (await Host.PickSaveAsync(Format.FileName(s.Title) + ".grtload") is { } path) Write(s, path);
    }

    void Write(LoadSession s, string path)
    {
        Notes.Commit();   // a note typed in the open sheet is in the file
        // A full drive (and, from a stick, a read-only one) is said plainly before anything is written
        if (SaveRefused(path) is { Length: > 0 } why) { SayProblem(Loc.F("Shell.CouldntSave0", Loc.T(why))); return; }
        try
        {
            s.Save(path);
            Typo.Saved(s);   // Typo marks made while it had no file are written under its link now
            s.WhatIfOf = null;   // A scratch copy saved as new is a load of its own
            KeepVersion(s, Core.Store.LoadHistory.HowSaved);   // Every save is kept in the load history
            Remember(s);
            ShowTitle();
            Say(Loc.T("Shell.Saved"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SayProblem(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e);
        }
    }

    [RelayCommand] public void Undo() { if (!HoldsLoadOrEntry) Session?.Undo(); }
    [RelayCommand] public void Redo() { if (!HoldsLoadOrEntry) Session?.Redo(); }

    static void Post(Action a) => UiJobs.Post(a);

    // ── unsaved changes ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The app is closing and must ask first: a calibration fit is not saved, an entry in Your entries has
    /// edits in hand, a note is being typed (closing the sheets writes it, then the load is asked
    /// about), range mode holds shots not in the workups yet, or a load has changes.</summary>
    public bool MustAskToQuit => Calib.IsOpen && Calib.HasUnsavedFit || Entries.IsOpen && Entries.HasEditsToLose || AnyChanged
        || Notes.IsOpen && Notes.HasDraft || Brass.HasDraft || Plan.HasDraft || !Plan.Writing.IsCompleted || Stock.HasDraft || Conditions.HasDraft || Equipment.HasDraft || Spreads.HasDraft || Explorer.HasDraft || YourData.HasDraft || GroupStats.HasDraft || Rifles.HasDraft || Bullets.HasDraft || Cast.HasDraft || !Explorer.Writing.IsCompleted || !Explorer.TradeoffWriting.IsCompleted
        || Downrange.HasDraft || !Downrange.Writing.IsCompleted
        || Lots.HasDraft
        || Workup.HasDraft
        || RangeMode.IsOpen && RangeMode.PendingCount > 0   // Closing the sheets lands them, or range mode stays open and the quit stops
        || Weather.HasDraft
        || PaperSheet.HasDraft || !PaperSheet.Writing.IsCompleted
        || Traces.HasDraft
        || Handguns.HasDraft
        || Optics.HasDraft
        || Checklists.HasDraft || !Checklists.Writing.IsCompleted
        || !Batch.Writing.IsCompleted
        || Manual.HasDraft
        || Match.HasDraft
        || Suppressor.HasDraft
        || !Season.Writing.IsCompleted
        || !Spreads.DistributionWriting.IsCompleted
        || !CardWork.IsCompleted;   // A card being written is waited for even when the load is saved

    /// <summary>The app is closing: asks about an unsaved calibration fit (Close's own question) and an unsaved entry in
    /// Your entries, closes the sheets, then
    /// asks about every changed load. True when the app may quit.</summary>
    public async Task<bool> CanQuitAsync()
    {
        if (Calib.IsOpen && !await Calib.Close()) return false;
        if (Entries.IsOpen && !await Entries.MayLeaveAsync()) return false;
        // A card still being written is finished first (its file is moved into place whole)
        try { await CardWork; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Plan.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Spreads.DistributionWriting; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Explorer.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Explorer.TradeoffWriting; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Downrange.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await PaperSheet.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Checklists.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Batch.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { await Season.Writing; } catch (Exception e) when (e is not OutOfMemoryException) { }
        // A published load typed in Manual check is asked about (add it, close without it, or stay)
        if (Manual.IsOpen && !await Manual.TryClose()) return false;
        CloseSheets();
        // A side sheet whose box does not read, or whose write failed, keeps itself open on Close
        // (it has said why); the app does not quit over it and drop what was typed
        if (Brass.IsOpen || Plan.IsOpen || Stock.IsOpen || Conditions.IsOpen || Spreads.IsOpen || Explorer.IsOpen || Downrange.IsOpen || Traces.IsOpen || YourData.IsOpen || GroupStats.IsOpen || Lots.IsOpen || Workup.IsOpen || Rifles.IsOpen || Bullets.IsOpen || Cast.IsOpen || RangeMode.IsOpen || PaperSheet.IsOpen || Typo.IsOpen || Handguns.IsOpen || Equipment.IsOpen || Weather.IsOpen || Optics.IsOpen || Match.IsOpen || Suppressor.IsOpen) return false;
        return await CanLeaveAsync();
    }

    /// <summary>Closes every sheet that holds the load (nothing they hold is written).</summary>
    public void CloseSheets()
    {
        foreach (var a in Assists) if (a.IsOpen) a.Close();
        if (Synth.IsOpen) Synth.Close();
        if (Group.IsOpen) Group.Close();
        if (Notes.IsOpen) Notes.Close();
        if (CardExtra.IsOpen) CardExtra.Close();
        if (Imports.IsOpen) Imports.Close();
        if (AutoFit.IsOpen) AutoFit.Close();
        if (BurnRate.IsOpen) BurnRate.Close();
        if (Bnp1List.IsOpen) Bnp1List.Close();
        if (Bore.IsOpen) Bore.Close();
        if (Jump.IsOpen) Jump.Close();
        if (Brass.IsOpen) Brass.Close();
        if (Cases.IsOpen) Cases.Close();
        if (Plan.IsOpen) Plan.Close();
        if (Stock.IsOpen) Stock.Close();
        if (Conditions.IsOpen) Conditions.Close();
        if (Equipment.IsOpen) Equipment.Close();
        if (Spreads.IsOpen) Spreads.Close();
        if (Explorer.IsOpen) Explorer.Close();
        if (Downrange.IsOpen) Downrange.Close();
        if (Lots.IsOpen) Lots.Close();
        if (Insights.IsOpen) Insights.Close();
        if (Weather.IsOpen) Weather.Close();
        if (Barrel.IsOpen) Barrel.Close();
        if (Typo.IsOpen) Typo.Close();
        if (Trust.IsOpen) Trust.Close();
        if (Traces.IsOpen) Traces.Close();
        if (Handguns.IsOpen) Handguns.Close();
        if (Find.IsOpen) Find.Close();
        if (Optics.IsOpen) Optics.Close();
        if (Privacy.IsOpen) Privacy.Close();
        if (Transfer.IsOpen) Transfer.Close();
        if (Profiles.IsOpen) Profiles.Close();
        if (Batch.IsOpen || Batch.IsParked) Batch.Close();   // A run kept for the help stops too
        if (Manual.IsOpen) Manual.Close();
        if (YourData.IsOpen) YourData.Close();
        if (GroupStats.IsOpen) GroupStats.Close();
        if (FlatSpots.IsOpen) FlatSpots.Close();
        if (Learn.IsOpen) Learn.Close();
        // range mode lands its shots and goes back to the Workup guide, which closes next
        if (RangeMode.IsOpen) RangeMode.Close();
        if (Workup.IsOpen) Workup.Close();
        if (Rifles.IsOpen) Rifles.Close();
        if (Bullets.IsOpen) Bullets.Close();
        if (Cast.IsOpen) Cast.Close();
        if (PaperSheet.IsOpen) PaperSheet.Close();
        if (Yours.IsOpen) Yours.Close();
        if (MoveIn.IsOpen) MoveIn.Close();
        if (EditHistory.IsOpen) EditHistory.Close();
        if (RangeHands.IsOpen) RangeHands.Close();
        if (Lessons.IsOpen) Lessons.Close();
        if (Access.IsOpen) Access.Close();
        if (SecondOpinion.IsOpen) SecondOpinion.Close();
        if (Wildcat.IsOpen) Wildcat.Close();
        if (BulletDrag.IsOpen) BulletDrag.Close();
        if (Checklists.IsOpen) Checklists.Close();
        if (Match.IsOpen) Match.Close();
        if (Suppressor.IsOpen) Suppressor.Close();
        if (Season.IsOpen) Season.Close();
        if (DbChange.IsOpen) DbChange.Close();
    }

    /// <summary>Asks about every load with unsaved changes, one tab after the other (the app is closing). True when
    /// all may be left (saved, or the user chose to discard).</summary>
    public async Task<bool> CanLeaveAsync()
    {
        // A scratch copy first, so the load it is kept into is asked about after it
        foreach (var tab in Tabs.OrderBy(t => t.Session.WhatIfOf == null).ToList())
        {
            if (!Tabs.Contains(tab) || !tab.Session.Changed) continue;
            Activate(tab);
            if (!await CanLeaveAsync(tab)) return false;
        }
        return true;
    }

    /// <summary>Asks about one tab's unsaved changes (it is the active tab). True when it may be left.</summary>
    async Task<bool> CanLeaveAsync(TabViewModel tab)
    {
        var s = tab.Session;
        if (!s.Changed) return true;
        if (s.WhatIfOf != null) return await LeaveWhatIfAsync(s);   // Keep or Throw away
        var answer = await ConfirmAsync(Loc.F("Shell.SaveChangesTo0", s.Title), Loc.T("Shell.YourEditsToThisLoad"), Loc.T("Shell.Save"), Loc.T("Shell.Discard"));
        if (answer == "secondary") return true;
        if (answer != "primary") return false;
        await SaveSessionAsync(s);   // The tab asked about, even if a sheet kept another one shown
        return !s.Changed;
    }

    Task<string> ConfirmAsync(string title, string text, string primary, string secondary) => ConfirmAsync(title, text, primary, secondary, null);

    /// <summary><paramref name="cancel"/> names the button that goes back (Cancel when null), so a
    /// question has one way back, not Cancel and "Keep it" side by side; <paramref name="danger"/> draws the button
    /// that goes on in the danger colour (Delete, Remove, Discard).</summary>
    internal Task<string> ConfirmAsync(string title, string text, string primary, string secondary, string? cancel, bool danger = false, string? tick = null)
    {
        if (_notice is { } showing) { _notices.Insert(0, showing); _notice = null; }   // a question first; the notice comes back after it
        _confirm?.TrySetResult("cancel");
        _confirm = new();
        (ConfirmTitle, ConfirmText, ConfirmPrimary, ConfirmSecondary) = (title, text, primary, secondary);
        ConfirmCancelText = cancel ?? Loc.T("Bore.Cancel");
        ConfirmDanger = danger;
        ConfirmTick = tick ?? "";
        ConfirmTicked = false;
        ConfirmSpoken = text.Length > 0 ? $"{title}. {text}" : title;
        Palette.Close();
        ConfirmOpen = true;
        return _confirm.Task;
    }

    public void Answer(string which)
    {
        ConfirmOpen = false;
        if (ConfirmTicked && _notice?.TurnOff is { } turnOff) turnOff();   // "Don't show this again"
        _notice = null;
        var answered = _confirm;
        _confirm = null;
        answered?.TrySetResult(which);
        NextNotice();
        if (_tourAfterNotice && !ConfirmOpen) { _tourAfterNotice = false; StartTour(); }
    }

    /// <summary>The text of the tick box under the question's text ("Don't show this again"); empty: none.</summary>
    [ObservableProperty] string _confirmTick = "";
    public bool ConfirmHasTick => ConfirmTick.Length > 0;
    partial void OnConfirmTickChanged(string value) => OnPropertyChanged(nameof(ConfirmHasTick));
    [ObservableProperty] bool _confirmTicked;

    /// <summary>The label of the question's way back: Cancel, or the caller's own ("Keep it", "Back", Close).</summary>
    [ObservableProperty] string _confirmCancelText = "";
    /// <summary>The button that goes on deletes or drops something (danger colour).</summary>
    [ObservableProperty] bool _confirmDanger;

    // ── the palette's lines ──────────────────────────────────────────────────────────────────────────────────

    IReadOnlyList<PaletteItem> PaletteSource(string query, string scope)
    {
        if (scope == "language") return LanguageLines(query);
        if (scope.Length > 0) return DbLines(scope, query, 80, ScopeGroup(scope, query));
        var list = new List<PaletteItem>();
        list.AddRange(CommandLines(query));   // The command registry, typo-tolerant, recent commands first
        if (Tabs.Count > 1)
            list.AddRange(Tabs.Where(t => t != ActiveTab).Select(t => (t, score: PaletteViewModel.Score(Loc.F("Shell.SwitchTo", t.Title), query))).Where(x => x.score >= 0)
                .OrderBy(x => x.score).Take(query.Length == 0 ? 6 : 8)
                .Select(x => new PaletteItem("file", Loc.F("Shell.SwitchTo", x.t.Title), x.t.Session.Text("caliber", "CaliberName"), "Tab", Loc.T("Shell.OpenLoads"), () => Activate(x.t, Page.Canvas))));
        if (query.Length == 0) return list;
        foreach (var r in Prefs.Recent.Where(r => PaletteViewModel.Score(r.Title, query) >= 0 && File.Exists(r.Path)).Take(4))
            list.Add(new("file", r.Title, r.Caliber, Loc.T("Shell.Open"), Loc.T("Shell.RecentLoads"), () => _ = OpenRecentAsync(r.Path)));
        if (query.Length >= 2)
            foreach (var (table, group) in new[] { ("propellant", Loc.T("Kinds.propellant")), ("projectile", Loc.T("Kinds.projectile")), ("caliber", Loc.T("Kinds.caliber")) })
                list.AddRange(DbLines(table, query, 6, group));
        return list;
    }

    string ScopeGroup(string scope, string query) => scope switch
    {
        "caliber" => Loc.T("Kinds.caliber"),
        "propellant" => Loc.T("Kinds.propellant"),
        _ => BulletDiameterMm() is { } d && query.Length == 0 ? Loc.F("Shell.BulletsOf0", BulletDiameterText(d)) : Loc.T("Kinds.projectile"),
    };

    double? BulletDiameterMm()
    {
        if (Session is not { } s) return null;
        double d = s.GetBase(Fields.BulletDiameter);
        if (!(d > 0)) d = s.GetBase(Fields.GrooveDiameter);
        return d > 0 ? d * 1000 : null;
    }

    string BulletDiameterText(double mm)
    {
        var u = Units["Dbul", Quantity.Length];
        return $"{Format.In(mm / 1000, u)} {Format.Label(u)}";
    }

    /// <summary>The lines of one table: the user's own entries first (group "Your …"), then the library's.</summary>
    List<PaletteItem> DbLines(string table, string query, int limit, string group)
    {
        string icon = table switch { "caliber" => "cartridge", "projectile" => "bullet", _ => "powder" };
        string verb = Session == null ? Loc.T("Library.NewLoad") : Loc.T("Shell.Use");
        string yours = Loc.T("Kinds.Yours." + table);
        var lines = new List<PaletteItem>();
        // Favourites first, in a group of their own, and not again below
        var favourites = FavouriteLines(table, query);
        lines.AddRange(favourites.Take(limit).Select(f => Starrable(table, f.Item, new PaletteItem(icon, LineTitle(table, f.Item), LineSubtitle(table, f.Item), verb, Loc.T("Yours.FavouritesGroup"), () => PickFromDatabase(table, f.Item)))));
        foreach (var (items, title) in new[] { (Fitting(table, UserItems(table, query)), yours), (Fitting(table, LibraryItems(table, query, limit)), group) })
            lines.AddRange(items.Where(i => !IsFavouriteLine(table, i, favourites)).Take(limit).Select(i => Starrable(table, i, new PaletteItem(icon, LineTitle(table, i), LineSubtitle(table, i), verb, title, () => PickFromDatabase(table, i)))));
        return lines;
    }

    IReadOnlyList<DbItem> LibraryItems(string table, string query, int limit)
    {
        if (!Db.Available) return [];
        try { return Db.Search(table, query, table == "projectile" ? 2000 : limit); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return []; }
    }

    IReadOnlyList<DbItem> UserItems(string table, string query)
    {
        try { return User.Search(table, query); }
        catch (Exception e) when (UserEntries.IsFileError(e)) { return []; }
    }

    bool HasUserEntries(string table) => UserItems(table, "").Count > 0;

    /// <summary>Bullets that fit the load's bore first; all of them when none do.</summary>
    IReadOnlyList<DbItem> Fitting(string table, IReadOnlyList<DbItem> items)
    {
        if (table != "projectile" || BulletDiameterMm() is not { } mm) return items;
        var fit = items.Where(i => i.Bullet is { } b && Math.Abs(b.Diameter - mm) < 0.035).ToList();
        return fit.Count > 0 ? fit : items;
    }

    // ── the primer jump ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Shows the warning in front of the primer jump; ticking it as read and unlocking opens the input
    /// (GMP's flags in the load, one undo step).</summary>
    public void AskPrimerJump()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        Canvas.ShowAll = true;
        if (!PrimerJump.Locked(s.Doc)) { Say(Loc.T("Shell.ThePrimerJumpIsUnlocked")); return; }
        Jump.Open(!PrimerJump.StraightWall(s.Doc), s.Text("caliber", "CaliberName") is { Length: > 0 } n ? n : Loc.T("Jump.ThisCartridge"),
            () => { PrimerJump.Unlock(s.Doc); Say(Loc.T("Shell.PrimerJumpUnlockedItLowers")); });
    }

    /// <summary>Opens the bore cross-section calculator on the load (GMP's Aeff assistant).</summary>
    public void OpenBore()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        Bore.Open(s, Units);
    }

    /// <summary>Opens the assistant behind a field's ★ (GMP's): Pcd, propellant mass, initial pressure, temperature
    /// coefficients or tail. Each writes back through the session, one undo step.</summary>
    public void OpenAssist(FieldDef field)
    {
        if (Session is not { } s || Assist.Assistants.TitleKey(field) == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        foreach (var a in Assists) if (a.IsOpen) a.Close();
        if (field == Fields.BulkDensity) AssistPcd.Open(s, Units);
        else if (field == Fields.Charge) AssistCharge.Open(s, Units, s.Settings);   // The load's model
        else if (field == Fields.StartPressure) AssistStartPressure.Open(s, Units);
        else if (field == Fields.TailType) AssistTail.Open(s, Units);
        else AssistTempCoeff.Open(s, Units, s.Settings);
    }

    /// <summary>Opens powder synthesis on the load (GMP's parametric powder search).</summary>
    public void OpenSynth()
    {
        if (Session is not { } s || WaitForDatabase(OpenSynth)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        Synth.Open(s, s.Settings, PowderSynth.Rows(Db, User), Units);   // The load's model
    }

    /// <summary>Opens the load's shot groups (GMP's shot group sheets).</summary>
    public void OpenGroups()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        Group.Open(s, Units);
    }

    /// <summary>Opens the load's notes: the notes GMP keeps as note tabs, kept the same way.</summary>
    public void OpenNotes()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Page = Page.Canvas;
        Notes.Say = Say;
        Notes.Open(s);
    }

    /// <summary>A synthesis result as a new load: the load it was found for, with the found powder at the found
    /// charge, in a new tab. With <paramref name="keep"/>, the sheet that saves its powder to the user's database
    /// opens on it.</summary>
    void OpenSynthLoad(System.Xml.Linq.XDocument load, SynthHit hit, bool keep)
    {
        var doc = PowderSynth.LoadWith(load, hit);
        Synth.Close();
        AddTab(new LoadSession(doc, Settings, Post));
        Say(Loc.F("Synth.Opened", hit.Powder));
        if (keep) KeepEntry("propellant");
    }

    /// <summary>Opens the BNP1 burn-rate sheet for the load's powder (GMP's BNP1 base and Ba boxes).</summary>
    public void OpenBurnRate()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        if (s.Settings.Model != Grt.Engine.InteriorModel.Bnp1) { Say(Loc.T("Shell.TheBurnRateBelongsTo")); return; }
        if (Core.BurnRate.Powder(s.Doc) is null) { Say(Loc.T("Shell.ChooseAPowderFirst")); return; }
        Page = Page.Canvas;
        BurnRate.Open(s, Model.Store);
    }

    /// <summary>Opens the BNP1 powder list: every database powder BNP1 mode has values for, searchable.</summary>
    public void OpenBnp1List() => _ = OpenBnp1ListAsync();

    async Task OpenBnp1ListAsync()
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        if (s.Settings.Model != Grt.Engine.InteriorModel.Bnp1) { Say(Loc.T("Bnp1List.OnlyInBnp1")); return; }
        // The database still opening is waited for, so the list never says "no powders" for it
        if (DatabaseLoading)
        {
            await WhileDatabaseOpens();
            if (!ReferenceEquals(s, Session) || AnyOverlay || s.Settings.Model != Grt.Engine.InteriorModel.Bnp1) return;
        }
        var store = Model.Store;   // built off the UI thread: every database powder and the store for each
        var (db, user) = (Db, User);
        Core.Bnp1ListSource? source = null;
        Core.Bnp1ListSource Read() => Core.Bnp1Powders.Read(db, user, UserItems("propellant", ""), LibraryItems("propellant", "", 100_000));
        WireBnp1List(store, user, () => source, again =>
        {
            if (again || source is null) source = Read();
            return Core.Bnp1Powders.Rows(source, store, user);
        });
        Bnp1List.Open(s, () => Core.Bnp1Powders.Rows(source = Read(), store, user), () => Say(Loc.T("Bnp1List.NoPowders")));
    }

    /// <summary>What the Kolbe powders list writes with (GMP's store, the user's propellants) and asks with.</summary>
    void WireBnp1List(Grt.Core.Bnp1PowderStore store, Grt.Core.UserDb user, Func<Core.Bnp1ListSource?> source,
        Func<bool, IReadOnlyList<Core.Bnp1ListPowder>> reread)
    {
        Bnp1List.Store = store;
        Bnp1List.User = user;
        Bnp1List.Source = source;
        Bnp1List.Reread = reread;
        Bnp1List.Ask = async (title, text, yes, danger) => await ConfirmAsync(title, text, yes, "", null, danger) == "primary";
        Bnp1List.PickSave = name => Host?.PickSaveFileAsync(Loc.T(name.StartsWith("User ", StringComparison.Ordinal) ? "KolbeList.ExportUser" : "KolbeList.Export"), name, (Loc.T("Shell.CommaSeparatedValues"), "csv"))
            ?? Task.FromResult<string?>(null);
        Bnp1List.PickOpen = () => Host?.PickOpenFileAsync(Loc.T("KolbeList.Import"), Loc.T("Shell.CommaSeparatedValues"), "csv")
            ?? Task.FromResult<string?>(null);
        Bnp1List.Say = Say;
        Bnp1List.Changed = text =>
        {
            foreach (var tab in Tabs) tab.Session.Recompute();
            Canvas.RefreshBurnRate();
            Canvas.RefreshZonesSoon();
            if (Page == Page.Ladder) RefreshLadderSoon();
            if (text is not null) Say(text);
        };
    }

    /// <summary>The powder picked in the BNP1 list becomes the load's: GMP's database apply, in the list's undo step. False
    /// when it could not (the list says the rest).</summary>
    bool PickBnp1Powder(LoadSession s, DbItem item)
    {
        if (!ReferenceEquals(s, Session)) return false;
        try { s.ApplyFromDatabase(Db, "propellant", item); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException)
        {
            Say(Loc.T("Shell.ThatEntryCouldntBeRead"));
            return false;
        }
        TellNewLoad(s);
        return true;
    }

    // ── the user's own database ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens Your entries: the user's own cartridges, bullets and powders, to browse, edit and delete.
    /// When the sheet is open already with unsaved edits, it asks before they go.</summary>
    [RelayCommand]
    public async Task OpenEntries(string? table = null)
    {
        if (WaitForDatabase(() => _ = OpenEntries(table))) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        if (Entries.IsOpen && !await Entries.MayLeaveAsync()) return;
        Entries.Open(User, Units, string.IsNullOrEmpty(table) ? null : table, Db);
    }

    /// <summary>The search box's New entry: Your entries (asking first, as above), then a new entry in it.</summary>
    async Task NewEntryAsync()
    {
        await OpenEntries();
        if (Entries.IsOpen && !Entries.Dirty) await Entries.NewCommand.ExecuteAsync(null);
    }

    /// <summary>Says where the entries come from, in the Your entries sheet.</summary>
    void ShowSource()
    {
        Entries.SourceText = Loc.F("Library.Source." + _userChoice.Source, _userChoice.Folder);
        Entries.SourceFolder = _userChoice.Folder;
        Entries.SourceSkipped = _userChoice.SkippedChoice is { } gone ? Loc.F("Library.Skipped", gone) : "";
    }

    /// <summary>"Choose database…": asks for the folder of a GMP somewhere else and uses its entries from now on.</summary>
    [RelayCommand]
    public async Task ChooseDatabaseAsync()
    {
        if (Host == null || !await Entries.MayLeaveAsync()) return;
        if (await Host.PickFolderAsync(Loc.T("Library.ChooseTitle")) is not { } picked) return;
        UseDatabase(picked);
    }

    /// <summary>Uses the user entries of the GMP in a folder (its user folder, or a GMP folder with a portable
    /// <c>UserData</c>) and remembers the choice. A folder with no GMP database is refused, with a message, and
    /// nothing changes. The library and the BNP1 powders follow the next time Ogive starts.</summary>
    public bool UseDatabase(string picked)
    {
        if (_folderFixed is { } fixedFolder)
        {
            Say(Loc.F("Sturdy.FolderFixed", fixedFolder));   // OGIVE_USERDB wins at every start: nothing is remembered
            return false;
        }
        if (UserFolders.Resolve(picked) is not { } folder)
        {
            Say(Loc.F("Library.NoDatabaseIn", picked));
            return false;
        }
        Prefs.ChosenDatabase = picked;
        Prefs.Save();
        _userChoice = new(folder, UserFolderSource.Chosen);
        UserFolders.Seed(_userChoice, GrtUserFolder);   // an empty UserData of a GMP folder: GMP's first run, as GMP would do it
        User = new UserDb(folder);
        _entryCache = new UserEntryCache(User);
        ShowSource();
        ShowOwnCounts();
        Canvas.ShowEntryStates();
        if (Entries.IsOpen) Entries.Open(User, Units, null, Db);
        Say(Loc.F("Library.Using0", folder));
        return true;
    }

    /// <summary>How many entries of their own the user has, for the Library page.</summary>
    void ShowOwnCounts()
    {
        var parts = new List<string>();
        foreach (string table in UserEntries.Tables)
        {
            int n;
            try { n = User.Entries(table).Count; }
            catch (Exception e) when (UserEntries.IsFileError(e)) { n = 0; }
            parts.Add(Loc.F("Library.KindCount", Loc.T("Kinds." + table), n));
        }
        Library.OwnText = string.Join("  ·  ", parts);
    }

    /// <summary>Opens the sheet that saves the load's cartridge, bullet or powder to the user's database.</summary>
    public void KeepEntry(string table)
    {
        if (Session is not { } s) return;
        var (maker, name, lot) = UserEntries.Names(table, s.Doc);
        Palette.Close();
        _entryFor = s;   // Save stores this load, whatever tab is shown by then
        Entry.Open(table, maker, name, lot);
    }

    LoadSession? _entryFor;
    /// <summary>The load the New entry sheet saves from, while it is open (tests).</summary>
    internal LoadSession? EntryFor => _entryFor;

    /// <summary>The Org. of that load's cartridge: of two entries of one name, the sheet means the load's own.</summary>
    string EntryOrg(string table) => _entryFor is { } s ? UserEntries.Org(table, s.Doc) : "";

    void SaveEntry(string table, string maker, string name, string lot)
    {
        if (_entryFor is not { } s || !Tabs.Any(t => t.Session == s)) return;
        try
        {
            bool had = UserEntries.Find(User, table, maker, name, lot, EntryOrg(table)) != null;
            var stored = UserEntries.Save(User, Db, table, s.Doc, maker, name, lot);
            string kept = stored.Get(DbEntry.NameColumn(table));
            Say(had ? Loc.F("Shell.Updated0InYourDatabase", kept) : Loc.F("Shell.Saved0ToYourDatabase", kept));
        }
        catch (ArgumentException e) { SayProblem(Loc.F("Shell.CouldntSaveToYourDatabase", e.Message)); }   // Ogive's own words
        catch (Exception e) when (UserEntries.IsFileError(e))
        {
            SayProblem(Loc.F("Shell.CouldntSaveToYourDatabase", Trouble.Reason(e)), e);
        }
        Canvas.RefreshInputs();
        ShowTitle();
    }

    /// <summary>Removes the user's entry of these names, after asking: a removed entry can't be brought back.</summary>
    public async Task RemoveEntryAsync(string table, string maker, string name, string lot, string org = "")
    {
        var answer = await ConfirmAsync(Loc.F("Shell.Remove0FromYourDatabase", name.Trim()),
            Loc.T("Shell.EntryDeleted"),
            Loc.T("Shell.Remove"), "", Loc.T("Shell.KeepIt"), danger: true);
        if (answer != "primary") return;
        try
        {
            Say(UserEntries.Delete(User, table, maker, name, lot, org)
                ? Loc.F("Shell.Removed0FromYourDatabase", name.Trim())
                : Loc.T("Shell.ThatEntryIsNoLonger"));
        }
        catch (Exception e) when (UserEntries.IsFileError(e)) { SayProblem(Loc.F("Shell.CouldntChangeYourDatabase0", Trouble.Reason(e)), e); }
        Canvas.ShowEntryStates();
    }

    static string LineTitle(string table, DbItem i) =>
        table == "caliber" ? i.Name : string.Join(" ", new[] { i.Maker, i.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));

    string LineSubtitle(string table, DbItem i)
    {
        if (table == "caliber") return string.Join("  ·  ", new[] { i.Maker, i.LotId }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (table == "projectile" && i.Bullet is { } b)
        {
            var mu = Units["mp", Quantity.Mass];
            var parts = new List<string>();
            if (b.Grain > 0) parts.Add($"{Format.In(UnitCatalog.Grain.ToBase(b.Grain), mu, mu.Symbol == "grain" ? 1 : 2)} {Format.Label(mu)}");
            if (b.Diameter > 0) parts.Add(BulletDiameterText(b.Diameter));
            if (b.G1 > 0) parts.Add($"G1 {b.G1Text}");
            return string.Join("  ·  ", parts);
        }
        if (i.User != null && !string.IsNullOrWhiteSpace(i.LotId)) return Loc.F("Shell.Lot", i.LotId.Trim());
        return "";
    }

    void PickFromDatabase(string table, DbItem item)
    {
        if (Session == null) { AddTab(LoadSession.New(Settings, Post)); _guiding = true; }
        var picked = Session!;
        try { picked.ApplyFromDatabase(Db, table, item); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException)
        {
            Say(Loc.T("Shell.ThatEntryCouldntBeRead"));
            return;
        }
        if (Page == Page.Library) Page = Page.Canvas;
        var next = _guiding ? Canvas.Groups.FirstOrDefault(g => g.CanPick && !g.HasName) : null;
        if (next != null) ShowPalette(next.Table);
        else
        {
            if (_guiding) Say(Loc.T("Shell.NowSetTheChargeDrag"));
            _guiding = false;
        }
        TellNewLoad(picked);
    }

    public void Dispose()
    {
        _disposed = true;
        // a started DispatcherTimer is held by the dispatcher until it stops, and through its handler so is the shell
        _toastTimer?.Stop();
        StopUpdateTimer();
        StopEditing();   // This run's drafts go on a clean quit
        _ladderTimer?.Stop();
        Canvas.StopTimers();
        Loc.Changed -= _languageTold;
        Prefs.SaveFailed -= PrefsNotSaved;
        YourData.Flush();   // A version still being kept is written before the app goes
        Leave();
        foreach (var t in Tabs) t.Session.Dispose();
        Tabs.Clear();
        Db.Dispose();
    }
}

/// <summary>One step of the BNP1 heat loss in the model panel.</summary>
public sealed partial class HeatChoice(string label, double value, Action<double> pick) : ObservableObject
{
    public string Label { get; } = label;
    public double Value { get; } = value;
    [ObservableProperty] bool _on;
    [RelayCommand] void Pick() => pick(Value);
}
