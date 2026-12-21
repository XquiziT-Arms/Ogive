using System.Text.Json;
using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>range-plans.json. The user's printable range test plans, each linked to a load. A load names its
/// plans here, never in its own file (<see cref="LoadLink"/>). A plan lists only the charges the user typed or the ladder
/// they built: Ogive never suggests a charge, and never ranks or judges one.</summary>
public sealed class PlanFile : SideDoc
{
    public List<RangePlan> Plans { get; set; } = [];
}

/// <summary>One test plan. <see cref="Id"/> is a stable string (32 hex digits, made once and never changed): other side
/// files point at a plan by it alone.</summary>
public sealed class RangePlan : SideRecord
{
    public const string FromLadder = "ladder", Typed = "typed";
    public const string InSequence = "sequence", Randomised = "random";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The day it was made, "yyyy-MM-dd".</summary>
    public string Created { get; set; } = "";
    public LoadLink Load { get; set; } = new();
    /// <summary>Where the charges came from: <see cref="FromLadder"/> (copied from the ladder when chosen) or <see cref="Typed"/>.</summary>
    public string Source { get; set; } = Typed;
    /// <summary>The charges, in the plan's order (a ladder lowest first; typed ones as typed).</summary>
    public List<PlanCharge> Charges { get; set; } = [];
    /// <summary>Shots fired with each charge.</summary>
    public int Shots { get; set; } = RangePlans.DefaultShots;
    /// <summary><see cref="InSequence"/> (each charge's shots together, in the plan's order) or <see cref="Randomised"/>.</summary>
    public string Order { get; set; } = InSequence;
    /// <summary>The randomised order's seed (1 to 999,999): the same seed gives the same order on every computer.</summary>
    public int Seed { get; set; } = 1;
}

/// <summary>A charge of a plan, in kilograms (GMP's base unit of mass).</summary>
public sealed class PlanCharge : SideRecord
{
    public double MassKg { get; set; }
}

/// <summary>One shot of the plan as it is fired: which charge (an index into <see cref="RangePlan.Charges"/>) and which
/// of that charge's shots it is (from 1).</summary>
public readonly record struct PlanShot(int Charge, int Shot);

public enum PlanMatchKind
{
    /// <summary>Each imported string goes under the plan charge at its place (string 1, the first charge, and so on).</summary>
    ByString,
    /// <summary>The imported strings hold the whole plan: their shots, joined in import order, are filed shot by shot in
    /// the plan's firing order.</summary>
    ByShot,
}

/// <summary>How imported strings are filed under a plan's charges: for <see cref="PlanMatchKind.ByString"/> the charge of
/// each string (−1: past the plan's charges, left as it is); for <see cref="PlanMatchKind.ByShot"/> the charge of each shot.</summary>
public sealed record PlanMatch(PlanMatchKind Kind, IReadOnlyList<int> ChargeOf);

public static class RangePlans
{
    public const string Name = "range-plans";
    public const int Schema = 1;
    public const int DefaultShots = 5, MaxShots = 30, MaxCharges = 64;
    public const int MinSeed = 1, MaxSeed = 999_999;
    /// <summary>The heaviest charge kept (100 g, about 1,543 gr); a lighter one must be above nothing.</summary>
    public const double MaxMassKg = 0.1;

    public static readonly SideKind<PlanFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<PlanFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A new seed, from the system's randomness (the order it gives is then fixed by the seed alone).</summary>
    public static int NewSeed() => Random.Shared.Next(MinSeed, MaxSeed + 1);

    public static bool GoodMass(double kg) => double.IsFinite(kg) && kg > 0 && kg <= MaxMassKg;

    /// <summary>After every read: no nulls, every plan an id (unique), the charges real masses (at most
    /// <see cref="MaxCharges"/>), the shots, order and seed in range. A plan without an id (or with another plan's) gets a
    /// new one, kept from the next write; every other id is left as it is.</summary>
    public static void Tidy(PlanFile f)
    {
        f.Plans = (f.Plans ?? []).Where(p => p != null).ToList();
        var ids = new HashSet<string>();
        foreach (var p in f.Plans)
        {
            p.Name ??= ""; p.Created ??= "";
            if (string.IsNullOrWhiteSpace(p.Id) || !ids.Add(p.Id)) { p.Id = NewId(); ids.Add(p.Id); }
            p.Load ??= new();
            p.Load.Path ??= ""; p.Load.Caliber ??= ""; p.Load.Bullet ??= ""; p.Load.Powder ??= ""; p.Load.FileName ??= ""; p.Load.Fingerprint ??= "";
            if (p.Source is not (RangePlan.FromLadder or RangePlan.Typed)) p.Source = RangePlan.Typed;
            if (p.Order is not (RangePlan.InSequence or RangePlan.Randomised)) p.Order = RangePlan.InSequence;
            p.Charges = (p.Charges ?? []).Where(c => c != null && GoodMass(c.MassKg)).Take(MaxCharges).ToList();
            p.Shots = Math.Clamp(p.Shots, 1, MaxShots);
            p.Seed = TidySeed(p.Seed);
        }
    }

    /// <summary>A seed held in range the same way every time (a typed 0 or a negative one is never random).</summary>
    public static int TidySeed(int seed) =>
        seed is >= MinSeed and <= MaxSeed ? seed : (int)(Math.Abs((long)seed) % MaxSeed) + MinSeed;

    /// <summary>A file that does not read as a whole: keeps every plan that reads on its own.</summary>
    static PlanFile? Salvage(JsonElement root)
    {
        var f = new PlanFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("plans", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
        {
            try { if (item.Deserialize<RangePlan>(SideStore.Json) is { } p) f.Plans.Add(p); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        return f.Plans.Count > 0 ? f : null;
    }

    // ── the order ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every shot of the plan in the order it is fired. In sequence: the first charge's shots, then the next
    /// charge's. Randomised: the same shots shuffled by the plan's seed (Ogive's own shuffle, <see cref="Shuffle"/>, so
    /// the order never depends on the .NET version). Within a charge the shots count up as they come.</summary>
    public static IReadOnlyList<PlanShot> Order(RangePlan p)
    {
        int n = p.Charges.Count, k = Math.Clamp(p.Shots, 1, MaxShots);
        var list = new int[n * k];
        for (int c = 0, i = 0; c < n; c++)
            for (int s = 0; s < k; s++) list[i++] = c;
        if (p.Order == RangePlan.Randomised) Shuffle(list, p.Seed);
        var count = new int[n];
        return list.Select(c => new PlanShot(c, ++count[c])).ToList();
    }

    /// <summary>A Fisher–Yates shuffle driven by SplitMix64 from <paramref name="seed"/>, each draw bounded by the high half
    /// of a 128-bit product. Written out here, not System.Random, so the same seed gives the same order everywhere.</summary>
    public static void Shuffle<T>(IList<T> items, int seed)
    {
        ulong state = (ulong)(uint)seed;
        ulong Next()
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = (int)Math.BigMul(Next(), (ulong)(i + 1), out _);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    public static int TotalShots(RangePlan p) => p.Charges.Count * Math.Clamp(p.Shots, 1, MaxShots);

    // ── charges ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A comma that is not between two digits.</summary>
    static readonly System.Text.RegularExpressions.Regex CommaApart = new(@"(?<!\d),|,(?!\d)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The charges typed in a box, in the shown unit: numbers apart by spaces, new lines or semicolons (and, where the
    /// comma is not the decimal mark, commas not between two digits or right after a number's decimals). Null when a part is not a charge (not a number, not above nothing or
    /// heavier than <see cref="MaxMassKg"/>) or there are more than <see cref="MaxCharges"/>; empty for an empty box.</summary>
    public static IReadOnlyList<double>? ParseCharges(string text, UnitDef unit, System.Globalization.CultureInfo culture)
    {
        text ??= "";
        // where the comma is not the decimal mark it separates charges, but not between two digits: "41,5" is one charge
        // read by Ogive's usual typing rule (41.5, as GMP reads a lone comma; "1,234" is grouped), never 41 and 5
        string dec = culture.NumberFormat.NumberDecimalSeparator;
        if (dec != ",")
        {
            // a comma right after a number's decimals cannot group thousands, so it separates: "41.5,42" is 41.5 and 42
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<=\d" + System.Text.RegularExpressions.Regex.Escape(dec) + @"\d+),",
                " ", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            text = CommaApart.Replace(text, " ");
        }
        var parts = text.Split([' ', '\t', '\r', '\n', ';', ' ', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > MaxCharges) return null;
        var list = new List<double>();
        foreach (var part in parts)
        {
            // a part is one number as shown: "41,5" and "1,234" are read whole, and a part that is no number refuses the box
            if (!Format.TryParseShown(part, culture, out double v)) return null;
            double kg = unit.ToBase(v);
            if (!GoodMass(kg)) return null;
            list.Add(kg);
        }
        return list;
    }

    // ── plans of a load ──────────────────────────────────────────────────────────────────────────────────────

    public static RangePlan? Find(PlanFile f, string id) => f.Plans.FirstOrDefault(p => p.Id == id);

    /// <summary>The plans of a load, oldest first: by its path, or else (none there) by its identity, the load having been
    /// moved.</summary>
    public static IReadOnlyList<RangePlan> For(PlanFile f, LoadLink load)
    {
        var byPath = f.Plans.Where(p => BrassLots.PathComparer.Equals(p.Load.Path, load.Path)).ToList();
        if (byPath.Count > 0) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        return f.Plans.Where(p => LoadLinks.FingerprintOf(p.Load) == fp).ToList();
    }

    /// <summary>The plan an import offers to file under: the load's newest plan with charges; null when none.</summary>
    public static RangePlan? Latest(PlanFile f, LoadLink load) => For(f, load).LastOrDefault(p => p.Charges.Count > 0);

    public static void Delete(PlanFile f, string id) => f.Plans.RemoveAll(p => p.Id == id);

    // ── filing imported strings under a plan ─────────────────────────────────────────────────────────────────

    /// <summary>How strings of <paramref name="shotsPerString"/> shots go under the plan; null when they cannot be filed
    /// without guessing, so nothing is offered.
    /// <list type="bullet">
    /// <item>One string and a plan of one charge: the string goes under it (every shot was that charge).</item>
    /// <item>String by string (string i under charge i, strings past the plan's charges kept as read, whatever their
    /// count) only when every shot of a string is one charge: the plan is fired in sequence (or has one charge) and
    /// every string under a plan charge holds exactly the plan's shots per charge.</item>
    /// <item>Otherwise, when the strings together hold exactly the plan's total shots, they are joined in import order and
    /// filed shot by shot in the plan's firing order (a random plan recorded as several strings, a sequence split 12 + 13).</item>
    /// <item>Any other count (a string one shot short, say) is not filed: which shot was missed cannot be known.</item>
    /// </list></summary>
    public static PlanMatch? Match(RangePlan p, IReadOnlyList<int> shotsPerString)
    {
        int n = p.Charges.Count, k = Math.Clamp(p.Shots, 1, MaxShots);
        if (n == 0 || shotsPerString.Count == 0) return null;
        if (shotsPerString.Count == 1 && n == 1) return new(PlanMatchKind.ByString, [0]);
        bool oneChargeEach = p.Order == RangePlan.InSequence || n == 1;
        if (shotsPerString.Count > 1 && oneChargeEach && shotsPerString.Take(n).All(c => c == k))
            return new(PlanMatchKind.ByString, Enumerable.Range(0, shotsPerString.Count).Select(i => i < n ? i : -1).ToList());
        if (shotsPerString.Sum(c => (long)c) == TotalShots(p))
            return new(PlanMatchKind.ByShot, Order(p).Select(s => s.Charge).ToList());
        return null;
    }

    /// <summary>Imported &lt;charge&gt; elements filed under the plan: new copies, the given ones untouched. By string, a
    /// string under a plan charge takes that charge's mass. By shot, the strings' shots are joined in import order and
    /// become one charge per plan charge, in the plan's order, each with its shots in the order they were fired, the plan
    /// charge's mass and <paramref name="names"/>' name; the first string's other attributes are kept. Masses and names
    /// are set with GMP's <see cref="MeasurementEdit"/>.</summary>
    public static IReadOnlyList<XElement> FileUnder(IReadOnlyList<XElement> charges, RangePlan p, PlanMatch m, IReadOnlyList<string> names)
    {
        static bool IsShot(XElement e) => e.Name.LocalName == "shot";
        XElement tab;
        if (m.Kind == PlanMatchKind.ByShot)
        {
            var shots = charges.SelectMany(c => c.Elements().Where(IsShot)).ToList();
            var made = new List<XElement>();
            for (int j = 0; j < p.Charges.Count; j++)
            {
                var copy = new XElement(charges[0]);
                copy.Elements().Where(IsShot).Remove();
                for (int s = 0; s < shots.Count && s < m.ChargeOf.Count; s++)
                    if (m.ChargeOf[s] == j) copy.Add(new XElement(shots[s]));
                made.Add(copy);
            }
            tab = MeasurementEdit.AppendCharges(MeasurementEdit.NewTab(), made);
            for (int j = 0; j < p.Charges.Count; j++)
            {
                tab = MeasurementEdit.SetChargeMass(tab, j, p.Charges[j].MassKg);
                if (j < names.Count) tab = MeasurementEdit.SetChargeName(tab, j, names[j]);
            }
        }
        else
        {
            tab = MeasurementEdit.AppendCharges(MeasurementEdit.NewTab(), charges);
            for (int i = 0; i < charges.Count && i < m.ChargeOf.Count; i++)
                if (m.ChargeOf[i] is >= 0 and var c && c < p.Charges.Count) tab = MeasurementEdit.SetChargeMass(tab, i, p.Charges[c].MassKg);
        }
        return tab.Elements().Where(e => e.Name.LocalName == "charge").Select(e => new XElement(e)).ToList();
    }
}
