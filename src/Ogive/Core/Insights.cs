using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What a pattern is about.</summary>
public enum InsightKind
{
    /// <summary>Measured against the model, the strings of one powder (the loads' propellant).</summary>
    Powder,
    /// <summary>Measured against the model, the strings of the loads shot in one rifle (Rifles' barrel uses).</summary>
    Rifle,
    /// <summary>Measured against the model, the strings tagged with one powder lot (Lots).</summary>
    Lot,
    /// <summary>One powder: how the measured velocity moved with the range days' powder temperature, beside the model's.</summary>
    Temperature,
    /// <summary>One barrel: how the measured velocity of the same load and charge moved with the barrel's round count.</summary>
    Wear,
}

/// <summary>What the numbers behind a pattern can say. Never more than which side of zero the 90 % interval lies on.</summary>
public enum InsightVerdict
{
    /// <summary>The data is thin (<see cref="Insights.MinStrings"/>, <see cref="Insights.MinShots"/>, the spans): too few to tell.</summary>
    TooFew,
    /// <summary>The interval lies wholly above zero.</summary>
    Above,
    /// <summary>The interval lies wholly below zero.</summary>
    Below,
    /// <summary>The interval holds zero: no direction can be told.</summary>
    CannotTell,
}

/// <summary>A load behind a pattern: its file and the name it goes by.</summary>
public sealed record InsightLoad(string Path, string Name);

/// <summary>One pattern. <paramref name="Group"/>: the powder's name, the rifle's id, the lot's id or the barrel's id (by
/// <paramref name="Kind"/>). <paramref name="Value"/> with its 90 % interval: for Powder, Rifle and Lot the mean of
/// measured less the model (m/s, model estimate); for Temperature the measured change per °C less the model's (m/s per
/// °C); for Wear the change of measured velocity per round (m/s per round). <paramref name="Strings"/> and
/// <paramref name="Shots"/>: the strings and shots that back it.</summary>
public sealed record Insight(InsightKind Kind, string Group, int Strings, int Shots, double? Value, double? Low, double? High,
    InsightVerdict Verdict, IReadOnlyList<InsightLoad> Loads)
{
    /// <summary>Temperature: the measured velocity's change per °C (m/s per °C).</summary>
    public double? Observed { get; init; }
    /// <summary>Temperature: the model's change per °C at the same charges and temperatures (m/s per °C, model estimate).</summary>
    public double? Predicted { get; init; }
    /// <summary>Temperature and Wear: the widest spread of temperature (°C) or rounds within one load and charge.</summary>
    public double Span { get; init; }
}

/// <summary>A load read for the patterns: its link (path and identity) and its document as it is now.</summary>
public sealed record InsightSource(LoadLink Link, LoadDocument Doc);

/// <summary>The side files the patterns read (any may be missing). Read only: nothing here is ever written.</summary>
public sealed record InsightFiles(RangeDayFile? Days, StringDaysFile? Picks, PlanFile? Plans, RifleFile? Rifles, LotsFile? Lots)
{
    public static readonly InsightFiles None = new(null, null, null, null, null);
    /// <summary>The strings' own conditions and the weather logs; a string with conditions takes its powder
    /// temperature from them (<see cref="RangeConditions.StringPowderTempC"/>) before its range day.</summary>
    public StringConditionsFile? Conditions { get; init; }
    public WeatherLogFile? Weather { get; init; }
}

/// <summary>All the patterns, with how much was read: loads with measured strings, strings and shots matched against the
/// model, and strings the model gave no velocity for.</summary>
public sealed record InsightsResult(IReadOnlyList<Insight> Items, int Loads, int Strings, int Shots, int NoModel)
{
    public static readonly InsightsResult None = new([], 0, 0, 0, 0);
}

/// <summary>One measured string as the patterns read it. <paramref name="MeasuredMs"/>, <paramref name="ModelMs"/> and
/// <paramref name="DiffMs"/> are GMP's Chrono vs Sim row for the string's charge; <paramref name="ModelAtTempMs"/> is
/// GMP's Chrono vs Sim on the load at the string's powder temperature (<see cref="RangeRun.AtTemperature"/>).</summary>
public sealed record InsightString(InsightSource Source, MeasuredString String, int Shots, double MeasuredMs, double? ModelMs,
    double? DiffMs, string Powder, string Rifle, string Lot, double? TempC, double? ModelAtTempMs);

/// <summary>A pooled slope over cells (one load and charge each, so the charge and load drop out): the slope with its 90 %
/// interval, the points and cells used (a cell needs two different x), degrees of freedom and the widest x span in a cell.</summary>
public sealed record PooledSlope(double? Value, double? Low, double? High, int Points, int Cells, int Df, double Span);

/// <summary>Patterns across the user's own measured data. Every model number is GMP's (Chrono vs
/// Sim, run at the string's charge and, for temperature, at the range day's powder temperature through GMP's own load
/// field); Ogive adds only means, pooled slopes and Student's t intervals over them (<see cref="ShotStats"/>). A pattern
/// says how many strings and shots back it and says "too few to tell" when the data is thin. Nothing here changes a load,
/// a side file or a setting, and nothing is advice. Method.</summary>
public static class Insights
{
    /// <summary>Under this many strings a pattern is too few to tell.</summary>
    public const int MinStrings = 3;
    /// <summary>Under this many shots a pattern is too few to tell.</summary>
    public const int MinShots = 10;
    /// <summary>A temperature pattern needs one load and charge shot this many °C apart.</summary>
    public const double MinTempSpanC = 5;
    /// <summary>A wear pattern needs one load and charge shot this many rounds apart.</summary>
    public const double MinRoundSpan = 50;

    /// <summary>The powder a load's strings are grouped under: its link's propellant (maker and name).</summary>
    public static string PowderOf(LoadLink link) => link.Powder.Trim();

    /// <summary>Every measured string of the loads with a mass and a velocity, matched against the model. <paramref
    /// name="progress"/> gets the count of loads read.</summary>
    public static IReadOnlyList<InsightString> StringsOf(IReadOnlyList<InsightSource> loads, Settings settings, InsightFiles files,
        CancellationToken ct = default, Action<int>? progress = null)
    {
        var list = new List<InsightString>();
        int done = 0;
        foreach (var src in loads)
        {
            ct.ThrowIfCancellationRequested();
            var (link, doc) = (src.Link, src.Doc);
            var strings = MeasuredSpread.Strings(doc).Where(s => s.MassKg > 0).ToList();
            if (strings.Count > 0)
            {
                var snap = doc.Snapshot();
                var days = MeasuredSpread.DaysOf(files.Days, link);
                string powder = PowderOf(link);
                string rifle = files.Rifles is { } rf && Store.Rifles.UseOf(rf, link) is { } use && Store.Rifles.RifleOf(rf, use.Barrel) is { } r ? r.Id : "";
                foreach (var s in strings)
                {
                    ct.ThrowIfCancellationRequested();
                    var charge = LotOffsets.ChargesOf(doc, [s]);
                    if (!ChronoSim.Usable(charge)) continue;
                    if (ChronoSim.Compute(snap, settings, charge).Rows.FirstOrDefault() is not { } row) continue;
                    string pick = files.Picks != null ? StringDays.PickOf(files.Picks, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg) : "";
                    var found = MeasuredSpread.DayOf(s, pick, days, files.Plans);
                    double? temp = (pick.Length == 0 ? RangeConditions.StringPowderTempC(files.Conditions, files.Weather, link, s) : null)   // Unless a day was picked
                        ?? (found.Day is { } d && RangeDays.PowderTempC(d) is { } t && RangeDays.PowderOk(t) ? t : null);
                    double? atTemp = null;
                    if (temp is { } tc && row.SimMs is not null)
                    {
                        ct.ThrowIfCancellationRequested();
                        atTemp = ChronoSim.Compute(RangeRun.AtTemperature(snap, tc), settings, charge).Rows.FirstOrDefault()?.SimMs;
                    }
                    string lot = files.Lots != null ? LotsData.LotOf(files.Lots, link, s, Lot.Powder) : "";
                    list.Add(new(src, s, row.Shots, row.MeasuredMs, row.SimMs, row.DiffMs, powder, rifle, lot, temp, atTemp));
                }
            }
            progress?.Invoke(++done);
        }
        return list;
    }

    /// <summary>All the patterns over the loads: measured against the model per powder, per rifle and per powder lot, the
    /// temperature shift per powder, and the wear drift per barrel. A group with nothing to read is left out.</summary>
    public static InsightsResult Compute(IReadOnlyList<InsightSource> loads, Settings settings, InsightFiles files,
        CancellationToken ct = default, Action<int>? progress = null)
    {
        var all = StringsOf(loads, settings, files, ct, progress);
        var items = new List<Insight>();
        foreach (var g in all.Where(o => o.Powder.Length > 0).GroupBy(o => o.Powder, StringComparer.OrdinalIgnoreCase))
            if (Offset(InsightKind.Powder, g.Key, g.ToList()) is { } i) items.Add(i);
        foreach (var g in all.Where(o => o.Rifle.Length > 0).GroupBy(o => o.Rifle, StringComparer.Ordinal))
            if (Offset(InsightKind.Rifle, g.Key, g.ToList()) is { } i) items.Add(i);
        foreach (var g in all.Where(o => o.Lot.Length > 0).GroupBy(o => o.Lot, StringComparer.Ordinal))
            if (Offset(InsightKind.Lot, g.Key, g.ToList()) is { } i) items.Add(i);
        foreach (var g in all.Where(o => o.Powder.Length > 0).GroupBy(o => o.Powder, StringComparer.OrdinalIgnoreCase))
            if (Temperature(g.Key, g.ToList()) is { } i) items.Add(i);
        ct.ThrowIfCancellationRequested();
        if (files.Rifles != null) items.AddRange(Wear(loads, files, ct));
        var matched = all.Where(o => o.DiffMs is not null).ToList();
        return new(items.OrderBy(i => i.Kind).ThenByDescending(i => i.Strings).ThenBy(i => i.Group, StringComparer.OrdinalIgnoreCase).ToList(),
            all.Select(o => o.Source.Link.Path).Distinct(BrassLots.PathComparer).Count(), matched.Count, matched.Sum(o => o.Shots),
            all.Count(o => o.DiffMs is null));
    }

    /// <summary>Measured against the model for a group of strings: the mean of GMP's measured-less-model over the strings
    /// with a model velocity (one string, one vote, as GMP's own mean offset), with its t interval. Null: no string has a
    /// model velocity.</summary>
    public static Insight? Offset(InsightKind kind, string group, IReadOnlyList<InsightString> strings)
    {
        var with = strings.Where(o => o.DiffMs is not null).ToList();
        if (with.Count == 0) return null;
        int shots = with.Sum(o => o.Shots);
        var (mean, low, high) = MeanInterval(with.Select(o => o.DiffMs!.Value).ToList());
        bool enough = with.Count >= MinStrings && shots >= MinShots;
        return new(kind, group, with.Count, shots, mean, low, high, Judge(enough, low, high), LoadsOf(with.Select(o => o.Source)));
    }

    /// <summary>The temperature shift of one powder: strings of one load and charge shot at two or more powder temperatures
    /// (cells), the measured velocity's pooled slope on temperature beside the model's at the same points, and the
    /// difference with its interval (the slope of measured less the model at temperature). Null: no cell.</summary>
    public static Insight? Temperature(string powder, IReadOnlyList<InsightString> strings)
    {
        var points = strings.Where(o => o.TempC is not null && o.ModelAtTempMs is not null).ToList();
        var cells = Usable(Cells(points, o => (o.Source.Link.Path, o.String.MassKg)), o => o.TempC!.Value);
        if (cells.Count == 0) return null;
        var diff = Slope(cells, o => o.TempC!.Value, o => o.MeasuredMs - o.ModelAtTempMs!.Value);
        var seen = Slope(cells, o => o.TempC!.Value, o => o.MeasuredMs);
        var model = Slope(cells, o => o.TempC!.Value, o => o.ModelAtTempMs!.Value);
        var used = cells.SelectMany(c => c).ToList();
        int shots = used.Sum(o => o.Shots);
        bool enough = diff.Points >= MinStrings && diff.Df >= 1 && shots >= MinShots && diff.Span >= MinTempSpanC;
        return new(InsightKind.Temperature, powder, diff.Points, shots, diff.Value, diff.Low, diff.High, Judge(enough, diff.Low, diff.High),
            LoadsOf(used.Select(o => o.Source))) { Observed = seen.Value, Predicted = model.Value, Span = diff.Span };
    }

    /// <summary>The wear drift of each barrel in the rifles file: its loads' dated strings on the barrel's round count
    /// (<see cref="BarrelVelocity.For"/>, as the Rifles sheet's velocity chart), the pooled slope of one load and charge's
    /// mean velocity on rounds. Temperature is not taken out. A barrel with no cell is left out.</summary>
    public static IReadOnlyList<Insight> Wear(IReadOnlyList<InsightSource> loads, InsightFiles files, CancellationToken ct = default)
    {
        var list = new List<Insight>();
        if (files.Rifles is not { } rf) return list;
        var byPath = new Dictionary<string, InsightSource>(BrassLots.PathComparer);
        foreach (var s in loads) byPath.TryAdd(s.Link.Path, s);
        foreach (var barrel in rf.Rifles.SelectMany(r => r.Barrels))
        {
            ct.ThrowIfCancellationRequested();
            var points = new List<(InsightSource Source, VelocityPoint Point)>();
            foreach (var use in Store.Rifles.UsesOf(rf, barrel.Id))
            {
                if (!byPath.TryGetValue(use.Load.Path, out var src)) continue;
                foreach (var p in BarrelVelocity.For(barrel, [(use.Load, src.Doc)], files.Days, files.Picks, files.Plans).Points)
                    points.Add((src, p));
            }
            var cells = Usable(Cells(points, x => (x.Source.Link.Path, x.Point.MassKg)), x => x.Point.Rounds);
            if (cells.Count == 0) continue;
            var s = Slope(cells, x => x.Point.Rounds, x => x.Point.MeanMs);
            int shots = cells.SelectMany(c => c).Sum(x => x.Point.Shots);
            bool enough = s.Points >= MinStrings && s.Df >= 1 && shots >= MinShots && s.Span >= MinRoundSpan;
            list.Add(new(InsightKind.Wear, barrel.Id, s.Points, shots, s.Value, s.Low, s.High, Judge(enough, s.Low, s.High),
                LoadsOf(cells.SelectMany(c => c).Select(x => x.Source))) { Span = s.Span });
        }
        return list;
    }

    // ── the numbers ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The mean of the values with its 90 % interval, mean ± t(0.95; n−1)·s/√n. No interval under two values.</summary>
    public static (double? Mean, double? Low, double? High) MeanInterval(IReadOnlyList<double> values)
    {
        int n = values.Count;
        if (n == 0) return (null, null, null);
        double mean = values.Average();
        if (n < 2) return (mean, null, null);
        double ss = values.Sum(v => (v - mean) * (v - mean));
        double half = ShotStats.StudentTQuantile(0.5 + ShotStats.Level / 2, n - 1) * Math.Sqrt(ss / (n - 1)) / Math.Sqrt(n);
        return (mean, mean - half, mean + half);
    }

    /// <summary>The pooled within-cell slope of y on x: b = Σ(x−x̄ᶜ)(y−ȳᶜ) ÷ Σ(x−x̄ᶜ)², each cell about its own means, with
    /// the 90 % interval b ± t(0.95; df)·s/√Sxx, s² the residual sum of squares over df = points − cells − 1. A cell with
    /// fewer than two different x is left out. No interval under one degree of freedom.</summary>
    public static PooledSlope Slope<T>(IEnumerable<IReadOnlyList<T>> cells, Func<T, double> x, Func<T, double> y)
    {
        var used = Usable(cells, x);
        double sxx = 0, sxy = 0, span = 0;
        int n = 0;
        var centred = new List<(double Dx, double Dy)>();
        foreach (var c in used)
        {
            double mx = c.Average(x), my = c.Average(y);
            foreach (var p in c)
            {
                double dx = x(p) - mx, dy = y(p) - my;
                sxx += dx * dx;
                sxy += dx * dy;
                centred.Add((dx, dy));
            }
            span = Math.Max(span, c.Max(x) - c.Min(x));
            n += c.Count;
        }
        if (used.Count == 0) return new(null, null, null, 0, 0, 0, 0);
        double b = sxy / sxx;
        int df = n - used.Count - 1;
        if (df < 1) return new(b, null, null, n, used.Count, Math.Max(df, 0), span);
        double ss = centred.Sum(p => (p.Dy - b * p.Dx) * (p.Dy - b * p.Dx));
        double half = ShotStats.StudentTQuantile(0.5 + ShotStats.Level / 2, df) * Math.Sqrt(ss / df) / Math.Sqrt(sxx);
        return new(b, b - half, b + half, n, used.Count, df, span);
    }

    /// <summary>Which side of zero the interval lies on; too few to tell when the data is thin or there is no interval.</summary>
    public static InsightVerdict Judge(bool enough, double? low, double? high) =>
        !enough || low is not { } lo || high is not { } hi ? InsightVerdict.TooFew
        : lo > 0 ? InsightVerdict.Above : hi < 0 ? InsightVerdict.Below : InsightVerdict.CannotTell;

    // the items grouped by load and charge (two masses within MeasuredSpread.SameMassKg are one charge)
    static List<IReadOnlyList<T>> Cells<T>(IEnumerable<T> items, Func<T, (string Path, double MassKg)> key)
    {
        var cells = new List<(string Path, double MassKg, List<T> Items)>();
        foreach (var it in items)
        {
            var (path, mass) = key(it);
            var cell = cells.FirstOrDefault(c => BrassLots.PathComparer.Equals(c.Path, path) && BarrelVelocity.SameCharge(c.MassKg, mass));
            if (cell.Items == null) cells.Add((path, mass, [it]));
            else cell.Items.Add(it);
        }
        return cells.Select(c => (IReadOnlyList<T>)c.Items).ToList();
    }

    // the cells with two different x or more
    static List<IReadOnlyList<T>> Usable<T>(IEnumerable<IReadOnlyList<T>> cells, Func<T, double> x) =>
        cells.Where(c => c.Count >= 2 && c.Max(x) - c.Min(x) > 0).ToList();

    static IReadOnlyList<InsightLoad> LoadsOf(IEnumerable<InsightSource> sources) =>
        sources.GroupBy(s => s.Link.Path, BrassLots.PathComparer).Select(g => new InsightLoad(g.Key, NameOf(g.First().Link)))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The name a load goes by: its file's name without the load extension only ("6.5 CM 144" keeps its ".5").</summary>
    public static string NameOf(LoadLink l)
    {
        string file = System.IO.Path.GetFileName(l.Path);
        string name = GrtLoadFile.IsLoadPath(file) ? System.IO.Path.GetFileNameWithoutExtension(file) : file;
        return name.Trim().Length > 0 ? name.Trim() : BarrelVelocity.LoadName(l);
    }
}
