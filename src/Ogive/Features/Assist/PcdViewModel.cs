using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>GMP's ★ on the bulk density (Pcd) row with Ogive's face: up to ten cases weighed empty, with powder and
/// with water. The maths is <see cref="BulkDensity"/> (copied from GMP's PcdViewModel). Weights are in the charge's
/// unit, the results in Pcd's and the case volume's, fixed while open. Apply writes the ticked results in one undo
/// step and marks them verified, as GMP does; a case volume already verified is kept.</summary>
public sealed partial class PcdViewModel : AssistSheet
{
    UnitDef _mass = UnitSet.Metric["mc", Quantity.Mass], _density = UnitSet.Metric["pcd", Quantity.Density],
        _volume = UnitSet.Metric["casevol", Quantity.Volume];

    public ObservableCollection<PcdCaseViewModel> Cases { get; } = [];
    [ObservableProperty] string _massUnit = "";
    [ObservableProperty] string _densityUnit = "";
    [ObservableProperty] string _volumeUnit = "";
    [ObservableProperty] string _unitsText = "";
    /// <summary>"Pcd in the load now: …"; "" without one.</summary>
    [ObservableProperty] string _currentText = "";
    [ObservableProperty] string _currentCaseVolumeText = "";
    [ObservableProperty] string _powderText = "";
    [ObservableProperty] string _waterText = "";
    [ObservableProperty] string _countText = "";
    [ObservableProperty] string _resultText = "–";
    [ObservableProperty] string _caseVolumeText = "–";
    [ObservableProperty] bool _applyPcd = true;
    /// <summary>Off at first: the load's case volume is often measured and verified already.</summary>
    [ObservableProperty] bool _applyCaseVolume;
    /// <summary>False when the load's case volume is verified: its tick stays off.</summary>
    [ObservableProperty] bool _canApplyCaseVolume = true;

    public string CaseVolumeLabel => Fields.CaseVolume.Label;
    public bool HasCurrent => CurrentText.Length > 0;
    public bool HasCurrentCaseVolume => CurrentCaseVolumeText.Length > 0;
    public bool HasAverages => CountText.Length > 0;

    /// <summary>Pcd in kg/m³ and the case volume in m³; null until a case is complete and none is bad.</summary>
    public double? Result { get; private set; }
    public double? CaseVolume { get; private set; }
    public bool AnyBad => Cases.Any(c => c.IsBad);
    /// <summary>A lot is chosen and every row typed in holds only its empty weight: weights for sorting
    /// the cases (Keep), not for bulk density. Such rows are not marked wrong; with no complete case there are no sums
    /// either way, so GMP's results are unchanged. Without a lot, or with any other weight typed, GMP's marks hold.</summary>
    public bool EmptyOnly { get; private set; }
    public bool CanApply => Result != null && (ApplyPcd || ApplyCaseVolume);

    public void Open(LoadSession session, UnitSet units)
    {
        Begin(session);
        _mass = Format.ChargeUnit(units);
        _density = Format.UnitOf(Fields.BulkDensity, units);
        _volume = Format.UnitOf(Fields.CaseVolume, units);
        MassUnit = Format.Label(_mass);
        DensityUnit = Format.Label(_density);
        VolumeUnit = Format.Label(_volume);
        UnitsText = Loc.F("Assist.PcdUnits", MassUnit);
        double pcd = session.GetBase(Fields.BulkDensity), cv = session.GetBase(Fields.CaseVolume);
        CurrentText = pcd > 0 ? Loc.F("Assist.PcdCurrent", $"{ShowDensity(pcd)} {DensityUnit}") : "";
        CurrentCaseVolumeText = cv > 0 ? Loc.F("Assist.PcdCurrentCaseVolume", $"{ShowVolume(cv)} {VolumeUnit}") : "";
        CanApplyCaseVolume = Measured.State(session.Doc, Fields.CaseVolume.Section, Fields.CaseVolume.Name) != MeasureState.Verified;
        ApplyPcd = true;
        ApplyCaseVolume = false;
        Cases.Clear();
        for (int i = 1; i <= BulkDensity.MaxCases; i++) Cases.Add(new PcdCaseViewModel(i, this));
        OpenLots(session);   // The weights kept per brass lot (the sums are not touched)
        Recompute();
        Changed(nameof(HasCurrent), nameof(HasCurrentCaseVolume));
        IsOpen = true;
    }

    partial void OnApplyPcdChanged(bool value) => Changed(nameof(CanApply));
    partial void OnApplyCaseVolumeChanged(bool value)
    {
        if (value && !CanApplyCaseVolume) { ApplyCaseVolume = false; return; }   // a verified case volume is kept
        Changed(nameof(CanApply));
    }

    internal void Recompute()
    {
        bool emptyOnly = Lot != null && Cases.Any(c => !c.IsBlank) && Cases.All(c => c.IsBlank || c.OnlyEmpty);
        if (emptyOnly != EmptyOnly)
        {
            EmptyOnly = emptyOnly;
            foreach (var c in Cases) c.Remark();
        }
        var found = BulkDensity.Of(Cases.Select(c => c.Weighed), AnyBad);
        Result = found?.Pcd;
        CaseVolume = found?.CaseVolume;
        PowderText = found is { } f ? ShowMass(f.Powder) : "";
        WaterText = found is { } g ? ShowMass(g.Water) : "";
        CountText = found is { } h ? Loc.F("Assist.PcdCount", h.Count) : "";
        ResultText = Result is { } r ? ShowDensity(r) : "–";
        CaseVolumeText = CaseVolume is { } v ? ShowVolume(v) : "–";
        Error = "";
        Changed(nameof(Result), nameof(CaseVolume), nameof(AnyBad), nameof(CanApply), nameof(HasAverages), nameof(EmptyOnly));
    }

    internal double? Kg(string text) => Num(text) is { } v && v > 0 ? _mass.ToBase(v) : null;
    internal string ShowMass(double kg) => Show(_mass.FromBase(kg), _mass.Decimals);
    string ShowDensity(double kgM3) => Show(_density.FromBase(kgM3), _density.Decimals);
    string ShowVolume(double m3) => Show(_volume.FromBase(m3), _volume.Decimals);

    public override string Problem =>
        Error.Length > 0 ? Error
        : AnyBad ? Loc.T("Assist.PcdIncomplete")
        : "";

    // GMP shows "already verified" as a plain note, not as a problem
    public override string Note =>
        Problem.Length == 0 && EmptyOnly ? Loc.T("Assist.PcdEmptyOnly")
        : Problem.Length == 0 && !CanApplyCaseVolume && Result != null ? Loc.T("Assist.PcdVerified") : "";

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes the ticked results (one undo step) and marks each written input verified, as GMP does.</summary>
    public bool Apply()
    {
        if (!CanApply || Result is not { } r || CaseVolume is not { } v) return false;
        bool pcd = ApplyPcd, volume = ApplyCaseVolume && CanApplyCaseVolume;
        return Write(s =>
        {
            if (pcd) Set(s, Fields.BulkDensity, r);
            if (volume) Set(s, Fields.CaseVolume, v);
        });
    }

    static void Set(LoadSession s, FieldDef f, double value)
    {
        s.SetBase(f, value);
        if (Measured.Applies(f.Section, f.Name) && Measured.State(s.Doc, f.Section, f.Name) != MeasureState.Verified)
            Measured.Confirm(s.Doc, f.Section, f.Name);
    }
}

/// <summary>One weighed case: empty, with powder, then with water. All three blank: not used.</summary>
public sealed partial class PcdCaseViewModel(int number, PcdViewModel owner) : ObservableObject
{
    public int Number { get; } = number;
    /// <summary>The row's number, or the case's number in the chosen brass lot.</summary>
    public string NumberText => (LotNumber > 0 ? LotNumber : Number).ToString(Loc.Culture);
    [ObservableProperty] string _emptyText = "";
    [ObservableProperty] string _powderFilledText = "";
    [ObservableProperty] string _waterFilledText = "";

    partial void OnEmptyTextChanged(string value) => Changed();
    partial void OnPowderFilledTextChanged(string value) => Changed();
    partial void OnWaterFilledTextChanged(string value) => Changed();

    public BulkDensity.Case Weighed => new(owner.Kg(EmptyText), owner.Kg(PowderFilledText), owner.Kg(WaterFilledText));
    internal bool IsBlank => EmptyText.Trim().Length == 0 && PowderFilledText.Trim().Length == 0 && WaterFilledText.Trim().Length == 0;
    /// <summary>Only the empty box typed in.</summary>
    internal bool OnlyEmpty => EmptyText.Trim().Length > 0 && PowderFilledText.Trim().Length == 0 && WaterFilledText.Trim().Length == 0;
    /// <summary>Typed in but not usable: it blocks Apply so a case is never left out unseen (GMP). Rows of empty weights
    /// only, kept in a lot for sorting, are wrong only when the empty weight does not read.</summary>
    public bool IsBad => !IsBlank && (owner.EmptyOnly ? Weighed.Empty == null : !Weighed.IsComplete);
    public bool EmptyBad => !IsBlank && Weighed.Empty == null;
    public bool PowderBad => !IsBlank && !owner.EmptyOnly && Weighed.Powder == null;
    public bool WaterBad => !IsBlank && !owner.EmptyOnly && Weighed.Water == null;
    public string PowderNetText => Weighed.Powder is { } p ? owner.ShowMass(p) : "";
    public string WaterNetText => Weighed.Water is { } w ? owner.ShowMass(w) : "";
    /// <summary>What a screen reader says for the boxes: "Case empty 3".</summary>
    public string EmptyName => $"{Loc.T("Assist.PcdEmpty")} {NumberText}";
    public string PowderName => $"{Loc.T("Assist.PcdPowderFilled")} {NumberText}";
    public string WaterName => $"{Loc.T("Assist.PcdWaterFilled")} {NumberText}";

    void Changed()
    {
        Remark();
        owner.Recompute();
    }

    internal void Remark()
    {
        foreach (var n in new[] { nameof(Weighed), nameof(IsBad), nameof(EmptyBad), nameof(PowderBad), nameof(WaterBad), nameof(PowderNetText), nameof(WaterNetText) })
            OnPropertyChanged(n);
    }
}
