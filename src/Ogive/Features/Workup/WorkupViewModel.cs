using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Workup;

/// <summary>Where a step of the path sends the user: another sheet or page, which the shell opens.</summary>
public enum WorkupGo { Plan, RangeDays, Import, Stats, RangeMode }

/// <summary>A test plan a workup can take its charges from.</summary>
public sealed record WorkupPlanChoice(string Id, string Title);
/// <summary>A barrel from Rifles: its id, "rifle · barrel", and the rounds through it so far. The empty id is
/// "no barrel".</summary>
public sealed record WorkupBarrelChoice(string Id, string Title, int Rounds);

/// <summary>A workup in the list.</summary>
public sealed partial class WorkupChoice(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _detail = "";
    [ObservableProperty] bool _on;
}

/// <summary>One of a set of choices (a stop rule's level).</summary>
public sealed partial class WorkupOption(string value, string key) : ObservableObject
{
    public string Value { get; } = value;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A step of the guided path.</summary>
public sealed partial class WorkupStepRow(WorkupStep step) : ObservableObject
{
    public WorkupStep Step { get; } = step;
    public int Number => (int)Step + 1;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _stateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsDone), nameof(IsHere), nameof(IsFlagged), nameof(IsWaiting), nameof(Icon))] StepState _state;
    public bool IsDone => State == StepState.Done;
    public bool IsHere => State == StepState.Here;
    public bool IsFlagged => State == StepState.Flagged;
    public bool IsWaiting => State == StepState.Waiting;
    public string Icon => State switch { StepState.Done => "check", StepState.Flagged => "stop", StepState.Here => "arrow", _ => "clock" };
    public string Spoken => $"{Number}. {Title}, {StateText}";
    partial void OnStateTextChanged(string value) => OnPropertyChanged(nameof(Spoken));
}

/// <summary>A charge step side by side, kept in place while the string is there.</summary>
public sealed partial class WorkupRowItem(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty] string _charge = "";
    [ObservableProperty] string _modelSpeed = "";
    [ObservableProperty] string _modelPressure = "";
    [ObservableProperty] string _modelStatus = "";
    [ObservableProperty] string _logged = "";
    [ObservableProperty] string _measured = "";
    [ObservableProperty] string _signs = "";
    [ObservableProperty] string _flag = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PastNote))] bool _flagged;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PastNote))] bool _pastStop;
    [ObservableProperty] bool _confirm;
    /// <summary>The row's buttons named with its charge, so five rows do not all say "Log" and "Pick".</summary>
    [ObservableProperty] string _logName = "";
    [ObservableProperty] string _pickName = "";
    /// <summary>The "at or above a flagged step" line under a row above the flagged one (the flagged row says its reasons).</summary>
    public bool PastNote => PastStop && !Flagged;
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _picked;
    [ObservableProperty] bool _canPick;
    public string Spoken => string.Join(", ", new[] { Charge, ModelSpeed, ModelPressure, ModelStatus, Logged, Measured, Signs, Flag }.Where(x => x.Length > 0));
    partial void OnFlagChanged(string value) => OnPropertyChanged(nameof(Spoken));
    partial void OnModelStatusChanged(string value) => OnPropertyChanged(nameof(Spoken));
    partial void OnLoggedChanged(string value) => OnPropertyChanged(nameof(Spoken));
}

/// <summary>A logged shot: its boxes are drafts, written when the log is left; its signs are written as they are chosen.</summary>
public sealed partial class WorkupShotRow : ObservableObject
{
    readonly WorkupViewModel _owner;
    internal bool Loading;
    public WorkupShotRow(WorkupViewModel owner, int index) { _owner = owner; Index = index; }
    public int Index { get; }
    public string Number => (Index + 1).ToString(Loc.Culture);
    public IReadOnlyList<string> PrimerLooks => Signs.PrimerLooks.Select(s => Loc.T("Workup.Primer." + s)).ToList();
    public IReadOnlyList<string> BoltLifts => Signs.BoltLifts.Select(s => Loc.T("Workup.Bolt." + s)).ToList();
    internal string StoredVelocity = "", StoredExpansion = "";
    [ObservableProperty] string _velocityText = "";
    [ObservableProperty] string _expansionText = "";
    [ObservableProperty] int _primerIndex;
    [ObservableProperty] bool _ejector;
    [ObservableProperty] int _boltIndex;
    [ObservableProperty] bool _flagged;
    [ObservableProperty] bool _velocityBad;
    [ObservableProperty] bool _expansionBad;
    partial void OnPrimerIndexChanged(int value) { if (!Loading) _owner.SetSign(this); }
    partial void OnEjectorChanged(bool value) { if (!Loading) _owner.SetSign(this); }
    partial void OnBoltIndexChanged(int value) { if (!Loading) _owner.SetSign(this); }
    partial void OnVelocityTextChanged(string value) => VelocityBad = _owner.VelocityDoesNotRead(value);
    partial void OnExpansionTextChanged(string value) => ExpansionBad = _owner.ExpansionDoesNotRead(value);
    internal bool HasDraft => VelocityText != StoredVelocity || ExpansionText != StoredExpansion;
    // Each box named with its shot number ("Shot 3, Velocity"), not five rows of "Velocity"
    string Named(string key) => Loc.F("Workup.ShotField", Number, Loc.T(key));
    public string VelocityName => Named("Workup.ShotVelocity");
    public string PrimerName => Named("Workup.ShotPrimer");
    public string EjectorName => Named("Workup.ShotEjector");
    public string BoltName => Named("Workup.ShotBolt");
    public string ExpansionName => Named("Workup.ShotExpansion");
    public string DeleteName => Named("Workup.DeleteShot");
    public void Relocalize()
    {
        foreach (var n in new[] { nameof(PrimerLooks), nameof(BoltLifts), nameof(Number), nameof(VelocityName), nameof(PrimerName), nameof(EjectorName), nameof(BoltName), nameof(ExpansionName), nameof(DeleteName) })
            OnPropertyChanged(n);
    }
}

/// <summary>The Workup guide sheet. One guided path, plan → shoot → import → stats → pick →
/// confirm, through the sheets Ogive already has (Test plan, Range days, Import, the Measured page's statistics). Each
/// shot gets a pressure-sign log (primer look, ejector mark, bolt lift, measured case-head expansion); the user's stop
/// rules flag a step; the model estimate (GMP's engine at the step's charge) stands beside the shots and the signs.
/// Kept in workups.json, a side file (<see cref="SideStore"/>): every change is one step of the sheet's own undo. It never
/// suggests a charge: the user picks one, and a flag always says "stop and check".</summary>
public sealed partial class WorkupViewModel : ObservableObject
{
    SideBook<WorkupFile>? _book;
    string _selected = "", _string = "";
    UnitSet _units = UnitSet.Metric;
    bool _writeFailed;
    string _storedName = "", _storedExpansionMax = "", _storedVelocityMax = "";
    CancellationTokenSource? _run;
    // the model estimates shown, and what they were run for (the load and its inputs, and the charges)
    Dictionary<double, Simulation?> _models = [];
    string _modelsFor = "";
    IReadOnlyList<WorkupRow> _rows = [];

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The test plans there are for a load, with charges (the plan file's own list).</summary>
    public Func<LoadLink?, IReadOnlyList<WorkupPlanChoice>> Plans { get; set; } = _ => [];
    /// <summary>A plan's charges (kg) from its id; null when there is no such plan.</summary>
    public Func<string, IReadOnlyList<double>?> PlanCharges { get; set; } = _ => null;
    /// <summary>A plan's name from its id; null when there is no such plan.</summary>
    public Func<string, string?> PlanTitle { get; set; } = _ => null;
    /// <summary>The barrels in Rifles, each with its rifle's name and its round count.</summary>
    public Func<IReadOnlyList<WorkupBarrelChoice>> Barrels { get; set; } = () => [];
    /// <summary>The barrel Rifles says a load is shot in; null when none.</summary>
    public Func<LoadLink, string?> LoadBarrel { get; set; } = _ => null;
    /// <summary>Opens another sheet or page for a step (the shell closes this sheet first).</summary>
    public Action<WorkupGo>? Go { get; set; }
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Runs the model estimates (tests run them inline).</summary>
    public Func<Func<Dictionary<double, Simulation?>>, Task<Dictionary<double, Simulation?>>> RunWork { get; set; } = work => Task.Run(work);

    public ObservableCollection<WorkupChoice> Workups { get; } = [];
    public ObservableCollection<WorkupStepRow> Steps { get; } = new(Enum.GetValues<WorkupStep>().Select(s => new WorkupStepRow(s)));
    public ObservableCollection<WorkupRowItem> Rows { get; } = [];
    public ObservableCollection<WorkupShotRow> Shots { get; } = [];
    public ObservableCollection<WorkupPlanChoice> PlanChoices { get; } = [];
    public ObservableCollection<WorkupBarrelChoice> BarrelChoices { get; } = [];
    public IReadOnlyList<WorkupOption> PrimerRules { get; } =
        [new(Signs.Flattened, "Workup.Rule.Flattened"), new(Signs.Cratered, "Workup.Rule.Cratered"), new(Signs.Pierced, "Workup.Rule.Pierced"), new(Signs.Off, "Workup.Rule.Off")];
    public IReadOnlyList<WorkupOption> BoltRules { get; } =
        [new(Signs.Sticky, "Workup.Rule.Sticky"), new(Signs.Hard, "Workup.Rule.Hard"), new(Signs.Off, "Workup.Rule.Off")];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] string _noLoadText = "";
    [ObservableProperty] bool _hasWorkups;
    [ObservableProperty] bool _hasWorkup;
    [ObservableProperty] string _nameText = "";
    [ObservableProperty] string _hereText = "";
    [ObservableProperty] bool _stopped;
    [ObservableProperty] string _stopText = "";
    [ObservableProperty] bool _ejectorRule;
    [ObservableProperty] bool _modelRule;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ExpansionMaxBad))] string _expansionMaxText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VelocityMaxBad))] string _velocityMaxText = "";
    [ObservableProperty] string _planText = "";
    [ObservableProperty] bool _hasPlanChoices;
    [ObservableProperty] string _barrelText = "";
    [ObservableProperty] bool _hasBarrelChoices;
    [ObservableProperty] WorkupBarrelChoice? _barrelChoice;
    bool _loadingBarrel;

    /// <summary>Choosing a barrel names it the one this workup is shot in (one undo step of the side file).</summary>
    partial void OnBarrelChoiceChanged(WorkupBarrelChoice? value)
    {
        if (_loadingBarrel || value == null || !HasWorkup || ReadOnly) return;
        string id = value.Id;
        if (Selected is { } w && w.Barrel == id) return;
        Set(x => x.Barrel = id);
    }
    [ObservableProperty] WorkupPlanChoice? _planChoice;
    [ObservableProperty] bool _hasRows;
    [ObservableProperty] bool _hasString;
    [ObservableProperty] string _stringTitle = "";
    [ObservableProperty] bool _stringFlagged;
    [ObservableProperty] string _stringFlag = "";
    [ObservableProperty] string _pickText = "";
    [ObservableProperty] bool _hasPick;
    [ObservableProperty] bool _checkedBox;
    [ObservableProperty] string _confirmText = "";
    [ObservableProperty] bool _canAddToLoad;
    [ObservableProperty] string _modelNote = "";
    [ObservableProperty] bool _running;

    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool ExpansionMaxBad => ExpansionMaxText.Trim().Length > 0 && ReadLength(ExpansionMaxText, Workups_.ExpansionLimitOk) == null;
    public bool VelocityMaxBad => VelocityMaxText.Trim().Length > 0 && ReadSpeed(VelocityMaxText) == null;
    public string SpeedUnit => Format.Label(_units.Result(Quantity.Velocity));
    public string PressureUnit => Format.Label(_units.Result(Quantity.Pressure));
    public string LengthUnit => Format.Label(LengthDef);
    public string ChargeUnit => Format.Label(Format.ChargeUnit(_units));
    public string ExpansionNote => Loc.F("Workup.ExpansionIn", LengthUnit);
    public string File => _book?.File ?? "";
    public WorkupFile? Data => _book?.Data;
    public string SelectedId => _selected;
    public string StringId => _string;
    /// <summary>The rows as last read (tests).</summary>
    public IReadOnlyList<WorkupRow> Read => _rows;

    UnitDef LengthDef => _units[Quantity.Length];
    UnitDef SpeedDef => _units.Result(Quantity.Velocity);
    int LengthDecimals => LengthDef == UnitCatalog.Inch ? 4 : 3;

    // the store's class name clashes with this namespace's own; a short alias
    static class Workups_
    {
        public static bool ExpansionLimitOk(double m) => Core.Store.Workups.ExpansionLimitOk(m);
        public static bool ExpansionOk(double m) => Core.Store.Workups.ExpansionOk(m);
    }

    double? ReadLength(string text, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && LengthDef.ToBase(v) is var b && ok(b) ? b : null;
    double? ReadSpeed(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && SpeedDef.ToBase(v) is var b && Core.Store.Workups.VelocityOk(b) ? b : null;
    internal bool VelocityDoesNotRead(string text) => text.Trim().Length > 0 && ReadSpeed(text) == null;
    internal bool ExpansionDoesNotRead(string text) => text.Trim().Length > 0 && ReadLength(text, Workups_.ExpansionOk) == null;
    string ShowSpeed(double? ms) => ms is { } v ? Format.Velocity(v, _units) : "";
    string ShowLength(double? m) => m is { } v ? Format.In(v, LengthDef, LengthDecimals) : "";
    string ShowCharge(double kg) => $"{Format.Charge(kg, _units)} {ChargeUnit}";

    // ── open, close ──────────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        var book = Book();
        // Shots range mode kept on disk and never saved (a crash, a flat battery) land here first
        if (!book.ReadOnly)
        {
            int landed = Core.Store.RangeJournal.LandAll(book, Store(), EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), out var problem, out var unread);
            if (landed > 0) Say?.Invoke(Loc.F("Workup.RangeLanded", landed.ToString(Loc.Culture)));
            if (problem != null) SayProblem?.Invoke(Loc.T("Workup.NotWritten"), problem);
            // A journal that could not be read stays where it is, and the user is told it is there (once a
            // session for each, not again each time the guide opens, as when range mode refused it and came back here)
            else if (unread.Paths.Count(_toldUnread.Add) > 0) SayProblem?.Invoke(Loc.F("Workup.RangeUnread", unread.Count.ToString(Loc.Culture)), unread.First);
        }
        IsOpen = true;
        Reload();
    }

    /// <summary>The workups file, read the first time it is asked. Range mode writes through this same book,
    /// so the sheet and range mode never hold two copies of the file.</summary>
    public SideBook<WorkupFile> Book()
    {
        if (_book == null)
        {
            _book = Core.Store.Workups.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book;
    }

    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        _run?.Cancel();
        IsOpen = false;
    }

    public void Relocalize()
    {
        foreach (var o in PrimerRules.Concat(BoltRules)) o.Relocalize();
        foreach (var s in Shots) s.Relocalize();
        OnPropertyChanged(nameof(ExpansionNote));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        UnitsChanged();
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        foreach (var n in new[] { nameof(SpeedUnit), nameof(PressureUnit), nameof(LengthUnit), nameof(ChargeUnit), nameof(ExpansionNote) }) OnPropertyChanged(n);
    }

    LoadLink? OpenLink => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    Core.Store.Workup? Selected => _book is { } b ? Core.Store.Workups.Find(b.Data, _selected) : null;

    // ── drafts ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasWorkup && (NameText != _storedName || ExpansionMaxText != _storedExpansionMax
        || VelocityMaxText != _storedVelocityMax || Shots.Any(s => s.HasDraft));

    /// <summary>Writes every changed box as one undo step. A box that does not read stays marked and is not written;
    /// an emptied box clears. True when written or nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected, sid = _string;
        bool ok = true;
        string name = NameText;
        (bool Set, double? Value) Box(string now, string before, Func<string, double?> read)
        {
            if (now == before) return (false, null);
            if (now.Trim().Length == 0) return (true, null);
            var v = read(now);
            if (v == null) { ok = false; return (false, null); }
            return (true, v);
        }
        var exp = Box(ExpansionMaxText, _storedExpansionMax, t => ReadLength(t, Workups_.ExpansionLimitOk));
        var vel = Box(VelocityMaxText, _storedVelocityMax, ReadSpeed);
        var shots = Shots.Select(s => (s.Index, V: Box(s.VelocityText, s.StoredVelocity, ReadSpeed),
            E: Box(s.ExpansionText, s.StoredExpansion, t => ReadLength(t, Workups_.ExpansionOk)))).ToList();
        var typed = (NameText, ExpansionMaxText, VelocityMaxText, Shots.Select(s => (s.VelocityText, s.ExpansionText)).ToList());
        bool done = Change(f =>
        {
            if (Core.Store.Workups.Find(f, id) is not { } w) return;
            w.Name = name;
            if (exp.Set) w.Rules.ExpansionMaxM = exp.Value;
            if (vel.Set) w.Rules.VelocityMaxMs = vel.Value;
            if (Core.Store.Workups.StringOf(w, sid) is { } str)
                foreach (var (i, v, e) in shots)
                {
                    if (i >= str.Shots.Count) continue;
                    if (v.Set) str.Shots[i].VelocityMs = v.Value;
                    if (e.Set) str.Shots[i].ExpansionM = e.Value;
                }
        });
        if (done && ok) return true;
        // what was typed stays, marked
        NameText = typed.NameText;
        ExpansionMaxText = typed.ExpansionMaxText;
        VelocityMaxText = typed.VelocityMaxText;
        for (int i = 0; i < Shots.Count && i < typed.Item4.Count; i++) (Shots[i].VelocityText, Shots[i].ExpansionText) = typed.Item4[i];
        return false;
    }

    bool Change(Action<WorkupFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Workup.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    void Set(Action<Core.Store.Workup> edit)
    {
        if (!HasWorkup || ReadOnly) return;
        Commit();
        string id = _selected;
        Change(f => { if (Core.Store.Workups.Find(f, id) is { } w) edit(w); });
    }

    // ── reading ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The barrel the workup is shot in, from Rifles: its name and rounds, and the choice of another.</summary>
    void ShowBarrel(Core.Store.Workup sel)
    {
        IReadOnlyList<WorkupBarrelChoice> all;
        try { all = Barrels(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = []; }
        _loadingBarrel = true;
        BarrelChoices.Clear();
        if (!ReadOnly && all.Count > 0)
        {
            BarrelChoices.Add(new WorkupBarrelChoice("", Loc.T("Workup.BarrelNone"), 0));
            foreach (var b in all) BarrelChoices.Add(b);
        }
        HasBarrelChoices = BarrelChoices.Count > 0;
        BarrelChoice = BarrelChoices.FirstOrDefault(b => b.Id == sel.Barrel);
        _loadingBarrel = false;
        var here = all.FirstOrDefault(b => b.Id == sel.Barrel);
        BarrelText = sel.Barrel.Length == 0 ? (all.Count > 0 ? Loc.T("Workup.BarrelPick") : Loc.T("Workup.NoBarrel"))
            : here != null ? Loc.F("Workup.BarrelLinked", here.Title, here.Rounds.ToString("N0", Loc.Culture)) : Loc.T("Workup.BarrelGone");
    }

    public event Action? Reloaded;

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var s = CurrentLoad();
        var link = OpenLink;
        HasLoad = link != null;
        NoLoadText = s == null ? Loc.T("Workup.OpenALoad") : link == null ? Loc.T("Workup.SaveTheLoad") : "";
        var mine = link != null ? Core.Store.Workups.For(f, link) : [];
        if (mine.All(w => w.Id != _selected)) _selected = mine.Count > 0 ? mine[^1].Id : "";
        for (int i = Workups.Count - 1; i >= 0; i--)
            if (mine.All(w => w.Id != Workups[i].Id)) Workups.RemoveAt(i);
        for (int i = 0; i < mine.Count; i++)
        {
            var w = mine[i];
            int at = IndexOf(Workups, x => x.Id == w.Id);
            WorkupChoice row;
            if (at < 0) Workups.Insert(i, row = new WorkupChoice(w.Id));
            else { row = Workups[at]; if (at != i) Workups.Move(at, i); }
            row.Title = w.Name.Trim().Length > 0 ? w.Name : Loc.T("Workup.Unnamed");
            row.Detail = EntryDates.Show(w.Created, Loc.Culture);
            row.On = w.Id == _selected;
        }
        HasWorkups = Workups.Count > 0;
        var sel = Selected;
        HasWorkup = sel != null;
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        if (sel == null)
        {
            _rows = [];
            Rows.Clear();
            Shots.Clear();
            _string = "";
            (HasRows, HasString, Stopped, HasPick, CanAddToLoad) = (false, false, false, false, false);
            (_storedName, _storedExpansionMax, _storedVelocityMax) = ("", "", "");
            (NameText, ExpansionMaxText, VelocityMaxText, StopText, PickText, ConfirmText, HereText, PlanText) = ("", "", "", "", "", "", "", "");
            foreach (var st in Steps) { st.Title = StepTitle(st.Step); st.State = StepState.Waiting; st.StateText = StateWord(StepState.Waiting); }
            PlanChoices.Clear();
            HasPlanChoices = false;
            _loadingBarrel = true;
            BarrelChoices.Clear();
            (BarrelChoice, HasBarrelChoices, BarrelText) = (null, false, "");
            _loadingBarrel = false;
            Reloaded?.Invoke();
            return;
        }
        // the rules
        _storedName = sel.Name;
        _storedExpansionMax = ShowLength(sel.Rules.ExpansionMaxM);
        _storedVelocityMax = ShowSpeed(sel.Rules.VelocityMaxMs);
        (NameText, ExpansionMaxText, VelocityMaxText) = (_storedName, _storedExpansionMax, _storedVelocityMax);
        foreach (var o in PrimerRules) o.On = o.Value == sel.Rules.Primer;
        foreach (var o in BoltRules) o.On = o.Value == sel.Rules.Bolt;
        _loadingRules = true;
        (EjectorRule, ModelRule, CheckedBox) = (sel.Rules.Ejector, sel.Rules.ModelLimit, sel.Checked);
        _loadingRules = false;
        // the plan
        PlanChoices.Clear();
        if (!ReadOnly) foreach (var p in Plans(sel.Load)) PlanChoices.Add(p);
        HasPlanChoices = PlanChoices.Count > 0;
        PlanChoice = PlanChoices.FirstOrDefault(p => p.Id == sel.Plan) ?? (PlanChoice is { } was ? PlanChoices.FirstOrDefault(p => p.Id == was.Id) : null);
        PlanText = sel.Plan.Length == 0 ? (HasPlanChoices ? Loc.T("Workup.PlanPick") : Loc.T("Workup.NoPlan"))
            : PlanTitle(sel.Plan) is { Length: > 0 } t ? Loc.F("Workup.PlanLinked", t) : Loc.T("Workup.PlanGone");
        ShowBarrel(sel);
        // the rows, with the model estimates in hand for this load
        var measured = s != null ? MeasuredSpread.Strings(s.Doc) : [];
        string key = ModelKey(s, sel);
        _rows = WorkupGuide.Rows(sel, kg => key == _modelsFor && _models.TryGetValue(kg, out var m) ? m : null, measured);
        ShowRows(sel);
        ShowShots(sel);
        ShowPath(sel);
        CanAddToLoad = s != null && !s.Doc.Locked && sel.Strings.Any(x => x.Shots.Any(y => y.VelocityMs is > 0));
        Reloaded?.Invoke();
        if (key != _modelsFor && s != null && !_ranKeys.Contains(key)) _ = RunModels(s, sel, key);
    }

    bool _loadingRules;
    readonly HashSet<string> _ranKeys = [];

    static int IndexOf<T>(IList<T> list, Func<T, bool> match)
    {
        for (int i = 0; i < list.Count; i++) if (match(list[i])) return i;
        return -1;
    }

    static string ModelKey(LoadSession? s, Core.Store.Workup w) => s == null ? ""
        : (s.Path ?? "") + "\n" + s.Doc.Snapshot().ToString(System.Xml.Linq.SaveOptions.DisableFormatting) + "\n"
          + string.Join(";", w.Strings.Select(x => x.MassKg.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Distinct());

    void ShowRows(Core.Store.Workup w)
    {
        if (_rows.All(r => r.String.Id != _string)) _string = "";
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (_rows.All(r => r.String.Id != Rows[i].Id)) Rows.RemoveAt(i);
        for (int i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            int at = IndexOf(Rows, x => x.Id == r.String.Id);
            WorkupRowItem item;
            if (at < 0) Rows.Insert(i, item = new WorkupRowItem(r.String.Id));
            else { item = Rows[at]; if (at != i) Rows.Move(at, i); }
            item.Confirm = r.String.Confirm;
            item.Charge = r.String.Confirm ? Loc.F("Workup.ConfirmAt", ShowCharge(r.String.MassKg)) : ShowCharge(r.String.MassKg);
            if (r.Model is { HasNumbers: true } m)
            {
                item.ModelSpeed = Format.Velocity(m.Result.MuzzleVelocity, _units) + " " + SpeedUnit;
                item.ModelPressure = Format.Pressure(m.Result.MaxPressure, _units) + " " + PressureUnit;
                // Above a flagged step "Within the limit" read as a reason to go on; the numbers stay, the
                // words say they are a model estimate only (the levels that already warn are kept)
                item.ModelStatus = r.PastStop && m.Level == PressureLevel.Ok ? Loc.T("Workup.ModelEstimateOnly") : Status.Of(m).Text;
            }
            else
            {
                item.ModelSpeed = item.ModelPressure = "";
                item.ModelStatus = r.Model == null ? (Running ? Loc.T("Workup.Running") : "") : Loc.T("Workup.NoModelResult");
            }
            item.Logged = r.Logged.Shots == 0 ? Loc.T("Workup.NoShots") : StatsText(r.Logged.Shots, r.Logged.VelocityMs, r.Logged.SdMs, r.Logged.EsMs);
            item.Measured = r.Measured is { } ms ? StatsText(ms.Spread.Shots, ms.Spread.MeanMs, ms.Spread.SdMs, ms.Spread.EsMs) : "";
            item.Signs = SignsText(r.Signs);
            item.Flagged = r.Flagged;
            item.PastStop = r.PastStop;
            item.Flag = r.Flagged ? Loc.F("Workup.StopAndCheckBecause", ReasonsText(r.Reasons))
                : r.PastStop ? Loc.T("Workup.PastStop") : "";
            item.LogName = Loc.F("Workup.LogNamed", item.Charge);
            item.PickName = Loc.F("Workup.PickNamed", item.Charge);
            item.On = r.String.Id == _string;
            item.Picked = !r.String.Confirm && w.PickedKg is { } kg && Core.Store.Workups.Same(kg, r.String.MassKg);
            item.CanPick = !r.String.Confirm && !ReadOnly && WorkupGuide.CanPick(_rows, r.String.MassKg);
        }
        HasRows = Rows.Count > 0;
        ModelNote = _rows.Select(r => r.Model).FirstOrDefault(m => m != null) is { } any && any.ModelText.Length > 0 ? any.ModelText : "";
    }

    string StatsText(int n, double? mean, double? sd, double? es) =>
        n < 2 || sd == null || es == null
            ? Loc.F("Workup.StatsOne", n, ShowSpeed(mean), SpeedUnit)
            : Loc.F("Workup.Stats", n, ShowSpeed(mean), Format.Number(sd.Value * SpeedDef.FromBase(1), 1), Format.Number(es.Value * SpeedDef.FromBase(1), 0), SpeedUnit);

    string SignsText(SignSummary s)
    {
        if (s.Shots == 0) return "";
        var parts = new List<string>();
        if (s.Primer != Signs.Normal) parts.Add(Loc.T("Workup.Primer." + s.Primer));
        if (s.EjectorMarks > 0) parts.Add(Loc.F("Workup.EjectorMarks", s.EjectorMarks));
        if (s.Bolt != Signs.Normal) parts.Add(Loc.T("Workup.Bolt." + s.Bolt));
        if (s.ExpansionMaxM is { } e) parts.Add(Loc.F("Workup.ExpansionUpTo", ShowLength(e), LengthUnit));
        return parts.Count == 0 ? Loc.T("Workup.NoSigns") : string.Join(" · ", parts);
    }

    public static string ReasonsText(IEnumerable<StopReason> reasons) => string.Join(", ", reasons.Select(r => Loc.T("Workup.Reason." + r)));

    void ShowShots(Core.Store.Workup w)
    {
        var str = Core.Store.Workups.StringOf(w, _string);
        HasString = str != null;
        if (str == null)
        {
            Shots.Clear();
            (StringTitle, StringFlag, StringFlagged) = ("", "", false);
            return;
        }
        var row = _rows.FirstOrDefault(r => r.String.Id == str.Id);
        StringTitle = str.Confirm ? Loc.F("Workup.ConfirmAt", ShowCharge(str.MassKg)) : Loc.F("Workup.ShotsAt", ShowCharge(str.MassKg));
        StringFlagged = row?.Flagged == true;
        StringFlag = StringFlagged ? Loc.F("Workup.StopAndCheckBecause", ReasonsText(row!.Reasons)) : "";
        while (Shots.Count > str.Shots.Count) Shots.RemoveAt(Shots.Count - 1);
        for (int i = 0; i < str.Shots.Count; i++)
        {
            var shot = str.Shots[i];
            if (i >= Shots.Count) Shots.Add(new WorkupShotRow(this, i));
            var r = Shots[i];
            r.Loading = true;
            r.StoredVelocity = ShowSpeed(shot.VelocityMs);
            r.StoredExpansion = ShowLength(shot.ExpansionM);
            r.VelocityText = r.StoredVelocity;
            r.ExpansionText = r.StoredExpansion;
            r.PrimerIndex = Signs.PrimerLevel(shot.Primer);
            r.Ejector = shot.Ejector;
            r.BoltIndex = Signs.BoltLevel(shot.Bolt);
            r.Flagged = WorkupGuide.ReasonsOf(w.Rules, shot).Count > 0;
            r.Loading = false;
        }
    }

    void ShowPath(Core.Store.Workup w)
    {
        var states = WorkupGuide.States(w, _rows);
        foreach (var st in Steps)
        {
            st.Title = StepTitle(st.Step);
            st.State = states[(int)st.Step];
            st.StateText = StateWord(st.State);
        }
        double? stop = WorkupGuide.StopAt(_rows);
        Stopped = stop != null;
        StopText = stop is { } kg
            ? Loc.F("Workup.StopBanner", ShowCharge(kg), ReasonsText(_rows.Where(r => r.Flagged).SelectMany(r => r.Reasons).Distinct().Order()))
            : "";
        var here = Steps.FirstOrDefault(x => x.IsHere)?.Step;
        HereText = here is { } h ? Loc.T("Workup.Here." + h) : Loc.T("Workup.Here.Done");
        HasPick = w.PickedKg != null;
        PickText = w.PickedKg is { } p
            ? (WorkupGuide.CanPick(_rows, p) ? Loc.F("Workup.Picked", ShowCharge(p)) : Loc.F("Workup.PickedPastStop", ShowCharge(p)))
            : Loc.T("Workup.PickNone");
        var confirm = w.PickedKg is { } pk ? _rows.Where(r => r.String.Confirm && Core.Store.Workups.Same(r.String.MassKg, pk)).ToList() : [];
        ConfirmText = w.PickedKg == null ? Loc.T("Workup.ConfirmFirstPick")
            : confirm.Any(r => r.Flagged) ? Loc.F("Workup.StopAndCheckBecause", ReasonsText(confirm.SelectMany(r => r.Reasons).Distinct().Order()))
            : confirm.Sum(r => r.String.Shots.Count) is int n and > 0 ? Loc.F("Workup.ConfirmShots", n)
            : Loc.T("Workup.ConfirmNoShots");
    }

    static string StepTitle(WorkupStep s) => Loc.T("Workup.Step." + s);
    static string StateWord(StepState s) => Loc.T("Workup.State." + s);

    // ── the model estimates ──────────────────────────────────────────────────────────────────────────────────

    async Task RunModels(LoadSession s, Core.Store.Workup w, string key)
    {
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var masses = w.Strings.Select(x => x.MassKg).Distinct().ToList();
        _run?.Cancel();
        var cancel = _run = new CancellationTokenSource();
        _ranKeys.Add(key);
        Running = true;
        Dictionary<double, Simulation?>? result = null;
        try
        {
            result = await RunWork(() =>
            {
                var d = new Dictionary<double, Simulation?>();
                foreach (var kg in masses)
                {
                    if (cancel.IsCancellationRequested) break;
                    try { d[kg] = Simulation.RunAt(snapshot, settings, kg); }
                    catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("workup model estimate", e); d[kg] = null; }
                }
                return d;
            });
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("workup model estimates", e); }
        finally { if (_run == cancel) Running = false; }
        // a late result never writes into a closed sheet, nor over another load's or another set of charges
        if (cancel.IsCancellationRequested || !IsOpen || result == null) return;
        if (CurrentLoad() is not { } now || Selected is not { } sel || ModelKey(now, sel) != key) return;
        _models = result;
        _modelsFor = key;
        Reload();
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(WorkupChoice c)
    {
        if (c.Id == _selected) return;
        Commit();
        _selected = c.Id;
        _string = "";
        Reload();
    }

    /// <summary>Starts a workup of the open (saved) load, with the newest plan's charges when there is one.</summary>
    [RelayCommand]
    public void NewWorkup()
    {
        if (OpenLink is not { } link || ReadOnly) return;
        Commit();
        var plan = Plans(link).LastOrDefault();
        var charges = plan != null ? PlanCharges(plan.Id) ?? [] : [];
        string created = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        string id = "";
        string barrel;
        try { barrel = LoadBarrel(link) ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { barrel = ""; }
        if (Change(f => { var w = Core.Store.Workups.Add(f, link, "", created, plan?.Id ?? "", charges); w.Barrel = barrel; id = w.Id; }))
        {
            _selected = id;
            _string = "";
            Reload();
            Say?.Invoke(Loc.T("Workup.Started"));
        }
    }

    [RelayCommand]
    public void DeleteWorkup()
    {
        if (!HasWorkup) return;
        string id = _selected;
        if (Change(f => Core.Store.Workups.Delete(f, id))) Say?.Invoke(Loc.T("Workup.Deleted"));
    }

    /// <summary>Takes the chosen plan's charges as the steps (steps with shots are kept).</summary>
    [RelayCommand]
    public void TakePlan()
    {
        if (PlanChoice is not { } p || PlanCharges(p.Id) is not { } charges) return;
        Set(w => { w.Plan = p.Id; Core.Store.Workups.SetCharges(w, charges); });
    }

    [RelayCommand]
    public void ChoosePrimerRule(WorkupOption o) => Set(w => w.Rules.Primer = o.Value);

    [RelayCommand]
    public void ChooseBoltRule(WorkupOption o) => Set(w => w.Rules.Bolt = o.Value);

    partial void OnEjectorRuleChanged(bool value) { if (!_loadingRules && HasWorkup) Set(w => w.Rules.Ejector = value); }
    partial void OnModelRuleChanged(bool value) { if (!_loadingRules && HasWorkup) Set(w => w.Rules.ModelLimit = value); }
    partial void OnCheckedBoxChanged(bool value) { if (!_loadingRules && HasWorkup) Set(w => w.Checked = value); }

    /// <summary>Shows a string's shot log.</summary>
    [RelayCommand]
    public void LogShots(WorkupRowItem row)
    {
        Commit();
        _string = row.Id;
        Reload();
    }

    /// <summary>Shows the shot log of the first step with no shot yet.</summary>
    [RelayCommand]
    public void LogNext()
    {
        if (Selected is not { } w) return;
        Commit();
        var next = Core.Store.Workups.Steps(w).FirstOrDefault(s => s.Shots.Count == 0) ?? Core.Store.Workups.Steps(w).FirstOrDefault();
        if (next == null) return;
        _string = next.Id;
        Reload();
    }

    [RelayCommand]
    public void AddShot()
    {
        if (_string.Length == 0) return;
        string sid = _string;
        Set(w => { if (Core.Store.Workups.StringOf(w, sid) is { } s && s.Shots.Count < Core.Store.Workups.MaxShots) s.Shots.Add(new WorkupShot()); });
    }

    [RelayCommand]
    public void DeleteShot(WorkupShotRow row)
    {
        string sid = _string;
        int i = row.Index;
        Set(w => { if (Core.Store.Workups.StringOf(w, sid) is { } s && i < s.Shots.Count) s.Shots.RemoveAt(i); });
    }

    /// <summary>A shot's signs, as chosen in its row: one undo step.</summary>
    internal void SetSign(WorkupShotRow row)
    {
        string sid = _string;
        int i = row.Index;
        string primer = Signs.PrimerLooks[Math.Clamp(row.PrimerIndex, 0, Signs.PrimerLooks.Count - 1)];
        string bolt = Signs.BoltLifts[Math.Clamp(row.BoltIndex, 0, Signs.BoltLifts.Count - 1)];
        bool ejector = row.Ejector;
        Set(w =>
        {
            if (Core.Store.Workups.StringOf(w, sid) is not { } s || i >= s.Shots.Count) return;
            (s.Shots[i].Primer, s.Shots[i].Ejector, s.Shots[i].Bolt) = (primer, ejector, bolt);
        });
    }

    /// <summary>The user picks a charge they shot, below any flagged step. The guide never picks one.</summary>
    [RelayCommand]
    public void Pick(WorkupRowItem row)
    {
        if (_rows.FirstOrDefault(r => r.String.Id == row.Id) is not { String.Confirm: false } r) return;
        if (!WorkupGuide.CanPick(_rows, r.String.MassKg))
        {
            Say?.Invoke(Loc.T("Workup.CannotPick"));
            return;
        }
        double kg = r.String.MassKg;
        Set(w => { w.PickedKg = kg; w.Checked = false; });
        Say?.Invoke(Loc.F("Workup.Picked", ShowCharge(kg)));
    }

    [RelayCommand]
    public void ClearPick() => Set(w => { w.PickedKg = null; w.Checked = false; });

    /// <summary>Shows the confirmation string's log (made at the picked charge when there is none).</summary>
    [RelayCommand]
    public void LogConfirm()
    {
        if (Selected is not { PickedKg: not null }) return;
        string made = "";
        Set(w => made = Core.Store.Workups.ConfirmString(w)?.Id ?? "");
        if (made.Length == 0) return;
        _string = made;
        Reload();
    }

    /// <summary>Adds the logged velocities to the load as a new measurement sheet (one undo step of the load).</summary>
    [RelayCommand]
    public void AddToLoad()
    {
        if (CurrentLoad() is not { } s || Selected is not { } w) return;
        Commit();
        int n = Measurements.Sheets(s.Doc).Count + 1;
        string title = w.Name.Trim().Length > 0 ? w.Name.Trim() : Loc.F("Measure.SheetN", n);
        long id = WorkupGuide.AddAsSheet(s.Doc, w, title, str => str.Confirm ? Loc.F("Workup.ConfirmAt", ShowCharge(str.MassKg)) : ShowCharge(str.MassKg));
        if (id == 0) return;
        Reload();
        Say?.Invoke(Loc.T("Workup.AddedToLoad"));
    }

    [RelayCommand]
    public void GoTo(WorkupStepRow step)
    {
        switch (step.Step)
        {
            case WorkupStep.Plan: Leave(WorkupGo.Plan); break;
            case WorkupStep.Shoot: LogNext(); break;
            case WorkupStep.Import: Leave(WorkupGo.Import); break;
            case WorkupStep.Stats: Leave(WorkupGo.Stats); break;
            case WorkupStep.Pick: break;
            case WorkupStep.Confirm: LogConfirm(); break;
        }
    }

    [RelayCommand] public void OpenPlan() => Leave(WorkupGo.Plan);
    [RelayCommand] public void OpenRangeDays() => Leave(WorkupGo.RangeDays);
    [RelayCommand] public void OpenImport() => Leave(WorkupGo.Import);
    [RelayCommand] public void OpenStats() => Leave(WorkupGo.Stats);
    /// <summary>The workup at the bench, full screen.</summary>
    [RelayCommand] public void OpenRangeMode() { if (HasWorkup && CanEdit) { BackFromRangeMode = true; Leave(WorkupGo.RangeMode); } }

    /// <summary>Set when the guide hands over to range mode; the guide coming back gives the keys to its
    /// Range mode button (the view clears it), not to the first box.</summary>
    public bool BackFromRangeMode { get; set; }

    readonly HashSet<string> _toldUnread = new(Core.Store.BrassLots.PathComparer);

    void Leave(WorkupGo where)
    {
        Close();
        if (IsOpen) return;   // a box that does not read keeps the sheet open
        Go?.Invoke(where);
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Workup.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Workup.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
