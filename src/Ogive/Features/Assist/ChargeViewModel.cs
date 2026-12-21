using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>One target of the charge assistant, typed in a display unit (GMP's ChargeTargetRow).</summary>
public sealed partial class ChargeTargetViewModel : ObservableObject
{
    readonly UnitDef? _unit;
    readonly double _scale;      // display → engine without a unit: % → fraction, ms → ms
    readonly string _format;
    readonly double? _current;   // the engine value of the load's latest result
    readonly Action _changed;

    public ChargeTargetViewModel(ChargeLimit limit, string label, UnitDef? unit, string fixedUnit, double scale, string format, double? current, Action changed)
    {
        (Limit, Label, _unit, _scale, _format, _current, _changed) = (limit, label, unit, scale, format, current, changed);
        Unit = unit is { } u ? Format.Label(u) : fixedUnit;
    }

    public ChargeLimit Limit { get; }
    public string Label { get; }
    public string Unit { get; }
    public bool HasCurrent => _current is > 0;
    public string ClearName => $"{Loc.T("Assist.McClear")}: {Label}";
    public string TakeName => $"{Loc.T("Assist.McTakeCurrent")}: {Label}";
    public string SliderName => $"{Loc.T("Assist.McSlider")}: {Label}";
    [ObservableProperty] string _text = "";
    [ObservableProperty] bool _isReached;
    readonly ShownNumbers _shown = new();   // "52,869" as this box showed it reads back; typing goes by GMP's rules
    public bool IsInvalid => Text.Trim().Length > 0 && !_shown.TryParse(Text, out _);

    partial void OnTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsInvalid));
        OnPropertyChanged(nameof(SliderValue));
        _changed();
    }

    /// <summary>GMP's slider is on the load ratio row only, 0 to 150 % (PowderMassWindow / PowderMassViewModel.SliderValue).</summary>
    public const double SliderMax = 150;
    public bool HasSlider => Limit == ChargeLimit.LoadRatio;

    /// <summary>Where the thumb stands: the box's value, held to 0–150; 0 for no target (GMP's SliderValue getter).</summary>
    public double SliderValue => HasSlider && EngineValue is { } e ? Math.Clamp(e / _scale, 0, SliderMax) : 0;

    /// <summary>A drag asks for a value: it goes to the box with one decimal, like GMP's setter (which ignores a value
    /// the thumb already shows, so a typed 200 % is not rewritten to 150 by the bound slider alone).</summary>
    [RelayCommand]
    void RequestSlider(double value)
    {
        if (!HasSlider || Math.Abs(value - SliderValue) < 1e-9) return;
        Text = Math.Round(Math.Clamp(value, 0, SliderMax), 1).ToString("0.0", Loc.Culture);
    }

    /// <summary>The target in engine units; null when the box is empty, not a number or not above 0 (GMP: 0 = no target).</summary>
    public double? EngineValue => _shown.TryParse(Text, out double v) && v > 0 ? _unit is { } u ? u.ToBase(v) : v * _scale : null;

    public void SetEngine(double engine) => Text = _shown.Put((_unit is { } u ? u.FromBase(engine) : engine / _scale).ToString(_format, Loc.Culture));

    [RelayCommand] void Clear() => Text = "";
    [RelayCommand] void TakeCurrent() { if (_current is { } c) SetEngine(c); }
}

/// <summary>GMP's ★ on the charge row with Ogive's face: the smallest charge, on a 0.01 grain grid, where the first
/// target set is reached, by Grt.Core's <see cref="ChargeSearch"/>. Targets are in the system units (GMP's PowderMassViewModel: the system unit of pressure and velocity, not the result unit), fixed while
/// open; any change clears the result. Apply writes the charge, one undo step.</summary>
public sealed partial class ChargeViewModel : AssistSheet
{
    UnitSet _units = UnitSet.Metric;
    Settings _settings = new();
    double _pmax;
    CancellationTokenSource? _search;

    [ObservableProperty] IReadOnlyList<ChargeTargetViewModel> _rows = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult))] double? _chargeKg;
    [ObservableProperty] string _resultText = "–";
    [ObservableProperty] string _resultUnit = "";
    [ObservableProperty] string _modelText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CalculateText))] bool _busy;

    public bool HasResult => ChargeKg != null;
    public bool HasModelText => ModelText.Length > 0;
    public bool HasPmax => _pmax > 0;
    public string CalculateText => Busy ? Loc.T("Assist.McBusy") : Loc.T("Assist.McCalculate");
    ChargeTargetViewModel? MaxPressure => Rows.FirstOrDefault(r => r.Limit == ChargeLimit.MaxPressure);

    public void Open(LoadSession session, UnitSet units, Settings settings)
    {
        Begin(session);
        _units = units;
        _settings = settings;
        var latest = session.Latest;
        _pmax = latest?.MaxAllowedBar ?? 0;
        var r = latest is { HasNumbers: true } ? latest.Result : null;
        ModelText = latest?.ModelText ?? "";
        Rows =
        [
            Row(ChargeLimit.LoadRatio, "Assist.McLoadRatio", null, "%", 0.01, "0.000", r?.LoadRatio),
            Row(ChargeLimit.MaxPressure, "Assist.McMaxPressure", units[Quantity.Pressure], "", 1, "#,##0", r?.MaxPressure),
            Row(ChargeLimit.MuzzleVelocity, "Assist.McMuzzleVelocity", units[Quantity.Velocity], "", 1, "#,##0.0", r?.MuzzleVelocity),
            Row(ChargeLimit.BarrelTime, "Assist.McBarrelTime", null, "ms", 1, "0.0000", r?.MuzzleTime),
            Row(ChargeLimit.BulletLeadTime, "Assist.McBulletLeadTime", null, "ms", 1, "0.0000", r?.BulletLeadTime10Pmax),
        ];
        ResultUnit = Format.Label(Format.ChargeUnit(units));
        ClearResult();
        Busy = false;
        Changed(nameof(HasPmax), nameof(CanCalculate));
        IsOpen = true;
    }

    ChargeTargetViewModel Row(ChargeLimit l, string key, UnitDef? unit, string fixedUnit, double scale, string format, double? current) =>
        new(l, Loc.T(key), unit, fixedUnit, scale, format, current, TargetChanged);

    public override void Close()
    {
        _search?.Cancel();
        _search = null;
        Busy = false;
        base.Close();
    }

    [RelayCommand] void Pmax15() { if (_pmax > 0) MaxPressure?.SetEngine(_pmax * 0.85); }
    [RelayCommand] void Pmax25() { if (_pmax > 0) MaxPressure?.SetEngine(_pmax * 0.75); }

    void TargetChanged()
    {
        _search?.Cancel();
        _search = null;
        Busy = false;
        ClearResult();
        Changed(nameof(CanCalculate));
    }

    void ClearResult()
    {
        ChargeKg = null;
        ResultText = "–";
        Error = "";
        foreach (var r in Rows) r.IsReached = false;
        Changed(nameof(CanApply));
    }

    ChargeTargets Targets() => new(Value(ChargeLimit.LoadRatio), Value(ChargeLimit.MaxPressure), Value(ChargeLimit.MuzzleVelocity),
        Value(ChargeLimit.BarrelTime), Value(ChargeLimit.BulletLeadTime));
    double? Value(ChargeLimit l) => Rows.FirstOrDefault(r => r.Limit == l)?.EngineValue;

    public bool AnyInvalid => Rows.Any(r => r.IsInvalid);
    public bool CanCalculate => !Busy && !AnyInvalid && Targets().Any;
    public bool CanApply => ChargeKg != null && !Busy;

    public override string Problem =>
        Error.Length > 0 ? Error
        : AnyInvalid ? Format.NotANumberHint(Rows.First(r => r.IsInvalid).Text)
        : !Targets().Any ? Loc.T("Assist.McNoTarget")
        : "";

    [RelayCommand] Task Calculate() => CalculateAsync();

    /// <summary>Searches on a copy of the load, off the screen's thread; a change of target cancels it.</summary>
    public async Task CalculateAsync()
    {
        if (!CanCalculate || Session is not { } s) return;
        ClearResult();
        var targets = Targets();
        var xml = s.Doc.Snapshot();
        var settings = _settings;
        var search = _search = new CancellationTokenSource();
        Busy = true;
        Changed(nameof(CanCalculate), nameof(CanApply));
        ChargeSearchResult found;
        try
        {
            found = await Task.Run(() => ChargeSearch.Find(xml, settings, targets, search.Token));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (ReferenceEquals(search, _search)) { Busy = false; Error = Loc.F("Assist.Failed", Trouble.Reason(e, calculation: true)); Changed(nameof(CanCalculate)); }
            return;
        }
        if (!ReferenceEquals(search, _search)) return;   // overtaken by an edit or closed
        _search = null;
        Busy = false;
        Changed(nameof(CanCalculate));
        if (found.Result is { } fr) ModelText = Simulation.ModelTextOf(fr);
        if (found.Failed) { Error = Loc.T("Assist.Mc" + found.Failure); return; }
        ChargeKg = found.ChargeKg;
        // GMP's PowderMassViewModel: "0.00" gr, "0.000" g
        var unit = Format.ChargeUnit(_units);
        ResultText = unit.FromBase(found.ChargeKg).ToString(unit.Symbol == "grain" ? "0.00" : "0.000", Loc.Culture);
        var hit = ChargeSearch.Reached(targets, found.Result!);
        foreach (var r in Rows) r.IsReached = hit.Contains(r.Limit);
        Changed(nameof(CanApply));
    }

    partial void OnModelTextChanged(string value) => OnPropertyChanged(nameof(HasModelText));

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes the charge found, one undo step.</summary>
    public bool Apply()
    {
        if (!CanApply || ChargeKg is not { } kg) return false;
        return Write(s => s.SetBase(Fields.Charge, kg));
    }
}
