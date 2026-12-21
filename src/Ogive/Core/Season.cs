using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>The side files a season summary reads (any may be missing). Read only: nothing here is ever written.</summary>
public sealed record SeasonFiles(InsightFiles Insight, StockFile? Stock, BrassFile? Brass, MatchFile? Matches, WorkupFile? Workups, HistoryFile? History)
{
    public static readonly SeasonFiles None = new(InsightFiles.None, null, null, null, null, null);
}

/// <summary>A barrel's rounds over the dates: the count by the end of the day before them, by the end of the last day, and
/// the rounds logged as fired inside them. Firings whose date does not read count before every day (as the barrel log
/// counts them), so they are in both counts and never in <paramref name="Fired"/>.</summary>
public sealed record SeasonBarrel(string RifleId, string Rifle, string BarrelId, string Barrel, int AtStart, int AtEnd, int Fired, int Cleanings);

/// <summary>Rounds fired at matches inside the dates with one rifle name as typed in the match log.</summary>
public sealed record SeasonMatchRifle(string Rifle, int Matches, int Rounds);

/// <summary>One component taken off by "Use stock" inside the dates: its kind, name, the amount (a powder's mass in kg,
/// else a count) and how many uses took it.</summary>
public sealed record SeasonPart(string Kind, string Name, double Amount, int Uses);

/// <summary>What the dates cost: the "Use stock" entries priced (the <see cref="Cost.Spent"/>), the components they
/// took, and the matches' rounds at today's cost of a round (<see cref="Cost.OfShots"/>).</summary>
public sealed record SeasonCost(SpentCost Spent, IReadOnlyList<SeasonPart> Parts, ShotsCost Matches)
{
    /// <summary>The cost of a round over the "Use stock" entries: null without rounds or when a part had no price.</summary>
    public decimal? PerRound => Spent.Rounds > 0 && Spent.Complete && Spent.Uses.Count > 0 ? Spent.Total / Spent.Rounds : null;
}

/// <summary>A workup started inside the dates: its load, steps and shots, and the charge the user picked (kept) if any.</summary>
public sealed record SeasonWorkup(string Name, string Created, string Load, string Path, int Steps, int Shots, double? PickedKg, bool Checked)
{
    public bool Kept => PickedKg is not null;
}

/// <summary>A load saved inside the dates (load history): how many saves, and whether its first version is inside them.</summary>
public sealed record SeasonSaved(string Load, string Path, int Saves, bool New, string Last);

public sealed record SeasonLoads(IReadOnlyList<SeasonWorkup> Workups, IReadOnlyList<SeasonSaved> Saved)
{
    public int Kept => Workups.Count(w => w.Kept);
}

/// <summary>A measured string inside the dates: GMP's mean, SD and ES of its shots, and the shots themselves (m/s).</summary>
public sealed record SeasonString(string Load, string Path, string Sheet, string Name, double MassKg, string Date, int Shots,
    double? MeanMs, double? SdMs, double? EsMs, IReadOnlyList<double> Velocities);

/// <summary>A shot group with a scale and a distance: GMP's figures (extreme spread and mean radius in mm, the distance)
/// and its extreme spread as an angle in mils (GMP's <see cref="ShotGroupUnits"/>).</summary>
public sealed record SeasonGroup(string Load, string Path, string Sheet, string Group, string Date, int Shots, double EsMm,
    double MeanRadiusMm, double DistanceM, double EsMil);

/// <summary>Measured against the model over one month ("yyyy-MM") works it out.</summary>
public sealed record SeasonMonth(string Month, Insight Offset);

/// <summary>Measured against the model over the dates: the whole range and each month, GMP's Chrono vs Sim per string.</summary>
public sealed record SeasonModel(Insight? All, IReadOnlyList<SeasonMonth> Months, int NoModel)
{
    public static readonly SeasonModel None = new(null, [], 0);
}

/// <summary>Everything the summary shows for the dates (each day included).</summary>
public sealed record SeasonResult(DateTime From, DateTime To, IReadOnlyList<SeasonBarrel> Barrels, IReadOnlyList<SeasonMatchRifle> MatchRifles,
    int Matches, SeasonCost? Cost, SeasonLoads Loads, int Strings, int UndatedStrings, IReadOnlyList<SeasonString> LowestSd,
    IReadOnlyList<SeasonString> LowestEs, int Groups, int UndatedGroups, IReadOnlyList<SeasonGroup> SmallestGroups, SeasonModel Model, int LoadsRead);

/// <summary>A year or season summary from the user's own records between two days. Rounds per
/// rifle and barrel (the barrel log), the components "Use stock" took and what they cost (the stock,
/// the prices), workups started and kept and loads saved (load history), the measured strings with the
/// lowest SD and ES with their shots, the smallest shot groups (GMP's figures), and measured against the model by month
/// (the offset over GMP's Chrono vs Sim). Every model number and every group figure is GMP's; Ogive only sorts,
/// counts and adds up. Nothing here writes a file, and nothing is load advice: "lowest" means the measured number only.
/// No Avalonia types.</summary>
public static class Season
{
    /// <summary>The fewest shots a string needs to be listed for its SD or ES (under this, SD and ES are rough).</summary>
    public const int MinShots = ShotStats.FewShots;
    /// <summary>The fewest hits a group needs to be listed.</summary>
    public const int MinHits = 3;
    /// <summary>How many strings and groups each list shows.</summary>
    public const int Top = 3;
    /// <summary>The longest span of days a summary covers (ten years).</summary>
    public const int MaxDays = 3660;

    /// <summary>A year from January 1 to <paramref name="today"/> (this year so far).</summary>
    public static (DateTime From, DateTime To) ThisYear(DateTime today) => (new DateTime(today.Year, 1, 1), today.Date);

    /// <summary>Last year, January 1 to December 31.</summary>
    public static (DateTime From, DateTime To) LastYear(DateTime today) => (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year - 1, 12, 31));

    /// <summary>True when the dates can be summed up: the first not after the last, at most <see cref="MaxDays"/> apart.</summary>
    public static bool RangeOk(DateTime from, DateTime to) => from.Date <= to.Date && (to.Date - from.Date).TotalDays <= MaxDays;

    static bool In(DateTime d, DateTime from, DateTime to) => d.Date >= from.Date && d.Date <= to.Date;

    // ── rifles and barrels ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every barrel with rounds logged as fired inside the dates, by rifle then barrel as the file keeps them.</summary>
    public static IReadOnlyList<SeasonBarrel> Barrels(RifleFile? f, DateTime from, DateTime to)
    {
        var list = new List<SeasonBarrel>();
        if (f == null) return list;
        foreach (var r in f.Rifles)
            foreach (var b in r.Barrels)
            {
                long fired = b.Events.Where(e => e.Kind == BarrelEvent.Fired && EntryDates.Parse(e.Date) is { } d && In(d, from, to)).Sum(e => (long)(e.Rounds ?? 0));
                if (fired <= 0) continue;
                int cleanings = b.Events.Count(e => e.Kind == BarrelEvent.Cleaned && EntryDates.Parse(e.Date) is { } d && In(d, from, to));
                list.Add(new(r.Id, r.Name.Trim(), b.Id, b.Name.Trim(), Rifles.RoundsAt(b, from.Date.AddDays(-1)), Rifles.RoundsAt(b, to),
                    (int)Math.Min(fired, Rifles.MaxRounds), cleanings));
            }
        return list;
    }

    /// <summary>The matches inside the dates, and the rounds fired with each rifle name as typed.</summary>
    public static (int Matches, IReadOnlyList<SeasonMatchRifle> Rifles) MatchRounds(MatchFile? f, DateTime from, DateTime to)
    {
        if (f == null) return (0, []);
        var inside = f.Matches.Where(m => EntryDates.Parse(m.Date) is { } d && In(d, from, to)).ToList();
        var rifles = inside.Where(m => m.Rifle.Trim().Length > 0)
            .GroupBy(m => m.Rifle.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new SeasonMatchRifle(g.First().Rifle.Trim(), g.Count(), g.Sum(m => m.RoundsFired ?? 0)))
            .OrderBy(x => x.Rifle, StringComparer.CurrentCultureIgnoreCase).ToList();
        return (inside.Count, rifles);
    }

    // ── components and cost ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the dates cost (null without a stock file). The matches' rounds go through <see cref="Cost.OfShots"/>
    /// with the charge GMP's reader gives the lot's load (<paramref name="chargeOf"/>, by path).</summary>
    public static SeasonCost? CostOf(SeasonFiles files, DateTime from, DateTime to, Func<string, double> chargeOf)
    {
        if (files.Stock is not { } stock) return null;
        var spent = Cost.Spent(stock, from, to);
        var parts = new Dictionary<string, (string Kind, string Name, double Amount, int Uses)>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var u in spent.Uses)
            foreach (var t in u.Use.Taken.Where(t => t != null && double.IsFinite(t.Amount) && t.Amount > 0))
            {
                var item = Stock.Find(stock, t.Item);
                string name = t.Name.Trim().Length > 0 ? t.Name.Trim() : item?.Name.Trim() ?? "";
                string kind = t.Kind.Length > 0 ? t.Kind : item?.Kind ?? "";
                string key = t.Item.Length > 0 ? t.Item : kind + "\n" + name;
                if (!parts.TryGetValue(key, out var p)) { order.Add(key); p = (kind, name, 0, 0); }
                parts[key] = (p.Kind, p.Name.Length > 0 ? p.Name : name, p.Amount + t.Amount, p.Uses + 1);
            }
        var list = order.Select(k => parts[k]).Select(p => new SeasonPart(p.Kind, p.Name, p.Amount, p.Uses))
            .OrderBy(p => Math.Max(0, StockItem.Kinds.ToList().IndexOf(p.Kind)))
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var shots = new List<ShotsFired>();
        if (files.Matches is { } mf)
            foreach (var m in mf.Matches)
                if (m.RoundsFired is > 0 and var n && MatchLog.FindLot(mf, m.AmmoLot)?.Load is { } load && load.Path.Length > 0)
                    shots.Add(new(m.Date, load, chargeOf(load.Path), n));
        return new(spent, list, Cost.OfShots(stock, files.Brass, shots, from, to));
    }

    // ── loads developed and kept ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Workups started inside the dates (the kept ones carry the user's picked charge) and the loads saved inside
    /// them (load history; a load whose first version is inside them is new).</summary>
    public static SeasonLoads LoadsOf(SeasonFiles files, DateTime from, DateTime to)
    {
        var workups = new List<SeasonWorkup>();
        if (files.Workups is { } wf)
            foreach (var w in wf.Workups)
            {
                if (EntryDates.Parse(w.Created) is not { } d || !In(d, from, to)) continue;
                workups.Add(new(w.Name.Trim(), w.Created, Insights.NameOf(w.Load), w.Load.Path, w.Strings.Count,
                    w.Strings.Sum(s => s.Shots.Count(x => x.VelocityMs is > 0)), w.PickedKg is { } kg && double.IsFinite(kg) && kg > 0 ? kg : null, w.Checked));
            }
        var saved = new List<SeasonSaved>();
        if (files.History is { } hf)
            foreach (var l in hf.Loads)
            {
                var dated = l.Versions.Where(v => v.When > DateTime.MinValue).ToList();
                var inside = dated.Where(v => v.How == LoadHistory.HowSaved && In(v.When.ToLocalTime(), from, to)).ToList();
                if (inside.Count == 0) continue;
                var first = dated.Min(v => v.When).ToLocalTime();
                var last = inside.Max(v => v.When).ToLocalTime();
                saved.Add(new(Insights.NameOf(l.Load), l.Load.Path, inside.Count, In(first, from, to), EntryDates.Stored(last)));
            }
        return new(workups.OrderBy(w => w.Created, StringComparer.Ordinal).ThenBy(w => w.Load, StringComparer.CurrentCultureIgnoreCase).ToList(),
            saved.OrderBy(s => s.Load, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    // ── measured strings and groups ──────────────────────────────────────────────────────────────────────────

    /// <summary>The day a string was shot ("yyyy-MM-dd"; "" when nothing dates it): a range day the user picked, else the
    /// string's own conditions, else the one range day whose test plan holds its charge.</summary>
    public static string DateOf(InsightFiles files, LoadLink link, MeasuredString s, IReadOnlyList<RangeDay> days)
    {
        string pick = files.Picks != null ? StringDays.PickOf(files.Picks, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg) : "";
        if (pick.Length > 0 && pick != StringDays.SheetTemperature && days.FirstOrDefault(d => d.Id == pick) is { } picked && EntryDates.Parse(picked.Date) is not null)
            return picked.Date;
        if (StringConditions.Of(files.Conditions, link, s) is { } c && EntryDates.Parse(c.Date) is not null) return c.Date;
        return MeasuredSpread.DayOf(s, pick == StringDays.SheetTemperature ? "" : pick, days, files.Plans).Day is { } d && EntryDates.Parse(d.Date) is not null ? d.Date : "";
    }

    /// <summary>The measured strings of the loads with their dates (undated ones with "").</summary>
    public static IReadOnlyList<(InsightSource Source, MeasuredString String, string Date)> Dated(IReadOnlyList<InsightSource> loads, InsightFiles files,
        CancellationToken ct = default)
    {
        var list = new List<(InsightSource, MeasuredString, string)>();
        foreach (var src in loads)
        {
            ct.ThrowIfCancellationRequested();
            var days = BarrelVelocity.DaysOf(files.Days, src.Link);
            foreach (var s in MeasuredSpread.Strings(src.Doc))
                list.Add((src, s, DateOf(files, src.Link, s, days)));
        }
        return list;
    }

    /// <summary>A string as the summary lists it, with the shots that count (GMP's column in use, none excluded).</summary>
    public static SeasonString StringOf(InsightSource src, MeasuredString s, string date)
    {
        var sheet = Measurements.Sheets(src.Doc).FirstOrDefault(x => x.Position == s.SheetPosition);
        var shots = sheet != null && s.Charge >= 0 && s.Charge < sheet.Charges.Count ? ShotStats.Velocities(sheet.Charges[s.Charge]) : [];
        return new(Insights.NameOf(src.Link), src.Link.Path, s.Sheet, s.Name, s.MassKg, date, s.Spread.Shots, s.Spread.MeanMs, s.Spread.SdMs, s.Spread.EsMs, shots);
    }

    /// <summary>The strings inside the dates with at least <see cref="MinShots"/> shots and the lowest SD (then ES), and the
    /// lowest ES (then SD), <see cref="Top"/> each.</summary>
    public static (IReadOnlyList<SeasonString> Sd, IReadOnlyList<SeasonString> Es) Lowest(IEnumerable<SeasonString> strings)
    {
        var enough = strings.Where(s => s.Shots >= MinShots).ToList();
        var sd = enough.Where(s => s.SdMs is { } v && double.IsFinite(v)).OrderBy(s => s.SdMs).ThenBy(s => s.EsMs ?? double.MaxValue)
            .ThenBy(s => s.Date, StringComparer.Ordinal).Take(Top).ToList();
        var es = enough.Where(s => s.EsMs is { } v && double.IsFinite(v)).OrderBy(s => s.EsMs).ThenBy(s => s.SdMs ?? double.MaxValue)
            .ThenBy(s => s.Date, StringComparer.Ordinal).Take(Top).ToList();
        return (sd, es);
    }

    /// <summary>The shot groups of the loads. A shot group carries no date, so a group is dated by its load's range days:
    /// the latest of them inside the dates. A load with no range day at all gives undated groups (counted, not listed); a
    /// load whose range days are all outside the dates gives none. Only groups with a scale, a distance and at least
    /// <see cref="MinHits"/> hits are compared, by their extreme spread as an angle.</summary>
    public static (IReadOnlyList<SeasonGroup> Groups, int Undated) GroupsOf(IReadOnlyList<InsightSource> loads, RangeDayFile? days, DateTime from, DateTime to,
        CancellationToken ct = default)
    {
        var list = new List<SeasonGroup>();
        int undated = 0;
        foreach (var src in loads)
        {
            ct.ThrowIfCancellationRequested();
            var sheets = ShotGroups.Sheets(src.Doc);
            if (sheets.Count == 0) continue;
            var linked = BarrelVelocity.DaysOf(days, src.Link).Where(d => EntryDates.Parse(d.Date) is not null).ToList();
            var inside = linked.Where(d => In(EntryDates.Parse(d.Date)!.Value, from, to)).Select(d => d.Date).OrderBy(d => d, StringComparer.Ordinal).ToList();
            foreach (var sheet in sheets)
                foreach (var g in sheet.Sheet.Groups)
                {
                    if (ShotGroups.Figures(sheet.Sheet, g) is not { } fig || fig.Count < MinHits || !fig.HasScale || !(fig.DistanceM > 0) || !(fig.EsMm > 0)) continue;
                    if (linked.Count == 0) { undated++; continue; }
                    if (inside.Count == 0) continue;
                    list.Add(new(Insights.NameOf(src.Link), src.Link.Path, sheet.Title, g.Name, inside[^1], fig.Count, fig.EsMm, fig.MeanRadiusMm,
                        fig.DistanceM, ShotGroupUnits.Mil(fig.EsMm, fig.DistanceM)));
                }
        }
        return (list, undated);
    }

    // ── measured against the model ───────────────────────────────────────────────────────────────────────────

    /// <summary>the offset (GMP's Chrono vs Sim, measured less the model, one string one vote, 90 % interval) over the
    /// dated strings, for the whole range and per month.</summary>
    public static SeasonModel ModelOf(IReadOnlyList<(InsightString String, string Date)> strings)
    {
        if (strings.Count == 0) return SeasonModel.None;
        var all = Insights.Offset(InsightKind.Powder, "", strings.Select(s => s.String).ToList());
        var months = strings.GroupBy(s => s.Date[..7], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => Insights.Offset(InsightKind.Powder, g.Key, g.Select(s => s.String).ToList()) is { } o ? new SeasonMonth(g.Key, o) : null)
            .OfType<SeasonMonth>().ToList();
        return new(all, months, strings.Count(s => s.String.DiffMs is null));
    }

    // ── all of it ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The summary for the dates. <paramref name="progress"/> gets the loads read for the model so far.</summary>
    public static SeasonResult Compute(IReadOnlyList<InsightSource> loads, Settings settings, SeasonFiles files, DateTime from, DateTime to,
        CancellationToken ct = default, Action<int, int>? progress = null)
    {
        from = from.Date;
        to = to.Date;
        var insight = files.Insight;
        var barrels = Barrels(insight.Rifles, from, to);
        var (matches, matchRifles) = MatchRounds(files.Matches, from, to);
        var docs = loads.GroupBy(l => l.Link.Path, BrassLots.PathComparer).ToDictionary(g => g.Key, g => g.First().Doc, BrassLots.PathComparer);
        double ChargeOf(string path) => docs.TryGetValue(path, out var doc) ? LoadEdit.GetBase(doc, Fields.Charge) : Cost.ChargeOf(path);
        var cost = CostOf(files, from, to, ChargeOf);
        ct.ThrowIfCancellationRequested();
        var developed = LoadsOf(files, from, to);

        var dated = Dated(loads, insight, ct);
        var inside = dated.Where(x => EntryDates.Parse(x.Date) is { } d && In(d, from, to)).ToList();
        int undated = dated.Count(x => x.Date.Length == 0);
        var (sd, es) = Lowest(inside.Select(x => StringOf(x.Source, x.String, x.Date)));
        var (groups, undatedGroups) = GroupsOf(loads, insight.Days, from, to, ct);
        var smallest = groups.OrderBy(g => g.EsMil).ThenBy(g => g.Date, StringComparer.Ordinal).Take(Top).ToList();

        // the model only for loads with a string inside the dates (GMP runs once per string); then only those strings
        var dates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var x in inside) dates.TryAdd(Key(x.Source.Link.Path, x.String), x.Date);
        var withStrings = loads.Where(l => inside.Any(x => ReferenceEquals(x.Source, l))).ToList();
        var matched = Insights.StringsOf(withStrings, settings, insight, ct, done => progress?.Invoke(done, withStrings.Count))
            .Select(s => (String: s, Date: dates.GetValueOrDefault(Key(s.Source.Link.Path, s.String), "")))
            .Where(x => x.Date.Length >= 7).ToList();
        var model = ModelOf(matched);
        return new(from, to, barrels, matchRifles, matches, cost, developed, inside.Count, undated, sd, es, groups.Count, undatedGroups, smallest, model,
            loads.Count);
    }

    static string Key(string path, MeasuredString s) => $"{path}\n{s.SheetPosition}\n{s.Charge}";
}
