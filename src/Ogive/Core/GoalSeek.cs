using System.Collections.Concurrent;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What the user asks the charge search to reach.</summary>
public enum SeekTarget : byte { Velocity, Pressure }

/// <summary>How a goal seek ended. Only <see cref="Reached"/> found the goal; the other outcomes with numbers show the
/// nearest the model reaches inside the limits.</summary>
public enum SeekOutcome : byte
{
    /// <summary>The model reaches the goal inside the limits.</summary>
    Reached,
    /// <summary>Not reached up to GMP's compressed-charge limit (<see cref="ChargeAtLimit.MaxLoadRatio"/>, a load ratio of
    /// 1.2): the charge at that limit is shown.</summary>
    NotInCase,
    /// <summary>The pressure ceiling comes first: what the model reaches at the ceiling is shown.</summary>
    CeilingFirst,
    /// <summary>The node lies outside the seating depths GMP takes for this load (<see cref="SeatingSeek.Toward"/> says
    /// which side): the nearest seating inside them is shown.</summary>
    OutOfRange,
    /// <summary>Passed already at the smallest charge the model gives numbers for (<see cref="LimitOutcome.AtSmallest"/>): the
    /// model can't tell where; nothing shown.</summary>
    AtSmallest,
    /// <summary>The shot starts at or above 10 % of the peak pressure, so the lead time means nothing (GMP's ComputeOBT
    /// check): nothing shown.</summary>
    ShotStart,
    /// <summary>GMP's engine refused the load: nothing shown.</summary>
    Refused,
    /// <summary>Cancelled.</summary>
    Cancelled,
}

/// <summary>Which way a node out of reach lies.</summary>
public enum SeekSide : byte { None, Shallower, Deeper }

/// <summary>A charge for a target. <see cref="Hit"/> is the charge search's own result (its row is GMP's run at the charge).</summary>
public sealed record ChargeSeek(SeekTarget Kind, double Target, double CeilingBar, SeekOutcome Outcome, LimitHit Hit)
{
    /// <summary>A charge with numbers to show (the target, or the nearest reachable).</summary>
    public bool HasNumbers => Outcome is SeekOutcome.Reached or SeekOutcome.NotInCase or SeekOutcome.CeilingFirst && Hit.HasCharge;

    /// <summary>The charge shown is more than a full case (GMP's load ratio over 1): a compressed charge, which GMP runs up to
    /// its limit of 1.2. The sheet says so beside the outcome.</summary>
    public bool Compressed => HasNumbers && Hit.Row.LoadRatio > 1;
}

/// <summary>A seating depth for a node. <see cref="Row"/> is GMP's run of the load at <see cref="SeatingM"/> (NaN numbers
/// when none is shown); <see cref="LeadMs"/> is its lead time from 10 % of peak pressure to the muzzle, the barrel time GMP
/// compares with the nodes.</summary>
public sealed record SeatingSeek(double Node, string NodeName, double NodeTimeMs, SeekOutcome Outcome, SeekSide Toward,
    double SeatingM, double OalM, BatchRow Row, double LeadMs, double LowM, double HighM, int Runs, int Excluded)
{
    public bool HasNumbers => Outcome is SeekOutcome.Reached or SeekOutcome.OutOfRange or SeekOutcome.CeilingFirst && Row.Ran;
    /// <summary>GMP's deviation ratio from the node, 1 − lead time / node time.</summary>
    public double Deviation => HasNumbers ? 1 - LeadMs / NodeTimeMs : double.NaN;
}

/// <summary>Goal seek for the open load, through GMP's own code only. The charge for a target muzzle
/// velocity or peak pressure is GMP's charge search (<see cref="ChargeAtLimit.Search"/>, "Assist ▸ Propellant mass" of
/// Gordon's Reloading Tool): the smallest charge on its 0.01 gr grid that reaches a velocity, the largest at or under a pressure, never past GMP's
/// compressed-charge limit (a load ratio of 1.2).
/// The seating depth for a barrel-time node is searched here (GMP has no such search) on the grid of the depth the user
/// sees (0.01 mm or 0.001 in), each point one plain run of GMP's engine with the copy written as the canvas writes it, and
/// compared with the node the way GMP's barrel-time window does (<see cref="Result.BulletLeadTime10Pmax"/> against
/// <see cref="Obt.Nodes"/>). Every number is a model estimate; nothing is extrapolated.</summary>
public static class GoalSeek
{
    /// <summary>Points of the first, even scan of the seating range.</summary>
    public const int ScanPoints = 48;
    /// <summary>The most grid points run one by one inside a bracket the bisection cannot halve (a refused run in it).</summary>
    const int MostDense = 400;

    // ── the charge for a target ──────────────────────────────────────────────────────────────────────────────

    /// <summary>The charge where the model reaches <paramref name="target"/> (m/s or bar) under <paramref name="ceilingBar"/>
    /// (0: no ceiling). A velocity is searched together with the ceiling, so the search stops at whichever comes first; a
    /// pressure above the ceiling is not searched past it. A pressure (target or ceiling) is never passed: the charge is the
    /// last 0.01 gr step at or under it (item 3). The load is not changed.</summary>
    public static ChargeSeek ChargeFor(XDocument load, Settings settings, SeekTarget kind, double target, double ceilingBar,
        CancellationToken ct = default)
    {
        double? ceiling = ceilingBar > 0 && double.IsFinite(ceilingBar) ? ceilingBar : null;
        if (!(target > 0) || !double.IsFinite(target))
            return new(kind, target, ceilingBar, SeekOutcome.Refused, new(LimitOutcome.Refused, double.NaN, BatchRow.Refused()));
        bool aboveCeiling = kind == SeekTarget.Pressure && ceiling is { } c0 && target > c0;
        var targets = kind == SeekTarget.Velocity
            ? new ChargeTargets(MuzzleVelocity: target, MaxPressure: ceiling)
            : new ChargeTargets(MaxPressure: aboveCeiling ? ceiling : target);
        var hit = ChargeAtLimit.Search(load, settings, targets, ct);
        var outcome = hit.Outcome switch
        {
            LimitOutcome.Cancelled => SeekOutcome.Cancelled,
            LimitOutcome.AtSmallest => SeekOutcome.AtSmallest,
            LimitOutcome.Refused => SeekOutcome.Refused,
            LimitOutcome.FullCase => SeekOutcome.NotInCase,
            _ => aboveCeiling ? SeekOutcome.CeilingFirst
                // the charge search gives the last step at or under the ceiling: short of the velocity means the ceiling came first
                : kind == SeekTarget.Velocity && !(hit.Row.VelocityMs >= target) ? SeekOutcome.CeilingFirst
                : SeekOutcome.Reached,
        };
        return new(kind, target, ceilingBar, outcome, hit);
    }

    // ── the seating depth for a node ─────────────────────────────────────────────────────────────────────────

    /// <summary>The seating depths searched (m): from GMP's own shallow limit, the smallest depth (at least 0) GMP does not
    /// note as seated very shallow, found by asking GMP's own rule (<see cref="Geometry.GuidedSeatingDepthTooSmall"/> of
    /// <see cref="Geometry.GuidedSeatingDepth"/>: the guided depth under a third of the bullet's diameter, the boat tail
    /// not counted), to the bullet's length or the case's, whichever is shorter. Deeper than the engine takes is found by
    /// running it: refused runs and runs GMP marks as too much powder for the case are left out.</summary>
    public static (double Low, double High) SeatingLimits(XDocument load)
    {
        var (w, _) = GrtLoad.Parse(load);
        double low = ShallowLimit(w.Dbul, w.gtailtype, w.gtailh);
        double high = Math.Min(w.gLen > 0 ? w.gLen : double.PositiveInfinity, w.caselen > 0 ? w.caselen : double.PositiveInfinity);
        return (low, double.IsFinite(high) ? high : low);
    }

    /// <summary>The smallest seating depth (m, at least 0) where GMP's shallow-seating note is off: GMP's rule inverted by
    /// bisection over its own functions, so its boat-tail handling (a negative tail height included) is GMP's.</summary>
    internal static double ShallowLimit(double dbul, int tailType, double tailH)
    {
        bool TooSmall(double d) => Geometry.GuidedSeatingDepthTooSmall(Geometry.GuidedSeatingDepth(d, tailType, tailH), dbul);
        if (!TooSmall(0)) return 0;
        double lo = 0, hi = Math.Max(Math.Abs(dbul), 1e-3);
        while (TooSmall(hi)) { lo = hi; hi *= 2; if (!double.IsFinite(hi) || hi > 1e3) return lo; }   // no limit in reach
        // TooSmall(lo) and not TooSmall(hi): halve until the two are neighbouring doubles
        while (true)
        {
            double mid = lo + (hi - lo) / 2;
            if (mid <= lo || mid >= hi) return hi;
            if (TooSmall(mid)) lo = mid; else hi = mid;
        }
    }

    /// <summary>The node <paramref name="number"/> of the load's barrel (its time depends on the barrel length only); null
    /// when GMP lists no such node.</summary>
    public static ObtNode? NodeOf(XDocument load, double number)
    {
        double barrel = GrtLoad.Parse(load).W.xe;
        return Obt.Nodes(barrel, 1, true).FirstOrDefault(n => n.Number == number);
    }

    /// <summary>The load with the seating depth at <paramref name="m"/>, written as the canvas writes it (the overall length
    /// follows, GMP's link). The load itself when that is its own depth: written back, a length can come back one bit off.</summary>
    public static XDocument AtSeating(XDocument load, double m) =>
        Math.Abs(m - LadderSweep.OwnValue(load, LadderAxis.SeatingDepth)) <= 1e-12 ? load : LadderSweep.At(load, LadderAxis.SeatingDepth, m);

    sealed record Point(long K, double M, Simulation? Sim, BatchRow Row, bool Usable, bool UsableNoCeiling)
    {
        public double Lead => Sim?.Result.BulletLeadTime10Pmax ?? double.NaN;   // == Row.LeadTimeMs where Usable
        public static Point Refused(long k, double m) => new(k, m, null, BatchRow.Refused(), false, false);
    }

    /// <summary>The seating depth on the user's grid (<paramref name="unit"/>'s own decimals) whose lead time lands nearest
    /// node <paramref name="node"/>, among depths inside <see cref="SeatingLimits"/> where the engine gives numbers, GMP
    /// does not mark too much powder, the lead time means something and the peak pressure stays under
    /// <paramref name="ceilingBar"/> (0: no ceiling). The charge stays the load's. Where the lead time crosses the node more
    /// than once, the crossing nearest the load's own depth is taken. With no crossing, the nearest seating inside the
    /// limits is given and the outcome says why. <paramref name="progress"/> gets (runs done, runs expected).</summary>
    public static SeatingSeek SeatingFor(XDocument load, Settings settings, double node, double ceilingBar, UnitDef unit,
        int workers = 0, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        var (low, high) = SeatingLimits(load);
        SeatingSeek None(SeekOutcome why, string name = "", double time = double.NaN, int runs = 0, int excluded = 0, SeekSide side = SeekSide.None) =>
            new(node, name, time, why, side, double.NaN, double.NaN, BatchRow.Refused(), double.NaN, low, high, runs, excluded);
        if (ct.IsCancellationRequested) return None(SeekOutcome.Cancelled);
        if (NodeOf(load, node) is not { } n) return None(SeekOutcome.Refused);
        double target = n.Time;
        try
        {
            var plain = LadderSweep.Pinned(load, Batch.Plain(settings, ct));
            double own = LadderSweep.OwnValue(load, LadderAxis.SeatingDepth);
            var asIs = Simulation.Run(load, plain);
            if (!asIs.HasNumbers) return None(SeekOutcome.Refused, n.Name, target);
            if (asIs.ShotStartBar >= 0.1 * asIs.Result.MaxPressure) return None(SeekOutcome.ShotStart, n.Name, target);
            // the grid of the shown depth
            double grid = Math.Pow(10, -Math.Clamp(unit.Decimals, 0, 6));
            long kLo = (long)Math.Ceiling(unit.FromBase(low) / grid - 1e-9), kHi = (long)Math.Floor(unit.FromBase(high) / grid + 1e-9);
            if (kLo < 1) kLo = 1;
            if (kHi < kLo) return None(SeekOutcome.Refused, n.Name, target);
            double ValueOf(long k) => unit.ToBase(Math.Round(k * grid, Math.Clamp(unit.Decimals, 0, 6)));
            double ceiling = ceilingBar > 0 && double.IsFinite(ceilingBar) ? ceilingBar : double.PositiveInfinity;
            var cache = new ConcurrentDictionary<long, Point>();
            // runs expected: the scan, then a bisection of one scan step
            int done = 0, expected = (int)Math.Min(kHi - kLo + 1, ScanPoints) + 1 + (int)Math.Ceiling(Math.Log2((kHi - kLo) / (double)ScanPoints + 2));
            Point Eval(long k) => cache.GetOrAdd(k, kk =>
            {
                ct.ThrowIfCancellationRequested();
                double m = ValueOf(kk);
                Simulation sim;
                try { sim = Simulation.Run(AtSeating(load, m), plain); }
                catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
                {
                    Interlocked.Increment(ref done);
                    return Point.Refused(kk, m);
                }
                var row = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar);
                // the lead time GMP's node table is compared against, by the one rule the trade-off chart uses too
                bool meaningful = row.Ran && !row.ChargeTooHigh && !sim.Result.GuidedSeatingDepthTooSmall && double.IsFinite(row.LeadTimeMs);
                int d = Interlocked.Increment(ref done);
                progress?.Invoke(d, Math.Max(d, expected));
                return new Point(kk, m, sim, row, meaningful && row.PressureBar < ceiling, meaningful);
            });
            Point[] EvalAll(IReadOnlyList<long> ks) => Batch.Map(ks, Eval, (k, _) => Point.Refused(k, ValueOf(k)), workers, null, ct);
            // the first, even scan, with the load's own depth among the points when it is inside
            var scan = new SortedSet<long>();
            long span = kHi - kLo;
            int count = (int)Math.Min(span + 1, ScanPoints);
            for (int i = 0; i < count; i++) scan.Add(count == 1 ? kLo : kLo + (long)Math.Round(span * (double)i / (count - 1)));
            long kOwn = (long)Math.Round(unit.FromBase(own) / grid);
            if (kOwn >= kLo && kOwn <= kHi) scan.Add(kOwn);
            var points = EvalAll(scan.ToList()).OrderBy(p => p.K).ToList();
            double F(Point p) => p.Lead - target;

            // brackets: neighbouring usable points (refused ones between them skipped) whose lead times lie either side of the node
            List<(Point A, Point B)> Brackets(Func<Point, bool> usable)
            {
                var use = points.Where(usable).ToList();
                var list = new List<(Point, Point)>();
                for (int i = 0; i + 1 < use.Count; i++)
                    if (Math.Sign(F(use[i])) != Math.Sign(F(use[i + 1])) || F(use[i]) == 0) list.Add((use[i], use[i + 1]));
                if (use.Count > 0 && F(use[^1]) == 0) list.Add((use[^1], use[^1]));
                return list;
            }
            var brackets = Brackets(p => p.Usable);
            int Excluded() => cache.Values.Count(p => !p.Usable);
            if (brackets.Count > 0)
            {
                var (a, b) = brackets.MinBy(br => Math.Abs((br.A.M + br.B.M) / 2 - own));
                // bisection on the grid while both ends stay usable
                while (b.K - a.K > 1)
                {
                    var mid = Eval((a.K + b.K) / 2);
                    if (!mid.Usable)
                    {
                        // a refused or excluded run inside: every grid point of the bracket, and the nearest usable one
                        if (b.K - a.K - 1 <= MostDense)
                        {
                            var all = EvalAll(Enumerable.Range(0, (int)(b.K - a.K - 1)).Select(i => a.K + 1 + i).ToList());
                            var best = all.Append(a).Append(b).Where(p => p.Usable).MinBy(p => (Math.Abs(F(p)), Math.Abs(p.M - own)))!;
                            return Found(best, SeekOutcome.Reached);
                        }
                        break;
                    }
                    if (F(mid) == 0) { a = b = mid; break; }
                    if (Math.Sign(F(mid)) == Math.Sign(F(a))) a = mid; else b = mid;
                }
                var pick = Math.Abs(F(a)) < Math.Abs(F(b)) ? a
                    : Math.Abs(F(b)) < Math.Abs(F(a)) ? b
                    : Math.Abs(a.M - own) <= Math.Abs(b.M - own) ? a : b;
                return Found(pick, SeekOutcome.Reached);
            }
            // no crossing inside the limits: say why, and give the nearest usable seating
            var usable = points.Where(p => p.Usable).ToList();
            if (cache.Values.All(p => !p.Row.Ran)) return None(SeekOutcome.Refused, n.Name, target, cache.Count, Excluded());
            bool pastCeiling = Brackets(p => p.UsableNoCeiling).Count > 0;
            if (usable.Count == 0)
                return None(pastCeiling || cache.Values.Any(p => p.UsableNoCeiling) ? SeekOutcome.CeilingFirst : SeekOutcome.Refused,
                    n.Name, target, cache.Count, Excluded());
            var nearest = usable.MinBy(p => (Math.Abs(F(p)), Math.Abs(p.M - own)))!;
            if (pastCeiling) return Found(nearest, SeekOutcome.CeilingFirst);
            var side = ReferenceEquals(nearest, usable[0]) ? SeekSide.Shallower : ReferenceEquals(nearest, usable[^1]) ? SeekSide.Deeper : SeekSide.None;
            return Found(nearest, SeekOutcome.OutOfRange, side);

            SeatingSeek Found(Point p, SeekOutcome outcome, SeekSide toward = SeekSide.None)
            {
                double oal = LoadEdit.GetBase(new LoadDocument(new XDocument(AtSeating(load, p.M))), Fields.Oal);
                return new(node, n.Name, target, outcome, toward, p.M, oal, p.Row, p.Lead, low, high, cache.Count, Excluded());
            }
        }
        catch (OperationCanceledException) { return None(SeekOutcome.Cancelled, n.Name, target); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("seeking a seating depth for a node", e);
            return None(SeekOutcome.Refused, n.Name, target);
        }
    }

    // ── opening a result ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A new load from a result: a copy of the original with the charge (kg) or the seating depth (m) changed as the
    /// canvas changes them, its chronograph series and groups left out (they were shot with the original). Never the
    /// original itself.</summary>
    public static LoadDocument NewLoad(XDocument load, double? chargeKg = null, double? seatingM = null)
    {
        var xml = new XDocument(seatingM is { } m ? AtSeating(load, m) : load);
        xml.Root?.Element("InnerBallistikInput")?.Elements().Where(e => e.Name.LocalName.Equals("appendix", StringComparison.OrdinalIgnoreCase))
            .Elements().Where(e => e.Name.LocalName.ToLowerInvariant() is "measurement" or "shotgroup").Remove();
        var doc = new LoadDocument(xml);
        if (chargeKg is { } kg) LoadEdit.SetBase(doc, Fields.Charge, kg);
        return doc;
    }
}
