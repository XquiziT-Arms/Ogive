using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What became of one published load in the check.</summary>
public enum ManualOutcome : byte
{
    /// <summary>GMP's engine gave numbers.</summary>
    Ran,
    /// <summary>GMP's engine refused the run (no numbers, or the bullet did not leave the barrel).</summary>
    Refused,
    /// <summary>A value GMP's engine does not take: not run.</summary>
    OutOfRange,
    /// <summary>The powder typed is not in the powder lists (any more): not run.</summary>
    NoPowder,
    /// <summary>The load is not at its path (moved, renamed or deleted): not run.</summary>
    LoadMoved,
    /// <summary>A load is at its path, but its caliber, bullet or powder is not the one linked: not run.</summary>
    LoadChanged,
}

/// <summary>One load to check: the link, the load as it is now (null when it is not where the link says), and its rows.</summary>
public sealed record ManualCase(LoadLink Link, XDocument? Load, LinkState State, IReadOnlyList<PublishedLoad> Rows);

/// <summary>One published load against GMP's engine: the cartridge and powder it is counted under, and the model estimate
/// (NaN when not run). Differences are model − published.</summary>
public sealed record ManualResult(PublishedLoad Row, LoadLink Link, string Cartridge, string Powder, ManualOutcome Outcome,
    double SimVelocityMs, double SimPressureBar)
{
    public bool Ran => Outcome == ManualOutcome.Ran;
    public bool HasPressure => Ran && Row.PressureBar > 0;
    public double VelocityDiffMs => Ran ? SimVelocityMs - Row.VelocityMs : double.NaN;
    public double VelocityDiffPct => Ran ? (SimVelocityMs - Row.VelocityMs) / Row.VelocityMs * 100 : double.NaN;
    public double PressureDiffBar => HasPressure ? SimPressureBar - Row.PressureBar : double.NaN;
    public double PressureDiffPct => HasPressure ? (SimPressureBar - Row.PressureBar) / Row.PressureBar * 100 : double.NaN;
}

/// <summary>One group's bias (the mean of model − published) and spread (the sample standard deviation of model − published;
/// NaN under two), for velocity and, of the rows that give one, pressure. Base units and percent.</summary>
public sealed record ManualStats(int Count, double BiasMs, double BiasPct, double SpreadMs,
    int PressureCount, double PressureBiasBar, double PressureBiasPct, double PressureSpreadBar);

/// <summary>A group of results: by powder or by cartridge.</summary>
public sealed record ManualGroup(string Name, IReadOnlyList<ManualResult> Results, ManualStats Stats);

/// <summary>Each published load the user typed in, run through GMP's engine on its own copy of the
/// load, through the batch runner (<see cref="Batch.Simulate"/>): another powder put in through GMP's database code
/// (<see cref="PowderSynthesis.WithPropellant"/>), then the charge, the barrel length and the overall length written as the
/// canvas writes them (<see cref="LoadEdit.SetBase"/>; the overall length moves the seating depth as GMP's link does). In
/// BNP1 mode each powder is resolved once, from its copy at the load's own charge, as the trade-off does. The load is never
/// changed. Every number is a model estimate set beside a published one; nothing here is load data.</summary>
public static class ManualCheck
{
    /// <summary>The job for one row (its key names the powder: "" for the load's own).</summary>
    public static BatchJob JobOf(PublishedLoad row, PowderRow? powder) => new(KeyOf(powder), load =>
    {
        if (!ManualLoads.InRange(row)) return null;
        var copy = powder == null ? load : PowderSynthesis.WithPropellant(load, powder.Get);
        var doc = new LoadDocument(copy);
        LoadEdit.SetBase(doc, Fields.Charge, row.ChargeKg);
        if (row.BarrelM > 0) LoadEdit.SetBase(doc, Fields.BarrelLength, row.BarrelM);
        if (row.OalM > 0) LoadEdit.SetBase(doc, Fields.Oal, row.OalM);
        return doc.Snapshot();
    });

    static string KeyOf(PowderRow? powder) => powder == null ? "" : TradeLine.KeyOf(powder);

    /// <summary>The powder a row names: "" is the load's own (null back); else the row of that name and kind (a database
    /// powder or one of the user's own entries). <paramref name="found"/> is false when the name is in no list.</summary>
    public static PowderRow? PowderOf(PublishedLoad row, IReadOnlyList<PowderRow> rows, out bool found)
    {
        found = true;
        if (row.Powder.Trim().Length == 0) return null;
        var hit = rows.FirstOrDefault(r => r.User == row.PowderUser && string.Equals(PowderSynth.Text(r), row.Powder, StringComparison.OrdinalIgnoreCase))
            ?? rows.FirstOrDefault(r => string.Equals(PowderSynth.Text(r), row.Powder, StringComparison.OrdinalIgnoreCase));
        found = hit != null;
        return hit;
    }

    /// <summary>Runs every row of every case. Blocks: call it on a background thread. Rows of a load that is not where its
    /// link says are kept, not run, and say why.</summary>
    public static IReadOnlyList<ManualResult> Run(IReadOnlyList<ManualCase> cases, Settings settings, IReadOnlyList<PowderRow> powders,
        int workers = 0, Action<int>? progress = null, CancellationToken ct = default)
    {
        var results = new List<ManualResult>();
        int done = 0;
        foreach (var c in cases)
        {
            ct.ThrowIfCancellationRequested();
            string cartridge = c.Load is { } x ? LoadLinks.IdentityOf(new LoadDocument(new XDocument(x)), c.Link.Path).Caliber : c.Link.Caliber;
            if (cartridge.Length == 0) cartridge = c.Link.Caliber;
            string own = c.Load is { } y ? LoadLinks.IdentityOf(new LoadDocument(new XDocument(y)), c.Link.Path).Powder : c.Link.Powder;
            if (c.Load == null || c.State != LinkState.Found)
            {
                var why = c.State == LinkState.Changed ? ManualOutcome.LoadChanged : ManualOutcome.LoadMoved;
                results.AddRange(c.Rows.Select(r => new ManualResult(r, c.Link, cartridge, Shown(r, own), why, double.NaN, double.NaN)));
                done += c.Rows.Count;
                progress?.Invoke(done);
                continue;
            }
            var jobs = new List<BatchJob>();
            var index = new List<int>();
            var rowResults = new ManualResult?[c.Rows.Count];
            var pins = new Dictionary<string, PowderRow?>();
            for (int i = 0; i < c.Rows.Count; i++)
            {
                var r = c.Rows[i];
                var powder = PowderOf(r, powders, out bool found);
                if (!found) { rowResults[i] = new(r, c.Link, cartridge, Shown(r, own), ManualOutcome.NoPowder, double.NaN, double.NaN); continue; }
                var job = JobOf(r, powder);
                pins[job.Key] = powder;
                jobs.Add(job);
                index.Add(i);
            }
            int before = done;
            var run = Batch.Simulate(c.Load, settings, jobs, workers, n => progress?.Invoke(before + n), ct,
                (key, doc) => pins[key] is { } p ? PowderSynthesis.WithPropellant(doc, p.Get) : doc);
            for (int j = 0; j < jobs.Count; j++)
            {
                var b = run.Rows[j];
                var r = c.Rows[index[j]];
                var outcome = b.Outcome switch { BatchOutcome.Ran => ManualOutcome.Ran, BatchOutcome.OutOfRange => ManualOutcome.OutOfRange, _ => ManualOutcome.Refused };
                rowResults[index[j]] = new(r, c.Link, cartridge, Shown(r, own), outcome,
                    outcome == ManualOutcome.Ran ? b.VelocityMs : double.NaN, outcome == ManualOutcome.Ran ? b.PressureBar : double.NaN);
            }
            results.AddRange(rowResults.Select(r => r!));
            done += c.Rows.Count;
            progress?.Invoke(done);
        }
        return results;
    }

    /// <summary>The powder a row is counted under: the one typed, else the load's own.</summary>
    static string Shown(PublishedLoad r, string own) => r.Powder.Trim().Length > 0 ? r.Powder.Trim() : own;

    /// <summary>Bias and spread of the rows that ran.</summary>
    public static ManualStats Stats(IEnumerable<ManualResult> results)
    {
        var ran = results.Where(r => r.Ran).ToList();
        var dv = ran.Select(r => r.VelocityDiffMs).ToList();
        var pr = ran.Where(r => r.HasPressure).ToList();
        var dp = pr.Select(r => r.PressureDiffBar).ToList();
        return new(ran.Count, Mean(dv), Mean(ran.Select(r => r.VelocityDiffPct).ToList()), Sd(dv),
            pr.Count, Mean(dp), Mean(pr.Select(r => r.PressureDiffPct).ToList()), Sd(dp));
    }

    /// <summary>The results grouped (by powder or by cartridge, say), in name order; each group has its own bias and
    /// spread. A group's rows that did not run are in it, and counted out of its numbers.</summary>
    public static IReadOnlyList<ManualGroup> Groups(IEnumerable<ManualResult> results, Func<ManualResult, string> by) =>
        results.GroupBy(by, StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new ManualGroup(g.Key, g.ToList(), Stats(g))).ToList();

    public static double Mean(IReadOnlyList<double> v) => v.Count == 0 ? double.NaN : v.Sum() / v.Count;

    /// <summary>The sample standard deviation (n − 1); NaN under two values.</summary>
    public static double Sd(IReadOnlyList<double> v)
    {
        if (v.Count < 2) return double.NaN;
        double m = v.Sum() / v.Count;
        return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / (v.Count - 1));
    }
}
