using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Measure;

/// <summary>One measurement tab of the load, as a button in the sheet row.</summary>
public sealed partial class SheetTab(int index, string title, bool on, Action<int> pick) : ObservableObject
{
    public int Index => index;
    public string Title => title;
    public bool On => on;
    [RelayCommand] void Pick() => pick(index);
}

/// <summary>A measured charge in the sheet's table: its numbers as text, in the user's units.</summary>
public sealed record ChargeRow(int Index, string Name, string Charge, string Shots, string Avg, string Sd, string Es, string Pressure, bool NoMass)
{
    /// <summary>The row in words, with its units, for a screen reader.</summary>
    public string Spoken { get; init; } = "";
    /// <summary>A list row with no name of its own is read by its ToString(): the words, never a record dump.</summary>
    public override string ToString() => Spoken;
}

/// <summary>One shot of the chosen charge. Its velocity and pressure can be typed; it can be left out of the stats.</summary>
public sealed partial class ShotRow : ObservableObject
{
    readonly Action<ShotRow, string> _velocity, _pressure;
    readonly Action<ShotRow> _toggle, _delete;

    internal ShotRow(int index, string velocity, string pressure, bool excluded,
        Action<ShotRow, string> setVelocity, Action<ShotRow, string> setPressure, Action<ShotRow> toggle, Action<ShotRow> delete)
    {
        (Index, _shownVelocity, _shownPressure, Excluded) = (index, velocity, pressure, excluded);
        (_velocity, _pressure, _toggle, _delete) = (setVelocity, setPressure, toggle, delete);
    }

    public int Index { get; }
    public string Number => (Index + 1).ToString(Loc.Culture);
    public bool Excluded { get; }
    public double Fade => Excluded ? 0.45 : 1;
    public string ToggleTip => Excluded ? Loc.T("Measure.UseThisShot") : Loc.T("Measure.LeaveThisShotOut");
    readonly string _shownVelocity, _shownPressure;
    public string Velocity { get => _shownVelocity; set { if (value != _shownVelocity) _velocity(this, value); } }
    public string Pressure { get => _shownPressure; set { if (value != _shownPressure) _pressure(this, value); } }
    [RelayCommand] void Toggle() => _toggle(this);
    [RelayCommand] void Delete() => _delete(this);
}

/// <summary>A row of Chrono vs Sim: a measured charge against the load simulated at it.</summary>
public sealed record ChronoRow(string Name, string Charge, string Shots, string Measured, string Sd, string Sim, string Diff, string Tone);

/// <summary>The Measured page: the load's chronograph shots, kept in the load as GMP keeps them (measurement tabs), with
/// GMP's avg / SD / ES, and Chrono vs Sim (GMP's) for the sheet shown. Calibration and Auto Fit start from here.</summary>
public sealed partial class MeasureViewModel : ObservableObject
{
    LoadSession? _session;
    UnitSet _units = UnitSet.Imperial;
    IReadOnlyList<MeasureSheet> _sheets = [];
    long _sheetId;
    bool _showing;
    long _run;

    public Action<Action> Post { get; set; } = UiJobs.Post;
    public Task Running { get; private set; } = Task.CompletedTask;
    public Action<string>? Say { get; set; }
    /// <summary>Opens Powder Calibration / OBT Auto Fit for the load (the shell's sheets).</summary>
    public Action? Calibrate { get; set; }
    public Action? AutoFit { get; set; }
    /// <summary>Opens the Import sheet.</summary>
    public Action? ImportFiles { get; set; }
    [RelayCommand] void Import() => ImportFiles?.Invoke();
    /// <summary>The chosen sheet's hidden ID (0 when the load has none).</summary>
    public long CurrentSheetId => Sheet?.Id ?? 0;
    /// <summary>Shows the sheet with this ID (after an import into it).</summary>
    public void Select(long id)
    {
        Reload();
        int i = _sheets.ToList().FindIndex(t => t.Id == id);
        if (i >= 0) PickSheet(i);
    }

    public ObservableCollection<SheetTab> Sheets { get; } = [];
    public ObservableCollection<ChargeRow> Charges { get; } = [];
    public ObservableCollection<ShotRow> Shots { get; } = [];
    public ObservableCollection<ChronoRow> ChronoRows { get; } = [];
    /// <summary>"Spread and trend": how sure the sheet's numbers are, and its ladder read for a trend.</summary>
    public MeasureStats Stats { get; } = new();
    /// <summary>The lower card shows "Spread and trend" in place of Chrono vs Sim.</summary>
    [ObservableProperty] bool _showStats;
    /// <summary>The lower card shows the shot chart in place of Chrono vs Sim.</summary>
    [ObservableProperty] bool _showShots;
    public bool ShowSim => !ShowStats && !ShowShots;
    partial void OnShowStatsChanged(bool value) { if (value) ShowShots = false; OnPropertyChanged(nameof(ShowSim)); }
    partial void OnShowShotsChanged(bool value) { if (value) ShowStats = false; OnPropertyChanged(nameof(ShowSim)); }
    /// <summary>The shot chart shows the chosen charge alone (x = shot number) instead of every charge.</summary>
    [ObservableProperty] bool _oneCharge;
    partial void OnOneChargeChanged(bool value) => ShowShotChart();
    [ObservableProperty] ShotChartModel _shotChart = ShotChartModel.Empty;
    /// <summary>The shot chart has a pressure to show (its legend).</summary>
    [ObservableProperty] bool _shotPressure;
    /// <summary>Merge charges: whether the chosen ones can, and if not, why.</summary>
    [ObservableProperty] bool _canMerge;
    [ObservableProperty] string _mergeTip = "";
    /// <summary>The reason shown under the header while two or more charges are chosen that cannot merge ("" when none).</summary>
    [ObservableProperty] string _mergeWhy = "";
    IReadOnlyList<int> _picked = [];
    /// <summary>The chosen charge's SD with its 90 % interval, and the plain warning under 5 shots ("" when none).</summary>
    [ObservableProperty] string _sdRangeText = "";
    [ObservableProperty] string _fewText = "";

    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _hasSheets;
    [ObservableProperty] bool _hasCharges;
    [ObservableProperty] int _selected = -1;
    [ObservableProperty] bool _hasCharge;
    /// <summary>The chosen charge takes typed or pasted shots: not a LabRadar series (GMP's CanAddShot).</summary>
    [ObservableProperty] bool _canAddShots = true;
    [ObservableProperty] string _sheetTitle = "";
    /// <summary>The sheet's tab is ticked "Show in report" (GMP's box; the load card follows it as GMP's report does).</summary>
    [ObservableProperty] bool _showOnCard;
    [ObservableProperty] string _countText = "";
    [ObservableProperty] string _avgText = "–";
    [ObservableProperty] string _sdText = "–";
    [ObservableProperty] string _esText = "–";
    [ObservableProperty] string _pressureText = "–";
    [ObservableProperty] bool _hasPressure;
    [ObservableProperty] string _pasteText = "";
    [ObservableProperty] string _pasteHint = "";
    [ObservableProperty] bool _massBad;
    [ObservableProperty] LadderChartModel _chronoChart = LadderChartModel.Empty;
    [ObservableProperty] bool _hasChrono;
    [ObservableProperty] bool _chronoBusy;
    [ObservableProperty] string _chronoSummary = "";
    [ObservableProperty] string _chronoBest = "";
    string _chargeName = "", _chargeMass = "";
    /// <summary>The grouped numbers the sheet shows in its boxes ("2,850"): they read back as shown; typing goes by GMP's rules.</summary>
    readonly ShownNumbers _grouped = new();

    /// <summary>The charge name box's hover tip: its name and what it is for.</summary>
    public string ChargeNameTip => Loc.T("Measure.Name") + "\n" + Loc.T("Measure.Tip.ChargeName");

    public string ChargeName
    {
        get => _chargeName;
        set
        {
            if (value == _chargeName) return;
            _chargeName = value;
            if (!_showing && Selected >= 0) { int c = Selected; Do(d => Measurements.SetChargeName(d, _sheetId, c, value.Trim())); }
        }
    }

    public string ChargeMass
    {
        get => _chargeMass;
        set
        {
            if (value == _chargeMass) return;
            _chargeMass = value;
            if (_showing || _session is null || Selected < 0) return;
            if (!_grouped.TryParse(value, out var v) || v <= 0) { MassBad = true; Say?.Invoke(Format.NotANumberHint(value)); return; }
            MassBad = false;
            int c = Selected;
            Do(d => Measurements.SetChargeMass(d, _sheetId, c, ChargeUnit.ToBase(v)));
        }
    }

    UnitDef ChargeUnit => Format.ChargeUnit(_units);
    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);
    UnitDef PressureUnit => _units.Result(Quantity.Pressure);
    public string ChargeUnitLabel => Format.Label(ChargeUnit);
    public string VelocityUnitLabel => Format.Label(VelocityUnit);
    public string PressureUnitLabel => Format.Label(PressureUnit);
    public string ChargeHeader => Loc.F("Measure.ChargeIn", ChargeUnitLabel);
    public string AvgHeader => Loc.F("Measure.AvgIn", Format.Whole(VelocityUnitLabel));
    public string PressureHeader => Loc.F("Measure.PressureIn", PressureUnitLabel);
    public string PasteWatermark => Loc.F("Measure.PasteHere", VelocityUnitLabel, PressureUnitLabel);
    public bool HasPasteHint => PasteHint.Length > 0;
    partial void OnPasteHintChanged(string value) => OnPropertyChanged(nameof(HasPasteHint));
    partial void OnShowOnCardChanged(bool value)
    {
        if (!_showing && Sheet is { } sheet && sheet.ShowInReport != value) Do(d => Measurements.SetShowInReport(d, sheet.Id, value));
    }

    MeasureSheet? Sheet => _sheets.FirstOrDefault(t => t.Id == _sheetId);
    Charge? ChargeAt(int i) => Sheet is { } t && i >= 0 && i < t.Charges.Count ? t.Charges[i] : null;

    bool _editing, _shown;

    /// <summary>True while the page is on screen: only then does a change of the load read the sheets again and run
    /// Chrono vs Sim (screens elsewhere keep scrubbing cheap).</summary>
    public bool Shown
    {
        get => _shown;
        set { if (_shown == value) return; _shown = value; if (value) Reload(); }
    }

    public void Attach(LoadSession? session, UnitSet units)
    {
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _session = session;
        if (session != null) session.InputsChanged += OnInputsChanged;
        _units = units;
        _sheetId = 0;
        _run++;
        HasLoad = session != null;
        Selected = -1;
        if (_shown || session == null) Reload();   // a hidden page reads the load when it is shown
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (_shown) Reload();
        OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));
    }

    public void Relocalize()
    {
        if (_shown) Reload();
        OnPropertyChanged(new PropertyChangedEventArgs(string.Empty));
    }

    /// <summary>The load changed (a shot, the powder, anything): the sheets are read again and Chrono vs Sim is run again.</summary>
    public void Refresh() => Reload();

    void OnInputsChanged(string section, string name)
    {
        if (!_editing && _shown) Reload();
    }

    /// <summary>One of the page's own edits: the load changes once, the page is read again once.</summary>
    void Do(Action<LoadDocument> edit)
    {
        if (_session is not { } s) return;
        _editing = true;
        try { edit(s.Doc); }
        finally { _editing = false; }
        Reload();
    }

    void Reload()
    {
        _showing = true;
        try
        {
            _sheets = _session is { } s ? Measurements.Sheets(s.Doc) : [];
            if (Sheet is null) _sheetId = _sheets.Count > 0 ? _sheets[0].Id : 0;
            HasSheets = _sheets.Count > 0;
            Sheets.Clear();
            for (int i = 0; i < _sheets.Count; i++)
                Sheets.Add(new(i, Title(_sheets[i], i), _sheets[i].Id == _sheetId, PickSheet));
            var sheet = Sheet;
            SheetTitle = sheet is null ? "" : Title(sheet, _sheets.ToList().IndexOf(sheet));
            ShowOnCard = sheet?.ShowInReport ?? false;
            int keep = Selected;
            Charges.Clear();
            var charges = sheet?.Charges ?? [];
            int shots = 0;
            for (int i = 0; i < charges.Count; i++)
            {
                var c = charges[i];
                var m = Measurements.Summary(c);
                shots += m.Shots;
                string name = Measurements.ChargeName(c, i), vu = " " + VelocityUnitLabel;
                var spoken = new List<string> { name };
                if (c.MassKg > 0) spoken.Add(Format.Charge(c.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units)));
                spoken.Add(Loc.F("Measure.RowSpoken", m.Shots.ToString(Loc.Culture), m.VelocityMs is { } v1 ? Speed(v1) + vu : "–",
                    m.SdMs is { } sd1 ? Speed(sd1) + vu : "–", m.EsMs is { } es1 ? Speed(es1) + vu : "–"));
                if (m.PressureBar is { } p1) spoken.Add(Format.In(p1, PressureUnit, 0) + " " + PressureUnitLabel);
                Charges.Add(new(i, name, c.MassKg > 0 ? Format.Charge(c.MassKg, _units) : "–", m.Shots.ToString(Loc.Culture),
                    m.VelocityMs is { } v ? Speed(v) : "–", m.SdMs is { } sd ? Speed(sd) : "–",
                    m.EsMs is { } es ? Speed(es) : "–", m.PressureBar is { } p ? Format.In(p, PressureUnit, 0) : "–",
                    !(c.MassKg > 0)) { Spoken = string.Join(", ", spoken) });
            }
            HasCharges = Charges.Count > 0;
            CountText = sheet is null ? "" : Loc.F("Measure.ChargesAndShots", charges.Count, shots);
            Selected = Charges.Count == 0 ? -1 : Math.Clamp(keep < 0 ? 0 : keep, 0, Charges.Count - 1);
            Stats.Show(charges, _units);
            Pick(Selected < 0 ? [] : [Selected]);
            ShowCharge();
        }
        finally { _showing = false; }
        RunChrono();
    }

    static string Title(MeasureSheet t, int i) => t.Title.Length > 0 ? t.Title : Loc.F("Measure.SheetN", i + 1);
    string Speed(double ms) => Format.In(ms, VelocityUnit, 1);

    partial void OnSelectedChanged(int value)
    {
        if (_showing) return;
        _showing = true;
        try { ShowCharge(); }
        finally { _showing = false; }
    }

    /// <summary>The charges chosen in the table (the table tells; several with Ctrl/Cmd or Shift).</summary>
    public void Pick(IReadOnlyList<int> positions)
    {
        _picked = positions.Distinct().Order().ToList();
        var block = Measurements.CanMerge(Sheet?.Charges ?? [], _picked);
        CanMerge = block == MergeBlock.None;
        string why = block switch
        {
            MergeBlock.Masses => Loc.T("Measure.Merge.Masses"),
            MergeBlock.Series => Loc.T("Measure.Merge.Series"),
            MergeBlock.TooFew => Loc.T("Measure.Merge.Pick"),
            _ => "",
        };
        MergeTip = CanMerge ? Loc.T("Measure.Merge.Tip") : why;
        MergeWhy = block is MergeBlock.Masses or MergeBlock.Series ? why : "";
    }

    [RelayCommand]
    void Merge()
    {
        if (_session is null || Sheet is not { } t || !CanMerge) return;
        var picked = _picked;
        int into = picked[0];
        string name = Measurements.ChargeName(t.Charges[into], into);
        bool done = false;
        Selected = into;
        Do(d => done = Measurements.Merge(d, t.Id, picked));
        if (done) Say?.Invoke(Loc.F("Measure.Merge.Done", picked.Count, name));
    }

    void ShowShotChart()
    {
        var charges = Sheet?.Charges ?? [];
        ShotChart = charges.Count == 0 ? ShotChartModel.Empty
            : ShotChartModel.Of(charges, OneCharge ? Selected : -1, Format.ChargeUnit(_units), VelocityUnit, PressureUnit);
        ShotPressure = ShotChart.Pressure != null;
    }

    void ShowCharge()
    {
        var c = ChargeAt(Selected);
        HasCharge = c != null;
        CanAddShots = c is null || Measurements.CanAddShots(c);
        _chargeName = c?.Name ?? "";
        _grouped.Clear();
        _chargeMass = c is { MassKg: > 0 } ? _grouped.Put(Format.Charge(c.MassKg, _units)) : "";
        MassBad = c is { MassKg: <= 0 };
        OnPropertyChanged(nameof(ChargeName));
        OnPropertyChanged(nameof(ChargeMass));
        Shots.Clear();
        ShowShotChart();
        if (c is null) { AvgText = SdText = EsText = PressureText = "–"; SdRangeText = FewText = ""; HasPressure = false; return; }
        for (int i = 0; i < c.Shots.Count; i++)
        {
            var shot = c.Shots[i];
            Shots.Add(new(i, (c.Velocity(shot) ?? 0) > 0 ? _grouped.Put(Speed(c.Velocity(shot)!.Value)) : "",
                shot.PressureBar > 0 ? _grouped.Put(Format.In(shot.PressureBar, PressureUnit, 0)) : "", shot.Excluded,
                SetVelocity, SetPressure, Toggle, Delete));
        }
        var m = Measurements.Summary(c);
        AvgText = m.VelocityMs is { } v ? Speed(v) : "–";
        SdText = m.SdMs is { } sd ? Speed(sd) : "–";
        EsText = m.EsMs is { } es ? Speed(es) : "–";
        HasPressure = m.PressureBar != null;
        PressureText = m.PressureBar is { } p ? Format.In(p, PressureUnit, 0) : "–";
        var spread = ShotStats.Of(c);
        SdRangeText = spread is { SdLowMs: { } lo, SdHighMs: { } hi } ? Loc.F("Measure.Stats.SdInterval", Speed(lo), Speed(hi), VelocityUnitLabel) : "";
        FewText = spread.Few ? Loc.F("Measure.Stats.FewShots", spread.Shots) : "";
    }

    [RelayCommand] void ShowChronoView() { ShowStats = false; ShowShots = false; }
    [RelayCommand] void ShowStatsView() => ShowStats = true;
    [RelayCommand] void ShowShotsView() => ShowShots = true;
    [RelayCommand] void ShowAllCharges() => OneCharge = false;
    [RelayCommand] void ShowOneCharge() => OneCharge = true;

    void PickSheet(int index)
    {
        if (index < 0 || index >= _sheets.Count) return;
        _sheetId = _sheets[index].Id;
        Selected = -1;
        Reload();
    }

    // ── edits: each one GMP's MeasurementEdit, one undo step; the load's change comes back through Refresh ──

    [RelayCommand]
    void NewSheet()
    {
        if (_session is null) return;
        Selected = -1;
        // the sheet and its first charge: one undo step
        using (_session.Doc.UndoStep())
        {
            Do(d => _sheetId = Measurements.NewSheet(d, Loc.F("Measure.SheetN", _sheets.Count + 1)));
            AddCharge();
        }
    }

    [RelayCommand]
    void RemoveSheet()
    {
        if (_session is null || Sheet is not { } t) return;
        _sheetId = 0;
        Selected = -1;
        Do(d => Measurements.RemoveSheet(d, t.Id));
        Say?.Invoke(Loc.T("Measure.SheetRemoved"));
    }

    [RelayCommand]
    void AddCharge()
    {
        if (_session is null) return;
        if (Sheet is null) Do(d => _sheetId = Measurements.NewSheet(d, Loc.F("Measure.SheetN", 1)));
        int i = -1;
        Do(d => i = Measurements.AddCharge(d, _sheetId));
        if (i >= 0) Selected = i;
    }

    [RelayCommand]
    void DeleteCharge()
    {
        if (_session is null || Selected < 0) return;
        int c = Selected;
        Do(d => Measurements.DeleteCharge(d, _sheetId, c));
    }

    /// <summary>Adds the typed or pasted shots to the chosen charge (a new charge when there is none).</summary>
    [RelayCommand]
    void AddShots()
    {
        if (_session is null) return;
        var read = Measurements.Parse(PasteText, VelocityUnit, PressureUnit, Loc.Culture);
        if (read.Shots.Count == 0) { PasteHint = Loc.T("Measure.NoShotsFound"); return; }
        if (!CanAddShots) return;
        // a new charge (when none is chosen) and its shots: one undo step
        using (_session.Doc.UndoStep())
        {
            if (Selected < 0) AddCharge();
            if (Selected < 0) return;
            int c = Selected;
            PasteText = "";
            PasteHint = read.Skipped > 0 ? Loc.F("Measure.SkippedPieces", read.Skipped) : "";
            Do(d => Measurements.AddShots(d, _sheetId, c, read.Shots));
        }
        Say?.Invoke(Loc.F("Measure.ShotsAdded", read.Shots.Count));
    }

    void SetVelocity(ShotRow row, string text)
    {
        if (_session is null || Selected < 0) return;
        // empty is 0, as in GMP (the shot stays, with no velocity)
        double v = 0;
        if (text.Trim().Length > 0 && (!_grouped.TryParse(text, out v) || v < 0)) { Say?.Invoke(Format.NotANumberHint(text)); Reload(); return; }
        int c = Selected;
        Do(d => Measurements.SetShotVelocity(d, _sheetId, c, row.Index, VelocityUnit.ToBase(v)));
    }

    void SetPressure(ShotRow row, string text)
    {
        if (_session is null || Selected < 0) return;
        double v = 0;
        if (text.Trim().Length > 0 && (!_grouped.TryParse(text, out v) || v < 0)) { Say?.Invoke(Format.NotANumberHint(text)); Reload(); return; }
        int c = Selected;
        Do(d => Measurements.SetShotPressure(d, _sheetId, c, row.Index, PressureUnit.ToBase(v)));
    }

    void Toggle(ShotRow row)
    {
        int c = Selected;
        if (c >= 0) Do(d => Measurements.SetShotExcluded(d, _sheetId, c, row.Index, !row.Excluded));
    }

    void Delete(ShotRow row)
    {
        int c = Selected;
        if (c >= 0) Do(d => Measurements.DeleteShot(d, _sheetId, c, row.Index));
    }

    [RelayCommand] void OpenCalibration() => Calibrate?.Invoke();
    [RelayCommand] void OpenAutoFit() => AutoFit?.Invoke();

    // ── Chrono vs Sim: GMP's, for the sheet shown, off the UI thread (the newest run wins) ──

    void RunChrono()
    {
        long run = ++_run;
        var charges = Sheet?.Charges ?? [];
        if (_session is not { } s || !ChronoSim.Usable(charges))
        {
            ChronoRows.Clear();
            HasChrono = false;
            ChronoBusy = false;
            ChronoChart = LadderChartModel.Empty;
            ChronoSummary = HasCharges ? Loc.T("Measure.NeedsAMassAndAShot") : "";
            ChronoBest = "";
            return;
        }
        var load = s.Doc.Snapshot();
        var settings = s.Settings;
        ChronoBusy = true;
        Running = Task.Run(() =>
        {
            ChronoVsSimResult? r = null;
            try { r = ChronoSim.Compute(load, settings, charges); }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive chrono vs sim failed: {e}"); }
            Post(() =>
            {
                if (run != _run || !ReferenceEquals(s, _session)) return;
                ChronoBusy = false;
                if (r != null) ShowChrono(r);
            });
        });
    }

    /// <summary>Runs Chrono vs Sim now, on this thread (tests, screenshots).</summary>
    public void RunChronoNow()
    {
        var charges = Sheet?.Charges ?? [];
        if (_session is not { } s || !ChronoSim.Usable(charges)) return;
        _run++;
        ChronoBusy = false;
        ShowChrono(ChronoSim.Compute(s.Doc.Snapshot(), s.Settings, charges));
    }

    void ShowChrono(ChronoVsSimResult r)
    {
        var vu = VelocityUnit;
        var cu = ChargeUnit;
        ChronoRows.Clear();
        double tol = r.Rows.Count > 0 ? r.Rows.Average(x => x.MeasuredMs) * ObtAutoFit.TolerancePercent / 100 : 0;
        foreach (var x in r.Rows)
            ChronoRows.Add(new(x.Name, Format.Charge(x.ChargeKg, _units), x.Shots.ToString(Loc.Culture), Speed(x.MeasuredMs),
                x.SdMs is { } sd ? Speed(sd) : "–", x.SimMs is { } sim ? Speed(sim) : "–",
                x.DiffMs is { } d ? Format.Signed((d >= 0 ? "+" : "") + Speed(d)) : "–",
                x.DiffMs is { } g && Math.Abs(g) <= tol ? "ok" : "muted"));
        HasChrono = ChronoRows.Count > 0;
        var ordered = r.Rows.Where(x => x.SimMs != null).OrderBy(x => x.ChargeKg).ToList();
        ChronoChart = ordered.Select(x => x.ChargeKg).Distinct().Count() < 2 ? LadderChartModel.Empty
            : new(ordered.Select(x => new LadderChartPoint(cu.FromBase(x.ChargeKg), vu.FromBase(x.SimMs!.Value), 0, true)).ToList(),
                ChargeUnitLabel, VelocityUnitLabel, PressureUnitLabel)
            {
                ShowPressure = false,
                ChargeDecimals = cu.Symbol == "grain" ? 1 : 2,
                AxisName = Loc.T("Ladder.Charge"),
                MeasuredName = Loc.T("ChronoSim.Measured"),
                Measured = r.Rows.Select(x => new MeasuredPoint(cu.FromBase(x.ChargeKg), vu.FromBase(x.MeasuredMs), x.SdMs is { } sd ? sd / vu.Factor : null)).ToList(),
            };
        ChronoSummary = r.MeanOffsetMs is { } off
            ? Loc.F("ChronoSim.Offset", Format.Signed((off >= 0 ? "+" : "") + Speed(off)), VelocityUnitLabel, r.Matched)
            : Loc.T("ChronoSim.NoSimulation");
        // GMP's line: the name and the charge, so two rows with one name are told apart
        ChronoBest = r.Best is not { SdMs: { } bsd } best ? ""
            : best.Name.Length > 0
                ? Loc.F("ChronoSim.Best", best.Name, Format.Charge(best.ChargeKg, _units), ChargeUnitLabel, Speed(bsd), VelocityUnitLabel)
                : Loc.F("ChronoSim.BestCharge", Format.Charge(best.ChargeKg, _units), ChargeUnitLabel, Speed(bsd), VelocityUnitLabel);
    }

    public string VelocityLegend => Loc.F("Measure.Chart.Velocity", VelocityUnitLabel);
    public string PressureLegend => Loc.F("Measure.Chart.Pressure", PressureUnitLabel);
    public string SimLegend => Loc.F("ChronoSim.SimulatedIn", VelocityUnitLabel);
    public string MeasuredLegend => Loc.T("ChronoSim.MeasuredAvgSd");
}
