using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine.Exterior;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.BulletDrag;

/// <summary>One Mach row of the table: the speed it is at sea level, the drag coefficient and the BC against G1 and G7.</summary>
public sealed record DragRowView(string Mach, string Speed, string Cd, string G1, string G7);

/// <summary>One muzzle velocity and the twist that gives the bullet a stability factor of 1.5 at it.</summary>
public sealed record TwistRowView(string Velocity, string Twist);

/// <summary>The bullet's drag from its shape, by McCoy's MC DRAG (<see cref="McDrag"/>). The diameter, length,
/// weight and boattail come from the open load; the user types the nose length and the meplat (and, if it isn't a
/// tangent ogive, the head shape), kept with the bullet in Ogive's bullets file (<see cref="BulletLots.SetShape"/>),
/// never in GMP's database. Shows the drawing, the drag curve against G1 and G7, the BC by Mach and the twist for a
/// stability factor of 1.5. An estimate from the shape: a measured or published BC is better. Lengths in the bullet
/// length's unit.</summary>
public sealed partial class BulletDragViewModel : ObservableObject
{
    /// <summary>The stability factor the twist rows are worked for.</summary>
    public const double TargetSg = 1.5;
    /// <summary>The speed of sound at sea level, 15 °C (m/s), for the table's speeds.</summary>
    const double SoundMs = 340.294;
    static readonly double[] TwistSpeeds = [600, 675, 750, 825, 900, 975];

    Func<LoadSession?>? _load;
    Func<SideBook<BulletFile>?>? _book;
    UnitDef _len = UnitSet.Metric["gLen", Quantity.Length], _mass = UnitSet.Metric["mb", Quantity.Mass],
        _speed = UnitSet.Metric["v", Quantity.Velocity];
    UnitSet _units = UnitSet.Metric;
    bool _filling;
    // the load's bullet in base units
    string _bullet = "";
    double _massKg, _diameterM, _lengthM, _tailM, _baseM;
    bool _lengthEstimated;
    double? _muzzleMs;

    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _hasBullet;
    [ObservableProperty] string _bulletTitle = "";
    [ObservableProperty] string _bulletDetail = "";
    [ObservableProperty] string _noBulletText = "";
    [ObservableProperty] string _lengthUnit = "";
    [ObservableProperty] string _noseText = "";
    [ObservableProperty] string _meplatText = "";
    [ObservableProperty] string _rtrText = "1";
    [ObservableProperty] int _layerIndex;
    [ObservableProperty] BulletOutline? _outline;
    [ObservableProperty] ChartModel _chart = ChartModel.Empty;
    [ObservableProperty] string _chartLegend = "";
    [ObservableProperty] string _fitNote = "";
    [ObservableProperty] string _problem = "";
    [ObservableProperty] string _savedText = "";
    [ObservableProperty] string _twistHeading = "";
    [ObservableProperty] string _speedHeading = "";   // the table's Speed column with its unit, "Speed (ft/s)"
    [ObservableProperty] string[] _layerChoices = [];
    public ObservableCollection<DragRowView> Rows { get; } = [];
    public ObservableCollection<TwistRowView> Twists { get; } = [];

    public bool HasTable => Rows.Count > 0;
    public bool HasFitNote => FitNote.Length > 0;
    public bool HasSaved => SavedText.Length > 0;
    public bool NoseBad => HasBullet && NoseText.Trim().Length > 0 && Nose() == null;
    public bool MeplatBad => HasBullet && MeplatText.Trim().Length > 0 && Meplat() == null;
    public bool RtrBad => HasBullet && Rtr() == null;
    public bool CanSave => HasBullet && Nose() != null && Meplat() != null && Rtr() != null && _book?.Invoke() is { ReadOnly: false };

    /// <summary>Opens on the load's bullet (<paramref name="load"/>), its sizes from the bullets file when they were
    /// kept.</summary>
    public void Open(Func<LoadSession?> load, Func<SideBook<BulletFile>?> book, UnitSet units)
    {
        _load = load;
        _book = book;
        SavedText = "";
        SetUnits(units);
        Fill();
        IsOpen = true;
    }

    [RelayCommand] public void Close() { IsOpen = false; _load = null; _book = null; }

    public void SetUnits(UnitSet units)
    {
        double? nose = Length(NoseText), meplat = Length(MeplatText);
        _units = units;
        _len = Format.UnitOf(Fields.BulletLength, units);
        _mass = Format.UnitOf(Fields.BulletWeight, units);
        _speed = units.Result(Quantity.Velocity);
        LengthUnit = Format.Label(_len);
        _filling = true;
        if (nose is { } n) NoseText = Show(n);
        if (meplat is { } m) MeplatText = Show(m);
        _filling = false;
        Describe();
        Refresh();
    }

    public void Relocalize()
    {
        if (!IsOpen) return;
        Describe();
        Refresh();
    }

    partial void OnNoseTextChanged(string value) => Typed();
    partial void OnMeplatTextChanged(string value) => Typed();
    partial void OnRtrTextChanged(string value) => Typed();
    partial void OnLayerIndexChanged(int value) => Typed();

    void Typed()
    {
        if (_filling) return;
        SavedText = "";
        Refresh();
    }

    /// <summary>Reads the load's bullet and the sizes kept for it.</summary>
    void Fill()
    {
        _filling = true;
        (NoseText, MeplatText, RtrText, LayerIndex) = ("", "", "1", 0);
        _bullet = "";
        HasBullet = false;
        var s = _load?.Invoke();
        if (s != null && TwistCheck.BulletOf(s.Doc) is { } b)
        {
            (_massKg, _diameterM, _lengthM, _lengthEstimated) = b;
            (_tailM, _baseM) = (0, _diameterM);
            try
            {
                var len = Seating.Read(s.Doc.Snapshot());
                double baseD = Math.Min(len.TailAM, len.TailBM);
                if (TailAssist.CardFor(len.TailType, len.TailAM, len.TailBM) == TailCard.Boattail && len.TailM > 0 && baseD > 0 && baseD < _diameterM)
                    (_tailM, _baseM) = (len.TailM, baseD);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            _bullet = BulletName(s);
            _muzzleMs = s.Latest is { } sim && RangeRun.Valid(sim) ? sim.Result.MuzzleVelocity : null;
            HasBullet = true;
            if (_book?.Invoke() is { } book && BulletLots.ShapeOf(book.Data, _bullet, _diameterM) is { } kept)
            {
                if (kept.NoseM is { } n) NoseText = Show(n);
                if (kept.MeplatM is { } m) MeplatText = Show(m);
                if (kept.RtR is { } r) RtrText = r.ToString("0.###", Loc.Culture);
            }
        }
        _filling = false;
        Describe();
        Refresh();
    }

    void Describe()
    {
        NoBulletText = Loc.T("BulletDrag.NoBullet");
        int layer = LayerIndex;
        _filling = true;
        LayerChoices = [Loc.T("BulletDrag.LayerLT"), Loc.T("BulletDrag.LayerLL"), Loc.T("BulletDrag.LayerTT")];
        LayerIndex = layer;
        _filling = false;
        TwistHeading = Loc.F("BulletDrag.TwistHeading", Format.Number(TargetSg, 1));
        SpeedHeading = $"{Loc.T("BulletDrag.ColSpeed")} ({Format.Label(_speed)})";
        if (!HasBullet) { (BulletTitle, BulletDetail) = ("", ""); return; }
        BulletTitle = _bullet.Length > 0 ? _bullet : Loc.T("BulletDrag.Unnamed");
        var parts = new List<string>
        {
            $"{Format.In(_massKg, _mass)} {Format.Label(_mass)}",
            Loc.F("BulletDrag.Diameter", Len(_diameterM)),
            Loc.F(_lengthEstimated ? "BulletDrag.LengthEstimated" : "BulletDrag.Length", Len(_lengthM)),
            _tailM > 0 ? Loc.F("BulletDrag.Boattail", Len(_tailM), Len(_baseM)) : Loc.T("BulletDrag.Flatbase"),
        };
        BulletDetail = string.Join(" · ", parts);
    }

    /// <summary>Works the table, the curve, the drawing and the twist rows from the boxes.</summary>
    void Refresh()
    {
        Rows.Clear();
        Twists.Clear();
        (Outline, Chart, ChartLegend, FitNote, Problem) = (null, ChartModel.Empty, "", "", "");
        if (!HasBullet) { Notify(); return; }
        double? nose = Nose(), meplat = Meplat(), rtr = Rtr();
        Outline = BulletShape.Drag(_diameterM, _lengthM, _tailM, _baseM, nose ?? Math.Min(_diameterM * 2.5, _lengthM * 0.5), meplat ?? 0, rtr ?? 1,
            Loc.F("BulletDrag.Dim.Length", Len(_lengthM)), nose is { } nn ? Loc.F("BulletDrag.Dim.Nose", Len(nn)) : "",
            _tailM > 0 ? Loc.F("BulletDrag.Dim.Tail", Len(_tailM)) : "", Len(_diameterM));
        if (NoseText.Trim().Length == 0) { Problem = Loc.T("BulletDrag.TypeNose"); Notify(); return; }
        if (nose == null) { Problem = Loc.T("BulletDrag.NoseRefused"); Notify(); return; }
        if (meplat == null) { Problem = Loc.T("BulletDrag.MeplatRefused"); Notify(); return; }
        if (rtr == null) { Problem = Loc.T("BulletDrag.RtrRefused"); Notify(); return; }
        var input = Input(nose.Value, meplat.Value, rtr.Value);
        if (McDrag.Table(input) is not { } table) { Problem = Loc.T("BulletDrag.ShapeRefused"); Notify(); return; }
        foreach (var r in table)
        {
            double? g1 = McDrag.Bc(r.Cd0, r.Mach, StandardDrag.G1Table, _massKg, _diameterM), g7 = McDrag.Bc(r.Cd0, r.Mach, StandardDrag.G7Table, _massKg, _diameterM);
            Rows.Add(new(r.Mach.ToString("0.0##", Loc.Culture), Format.In(r.Mach * SoundMs, _speed, 0), r.Cd0.ToString("0.000", Loc.Culture),
                g1 is { } a ? a.ToString("0.000", Loc.Culture) : "–", g7 is { } c ? c.ToString("0.000", Loc.Culture) : "–"));
        }
        // the standards scaled to this curve at the load's muzzle Mach (else Mach 2.5), so their shapes can be compared
        double at = _muzzleMs is { } mv ? Math.Clamp(mv / SoundMs, 0.5, 4.0) : 2.5;
        double cdAt = McDrag.Row(input, at).Cd0;
        var x = table.Select(r => r.Mach).ToArray();
        ChartOverlay Std(DragTable t, string name, int colour, int slot)
        {
            double k = cdAt / t.Cd(at);
            return new(name, x, x.Select(m => t.Cd(m) * k).ToArray(), colour) { Slot = slot };
        }
        Chart = new ChartModel(x, table.Select(r => r.Cd0).ToArray(), ChartTone.Accent, "Mach", "Cd")
        {
            Overlays = [Std(StandardDrag.G1Table, "G1", 0, 1), Std(StandardDrag.G7Table, "G7", 1, 2)],
            XDecimals = 2,
            YDecimals = 3,
        };
        ChartLegend = Loc.F("BulletDrag.Legend", at.ToString("0.00", Loc.Culture));
        var notes = new List<string>();
        if (McDrag.NoseOutsideFit(input)) notes.Add(Loc.T("BulletDrag.NoseOutside"));
        if (McDrag.TailOutsideFit(input)) notes.Add(Loc.T("BulletDrag.TailOutside"));
        if (_lengthEstimated) notes.Add(Loc.T("BulletDrag.LengthGuessed"));
        FitNote = string.Join(" ", notes);
        // twist for Sg 1.5 in standard air: Miller's Sg goes as 1/twist², so any twist will do to start from
        const double anyTwist = 0.254;
        var speeds = TwistSpeeds.ToList();
        if (_muzzleMs is { } own && own > 0) speeds.Insert(0, own);
        foreach (double v in speeds)
        {
            var ti = new TwistInput(_massKg, _diameterM, _lengthM, anyTwist, v, TwistCheck.StandardTempC, TwistCheck.StandardPressurePa, TwistCheck.StandardHumidityPct);
            if (TwistCheck.Sg(ti) is not { } sg || TwistCheck.TwistFor(sg, anyTwist, TargetSg) is not { } tw) continue;
            string speed = $"{Format.In(v, _speed, 0)} {Format.Label(_speed)}";
            if (_muzzleMs == v) speed = Loc.F("BulletDrag.ModelSpeed", speed);
            Twists.Add(new(speed, Loc.F("BulletDrag.OneIn", TwistLen(tw))));
        }
        Notify();
    }

    void Notify()
    {
        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(HasFitNote));
        OnPropertyChanged(nameof(HasSaved));
        OnPropertyChanged(nameof(NoseBad));
        OnPropertyChanged(nameof(MeplatBad));
        OnPropertyChanged(nameof(RtrBad));
        OnPropertyChanged(nameof(CanSave));
    }

    partial void OnSavedTextChanged(string value) => OnPropertyChanged(nameof(HasSaved));

    /// <summary>Keeps the nose length, meplat and head shape with the bullet in Ogive's bullets file.</summary>
    [RelayCommand]
    public void Save()
    {
        if (!CanSave || _book?.Invoke() is not { } book) return;
        double nose = Nose()!.Value, meplat = Meplat()!.Value, rtr = Rtr()!.Value;
        string date = EntryDates.Stored(DateTime.Now);
        bool done = book.Change(f => BulletLots.SetShape(f, _bullet, _diameterM, nose, meplat, Math.Abs(rtr - 1) < 1e-9 ? null : rtr, date), out var problem);
        if (!done) { SayProblem?.Invoke(Loc.T("BulletDrag.NotSaved"), problem); return; }
        SavedText = Loc.F("BulletDrag.Saved", BulletTitle);
        Say?.Invoke(SavedText);
    }

    McDragInput Input(double nose, double meplat, double rtr)
    {
        double d = _diameterM;
        var layer = LayerIndex switch { 1 => BoundaryLayer.LaminarLaminar, 2 => BoundaryLayer.TurbulentTurbulent, _ => BoundaryLayer.LaminarTurbulent };
        return new(d * 1000, _lengthM / d, nose / d, rtr, _tailM / d, _baseM / d, meplat / d, 1, layer);
    }

    static string BulletName(LoadSession s)
    {
        string name = s.Text("projectile", "ProjectileName").Trim();
        return name.Length > 0 ? name : string.Join(" ", new[] { s.Text("projectile", "mname"), s.Text("projectile", "pname") }.Select(x => x.Trim()).Where(x => x.Length > 0));
    }

    // the boxes in m; null when not a usable size
    static double? Num(string text) => Format.TryParse(text, out double v) && double.IsFinite(v) ? v : null;
    double? Length(string text) => Num(text) is { } v ? _len.ToBase(v) : null;
    double? Nose() => Length(NoseText) is { } n && n > 0 && n < _lengthM - _tailM ? n : null;
    double? Meplat() => MeplatText.Trim().Length == 0 ? 0 : Length(MeplatText) is { } m && m >= 0 && m < _diameterM ? m : null;
    double? Rtr() => Num(RtrText) is { } r && r >= 0 && r <= 1 ? r : null;

    string Show(double m) => _len.FromBase(m).ToString(_len.Symbol == "in" ? "0.0###" : "0.0##", Loc.Culture);
    string Len(double m) => $"{Format.In(m, _len, _len.Decimals + 1)} {Format.Label(_len)}";
    string TwistLen(double m)
    {
        var u = Format.UnitOf(Fields.Twist, _units);
        return $"{Format.In(m, u, 1)} {Format.Label(u)}";
    }
}
