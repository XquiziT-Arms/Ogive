using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Manual;

/// <summary>One published load in the table, as shown (the user's units and language).</summary>
public sealed record ManualLine(string Id, string Source, string Powder, string Charge, string Published, string Model, string Diff,
    string PublishedP, string ModelP, string DiffP, string Note, bool Mine, string Spoken)
{
    public string[] Cells => [Source, Powder, Charge, Published, Model, Diff, PublishedP, ModelP, DiffP];
    public bool HasNote => Note.Length > 0;
    /// <summary>The row's buttons say which published load they change or delete.</summary>
    public string Named => string.Join(", ", new[] { Source, Powder, Charge }.Where(x => x.Length > 0 && x != "—"));
    public string EditName => Loc.F("Common.RowName", Loc.T("Manual.Edit"), Named);
    public string DeleteName => Loc.F("Common.RowName", Loc.T("Manual.Delete"), Named);
}

/// <summary>One group (a powder or a cartridge) in the group lists: its bias and spread, as shown.</summary>
public sealed partial class ManualGroupLine(string kind, string name, string count, string velocity, string pressure, string spoken) : ObservableObject
{
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public string Count { get; } = count;
    public string Velocity { get; } = velocity;
    public string Pressure { get; } = pressure;
    public string Spoken { get; } = spoken;
    [ObservableProperty] bool _on;
}

/// <summary>The Manual check sheet. The user types in published loads from their own manuals for
/// the open load (kept private in manual-loads.json, a side file; never shipped, never in a bundle). Each is run through
/// GMP's engine on its own copy of the load (<see cref="ManualCheck"/>) and set beside the published velocity, and the
/// published pressure where one is given; the bias and spread of model − published per powder and per cartridge, and a
/// chart of model against published. A link to Powder Calibration for a powder the model is off on. The load is never
/// changed. Every model number is a model estimate: not load data, and no advice.</summary>
public sealed partial class ManualViewModel : ObservableObject
{
    public const string PowderGroups = "powder", CartridgeGroups = "cartridge";

    SideBook<ManualLoadsFile>? _book;
    UnitSet _units = UnitSet.Metric;
    int _ticket;
    bool _failed;
    IReadOnlyList<ManualResult> _results = [];
    readonly LinkChecks _links = new();

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The settings the engine runs with (the open load's when there is one).</summary>
    public Func<Settings> Settings { get; set; } = () => new Settings();
    /// <summary>Every powder in the database and the user's own entries, as the powder lists have them.</summary>
    public Func<IReadOnlyList<PowderRow>> PowderRows { get; set; } = () => [];
    /// <summary>Opens Powder Calibration (the shell closes this sheet first).</summary>
    public Action? OpenCalibration { get; set; }
    /// <summary>The barrels of the Rifles sheet: picking one fills the barrel length box.</summary>
    public Func<IReadOnlyList<BarrelSetup>> Barrels { get; set; } = () => [];
    public System.Collections.ObjectModel.ObservableCollection<BarrelSetup> BarrelChoices { get; } = [];
    [ObservableProperty] BarrelSetup? _barrelChoice;
    [ObservableProperty] bool _hasBarrelChoices;
    bool _fillingBarrels;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Runs the check off the UI thread (tests and the screenshots run it in place).</summary>
    public Func<Func<IReadOnlyList<ManualResult>>, Task<IReadOnlyList<ManualResult>>> RunWork { get; set; } = work => Task.Run(work);

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote), nameof(CanEdit))] string _loadNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsThisLoad))] bool _allLoads;

    // the form
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _sourceText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _powderText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _chargeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _barrelText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _oalText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _velocityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _pressureText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFormNote))] string _formNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEditing), nameof(SaveText))] string? _editingId;

    // the results
    [ObservableProperty] bool _running;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLines))] IReadOnlyList<ManualLine> _lines = [];
    [ObservableProperty] IReadOnlyList<string> _headers = [];
    [ObservableProperty] IReadOnlyList<ManualGroupLine> _powderGroupLines = [];
    [ObservableProperty] IReadOnlyList<ManualGroupLine> _cartridgeGroupLines = [];
    [ObservableProperty] string _summary = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResultNote))] string _resultNote = "";
    [ObservableProperty] ManualChartModel _velocityChart = ManualChartModel.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPressureChart))] ManualChartModel _pressureChart = ManualChartModel.Empty;
    [ObservableProperty] string _velocityChartName = "";
    [ObservableProperty] string _pressureChartName = "";
    [ObservableProperty] string _chargeUnit = "";
    [ObservableProperty] string _barrelUnit = "";
    [ObservableProperty] string _oalUnit = "";
    [ObservableProperty] string _velocityUnit = "";
    [ObservableProperty] string _pressureUnit = "";

    /// <summary>The group picked in a group list ("" none): its dots are drawn strong on the charts.</summary>
    public string PickedKind { get; private set; } = "";
    public string PickedName { get; private set; } = "";

    public bool IsThisLoad => !AllLoads;
    public bool CanEdit => !ReadOnly && LoadNote.Length == 0;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasFormNote => FormNote.Length > 0;
    public bool HasResultNote => ResultNote.Length > 0;
    public bool HasLines => Lines.Count > 0;
    public bool HasPressureChart => PressureChart.Points.Count > 0;
    public bool IsEditing => EditingId != null;
    public string SaveText => Loc.T(IsEditing ? "Manual.SaveRow" : "Manual.AddRow");
    /// <summary>Something is typed in the form and not yet added (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (SourceText + PowderText + ChargeText + BarrelText + OalText + VelocityText + PressureText).Trim().Length > 0;
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public ManualLoadsFile? Data => _book?.Data;
    /// <summary>The results shown (tests).</summary>
    public IReadOnlyList<ManualResult> Results => _results;
    /// <summary>The run going on (tests wait for it).</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = Store is { } st ? ManualLoads.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        IsOpen = true;
        FillBarrels();
        Relabel();
        Reload();
    }

    void FillBarrels()
    {
        _fillingBarrels = true;
        BarrelChoices.Clear();
        IReadOnlyList<BarrelSetup> all;
        try { all = Barrels(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = []; }
        if (all.Count > 0)
        {
            BarrelChoices.Add(new("", Loc.T("Manual.BarrelTyped"), null, null));
            foreach (var b in all) BarrelChoices.Add(b);
        }
        HasBarrelChoices = BarrelChoices.Count > 0;
        BarrelChoice = BarrelChoices.FirstOrDefault();
        _fillingBarrels = false;
    }

    /// <summary>A barrel picked from the Rifles sheet fills the barrel length box with its length (left as typed when
    /// the barrel has none); it is only a way to type it, so the published load keeps a number, not a link.</summary>
    partial void OnBarrelChoiceChanged(BarrelSetup? value)
    {
        if (_fillingBarrels || value is not { Id.Length: > 0, LengthM: { } m } || !BatchInputs.Accepts(Fields.BarrelLength, m)) return;
        var u = Format.UnitOf(Fields.BarrelLength, _units);
        BarrelText = Format.Editable(Format.Number(u.FromBase(m), u.Decimals));
    }

    /// <summary>Asks the user (the shell's question: title, text, the primary and secondary buttons' texts; it answers
    /// "primary", "secondary" or "cancel"). Unset, nothing typed is ever let go: the sheet stays open.</summary>
    public Func<string, string, string, string, Task<string>> Ask { get; set; } = (_, _, _, _) => Task.FromResult("cancel");

    /// <summary>The sheet's own close (its button, Esc, the quit, Powder Calibration's link). A
    /// published load typed in the form and not added is asked about first: add it (or save the edit), close without
    /// it, or stay. Adding that does not read (a box marked) or a write that fails keeps the sheet open, saying why;
    /// asked again, "close without it" always closes, so a full disk never traps the sheet or the quit. True when the
    /// sheet is closed.</summary>
    [RelayCommand]
    public async Task<bool> TryClose()
    {
        if (!IsOpen) return true;
        if (!HasDraft) { Close(); return true; }
        string answer = await Ask(Loc.T("Manual.DraftTitle"), Loc.T("Manual.DraftText"), CanEdit ? SaveText : "", Loc.T("Manual.DraftDrop"));
        if (!IsOpen) return true;
        if (answer == "secondary") { Close(); return true; }
        if (answer != "primary") return false;
        SaveRow();
        if (HasDraft) return false;   // a box that does not read, or the write failed: said, and the form kept
        Close();
        return true;
    }

    /// <summary>Closes the sheet at once. What is typed in the form and not added is let go (the sheet's own close,
    /// <see cref="TryClose"/>, asks first); a run going on is dropped.</summary>
    public void Close()
    {
        _ticket++;
        Running = false;
        ClearForm();
        IsOpen = false;
        ClearResults();
    }

    /// <summary>The results and every row, group and dot made from them are let go as the sheet closes, so a
    /// long check (thousands of published loads) holds no memory while it is shut; opening runs the check again.</summary>
    void ClearResults()
    {
        _results = [];
        _failed = false;
        Lines = [];
        PowderGroupLines = [];
        CartridgeGroupLines = [];
        Summary = "";
        ResultNote = "";
        VelocityChart = ManualChartModel.Empty;
        PressureChart = ManualChartModel.Empty;
        VelocityChartName = "";
        PressureChartName = "";
    }

    public void Relocalize()
    {
        Relabel();
        if (IsOpen) Show();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        Relabel();
        if (IsOpen) Show();
    }

    /// <summary>A column heading's unit goes on its own line, so a narrow column never breaks
    /// "(ft/s)" after its slash or squeezes the name beside it ("Model (ft/ / s)").</summary>
    internal static string UnitBelow(string heading, string unit) =>
        heading.Replace(" (" + unit + ")", "\n(" + unit + ")").Replace("\uFF08" + unit + "\uFF09", "\n\uFF08" + unit + "\uFF09");   // Zh writes the unit in full-width brackets, no space

    void Relabel()
    {
        ChargeUnit = Format.Label(Format.ChargeUnit(_units));
        BarrelUnit = Format.Label(Format.UnitOf(Fields.BarrelLength, _units));
        OalUnit = Format.Label(Format.UnitOf(Fields.Oal, _units));
        VelocityUnit = Format.Label(_units.Result(Quantity.Velocity));
        PressureUnit = Format.Label(_units.Result(Quantity.Pressure));
        Headers =
        [
            Loc.T("Manual.ColSource"), Loc.T("Manual.ColPowder"), UnitBelow(Loc.F("Manual.ColCharge", ChargeUnit), ChargeUnit),
            UnitBelow(Loc.F("Manual.ColPublished", VelocityUnit), VelocityUnit), UnitBelow(Loc.F("Manual.ColModel", VelocityUnit), VelocityUnit),
            UnitBelow(Loc.F("Manual.ColDiff", VelocityUnit), VelocityUnit), UnitBelow(Loc.F("Manual.ColPublishedP", PressureUnit), PressureUnit),
            UnitBelow(Loc.F("Manual.ColModelP", PressureUnit), PressureUnit), UnitBelow(Loc.F("Manual.ColDiffP", PressureUnit), PressureUnit),
        ];
        OnPropertyChanged(nameof(SaveText));
    }

    // ── the load ─────────────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>Re-reads the open load and the file and runs the check again.</summary>
    void Reload()
    {
        var s = CurrentLoad();
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Manual.Unsaved");
        LoadNote = s == null ? Loc.T("Manual.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Manual.NotSaved") : "";
        CanUndo = _book?.CanUndo == true;
        CanRedo = _book?.CanRedo == true;
        Checking = Check();
    }

    /// <summary>One load to check, as taken on the UI thread: its published loads copied, and the open load's document
    /// (null: another load, read from its file by <see cref="Read"/> off the UI thread).</summary>
    sealed record Planned(LoadLink Link, System.Xml.Linq.XDocument? Open, List<PublishedLoad> Rows);

    /// <summary>The loads to check: the open one (as it is now, unsaved edits and all), or every load with published loads.
    /// Only what lives on the UI thread is taken here (the rows copied, the open load's snapshot); the
    /// other loads' files are looked at and read by <see cref="Read"/>, inside the work run off the UI thread.</summary>
    List<Planned> Cases()
    {
        var cases = new List<Planned>();
        if (_book == null) return cases;
        var s = CurrentLoad();
        var link = Link;
        var data = _book.Data;
        if (!AllLoads)
        {
            if (s != null && link != null && ManualLoads.LoadOf(data, link) is { } mine)
                cases.Add(new(link, s.Doc.Snapshot(), mine.Rows.Select(ManualLoads.Copy).ToList()));
            return cases;
        }
        foreach (var set in data.Loads)
        {
            var rows = set.Rows.Select(ManualLoads.Copy).ToList();
            if (s != null && link != null && BrassLots.PathComparer.Equals(set.Load.Path, link.Path))
                cases.Add(new(link, s.Doc.Snapshot(), rows));
            else
                cases.Add(new(set.Load, null, rows));
        }
        return cases;
    }

    /// <summary>The loads' files looked at and read (run off the UI thread, with the work): a load that is not the open
    /// one is checked against its link and read when it is found. The link cache is shared by runs that overlap, so it
    /// is held while it is used.</summary>
    static List<ManualCase> Read(List<Planned> planned, LinkChecks links)
    {
        var cases = new List<ManualCase>(planned.Count);
        foreach (var p in planned)
        {
            if (p.Open != null) { cases.Add(new(p.Link, p.Open, LinkState.Found, p.Rows)); continue; }
            LinkState state;
            lock (links) state = links.Check(p.Link);
            System.Xml.Linq.XDocument? load = null;
            if (state == LinkState.Found)
            {
                try { load = GrtLoadFile.Open(p.Link.Path).Snapshot(); }
                catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("opening a load for the manual check", e); state = LinkState.Moved; }
            }
            cases.Add(new(p.Link, load, state, p.Rows));
        }
        return cases;
    }

    /// <summary>Runs the check; a result that comes after another run started, or after the sheet closed, is dropped.</summary>
    async Task Check()
    {
        int ticket = ++_ticket;
        var cases = Cases();
        _failed = false;
        if (cases.Sum(c => c.Rows.Count) == 0)
        {
            _results = [];
            Running = false;
            Show();
            return;
        }
        var settings = CurrentLoad()?.Settings ?? Settings();
        IReadOnlyList<PowderRow> powders;
        try { powders = PowderRows(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("listing the powders", e); powders = []; }
        Running = true;
        IReadOnlyList<ManualResult>? results = null;
        var links = _links;
        try { results = await RunWork(() => ManualCheck.Run(Read(cases, links), settings, powders)); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the manual check", e); }
        if (ticket != _ticket || !IsOpen) return;
        Running = false;
        _results = results ?? [];
        _failed = results == null;
        Show();
    }

    // ── showing ──────────────────────────────────────────────────────────────────────────────────────────────

    string F(double v, UnitDef u, int decimals) => double.IsFinite(v) ? Format.In(v, u, decimals) : "—";
    string Diff(double v, UnitDef u, double pct) => double.IsFinite(v)
        ? Format.Signed(Format.In(v, u, 0)) + " (" + Format.Signed(pct.ToString("+0.0;-0.0;0.0", Loc.Culture) + "%") + ")"
        : "—";

    void Show()
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        var link = Link;
        Lines = _results.Select(r =>
        {
            string powder = r.Powder.Length > 0 ? r.Powder : "—";
            string charge = Format.Charge(r.Row.ChargeKg, _units);
            string pub = F(r.Row.VelocityMs, vu, 0), model = r.Ran ? F(r.SimVelocityMs, vu, 0) : "—", diff = Diff(r.VelocityDiffMs, vu, r.VelocityDiffPct);
            string pubP = r.Row.PressureBar > 0 ? F(r.Row.PressureBar, pu, 0) : "—", modelP = r.Ran ? F(r.SimPressureBar, pu, 0) : "—";
            string diffP = Diff(r.PressureDiffBar, pu, r.PressureDiffPct);
            string note = r.Outcome switch
            {
                ManualOutcome.Ran => "",
                ManualOutcome.NoPowder => Loc.F("Manual.NoPowder", r.Row.Powder),
                ManualOutcome.LoadMoved => Loc.F("Manual.LoadMoved", r.Link.FileName),
                ManualOutcome.LoadChanged => Loc.F("Manual.LoadChanged", r.Link.FileName),
                ManualOutcome.OutOfRange => Loc.T("Manual.OutOfRange"),
                _ => Loc.T("Manual.Refused"),
            };
            if (AllLoads && note.Length == 0) note = r.Link.FileName;
            bool mine = link != null && BrassLots.PathComparer.Equals(r.Link.Path, link.Path) && CanEdit;
            string source = r.Row.Source.Length > 0 ? r.Row.Source : "—";
            string spoken = Loc.F("Manual.RowSpoken", source, powder, charge, ChargeUnit, pub, model, VelocityUnit, diff)
                + (r.Row.PressureBar > 0 ? " " + Loc.F("Manual.RowSpokenP", pubP, modelP, PressureUnit, diffP) : "")
                + (note.Length > 0 ? " " + note : "");
            return new ManualLine(r.Row.Id, source, powder, charge, pub, model, diff, pubP, modelP, diffP, note, mine, spoken);
        }).ToList();

        PowderGroupLines = GroupLines(PowderGroups, ManualCheck.Groups(_results, r => r.Powder), vu, pu);
        CartridgeGroupLines = GroupLines(CartridgeGroups, ManualCheck.Groups(_results, r => r.Cartridge), vu, pu);
        if (!PowderGroupLines.Concat(CartridgeGroupLines).Any(g => g.Kind == PickedKind && g.Name == PickedName)) { PickedKind = ""; PickedName = ""; }
        foreach (var g in PowderGroupLines.Concat(CartridgeGroupLines)) g.On = g.Kind == PickedKind && g.Name == PickedName;

        var all = ManualCheck.Stats(_results);
        int notRun = _results.Count(r => !r.Ran);
        Summary = _results.Count == 0 ? "" : Loc.F("Manual.Summary", Format.Number(all.Count, 0), StatText(all.BiasMs, all.BiasPct, all.SpreadMs, vu));
        ResultNote = _failed ? Loc.T("Manual.RunFailed")
            : _results.Count > 0 ? (notRun > 0 ? Loc.F("Manual.NotRun", Format.Number(notRun, 0)) : "")
            : AllLoads ? Loc.T("Manual.NoneAnywhere") : LoadNote.Length > 0 ? "" : Loc.T("Manual.NoneYet");
        Charts();
    }

    string StatText(double bias, double pct, double spread, UnitDef u) =>
        double.IsFinite(bias)
            ? Loc.F("Manual.Stat", Format.Signed(Format.In(bias, u, 0)), Format.Label(u), Format.Signed(pct.ToString("+0.0;-0.0;0.0", Loc.Culture) + "%"),
                double.IsFinite(spread) ? Format.In(spread, u, 0) : "—")
            : "—";

    List<ManualGroupLine> GroupLines(string kind, IReadOnlyList<ManualGroup> groups, UnitDef vu, UnitDef pu) => groups.Select(g =>
    {
        var s = g.Stats;
        string count = Loc.F("Manual.GroupCount", Format.Number(s.Count, 0), Format.Number(g.Results.Count, 0));
        string v = s.Count > 0 ? StatText(s.BiasMs, s.BiasPct, s.SpreadMs, vu) : "—";
        string p = s.PressureCount > 0 ? Loc.F("Manual.GroupPressure", Format.Number(s.PressureCount, 0), StatText(s.PressureBiasBar, s.PressureBiasPct, s.PressureSpreadBar, pu)) : Loc.T("Manual.NoPressure");
        return new ManualGroupLine(kind, g.Name, count, v, p, Loc.F("Manual.GroupSpoken", g.Name, count, v, p));
    }).ToList();

    void Charts()
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        bool Picked(ManualResult r) => PickedKind.Length > 0
            && string.Equals(PickedKind == PowderGroups ? r.Powder : r.Cartridge, PickedName, StringComparison.CurrentCultureIgnoreCase);
        var ran = _results.Where(r => r.Ran).ToList();
        VelocityChart = new ManualChartModel(ran.Select(r => new ManualPoint(vu.FromBase(r.Row.VelocityMs), vu.FromBase(r.SimVelocityMs), Picked(r))).ToList(), VelocityUnit)
        {
            PublishedName = Loc.T("Manual.AxisPublished"), ModelName = Loc.T("Manual.AxisModel"),
        };
        PressureChart = new ManualChartModel(ran.Where(r => r.HasPressure).Select(r => new ManualPoint(pu.FromBase(r.Row.PressureBar), pu.FromBase(r.SimPressureBar), Picked(r))).ToList(), PressureUnit)
        {
            PublishedName = Loc.T("Manual.AxisPublished"), ModelName = Loc.T("Manual.AxisModel"), Pressure = true,
        };
        var sv = ManualCheck.Stats(ran);
        VelocityChartName = Loc.F("Manual.VelocityChartName", Format.Number(VelocityChart.Points.Count, 0), StatText(sv.BiasMs, sv.BiasPct, sv.SpreadMs, vu));
        PressureChartName = Loc.F("Manual.PressureChartName", Format.Number(PressureChart.Points.Count, 0),
            StatText(sv.PressureBiasBar, sv.PressureBiasPct, sv.PressureSpreadBar, pu));
    }

    // ── scope and groups ─────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void UseThisLoad() { if (!AllLoads) return; AllLoads = false; Reload(); }

    [RelayCommand]
    void UseAllLoads() { if (AllLoads) return; AllLoads = true; Reload(); }

    /// <summary>Picks a group (its dots drawn strong); the same group again takes the pick away.</summary>
    [RelayCommand]
    void PickGroup(ManualGroupLine? g)
    {
        if (g == null) return;
        bool same = g.Kind == PickedKind && g.Name == PickedName;
        PickedKind = same ? "" : g.Kind;
        PickedName = same ? "" : g.Name;
        foreach (var x in PowderGroupLines.Concat(CartridgeGroupLines)) x.On = x.Kind == PickedKind && x.Name == PickedName;
        Charts();
    }

    [RelayCommand]
    void GoToCalibration() => OpenCalibration?.Invoke();

    // ── the form ─────────────────────────────────────────────────────────────────────────────────────────────

    bool Read(string text, UnitDef u, bool optional, out double baseValue)
    {
        baseValue = 0;
        if (text.Trim().Length == 0) return optional;
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return false;
        baseValue = u.ToBase(v);
        return double.IsFinite(baseValue) && baseValue >= 0 && (optional || baseValue > 0);
    }

    /// <summary>Adds the published load typed in (or saves the one being edited): one undo step of the sheet. Says what does
    /// not read and keeps the form as typed.</summary>
    [RelayCommand]
    public void SaveRow()
    {
        FormNote = "";
        if (!CanEdit || _book == null || Link is not { } link) return;
        if (!Read(ChargeText, Format.ChargeUnit(_units), false, out double kg)) { FormNote = Loc.T("Manual.ChargeBad"); return; }
        if (!Read(VelocityText, _units.Result(Quantity.Velocity), false, out double ms)) { FormNote = Loc.T("Manual.VelocityBad"); return; }
        if (!Read(PressureText, _units.Result(Quantity.Pressure), true, out double bar)) { FormNote = Loc.T("Manual.PressureBad"); return; }
        if (!Read(BarrelText, Format.UnitOf(Fields.BarrelLength, _units), true, out double barrel)) { FormNote = Loc.T("Manual.BarrelBad"); return; }
        if (!Read(OalText, Format.UnitOf(Fields.Oal, _units), true, out double oal)) { FormNote = Loc.T("Manual.OalBad"); return; }
        string powder = "";
        bool user = false;
        string typed = PowderText.Trim();
        if (typed.Length > 0)
        {
            IReadOnlyList<PowderRow> rows;
            try { rows = PowderRows(); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("listing the powders", e); rows = []; }
            var found = Explorer.TradeoffViewModel.Match(rows, typed);
            if (found.Count != 1)
            {
                FormNote = found.Count == 0 ? Loc.F("Manual.PowderNoMatch", typed) : Loc.F("Manual.PowderManyMatch", Format.Number(found.Count, 0), typed);
                return;
            }
            powder = PowderSynth.Text(found[0]);
            user = found[0].User;
        }
        var row = new PublishedLoad
        {
            Id = EditingId ?? ManualLoads.NewId(), Source = SourceText.Trim(), Powder = powder, PowderUser = user,
            ChargeKg = kg, BarrelM = barrel, OalM = oal, VelocityMs = ms, PressureBar = bar,
        };
        if (!ManualLoads.InRange(row)) { FormNote = Loc.T("Manual.OutOfRangeTyped"); return; }
        if (!Change(f => ManualLoads.Put(f, link, row))) return;
        Say?.Invoke(Loc.T(EditingId == null ? "Manual.Added" : "Manual.Saved"));
        ClearForm();
    }

    [RelayCommand]
    void CancelEdit() => ClearForm();

    void ClearForm()
    {
        EditingId = null;
        SourceText = PowderText = ChargeText = BarrelText = OalText = VelocityText = PressureText = "";
        FormNote = "";
        _fillingBarrels = true;
        BarrelChoice = BarrelChoices.FirstOrDefault();
        _fillingBarrels = false;
    }

    /// <summary>Puts a row of the open load into the form to change it.</summary>
    [RelayCommand]
    public void EditRow(ManualLine? line)
    {
        if (line == null || !CanEdit || _book == null || Link is not { } link) return;
        var r = ManualLoads.LoadOf(_book.Data, link)?.Rows.LastOrDefault(x => x.Id == line.Id);
        if (r == null) return;
        string Show(double v, UnitDef u) => v > 0 ? Format.Editable(Format.Number(u.FromBase(v), u.Decimals)) : "";
        EditingId = r.Id;
        SourceText = r.Source;
        PowderText = r.Powder;
        ChargeText = Format.Editable(Format.Charge(r.ChargeKg, _units));
        BarrelText = Show(r.BarrelM, Format.UnitOf(Fields.BarrelLength, _units));
        OalText = Show(r.OalM, Format.UnitOf(Fields.Oal, _units));
        VelocityText = Show(r.VelocityMs, _units.Result(Quantity.Velocity));
        PressureText = Show(r.PressureBar, _units.Result(Quantity.Pressure));
        FormNote = "";
        // Said, and the view puts the keys on Source in the form
        Say?.Invoke(Loc.F("Manual.Editing", line.Named));
        EditStarted?.Invoke();
    }

    /// <summary>A row was put into the form to change it: the view moves the keys to Source.</summary>
    public event Action? EditStarted;

    [RelayCommand]
    public void DeleteRow(ManualLine? line)
    {
        if (line == null || !CanEdit || _book == null || Link is not { } link) return;
        if (!Change(f => ManualLoads.Remove(f, link, line.Id))) return;
        if (EditingId == line.Id) ClearForm();
        Say?.Invoke(Loc.T("Manual.Deleted"));
    }

    bool Change(Action<ManualLoadsFile> edit)
    {
        if (_book == null) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Manual.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Manual.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Manual.NotWritten"), problem);
        Reload();
    }
}
