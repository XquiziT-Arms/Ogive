using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>The lessons' sandbox load. Every number in it is MADE UP for teaching: round numbers picked so
/// GMP's engine gives a tidy curve, not a real cartridge, bullet or powder, not taken from any manual, any database
/// (GMP's or Gordon's Reloading Tool's) or anyone's loads. It is built fresh in memory for every run with GMP's own
/// <see cref="LoadDocument.CreateNew"/> and never saved anywhere: it has no path, and nothing in the lessons writes a file.</summary>
public static class LessonSample
{
    /// <summary>The three made-up powders of the powder lesson: one slower, the sample's own, one faster. Only the burn
    /// rate differs, so the lesson shows that one thing.</summary>
    public const string SlowPowder = "slow", SamplePowder = "sample", FastPowder = "fast";

    // the made-up inputs, in the units GMP stores them in (cm³, mm, mm², bar, g …)
    static readonly (string Section, string Name, double Value, string Unit)[] Numbers =
    [
        ("caliber", "casevol", 3.80, "cm3"),
        ("caliber", "oal", 80.0, "mm"),
        ("caliber", "caselen", 55.0, "mm"),
        ("caliber", "Dz", 7.00, "mm"),
        ("caliber", "Aeff", 39.0, "mm2"),
        ("caliber", "pMaxZul", 4200, "bar"),
        ("caliber", "sebert", 0.5, ""),
        ("caliber", "ps", 300, "bar"),
        ("gun", "xe", 650, "mm"),
        ("gun", "twistlen", 230, "mm"),
        ("gun", "mgun", 0, "kg"),
        ("gun", "gjump", 0, "mm"),
        ("projectile", "Dbul", 7.00, "mm"),
        ("projectile", "mp", 9.00, "g"),
        ("projectile", "glen", 33.0, "mm"),
        ("projectile", "gdepth", 8.0, "mm"),
        ("projectile", "gpressure", 300, "bar"),
        ("projectile", "gTailType", 0, ""),
        ("projectile", "gfriction", 0, "bar"),
        ("propellant", "Ba", 0.600, ""),
        ("propellant", "Qex", 3800, "kJ/kg"),
        ("propellant", "k", 1.230, ""),
        ("propellant", "a0", 1.000, ""),
        ("propellant", "a1", 0, ""),
        ("propellant", "z1", 0.400, ""),
        ("propellant", "z2", 0.800, ""),
        ("propellant", "eta", 1.0, "cm3/kg"),
        ("propellant", "pc", 1600, "kg/m3"),
        ("propellant", "pcd", 950, "kg/m3"),
        ("propellant", "pt", 21, "Cel"),
        ("propellant", "tcc", 0, ""),
        ("propellant", "tch", 0, ""),
        ("propellant", "mc", 2.60, "g"),
    ];

    /// <summary>The made-up burn rates of the powder lesson's three powders.</summary>
    public static double BurnRate(string powder) => powder switch { SlowPowder => 0.500, FastPowder => 0.700, _ => 0.600 };
    public static IReadOnlyList<string> Powders { get; } = [SlowPowder, SamplePowder, FastPowder];

    /// <summary>The names the sandbox load carries: each says it is made up, in every language the load is built in.</summary>
    public static string Name(string part) => Loc.T("Lessons.Sample." + part);

    /// <summary>A new copy of the made-up sample, in memory only.</summary>
    public static LoadDocument Build()
    {
        var doc = LoadDocument.CreateNew();
        doc.Set("caliber", "CaliberName", Name("Cartridge"));
        doc.Set("gun", "GunName", Name("Rifle"));
        doc.Set("projectile", "ProjectileName", Name("Bullet"));
        doc.Set("propellant", "pname", Name("Powder"));
        foreach (var (section, name, value, unit) in Numbers)
            doc.Set(section, name, value.ToString("R", CultureInfo.InvariantCulture), unit, "decimal");
        return doc;
    }

    /// <summary>The engine's settings for every lesson run: the model of Gordon's Reloading Tool with nothing stored,
    /// so a run reads no BNP1 store and writes none, whatever the user's own setting is.</summary>
    public static Settings Settings => new();
}

/// <summary>How a lesson's steps change the sample: a factor of the input, an amount added to it (in the base unit of
/// its quantity: m, bar, °C …), or a choice of the made-up powders.</summary>
public enum LessonStepKind { Factor, Offset, Powder }

/// <summary>One lesson: what it changes and the steps of its "try it yourself". <see cref="Start"/> is the step that is
/// the sample as it is.</summary>
public sealed record Lesson(string Id, string Icon, FieldDef? Field, LessonStepKind Kind, double[] Steps, int Start)
{
    public string Title => Loc.T($"Lessons.{Id}.Title");
    public string Body => Loc.T($"Lessons.{Id}.Body");
    public string Try => Loc.T($"Lessons.{Id}.Try");
    public string Look => Loc.T($"Lessons.{Id}.Look");
    public int Count => Steps.Length;
}

/// <summary>The twelve short lessons and their runs. Each run is a fresh copy of the made-up sample,
/// changed through Ogive's <see cref="LoadEdit.SetBase"/> (GMP's units and links), run through GMP's engine as it is with
/// <see cref="Simulation.Run"/>. Nothing here keeps a load or writes a file.</summary>
public static class Lessons
{
    public static IReadOnlyList<Lesson> All { get; } =
    [
        new("curve", "wave", Fields.Charge, LessonStepKind.Factor, [0.96, 0.98, 1.0, 1.02, 1.04], 2),
        new("charge", "powder", Fields.Charge, LessonStepKind.Factor, [0.90, 0.95, 1.0, 1.05, 1.10], 2),
        new("fill", "cartridge", Fields.Charge, LessonStepKind.Factor, [0.85, 1.0, 1.10, 1.20, 1.30], 1),
        new("seating", "ruler", Fields.SeatingDepth, LessonStepKind.Offset, [-0.002, -0.001, 0, 0.001, 0.002, 0.003], 2),
        new("barrel", "barrel", Fields.BarrelLength, LessonStepKind.Factor, [0.80, 0.90, 1.0, 1.10, 1.20], 2),
        new("burnout", "flame", Fields.BarrelLength, LessonStepKind.Factor, [0.50, 0.625, 0.75, 0.875, 1.0], 4),
        new("temperature", "sun", Fields.Temperature, LessonStepKind.Offset, [-30, -15, 0, 15, 30], 2),
        new("case", "cartridge", Fields.CaseVolume, LessonStepKind.Factor, [0.94, 0.97, 1.0, 1.03, 1.06], 2),
        new("lots", "swap", Fields.Ba, LessonStepKind.Factor, [0.97, 0.985, 1.0, 1.015, 1.03], 2),
        new("powder", "powder", Fields.Ba, LessonStepKind.Powder, [0, 1, 2], 1),
        new("bullet", "bullet", Fields.BulletWeight, LessonStepKind.Factor, [0.90, 0.95, 1.0, 1.05, 1.10], 2),
        new("model", "sliders", Fields.StartPressure, LessonStepKind.Factor, [0.5, 0.75, 1.0, 1.5, 2.0], 2),
    ];

    public static Lesson? Find(string id) => All.FirstOrDefault(l => l.Id == id);

    /// <summary>The sample with a lesson's step applied: a new document, never the user's load.</summary>
    public static LoadDocument Changed(Lesson lesson, int step)
    {
        var doc = LessonSample.Build();
        step = Math.Clamp(step, 0, lesson.Count - 1);
        if (step == lesson.Start || lesson.Field is not { } f) return doc;
        double s = lesson.Steps[step];
        double value = lesson.Kind switch
        {
            LessonStepKind.Factor => LoadEdit.GetBase(doc, f) * s,
            LessonStepKind.Offset => LoadEdit.GetBase(doc, f) + s,
            _ => LessonSample.BurnRate(LessonSample.Powders[(int)s]),
        };
        LoadEdit.SetBase(doc, f, value);
        return doc;
    }

    /// <summary>The input's value at a step, in its base unit (for the step's label).</summary>
    public static double ValueAt(Lesson lesson, int step) => lesson.Field is { } f ? LoadEdit.GetBase(Changed(lesson, step), f) : 0;

    /// <summary>A lesson step through GMP's engine.</summary>
    public static Simulation Run(Lesson lesson, int step) => Simulation.Run(Changed(lesson, step).Snapshot(), LessonSample.Settings);

    /// <summary>The sample as it is, through GMP's engine.</summary>
    public static Simulation RunSample() => Simulation.Run(LessonSample.Build().Snapshot(), LessonSample.Settings);

    /// <summary>Lesson ids as Ogive keeps them in its preferences: known ids only, each once, in the lessons' order.</summary>
    public static List<string> Known(IEnumerable<string>? ids)
    {
        var set = new HashSet<string>(ids ?? [], StringComparer.Ordinal);
        return All.Where(l => set.Contains(l.Id)).Select(l => l.Id).ToList();
    }
}
