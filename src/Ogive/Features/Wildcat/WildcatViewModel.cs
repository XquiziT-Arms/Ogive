using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Wildcat;

/// <summary>A parent case to start from: the open load's caliber, one of GMP's or one of the user's own.</summary>
public sealed record WildcatParent(string Title, string Detail, Func<UserEntry?> Load)
{
    /// <summary>What a screen reader says for the list row.</summary>
    public override string ToString() => $"{Title}, {Detail}";
}

/// <summary>What the drawing shows: the parent's outline and the wildcat's, in mm, to one scale.</summary>
public sealed record WildcatPicture(IReadOnlyList<IReadOnlyList<(double Z, double R)>> Parent,
    IReadOnlyList<IReadOnlyList<(double Z, double R)>> Wildcat);

/// <summary>A new case from a parent caliber in GMP's database: neck it up or down, change the shoulder
/// (improved style) or shorten it, drawn to scale against the parent. The capacity is an estimate from the geometry
/// (<see cref="Core.Wildcat.Estimate"/>) unless the user weighs the case with water (<see cref="BulkDensity"/>), which
/// always wins. The maximum pressure is only ever the user's own. Saved as one of the user's calibers through GMP's
/// own code (<see cref="CaliberDesign"/>, <see cref="UserDb.Add"/>). Lengths in the case length's unit, the capacity in
/// the case capacity's, the pressure in the pressure limit's, the weights in the charge's; fixed while open.</summary>
public sealed partial class WildcatViewModel : ObservableObject
{
    static readonly string[] Derived = [nameof(Picture), nameof(Shape), nameof(Problem), nameof(CanSave), nameof(ShortenBad),
        nameof(BulletBad), nameof(AngleBad), nameof(ShoulderBad), nameof(NameBad), nameof(PressureBad), nameof(WeightBad),
        nameof(EstimateText), nameof(MeasuredText), nameof(HasMeasured), nameof(CapacityText), nameof(NeckText),
        nameof(LengthText), nameof(PressureLine), nameof(HasPressure)];

    UserDb? _user;
    ReloadingDb? _library;
    Func<UserEntry?>? _loadCaliber;
    UnitDef _len = UnitSet.Metric["caselen", Quantity.Length], _vol = UnitSet.Metric["casevol", Quantity.Volume],
        _press = UnitSet.Metric["pMaxZul", Quantity.Pressure], _mass = UnitSet.Metric["mc", Quantity.Mass];
    UserEntry? _parentEntry;
    WildcatCase? _parent;
    bool _filling;

    /// <summary>Tells the user something at the window's foot (the shell's Say).</summary>
    public Action<string>? Say { get; set; }
    public Action<string, Exception>? SayProblem { get; set; }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _query = "";
    public ObservableCollection<WildcatParent> Parents { get; } = [];
    [ObservableProperty] WildcatParent? _selectedParent;
    [ObservableProperty] string _parentTitle = "";
    [ObservableProperty] string _parentDetail = "";
    /// <summary>Why the picked caliber can't be a parent; "" when it can or none is picked.</summary>
    [ObservableProperty] string _parentProblem = "";
    [ObservableProperty] string _lengthUnit = "";
    [ObservableProperty] string _volumeUnit = "";
    [ObservableProperty] string _pressureUnit = "";
    [ObservableProperty] string _massUnit = "";
    [ObservableProperty] string _shortenText = "";
    [ObservableProperty] string _bulletText = "";
    [ObservableProperty] string _angleText = "";
    [ObservableProperty] string _shoulderText = "";
    [ObservableProperty] string _nameText = "";
    [ObservableProperty] string _pressureText = "";
    [ObservableProperty] string _emptyText = "";
    [ObservableProperty] string _waterText = "";
    [ObservableProperty] string _savedText = "";

    public bool HasParent => _parent != null;
    public bool HasSaved => SavedText.Length > 0;

    public void Open(UserDb user, ReloadingDb? library, UnitSet units, Func<UserEntry?>? loadCaliber = null)
    {
        _user = user;
        _library = library;
        _loadCaliber = loadCaliber;
        SetUnits(units);
        Query = "";
        SavedText = "";
        Search();
        var first = Parents.FirstOrDefault();
        if (loadCaliber?.Invoke() != null && first != null) SelectedParent = first;   // the load's own caliber
        else Pick(null);
        IsOpen = true;
    }

    [RelayCommand] public void Close() { IsOpen = false; _user = null; _library = null; _loadCaliber = null; }

    public void SetUnits(UnitSet units)
    {
        double? shorten = Length(ShortenText), bullet = Length(BulletText), shoulder = Length(ShoulderText), pmax = Pressure;
        double? empty = Mass(EmptyText), water = Mass(WaterText);
        _len = Format.UnitOf(Fields.CaseLength, units);
        _vol = Format.UnitOf(Fields.CaseVolume, units);
        _press = Format.UnitOf(Fields.MaxPressure, units);
        _mass = Format.ChargeUnit(units);
        LengthUnit = Format.Label(_len);
        VolumeUnit = Format.Label(_vol);
        PressureUnit = Format.Label(_press);
        MassUnit = Format.Label(_mass);
        _filling = true;
        ShortenText = shorten is { } s ? ShowLength(s) : ShortenText;
        BulletText = bullet is { } b ? ShowLength(b) : BulletText;
        ShoulderText = shoulder is { } p ? ShowLength(p) : ShoulderText;
        PressureText = pmax is { } x ? Plain(_press.FromBase(x), _press.Decimals) : PressureText;
        EmptyText = empty is { } e ? Plain(_mass.FromBase(e), _mass.Decimals) : EmptyText;
        WaterText = water is { } w ? Plain(_mass.FromBase(w), _mass.Decimals) : WaterText;
        _filling = false;
        Refresh();
    }

    public void Relocalize()
    {
        if (!IsOpen) return;
        if (_parentEntry != null) ParentDetail = Detail(_parentEntry);
        if (_parentEntry != null && _parent == null) ParentProblem = Loc.T("Wildcat.NoShoulder");
        Search();
        Refresh();
    }

    partial void OnQueryChanged(string value) { if (IsOpen) Search(); }

    partial void OnSelectedParentChanged(WildcatParent? value)
    {
        if (value == null) return;
        UserEntry? entry;
        try { entry = value.Load(); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or IOException) { entry = null; }
        Pick(entry);
    }

    /// <summary>The calibers that match the search: the load's first, then the user's own, then GMP's.</summary>
    void Search()
    {
        var picked = SelectedParent;
        Parents.Clear();
        string q = Query.Trim();
        if (_loadCaliber?.Invoke() is { } load && Matches(load, q))
            Parents.Add(new(Name(load), Loc.T("Wildcat.FromLoad"), () => _loadCaliber?.Invoke()));
        if (_user != null)
        {
            IReadOnlyList<DbItem> mine;
            try { mine = _user.Search("caliber", q); }
            catch (Exception e) when (UserEntries.IsFileError(e)) { mine = []; }
            foreach (var i in mine.Take(20))
                if (i.User is { } u) Parents.Add(new(Name(u), Loc.T("Wildcat.FromYours"), () => u));
        }
        if (_library is { Available: true } lib)
        {
            IReadOnlyList<DbItem> found;
            try { found = lib.SearchCalibers(q, 40); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException) { found = []; }
            foreach (var i in found)
            {
                long id = i.Id;
                Parents.Add(new(i.Name, Loc.T("Wildcat.FromGordons"), () => lib.Entry("caliber", id)));
            }
        }
        if (picked != null && Parents.Contains(picked)) SelectedParent = picked;
    }

    static bool Matches(UserEntry e, string q) => q.Length == 0
        || Name(e).Contains(q, StringComparison.OrdinalIgnoreCase) || e.Get("altname").Contains(q, StringComparison.OrdinalIgnoreCase);

    static string Name(UserEntry e) => e.Get("cipname").Trim();

    /// <summary>Takes a parent: the boxes start at its own values, so nothing changes until the user asks.</summary>
    public void Pick(UserEntry? entry)
    {
        _parentEntry = entry;
        _parent = entry == null ? null : WildcatCase.Of(entry.Get);
        ParentTitle = entry == null ? "" : Name(entry);
        ParentDetail = entry == null ? "" : Detail(entry);
        ParentProblem = entry != null && _parent == null ? Loc.T("Wildcat.NoShoulder") : "";
        _filling = true;
        ShortenText = "0";
        BulletText = _parent != null ? ShowLength(_parent.G1 / 1000) : "";
        AngleText = _parent != null ? ShowAngle(_parent.Alpha) : "";
        ShoulderText = _parent != null ? ShowLength(_parent.P2 / 1000) : "";
        NameText = "";
        PressureText = "";
        EmptyText = WaterText = "";
        _filling = false;
        SavedText = "";
        OnPropertyChanged(nameof(HasParent));
        Refresh();
    }

    string Detail(UserEntry e) => ParentCapacity(e) is { } v
        ? Loc.F("Wildcat.ParentCapacity", $"{Format.In(UnitCatalog.GrainH2O.ToBase(v), _vol)} {VolumeUnit}")
        : Loc.T("Wildcat.ParentNoCapacity");

    static double? ParentCapacity(UserEntry e) => WildcatCase.Number(e.Get("V")) is > 0 and var v ? v : null;

    partial void OnShortenTextChanged(string value) => Edited();
    partial void OnBulletTextChanged(string value) => Edited();
    partial void OnAngleTextChanged(string value) => Edited();
    partial void OnShoulderTextChanged(string value) => Edited();
    partial void OnNameTextChanged(string value) => Edited();
    partial void OnPressureTextChanged(string value) => Edited();
    partial void OnEmptyTextChanged(string value) => Edited();
    partial void OnWaterTextChanged(string value) => Edited();
    partial void OnSavedTextChanged(string value) => OnPropertyChanged(nameof(HasSaved));

    void Edited()
    {
        if (_filling) return;
        SavedText = "";
        Refresh();
    }

    void Refresh()
    {
        if (_filling) return;
        _made = null;
        foreach (var name in Derived) OnPropertyChanged(name);
    }

    static double? Num(string text) => Format.TryParse(text, out double v) && double.IsFinite(v) ? v : null;
    /// <summary>A length box in m; null when it is not a number.</summary>
    double? Length(string text) => Num(text) is { } v ? _len.ToBase(v) : null;
    double? Mass(string text) => Num(text) is { } v && v > 0 ? _mass.ToBase(v) : null;

    // the boxes in mm and degrees, as the caliber's columns are; null means "not a usable number"
    double? ShortenMm => Length(ShortenText) is { } m && m >= 0 ? m * 1000 : null;
    double? BulletMm => Length(BulletText) is { } m && m > 0 ? m * 1000 : null;
    double? AngleDeg => Num(AngleText.Replace("°", "")) is { } a && a > 0 && a < 180 ? a : null;
    double? ShoulderMm => Length(ShoulderText) is { } m && m > 0 ? m * 1000 : null;

    public bool ShortenBad => HasParent && (ShortenMm == null || Made.Problem is "Wildcat.Problem.TooShort" or "Wildcat.Problem.Shorten");
    public bool BulletBad => HasParent && (BulletMm == null || Made.Problem is "Wildcat.Problem.NeckTooWide" or "Wildcat.Problem.NoNeck" or "Wildcat.Problem.Bullet");
    public bool AngleBad => HasParent && (AngleDeg == null || Made.Problem is "Wildcat.Problem.Angle");
    public bool ShoulderBad => HasParent && (ShoulderMm == null || Made.Problem is "Wildcat.Problem.ShoulderOverBody" or "Wildcat.Problem.ShoulderUnderNeck");
    public bool NameBad => HasParent && NameProblem != null;
    /// <summary>The pressure box may stay blank; anything typed must be a pressure above 0.</summary>
    public bool PressureBad => PressureText.Trim().Length > 0 && Pressure == null;
    public bool WeightBad => (EmptyText.Trim().Length > 0 || WaterText.Trim().Length > 0) && Measured == null;

    /// <summary>The user's maximum pressure in bar, as typed; null when blank or not a pressure.</summary>
    public double? Pressure => Num(PressureText) is { } p && p > 0 ? _press.ToBase(p) : null;

    (WildcatCase? Shape, string? Problem)? _made;
    (WildcatCase? Shape, string? Problem) Made => _made ??= _parent == null ? (null, null)
        : ShortenMm is { } d && BulletMm is { } g && AngleDeg is { } a && ShoulderMm is { } p
            ? Core.Wildcat.Make(_parent, new WildcatChange(d, SameLength(g, _parent.G1), SameAngle(a, _parent.Alpha), SameLength(p, _parent.P2)))
            : (null, "Wildcat.Problem.Boxes");

    /// <summary>A box still showing the parent's value as the box rounds it leaves the parent's own value alone.</summary>
    double? SameLength(double typedMm, double parentMm) =>
        Length(ShowLength(parentMm / 1000)) is { } shown && Math.Abs(shown * 1000 - typedMm) < 1e-9 ? null : typedMm;
    static double? SameAngle(double typed, double parent) =>
        Num(ShowAngle(parent)) is { } shown && Math.Abs(shown - typed) < 1e-9 ? null : typed;

    /// <summary>The wildcat's outline, or null while a box doesn't read or the change can't be made.</summary>
    public WildcatCase? Shape => Made.Shape;

    /// <summary>The capacity estimate in grains H2O, from the parent's capacity and the geometry.</summary>
    public double? Estimate => _parent != null && Shape is { } s && ParentCapacity(_parentEntry!) is { } v ? Core.Wildcat.Estimate(_parent, v, s) : null;

    /// <summary>The capacity measured with water (one case weighed empty and full), grains H2O; it wins.</summary>
    public double? Measured => BulkDensity.Net(Mass(EmptyText), Mass(WaterText)) is { } kg
        ? UnitCatalog.GrainH2O.FromBase(BulkDensity.CaseVolume(kg)) : null;

    public bool HasMeasured => Measured != null;

    string Volume(double grains) => $"{Format.In(UnitCatalog.GrainH2O.ToBase(grains), _vol)} {VolumeUnit}";

    public string EstimateText => Estimate is { } e ? Loc.F("Wildcat.EstimateIs", Volume(e))
        : Shape != null ? Loc.T("Wildcat.NoEstimate") : "–";
    public string MeasuredText => Measured is { } m ? Loc.F("Wildcat.MeasuredIs", Volume(m)) : "";
    /// <summary>The capacity the entry gets, and where it comes from.</summary>
    public string CapacityText => Core.Wildcat.Capacity(Estimate, Measured) switch
    {
        ({ } g, true) => Loc.F("Wildcat.SavedMeasured", Volume(g)),
        ({ } g, false) => Loc.F("Wildcat.SavedEstimate", Volume(g)),
        _ => Shape != null ? Loc.T("Wildcat.SavedNoCapacity") : "",
    };
    public string NeckText => Shape is { } s ? $"{ShowLength(s.NeckLength / 1000)} {LengthUnit}" : "–";
    public string LengthText => Shape is { } s ? $"{ShowLength(s.L3 / 1000)} {LengthUnit}" : "–";
    public bool HasPressure => Pressure != null;
    public string PressureLine => Pressure is { } p ? Loc.F("Wildcat.YourPressureIs", $"{Format.In(p, _press)} {PressureUnit}") : Loc.T("Wildcat.NoPressure");

    public WildcatPicture? Picture => _parentEntry != null && _parent != null
        ? new(Core.Wildcat.Outline(c => _parentEntry.Get(c)), Shape != null && Entry() is { } e ? Core.Wildcat.Outline(c => e.Get(c)) : [])
        : null;

    string? NameProblem
    {
        get
        {
            string name = NameText.Trim();
            if (name.Length == 0) return Loc.T("Wildcat.GiveItAName");
            string key = DbEntry.Key("caliber", "", name, "");
            try
            {
                if (_user != null && _user.Entries("caliber").Any(e => DbEntry.Key("caliber", e) == key)) return Loc.T("Entry.Taken.caliber");
            }
            catch (Exception e) when (UserEntries.IsFileError(e)) { }
            if (_library != null && UserEntries.InLibrary(_library, "caliber", "", name, "")) return Loc.T("Entry.InLibrary.caliber");
            return null;
        }
    }

    /// <summary>What stops the save, in words; "" when it is ready.</summary>
    public string Problem
    {
        get
        {
            if (_parentEntry == null) return Loc.T("Wildcat.PickAParent");
            if (_parent == null) return "";
            if (Made.Problem is { } p) return Loc.T(p);
            if (WeightBad) return Loc.T("Wildcat.Problem.Weights");
            if (PressureBad) return Loc.T("Wildcat.Problem.Pressure");
            return NameProblem ?? "";
        }
    }

    public bool CanSave => _user != null && Shape != null && Problem.Length == 0;

    /// <summary>The note the entry carries: where it came from, where its capacity came from, whose pressure it is.</summary>
    string Note()
    {
        var (_, measured) = Core.Wildcat.Capacity(Estimate, Measured);
        var parts = new List<string> { Loc.F("Wildcat.NoteFrom", ParentTitle) };
        parts.Add(Core.Wildcat.Capacity(Estimate, Measured).Grains == null ? Loc.T("Wildcat.NoteNoCapacity")
            : measured ? Loc.T("Wildcat.NoteMeasured") : Loc.T("Wildcat.NoteEstimate"));
        parts.Add(Pressure != null ? Loc.T("Wildcat.NotePressure") : Loc.T("Wildcat.NoteNoPressure"));
        return string.Join(" ", parts);
    }

    /// <summary>The entry as it would be saved; null while the wildcat can't be made.</summary>
    public UserEntry? Entry()
    {
        if (_parentEntry == null || _parent == null || Shape is not { } s) return null;
        var name = NameText.Trim().Length > 0 ? NameText.Trim() : ParentTitle;
        return Core.Wildcat.Entry(_parentEntry, _parent, s, name, Core.Wildcat.Capacity(Estimate, Measured).Grains, Pressure, Note());
    }

    [RelayCommand]
    public void Save()
    {
        if (!CanSave || _user == null || Entry() is not { } entry) return;
        try
        {
            var saved = Core.Wildcat.Save(_user, entry, _library);
            SavedText = Loc.F("Wildcat.Saved", saved.Get("cipname"));
            Say?.Invoke(SavedText);
            Refresh();
        }
        catch (Exception e) when (UserEntries.IsFileError(e))
        {
            SayProblem?.Invoke(Loc.T("Wildcat.SaveFailed"), e);
        }
    }

    /// <summary>Inches to 4 places, millimetres to 3 (CIP's drawings go to a hundredth, GMP's columns to a thousandth).</summary>
    string ShowLength(double m) => _len.Symbol == "in"
        ? _len.FromBase(m).ToString("0.0###", Loc.Culture)
        : _len.FromBase(m).ToString("0.0##", Loc.Culture);

    static string ShowAngle(double deg) => deg.ToString("0.##", Loc.Culture);
    static string Plain(double v, int decimals) => v.ToString("0." + new string('#', Math.Max(1, decimals)), Loc.Culture);
}
