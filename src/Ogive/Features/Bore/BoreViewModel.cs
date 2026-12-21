using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Bore;

/// <summary>What the bore drawing shows: the shape and the bore's sizes in m. N 0 draws the groove circle only.</summary>
public sealed record BorePicture(BoreShape Shape, double Z, double F, double B, int N);

/// <summary>The bore cross-section calculator: GMP's Aeff assistant (its AeffViewModel) with Ogive's face. The
/// number is GMP's <see cref="BoreArea.Compute"/>; the boxes open on the load's own bore values (caliberfile c_Z,
/// c_F, c_b_, c_N) and Apply writes the cross-section and those values back the way GMP does, in one undo step.
/// Lengths are shown in the groove diameter's unit and the result in the cross-section's, fixed while open.</summary>
public sealed partial class BoreViewModel : ObservableObject
{
    const string Bore = "caliberfile";
    static CultureInfo Inv => Loc.Culture;
    static readonly string[] Derived = [nameof(AngleText), nameof(LandWidthText), nameof(LandHeightText), nameof(Picture),
        nameof(ZBad), nameof(FBad), nameof(BBad), nameof(NBad), nameof(ResultBad), nameof(CanApply), nameof(Problem)];

    LoadSession? _session;
    UnitDef _len = UnitSet.Metric["Dz", Quantity.Length], _area = UnitSet.Metric["Aeff", Quantity.Area];
    /// <summary>The boxes' text at opening: Apply leaves a bore value alone while its box still shows it, so the
    /// box's rounding never rewrites a stored value the user did not touch (GMP's rule).</summary>
    Dictionary<string, string> _shown = [];
    bool _opening;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _lengthUnit = "";
    [ObservableProperty] string _areaUnit = "";
    /// <summary>The cross-section the cartridge's drawing gives (c_Q), "" when the load has none.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSpec), nameof(SpecLine))] string _specText = "";
    public string SpecLine => Loc.F("Bore.TheDrawingGives", SpecText);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Standard), nameof(Round), nameof(Sided))] BoreShape _shape;
    [ObservableProperty] string _zText = "";
    [ObservableProperty] string _fText = "";
    [ObservableProperty] string _bText = "";
    [ObservableProperty] string _nText = "";
    [ObservableProperty] string _resultText = "";
    [ObservableProperty] string _error = "";

    public bool HasSpec => SpecText.Length > 0;
    public bool Standard => Shape == BoreShape.Standard;
    public bool Round => Shape == BoreShape.PolygonalRound;
    public bool Sided => Shape == BoreShape.PolygonalSided;
    [RelayCommand] void UseStandard() => Shape = BoreShape.Standard;
    [RelayCommand] void UseRound() => Shape = BoreShape.PolygonalRound;
    [RelayCommand] void UseSided() => Shape = BoreShape.PolygonalSided;

    public void Open(LoadSession session, UnitSet units)
    {
        _opening = true;
        _session = session;
        _len = Format.UnitOf(Fields.GrooveDiameter, units);
        _area = Format.UnitOf(Fields.BoreArea, units);
        LengthUnit = Format.Label(_len);
        AreaUnit = Format.Label(_area);
        Shape = BoreShape.Standard;
        Error = "";
        double z = Var("c_Z") / 1000;
        if (z <= 0) z = session.GetBase(Fields.GrooveDiameter);
        ZText = Box(z);
        FText = Box(Var("c_F") / 1000);
        BText = Box(Var("c_b_") / 1000);
        double n = Math.Round(Var("c_N"));
        NText = n > 0 ? n.ToString(Inv) : "";
        _shown = new() { ["c_Z"] = ZText, ["c_F"] = FText, ["c_b_"] = BText, ["c_N"] = NText };
        if (Var("c_Z") <= 0) _shown.Remove("c_Z");   // from the groove diameter: c_Z itself is still missing
        // a load without a cross-section opens on the computed one, so Apply is ready
        double a = session.GetBase(Fields.BoreArea);
        ResultText = a > 0 ? ShowArea(a) : Result is { } r ? ShowArea(r.Aeff) : "";
        double q = Var("c_Q");
        SpecText = q > 0 ? $"{ShowArea(q * 1e-6)} {AreaUnit}" : "";
        _opening = false;
        foreach (var name in Derived) OnPropertyChanged(name);
        IsOpen = true;
    }

    [RelayCommand] public void Close() { IsOpen = false; _session = null; }

    partial void OnShapeChanged(BoreShape value) => Recompute();
    partial void OnZTextChanged(string value) => Recompute();
    partial void OnFTextChanged(string value) => Recompute();
    partial void OnBTextChanged(string value) => Recompute();
    partial void OnNTextChanged(string value) => Recompute();
    partial void OnResultTextChanged(string value)
    {
        OnPropertyChanged(nameof(ResultBad));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(Problem));
    }

    /// <summary>GMP: any input or shape change recomputes and overwrites the result box; with an incomplete input
    /// the result box is left as it is.</summary>
    void Recompute()
    {
        if (_opening) return;
        if (Result is { } r) ResultText = ShowArea(r.Aeff);
        foreach (var name in Derived) OnPropertyChanged(name);
    }

    double Var(string name) => Num(_session?.Doc.GetVar(Bore, name) ?? "") ?? 0;
    static double? Num(string text) => Format.TryParse(text, out double v) && double.IsFinite(v) ? v : null;

    /// <summary>A box's length in m when it holds a number above 0.</summary>
    double? Length(string text) => Num(text) is { } v && v > 0 ? _len.ToBase(v) : null;

    double? Grooves => Num(NText) is { } n && n >= 1 && n == Math.Round(n) ? n : null;

    /// <summary>GMP's calculation in base units (m, m²) when all four inputs are usable.</summary>
    public BoreResult? Result => Length(ZText) is { } z && Length(FText) is { } f && Length(BText) is { } b && Grooves is { } n
        ? BoreArea.Compute(Shape, z, f, b, n) : null;

    /// <summary>Inches with 4 places, other units their own decimals (GMP's boxes).</summary>
    string ShowLength(double m) => _len.Symbol == "in"
        ? _len.FromBase(m).ToString("0.0000", Inv)
        : _len.FromBase(m).ToString("0." + new string('#', _len.Decimals), Inv);

    string ShowArea(double m2) => _area.FromBase(m2).ToString("0." + new string('#', _area.Decimals), Inv);

    string Box(double m) => m > 0 ? ShowLength(m) : "";

    public string AngleText => Result is { } r ? r.GrooveAngleDeg.ToString("0.00", Inv) + "°" : "–";
    public string LandWidthText => Result is { } r ? $"{ShowLength(r.LandWidth)} {LengthUnit}" : "–";
    public string LandHeightText => Result is { } r ? $"{ShowLength(r.LandHeight)} {LengthUnit}" : "–";

    // GMP's rules for a box that cannot be right; Apply needs none of them
    bool FNotBelowZ => Length(ZText) is { } z && Length(FText) is { } f && f >= z;
    bool LandsGone => Result is { LandWidth: <= 0 };
    public bool ZBad => Length(ZText) == null || FNotBelowZ;
    public bool FBad => Length(FText) == null || FNotBelowZ;
    public bool BBad => Length(BText) == null || LandsGone;
    public bool NBad => Grooves == null || LandsGone;
    public bool ResultBad => !(Num(ResultText) is { } a && a > 0);
    public bool CanApply => !(ZBad || FBad || BBad || NBad || ResultBad);

    /// <summary>What is wrong, in words (never by colour alone); "" when Apply is ready.</summary>
    public string Problem =>
        Error.Length > 0 ? Error
        : FNotBelowZ ? Loc.T("Bore.TheLandDiameterMustBe")
        : LandsGone ? Loc.T("Bore.TheseGroovesLeaveNoRoom")
        : Length(ZText) == null || Length(FText) == null || Length(BText) == null ? Loc.T("Bore.EnterBothDiametersAndThe")
        : Grooves == null ? Loc.T("Bore.EnterTheNumberOfGrooves")
        : ResultBad ? Loc.T("Bore.TheCrossSectionMustBe")
        : "";

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(Problem));

    public BorePicture? Picture => Length(ZText) is not { } z ? null
        : !(ZBad || FBad || BBad || NBad)
            ? new BorePicture(Shape, z, Length(FText)!.Value, Length(BText)!.Value, (int)Math.Min(Grooves!.Value, 360))
            : new BorePicture(Shape, z, 0, 0, 0);

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes the cross-section (the result box, which may have been typed over) and the bore values, in
    /// one undo step. False, and the sheet stays open, when a box cannot be right or the load refused a write.</summary>
    public bool Apply()
    {
        if (!CanApply || _session is not { } s) return false;
        // mm rounded to 4 places: 0.2839 in is 7.2111 mm, not 7.2110599999999995
        string Mm(string text) => LoadDocument.Format(Math.Round(Length(text)!.Value * 1000, 4));
        try
        {
            using (s.UndoStep())
            {
                s.SetBase(Fields.BoreArea, _area.ToBase(Num(ResultText)!.Value));
                void Write(string name, string text, string value)
                {
                    if (!(_shown.TryGetValue(name, out var shown) && shown == text)) s.Doc.SetVar(Bore, name, value);
                }
                Write("c_Z", ZText, Mm(ZText));
                Write("c_F", FText, Mm(FText));
                Write("c_b_", BText, Mm(BText));
                Write("c_N", NText, LoadDocument.Format(Grooves!.Value));
            }
        }
        catch (InvalidOperationException e) { Error = e.Message; return false; }
        Close();
        return true;
    }
}
