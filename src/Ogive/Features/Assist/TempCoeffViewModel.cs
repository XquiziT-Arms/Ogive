using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>GMP's ★ on the powder temperature row with Ogive's face: the powder's temperature coefficients fitted to
/// velocities measured cold, normal (21 °C) and hot, by Grt.Core's <see cref="TempCoeffSearch"/>. Temperatures are in
/// the powder temperature's unit, velocities in the system unit (GMP's PtViewModel), fixed while open. Any input edit clears the results
/// (GMP's ValueReset). Apply writes tcc and tch in one undo step.</summary>
public sealed partial class TempCoeffViewModel : AssistSheet
{
    UnitDef _temp = UnitSet.Metric["pt", Quantity.Temperature], _vel = UnitSet.Metric[Quantity.Velocity];
    Settings _settings = new();
    bool _hasResult, _opening;
    int _inputs;   // bumped on every input edit; a fit started before an edit is dropped

    /// <summary>Each box named by its row and its column, so Cold's temperature and Cold's
    /// velocity are not both "Cold".</summary>
    static string Named(string row, string column) => Loc.F("Common.RowName", Loc.T(row), Loc.T(column));
    public string ColdTempName => Named("Assist.PtCold", "Assist.PtTemperature");
    public string ColdVName => Named("Assist.PtCold", "Assist.PtVelocity");
    public string NormalVName => Named("Assist.PtNormal", "Assist.PtVelocity");
    public string HotTempName => Named("Assist.PtHot", "Assist.PtTemperature");
    public string HotVName => Named("Assist.PtHot", "Assist.PtVelocity");

    [ObservableProperty] string _tempUnit = "";
    [ObservableProperty] string _velocityUnit = "";
    [ObservableProperty] string _normalTempText = "";
    [ObservableProperty] string _coldTempText = "";
    [ObservableProperty] string _hotTempText = "";
    [ObservableProperty] string _coldVText = "";
    [ObservableProperty] string _normalVText = "";
    [ObservableProperty] string _hotVText = "";
    [ObservableProperty] string _tccText = "";
    [ObservableProperty] string _tchText = "";
    [ObservableProperty] string _modelText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CalculateText))] bool _busy;

    public bool HasModelText => ModelText.Length > 0;
    public string CalculateText => Busy ? Loc.T("Assist.McBusy") : Loc.T("Assist.PtCalculate");

    public void Open(LoadSession session, UnitSet units, Settings settings)
    {
        _opening = true;
        Begin(session);
        _settings = settings;
        _temp = Format.UnitOf(Fields.Temperature, units);
        _vel = units[Quantity.Velocity];
        TempUnit = Format.Label(_temp);
        VelocityUnit = Format.Label(_vel);
        var latest = session.Latest;
        _hasResult = latest is { HasNumbers: true } && latest.Result.MuzzleVelocity > 0;
        ModelText = latest?.ModelText ?? "";
        ColdTempText = ShowTemp(-20);
        HotTempText = ShowTemp(60);
        NormalTempText = ShowTemp(TempCoeffSearch.Reference);
        ColdVText = NormalVText = HotVText = "";
        TccText = TchText = "";
        Busy = false;
        _opening = false;
        InputChanged();
        IsOpen = true;
    }

    public override void Close()
    {
        _inputs++;   // a fit still running is dropped
        Busy = false;
        base.Close();
    }

    /// <summary>Whole degrees, as GMP rounds them (21 °C is 69.8 °F, shown 70).</summary>
    string ShowTemp(double c) => _temp.FromBase(c).ToString("0", Culture);

    partial void OnColdTempTextChanged(string value) => InputChanged();
    partial void OnHotTempTextChanged(string value) => InputChanged();
    partial void OnColdVTextChanged(string value) => InputChanged();
    partial void OnNormalVTextChanged(string value) => InputChanged();
    partial void OnHotVTextChanged(string value) => InputChanged();
    partial void OnTccTextChanged(string value) => Changed(nameof(CanApply), nameof(TccBad));
    partial void OnTchTextChanged(string value) => Changed(nameof(CanApply), nameof(TchBad));
    partial void OnModelTextChanged(string value) => OnPropertyChanged(nameof(HasModelText));

    void InputChanged()
    {
        if (_opening) return;
        _inputs++;
        TccText = TchText = "";
        Error = "";
        Busy = false;
        Changed(nameof(ColdTempBad), nameof(HotTempBad), nameof(ColdVBad), nameof(NormalVBad), nameof(HotVBad), nameof(CanCalculate), nameof(CanApply));
    }

    /// <summary>A box's temperature in °C, rounded to whole degrees as GMP's check does.</summary>
    double? Celsius(string text) => Num(text) is { } v ? Math.Round(_temp.ToBase(v), MidpointRounding.AwayFromZero) : null;
    double? Exact(string text) => Num(text) is { } v ? _temp.ToBase(v) : null;
    /// <summary>A box's velocity in m/s when it is in GMP's 0 &lt; v ≤ 2999.</summary>
    double? Speed(string text) => Num(text) is { } v && _vel.ToBase(v) is var ms && ms > 0 && ms <= 2999 ? ms : null;

    public bool ColdTempBad => Celsius(ColdTempText) is not < 21;
    public bool HotTempBad => Celsius(HotTempText) is not (> 21 and <= 60);
    public bool ColdVBad => Speed(ColdVText) == null;
    public bool NormalVBad => Speed(NormalVText) == null;
    public bool HotVBad => Speed(HotVText) == null;
    public bool TccBad => TccText.Length > 0 && Num(TccText) == null;
    public bool TchBad => TchText.Length > 0 && Num(TchText) == null;

    public bool CanCalculate => _hasResult && !Busy && !(ColdTempBad || HotTempBad || ColdVBad || NormalVBad || HotVBad);
    public bool CanApply => Error.Length == 0 && Num(TccText) is { } c && Num(TchText) is { } h && !(c == 0 && h == 0);

    public override string Problem =>
        Error.Length > 0 ? Error
        : !_hasResult ? Loc.T("Assist.PtNeedResult")
        : ColdTempBad || HotTempBad || ColdVBad || NormalVBad || HotVBad ? Loc.T("Assist.PtNeedValues")
        : "";

    // a fit dropped by Close or an edit runs on to its end (GMP's TempCoeffSearch.Fit takes no token), so the
    // command must not wait for it: CanCalculate alone decides whether Calculate can be pressed
    [RelayCommand(AllowConcurrentExecutions = true)] Task Calculate() => CalculateAsync();

    /// <summary>Fits tcc and tch on a copy of the load, off the screen's thread. A fit overtaken by an edit is dropped.</summary>
    public async Task CalculateAsync()
    {
        if (!CanCalculate || Session is not { } s) return;
        int started = ++_inputs;
        double coldT = Exact(ColdTempText)!.Value, hotT = Exact(HotTempText)!.Value;
        double coldV = Speed(ColdVText)!.Value, normalV = Speed(NormalVText)!.Value, hotV = Speed(HotVText)!.Value;
        var xml = s.Doc.Snapshot();
        var settings = _settings;
        Busy = true;
        Changed(nameof(CanCalculate));
        TempCoeffResult fit;
        try
        {
            fit = await Task.Run(() => TempCoeffSearch.Fit(xml, settings, coldT, coldV, normalV, hotT, hotV));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (started == _inputs) { Busy = false; Error = Loc.F("Assist.Failed", Trouble.Reason(e, calculation: true)); Changed(nameof(CanCalculate)); }
            return;
        }
        if (started != _inputs) return;
        Busy = false;
        Changed(nameof(CanCalculate));
        if (fit.Failed) { Error = Loc.T("Assist.Pt" + fit.Failure); return; }
        TccText = fit.Tcc.ToString("0.0000", Culture);
        TchText = fit.Tch.ToString("0.0000", Culture);
    }

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes tcc and tch in one undo step.</summary>
    public bool Apply()
    {
        if (!CanApply) return false;
        double tcc = Num(TccText)!.Value, tch = Num(TchText)!.Value;
        return Write(s =>
        {
            s.SetBase(Fields.ColdCoefficient, tcc);
            s.SetBase(Fields.HotCoefficient, tch);
        });
    }
}
