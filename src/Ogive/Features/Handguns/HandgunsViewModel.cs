using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using H = Ogive.Core.Store.Handguns;

namespace Ogive.Features.Handguns;

/// <summary>One number box of the sheet: the text as typed, the text of the stored value, whether it reads. A value is kept
/// in its base unit (m/s, °C, m) and shown in the sheet's units; emptied, a box means "none".</summary>
public sealed partial class HandgunBox : ObservableObject
{
    readonly Func<UnitDef?> _unit;
    readonly Func<double, bool> _ok;
    readonly Func<UnitDef?, int> _decimals;

    internal HandgunBox(string key, Func<UnitDef?> unit, Func<double, bool> ok, Func<UnitDef?, int> decimals)
    {
        Key = key;
        _unit = unit;
        _ok = ok;
        _decimals = decimals;
    }

    public string Key { get; }
    public string Label => Loc.T("Handguns." + Key);
    public string Unit => _unit() is { } u ? Format.Label(u) : "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _text = "";
    [ObservableProperty] string _placeholder = "";
    internal string Stored { get; set; } = "";

    public bool Bad => Text != Stored && !Read(Text, out _);
    public bool Changed => Text != Stored;

    /// <summary>The typed text in the base unit: true with null when emptied, false when it does not read or is out of range.</summary>
    internal bool Read(string text, out double? value)
    {
        value = null;
        if (text.Trim().Length == 0) return true;
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return false;
        double b = _unit() is { } u ? u.ToBase(v) : v;
        if (!double.IsFinite(b) || !_ok(b)) return false;
        value = b;
        return true;
    }

    internal string Show(double? baseValue)
    {
        if (baseValue is not { } b) return "";
        var u = _unit();
        return Format.Editable(Format.Number(u != null ? u.FromBase(b) : b, _decimals(u)));
    }

    /// <summary>Shows the stored value; a draft typed over an unchanged stored value is kept unless <paramref name="force"/>.</summary>
    internal void Fill(double? baseValue, bool force)
    {
        string text = Show(baseValue);
        if (force || Text == Stored || text != Stored) Text = text;
        Stored = text;
        OnPropertyChanged(nameof(Bad));
    }

    internal void Relabel() { OnPropertyChanged(nameof(Label)); OnPropertyChanged(nameof(Unit)); }
}

/// <summary>A segment: a gun's kind, a crimp's type, a check's kind or result.</summary>
public sealed partial class HandgunChoice(string group, string id) : ObservableObject
{
    public string Group { get; } = group;
    public string Id { get; } = id;
    public string Title => Loc.T($"Handguns.{Group}.{(Id.Length > 0 ? Id : "note")}");
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A gun in the list.</summary>
public sealed partial class HandgunRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? Title + ", " + Detail : Title;
    public override string ToString() => Spoken;
}

/// <summary>A crimp of the open load, as shown.</summary>
public sealed record CrimpRow(string Id, string DateText, string Type, string Detail, string Note)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { DateText, Type, Detail, Note }.Where(x => x.Length > 0));
}

/// <summary>A plunk test or feed note of the chosen gun, as shown.</summary>
public sealed record CheckRow(string Id, string DateText, string Kind, string Result, string Load, string Note, bool Failed)
{
    public bool HasResult => Result.Length > 0;
    public bool HasLoad => Load.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { DateText, Kind, Result, Load, Note }.Where(x => x.Length > 0));
}

/// <summary>The Handguns sheet. For the open load: its power factor from the speed the user
/// measured and the bullet's weight in the load (GMP's own IPSC-factor arithmetic), against a threshold the user types, with
/// no match's rules built in; and, as a model estimate, the measured speed carried to the coldest temperature the user expects
/// by GMP's engine (its calculator's powder-temperature step, <see cref="PowerFactor.Cold"/>). A log of the load's crimps.
/// The user's handguns: barrel length, a revolver's cylinder gap (recorded only: no gas-loss model of Ogive's own), notes,
/// and a log of plunk tests and feed notes. All kept in handguns.json (a side file; each change one step of the sheet's own
/// undo). The load is never changed, and nothing here is load advice.</summary>
public sealed partial class HandgunsViewModel : ObservableObject
{
    SideBook<HandgunFile>? _book;
    LoadHandgun? _loose;   // the inputs of a load not yet saved, or of a file another program holds: kept in memory only
    UnitSet _units = UnitSet.Metric;
    string _selected = "";
    (string Name, string Notes) _storedGun = ("", "");

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Today, for a new entry's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public HandgunsViewModel()
    {
        UnitDef Temp() => RangeDays.TemperatureUnit(_units);
        UnitDef Speed() => _units.Result(Quantity.Velocity);
        static int One(UnitDef? _) => 1;
        Velocity = new("Velocity", Speed, PowerFactor.VelocityOk, u => u?.Decimals ?? 0);
        MeasuredAt = new("MeasuredAt", Temp, RangeDays.PowderOk, One);
        Threshold = new("Threshold", () => null, PowerFactor.ThresholdOk, One);
        Cold = new("Cold", Temp, RangeDays.PowderOk, One);
        LoadBoxes = [Velocity, MeasuredAt, Threshold, Cold];
        Barrel = new("Barrel", () => Imperial ? UnitCatalog.Inch : UnitCatalog.Millimetre, H.BarrelOk, u => Imperial ? 2 : 0);
        Gap = new("Gap", () => Imperial ? UnitCatalog.Inch : UnitCatalog.Millimetre, H.GapOk, u => Imperial ? 3 : 2);
        GunBoxes = [Barrel, Gap];
        foreach (var b in LoadBoxes.Concat(GunBoxes))
            b.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(HandgunBox.Text)) OnPropertyChanged(nameof(HasDraft)); };
        Kinds = H.Kinds.Select(k => new HandgunChoice("Kind", k)).ToList();
        CrimpTypes = H.CrimpTypes.Select(k => new HandgunChoice("Crimp", k)).ToList();
        CheckKinds = H.CheckKinds.Select(k => new HandgunChoice("Check", k)).ToList();
        CheckResults = H.Results.Select(k => new HandgunChoice("Result", k)).ToList();
        PickCrimpType(H.Taper);
        PickCheckKind(H.Plunk);
        PickCheckResult(H.Passed);
    }

    public HandgunBox Velocity { get; }
    public HandgunBox MeasuredAt { get; }
    public HandgunBox Threshold { get; }
    public HandgunBox Cold { get; }
    public HandgunBox Barrel { get; }
    public HandgunBox Gap { get; }
    public IReadOnlyList<HandgunBox> LoadBoxes { get; }
    public IReadOnlyList<HandgunBox> GunBoxes { get; }
    public IReadOnlyList<HandgunChoice> Kinds { get; }
    public IReadOnlyList<HandgunChoice> CrimpTypes { get; }
    public IReadOnlyList<HandgunChoice> CheckKinds { get; }
    public IReadOnlyList<HandgunChoice> CheckResults { get; }
    public ObservableCollection<HandgunRow> Guns { get; } = [];
    public ObservableCollection<CrimpRow> Crimps { get; } = [];
    public ObservableCollection<CheckRow> Checks { get; } = [];

    /// <summary>Barrel, gap and diameter: the length row.</summary>
    bool Imperial => UnitRows.LengthImperial(_units);
    UnitDef LengthDef => Imperial ? UnitCatalog.Inch : UnitCatalog.Millimetre;
    public string LengthUnit => Format.Label(LengthDef);
    public string DateHint => Loc.F("Handguns.DateHint", EntryDates.Example(Loc.Culture));

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] string _weightText = "";
    [ObservableProperty] string _pfText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMargin))] string _marginText = "";
    [ObservableProperty] bool _hasCold;
    [ObservableProperty] string _coldText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasColdMargin))] string _coldMarginText = "";
    [ObservableProperty] string _coldNote = "";
    [ObservableProperty] bool _canLog;
    [ObservableProperty] bool _hasCrimps;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoGuns))] bool _hasGuns;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _isRevolver;
    [ObservableProperty] bool _hasChecks;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBarrelNote))] string _barrelNote = "";
    [ObservableProperty] string _gunName = "";
    [ObservableProperty] string _gunNotes = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewCrimpDateBad))] string _newCrimpDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewDiameterBad))] string _newDiameter = "";
    [ObservableProperty] string _newCrimpNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewCheckDateBad))] string _newCheckDate = "";
    [ObservableProperty] string _newCheckNote = "";

    public bool CanEdit => !ReadOnly;
    public bool NoGuns => !HasGuns;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasMargin => MarginText.Length > 0;
    public bool HasColdMargin => ColdMarginText.Length > 0;
    public bool HasBarrelNote => BarrelNote.Length > 0;
    public bool NewCrimpDateBad => EntryDates.Store(NewCrimpDate, Loc.Culture) == null;
    public bool NewCheckDateBad => EntryDates.Store(NewCheckDate, Loc.Culture) == null;
    public bool NewDiameterBad => NewDiameter.Trim().Length > 0 && ParseDiameter() == null;
    public string NewCrimpType { get; private set; } = H.Taper;
    public string NewCheckKind { get; private set; } = H.Plunk;
    public string NewCheckResult { get; private set; } = H.Passed;

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (LoadBoxes.Any(b => b.Changed) || HasSelected && (GunBoxes.Any(b => b.Changed) || (GunName, Lines(GunNotes)) != _storedGun));
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public HandgunFile? Data => _book?.Data;
    /// <summary>The power factor shown for the open load (tests; null: none).</summary>
    public double? Pf { get; private set; }
    /// <summary>The model estimate at the coldest temperature (tests; null: none).</summary>
    public ColdEstimate? Estimate { get; private set; }
    public string Selected => _selected;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = H.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = null;
        string today = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        if (NewCrimpDate.Length == 0) NewCrimpDate = today;
        if (NewCheckDate.Length == 0) NewCheckDate = today;
        Relabel();
        Reload(force: true);
        IsOpen = true;
    }

    /// <summary>Closes the sheet; a box that does not read keeps it open, marked (as the other side sheets), unless the write
    /// itself failed.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    public void Relocalize()
    {
        Relabel();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        Relabel();
        if (IsOpen) Reload(force: true);
    }

    void Relabel()
    {
        foreach (var b in LoadBoxes.Concat(GunBoxes)) b.Relabel();
        foreach (var c in Kinds.Concat(CrimpTypes).Concat(CheckKinds).Concat(CheckResults)) c.Relocalize();
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(DateHint));
    }

    // ── the open load's record ───────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's record (not changed here): the loose one, from the file, or none yet.</summary>
    LoadHandgun? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (_loose != null) return _loose;
            return Link is { } link && _book != null ? H.LoadOf(_book.Data, link) : null;
        }
    }

    static readonly Func<LoadHandgun, double?>[] Getters = [r => r.VelocityMs, r => r.MeasuredAtC, r => r.Threshold, r => r.ColdC];
    static readonly Action<LoadHandgun, double?>[] Setters =
        [(r, v) => r.VelocityMs = v, (r, v) => r.MeasuredAtC = v, (r, v) => r.Threshold = v, (r, v) => r.ColdC = v];

    /// <summary>Writes the boxes that were changed: the load's together (one undo step), the gun's together (one more). False
    /// when one does not read (it stays as typed and marked) or a write failed.</summary>
    public bool Commit() => CommitLoad() & CommitGun();

    bool CommitLoad()
    {
        var changed = LoadBoxes.Select((b, i) => (b, i)).Where(x => x.b.Changed).ToList();
        if (changed.Count == 0) return true;
        if (CurrentLoad() == null) { foreach (var (b, _) in changed) b.Text = b.Stored; return true; }
        var values = new List<(int At, double? Value)>();
        foreach (var (b, i) in changed)
        {
            if (!b.Read(b.Text, out var v)) return false;
            values.Add((i, v));
        }
        return EditLoad(r => { foreach (var (i, v) in values) Setters[i](r, v); });
    }

    bool CommitGun()
    {
        if (_book == null || !HasSelected || ReadOnly) return true;
        bool boxes = GunBoxes.Any(b => b.Changed);
        string name = GunName, notes = Lines(GunNotes);
        if (!boxes && (name, notes) == _storedGun) return true;
        double? barrel = null, gap = null;
        if (Barrel.Changed && !Barrel.Read(Barrel.Text, out barrel)) return false;
        if (Gap.Changed && !Gap.Read(Gap.Text, out gap)) return false;
        bool setBarrel = Barrel.Changed, setGap = Gap.Changed;
        string id = _selected;
        return Change(f =>
        {
            if (H.Find(f, id) is not { } g) return;
            (g.Name, g.Notes) = (name, notes);
            if (setBarrel) g.BarrelM = barrel;
            if (setGap && g.Kind == H.Revolver) g.GapM = gap;
        });
    }

    bool _writeFailed;

    /// <summary>Changes the open load's record: one undo step in handguns.json, or the loose record of an unsaved load (or of
    /// a file held by another program).</summary>
    bool EditLoad(Action<LoadHandgun> edit)
    {
        if (CurrentLoad() == null) return false;
        if (ReadOnly || Link is not { } link || _book == null)
        {
            _loose ??= Current is { } stored ? H.Copy(stored) : new LoadHandgun();
            edit(_loose);
            Reload(force: true);
            return true;
        }
        return Change(f => edit(H.For(f, link)));
    }

    bool Change(Action<HandgunFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Handguns.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(force: done);
        return done;
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void Reload(bool force = false)
    {
        var s = CurrentLoad();
        HasLoad = s != null;
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("Handguns.Unsaved");
        LoadNote = s == null ? Loc.T("Handguns.NoLoad") : LoadLinks.For(s) == null ? Loc.T("Handguns.NotSaved") : "";
        var r = Current;
        for (int i = 0; i < LoadBoxes.Count; i++) LoadBoxes[i].Fill(r is null ? null : Getters[i](r), force);
        CanLog = s != null && Link != null && !ReadOnly && _loose == null;
        ShowLoad(s, r);
        ShowCrimps(r);
        ShowGuns(force);
        CanUndo = _book?.CanUndo == true;
        CanRedo = _book?.CanRedo == true;
        Reloaded?.Invoke();
    }

    // ── the power factor and the model estimate ──────────────────────────────────────────────────────────────────

    (string Key, ColdEstimate? Estimate)? _coldFor;

    static string KeyOf(LoadSession s, double v, double? at, double cold) =>
        string.Join("\n", s.Path ?? "", s.Doc.Snapshot().ToString(SaveOptions.DisableFormatting), s.Settings.GetHashCode(),
            v.ToString("R", System.Globalization.CultureInfo.InvariantCulture), at?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "",
            cold.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

    string Temp(double c) => Format.In(c, RangeDays.TemperatureUnit(_units), 1) + " " + Format.Label(RangeDays.TemperatureUnit(_units));
    string Speed(double ms) => Format.Velocity(ms, _units) + " " + Format.Label(_units.Result(Quantity.Velocity));
    /// <summary>The power factor with GMP's own mask for it ("0", Grt.App ResultView's IPSC result), as
    /// the canvas tile shows it.</summary>
    static string PfShown(double pf) => Format.Number(pf, 0);
    /// <summary>A threshold as typed: whole, or with the decimals it has (at most two).</summary>
    static string ThresholdShown(double t) => Format.Number(t, Math.Round(t) == t ? 0 : Math.Round(t, 1) == t ? 1 : 2);
    /// <summary>A margin with enough decimals that it never reads as nothing: one, two or three, a shortfall too small for
    /// three shown as 0.001 (never rounded to the threshold).</summary>
    static string MarginShown(double m)
    {
        for (int d = 1; d <= 3; d++)
            if (Math.Round(m, d, MidpointRounding.AwayFromZero) > 0) return Format.Number(m, d);
        return Format.Number(0.001, 3);
    }

    /// <summary>A change of speed with its sign ("−38 ft/s", "+12 m/s").</summary>
    string ChangeShown(double ms)
    {
        var u = _units.Result(Quantity.Velocity);
        string t = Format.In(ms, u, 0);
        if (Math.Round(u.FromBase(ms)) > 0) t = "+" + t;
        return Format.Signed(t) + " " + Format.Label(u);
    }

    /// <summary>How the factor stands against the threshold the user typed. The exact factor against the
    /// exact threshold, so any shortfall reads "below" (164.952 against 165 was "At your threshold"); only a difference
    /// within the arithmetic's own rounding (1e-9) reads as at.</summary>
    static string MarginOf(double pf, double? threshold)
    {
        if (threshold is not { } t) return "";
        double m = PowerFactor.Margin(pf, t);
        string th = ThresholdShown(t);
        return Math.Abs(m) <= 1e-9 ? Loc.F("Handguns.AtThreshold", th)
            : m > 0 ? Loc.F("Handguns.Above", MarginShown(m), th) : Loc.F("Handguns.Below", MarginShown(-m), th);
    }

    void ShowLoad(LoadSession? s, LoadHandgun? r)
    {
        Pf = null;
        Estimate = null;
        (WeightText, PfText, MarginText, ColdText, ColdMarginText, ColdNote) = ("", "", "", "", "", "");
        HasCold = false;
        MeasuredAt.Placeholder = "";
        if (s == null) return;
        XDocument snapshot = s.Doc.Snapshot();
        double mass = Core.Downrange.MassKg(snapshot);
        var massUnit = Format.UnitOf(Fields.BulletWeight, _units);
        WeightText = mass > 0 ? Loc.F("Handguns.Weight", Format.In(mass, massUnit) + " " + Format.Label(massUnit)) : Loc.T("Handguns.NoWeight");
        double ownPt;
        try { ownPt = Grt.Engine.GrtLoad.Parse(snapshot).P.pt; }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("reading the load for the handguns sheet", e); return; }
        MeasuredAt.Placeholder = RangeDays.PowderOk(ownPt) ? MeasuredAt.Show(ownPt) : "";
        if (r?.VelocityMs is not { } v) { PfText = Loc.T("Handguns.NoVelocity"); return; }
        if (!(mass > 0)) return;
        double pf = PowerFactor.Of(mass, v);
        Pf = pf;
        PfText = Loc.F("Handguns.PfLine", PfShown(pf));
        MarginText = MarginOf(pf, r.Threshold);
        if (r.ColdC is not { } cold) { ColdNote = Loc.T("Handguns.NoCold"); return; }
        HasCold = true;
        string key = KeyOf(s, v, r.MeasuredAtC, cold);
        if (_coldFor is not { } c || c.Key != key)
        {
            ColdEstimate? est;
            try { est = PowerFactor.Cold(snapshot, s.Settings, v, r.MeasuredAtC, cold); }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running the load for the handguns sheet", e); est = null; }
            _coldFor = c = (key, est);
        }
        Estimate = c.Estimate;
        if (c.Estimate is not { } x || x.VelocityMs is not { } cv)
        {
            ColdNote = Loc.F("Handguns.ColdNoResult", Temp(cold));
            return;
        }
        double coldPf = PowerFactor.Of(mass, cv);
        ColdText = Loc.F("Handguns.ColdLine", Temp(cold), Speed(cv), PfShown(coldPf));
        ColdMarginText = MarginOf(coldPf, r.Threshold);
        ColdNote = x.Outcome switch
        {
            RangeOutcome.SameTemperature => Loc.T("Handguns.ColdSame"),
            RangeOutcome.NoChange => Loc.T("Handguns.ColdNoChange"),
            _ => Loc.F("Handguns.ColdHow", ChangeShown(x.Change!.Value), Temp(x.MeasuredAtC), Temp(cold)),
        };
    }

    // ── the crimp log ────────────────────────────────────────────────────────────────────────────────────────────

    void ShowCrimps(LoadHandgun? r)
    {
        Crimps.Clear();
        if (r != null)
            foreach (var c in H.Newest(r.Crimps, c => c.Date))
                Crimps.Add(new(c.Id, EntryDates.Show(c.Date, Loc.Culture), Loc.T("Handguns.Crimp." + c.Type),
                    c.DiameterM is { } d ? Loc.F("Handguns.DiameterShown", Format.In(d, LengthDef, Imperial ? 4 : 2), LengthUnit) : "", c.Note));
        HasCrimps = Crimps.Count > 0;
    }

    double? ParseDiameter()
    {
        if (!Format.TryParseShown(NewDiameter, Loc.Culture, out double v)) return null;
        double m = LengthDef.ToBase(v);
        return H.DiameterOk(m) ? m : null;
    }

    public void PickCrimpType(string type)
    {
        NewCrimpType = H.CrimpTypes.Contains(type) ? type : H.Taper;
        foreach (var c in CrimpTypes) c.On = c.Id == NewCrimpType;
    }

    [RelayCommand] void ChooseCrimpType(HandgunChoice c) => PickCrimpType(c.Id);

    /// <summary>Adds the crimp typed in the new-entry row to the open (saved) load's log; a date that is not one, or a diameter
    /// that does not read, is not taken.</summary>
    [RelayCommand]
    public void AddCrimp()
    {
        if (!CanLog || Link is not { } link) return;
        Commit();
        string? date = EntryDates.Store(NewCrimpDate, Loc.Culture);
        if (date == null) { Say?.Invoke(Loc.F("Handguns.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        double? d = null;
        if (NewDiameter.Trim().Length > 0 && (d = ParseDiameter()) == null) { Say?.Invoke(Loc.F("Handguns.DiameterNotRead", LengthUnit)); return; }
        var e = new CrimpEntry { Id = H.NewId(), Date = date, Type = NewCrimpType, DiameterM = d, Note = NewCrimpNote.Trim() };
        if (Change(f => H.For(f, link).Crimps.Add(e))) (NewDiameter, NewCrimpNote) = ("", "");
    }

    [RelayCommand]
    public void DeleteCrimp(CrimpRow row)
    {
        if (!CanLog || Link is not { } link || _book == null || H.LoadOf(_book.Data, link) == null) return;
        Change(f => H.For(f, link).Crimps.RemoveAll(c => c.Id == row.Id));
    }

    // ── the guns ─────────────────────────────────────────────────────────────────────────────────────────────────

    void ShowGuns(bool force)
    {
        if (_book is not { } book) return;
        var f = book.Data;
        if (f.Guns.All(g => g.Id != _selected)) _selected = f.Guns.Count > 0 ? f.Guns[0].Id : "";
        for (int i = Guns.Count - 1; i >= 0; i--)
            if (f.Guns.All(g => g.Id != Guns[i].Id)) Guns.RemoveAt(i);
        for (int i = 0; i < f.Guns.Count; i++)
        {
            var g = f.Guns[i];
            int at = -1;
            for (int j = 0; j < Guns.Count; j++) if (Guns[j].Id == g.Id) { at = j; break; }
            HandgunRow row;
            if (at < 0) Guns.Insert(i, row = new HandgunRow(g.Id));
            else { row = Guns[at]; if (at != i) Guns.Move(at, i); }
            row.Title = g.Name.Trim().Length > 0 ? g.Name : Loc.T("Handguns.Unnamed");
            row.Detail = string.Join(" · ", new[] { Loc.T("Handguns.Kind." + g.Kind),
                g.BarrelM is { } b ? Format.In(b, LengthDef, Imperial ? 2 : 0) + " " + LengthUnit : "" }.Where(x => x.Length > 0));
            row.On = g.Id == _selected;
        }
        HasGuns = f.Guns.Count > 0;
        var sel = H.Find(f, _selected);
        HasSelected = sel != null;
        Checks.Clear();
        if (sel == null)
        {
            _storedGun = ("", "");
            (GunName, GunNotes) = _storedGun;
            Barrel.Fill(null, true);
            Gap.Fill(null, true);
            IsRevolver = false;
            BarrelNote = "";
            HasChecks = false;
            return;
        }
        var shownGun = (GunName, Lines(GunNotes));
        bool draft = shownGun != _storedGun;
        var stored = (sel.Name, sel.Notes);
        if (force || !draft || shownGun == stored) (GunName, GunNotes) = stored;
        _storedGun = stored;
        Barrel.Fill(sel.BarrelM, force);
        Gap.Fill(sel.GapM, force);
        IsRevolver = sel.Kind == H.Revolver;
        foreach (var k in Kinds) k.On = k.Id == sel.Kind;
        foreach (var c in H.Newest(sel.Checks, c => c.Date))
            Checks.Add(new(c.Id, EntryDates.Show(c.Date, Loc.Culture), Loc.T("Handguns.Check." + c.Kind),
                c.Result.Length > 0 ? Loc.T("Handguns.Result." + c.Result) : "", c.Load, c.Note, c.Result == H.Failed));
        HasChecks = Checks.Count > 0;
        BarrelNote = BarrelNoteOf(sel);
    }

    /// <summary>The chosen gun's barrel against the load's: GMP's engine runs the load's own, as it is.</summary>
    string BarrelNoteOf(Handgun g)
    {
        if (g.BarrelM is not { } gun || CurrentLoad() is not { } s) return "";
        double load = s.GetBase(Fields.BarrelLength);
        if (!(load > 0) || !double.IsFinite(load)) return "";
        int dec = Imperial ? 2 : 0;
        string a = Format.In(load, LengthDef, dec), b = Format.In(gun, LengthDef, dec);
        return a == b ? Loc.F("Handguns.BarrelSame", a + " " + LengthUnit) : Loc.F("Handguns.BarrelDiffers", a + " " + LengthUnit, b + " " + LengthUnit);
    }

    [RelayCommand]
    void Select(HandgunRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload(force: true);
    }

    [RelayCommand]
    public void NewGun()
    {
        if (ReadOnly || _book == null) return;
        Commit();
        string id = H.NewId();
        if (Change(f => f.Guns.Add(new Handgun { Id = id, Name = Loc.T("Handguns.NewGunName") })))
        {
            _selected = id;
            Reload(force: true);
        }
    }

    [RelayCommand]
    public void DeleteGun()
    {
        if (!HasSelected || ReadOnly) return;
        string id = _selected;
        if (Change(f => H.Delete(f, id))) Say?.Invoke(Loc.T("Handguns.Deleted"));
    }

    [RelayCommand]
    void ChooseKind(HandgunChoice c)
    {
        if (!HasSelected || ReadOnly) return;
        CommitGun();
        string id = _selected, kind = c.Id;
        Change(f =>
        {
            if (H.Find(f, id) is not { } g || g.Kind == kind) return;
            g.Kind = kind;
            if (kind != H.Revolver) g.GapM = null;
        });
    }

    public void PickCheckKind(string kind)
    {
        NewCheckKind = H.CheckKinds.Contains(kind) ? kind : H.Plunk;
        foreach (var c in CheckKinds) c.On = c.Id == NewCheckKind;
    }

    public void PickCheckResult(string result)
    {
        NewCheckResult = H.Results.Contains(result) ? result : "";
        foreach (var c in CheckResults) c.On = c.Id == NewCheckResult;
    }

    [RelayCommand] void ChooseCheckKind(HandgunChoice c) => PickCheckKind(c.Id);
    [RelayCommand] void ChooseCheckResult(HandgunChoice c) => PickCheckResult(c.Id);

    /// <summary>Adds the plunk test or feed note typed in the new-entry row to the chosen gun's log, with the open load's name.</summary>
    [RelayCommand]
    public void AddCheck()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string? date = EntryDates.Store(NewCheckDate, Loc.Culture);
        if (date == null) { Say?.Invoke(Loc.F("Handguns.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        string load = CurrentLoad() is { } s && LoadLinks.IdentityOf(s) is var lid && lid.FileName.Length > 0 ? lid.FileName : "";
        var e = new GunCheck { Id = H.NewId(), Date = date, Kind = NewCheckKind, Result = NewCheckResult, Load = load, Note = NewCheckNote.Trim() };
        string id = _selected;
        if (Change(f => H.Find(f, id)?.Checks.Add(e))) NewCheckNote = "";
    }

    [RelayCommand]
    public void DeleteCheck(CheckRow row)
    {
        if (!HasSelected || ReadOnly) return;
        string id = _selected;
        Change(f => H.Find(f, id)?.Checks.RemoveAll(c => c.Id == row.Id));
    }

    // ── undo ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Handguns.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Handguns.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
