using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>The cost of a number of rounds of one load: the cost of a round and how many. The total is exact (not
/// rounded) and counts only the parts that have a price (<see cref="RoundCost.Complete"/> says whether that is all of them).</summary>
public sealed record RoundsCost(RoundCost Per, long Rounds)
{
    /// <summary>The exact cost of the rounds; null when no part has a price or a decimal cannot hold it.</summary>
    public decimal? Total => Per.Any ? Cost.Times(Per.Total, Rounds) : null;
    public bool Complete => Per.Complete;
}

/// <summary>One step of a ladder: its charge (kg, as GMP's ladder gives it), the cost of a round at that charge and the
/// rounds fired with it.</summary>
public sealed record LadderStepCost(double ChargeKg, RoundCost Per, int Rounds)
{
    public decimal? Total => Per.Any ? Cost.Times(Per.Total, Rounds) : null;
}

/// <summary>A ladder's cost: each step and the sum.</summary>
public sealed record LadderCost(IReadOnlyList<LadderStepCost> Steps)
{
    public long Rounds => Steps.Sum(s => (long)s.Rounds);
    public bool Any => Steps.Any(s => s.Per.Any);
    public bool Complete => Steps.Count > 0 && Steps.All(s => s.Per.Complete);
    /// <summary>The exact sum of the steps that have a price; null when none has or a decimal cannot hold it.</summary>
    public decimal? Total => Cost.Sum(Steps.Select(s => s.Total));
}

/// <summary>The components a "what if" puts in place of the load's own: an item id or a lot id; null keeps the load's
/// own, "" is none.</summary>
public sealed record WhatIfPicks(string? Powder = null, string? Primer = null, string? Bullet = null, string? Lot = null);

/// <summary>Shots fired with one load on one day: the seam other rounds (workup, match log, season) hand to
/// <see cref="Cost.OfShots"/>. The charge is in kilograms, as GMP's reader gives the load's charge.</summary>
public sealed record ShotsFired(string Date, LoadLink Load, double ChargeKg, int Rounds);

/// <summary>What a list of shots cost: each entry (in the order given, those inside the dates) and the sum.</summary>
public sealed record ShotsCost(IReadOnlyList<(ShotsFired Shots, RoundsCost Cost)> Each)
{
    public long Rounds => Each.Sum(e => e.Shots.Rounds is > 0 and var n ? (long)n : 0);
    public bool Any => Each.Any(e => e.Cost.Per.Any);
    public bool Complete => Each.Count > 0 && Each.All(e => e.Cost.Complete);
    public decimal? Total => Cost.Sum(Each.Select(e => e.Cost.Total));
}

/// <summary>One "Use stock" entry priced: what its taken parts cost at the price paid by its day, and the names of the
/// parts that could not be priced (the component is gone or has no price).</summary>
public sealed record SpentUse(StockUse Use, decimal Priced, IReadOnlyList<string> Unpriced);

/// <summary>What the "Use stock" entries between two days cost.</summary>
public sealed record SpentCost(IReadOnlyList<SpentUse> Uses)
{
    public long Rounds => Uses.Sum(u => (long)u.Use.Rounds);
    public decimal Total => Uses.Aggregate(0m, (sum, u) => Cost.Sum([sum, u.Priced]) ?? sum);
    public IReadOnlyList<string> Unpriced => Uses.SelectMany(u => u.Unpriced).Distinct(StringComparer.CurrentCulture).ToList();
    public bool Complete => Uses.All(u => u.Unpriced.Count == 0);
}

/// <summary>What the buys of a component add up to: the money paid and the amount bought (a powder's mass in kilograms,
/// else a count), over the buys that have both.</summary>
public sealed record BuysPaid(decimal Paid, double Amount, int Count);

/// <summary>Cost. Extends the stock (<see cref="Stock"/>): the price paid for each pack with its date and
/// shop note (each component's buys; the newest buy is the pack price the cost of a round uses), a brass lot's date and
/// shop note and its price spread over the lot's firings so far (the log) or the firings expected, the cost of any
/// number of rounds of a load, of a ladder (its charges are GMP's ladder steps) and of the "Use stock" entries between two
/// days, and "what if" with another component. Money is <see cref="decimal"/> from end to end, never a floating-point
/// number; amounts of powder come in as GMP's kilograms and are turned into a decimal once. Rounding is only for showing
/// (<see cref="Money"/>). Nothing here looks a price up anywhere: every price is one the user typed. No Avalonia types.</summary>
public static class Cost
{
    /// <summary>A lot's price spread over its firings so far, from its log.</summary>
    public const string Fired = "fired";
    /// <summary>A lot's price spread over the firings the user expects (the box).</summary>
    public const string Expected = "expected";
    /// <summary>The most buys kept for a component (the newest).</summary>
    public const int MaxBuys = 500;
    /// <summary>The longest shop note kept.</summary>
    public const int MaxShop = 500;
    /// <summary>The most steps a ladder is costed for (GMP's ladder has far fewer).</summary>
    public const int MaxSteps = 200;
    /// <summary>The most rounds per ladder step.</summary>
    public const int MaxPerStep = 1000;

    // ── the file ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>After every read (from <see cref="Stock.Tidy"/>): buys without nulls, an id each (unique), a price 0 to
    /// <see cref="Money.Max"/>, a pack size as a pack size is kept, the newest <see cref="MaxBuys"/>; no buys is none, so
    /// a file from an earlier version writes as it was. A lot's blank date and note are none; an unknown spread is
    /// none.</summary>
    public static void Tidy(StockFile f)
    {
        foreach (var item in f.Items)
        {
            if (item.Buys == null) continue;
            bool powder = Stock.IsPowder(item);
            var ids = new HashSet<string>();
            var list = item.Buys.Where(b => b != null).ToList();
            foreach (var b in list)
            {
                b.Date ??= ""; b.Shop ??= "";
                if (b.Shop.Length > MaxShop) b.Shop = b.Shop[..MaxShop];
                if (string.IsNullOrWhiteSpace(b.Id) || !ids.Add(b.Id)) { b.Id = Stock.NewId(); ids.Add(b.Id); }
                b.Price = b.Price is { } p ? Math.Clamp(p, 0m, Money.Max) : null;
                b.Size = b.Size is { } s ? Size(s, powder) : null;
                b.Added = b.Added is { } a && double.IsFinite(a) && a > 0 ? Math.Min(a, powder ? Stock.MaxKg : Stock.MaxCount) : null;
            }
            if (list.Count > MaxBuys) list = list.Skip(list.Count - MaxBuys).ToList();
            item.Buys = list.Count > 0 ? list : null;
        }
        foreach (var b in f.Brass)
        {
            if (string.IsNullOrWhiteSpace(b.Bought)) b.Bought = null;
            if (string.IsNullOrWhiteSpace(b.Shop)) b.Shop = null;
            else if (b.Shop.Length > MaxShop) b.Shop = b.Shop[..MaxShop];
            if (b.Spread is not (Fired or Expected)) b.Spread = null;
        }
    }

    /// <summary>A pack size as one is kept: a powder's mass one grain to <see cref="Stock.MaxKg"/>; a count whole, 1 to
    /// <see cref="Stock.MaxCount"/>. Null when it is not one.</summary>
    public static double? Size(double v, bool powder)
    {
        if (!double.IsFinite(v) || v <= 0) return null;
        if (powder) return Stock.PowderMassOk(v) ? Math.Min(v, Stock.MaxKg) : null;
        double n = Math.Round(v);
        return n >= 1 ? Math.Min(n, Stock.MaxCount) : null;
    }

    // ── money sums that never throw ───────────────────────────────────────────────────────────────────────────

    /// <summary>An amount of money times a count; null when a decimal cannot hold it.</summary>
    public static decimal? Times(decimal value, long n)
    {
        try { return value * n; }
        catch (OverflowException) { return null; }
    }

    /// <summary>The sum of the amounts that are there; null when none is or a decimal cannot hold the sum.</summary>
    public static decimal? Sum(IEnumerable<decimal?> values)
    {
        decimal sum = 0m;
        bool any = false;
        try
        {
            foreach (var v in values)
                if (v is { } d) { sum += d; any = true; }
        }
        catch (OverflowException) { return null; }
        return any ? sum : null;
    }

    /// <summary>A price times an amount over a pack size (both amounts in the same terms: kilograms or a count), worked in
    /// decimal; null when either amount is not a number a decimal holds or the result is past one.</summary>
    public static decimal? Share(decimal price, double amount, double pack)
    {
        if (!double.IsFinite(amount) || amount < 0 || amount > 1e15 || !double.IsFinite(pack) || pack <= 0 || pack > 1e15) return null;
        decimal a = (decimal)amount, p = (decimal)pack;
        if (p <= 0) return null;
        try { return price * a / p; }
        catch (OverflowException) { return null; }
    }

    // ── brass ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What a lot's price is spread over: the choice made, else the firings expected when typed, else the
    /// firings so far.</summary>
    public static string SpreadOf(StockBrass? price) =>
        price?.Spread is Fired or Expected ? price.Spread : price?.Firings is > 0 ? Expected : Fired;

    /// <summary>One case's share of a round: the lot's price over its cases, over its firings so far (the log: each
    /// "fired" entry is one firing of the lot) or the firings the user expects. With the firings so far and none logged
    /// yet, <see cref="CostMissing.NoFiringsYet"/>; with no choice made, no firings typed and none logged,
    /// <see cref="CostMissing.NoFirings"/> (the word).</summary>
    public static PartCost Brass(BrassLot? lot, StockBrass? price)
    {
        if (lot == null) return new(StockPart.Brass, null, CostMissing.NotPicked);
        if (price?.PackPrice is not { } p || price.PackSize is not { } size || size < 1) return new(StockPart.Brass, null, CostMissing.NoPrice);
        if (SpreadOf(price) == Expected)
            return price.Firings is { } expected and >= 1 ? new(StockPart.Brass, p / size / expected, CostMissing.None) : new(StockPart.Brass, null, CostMissing.NoFirings);
        int fired = BrassLots.Firings(lot);
        if (fired >= 1) return new(StockPart.Brass, p / size / fired, CostMissing.None);
        return new(StockPart.Brass, null, price.Spread == Fired ? CostMissing.NoFiringsYet : CostMissing.NoFirings);
    }

    // ── buys ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The buys oldest first: by date, then as entered; a date that does not read counts as the oldest.</summary>
    public static IReadOnlyList<StockBuy> Oldest(StockItem item) =>
        (item.Buys ?? []).Select((b, i) => (b, i)).OrderBy(x => EntryDates.Parse(x.b.Date) ?? DateTime.MinValue).ThenBy(x => x.i).Select(x => x.b).ToList();

    public static IReadOnlyList<StockBuy> NewestFirst(StockItem item) => Oldest(item).Reverse().ToList();

    /// <summary>The newest buy with a price and a pack size: the one the pack price follows. Null when there is none.</summary>
    public static StockBuy? Newest(StockItem item) => Oldest(item).LastOrDefault(b => b.Price != null && b.Size != null);

    /// <summary>Logs a buy for a component. When it is the newest buy with a price and a pack size, the component's pack
    /// price and size become its own (so the cost of a round uses what was paid last). With <paramref name="addToStock"/>
    /// the pack is added to what is on hand (never past the most kept) and the buy remembers what it added. Called inside
    /// one <see cref="SideBook{T}.Change(Action{T})"/>, so it is one undo step. False when the component is gone.</summary>
    public static bool AddBuy(StockFile f, string itemId, StockBuy buy, bool addToStock)
    {
        if (Stock.Find(f, itemId) is not { } item) return false;
        bool powder = Stock.IsPowder(item);
        if (string.IsNullOrWhiteSpace(buy.Id)) buy.Id = Stock.NewId();
        buy.Size = buy.Size is { } s ? Size(s, powder) : null;
        buy.Added = null;
        if (addToStock && buy.Size is { } size)
        {
            double max = powder ? Stock.MaxKg : Stock.MaxCount;
            double before = item.OnHand;
            item.OnHand = Math.Min(max, item.OnHand + size);
            if (item.OnHand > before) buy.Added = item.OnHand - before;
        }
        (item.Buys ??= []).Add(buy);
        if (item.Buys.Count > MaxBuys) item.Buys.RemoveAt(0);
        FollowNewest(item);
        return true;
    }

    /// <summary>Deletes a buy. What it added to the amount on hand is taken off again (never below nothing); the pack price
    /// follows the newest buy left (none left: the pack price stays). True when the buy had added to stock.</summary>
    public static bool DeleteBuy(StockFile f, string itemId, string buyId)
    {
        if (Stock.Find(f, itemId) is not { Buys: { } buys } item) return false;
        var buy = buys.FirstOrDefault(b => b.Id == buyId);
        if (buy == null) return false;
        bool wasNewest = ReferenceEquals(Newest(item), buy);
        buys.Remove(buy);
        bool tookBack = buy.Added is > 0;
        if (tookBack) item.OnHand = Math.Max(0, item.OnHand - buy.Added!.Value);
        if (buys.Count == 0) item.Buys = null;
        if (wasNewest) FollowNewest(item);
        return tookBack;
    }

    static void FollowNewest(StockItem item)
    {
        if (Newest(item) is { Price: { } p, Size: { } s }) (item.PackPrice, item.PackSize) = (p, s);
    }

    /// <summary>What the buys with a price and a size add up to; null when there are none.</summary>
    public static BuysPaid? Paid(StockItem item)
    {
        var priced = (item.Buys ?? []).Where(b => b.Price != null && b.Size is > 0).ToList();
        if (priced.Count == 0) return null;
        return Sum(priced.Select(b => b.Price)) is { } paid ? new(paid, priced.Sum(b => b.Size!.Value), priced.Count) : null;
    }

    /// <summary>The pack price and size a component had on a day: its newest buy with both dated on or before it, else
    /// the pack price as it is now.</summary>
    public static (decimal? Price, double? Size) PriceOn(StockItem item, DateTime day)
    {
        var buy = Oldest(item).LastOrDefault(b => b.Price != null && b.Size != null && EntryDates.Parse(b.Date) is { } d && d <= day);
        return buy != null ? (buy.Price, buy.Size) : (item.PackPrice, item.PackSize);
    }

    // ── costs ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A round of a load: the cost, part by part (<see cref="Stock.CostOf"/>), with the brass spread as
    /// <see cref="Brass"/> says.</summary>
    public static RoundCost Round(StockFile f, StockLoad? load, double chargeKg, BrassLot? lot) => Stock.CostOf(f, load, chargeKg, lot);

    /// <summary>N rounds of a load at its own charge (the seam a workup or a match uses).</summary>
    public static RoundsCost OfRounds(StockFile f, StockLoad? load, double chargeKg, BrassLot? lot, long rounds) =>
        new(Round(f, load, chargeKg, lot), Math.Clamp(rounds, 0, Stock.MaxCount));

    /// <summary>A ladder: each charge (kg; GMP's ladder steps, <see cref="LadderSweep.SavedCharges"/> or the Ladder page's
    /// own) fired <paramref name="roundsPerStep"/> times. The primer, bullet and brass are the same each round; the powder
    /// is costed at each step's charge.</summary>
    public static LadderCost Ladder(StockFile f, StockLoad? load, BrassLot? lot, IReadOnlyList<double> chargesKg, int roundsPerStep)
    {
        int n = Math.Clamp(roundsPerStep, 0, MaxPerStep);
        return new(chargesKg.Take(MaxSteps).Select(c => new LadderStepCost(c, Round(f, load, c, lot), n)).ToList());
    }

    /// <summary>A round of the load with other components in place of its own (the charge stays the load's own: this
    /// prices components and makes no load).</summary>
    public static RoundCost WhatIf(StockFile f, StockLoad? load, double chargeKg, BrassLot? lot, WhatIfPicks picks, BrassFile? brass)
    {
        var other = new StockLoad
        {
            Load = load?.Load ?? new(),
            Powder = picks.Powder ?? load?.Powder ?? "",
            Primer = picks.Primer ?? load?.Primer ?? "",
            Bullet = picks.Bullet ?? load?.Bullet ?? "",
        };
        var otherLot = picks.Lot == null ? lot : picks.Lot.Length == 0 || brass == null ? null : BrassLots.Find(brass, picks.Lot);
        return Round(f, other, chargeKg, otherLot);
    }

    /// <summary>The difference between two costs, what-if less the load's own; null unless both are complete.</summary>
    public static decimal? Difference(RoundCost load, RoundCost whatIf) =>
        load.Complete && whatIf.Complete ? Sum([whatIf.Total, -load.Total]) : null;

    /// <summary>Shots fired with loads on days (the seam the workup, the match log and the season
    /// hand over): each entry's rounds at the cost of a round of its load now, the load's components found in stock.json
    /// and its brass lot through the Brass sheet's link. With dates, only the entries from <paramref name="from"/> to
    /// <paramref name="to"/> (each day included) are counted, and an entry whose date does not read is left out.</summary>
    public static ShotsCost OfShots(StockFile f, BrassFile? brass, IEnumerable<ShotsFired> shots, DateTime? from = null, DateTime? to = null)
    {
        var each = new List<(ShotsFired, RoundsCost)>();
        foreach (var s in shots)
        {
            if (s == null) continue;
            if (from != null || to != null)
            {
                if (EntryDates.Parse(s.Date) is not { } d || from is { } a && d < a.Date || to is { } b && d > b.Date) continue;
            }
            var load = Stock.LoadOf(f, s.Load);
            var lot = brass != null && BrassLots.UseOf(brass, s.Load) is { } use ? BrassLots.Find(brass, use.Lot) : null;
            each.Add((s, OfRounds(f, load, s.ChargeKg, lot, Math.Max(0, s.Rounds))));
        }
        return new(each);
    }

    /// <summary>The "Use stock" entries from one day to another (each included) priced: each part taken at the price paid
    /// by that day (<see cref="PriceOn"/>). Brass is not in the log (cases come back), so it is not counted here. An entry
    /// whose date does not read is left out.</summary>
    public static SpentCost Spent(StockFile f, DateTime from, DateTime to)
    {
        var uses = new List<SpentUse>();
        foreach (var u in Stock.LogNewestFirst(f).Reverse())
        {
            if (EntryDates.Parse(u.Date) is not { } d || d < from.Date || d > to.Date) continue;
            decimal priced = 0m;
            var unpriced = new List<string>();
            foreach (var t in u.Taken)
            {
                var item = Stock.Find(f, t.Item);
                decimal? part = null;
                if (item != null && PriceOn(item, d) is { Price: { } price, Size: { } size }) part = Share(price, t.Amount, size);
                if (part is { } p && Sum([priced, p]) is { } next) priced = next;
                else unpriced.Add(t.Name.Trim().Length > 0 ? t.Name : item?.Name ?? "");
            }
            uses.Add(new(u, priced, unpriced));
        }
        return new(uses);
    }

    /// <summary>A load's charge (kg) read from its file with GMP's own reader, as the canvas reads it; NaN when the file
    /// is gone or does not open as a load.</summary>
    public static double ChargeOf(string path)
    {
        try
        {
            if (!File.Exists(path) || !Grt.Core.GrtLoadFile.IsLoadPath(path) || PlainFile.IsSomethingElse(path)) return double.NaN;
            return LoadEdit.GetBase(Grt.Core.GrtLoadFile.Open(path), Fields.Charge);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not StackOverflowException) { return double.NaN; }
    }
}
