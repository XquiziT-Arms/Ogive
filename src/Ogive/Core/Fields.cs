using Grt.Core;

namespace Ogive.Core;

/// <summary>One numeric input of a load as Ogive shows it. Section and Name are the .grtload's own; FileUnit is the
/// fixed unit GMP stores the input in (only the bullet weight honours the file's unit attribute, as GMP's
/// GrtLoad.ReadsUnit says).</summary>
public sealed record FieldDef(string Section, string Name, string LabelKey, Quantity? Quantity, string FileUnit,
    string? HintKey = null, double Min = 0)
{
    /// <summary>The label and the hint in the language in use (the keys are <see cref="Loc"/>'s).</summary>
    public string Label => Loc.T(LabelKey);
    public string? Hint => HintKey is null ? null : Loc.T(HintKey);
    /// <summary>The label where the row's group is not there to say whose it is: "Bullet · Weight".</summary>
    public string FullLabel => Section == "projectile" && Name is "mp" or "Dbul" or "glen" ? Loc.T("Kinds.One.projectile") + " · " + Label : Label;
    /// <summary>The key GMP's UnitSet looks the display unit up by.</summary>
    public string UnitKey => Name;
    /// <summary>For an input without a quantity (a powder constant): the most decimals shown, the size of one drag
    /// step and the unit written after it.</summary>
    public int Decimals { get; init; } = 6;
    public double Step { get; init; } = 0.01;
    public string PlainUnit { get; init; } = "";
    public double Max { get; init; } = double.PositiveInfinity;
    /// <summary>GMP's typed-value limits (its FieldCatalog Min/Max, here in the base unit like <see cref="Min"/>: its
    /// 2000 mm is 2 m; null where it has none): a value typed outside them is refused with a message and the load keeps
    /// what it had. A value already in a load file is kept as it is, and <see cref="Min"/>/<see cref="Max"/> stay what the
    /// explorers and the clamps use.</summary>
    public double? TypedMin { get; init; }
    public double? TypedMax { get; init; }
    /// <summary>True when a value (base unit) is one GMP takes typed in.</summary>
    public bool TypedInRange(double value) =>
        !(TypedMin is { } lo && value < lo - Slack(lo)) && !(TypedMax is { } hi && value > hi + Slack(hi));
    // a unit round trip (78.74 in back to metres) must not refuse the limit it shows
    static double Slack(double limit) => Math.Max(Math.Abs(limit), 1) * 1e-9;
    /// <summary>The value GMP's engine uses when the input is 0 (a powder's temperature coefficients, the pressure
    /// exponent); null for the others.</summary>
    public double? Standard { get; init; }
    /// <summary>Names of a whole-number input's values 0, 1, 2 … (the bullet's tail type).</summary>
    public IReadOnlyList<string>? Choices => ChoiceKeys?.Select(Loc.T).ToList();
    public IReadOnlyList<string>? ChoiceKeys { get; init; }
}

/// <summary>A text input of a load (the primer, the brass, the rifle's name): information GMP keeps with the load.</summary>
public sealed record TextDef(string Section, string Name, string LabelKey, string PlaceholderKey)
{
    public string Label => Loc.T(LabelKey);
    public string Placeholder => Loc.T(PlaceholderKey);
}

/// <summary>The inputs the canvas edits. Add a field here and place it in a group; nothing else is needed.</summary>
public static class Fields
{
    public static readonly FieldDef CaseVolume = new("caliber", "casevol", "Fields.CaseCapacity", Quantity.Volume, "cm3", "Fields.OverflowCapacityOfTheFired");
    public static readonly FieldDef Oal = new("caliber", "oal", "Fields.OverallLength", Quantity.Length, "mm", "Fields.CartridgeOverallLengthMovesThe");
    public static readonly FieldDef CaseLength = new("caliber", "caselen", "Fields.CaseLength", Quantity.Length, "mm");
    public static readonly FieldDef MaxPressure = new("caliber", "pMaxZul", "Fields.PressureLimit", Quantity.Pressure, "bar", "Fields.TheCartridgesMaximumAllowedPressure");
    public static readonly FieldDef StartPressure = new("caliber", "ps", "Fields.StartPressure", Quantity.Pressure, "bar", "Fields.GasPressureAtWhichThe");
    public static readonly FieldDef GrooveDiameter = new("caliber", "Dz", "Bore.GrooveDiameter", Quantity.Length, "mm");

    public static readonly FieldDef BarrelLength = new("gun", "xe", "Ladder.BarrelLength", Quantity.Length, "mm") { TypedMax = 2.0 };   // GMP: 2000 mm
    public static readonly FieldDef Twist = new("gun", "twistlen", "Fields.Twist", Quantity.Length, "mm", "Fields.LengthOfOneFullTurn") { TypedMin = 0 };

    public static readonly FieldDef BulletWeight = new("projectile", "mp", "Fields.Weight", Quantity.Mass, "g");
    public static readonly FieldDef BulletDiameter = new("projectile", "Dbul", "Fields.Diameter", Quantity.Length, "mm");
    public static readonly FieldDef BulletLength = new("projectile", "glen", "Fields.Length", Quantity.Length, "mm");
    public static readonly FieldDef SeatingDepth = new("projectile", "gdepth", "Ladder.SeatingDepth", Quantity.Length, "mm", "Fields.HowDeepTheBulletSits");

    public static readonly FieldDef Charge = new("propellant", "mc", "Ladder.Charge", Quantity.Mass, "g");
    public static readonly FieldDef Temperature = new("propellant", "pt", "Fields.PowderTemperature", Quantity.Temperature, "Cel", Min: -60) { TypedMin = -20, TypedMax = 60 };

    // ── the rest of GMP's inputs, shown under "All inputs" ────────────────────────────────────────────────────

    static FieldDef Plain(string section, string name, string label, string hint, double step, double min = 0) =>
        new(section, name, label, null, "", hint, min) { Step = step };

    public static readonly FieldDef BoreArea = new("caliber", "Aeff", "Bore.BoreCrossSection", Quantity.Area, "mm2", "Fields.EffectiveCrossSectionOfThe");
    public static readonly FieldDef Sebert = Plain("caliber", "sebert", "Fields.SebertFactor", "Fields.ShareOfTheChargeThat", 0.01) with { Max = 1, Decimals = 3 };
    public static readonly FieldDef RifleWeight = new("gun", "mgun", "Fields.RifleWeight", Quantity.GunMass, "kg", "Fields.UsedForTheRecoilFigures");
    public static readonly FieldDef PrimerJump = new("gun", "gjump", "Jump.PrimerJump", Quantity.Length, "mm", "Fields.HowFarThePrimerAlone");
    public static readonly FieldDef Friction = new("projectile", "gfriction", "Fields.BoreResistance", Quantity.Pressure, "bar", "Fields.TheBulletsResistanceAlongThe");
    public static readonly FieldDef TailType = new("projectile", "gTailType", "Fields.Tail", null, "", "Fields.FlatBaseHollowBaseOr")
        { ChoiceKeys = ["Fields.FlatBase", "Fields.HollowBase", "Fields.BoatTail"], Step = 1, Decimals = 0, Max = 2 };
    public static readonly FieldDef TailLength = new("projectile", "gtailh", "Fields.TailLength", Quantity.Length, "mm", "Fields.LengthOfTheBoatTail");
    public static readonly FieldDef TailDiameterA = new("projectile", "gTailDiaA", "Fields.TailDiameterA", Quantity.Length, "mm");
    public static readonly FieldDef TailDiameterB = new("projectile", "gTailDiaB", "Fields.TailDiameterB", Quantity.Length, "mm");
    /// <summary>GMP's comparator lengths, two of its eleven inputs to verify (<see cref="Verify"/>). With both
    /// given they set the seating depth (case length − CBTO + BBTO), as GMP's link does (<see cref="LoadEdit"/>).</summary>
    public static readonly FieldDef Cbto = new("projectile", "cbto", "Fields.CbtoCaps", Quantity.Length, "mm");
    public static readonly FieldDef Bbto = new("projectile", "bbto", "Fields.BbtoCaps", Quantity.Length, "mm");

    public static readonly FieldDef Ba = Plain("propellant", "Ba", "Fields.BurnRateBa", "Fields.CombustionCoefficientHowFastThe", 0.005) with { TypedMin = 0.1, TypedMax = 15 };
    public static readonly FieldDef K = Plain("propellant", "k", "Fields.HeatRatioK", "Fields.IsentropicExponentOfThePowder", 0.001) with { TypedMin = 1.0001, TypedMax = 1.5 };
    /// <summary>Qex has GMP's SpecificEnergy quantity, so a click on its unit shows J/g (the same
    /// number); the file keeps kJ/kg. PlainUnit stays for the places that name its stored unit.</summary>
    public static readonly FieldDef Qex = new("propellant", "Qex", "Fields.HeatOfExplosionQex", Quantity.SpecificEnergy, "kJ/kg", "Fields.EnergyReleasedPerMassOf")
        { Step = 10, PlainUnit = "kJ/kg" };
    public static readonly FieldDef Eta = Plain("propellant", "eta", "Fields.CovolumeEta", "Fields.VolumeTheGasMoleculesThemselves", 0.01) with { PlainUnit = "cm³/g" };
    public static readonly FieldDef A0 = Plain("propellant", "a0", "Fields.ProgressivityA0", "Fields.BurnProgressionFactorAtThe", 0.01, -100);
    public static readonly FieldDef A1 = Plain("propellant", "a1", "Fields.ProgressivityA1", "Fields.BurnProgressionFactorSecondPart", 0.01, -100);
    public static readonly FieldDef Z1 = Plain("propellant", "z1", "Fields.BurnLimitZ1", "Fields.BurntFractionWhereTheBurn", 0.01) with { Max = 1 };
    public static readonly FieldDef Z2 = Plain("propellant", "z2", "Fields.BurnLimitZ2", "Fields.BurntFractionSecondLimit", 0.01) with { Max = 1 };
    public static readonly FieldDef PressureExponent = Plain("propellant", "pn", "Fields.PressureExponent", "Fields.HowStronglyTheBurnRate", 0.01) with { Standard = 1 };
    public static readonly FieldDef SolidDensity = new("propellant", "pc", "Fields.GrainDensity", Quantity.Density, "kg/m3", "Fields.DensityOfThePowderMaterial");
    public static readonly FieldDef BulkDensity = new("propellant", "pcd", "Fields.BulkDensity", Quantity.Density, "kg/m3", "Fields.DensityOfThePowderAs");
    public static readonly FieldDef ColdCoefficient = Plain("propellant", "tcc", "Fields.ColdCoefficientTcc", "Fields.HowTheBurnRateFalls", 0.0005, -10) with { Standard = Grt.Engine.Solver.DefaultTcc };
    public static readonly FieldDef HotCoefficient = Plain("propellant", "tch", "Fields.HotCoefficientTch", "Fields.HowTheBurnRateRises", 0.0005, -10) with { Standard = Grt.Engine.Solver.DefaultTch };

    public static readonly TextDef RifleName = new("gun", "GunName", "Fields.Rifle", "Fields.NameIt");
    public static readonly TextDef Primer = new("propellant", "primer", "Fields.Primer", "Fields.MakeAndType");
    public static readonly TextDef Brass = new("propellant", "brass", "Fields.Brass", "Fields.MakeAndType");

    public sealed record MoreGroup(string TitleKey, string Icon, IReadOnlyList<FieldDef> Fields, IReadOnlyList<TextDef> Texts)
    {
        public string Title => Loc.T(TitleKey);
    }

    /// <summary>Every other input GMP's engine reads, by part of the load; collapsed until asked for.</summary>
    public static readonly IReadOnlyList<MoreGroup> More =
    [
        new("Kinds.One.caliber", "cartridge", [GrooveDiameter, BoreArea, Sebert], [Brass, Primer]),
        new("Kinds.One.projectile", "bullet", [Cbto, Bbto, Friction, TailType, TailLength, TailDiameterA, TailDiameterB], []),
        new("Kinds.One.propellant", "powder", [Ba, K, Qex, Eta, A0, A1, Z1, Z2, PressureExponent, SolidDensity, BulkDensity, ColdCoefficient, HotCoefficient], []),
        new("Fields.Barrel", "barrel", [RifleWeight, PrimerJump], [RifleName]),
    ];

    /// <summary>Every numeric input Ogive edits.</summary>
    public static IEnumerable<FieldDef> All => Groups.SelectMany(g => g.Fields).Concat(More.SelectMany(g => g.Fields)).Distinct();

    public sealed record Group(string TitleKey, string Table, string Icon, IReadOnlyList<FieldDef> Fields)
    {
        public string Title => Loc.T(TitleKey);
    }

    /// <summary>The inspector's groups, in order. Table is the database table its name is picked from ("" for none).</summary>
    public static readonly IReadOnlyList<Group> Groups =
    [
        new("Kinds.One.caliber", "caliber", "cartridge", [CaseVolume, Oal, CaseLength, MaxPressure]),
        new("Kinds.One.projectile", "projectile", "bullet", [BulletWeight, BulletDiameter, BulletLength, SeatingDepth, StartPressure]),
        new("Kinds.One.propellant", "propellant", "powder", [Charge, Temperature]),
        new("Fields.Barrel", "", "barrel", [BarrelLength, Twist]),
    ];
}
