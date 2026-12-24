using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Tests;

/// <summary>Goal seek. The charge for a target is GMP's charge search, checked against a hand
/// bisection over GMP's engine on its 0.01 gr grid; the seating for a node lands on the node to the last digit GMP shows,
/// checked against GMP's own run at the depth found; out-of-reach goals say which limit and show only what the model
/// ran; a search is cancelled cleanly; each input is one undo step; a result opens as a new load and the open one is
/// never changed.</summary>
public class Round16SeekTests
{
    static int _copies;
    static LoadSession OpenCopy(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("seek-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static XDocument Xml(string name) => XDocument.Load(GmpLoads.Path_(name));
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;
    static string Shown(double ms) => ms.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>A hand bisection over GMP's engine on the 0.01 gr grid: the smallest grid charge whose value (velocity of a
    /// run with numbers, or peak pressure of one) reaches <paramref name="target"/>.</summary>
    static double HandBisection(XDocument load, Func<BatchRow, double> value, double target)
    {
        double step = ChargeSearch.StepKg;
        double V(long i) { var row = BatchRow.Of(ChargeSearch.Trial(load, new Settings(), i * step), i * step); return row.Ran ? value(row) : 0; }
        long hi = (long)Math.Ceiling(Kg(load) / step), lo = (long)Math.Floor(Kg(load) * 0.6 / step);
        Assert.True(V(lo) < target, "the low end is under the target");
        Assert.True(V(hi) >= target, "the high end reaches it");
        while (hi - lo > 1)
        {
            long mid = (lo + hi) / 2;
            if (V(mid) >= target) hi = mid; else lo = mid;
        }
        return hi * step;
    }

    /// <summary>(3): the largest grid charge whose value is at or under <paramref name="target"/> (a
    /// pressure is never passed).</summary>
    static double HandUnder(XDocument load, Func<BatchRow, double> value, double target)
    {
        double first = HandBisection(load, value, target);
        var row = BatchRow.Of(ChargeSearch.Trial(load, new Settings(), first), first);
        return value(row) > target ? first - ChargeSearch.StepKg : first;
    }

    // ── the charge for a target ──────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_charge_for_a_velocity_or_a_pressure_is_the_hand_bisection_over_GMPs_engine(string name)
    {
        var xml = Xml(name);
        var gmp = Interior.Run(xml, new Settings());
        // a velocity, under a ceiling it does not reach
        double v = gmp.MuzzleVelocity * 0.98;
        var byV = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Velocity, v, gmp.MaxPressure * 1.2, Ct);
        Assert.Equal(SeekOutcome.Reached, byV.Outcome);
        Assert.True(byV.HasNumbers);
        double handV = HandBisection(xml, r => r.VelocityMs, v);
        Assert.True(Math.Abs(byV.Hit.ChargeKg - handV) < ChargeSearch.StepKg / 2, $"{name}: {byV.Hit.ChargeKg} vs {handV}");
        Assert.True(byV.Hit.Row.VelocityMs >= v);
        Assert.True(BatchRow.Of(ChargeSearch.Trial(xml, new Settings(), byV.Hit.ChargeKg - ChargeSearch.StepKg), 0).VelocityMs < v);
        // the row is GMP's own run at the charge found
        var at = ChargeSearch.Trial(xml, new Settings(), byV.Hit.ChargeKg);
        Assert.Equal(at.MuzzleVelocity, byV.Hit.Row.VelocityMs);
        Assert.Equal(at.MaxPressure, byV.Hit.Row.PressureBar);
        Assert.Equal(at.LoadRatio, byV.Hit.Row.LoadRatio);
        // a pressure, with no ceiling
        double p = gmp.MaxPressure * 0.96;
        var byP = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, p, 0, Ct);
        Assert.Equal(SeekOutcome.Reached, byP.Outcome);
        double handP = HandUnder(xml, r => r.PressureBar, p);
        Assert.True(Math.Abs(byP.Hit.ChargeKg - handP) < ChargeSearch.StepKg / 2, $"{name}: {byP.Hit.ChargeKg} vs {handP}");
        // (3): the last step at or under the pressure, the next one past it
        Assert.True(byP.Hit.Row.PressureBar <= p);
        Assert.True(ChargeSearch.Trial(xml, new Settings(), byP.Hit.ChargeKg + ChargeSearch.StepKg).MaxPressure > p);
        Assert.Equal(ChargeSearch.Trial(xml, new Settings(), byP.Hit.ChargeKg).MaxPressure, byP.Hit.Row.PressureBar);
        // the open load is not changed
        Assert.Equal(Xml(name).ToString(), xml.ToString());
    }

    [Fact]
    public void A_target_out_of_reach_says_which_limit_and_shows_the_nearest_the_model_reaches()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var gmp = Interior.Run(xml, new Settings());
        // not reached up to GMP's compressed-charge limit (a load ratio of 1.2): shown at that limit, a velocity and a pressure
        var fast = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Velocity, 2000, 0, Ct);
        Assert.Equal(SeekOutcome.NotInCase, fast.Outcome);
        Assert.True(fast.HasNumbers);
        Assert.True(fast.Hit.Row.LoadRatio is > 1.19 and <= ChargeAtLimit.MaxLoadRatio && fast.Hit.Row.VelocityMs < 2000, $"{fast.Hit.Row.LoadRatio}");
        Assert.True(fast.Compressed);
        Assert.True(ChargeSearch.Trial(xml, new Settings(), fast.Hit.ChargeKg + ChargeSearch.StepKg).PropellantChargeTooHigh);
        var high = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, 100_000, 0, Ct);
        Assert.Equal(SeekOutcome.NotInCase, high.Outcome);
        Assert.True(high.Hit.Row.PressureBar < 100_000);
        Assert.Equal(fast.Hit.ChargeKg, high.Hit.ChargeKg);
        // the ceiling comes first: shown at the ceiling, the velocity reached under it
        double ceiling = gmp.MaxPressure;
        var past = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Velocity, gmp.MuzzleVelocity * 1.10, ceiling, Ct);
        Assert.Equal(SeekOutcome.CeilingFirst, past.Outcome);
        Assert.True(past.HasNumbers);
        Assert.True(past.Hit.Row.PressureBar <= ceiling && past.Hit.Row.VelocityMs < gmp.MuzzleVelocity * 1.10);
        Assert.True(Math.Abs(past.Hit.ChargeKg - HandUnder(xml, r => r.PressureBar, ceiling)) < ChargeSearch.StepKg / 2);
        // a pressure above the ceiling is not searched past it
        var above = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, ceiling * 1.2, ceiling * 0.95, Ct);
        Assert.Equal(SeekOutcome.CeilingFirst, above.Outcome);
        Assert.True(Math.Abs(above.Hit.ChargeKg - HandUnder(xml, r => r.PressureBar, ceiling * 0.95)) < ChargeSearch.StepKg / 2);
        Assert.True(above.Hit.Row.PressureBar <= ceiling * 0.95);
        // no target: refused, nothing made up
        var none = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Velocity, 0, ceiling, Ct);
        Assert.Equal(SeekOutcome.Refused, none.Outcome);
        Assert.False(none.HasNumbers);
        var nan = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, double.NaN, ceiling, Ct);
        Assert.False(nan.HasNumbers);
    }

    /// <summary>The 6.5 CM example raised to a load ratio of about 1.06, a compressed charge GMP runs with
    /// no flag. The explorer runs to GMP's compressed-charge limit (1.2), not the full case: the load's own velocity and its
    /// own peak pressure are found at its own charge (on GMP's 0.01 gr grid), the charge is said to be compressed, and a
    /// ceiling 2 % over its own pressure is reached, not "below it at the limit".</summary>
    [Fact]
    public async Task A_compressed_load_finds_its_own_charge_and_a_ceiling_just_over_its_pressure_is_reached()
    {
        var plain = Xml(GmpLoads.Examples[0]);
        var doc = new LoadDocument(new XDocument(plain));
        double ratio = Interior.Run(plain, new Settings()).LoadRatio;
        // on GMP's 0.01 gr grid, so its own charge is one GMP's search can find
        LoadEdit.SetBase(doc, Fields.Charge, Math.Round(Kg(plain) * 1.06 / ratio / ChargeSearch.StepKg) * ChargeSearch.StepKg);
        var xml = doc.Snapshot();
        double own = Kg(xml);
        var gmp = Interior.Run(xml, new Settings());
        Assert.True(BatchRow.Of(gmp, own).Ran && !gmp.PropellantChargeTooHigh);
        Assert.InRange(gmp.LoadRatio, 1.05, 1.07);
        // the charge for its own velocity (under a ceiling it does not reach) and for its own peak pressure
        var byV = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Velocity, gmp.MuzzleVelocity, gmp.MaxPressure * 1.2, Ct);
        var byP = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, gmp.MaxPressure, 0, Ct);
        foreach (var hit in new[] { byV, byP })
        {
            Assert.Equal(SeekOutcome.Reached, hit.Outcome);
            Assert.True(hit.HasNumbers && hit.Compressed);
            // the grid charge for the load's own number: its own charge, or the grid step next to it
            Assert.True(Math.Abs(hit.Hit.ChargeKg - own) <= ChargeSearch.StepKg * (1 + 1e-9), $"{hit.Hit.ChargeKg / ChargeSearch.StepKg} vs {own / ChargeSearch.StepKg} ({hit.Outcome})");
            Assert.True(hit.Hit.Row.LoadRatio > 1);
        }
        Assert.True(byV.Hit.Row.VelocityMs >= gmp.MuzzleVelocity);
        Assert.True(byP.Hit.Row.PressureBar <= gmp.MaxPressure);   // (3): never past it
        // the finder at a ceiling 2 % over the load's own pressure: reached, past its own charge
        double ceiling = gmp.MaxPressure * 1.02;
        var at = ChargeAtLimit.Find(xml, new Settings(), ceiling, Ct);
        Assert.Equal(LimitOutcome.Reached, at.Outcome);
        Assert.True(at.ChargeKg > own && at.Row.PressureBar <= ceiling && at.Row.LoadRatio < ChargeAtLimit.MaxLoadRatio);
        var run = PowderFinder.Run(xml, new Settings(), [SynthSheetTests.Powder(doc, "Own")], new FinderOptions(ceiling), ct: Ct);
        Assert.Equal(1, run.Reached);
        Assert.Equal(0, run.FullCase);
        // the sheet says the charge is compressed, with the fill as its Case fill cell shows it
        using var sheet = new Sheet(OpenCopy());
        LoadEdit.SetBase(sheet.Load!.Doc, Fields.Charge, own);
        sheet.Vm.CeilingText = Typed(Math.Ceiling(gmp.MaxPressure * 1.2));   // a ceiling the charge stays under
        sheet.Vm.SeekTargetText = Typed(Math.Floor(gmp.MuzzleVelocity));
        await sheet.Vm.FindCharge();
        Assert.True(sheet.Vm.ChargeResult!.Compressed, $"{sheet.Vm.ChargeResult.Outcome} {sheet.Vm.ChargeResult.Hit.Row.LoadRatio}");
        Assert.Contains(Loc.F("Explorer.Seek.Compressed", sheet.Vm.ChargeFill), sheet.Vm.ChargeOutcome);
        // the load's own charge seeking a velocity well under it: not compressed, nothing said
        sheet.Vm.SeekTargetText = Typed(Math.Round(gmp.MuzzleVelocity * 0.9));
        await sheet.Vm.FindCharge();
        Assert.False(sheet.Vm.ChargeResult!.Compressed);
        Assert.DoesNotContain(Loc.F("Explorer.Seek.Compressed", sheet.Vm.ChargeFill), sheet.Vm.ChargeOutcome);
    }

    /// <summary>Review N1: the shallow seating limit is GMP's own rule (Geometry.GuidedSeatingDepthTooSmall of
    /// GuidedSeatingDepth), asked rather than copied: GMP flags just under it and not at it, for flat and boat-tail bases.</summary>
    [Theory]
    [InlineData(0.00672, 0, 0.0)]
    [InlineData(0.00672, 2, 0.0012)]
    [InlineData(0.00782, 2, 0.0)]
    [InlineData(0.00782, 1, 0.003)]
    public void The_shallow_seating_limit_is_GMPs_own_rule(double dbul, int tail, double tailH)
    {
        bool TooSmall(double d) => Geometry.GuidedSeatingDepthTooSmall(Geometry.GuidedSeatingDepth(d, tail, tailH), dbul);
        double low = GoalSeek.ShallowLimit(dbul, tail, tailH);
        Assert.False(TooSmall(low));
        Assert.True(TooSmall(low - 1e-9));
        Assert.Equal(dbul / 3 + (tail == 2 ? tailH : 0), low, 12);
        // and the load's limits use it
        var xml = Xml(GmpLoads.Examples[0]);
        var (w, _) = GrtLoad.Parse(xml);
        Assert.Equal(GoalSeek.ShallowLimit(w.Dbul, w.gtailtype, w.gtailh), GoalSeek.SeatingLimits(xml).Low);
    }

    // ── the seating for a node ───────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string, string> NodeRows()
    {
        var rows = new TheoryData<string, string>();
        foreach (var name in GmpLoads.Examples) { rows.Add(name, "mm"); rows.Add(name, "in"); }
        return rows;
    }

    static UnitDef UnitOf(string symbol) => symbol == "mm" ? UnitCatalog.Millimetre : UnitCatalog.Inch;

    [Theory]
    [MemberData(nameof(NodeRows))]
    public void The_seating_for_a_node_lands_on_it_to_the_last_digit_GMP_shows(string name, string unitSymbol)
    {
        var xml = Xml(name);
        var unit = UnitOf(unitSymbol);
        var sim = Simulation.Run(xml, new Settings());
        var timing = BarrelTiming.Of(sim);
        var node = timing.Nearest!.Node;
        double ceiling = sim.MaxAllowedBar;
        Assert.True(ceiling > 0);
        var r = GoalSeek.SeatingFor(xml, new Settings(), node.Number, ceiling, unit, ct: Ct);
        Assert.Equal(SeekOutcome.Reached, r.Outcome);
        Assert.True(r.HasNumbers);
        // the node's time is GMP's for the barrel
        Assert.Equal(Obt.Nodes(sim.BarrelLengthM, sim.Result.BulletLeadTime10Pmax, true).Single(n => n.Number == node.Number).Time, r.NodeTimeMs);
        Assert.Equal(node.Name, r.NodeName);
        // a depth on the grid the user sees, inside GMP's limits
        double shown = unit.FromBase(r.SeatingM);
        Assert.Equal(Math.Round(shown, unit.Decimals), shown, 9);
        Assert.InRange(r.SeatingM, r.LowM - 1e-12, r.HighM + 1e-12);
        // GMP's own run at the depth found, written as the canvas writes it: the same barrel time to the last digit shown
        var at = GoalSeek.AtSeating(xml, r.SeatingM);
        var gmp = Interior.Run(at, new Settings());
        Assert.Equal(Shown(gmp.BulletLeadTime10Pmax), Shown(r.LeadMs));
        Assert.Equal(gmp.BulletLeadTime10Pmax, r.LeadMs);
        Assert.Equal(gmp.MuzzleVelocity, r.Row.VelocityMs);
        Assert.Equal(gmp.MaxPressure, r.Row.PressureBar);
        Assert.True(gmp.MaxPressure < ceiling);
        Assert.Equal(LoadEdit.GetBase(new LoadDocument(new XDocument(at)), Fields.SeatingDepth), r.SeatingM, 12);
        Assert.Equal(LoadEdit.GetBase(new LoadDocument(new XDocument(at)), Fields.Oal), r.OalM, 12);
        // the node crosses here: no neighbour on the grid is nearer to it
        double step = unit.ToBase(Math.Pow(10, -unit.Decimals));
        foreach (double m in new[] { r.SeatingM - step, r.SeatingM + step })
        {
            var near = Interior.Run(GoalSeek.AtSeating(xml, unit.ToBase(Math.Round(unit.FromBase(m), unit.Decimals))), new Settings());
            Assert.True(Math.Abs(near.BulletLeadTime10Pmax - node.Time) >= Math.Abs(r.LeadMs - node.Time),
                $"{name} {unitSymbol}: {Shown(near.BulletLeadTime10Pmax)} vs {Shown(r.LeadMs)} for {Shown(node.Time)}");
        }
        // the charge stays the load's
        Assert.Equal(Kg(xml), r.Row.ChargeKg, 12);
        Assert.Equal(Xml(name).ToString(), xml.ToString());
    }

    [Fact]
    public void A_node_out_of_reach_says_which_way_and_shows_only_runs_the_model_made()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var sim = Simulation.Run(xml, new Settings());
        var nearest = BarrelTiming.Of(sim).Nearest!.Node.Number;
        // a slower node would need the bullet out further than GMP's shallow limit
        var slow = GoalSeek.SeatingFor(xml, new Settings(), nearest + 1, sim.MaxAllowedBar, UnitCatalog.Millimetre, ct: Ct);
        Assert.Equal(SeekOutcome.OutOfRange, slow.Outcome);
        Assert.Equal(SeekSide.Shallower, slow.Toward);
        Assert.True(slow.HasNumbers);
        Assert.Equal(slow.LowM, slow.SeatingM, 4);
        var gmp = Interior.Run(GoalSeek.AtSeating(xml, slow.SeatingM), new Settings());
        Assert.Equal(gmp.BulletLeadTime10Pmax, slow.LeadMs);
        Assert.False(gmp.GuidedSeatingDepthTooSmall);
        // the shallow limit is GMP's own: just under it GMP notes the bullet is seated very shallow
        Assert.True(Interior.Run(GoalSeek.AtSeating(xml, slow.LowM - 0.0001), new Settings()).GuidedSeatingDepthTooSmall);
        // a quicker node is reached only past the ceiling: the nearest depth under it is shown
        var quick = GoalSeek.SeatingFor(xml, new Settings(), nearest - 1.5, sim.MaxAllowedBar, UnitCatalog.Millimetre, ct: Ct);
        Assert.Equal(SeekOutcome.CeilingFirst, quick.Outcome);
        Assert.True(quick.HasNumbers);
        Assert.True(quick.Row.PressureBar < sim.MaxAllowedBar);
        Assert.True(quick.Excluded > 0 && quick.Excluded < quick.Runs);
        // with no ceiling at all, the same node is reached
        var free = GoalSeek.SeatingFor(xml, new Settings(), nearest - 1.5, 0, UnitCatalog.Millimetre, ct: Ct);
        Assert.True(free.Outcome is SeekOutcome.Reached or SeekOutcome.OutOfRange, free.Outcome.ToString());
        // a ceiling under the load's own pressure at every depth: nothing shown
        var under = GoalSeek.SeatingFor(xml, new Settings(), nearest, 500, UnitCatalog.Millimetre, ct: Ct);
        Assert.Equal(SeekOutcome.CeilingFirst, under.Outcome);
        Assert.False(under.HasNumbers);
        Assert.True(double.IsNaN(under.SeatingM) && double.IsNaN(under.LeadMs));
        // a node GMP does not list: refused
        var odd = GoalSeek.SeatingFor(xml, new Settings(), 99, sim.MaxAllowedBar, UnitCatalog.Millimetre, ct: Ct);
        Assert.Equal(SeekOutcome.Refused, odd.Outcome);
        Assert.False(odd.HasNumbers);
    }

    [Fact]
    public void A_shot_starting_above_a_tenth_of_peak_pressure_gives_no_seating()
    {
        using var session = OpenCopy();
        // GMP's shot-start pressure raised past 10 % of the peak
        var doc = new LoadDocument(session.Doc.Snapshot());
        double peak = Interior.Run(doc.Snapshot(), new Settings()).MaxPressure;
        LoadEdit.SetBase(doc, Fields.StartPressure, peak * 0.2);
        var sim = Simulation.Run(doc.Snapshot(), new Settings());
        Assert.True(!sim.HasNumbers || BarrelTiming.Of(sim).ShotStartTooHigh);
        var r = GoalSeek.SeatingFor(doc.Snapshot(), new Settings(), 4, 0, UnitCatalog.Millimetre, ct: Ct);
        Assert.True(r.Outcome is SeekOutcome.ShotStart or SeekOutcome.Refused, r.Outcome.ToString());
        Assert.False(r.HasNumbers);
    }

    [Fact]
    public void A_search_cancelled_before_or_while_it_runs_gives_nothing()
    {
        var xml = Xml(GmpLoads.Examples[1]);
        var gone = new CancellationToken(true);
        var c = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, 3500, 0, gone);
        Assert.Equal(SeekOutcome.Cancelled, c.Outcome);
        Assert.False(c.HasNumbers);
        var s = GoalSeek.SeatingFor(xml, new Settings(), 4.5, 4000, UnitCatalog.Millimetre, ct: gone);
        Assert.Equal(SeekOutcome.Cancelled, s.Outcome);
        Assert.False(s.HasNumbers);
        // cancelled after a few runs
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int seen = 0;
        var mid = GoalSeek.SeatingFor(xml, new Settings(), 4.5, 4000, UnitCatalog.Millimetre, workers: 1,
            progress: (done, _) => { if (Interlocked.Increment(ref seen) == 3) cts.Cancel(); }, ct: cts.Token);
        Assert.Equal(SeekOutcome.Cancelled, mid.Outcome);
        Assert.False(mid.HasNumbers);
        Assert.True(seen < GoalSeek.ScanPoints, $"{seen} runs");
    }

    // ── the new load ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_result_is_a_new_load_and_the_original_is_not_changed()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        string before = xml.ToString();
        var c = GoalSeek.ChargeFor(xml, new Settings(), SeekTarget.Pressure, 3800, 0, Ct);
        var byCharge = GoalSeek.NewLoad(xml, chargeKg: c.Hit.ChargeKg);
        Assert.Equal(c.Hit.ChargeKg, LoadEdit.GetBase(byCharge, Fields.Charge), 12);
        var run = Interior.Run(byCharge.Snapshot(), new Settings());
        Assert.Equal(c.Hit.Row.PressureBar, run.MaxPressure);
        Assert.Equal(c.Hit.Row.VelocityMs, run.MuzzleVelocity);
        var sim = Simulation.Run(xml, new Settings());
        var s = GoalSeek.SeatingFor(xml, new Settings(), BarrelTiming.Of(sim).Nearest!.Node.Number, sim.MaxAllowedBar, UnitCatalog.Millimetre, ct: Ct);
        var bySeating = GoalSeek.NewLoad(xml, seatingM: s.SeatingM);
        Assert.Equal(s.SeatingM, LoadEdit.GetBase(bySeating, Fields.SeatingDepth), 12);
        Assert.Equal(s.OalM, LoadEdit.GetBase(bySeating, Fields.Oal), 12);
        Assert.Equal(s.LeadMs, Interior.Run(bySeating.Snapshot(), new Settings()).BulletLeadTime10Pmax);
        Assert.Equal(before, xml.ToString());
        // no chronograph series or groups go with it
        foreach (var doc in new[] { byCharge, bySeating })
            Assert.DoesNotContain(doc.Snapshot().Descendants(), e => e.Name.LocalName.ToLowerInvariant() is "measurement" or "shotgroup");
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly ExplorerViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, UnitSet? units = null)
        {
            Load = load;
            Store = new SideStore(TestHome.NewFolder("seek-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PowderRows = () => [];
            Vm.RunWork = work => Task.FromResult(work());
            Vm.SeekWork = work => Task.FromResult(work());
            Vm.Open(units ?? UnitSet.Metric);
            Vm.ChooseTab(Vm.Tabs[1]);
        }
        public ExplorerSeek? Stored => SideStore.ReadOne(ExplorerStore.Kind, Store.PathOf(ExplorerStore.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? ExplorerStore.LoadOf(f, link)?.Seek : null;
        public void Dispose() => Load?.Dispose();
    }

    static string Typed(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    [Fact]
    public void The_goal_seek_region_is_shown_and_says_every_number_is_a_model_estimate()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.HasSeek);
        Assert.True(vm.Tabs[1].Shown);
        Assert.True(vm.IsSeekTab);
        Assert.True(vm.CanSeek);
        Assert.NotEmpty(vm.SeekNodes);
        Assert.Single(vm.SeekNodes, n => n.Nearest);
        Assert.True(vm.SeekNodePick!.Nearest);   // none picked: the load's nearest
        Assert.Contains(Loc.T("Explorer.ModelEstimate").ToLowerInvariant(), vm.NodesNote.ToLowerInvariant());
        Assert.All(vm.SeekNodes, n => Assert.Matches(@"\d\.\d{4} ms", n.Text));
        Assert.Contains("0.01 mm", vm.SeatingToleranceText);
        vm.SetUnits(UnitSet.Imperial);
        Assert.Contains("0.001 in", vm.SeatingToleranceText);
        foreach (var key in new[] { "Explorer.Seek.NotALoad", "Explorer.Seek.NotAdvice", "Explorer.Seek.Intro" })
        {
            string text = Loc.T(key).ToLowerInvariant();
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "cup" }) Assert.DoesNotContain(word, text);
        }
        Assert.Contains("not a load to use", Loc.T("Explorer.Seek.NotALoad"));
        Assert.Contains("work up from a start charge", Loc.T("Explorer.Seek.NotALoad"));
    }

    [Fact]
    public async Task The_charge_for_a_target_shows_in_the_sheet_and_opens_as_a_new_load()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        var gmp = Interior.Run(sheet.Load.Doc.Snapshot(), new Settings());
        double v = Math.Round(gmp.MuzzleVelocity * 0.98);
        vm.SeekTargetText = Typed(v);
        await vm.FindCharge();
        Assert.Equal(v, sheet.Stored!.Velocity);   // the target was written first
        var r = vm.ChargeResult!;
        Assert.Equal(SeekOutcome.Reached, r.Outcome);
        Assert.Equal(vm.Ceiling(out _), r.CeilingBar);
        Assert.True(vm.HasChargeResult && vm.ChargeHasNumbers);
        Assert.Contains(Format.Pressure(r.Hit.Row.PressureBar, UnitSet.Metric), vm.ChargePressure);
        Assert.Contains("bar", vm.ChargePressure);
        Assert.Contains(vm.CeilingSourcePlain, vm.ChargeOutcome);
        Assert.Contains(Loc.T("Explorer.ModelEstimate").ToLowerInvariant(), vm.ChargeSpoken.ToLowerInvariant());
        Assert.Contains(vm.ChargeSpoken, sheet.Said);
        // opens as a new load; the open load is not changed
        LoadDocument? opened = null;
        string? title = null;
        vm.OpenLoad = (doc, t) => { opened = doc; title = t; };
        vm.OpenCharge();
        Assert.NotNull(opened);
        Assert.Equal(LoadLinks.IdentityOf(sheet.Load).Powder, title);
        Assert.Equal(r.Hit.ChargeKg, LoadEdit.GetBase(opened!, Fields.Charge), 12);
        Assert.Equal(r.Hit.Row.VelocityMs, Interior.Run(opened!.Snapshot(), new Settings()).MuzzleVelocity);
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        Assert.False(sheet.Load.Changed);
        // a pressure target in psi
        vm.SetUnits(UnitSet.Imperial);
        vm.SeekPressure();
        Assert.True(vm.SeekByPressure);
        Assert.Equal("psi", vm.SeekTargetUnit);
        Assert.Equal("", vm.SeekTargetText);
        vm.SeekTargetText = "50000";
        await vm.FindCharge();
        Assert.Equal(SeekOutcome.Reached, vm.ChargeResult!.Outcome);
        Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).ToBase(50000), vm.ChargeResult.Target, 6);
        Assert.Contains("psi", vm.ChargePressure);
        Assert.DoesNotContain("CUP", vm.ChargePressure + vm.ChargeOutcome + vm.ChargeHeader);
    }

    [Fact]
    public async Task An_unreachable_target_in_the_sheet_says_which_limit()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekTargetText = "1900";
        await vm.FindCharge();
        var r = vm.ChargeResult!;
        Assert.True(r.Outcome is SeekOutcome.CeilingFirst or SeekOutcome.NotInCase);
        Assert.True(vm.ChargeHasNumbers);
        string expected = r.Outcome == SeekOutcome.CeilingFirst
            ? Loc.F("Explorer.Seek.CeilingFirst", "§", "§").Split('§')[0]
            : Loc.F("Explorer.Seek.ChargeNotInCase", "§").Split('§')[0];
        Assert.StartsWith(expected, vm.ChargeOutcome);
        // the seating for a node past the shallow limit
        vm.SeekNodePick = vm.SeekNodes.First(n => n.Number == vm.SeekNodes.Single(x => x.Nearest).Number + 1);
        await vm.FindSeating();
        Assert.Equal(SeekOutcome.OutOfRange, vm.SeatingResult!.Outcome);
        Assert.StartsWith(Loc.F("Explorer.Seek.NeedsShallower", "§").Split('§')[0], vm.SeatingOutcome);
        // no target typed: nothing runs, and it says so
        vm.SeekPressure();
        await vm.FindCharge();
        Assert.Equal(Loc.T("Explorer.Seek.NeedPressure"), vm.SeekNote);
    }

    [Fact]
    public async Task The_seating_for_a_node_shows_in_the_sheet_and_opens_as_a_new_load()
    {
        using var sheet = new Sheet(OpenCopy(GmpLoads.Examples[2]));
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        var pick = vm.SeekNodePick!;
        await vm.FindSeating();
        var r = vm.SeatingResult!;
        Assert.Equal(SeekOutcome.Reached, r.Outcome);
        Assert.Equal(pick.Number, r.Node);
        Assert.True(vm.HasSeatingResult && vm.SeatingHasNumbers);
        Assert.Equal($"{Shown(r.LeadMs)} ms", vm.SeatingLead);
        Assert.Contains(Format.In(r.SeatingM, UnitCatalog.Millimetre), vm.SeatingDepth);
        Assert.Contains("mm", vm.SeatingRange);
        Assert.Contains(vm.SeatingSpoken, sheet.Said);
        LoadDocument? opened = null;
        vm.OpenLoad = (doc, _) => opened = doc;
        vm.OpenSeating();
        Assert.Equal(r.SeatingM, LoadEdit.GetBase(opened!, Fields.SeatingDepth), 12);
        Assert.Equal(Shown(r.LeadMs), Shown(Interior.Run(opened!.Snapshot(), new Settings()).BulletLeadTime10Pmax));
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        Assert.False(sheet.Load.Changed);
    }

    [Fact]
    public async Task Cancel_stops_the_search_and_shows_nothing_from_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekTargetText = "3800";
        vm.SeekPressure();   // the velocity typed is written, then the kind changes
        vm.SeekTargetText = "3800";
        // held: the work finishes anyway, after Cancel
        var go = new TaskCompletionSource<object>();
        Func<object>? work = null;
        vm.SeekWork = w => { work = w; return go.Task; };
        var run = vm.FindCharge();
        Assert.True(vm.Seeking);
        Assert.False(vm.CanSeek);
        Assert.False(vm.CanRun);   // one job at a time in the sheet
        vm.CancelSeek();
        go.SetResult(GoalSeek.ChargeFor(sheet.Load!.Doc.Snapshot(), new Settings(), SeekTarget.Pressure, 3800, 0, Ct));
        await run;
        Assert.False(vm.Seeking);
        Assert.False(vm.HasChargeResult);
        Assert.Equal(Loc.T("Explorer.Seek.Cancelled"), vm.SeekNote);
        Assert.True(vm.CanSeek);
        // a real search's token is cancelled: the work stops
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        vm.SeekWork = w => Task.Run(() => { started.SetResult(); release.Task.Wait(Ct); return w(); });
        var real = vm.FindSeating();
        await started.Task;
        vm.CancelSeek();
        release.SetResult();
        await real;
        Assert.False(vm.Seeking);
        Assert.False(vm.HasSeatingResult);
        Assert.Equal(Loc.T("Explorer.Seek.Cancelled"), vm.SeekNote);
        // a search going on when the sheet closes: dropped
        go = new TaskCompletionSource<object>();
        vm.SeekWork = _ => go.Task;
        run = vm.FindCharge();
        vm.Close();
        Assert.False(vm.IsOpen);
        go.SetResult(GoalSeek.ChargeFor(sheet.Load!.Doc.Snapshot(), new Settings(), SeekTarget.Pressure, 3800, 0, Ct));
        await run;
        Assert.False(vm.HasChargeResult);
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasChargeResult);
        Assert.False(vm.Seeking);
    }

    [Fact]
    public async Task A_result_for_a_changed_load_ceiling_or_target_is_dropped_or_cleared()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekPressure();
        vm.SeekTargetText = "3800";
        var go = new TaskCompletionSource<object>();
        vm.SeekWork = _ => go.Task;
        var run = vm.FindCharge();
        var late = GoalSeek.ChargeFor(sheet.Load!.Doc.Snapshot(), new Settings(), SeekTarget.Pressure, 3800, 0, Ct);
        LoadEdit.SetBase(sheet.Load.Doc, Fields.Charge, Kg(sheet.Load.Doc.Snapshot()) * 0.98);   // edited while it runs
        go.SetResult(late);
        await run;
        Assert.False(vm.HasChargeResult);
        Assert.Equal(Loc.T("Explorer.Seek.Changed"), vm.SeekNote);
        // a shown result goes when the target or the ceiling changes
        vm.SeekWork = work => Task.FromResult(work());
        await vm.FindCharge();
        Assert.True(vm.HasChargeResult);
        vm.SeekTargetText = "3700";
        Assert.True(vm.CommitTarget());
        Assert.False(vm.HasChargeResult);
        await vm.FindCharge();
        Assert.True(vm.HasChargeResult);
        vm.CeilingText = "3000";
        Assert.True(vm.Commit());
        Assert.False(vm.HasChargeResult);
        // the seating: a node picked
        await vm.FindSeating();
        Assert.True(vm.HasSeatingResult);
        vm.SeekNodePick = vm.SeekNodes.First(n => n != vm.SeekNodePick);
        Assert.False(vm.HasSeatingResult);
    }

    [Fact]
    public void Each_input_is_kept_per_load_in_explorer_json_with_one_undo_step()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.Null(sheet.Stored);
        Assert.False(vm.CanUndo);
        // a velocity, written when the box is left
        vm.SeekTargetText = "850";
        Assert.True(vm.CommitTarget());
        Assert.Equal(850, sheet.Stored!.Velocity);
        Assert.Equal(ExplorerSeek.ByVelocity, sheet.Stored.Target);
        Assert.True(vm.CanUndo);
        // the kind
        vm.SeekPressure();
        Assert.Equal(ExplorerSeek.ByPressure, sheet.Stored!.Target);
        Assert.Equal("", vm.SeekTargetText);
        // a pressure
        vm.SeekTargetText = "4100";
        Assert.True(vm.CommitTarget());
        Assert.Equal(4100, sheet.Stored!.Pressure);
        Assert.Equal(850, sheet.Stored.Velocity);   // the other target is kept
        // a node
        var other = vm.SeekNodes.First(n => !n.Nearest);
        vm.SeekNodePick = other;
        Assert.Equal(other.Number, sheet.Stored!.Node);

        // each Undo takes one back
        vm.Undo();
        Assert.Equal(0, sheet.Stored!.Node);
        Assert.True(vm.SeekNodePick!.Nearest);
        vm.Undo();
        Assert.Equal(0, sheet.Stored!.Pressure);
        Assert.Equal("", vm.SeekTargetText);
        Assert.True(vm.SeekByPressure);
        vm.Undo();
        Assert.Equal(ExplorerSeek.ByVelocity, sheet.Stored!.Target);
        Assert.False(vm.SeekByPressure);
        Assert.Equal("850", vm.SeekTargetText);
        vm.Undo();
        Assert.Equal(0, sheet.Stored?.Velocity ?? 0);
        Assert.Equal("", vm.SeekTargetText);
        Assert.False(vm.CanUndo);
        // and Redo puts each back
        vm.Redo(); vm.Redo(); vm.Redo(); vm.Redo();
        Assert.Equal(850, sheet.Stored!.Velocity);
        Assert.Equal(4100, sheet.Stored.Pressure);
        Assert.Equal(ExplorerSeek.ByPressure, sheet.Stored.Target);
        Assert.Equal(other.Number, sheet.Stored.Node);
        Assert.Equal("4100", vm.SeekTargetText);
        Assert.Equal(other.Number, vm.SeekNodePick!.Number);
        // nothing is written into the .grtload
        Assert.DoesNotContain("4100", File.ReadAllText(LoadLinks.For(sheet.Load!)!.Path));
        // a box that does not read is marked and not written; closing drops it
        vm.SeekTargetText = "-5";
        Assert.True(vm.SeekTargetBad);
        Assert.False(vm.CommitTarget());
        Assert.Equal(4100, sheet.Stored!.Pressure);
        vm.Close();
        Assert.False(vm.IsOpen);
        vm.Open(UnitSet.Metric);
        Assert.Equal("4100", vm.SeekTargetText);
        // a typed target left in the box is written when the sheet closes
        vm.SeekTargetText = "4200";
        vm.Close();
        Assert.Equal(4200, sheet.Stored!.Pressure);
        // shown in the unit chosen, kept in bar
        vm.Open(UnitSet.Imperial);
        Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).FromBase(4200).ToString("0.##", CultureInfo.InvariantCulture), vm.SeekTargetText);
    }

    [Fact]
    public void An_unsaved_load_keeps_its_inputs_while_the_sheet_is_open_and_writes_no_file()
    {
        using var sheet = new Sheet(LoadSession.New());
        var vm = sheet.Vm;
        vm.SeekTargetText = "840";
        Assert.True(vm.CommitTarget());
        Assert.Equal("840", vm.SeekTargetText);
        Assert.False(vm.CanUndo);
        Assert.False(File.Exists(sheet.Store.PathOf(ExplorerStore.Name)));
    }

    // ── the store and the drafts ──────────────────────────────────────────

    [Fact]
    public void Unknown_fields_at_all_three_levels_survive_an_edit_and_an_unknown_target_kind_stays()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekTargetText = "850";
        Assert.True(vm.CommitTarget());
        string file = sheet.Store.PathOf(ExplorerStore.Name);
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        root["futureTop"] = 1;
        var rec = root["loads"]!.AsArray()[0]!.AsObject();
        rec["futureRecord"] = "r";
        var seek = rec["seek"]!.AsObject();
        seek["futureSeek"] = new System.Text.Json.Nodes.JsonObject { ["a"] = 2 };
        seek["target"] = "momentum";   // a kind a later Ogive knows
        File.WriteAllText(file, root.ToJsonString());
        // a fresh sheet on the edited file, then a change of the ceiling only
        using var again = new Sheet(OpenCopy());
        File.Copy(file, again.Store.PathOf(ExplorerStore.Name), true);
        var book = ExplorerStore.Open(again.Store);
        var f = book.Data;
        Assert.True(book.Change(d => d.Loads[0].Ceiling = 4000, out _));
        var back = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(again.Store.PathOf(ExplorerStore.Name)))!.AsObject();
        Assert.Equal(1, (int)back["futureTop"]!);
        var r = back["loads"]![0]!;
        Assert.Equal("r", (string)r["futureRecord"]!);
        Assert.Equal(2, (int)r["seek"]!["futureSeek"]!["a"]!);
        Assert.Equal("momentum", (string)r["seek"]!["target"]!);
        Assert.NotNull(f);
        // a copy of the record (a load copied to a new path) keeps them too
        Assert.Equal("momentum", ExplorerSeeks.Copy(book.Data.Loads[0].Seek)!.Target);
        Assert.True(ExplorerSeeks.Copy(book.Data.Loads[0].Seek)!.Extra!.ContainsKey("futureSeek"));
    }

    [Fact]
    public async Task A_read_only_file_keeps_the_seek_inputs_in_memory_so_a_search_runs_and_nothing_is_written()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.ReadOnly = true;
        string file = sheet.Store.PathOf(ExplorerStore.Name);
        Assert.False(File.Exists(file));
        var gmp = Interior.Run(sheet.Load!.Doc.Snapshot(), new Settings());
        double v = Math.Round(gmp.MuzzleVelocity * 0.98);
        Assert.True(vm.CanSeek);
        vm.SeekTargetText = Typed(v);
        await vm.FindCharge();
        Assert.Equal(Typed(v), vm.SeekTargetText);
        Assert.NotNull(vm.ChargeResult);
        Assert.Equal(SeekOutcome.Reached, vm.ChargeResult!.Outcome);
        vm.SeekPressure();
        Assert.True(vm.SeekByPressure);
        vm.SeekVelocity();
        Assert.False(vm.SeekByPressure);
        Assert.Equal(Typed(v), vm.SeekTargetText);
        var pick = vm.SeekNodes.First(n => !n.Nearest);
        vm.SeekNodePick = pick;
        Assert.Equal(pick, vm.SeekNodePick);
        Assert.False(File.Exists(file));   // nothing was written
        Assert.False(vm.CanEdit);          // the ceiling box stays off
    }

    [Fact]
    public async Task Undo_puts_the_stored_target_in_the_box_and_the_next_search_does_not_write_it_back()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekTargetText = "850";
        Assert.True(vm.CommitTarget());
        vm.SeekTargetText = "850.004";   // rounds to 850 in the box, but is a step of its own
        Assert.True(vm.CommitTarget());
        Assert.Equal(850.004, sheet.Stored!.Velocity, 9);
        vm.Undo();
        Assert.Equal(850, sheet.Stored!.Velocity, 9);
        Assert.Equal("850", vm.SeekTargetText);
        Assert.False(vm.HasDraft);
        Assert.True(vm.CanRedo);
        await vm.FindCharge();
        Assert.Equal(850, sheet.Stored!.Velocity, 9);   // not written back
        Assert.True(vm.CanRedo);                         // Redo is not cleared
        vm.Redo();
        Assert.Equal(850.004, sheet.Stored!.Velocity, 9);
    }

    [Fact]
    public void A_typed_target_is_a_draft_that_holds_up_quitting_and_closing_writes_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.False(vm.HasDraft);
        vm.SeekTargetText = "812";
        Assert.True(vm.HasDraft);
        vm.Commit();   // the ceiling's own commit does not write the target (nor an empty step for the ceiling)
        Assert.True(vm.HasDraft);
        Assert.False(vm.CanUndo);
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(812, sheet.Stored!.Velocity, 9);
    }

    [Fact]
    public void A_target_that_does_not_read_is_dropped_on_close_while_the_sheet_closes()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.SeekTargetText = "fast";
        Assert.True(vm.SeekTargetBad);
        vm.Close();
        Assert.False(vm.IsOpen);   // Unlike a ceiling that does not read, a target that does not read is dropped
        Assert.Null(sheet.Stored);
    }
}
