using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using EquipStore = Ogive.Core.Store.Equipment;

namespace Ogive.Features.Equipment;

/// <summary>The Equipment sheet. Five regions over one side file (equipment.json, <see cref="SideStore"/>):
/// scales and their check-weight log with a drift chart and a "check your scale" reminder; powder thrower tests (N throws,
/// GMP's mean, SD and ES, and what that spread costs in velocity through the model, a model estimate); two
/// chronographs on the same shots (offset and agreement); die and press settings per cartridge; upkeep tasks counted in
/// rounds. Every change is one step of the sheet's own undo and is written at once, a box when it is left. Reminders only:
/// nothing anywhere waits on them.</summary>
public sealed partial class EquipmentViewModel : ObservableObject
{
    public const string ScaleTab = "scale", ThrowerTab = "thrower", ChronoTab = "chrono", DiesTab = "dies", UpkeepTab = "upkeep";

    SideBook<EquipmentFile>? _book;
    readonly Dictionary<string, string> _selected = [];
    readonly Dictionary<string, TabDef> _defs;
    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _run;
    McResult? _cost;
    string _costFor = "";
    bool _writeFailed;

    sealed record TabDef(string Id, IReadOnlyList<IEquipSpec> Specs, Func<EquipmentFile, IReadOnlyList<object>> Ordered,
        Func<object, string> IdOf, Func<object, (string Title, string Detail, bool Due)> Row, Func<EquipmentFile, string> Add,
        Action<EquipmentFile, string> Delete);

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new record's date and the scale's reminder (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none): the thrower cost runs on it, a new die set takes its cartridge.</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Runs the thrower cost's Monte Carlo (tests run it on their own thread).</summary>
    public Func<Func<McResult>, Task<McResult>> RunWork { get; set; } = work => Task.Run(work);

    public IReadOnlyList<EquipTab> Tabs { get; } =
    [
        new(ScaleTab, "Equip.Tab.Scale"), new(ThrowerTab, "Equip.Tab.Thrower"), new(ChronoTab, "Equip.Tab.Chrono"),
        new(DiesTab, "Equip.Tab.Dies"), new(UpkeepTab, "Equip.Tab.Upkeep"),
    ];

    public ObservableCollection<EquipRow> Rows { get; } = [];
    public ObservableCollection<EquipField> Fields { get; } = [];
    public ObservableCollection<CheckRow> Checks { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _tab = ScaleTab;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoRows))] bool _hasRows;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReminder))] string _reminder = "";

    // scale
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CheckDateBad))] string _checkDateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CheckReadBad))] string _checkReadText = "";
    [ObservableProperty] string _scaleState = "";
    [ObservableProperty] bool _scaleRemind;
    [ObservableProperty] string _driftSummary = "";
    [ObservableProperty] double[]? _drifts;
    [ObservableProperty] double _driftTolerance;
    [ObservableProperty] bool _hasChecks;
    [ObservableProperty] bool _hasDrifts;

    // thrower
    [ObservableProperty] bool _hasThrowStats;
    [ObservableProperty] string _throwCount = "";
    [ObservableProperty] string _throwMean = "";
    [ObservableProperty] string _throwSd = "";
    [ObservableProperty] string _throwEs = "";
    [ObservableProperty] string _throwRange = "";
    [ObservableProperty] bool _running;
    [ObservableProperty] bool _canRun;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty] string _runWhat = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";
    [ObservableProperty] bool _hasCost;
    [ObservableProperty] string _costVelocitySd = "";
    [ObservableProperty] string _costVelocityEs = "";
    [ObservableProperty] string _costVelocityRange = "";
    [ObservableProperty] string _costPressureSd = "";
    [ObservableProperty] string _costHeader = "";
    [ObservableProperty] string _costNote = "";
    [ObservableProperty] string _modelNote = "";

    // chronographs
    [ObservableProperty] bool _hasAgreement;
    [ObservableProperty] string _agreePairs = "";
    [ObservableProperty] string _agreeOffset = "";
    [ObservableProperty] string _agreeSd = "";
    [ObservableProperty] string _agreeLimits = "";
    [ObservableProperty] string _agreeA = "";
    [ObservableProperty] string _agreeB = "";
    [ObservableProperty] string _agreeHeaderA = "";
    [ObservableProperty] string _agreeHeaderB = "";
    [ObservableProperty] string _agreeNote = "";

    // upkeep
    [ObservableProperty] string _upkeepState = "";
    [ObservableProperty] bool _upkeepDue;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AddRoundsBad))] string _addRoundsText = "";

    public bool NoRows => !HasRows;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasReminder => Reminder.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool IsScaleTab => Tab == ScaleTab;
    public bool IsThrowerTab => Tab == ThrowerTab;
    public bool IsChronoTab => Tab == ChronoTab;
    public bool IsDiesTab => Tab == DiesTab;
    public bool IsUpkeepTab => Tab == UpkeepTab;
    public string NewText => Loc.T(Tab switch
    {
        ScaleTab => "Equip.Scale.New", ThrowerTab => "Equip.Throw.New", ChronoTab => "Equip.Chrono.New", DiesTab => "Equip.Dies.New", _ => "Equip.Upkeep.New",
    });
    public string EmptyText => Loc.T(Tab switch
    {
        ScaleTab => "Equip.Scale.Empty", ThrowerTab => "Equip.Throw.Empty", ChronoTab => "Equip.Chrono.Empty", DiesTab => "Equip.Dies.Empty", _ => "Equip.Upkeep.Empty",
    });
    public string TabIntro => Loc.T(Tab switch
    {
        ScaleTab => "Equip.Scale.Intro", ThrowerTab => "Equip.Throw.Intro", ChronoTab => "Equip.Chrono.Intro", DiesTab => "Equip.Dies.Intro", _ => "Equip.Upkeep.Intro",
    });
    public string MassUnit => Format.Label(Mass);
    public string SpeedUnit => Format.Label(Speed);
    public string PressureUnit => Format.Label(_units.Result(Quantity.Pressure));
    public string DateHint => Loc.F("Equip.DateHint", EntryDates.Example(Loc.Culture));
    public bool CheckDateBad => !EquipSpecs.DateReads(CheckDateText);
    public bool CheckReadBad => CheckReadText.Trim().Length > 0 && EquipSpecs.Read(CheckReadText, Mass, EquipStore.MassOk) == null;
    public bool AddRoundsBad => AddRoundsText.Trim().Length > 0 && EquipSpecs.ReadWhole(AddRoundsText, n => n is >= 1 and <= EquipStore.RoundsMax) == null;
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public EquipmentFile? Data => _book?.Data;
    public string SelectedId => _selected.GetValueOrDefault(Tab, "");
    /// <summary>The thrower cost shown now (tests).</summary>
    public McResult? Cost => _cost;
    public event Action? Reloaded;

    UnitDef Mass => Format.ChargeUnit(_units);
    UnitDef Speed => _units.Result(Quantity.Velocity);

    public EquipmentViewModel()
    {
        Tabs[0].On = true;
        _defs = new TabDef[] { ScaleDef(), ThrowerDef(), ChronoDef(), DiesDef(), UpkeepDef() }.ToDictionary(d => d.Id);
    }

    // ── the regions' records and boxes ──────────────────────────────────────────────────────────────────────────

    static IReadOnlyList<object> Objects<T>(IEnumerable<T> list) where T : class => list.Cast<object>().ToList();
    string ShowDate(string stored) => EntryDates.Show(stored, Loc.Culture);
    string Dated(string stored) => ShowDate(stored) is { Length: > 0 } d && d.Trim().Length > 0 ? d : Loc.T("Equip.NoDate");
    static string Named(string name, string fallbackKey) => name.Trim().Length > 0 ? name.Trim() : Loc.T(fallbackKey);
    string Today_() => EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));

    EquipSpec<T> Text<T>(string id, string key, Func<T, string> get, Action<T, string> set, bool multi = false) where T : class =>
        new(id, key, get, set, multi: multi);
    EquipSpec<T> Date<T>(string id, Func<T, string> get, Action<T, string> set) where T : class =>
        new(id, "Equip.Date", r => ShowDate(get(r)), (r, t) => set(r, EquipSpecs.DateStore(t)), EquipSpecs.DateReads, hint: () => DateHint);
    EquipSpec<T> MassBox<T>(string id, string key, Func<T, double?> get, Action<T, double?> set, Func<double, bool> ok) where T : class =>
        new(id, key, r => get(r) is { } v ? EquipSpecs.Box(v, Mass) : "", (r, t) => set(r, t.Trim().Length == 0 ? null : EquipSpecs.Read(t, Mass, ok)),
            t => t.Trim().Length == 0 || EquipSpecs.Read(t, Mass, ok) != null, () => MassUnit);
    EquipSpec<T> WholeBox<T>(string id, string key, Func<T, int?> get, Action<T, int?> set, Func<int, bool> ok, string unitKey) where T : class =>
        new(id, key, r => EquipSpecs.Whole(get(r)), (r, t) => set(r, t.Trim().Length == 0 ? null : EquipSpecs.ReadWhole(t, ok)),
            t => t.Trim().Length == 0 || EquipSpecs.ReadWhole(t, ok) != null, () => Loc.T(unitKey));

    TabDef ScaleDef() => new(ScaleTab,
        [
            Text<ScaleRecord>("name", "Equip.Scale.Name", s => s.Name, (s, t) => s.Name = t),
            MassBox<ScaleRecord>("check", "Equip.Scale.CheckWeight", s => s.CheckKg, (s, v) => s.CheckKg = v, EquipStore.MassOk),
            WholeBox<ScaleRecord>("every", "Equip.Scale.Every", s => s.EveryDays, (s, v) => s.EveryDays = v, EquipStore.DaysOk, "Equip.Days"),
            MassBox<ScaleRecord>("tolerance", "Equip.Scale.Tolerance", s => s.ToleranceKg, (s, v) => s.ToleranceKg = v, EquipStore.ToleranceOk),
        ],
        f => Objects(f.Scales),
        r => ((ScaleRecord)r).Id,
        r =>
        {
            var s = (ScaleRecord)r;
            var st = EquipmentMath.State(s, Today());
            string detail = s.CheckKg is { } kg ? $"{EquipSpecs.Box(kg, Mass)} {MassUnit}" : "";
            if (st.DaysSince is { } d) detail = string.Join(" · ", new[] { detail, Loc.F("Equip.Scale.DaysAgo", Format.Number(d, 0)) }.Where(x => x.Length > 0));
            return (Named(s.Name, "Equip.Scale.Unnamed"), detail, st.Remind);
        },
        f =>
        {
            var s = new ScaleRecord { Id = EquipStore.NewId(), EveryDays = 30 };
            f.Scales.Add(s);
            return s.Id;
        },
        (f, id) => f.Scales.RemoveAll(s => s.Id == id));

    TabDef ThrowerDef() => new(ThrowerTab,
        [
            Date<ThrowTest>("date", t => t.Date, (t, v) => t.Date = v),
            Text<ThrowTest>("thrower", "Equip.Throw.Thrower", t => t.Thrower, (t, v) => t.Thrower = v),
            Text<ThrowTest>("setting", "Equip.Throw.Setting", t => t.Setting, (t, v) => t.Setting = v),
            Text<ThrowTest>("powder", "Equip.Throw.Powder", t => t.Powder, (t, v) => t.Powder = v),
            new EquipSpec<ThrowTest>("throws", "Equip.Throw.Throws",
                t => string.Join("\n", t.ThrowsKg.Select(kg => EquipSpecs.Box(kg, Mass))),
                (t, text) => t.ThrowsKg = EquipSpecs.LinesOf(text).Where(l => l.Trim().Length > 0)
                    .Select(l => EquipSpecs.Read(l, Mass, EquipStore.MassOk)).OfType<double>().ToList(),
                text => EquipSpecs.ListReads(text, Mass, EquipStore.MassOk, gaps: false), () => MassUnit, multi: true, numbers: true,
                hint: () => Loc.T("Equip.OnePerLine")),
            Text<ThrowTest>("note", "Equip.Note", t => t.Note, (t, v) => t.Note = v, multi: true),
        ],
        f => Objects(EquipStore.Newest(f.Throws, t => t.Date)),
        r => ((ThrowTest)r).Id,
        r =>
        {
            var t = (ThrowTest)r;
            string title = string.Join(" · ", new[] { t.Thrower.Trim(), t.Setting.Trim() }.Where(x => x.Length > 0));
            string detail = string.Join(" · ", new[] { ShowDate(t.Date), t.ThrowsKg.Count > 0 ? Loc.F("Equip.Throw.Count", Format.Number(t.ThrowsKg.Count, 0)) : "" }
                .Where(x => x.Trim().Length > 0));
            return (title.Length > 0 ? title : Loc.T("Equip.Throw.Unnamed"), detail, false);
        },
        f =>
        {
            var t = new ThrowTest { Id = EquipStore.NewId(), Date = Today_() };
            if (CurrentLoad() is { } s) t.Powder = LoadLinks.IdentityOf(s).Powder;
            f.Throws.Add(t);
            return t.Id;
        },
        (f, id) => f.Throws.RemoveAll(t => t.Id == id));

    EquipSpec<ChronoPair> Readings(string id, string key, bool a) => new(id, key,
        c =>
        {
            var vals = c.Shots.Select(s => a ? s.A : s.B).ToList();
            while (vals.Count > 0 && vals[^1] == null) vals.RemoveAt(vals.Count - 1);
            return string.Join("\n", vals.Select(v => v is { } ms ? EquipSpecs.Box(ms, Speed) : "-"));
        },
        (c, text) =>
        {
            var lines = EquipSpecs.LinesOf(text);
            int n = Math.Max(lines.Count, c.Shots.Count);
            for (int i = 0; i < n; i++)
            {
                if (i >= c.Shots.Count) c.Shots.Add(new ChronoShot());
                double? v = i < lines.Count && !EquipSpecs.Missed(lines[i]) ? EquipSpecs.Read(lines[i], Speed, EquipStore.SpeedOk) : null;
                if (a) c.Shots[i].A = v; else c.Shots[i].B = v;
            }
            EquipStore.TrimShots(c);
        },
        text => EquipSpecs.ListReads(text, Speed, EquipStore.SpeedOk, gaps: true), () => SpeedUnit, multi: true, numbers: true,
        hint: () => Loc.T("Equip.Chrono.LinesHint"));

    TabDef ChronoDef() => new(ChronoTab,
        [
            Date<ChronoPair>("date", c => c.Date, (c, v) => c.Date = v),
            Text<ChronoPair>("nameA", "Equip.Chrono.NameA", c => c.NameA, (c, v) => c.NameA = v),
            Text<ChronoPair>("nameB", "Equip.Chrono.NameB", c => c.NameB, (c, v) => c.NameB = v),
            Readings("a", "Equip.Chrono.ReadA", true),
            Readings("b", "Equip.Chrono.ReadB", false),
            Text<ChronoPair>("note", "Equip.Note", c => c.Note, (c, v) => c.Note = v, multi: true),
        ],
        f => Objects(EquipStore.Newest(f.Chronos, c => c.Date)),
        r => ((ChronoPair)r).Id,
        r =>
        {
            var c = (ChronoPair)r;
            string title = string.Join(" / ", new[] { Named(c.NameA, "Equip.Chrono.A"), Named(c.NameB, "Equip.Chrono.B") });
            string detail = string.Join(" · ", new[] { ShowDate(c.Date), c.Shots.Count > 0 ? Loc.F("Equip.Chrono.Shots", Format.Number(c.Shots.Count, 0)) : "" }
                .Where(x => x.Trim().Length > 0));
            return (title, detail, false);
        },
        f =>
        {
            var c = new ChronoPair { Id = EquipStore.NewId(), Date = Today_() };
            f.Chronos.Add(c);
            return c.Id;
        },
        (f, id) => f.Chronos.RemoveAll(c => c.Id == id));

    TabDef DiesDef() => new(DiesTab,
        [
            Text<DieSet>("cartridge", "Equip.Dies.Cartridge", d => d.Cartridge, (d, v) => d.Cartridge = v),
            Text<DieSet>("press", "Equip.Dies.Press", d => d.Press, (d, v) => d.Press = v),
            Text<DieSet>("holder", "Equip.Dies.ShellHolder", d => d.ShellHolder, (d, v) => d.ShellHolder = v),
            Text<DieSet>("sizer", "Equip.Dies.SizerDie", d => d.SizerDie, (d, v) => d.SizerDie = v),
            Text<DieSet>("sizerRing", "Equip.Dies.SizerRing", d => d.SizerRing, (d, v) => d.SizerRing = v),
            Text<DieSet>("seater", "Equip.Dies.SeaterDie", d => d.SeaterDie, (d, v) => d.SeaterDie = v),
            Text<DieSet>("seaterRing", "Equip.Dies.SeaterRing", d => d.SeaterRing, (d, v) => d.SeaterRing = v),
            Text<DieSet>("seaterSetting", "Equip.Dies.SeaterSetting", d => d.SeaterSetting, (d, v) => d.SeaterSetting = v),
            Text<DieSet>("notes", "Equip.Note", d => d.Notes, (d, v) => d.Notes = v, multi: true),
        ],
        f => Objects(f.Dies.OrderBy(d => d.Cartridge, StringComparer.CurrentCultureIgnoreCase)),
        r => ((DieSet)r).Id,
        r =>
        {
            var d = (DieSet)r;
            return (Named(d.Cartridge, "Equip.Dies.Unnamed"), string.Join(" · ", new[] { d.Press.Trim(), d.SizerDie.Trim() }.Where(x => x.Length > 0)), false);
        },
        f =>
        {
            var d = new DieSet { Id = EquipStore.NewId() };
            if (CurrentLoad() is { } s) d.Cartridge = LoadLinks.IdentityOf(s).Caliber;
            f.Dies.Add(d);
            return d.Id;
        },
        (f, id) => f.Dies.RemoveAll(d => d.Id == id));

    TabDef UpkeepDef() => new(UpkeepTab,
        [
            Text<UpkeepTask>("what", "Equip.Upkeep.What", u => u.What, (u, v) => u.What = v),
            Text<UpkeepTask>("task", "Equip.Upkeep.Task", u => u.Task, (u, v) => u.Task = v),
            WholeBox<UpkeepTask>("every", "Equip.Upkeep.Every", u => u.Every, (u, v) => u.Every = v, EquipStore.EveryOk, "Equip.Rounds"),
            new EquipSpec<UpkeepTask>("rounds", "Equip.Upkeep.Count", u => EquipSpecs.Whole(u.Rounds),
                (u, t) => { u.Rounds = EquipSpecs.ReadWhole(t, EquipStore.RoundsOk) ?? 0; u.DoneAt = Math.Min(u.DoneAt, u.Rounds); },
                t => t.Trim().Length == 0 || EquipSpecs.ReadWhole(t, EquipStore.RoundsOk) != null, () => Loc.T("Equip.Rounds")),
            Text<UpkeepTask>("notes", "Equip.Note", u => u.Notes, (u, v) => u.Notes = v, multi: true),
        ],
        f => Objects(f.Upkeep.OrderBy(u => u.What, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Task, StringComparer.CurrentCultureIgnoreCase)),
        r => ((UpkeepTask)r).Id,
        r =>
        {
            var u = (UpkeepTask)r;
            var st = EquipmentMath.State(u);
            string title = string.Join(" · ", new[] { u.What.Trim(), u.Task.Trim() }.Where(x => x.Length > 0));
            string detail = st.Left is { } left
                ? left > 0 ? Loc.F("Equip.Upkeep.Left", Format.Number(left, 0)) : Loc.T("Equip.Upkeep.DueShort")
                : Loc.F("Equip.Upkeep.Since", Format.Number(st.Since, 0));
            return (title.Length > 0 ? title : Loc.T("Equip.Upkeep.Unnamed"), detail, st.Due);
        },
        f =>
        {
            var u = new UpkeepTask { Id = EquipStore.NewId() };
            f.Upkeep.Add(u);
            return u.Id;
        },
        (f, id) => f.Upkeep.RemoveAll(u => u.Id == id));

    // ── opening, closing ─────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units, string? tab = null)
    {
        _units = units;
        UnitsChanged();
        if (_book == null)
        {
            _book = EquipStore.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        IsOpen = true;
        if (tab != null && tab != Tab && _defs.ContainsKey(tab)) Tab = tab;   // OnTabChanged reloads
        else Reload(rebuild: true);
    }

    [RelayCommand]
    public void Close()
    {
        // a box that does not read keeps the sheet open, marked; a write that failed closes it (as Range days)
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _run?.Cancel();
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        foreach (var n in new[] { nameof(NewText), nameof(EmptyText), nameof(TabIntro), nameof(DateHint) }) OnPropertyChanged(n);
        if (IsOpen) { Commit(); Reload(rebuild: true); }
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitsChanged();
        if (IsOpen) Reload(rebuild: true);
    }

    void UnitsChanged()
    {
        foreach (var n in new[] { nameof(MassUnit), nameof(SpeedUnit), nameof(PressureUnit), nameof(CheckReadBad) }) OnPropertyChanged(n);
    }

    partial void OnTabChanged(string? oldValue, string newValue)
    {
        foreach (var t in Tabs) t.On = t.Id == newValue;
        foreach (var n in new[] { nameof(IsScaleTab), nameof(IsThrowerTab), nameof(IsChronoTab), nameof(IsDiesTab), nameof(IsUpkeepTab),
                     nameof(NewText), nameof(EmptyText), nameof(TabIntro), nameof(SelectedId) })
            OnPropertyChanged(n);
        if (IsOpen) Reload(rebuild: true);
    }

    [RelayCommand]
    public void ChooseTab(EquipTab tab)
    {
        if (tab.Id == Tab) return;
        if (!Commit() && !_writeFailed) return;   // a box that does not read stays on screen, marked
        Tab = tab.Id;
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && Fields.Any(f => f.Changed);

    /// <summary>Writes the boxes that were changed as one undo step; the sheet calls it as a box is left. A box that does
    /// not read is not written and stays marked; an emptied box clears. True when written or nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        var def = _defs[Tab];
        string id = SelectedId;
        var changed = Fields.Where(f => f.Changed).ToList();
        var good = changed.Where(f => f.Spec.Reads(f.Text)).Select(f => (f.Spec, Text: EquipSpecs.Norm(f.Text, f.Multi))).ToList();
        bool ok = good.Count == changed.Count;
        var typed = Fields.ToDictionary(f => f.Id, f => f.Text);
        bool done = good.Count == 0 || Change(f =>
        {
            if (def.Ordered(f).FirstOrDefault(r => def.IdOf(r) == id) is not { } r) return;
            foreach (var (spec, text) in good) spec.Apply(r, text);
        });
        if (done && ok) return true;
        // a refused write, or a box that does not read: what was typed stays
        foreach (var f in Fields) if (typed.TryGetValue(f.Id, out var t)) f.Text = t;
        if (!done) _writeFailed = true;
        return false;
    }

    bool Change(Action<EquipmentFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Equip.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(rebuild: false);
        return done;
    }

    void Reload(bool rebuild)
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var def = _defs[Tab];
        var ordered = def.Ordered(f);
        string sel = SelectedId;
        if (ordered.All(r => def.IdOf(r) != sel)) _selected[Tab] = sel = ordered.Count > 0 ? def.IdOf(ordered[0]) : "";
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (ordered.All(r => def.IdOf(r) != Rows[i].Id)) Rows.RemoveAt(i);
        for (int i = 0; i < ordered.Count; i++)
        {
            string rid = def.IdOf(ordered[i]);
            int at = -1;
            for (int j = 0; j < Rows.Count; j++) if (Rows[j].Id == rid) { at = j; break; }
            EquipRow row;
            if (at < 0) Rows.Insert(i, row = new EquipRow(rid));
            else { row = Rows[at]; if (at != i) Rows.Move(at, i); }
            var (title, detail, due) = def.Row(ordered[i]);
            (row.Title, row.Detail, row.Due, row.On) = (title, detail, due, rid == sel);
        }
        HasRows = ordered.Count > 0;
        var record = ordered.FirstOrDefault(r => def.IdOf(r) == sel);
        HasSelected = record != null;
        if (rebuild || Fields.Count != def.Specs.Count || Fields.Select(x => x.Id).Where((x, i) => def.Specs[i].Id != x).Any())
        {
            Fields.Clear();
            foreach (var spec in def.Specs) Fields.Add(new EquipField(spec));
        }
        foreach (var field in Fields)
        {
            field.Stored = record != null ? field.Spec.Show(record) : "";
            field.Text = field.Stored;
            field.Relocalize();
        }
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        var (scales, tasks) = EquipmentMath.Reminders(f, Today());
        Reminder = scales + tasks == 0 ? "" : Loc.F("Equip.Reminder", Format.Number(scales, 0), Format.Number(tasks, 0));
        ShowScale(record as ScaleRecord);
        ShowThrows(record as ThrowTest);
        ShowAgreement(record as ChronoPair);
        ShowUpkeep(record as UpkeepTask);
        Reloaded?.Invoke();
    }

    // ── scale ────────────────────────────────────────────────────────────────────────────────────────────────

    void ShowScale(ScaleRecord? s)
    {
        Checks.Clear();
        if (s == null)
        {
            (ScaleState, DriftSummary, ScaleRemind, HasChecks, HasDrifts, Drifts, DriftTolerance) = ("", "", false, false, false, null, 0);
            return;
        }
        if (CheckDateText.Trim().Length == 0 || !IsScaleTab) CheckDateText = ShowDate(Today_());
        foreach (var c in EquipStore.Oldest(s).Reverse())
        {
            double? drift = EquipmentMath.Drift(s, c);
            bool off = drift is { } d && s.ToleranceKg is { } tol && Math.Abs(d) > tol + 1e-12;
            Checks.Add(new CheckRow(c.Id, Dated(c.Date), c.ReadKg is { } kg ? $"{EquipSpecs.Box(kg, Mass)} {MassUnit}" : "",
                drift is { } x ? Loc.F("Equip.Scale.DriftOf", SignedMass(x), MassUnit) : "", off));
        }
        HasChecks = Checks.Count > 0;
        var drifts = EquipmentMath.Drifts(s);
        HasDrifts = drifts.Count > 0;
        Drifts = drifts.Select(d => Mass.FromBase(d) - Mass.FromBase(0)).ToArray();
        DriftTolerance = s.ToleranceKg is { } t ? t / Mass.Factor : 0;
        var st = EquipmentMath.State(s, Today());
        ScaleRemind = st.Remind;
        var parts = new List<string>();
        if (st.NeverChecked) parts.Add(Loc.T("Equip.Scale.Never"));
        else
        {
            if (st.DaysSince is { } days) parts.Add(Loc.F("Equip.Scale.LastChecked", Format.Number(days, 0)));
            if (st.Overdue) parts.Add(Loc.F("Equip.Scale.Overdue", Format.Number(s.EveryDays ?? 0, 0)));
            if (st.OffTolerance) parts.Add(Loc.T("Equip.Scale.Off"));
        }
        if (s.CheckKg == null) parts.Add(Loc.T("Equip.Scale.NoWeight"));
        if (s.Checks.Count >= EquipStore.ListMax) parts.Add(Loc.F("Equip.Scale.Full", Format.Number(EquipStore.ListMax, 0)));
        ScaleState = string.Join(" ", parts);
        DriftSummary = drifts.Count == 0 ? "" : Loc.F("Equip.Scale.DriftRange", SignedMass(drifts.Min()), SignedMass(drifts.Max()), MassUnit,
            Format.Number(drifts.Count, 0));
    }

    string SignedMass(double kg) => SignedNumber(kg / Mass.Factor, Math.Max(1, Mass.Decimals));

    /// <summary>Logs a check of the selected scale: the reading of its check weight on the day in the date box.</summary>
    [RelayCommand]
    public void AddCheck()
    {
        if (ReadOnly || _book == null || !IsScaleTab || !HasSelected) return;
        Commit();
        if (EquipSpecs.Read(CheckReadText, Mass, EquipStore.MassOk) is not { } kg || CheckDateBad) { OnPropertyChanged(nameof(CheckReadBad)); return; }
        string id = SelectedId, date = EquipSpecs.DateStore(CheckDateText), checkId = EquipStore.NewId();
        // A scale keeps at most ListMax checks; the one past it is refused with the cap named, never dropped
        // by the store's tidy while the sheet says it was logged
        if (_book.Data.Scales.FirstOrDefault(s => s.Id == id) is { } scale && scale.Checks.Count >= EquipStore.ListMax)
        {
            SayProblem?.Invoke(Loc.F("Equip.Scale.Full", Format.Number(EquipStore.ListMax, 0)), null);
            return;
        }
        if (Change(f => f.Scales.FirstOrDefault(s => s.Id == id)?.Checks.Add(new ScaleCheck { Id = checkId, Date = date, ReadKg = kg }))
            && _book.Data.Scales.FirstOrDefault(s => s.Id == id)?.Checks.Any(c => c.Id == checkId) == true)
        {
            CheckReadText = "";
            Say?.Invoke(ScaleState.Length > 0 ? Loc.F("Equip.Scale.Logged", ScaleState) : Loc.T("Equip.Scale.LoggedPlain"));
        }
    }

    [RelayCommand]
    public void RemoveCheck(CheckRow row)
    {
        if (ReadOnly || !IsScaleTab) return;
        Commit();
        string id = SelectedId;
        Change(f => f.Scales.FirstOrDefault(s => s.Id == id)?.Checks.RemoveAll(c => c.Id == row.Id));
    }

    // ── thrower ──────────────────────────────────────────────────────────────────────────────────────────────

    void ShowThrows(ThrowTest? t)
    {
        var st = t != null ? EquipmentMath.Of(t.ThrowsKg) : null;
        HasThrowStats = st != null;
        ThrowCount = t != null ? Format.Number(t.ThrowsKg.Count, 0) : "";
        ThrowMean = st != null ? Format.In(st.Avg, Mass) : "";
        ThrowSd = st?.Sd is { } sd ? Format.In(sd, Mass, Mass.Decimals + 1) : "";
        ThrowEs = st != null ? Format.In(st.Es, Mass) : "";
        ThrowRange = st != null ? $"{Format.In(st.Min, Mass)} – {Format.In(st.Max, Mass)}" : "";
        ShowRunState(t, st);
    }

    string CostKey(ThrowTest t, double sdKg, LoadSession s) =>
        t.Id + "\n" + sdKg.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "\n" + (s.Path ?? "") + "\n"
        + s.Doc.Snapshot().ToString(System.Xml.Linq.SaveOptions.DisableFormatting);

    void ShowRunState(ThrowTest? t, Stat? st)
    {
        var s = CurrentLoad();
        string why = t == null ? "" : s == null ? Loc.T("Equip.Throw.NoLoad") : st?.Sd is not > 0 ? Loc.T("Equip.Throw.TooFew") : "";
        CanRun = !Running && !ReadOnly && t != null && s != null && st?.Sd is > 0;
        RunWhat = s != null && t != null ? Loc.F("Equip.Throw.RunWhat", s.Title, Format.Charge(s.GetBase(Ogive.Core.Fields.Charge), _units), MassUnit) : "";
        if (_cost != null && (t == null || s == null || st?.Sd is not { } sd || CostKey(t, sd, s) != _costFor)) ClearCost();
        if (!Running && _cost == null) RunNote = why;
        if (_cost != null) ShowCost();
    }

    void ClearCost()
    {
        _cost = null;
        _costFor = "";
        HasCost = false;
        (CostVelocitySd, CostVelocityEs, CostVelocityRange, CostPressureSd, CostHeader, CostNote, ModelNote) = ("", "", "", "", "", "", "");
    }

    void ShowCost()
    {
        if (_cost is not { } r) return;
        var v = _units.Result(Quantity.Velocity);
        var p = _units.Result(Quantity.Pressure);
        ModelNote = r.Own is { } own ? Simulation.ModelTextOf(own) : "";
        CostHeader = Loc.F("Equip.Throw.CostHeader", Format.Number(r.Samples, 0), r.Seed.ToString(Loc.Culture));
        var notes = new List<string>();
        if (r.Refused > 0) notes.Add(Loc.F("Spreads.RefusedNote", Format.Number(r.Refused, 0)));
        if (r.OutOfRange > 0) notes.Add(Loc.F("Spreads.OutOfRangeNote", Format.Number(r.OutOfRange, 0)));
        if (r.ChargeTooHigh > 0) notes.Add(Loc.F("Spreads.ChargeTooHighNote", Format.Number(r.ChargeTooHigh, 0)));
        if (r.VelocityStats is not { } vs || r.PressureStats is not { } ps)
        {
            HasCost = false;
            notes.Insert(0, Loc.F("Spreads.TooFew", Format.Number(r.Ran, 0)));
            CostNote = string.Join(" ", notes);
            return;
        }
        HasCost = true;
        // a spread is a difference: the unit's factor only
        CostVelocitySd = vs.Sd is { } vsd ? Format.Number(vsd / v.Factor, Math.Max(1, v.Decimals)) : "";
        CostVelocityEs = Format.Number(vs.Es / v.Factor, 0);
        CostVelocityRange = $"{Format.In(vs.P5, v, 0)} – {Format.In(vs.P95, v, 0)}";
        CostPressureSd = ps.Sd is { } psd ? Format.Number(psd / p.Factor, 0) : "";
        CostNote = string.Join(" ", notes);
    }

    /// <summary>Stops the thrower cost run going on (nothing is shown from it).</summary>
    [RelayCommand]
    public void Cancel() => _run?.Cancel();

    /// <summary>What the selected test's throw spread costs in velocity: Monte Carlo on the open load with its
    /// charge varied by the throws' SD, through GMP's engine on background threads (a model estimate). The load is not
    /// changed; a result that comes after the sheet closed, the run was cancelled or the inputs changed is dropped.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (Running || !IsOpen || _book == null || !IsThrowerTab) return;
        if (!Commit()) return;
        string id = SelectedId;
        if (_book.Data.Throws.FirstOrDefault(t => t.Id == id) is not { } test || CurrentLoad() is not { } s
            || EquipmentMath.Of(test.ThrowsKg)?.Sd is not { } sdKg || sdKg <= 0) return;
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        string key = CostKey(test, sdKg, s);
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        var token = cancel.Token;
        var options = EquipmentMath.CostOptions;
        Running = true;
        CanRun = false;
        RunNote = "";
        Progress = 0;
        ProgressText = Loc.F("Spreads.Progress", Format.Number(0, 0), Format.Number(options.Samples, 0));
        McResult? result = null;
        try
        {
            result = await RunWork(() => EquipmentMath.Cost(snapshot, settings, sdKg, done => UiJobs.Post(() =>
            {
                if (_run != cancel || !IsOpen) return;
                Progress = (double)done / options.Samples;
                ProgressText = Loc.F("Spreads.Progress", Format.Number(done, 0), Format.Number(options.Samples, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running a thrower's cost", e); }
        finally
        {
            if (_run == cancel) { Running = false; ProgressText = ""; Progress = 0; }
        }
        if (cancel.IsCancellationRequested || !IsOpen || _run != cancel)
        {
            if (IsOpen && _run == cancel) { RunNote = Loc.T("Spreads.Cancelled"); Say?.Invoke(RunNote); }
            return;
        }
        // the test, its throws or the load changed while it ran: dropped, nothing said
        if (!IsThrowerTab || SelectedId != id || CurrentLoad() is not { } now || CostKey(test, sdKg, now) != key
            || _book.Data.Throws.FirstOrDefault(t => t.Id == id) is not { } still || EquipmentMath.Of(still.ThrowsKg)?.Sd != sdKg)
        {
            Reload(rebuild: false);
            return;
        }
        if (result == null) { ClearCost(); RunNote = Loc.T("Spreads.NoResult"); Say?.Invoke(RunNote); Reload(rebuild: false); return; }
        _cost = result;
        _costFor = key;
        ShowCost();
        Reload(rebuild: false);
        Say?.Invoke(HasCost ? Loc.F("Equip.Throw.RanSpoken", ThrowSd, MassUnit, CostVelocitySd, SpeedUnit) : CostNote);
    }

    // ── chronographs ─────────────────────────────────────────────────────────────────────────────────────────

    void ShowAgreement(ChronoPair? c)
    {
        var ag = c != null ? EquipmentMath.Agree(c) : null;
        HasAgreement = ag != null;
        AgreeHeaderA = c != null ? Named(c.NameA, "Equip.Chrono.A") : "";
        AgreeHeaderB = c != null ? Named(c.NameB, "Equip.Chrono.B") : "";
        if (ag == null)
        {
            (AgreePairs, AgreeOffset, AgreeSd, AgreeLimits, AgreeA, AgreeB) = ("", "", "", "", "", "");
            AgreeNote = c != null ? Loc.T("Equip.Chrono.NoPairs") : "";
            return;
        }
        var v = Speed;
        int dec = Math.Max(1, v.Decimals);
        string Diff(double ms) => SignedNumber(ms / v.Factor, dec);
        AgreePairs = Format.Number(ag.Pairs, 0);
        AgreeOffset = Diff(ag.OffsetMs);
        AgreeSd = ag.SdMs is { } sd ? Format.Number(sd / v.Factor, dec) : "";
        AgreeLimits = ag.LowMs is { } lo && ag.HighMs is { } hi ? $"{Diff(lo)} … {Diff(hi)}" : "";
        string Own(Stat st) => Loc.F("Equip.Chrono.Own", Format.In(st.Avg, v, dec), st.Sd is { } s ? Format.Number(s / v.Factor, dec) : "–",
            Format.Number(st.Es / v.Factor, dec));
        AgreeA = Own(ag.A);
        AgreeB = Own(ag.B);
        var notes = new List<string>();
        if (ag.OnlyA + ag.OnlyB > 0) notes.Add(Loc.F("Equip.Chrono.Missed", Format.Number(ag.OnlyA, 0), Format.Number(ag.OnlyB, 0)));
        if (ag.Pairs < 2) notes.Add(Loc.T("Equip.Chrono.OnePair"));
        AgreeNote = string.Join(" ", notes);
    }

    static string SignedNumber(double v, int decimals)
    {
        string n = Format.Number(Math.Abs(v), decimals);
        bool zero = n.All(ch => !char.IsDigit(ch) || ch == '0');
        return zero ? n : v > 0 ? "+" + n : Format.Signed("-" + n);
    }

    // ── upkeep ───────────────────────────────────────────────────────────────────────────────────────────────

    void ShowUpkeep(UpkeepTask? u)
    {
        if (u == null) { (UpkeepState, UpkeepDue) = ("", false); return; }
        var st = EquipmentMath.State(u);
        UpkeepDue = st.Due;
        var parts = new List<string> { Loc.F("Equip.Upkeep.Since", Format.Number(st.Since, 0)) };
        if (u.DoneDate.Trim().Length > 0) parts.Add(Loc.F("Equip.Upkeep.LastDone", Dated(u.DoneDate)));
        if (st.Left is { } left) parts.Add(left > 0 ? Loc.F("Equip.Upkeep.Left", Format.Number(left, 0)) : Loc.T("Equip.Upkeep.Due"));
        else parts.Add(Loc.T("Equip.Upkeep.NoEvery"));
        UpkeepState = string.Join(" · ", parts);
    }

    /// <summary>Adds rounds fired to the selected task's count.</summary>
    [RelayCommand]
    public void AddRounds()
    {
        if (ReadOnly || !IsUpkeepTab || !HasSelected) return;
        Commit();
        if (EquipSpecs.ReadWhole(AddRoundsText, n => n is >= 1 and <= EquipStore.RoundsMax) is not { } n) { OnPropertyChanged(nameof(AddRoundsBad)); return; }
        string id = SelectedId;
        if (Change(f => { if (f.Upkeep.FirstOrDefault(u => u.Id == id) is { } u) u.Rounds = (int)Math.Min(EquipStore.RoundsMax, (long)u.Rounds + n); }))
        {
            AddRoundsText = "";
            Say?.Invoke(UpkeepState);
        }
    }

    /// <summary>Marks the selected task done now: its count starts again from here, dated today.</summary>
    [RelayCommand]
    public void MarkDone()
    {
        if (ReadOnly || !IsUpkeepTab || !HasSelected) return;
        Commit();
        string id = SelectedId, today = Today_();
        if (Change(f => { if (f.Upkeep.FirstOrDefault(u => u.Id == id) is { } u) (u.DoneAt, u.DoneDate) = (u.Rounds, today); }))
            Say?.Invoke(UpkeepState);
    }

    // ── records ──────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(EquipRow row)
    {
        if (row.Id == SelectedId) return;
        if (!Commit() && !_writeFailed) return;
        _selected[Tab] = row.Id;
        OnPropertyChanged(nameof(SelectedId));
        Reload(rebuild: false);
    }

    /// <summary>Selects a record of the region shown (tests, Shots).</summary>
    public void SelectId(string id)
    {
        Commit();
        _selected[Tab] = id;
        OnPropertyChanged(nameof(SelectedId));
        Reload(rebuild: false);
    }

    /// <summary>A new record in the region shown (a scale, a thrower test, a chronograph pair, a die set, an upkeep task).</summary>
    [RelayCommand]
    public void New()
    {
        if (ReadOnly || _book == null) return;
        if (!Commit() && !_writeFailed) return;
        string id = "";
        var def = _defs[Tab];
        if (Change(f => id = def.Add(f)))
        {
            _selected[Tab] = id;
            OnPropertyChanged(nameof(SelectedId));
            Reload(rebuild: false);
            Say?.Invoke(Loc.F("Equip.Added", Rows.FirstOrDefault(r => r.Id == id)?.Title ?? ""));
        }
    }

    [RelayCommand]
    public void Delete()
    {
        if (ReadOnly || _book == null || !HasSelected) return;
        string id = SelectedId;
        var def = _defs[Tab];
        string title = Rows.FirstOrDefault(r => r.Id == id)?.Title ?? "";
        foreach (var f in Fields) f.Text = f.Stored;   // the record goes; its drafts with it
        if (Change(f => def.Delete(f, id))) Say?.Invoke(Loc.F("Equip.Deleted", title));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Equip.NotWritten"), problem);
        Reload(rebuild: false);
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Equip.NotWritten"), problem);
        Reload(rebuild: false);
    }

    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
