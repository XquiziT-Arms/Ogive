using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>A choice in a list of the start pressure assistant: a caliber kind, a projectile or a primer.</summary>
public sealed partial class AssistChoice(string label, int index, Action<int> pick) : ObservableObject
{
    public string Label { get; } = label;
    public int Index { get; } = index;
    [ObservableProperty] bool _on;
    [RelayCommand] void Pick() => pick(Index);
}

/// <summary>GMP's ★ on the start (initial) pressure row with Ogive's face: the projectile's and the primer's share
/// picked from GMP's lists (Grt.Core's <see cref="InitialPressureAssist"/>), added up and rounded. The boxes are
/// whole numbers in the start pressure's unit; Apply writes the start pressure, which also writes the bullet's own
/// (<see cref="LoadEdit"/>), in one undo step.</summary>
public sealed partial class StartPressureViewModel : AssistSheet
{
    static readonly CaliberKind[] Kinds = [CaliberKind.Pistol, CaliberKind.Rifle, CaliberKind.Shotgun];
    UnitDef _unit = UnitSet.Metric["ps", Quantity.Pressure];
    int _kind = -1, _projectile = -1, _primer = -1;

    public ObservableCollection<AssistChoice> Calibers { get; } = [];
    public ObservableCollection<AssistChoice> Projectiles { get; } = [];
    public ObservableCollection<AssistChoice> Primers { get; } = [];
    [ObservableProperty] string _unitLabel = "";
    /// <summary>The bullet's own start pressure, or GMP's default for the cartridge, for information.</summary>
    [ObservableProperty] string _baseValueText = "";
    [ObservableProperty] string _projectileText = "";
    [ObservableProperty] string _primerText = "";
    [ObservableProperty] string _resultText = "";

    public bool HasCaliber => _kind >= 0;
    CaliberKind? Kind => _kind >= 0 ? Kinds[_kind] : null;

    public void Open(LoadSession session, UnitSet units)
    {
        Begin(session);
        _unit = Format.UnitOf(Fields.StartPressure, units);
        UnitLabel = Format.Label(_unit);
        double gpressure = session.Doc.GetNumber("projectile", "gpressure");
        BaseValueText = Shown(InitialPressureAssist.BaseValueBar(gpressure, session.Doc.GetVar("caliberfile", "ciptype")));
        Calibers.Clear();
        for (int i = 0; i < Kinds.Length; i++) Calibers.Add(new(Loc.T($"Assist.Ps{Kinds[i]}"), i, PickCaliber));
        Primers.Clear();
        Primers.Add(new(Loc.T("Assist.PsStandard"), 0, PickPrimer));
        Primers.Add(new(Loc.T("Assist.PsMagnum"), 1, PickPrimer));
        Projectiles.Clear();
        _kind = _projectile = _primer = -1;
        ProjectileText = PrimerText = "";
        ResultText = "";
        Changed(nameof(HasCaliber), nameof(CanApply), nameof(ResultBad));
        IsOpen = true;
    }

    string Shown(double bar) => Grouped.Put(_unit.FromBase(bar).ToString("#,##0", Culture));

    /// <summary>Picking the kind of cartridge lists its projectiles (none picked) and fills the primer again, as GMP does.</summary>
    public void PickCaliber(int index)
    {
        _kind = index;
        foreach (var c in Calibers) c.On = c.Index == index;
        Projectiles.Clear();
        if (Kind is { } k)
            for (int i = 0; i < InitialPressureAssist.Projectiles(k).Count; i++) Projectiles.Add(new(Loc.T($"Assist.Ps{k}{i}"), i, PickProjectile));
        _projectile = -1;
        ProjectileText = "";
        FillPrimer();
        Changed(nameof(HasCaliber));
    }

    public void PickProjectile(int index)
    {
        _projectile = index;
        foreach (var p in Projectiles) p.On = p.Index == index;
        if (Kind is { } k && index >= 0 && index < Projectiles.Count) ProjectileText = Shown(InitialPressureAssist.Projectiles(k)[index].Bar);
    }

    public void PickPrimer(int index)
    {
        _primer = index;
        foreach (var p in Primers) p.On = p.Index == index;
        FillPrimer();
    }

    void FillPrimer()
    {
        if (Kind is { } k && _primer is 0 or 1) PrimerText = Shown(InitialPressureAssist.PrimerBar(k, _primer == 1));
    }

    partial void OnProjectileTextChanged(string value) => Calculate();
    partial void OnPrimerTextChanged(string value) => Calculate();
    partial void OnResultTextChanged(string value) => Changed(nameof(CanApply), nameof(ResultBad));

    /// <summary>GMP's Calculate: round(projectile + primer); an empty box is 0, a non-number empties the result.</summary>
    void Calculate()
    {
        ResultText = Part(ProjectileText) is { } a && Part(PrimerText) is { } b
            ? Grouped.Put(Math.Round(a + b, MidpointRounding.AwayFromZero).ToString("#,##0", Culture)) : "";
    }

    double? Part(string text) => text.Trim().Length == 0 ? 0 : Num(text);

    public bool ResultBad => !(Num(ResultText) is > 0);
    public bool CanApply => !ResultBad;

    public override string Problem => Error.Length > 0 ? Error : "";

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes the result into the start pressure (and so the bullet's), one undo step.</summary>
    public bool Apply()
    {
        if (Num(ResultText) is not { } shown || shown <= 0) return false;
        double bar = _unit.ToBase(shown);
        return Write(s => s.SetBase(Fields.StartPressure, bar));
    }
}
