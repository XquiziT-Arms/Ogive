using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>GMP's ★ on the tail type row with Ogive's face: one of GMP's four tail shapes and its sizes, the rules
/// Grt.Core's <see cref="TailAssist"/>. The boxes are in the tail length's unit (inches with 4 places, as GMP's).
/// Apply writes the tail type, length and both diameters (the unused ones as 0) in one undo step.</summary>
public sealed partial class TailViewModel : AssistSheet
{
    UnitDef _unit = UnitSet.Metric["gtailh", Quantity.Length];
    double? _diameter;   // the bullet's own diameter, in the boxes' unit: the drawing's scale

    [ObservableProperty] string _unitLabel = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Flatbase), nameof(Hollowbase), nameof(HollowbaseRound), nameof(Boattail),
        nameof(UsesL), nameof(UsesA), nameof(UsesB), nameof(Shape))] TailCard _card;
    [ObservableProperty] string _lText = "";
    [ObservableProperty] string _aText = "";
    [ObservableProperty] string _bText = "";

    public bool Flatbase => Card == TailCard.Flatbase;
    public bool Hollowbase => Card == TailCard.Hollowbase;
    public bool HollowbaseRound => Card == TailCard.HollowbaseRound;
    public bool Boattail => Card == TailCard.Boattail;
    public bool UsesL => TailAssist.UsesL(Card);
    public bool UsesA => TailAssist.UsesA(Card);
    public bool UsesB => TailAssist.UsesB(Card);
    /// <summary>The card as a number for the drawing (0–3, GMP's order).</summary>
    public int Shape => (int)Card;
    [RelayCommand] void UseFlatbase() => Card = TailCard.Flatbase;
    [RelayCommand] void UseHollowbase() => Card = TailCard.Hollowbase;
    [RelayCommand] void UseHollowbaseRound() => Card = TailCard.HollowbaseRound;
    [RelayCommand] void UseBoattail() => Card = TailCard.Boattail;

    public void Open(LoadSession session, UnitSet units)
    {
        Begin(session);
        _unit = Format.UnitOf(Fields.TailLength, units);
        UnitLabel = Format.Label(_unit);
        double a = session.GetBase(Fields.TailDiameterA), b = session.GetBase(Fields.TailDiameterB);
        double dbul = session.GetBase(Fields.BulletDiameter);
        _diameter = dbul > 0 ? _unit.FromBase(dbul) : null;
        LText = Box(session.GetBase(Fields.TailLength));
        AText = Box(a);
        BText = Box(b);
        Card = TailAssist.CardFor((int)session.GetBase(Fields.TailType), a, b);
        Recheck();
        IsOpen = true;
    }

    /// <summary>Inches with 4 places (GMP's tail boxes), other units their own decimals.</summary>
    string Box(double m) => _unit.Symbol == "in" ? _unit.FromBase(m).ToString("0.0000", Culture) : Show(_unit.FromBase(m), _unit.Decimals);

    partial void OnCardChanged(TailCard value) => Recheck();
    partial void OnLTextChanged(string value) => Recheck();
    partial void OnATextChanged(string value) => Recheck();
    partial void OnBTextChanged(string value) => Recheck();
    void Recheck() => Changed(nameof(LBad), nameof(ABad), nameof(BBad), nameof(CanApply), nameof(Picture), nameof(PictureSpoken));

    /// <summary>What the drawing shows now: the card and the sizes as typed (a box that is not a number is left out).</summary>
    public TailPicture Picture => new(Card, _diameter, Num(LText), Num(AText), Num(BText));

    /// <summary>The drawing in words for a screen reader: the card's name, then each size the card uses.</summary>
    public string PictureSpoken
    {
        get
        {
            string Part(bool used, string key, string text) => used ? $"{Loc.T(key)}: {(Num(text) is { } v ? Show(v, 4) : "–")} {UnitLabel}" : "";
            string name = Loc.T(Card switch
            {
                TailCard.Hollowbase => "Assist.TailHollowbase",
                TailCard.HollowbaseRound => "Assist.TailHollowbaseRound",
                TailCard.Boattail => "Assist.TailBoattail",
                _ => "Assist.TailFlatbase",
            });
            return string.Join(", ", new[] { name, Part(UsesL, "Assist.TailL", LText), Part(UsesA, "Assist.TailA", AText), Part(UsesB, "Assist.TailB", BText) }
                .Where(x => x.Length > 0));
        }
    }

    /// <summary>GMP's rule: B must be below A when B is used; both boxes are marked otherwise.</summary>
    bool BNotBelowA => UsesB && Num(AText) is { } a && Num(BText) is { } b && b >= a;
    public bool LBad => UsesL && !(Num(LText) is > 0);
    public bool ABad => UsesA && (!(Num(AText) is > 0) || BNotBelowA);
    public bool BBad => UsesB && (!(Num(BText) is > 0) || BNotBelowA);
    public bool CanApply => !(LBad || ABad || BBad);

    public override string Problem =>
        Error.Length > 0 ? Error
        : BNotBelowA ? Loc.T("Assist.TailBBelowA")
        : LBad ? Loc.T("Assist.TailL") + " > 0"
        : ABad ? Loc.T("Assist.TailA") + " > 0"
        : BBad ? Loc.T("Assist.TailB") + " > 0"
        : "";

    [RelayCommand] void Use() => Apply();

    /// <summary>Writes the card's code and sizes, the unused ones as 0, in one undo step.</summary>
    public bool Apply()
    {
        if (!CanApply) return false;
        double Base(string text) => Num(text) is { } v ? _unit.ToBase(v) : 0;
        var v = TailAssist.Values(Card, Base(LText), Base(AText), Base(BText));
        return Write(s =>
        {
            s.SetBase(Fields.TailType, v.TailType);
            s.SetBase(Fields.TailLength, v.L);
            s.SetBase(Fields.TailDiameterA, v.A);
            s.SetBase(Fields.TailDiameterB, v.B);
        });
    }
}
