using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>Stock.json. The user's components on hand (powder, primers, bullets) with what a pack cost, the
/// price of each brass lot (the lots themselves and their cases left are in brass-lots.json, <see cref="BrassLots"/>),
/// which components a load uses, and a dated log of what "Use stock" took off. A load names its components here,
/// never in its own file (<see cref="LoadLink"/>).</summary>
public sealed class StockFile : SideDoc
{
    public List<StockItem> Items { get; set; } = [];
    public List<StockBrass> Brass { get; set; } = [];
    public List<StockLoad> Loads { get; set; } = [];
    public List<StockUse> Log { get; set; } = [];
}

/// <summary>A component on hand: a powder, a kind of primer or a bullet.</summary>
public sealed class StockItem : SideRecord
{
    public const string Powder = "powder", Primer = "primer", Bullet = "bullet";
    public static readonly IReadOnlyList<string> Kinds = [Powder, Primer, Bullet];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Powder;
    public string Name { get; set; } = "";
    /// <summary>How much is on hand: a powder's mass in kilograms (GMP's base unit of mass), else a count.</summary>
    public double OnHand { get; set; }
    /// <summary>What a pack cost, in the user's own currency (null: not typed).</summary>
    public decimal? PackPrice { get; set; }
    /// <summary>What a pack holds: a powder's mass in kilograms, else a count (null: not typed).</summary>
    public double? PackSize { get; set; }
    /// <summary>The low-stock mark, in the same terms as <see cref="OnHand"/>; null (the default) is off.</summary>
    public double? Low { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>What each pack bought cost, with its date and shop note (null: none logged; <see cref="Cost"/>).</summary>
    public List<StockBuy>? Buys { get; set; }
}

/// <summary>What a brass lot cost and how many firings the user expects from it.</summary>
public sealed class StockBrass : SideRecord
{
    /// <summary>The lot's id in brass-lots.json.</summary>
    public string Lot { get; set; } = "";
    public decimal? PackPrice { get; set; }
    /// <summary>How many cases the price bought.</summary>
    public int? PackSize { get; set; }
    /// <summary>How many times the user expects to fire each case (typed; the lot's log says how many times it has been).</summary>
    public int? Firings { get; set; }
    /// <summary>The low-stock mark in cases left; null (the default) is off.</summary>
    public int? Low { get; set; }
    /// <summary>The day the lot was bought ("yyyy-MM-dd"; null: not typed).</summary>
    public string? Bought { get; set; }
    /// <summary>The shop note (null: none).</summary>
    public string? Shop { get; set; }
    /// <summary>What the price is spread over: <see cref="Cost.Fired"/> (the lot's firings so far, from its log) or
    /// <see cref="Cost.Expected"/> (<see cref="Firings"/>); null: expected when typed, else fired.</summary>
    public string? Spread { get; set; }
}

/// <summary>The components a load uses (ids of <see cref="StockItem"/>s; empty: none picked). Its brass is the lot the
/// Brass sheet links it to.</summary>
public sealed class StockLoad : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public string Powder { get; set; } = "";
    public string Primer { get; set; } = "";
    public string Bullet { get; set; } = "";
}

/// <summary>One "Use stock": the date, how many rounds, for which load, and what was taken off.</summary>
public sealed class StockUse : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>"yyyy-MM-dd", as GMP stores a date.</summary>
    public string Date { get; set; } = "";
    public int Rounds { get; set; }
    /// <summary>The load's file name (without its folder) when it was used.</summary>
    public string Load { get; set; } = "";
    public List<StockTaken> Taken { get; set; } = [];
}

/// <summary>What one use took off one component (a powder's mass in kilograms, else a count).</summary>
public sealed class StockTaken : SideRecord
{
    public string Item { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public double Amount { get; set; }
}

/// <summary>A part of a round's cost.</summary>
public enum StockPart { Powder, Primer, Bullet, Brass }

/// <summary>Why a part has no cost.</summary>
public enum CostMissing { None, NotPicked, NoPrice, NoCharge, NoFirings,
    /// <summary>Spread over the lot's firings so far, and its log has none yet.</summary>
    NoFiringsYet }

/// <summary>One part of a round's cost: exact (not rounded), or why there is none.</summary>
public sealed record PartCost(StockPart Part, decimal? PerRound, CostMissing Missing)
{
    public bool Known => PerRound != null;
}

/// <summary>A round's cost: each part, and the exact sum of the parts that have one.</summary>
public sealed record RoundCost(IReadOnlyList<PartCost> Parts)
{
    public decimal Total => Parts.Sum(p => p.PerRound ?? 0m);
    public bool Complete => Parts.All(p => p.Known);
    public bool Any => Parts.Any(p => p.Known);
    public PartCost this[StockPart part] => Parts.First(p => p.Part == part);
}

/// <summary>How many rounds each component is enough for (null: not counted, as nothing is picked or no charge is
/// known), the smallest of them, and every component that runs out first at that number.</summary>
public sealed record RoundsLeft(IReadOnlyDictionary<StockPart, long?> Each)
{
    /// <summary>The powder is picked but not counted because the load has no charge (said apart from "nothing picked").</summary>
    public bool PowderNoCharge { get; init; }

    public long? Rounds
    {
        get
        {
            var known = Each.Values.Where(v => v != null).Select(v => v!.Value).ToList();
            return known.Count > 0 ? known.Min() : null;
        }
    }
    public IReadOnlyList<StockPart> First => Rounds is { } r ? Each.Where(kv => kv.Value == r).Select(kv => kv.Key).ToList() : [];
    public IReadOnlyList<StockPart> NotCounted => Each.Where(kv => kv.Value == null).Select(kv => kv.Key).ToList();
    /// <summary>The parts not counted because nothing is picked (the powder left out when it is picked and the load has no charge).</summary>
    public IReadOnlyList<StockPart> NotPicked => NotCounted.Where(p => !(p == StockPart.Powder && PowderNoCharge)).ToList();
}

/// <summary>What "Use stock" did: the parts that did not have enough (taken down to nothing, never below), the parts taken
/// off, and whether the powder was picked but left as it was because the load has no charge.</summary>
public sealed record UseResult(IReadOnlyList<StockPart> Short, IReadOnlyList<StockPart> Taken, bool PowderNoCharge = false);

public static class Stock
{
    public const string Name = "stock";
    public const int Schema = 1;
    /// <summary>The largest count kept (primers, bullets, rounds).</summary>
    public const int MaxCount = 10_000_000;
    /// <summary>The largest powder mass kept, in kilograms.</summary>
    public const double MaxKg = 10_000;
    /// <summary>The largest expected number of firings kept.</summary>
    public const int MaxFirings = 1000;
    /// <summary>The smallest powder pack size or (set) low mark kept, in kilograms: one grain (GMP's unit). A mass this small
    /// is no pack, and a pack far smaller would divide a price by a mass a decimal cannot hold.</summary>
    public static readonly double MinPowderKg = UnitCatalog.Grain.ToBase(1);
    /// <summary>The largest charge a cost is worked out for, in kilograms (anything more is not a charge).</summary>
    const double MaxChargeKg = 1;
    /// <summary>The newest log entries kept.</summary>
    public const int MaxLog = 2000;

    public static readonly SideKind<StockFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<StockFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool IsPowder(StockItem item) => item.Kind == StockItem.Powder;

    /// <summary>After every read: no nulls, every record an id (unique), amounts finite and in range, a price never below
    /// nothing, a pack that holds something or none.</summary>
    public static void Tidy(StockFile f)
    {
        f.Items = (f.Items ?? []).Where(i => i != null).ToList();
        f.Brass = (f.Brass ?? []).Where(b => b != null).ToList();
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        f.Log = (f.Log ?? []).Where(u => u != null).ToList();
        var ids = new HashSet<string>();
        foreach (var item in f.Items)
        {
            item.Kind ??= StockItem.Powder; item.Name ??= ""; item.Notes ??= "";
            if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)) { item.Id = NewId(); ids.Add(item.Id); }
            bool powder = IsPowder(item);
            item.OnHand = Amount(item.OnHand, powder) ?? 0;
            item.PackSize = item.PackSize is { } s && Amount(s, powder) is { } size && size > 0 && (!powder || PowderMassOk(size)) ? size : null;
            item.Low = item.Low is { } l && Amount(l, powder) is { } low ? powder && low > 0 && !PowderMassOk(low) ? 0 : low : null;
            item.PackPrice = Price(item.PackPrice);
        }
        foreach (var b in f.Brass)
        {
            b.Lot ??= "";
            b.PackPrice = Price(b.PackPrice);
            b.PackSize = b.PackSize is { } s && s > 0 ? Math.Min(s, BrassLots.MaxCount) : null;
            b.Firings = b.Firings is { } n && n > 0 ? Math.Min(n, MaxFirings) : null;
            b.Low = b.Low is { } l && l >= 0 ? Math.Min(l, BrassLots.MaxCount) : null;
        }
        f.Brass = f.Brass.Where(b => b.Lot.Length > 0).GroupBy(b => b.Lot, StringComparer.Ordinal).Select(g => g.Last()).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            // a component that is gone is no longer picked
            l.Powder = ids.Contains(l.Powder ?? "") ? l.Powder! : "";
            l.Primer = ids.Contains(l.Primer ?? "") ? l.Primer! : "";
            l.Bullet = ids.Contains(l.Bullet ?? "") ? l.Bullet! : "";
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
        var useIds = new HashSet<string>();
        foreach (var u in f.Log)
        {
            u.Date ??= ""; u.Load ??= "";
            if (string.IsNullOrWhiteSpace(u.Id) || !useIds.Add(u.Id)) { u.Id = NewId(); useIds.Add(u.Id); }
            u.Rounds = Math.Clamp(u.Rounds, 0, MaxCount);
            u.Taken = (u.Taken ?? []).Where(t => t != null).ToList();
            foreach (var t in u.Taken)
            {
                t.Item ??= ""; t.Kind ??= ""; t.Name ??= "";
                t.Amount = Amount(t.Amount, t.Kind == StockItem.Powder) ?? 0;
            }
        }
        if (f.Log.Count > MaxLog) f.Log = f.Log.Skip(f.Log.Count - MaxLog).ToList();
        Cost.Tidy(f);
    }

    /// <summary>An amount held in range: a powder's mass finite, never below nothing, at most <see cref="MaxKg"/>; a count
    /// whole, at most <see cref="MaxCount"/>. Null when it is not a number.</summary>
    static double? Amount(double v, bool powder)
    {
        if (!double.IsFinite(v)) return null;
        return powder ? Math.Clamp(v, 0, MaxKg) : Math.Clamp(Math.Round(v), 0, MaxCount);
    }

    /// <summary>A powder mass a pack size or a low mark may be: one grain or more (a hair under, from a unit's
    /// conversion, still counts).</summary>
    public static bool PowderMassOk(double kg) => double.IsFinite(kg) && kg >= MinPowderKg * (1 - 1e-9);

    static decimal? Price(decimal? p) => p is { } v ? Math.Clamp(v, 0m, Money.Max) : null;

    /// <summary>A file that does not read as a whole: keeps every record that reads on its own.</summary>
    static StockFile? Salvage(JsonElement root)
    {
        var f = new StockFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        Each(root, "items", f.Items);
        Each(root, "brass", f.Brass);
        Each(root, "loads", f.Loads);
        Each(root, "log", f.Log);
        return f.Items.Count + f.Brass.Count + f.Loads.Count + f.Log.Count > 0 ? f : null;
    }

    static void Each<T>(JsonElement root, string name, List<T> into) where T : class
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var item in arr.EnumerateArray())
        {
            try { if (item.Deserialize<T>(SideStore.Json) is { } one) into.Add(one); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    public static StockItem? Find(StockFile f, string id) => id.Length == 0 ? null : f.Items.FirstOrDefault(i => i.Id == id);

    public static IReadOnlyList<StockItem> OfKind(StockFile f, string kind) => f.Items.Where(i => i.Kind == kind).ToList();

    public static StockBrass? BrassOf(StockFile f, string lotId) => f.Brass.FirstOrDefault(b => b.Lot == lotId);

    /// <summary>The components a load uses: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static StockLoad? LoadOf(StockFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>True when the mark is set and what is on hand is at it or under it.</summary>
    public static bool IsLow(StockItem item) => item.Low is { } low && item.OnHand <= low;
    public static bool IsLow(StockBrass? price, int casesLeft) => price?.Low is { } low && casesLeft <= low;

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>Picks a component for a load (an empty id: none). The load is found by path or identity. Found by its
    /// identity at another path: when a load is still at that path (the open load is a copy of it), the copy gets a
    /// record of its own that starts with the same picks, and the original keeps its own; when nothing is there any more
    /// (the load was moved), the record is pointed at where it is now. A link's unknown fields are kept.</summary>
    public static void Pick(StockFile f, LoadLink load, StockPart part, string itemId) => Pick(f, load, part, itemId, File.Exists);

    internal static void Pick(StockFile f, LoadLink load, StockPart part, string itemId, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new StockLoad { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new StockLoad { Load = LoadLinks.Relinked(load, load.Path, id), Powder = l.Powder, Primer = l.Primer, Bullet = l.Bullet };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        switch (part)
        {
            case StockPart.Powder: l.Powder = itemId; break;
            case StockPart.Primer: l.Primer = itemId; break;
            case StockPart.Bullet: l.Bullet = itemId; break;
        }
    }

    /// <summary>The price record of a lot, made when there is none.</summary>
    public static StockBrass BrassFor(StockFile f, string lotId)
    {
        var b = BrassOf(f, lotId);
        if (b == null) f.Brass.Add(b = new StockBrass { Lot = lotId });
        return b;
    }

    public static void Delete(StockFile f, string itemId) => f.Items.RemoveAll(i => i.Id == itemId);

    // ── cost ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A mass in kilograms as a decimal; null when it is not one a cost is worked out for.</summary>
    static decimal? Kg(double kg, double max) => double.IsFinite(kg) && kg > 0 && kg <= max && (decimal)kg is var d && d > 0 ? d : null;

    /// <summary>A price over an amount (a pack's mass or count, as shown); null when the amount is not above nothing as a
    /// decimal or the quotient is past what a decimal holds. A tiny or huge figure never throws.</summary>
    public static decimal? Over(decimal price, double amount)
    {
        if (!double.IsFinite(amount) || amount <= 0 || amount > 1e20) return null;
        decimal a = (decimal)amount;
        if (a <= 0) return null;
        try { return price / a; }
        catch (OverflowException) { return null; }
    }

    /// <summary>A hundred times an amount of money; null when a decimal cannot hold it.</summary>
    public static decimal? Hundred(decimal value) => Math.Abs(value) <= decimal.MaxValue / 100 ? value * 100 : null;

    /// <summary>The powder in one round: the charge's share of the pack's mass times the pack's price. Both masses are in
    /// kilograms (GMP's base unit; the charge was typed in grains or grams and converted by GMP's unit code), so the share
    /// is the same whatever units the user shows.</summary>
    public static PartCost PowderCost(StockItem? powder, double chargeKg)
    {
        if (powder == null) return new(StockPart.Powder, null, CostMissing.NotPicked);
        if (Kg(chargeKg, MaxChargeKg) is not { } charge) return new(StockPart.Powder, null, CostMissing.NoCharge);
        if (powder.PackPrice is not { } price || powder.PackSize is not { } size || !PowderMassOk(size) || Kg(size, MaxKg) is not { } pack)
            return new(StockPart.Powder, null, CostMissing.NoPrice);
        try { return new(StockPart.Powder, price * charge / pack, CostMissing.None); }
        catch (OverflowException) { return new(StockPart.Powder, null, CostMissing.NoPrice); }
    }

    /// <summary>One primer or one bullet: the pack's price over its count.</summary>
    public static PartCost PieceCost(StockPart part, StockItem? item)
    {
        if (item == null) return new(part, null, CostMissing.NotPicked);
        if (item.PackPrice is not { } price || item.PackSize is not { } size || size < 1) return new(part, null, CostMissing.NoPrice);
        return Over(price, size) is { } per ? new(part, per, CostMissing.None) : new(part, null, CostMissing.NoPrice);
    }

    /// <summary>One case's share: the lot's price over its count, over the firings the user expects from each case.</summary>
    public static PartCost BrassCost(bool lotPicked, StockBrass? price)
    {
        if (!lotPicked) return new(StockPart.Brass, null, CostMissing.NotPicked);
        if (price?.PackPrice is not { } p || price.PackSize is not { } size || size < 1) return new(StockPart.Brass, null, CostMissing.NoPrice);
        if (price.Firings is not { } firings || firings < 1) return new(StockPart.Brass, null, CostMissing.NoFirings);
        return new(StockPart.Brass, p / size / firings, CostMissing.None);
    }

    /// <summary>A round of a load: powder, primer, bullet and brass, each as its own part.</summary>
    public static RoundCost CostOf(StockFile f, StockLoad? load, double chargeKg, BrassLot? lot)
    {
        var powder = load != null ? Find(f, load.Powder) : null;
        var primer = load != null ? Find(f, load.Primer) : null;
        var bullet = load != null ? Find(f, load.Bullet) : null;
        // The brass part spreads the lot's price over its firings so far or the firings expected (Cost.Brass)
        return new([PowderCost(powder, chargeKg), PieceCost(StockPart.Primer, primer), PieceCost(StockPart.Bullet, bullet),
            Cost.Brass(lot, lot != null ? BrassOf(f, lot.Id) : null)]);
    }

    // ── rounds you can load ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>How many whole charges the powder on hand holds. A hair under a whole number from the conversion
    /// (7000 grains in a pound, as 0.45359237 kg) is still that number.</summary>
    public static long? ChargesIn(double onHandKg, double chargeKg)
    {
        // no charge where a cost has none (as Use stock and the cost read it)
        if (Kg(chargeKg, MaxChargeKg) == null || !double.IsFinite(onHandKg)) return null;
        double n = Math.Max(0, onHandKg) / chargeKg;
        // a charge next to nothing makes a number past any count: held at the most rounds kept
        return (long)Math.Min(Math.Floor(n + 1e-9 * Math.Max(1, n)), MaxCount);
    }

    /// <summary>The rounds the components on hand make: the smallest of what each is enough for. A component not picked
    /// is not counted (and said); the brass counts its cases left, which are loaded again and again.</summary>
    public static RoundsLeft RoundsOf(StockFile f, StockLoad? load, double chargeKg, BrassLot? lot)
    {
        var powder = load != null ? Find(f, load.Powder) : null;
        var primer = load != null ? Find(f, load.Primer) : null;
        var bullet = load != null ? Find(f, load.Bullet) : null;
        long? charges = powder != null ? ChargesIn(powder.OnHand, chargeKg) : null;
        return new(new Dictionary<StockPart, long?>
        {
            [StockPart.Powder] = charges,
            [StockPart.Primer] = primer != null ? (long)primer.OnHand : null,
            [StockPart.Bullet] = bullet != null ? (long)bullet.OnHand : null,
            [StockPart.Brass] = lot != null ? BrassLots.CasesLeft(lot) : null,
        }) { PowderNoCharge = powder != null && charges == null };
    }

    // ── use stock ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Takes off what <paramref name="rounds"/> rounds of a load used: the charge times the rounds of its
    /// powder, a primer and a bullet a round, and logs it with its date. Never below nothing: a part that did not have
    /// enough is taken down to nothing and said. The brass is not taken off (cases come back; a lost case is logged on
    /// the Brass sheet). Called inside one <see cref="SideBook{T}.Change(Action{T})"/>, so it is one undo step.</summary>
    public static UseResult Use(StockFile f, StockLoad load, double chargeKg, int rounds, string date, string loadName)
    {
        var shortOf = new List<StockPart>();
        var taken = new List<StockPart>();
        var use = new StockUse { Id = NewId(), Date = date, Rounds = Math.Clamp(rounds, 0, MaxCount), Load = loadName };
        void Take(StockPart part, StockItem? item, double amount)
        {
            if (item == null || !double.IsFinite(amount) || amount <= 0) return;
            double took = Math.Min(item.OnHand, amount);
            if (amount - item.OnHand > (IsPowder(item) ? 1e-12 : 0)) shortOf.Add(part);
            item.OnHand = Math.Max(0, item.OnHand - took);
            if (IsPowder(item) && item.OnHand < 1e-12) item.OnHand = 0;
            use.Taken.Add(new StockTaken { Item = item.Id, Kind = item.Kind, Name = item.Name, Amount = took });
            taken.Add(part);
        }
        var powder = Find(f, load.Powder);
        bool noCharge = powder != null && Kg(chargeKg, MaxChargeKg) == null;
        if (!noCharge) Take(StockPart.Powder, powder, chargeKg * use.Rounds);
        Take(StockPart.Primer, Find(f, load.Primer), use.Rounds);
        Take(StockPart.Bullet, Find(f, load.Bullet), use.Rounds);
        if (use.Taken.Count > 0) f.Log.Add(use);
        return new(shortOf, taken, noCharge);
    }

    /// <summary>The log, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<StockUse> LogNewestFirst(StockFile f) =>
        f.Log.Select((u, i) => (u, i)).OrderByDescending(x => EntryDates.Parse(x.u.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.u).ToList();
}
