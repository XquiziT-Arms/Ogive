using System.Globalization;

namespace Ogive.Core;

/// <summary>One entry of the reloading glossary: its id, the inputs whose tip links to it, and its texts
/// (<c>Gloss.{Id}.Term</c>, <c>Gloss.{Id}.Text</c>, Ogive's own words in every language).</summary>
public sealed record GlossTerm(string Id, IReadOnlyList<FieldDef> Fields)
{
    public string TermKey => $"Gloss.{Id}.Term";
    public string TextKey => $"Gloss.{Id}.Text";
    public string Term => Loc.T(TermKey);
    public string Text => Loc.T(TextKey);
}

/// <summary>The reloading glossary. An input's hover tip names its entry (<see cref="TipLine"/>), and F1 while the tip
/// shows opens the glossary there.</summary>
public static class Glossary
{
    static GlossTerm T(string id, params FieldDef[] fields) => new(id, fields);

    public static readonly IReadOnlyList<GlossTerm> Terms =
    [
        T("charge", Fields.Charge),
        T("casecapacity", Fields.CaseVolume),
        T("bulletweight", Fields.BulletWeight),
        T("bulletlength", Fields.BulletLength, Fields.BulletDiameter),
        T("seatingdepth", Fields.SeatingDepth),
        T("oal", Fields.Oal, Fields.CaseLength),
        T("boattail", Fields.TailType, Fields.TailLength, Fields.TailDiameterA, Fields.TailDiameterB),
        T("barrel", Fields.BarrelLength, Fields.Twist),
        T("bore", Fields.BoreArea, Fields.GrooveDiameter),
        T("startpressure", Fields.StartPressure),
        T("friction", Fields.Friction),
        T("primerjump", Fields.PrimerJump),
        T("burnrate", Fields.Ba, Fields.PressureExponent),
        T("progressivity", Fields.A0, Fields.A1, Fields.Z1, Fields.Z2),
        T("heat", Fields.Qex, Fields.K),
        T("covolume", Fields.Eta),
        T("density", Fields.SolidDensity, Fields.BulkDensity),
        T("powdertemp", Fields.Temperature, Fields.ColdCoefficient, Fields.HotCoefficient),
        T("pressurelimit", Fields.MaxPressure),
        T("peakpressure"),
        T("velocity"),
        T("energy", Fields.RifleWeight),
        T("burnout"),
        T("barreltime"),
        T("node"),
        T("ladder"),
        T("pin"),
        T("sensitivity"),
        T("together"),
        T("estimate"),
        T("models"),
        T("chronograph"),
        T("sd"),
        T("es"),
        T("spreads"),
        // The terms the sheets of 1.1 to 1.7 use
        T("bc"),
        T("g1g7"),
        T("zero"),
        T("sightheight"),
        T("mach"),
        T("dope"),
        T("stationpressure"),
        T("montecarlo"),
        T("samples"),
        T("seed"),
        T("percentile"),
        T("budget"),
        T("sdinterval"),
        T("trend"),
        T("goalseek"),
        T("tradeoff"),
        T("loadratio"),
        T("bundle"),
        T("history"),
        T("backup"),
        T("lot"),
        T("rangeday"),
        // The signs the stop rules and range mode log, and the Ladder's bullet lead time
        T("pressuresigns"),
        T("primer"),
        T("ejectormark"),
        T("boltlift"),
        T("blt"),
        // The words of Bullets and Lots. A load holds CBTO and BBTO (the bullet's further
        // inputs), so both inputs' tips open this entry
        T("cbto", Fields.Cbto, Fields.Bbto),
        T("baseogive"),
        T("comparator"),
        T("bearing"),
        T("jump"),
        T("lots"),
    ];

    public static GlossTerm? ById(string id) => Terms.FirstOrDefault(t => t.Id == id);

    /// <summary>The entry an input's tip links to; null when it has none.</summary>
    public static GlossTerm? For(FieldDef f) => Terms.FirstOrDefault(t => t.Fields.Contains(f));

    /// <summary>The tip's line that names the entry ("Glossary: Seating depth (F1)"); null when the input has none.</summary>
    public static string? TipLine(FieldDef f) => For(f) is { } t ? Loc.F("Learn.TipGlossary", t.Term) : null;

    /// <summary>The entries in the language's own alphabetical order.</summary>
    public static IReadOnlyList<GlossTerm> Sorted() =>
        Terms.OrderBy(t => t.Term, StringComparer.Create(Loc.Culture, CompareOptions.IgnoreCase)).ToList();

    /// <summary>The entries whose term or text holds every word of the query (case and accents left aside), sorted.</summary>
    public static IReadOnlyList<GlossTerm> Find(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return Sorted();
        var cmp = Loc.Culture.CompareInfo;
        const CompareOptions how = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return Sorted().Where(t => words.All(w => cmp.IndexOf(t.Term, w, how) >= 0 || cmp.IndexOf(t.Text, w, how) >= 0)).ToList();
    }
}
