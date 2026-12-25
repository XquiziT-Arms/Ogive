using System.Collections.Concurrent;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Learn;
using Xunit;

namespace Ogive.Tests;

/// <summary>"Why did it change": S1 (in BNP1 mode GMP re-fits a seeded powder's burn rate at each
/// load, which has a line of its own and no longer lands in "Inputs acting together"), S13 (an input GMP gives no
/// result for alone keeps a row with no numbers and a reason, left out of the sum) and N3 (the remainder's threshold is
/// in base units, so a line shows or hides alike in fps and psi).</summary>
[Collection("Language")]
public sealed class Review17ExplainTests
{
    static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>The 6.5 CM example's H4350 has a BNP1 entry of its own. The .30-06 example's IMR 4166 has one too, so its
    /// powder gets a name GMP has no entry for: in BNP1 mode GMP's store then seeds its burn rate at each load (charge
    /// included). (A renamed H4350 is seeded too, but its seed for +3 % charge lands on the very same Ba, so it shows no
    /// re-fit.)</summary>
    static XDocument Xml(bool seeded)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[seeded ? 1 : 0]));
        if (seeded) doc.Set("propellant", "pname", "Not in the list");
        return doc.Snapshot();
    }

    static Settings SettingsFor(bool bnp1)
    {
        if (!bnp1) return new Settings();
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("rv17-store"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
    }

    static XDocument With(XDocument load, FieldDef f, double factor)
    {
        var doc = new LoadDocument(new XDocument(load));
        LoadEdit.SetBase(doc, f, LoadEdit.GetBase(doc, f) * factor);
        return doc.Snapshot();
    }

    /// <summary>One load changed only in its charge (+3 %), with both results as the canvas shows them.</summary>
    static (XDocument ThenLoad, Simulation Then, XDocument NowLoad, Simulation Now, Settings Settings) ChargeOnly(bool bnp1, bool seeded)
    {
        var settings = SettingsFor(bnp1);
        var thenLoad = Xml(seeded);
        var nowLoad = With(thenLoad, Fields.Charge, 1.03);
        var then = Simulation.Run(thenLoad, settings);
        var now = Simulation.Run(nowLoad, settings);
        Assert.True(then.HasNumbers && now.HasNumbers);
        Assert.Equal(bnp1, then.Bnp1);
        Assert.Equal(bnp1 && seeded, then.Seeded);   // the case is what it says: own entry or seeded
        return (thenLoad, then, nowLoad, now, settings);
    }

    public static IEnumerable<TheoryDataRow<bool, bool>> FourCases() =>
        [new(false, false), new(false, true), new(true, false), new(true, true)];

    // ── S1 ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(FourCases))]
    public void Why_one_input_has_no_remainder(bool bnp1, bool seeded)
    {
        var c = ChargeOnly(bnp1, seeded);
        var x = Explain.Of(c.ThenLoad, c.Then, c.NowLoad, c.Now, c.Settings, Ct);
        // the totals are the canvas results
        Assert.Equal(c.Now.Result.MuzzleVelocity - c.Then.Result.MuzzleVelocity, x.TotalVelocityMs);
        Assert.Equal(c.Now.Result.MaxPressure - c.Then.Result.MaxPressure, x.TotalPressureBar);
        var share = Assert.Single(x.Shares);
        Assert.Equal(Fields.Charge, share.Field);
        // one input has nothing to act together with
        Assert.Equal(0, Math.Round(x.RestVelocityMs, 6));
        Assert.Equal(0, Math.Round(x.RestPressureBar, 3));
    }

    [Theory]
    [MemberData(nameof(FourCases))]
    public void GMPs_re_fit_of_a_seeded_burn_rate_is_its_own_part_and_the_parts_add_up_to_the_canvas(bool bnp1, bool seeded)
    {
        var c = ChargeOnly(bnp1, seeded);
        var why = WhyChanged.Of(new EditPair(c.ThenLoad, c.Then, c.NowLoad, c.Now, c.Settings, true), Ct);
        // the later load on the earlier load's burn rate: the re-fit is the canvas minus that run
        var pinned = Simulation.Run(c.NowLoad, LadderSweep.Pinned(c.ThenLoad, c.Settings));
        Assert.Equal(c.Now.Result.MuzzleVelocity - pinned.Result.MuzzleVelocity, why.RefitVelocityMs);
        Assert.Equal(c.Now.Result.MaxPressure - pinned.Result.MaxPressure, why.RefitPressureBar);
        if (bnp1 && seeded)
        {
            Assert.True(why.ShowsRefit);
            Assert.Equal(100 * why.RefitVelocityMs / why.TotalVelocityMs, why.RefitVelocityPercent);
        }
        else
        {
            Assert.Equal(0, why.RefitVelocityMs);
            Assert.Equal(0, why.RefitPressureBar);
            Assert.False(why.ShowsRefit);
        }
        Assert.False(why.ShowsRest);
        // shares + remainder + re-fit = the whole move on the canvas
        Assert.Equal(why.TotalVelocityMs, why.Rows.Sum(r => r.VelocityMs) + why.RestVelocityMs + why.RefitVelocityMs, 9);
        Assert.Equal(why.TotalPressureBar, why.Rows.Sum(r => r.PressureBar) + why.RestPressureBar + why.RefitPressureBar, 6);
    }

    /// <summary>A session whose results come back through a queue the test empties itself, as the UI thread would.</summary>
    sealed class Queued : IDisposable
    {
        readonly ConcurrentQueue<Action> _q = new();
        public readonly LoadSession Session;
        public Queued(XDocument xml, Settings settings)
        {
            string path = Path.Combine(TestHome.NewFolder("rv17-explain"), "load.grtload");
            xml.Save(path);
            Session = LoadSession.Open(path, settings, _q.Enqueue);
        }
        public void Pump(Func<bool> until)
        {
            var end = DateTime.UtcNow.AddSeconds(60);
            while (true)
            {
                while (_q.TryDequeue(out var a)) a();
                if (until()) return;
                Assert.True(DateTime.UtcNow < end, "timed out");
                Thread.Sleep(5);
            }
        }
        public void Settle() => Pump(() => Session.UpToDate && Session.Latest != null && _q.IsEmpty);
        public void Dispose() => Session.Dispose();
    }

    /// <summary>A session with one finished edit: each factor applied to its input.</summary>
    static (Queued Q, EditWatch Watch) Edited(XDocument xml, Settings settings, params (FieldDef Field, double Factor)[] edits)
    {
        var q = new Queued(xml, settings);
        var s = q.Session;
        var watch = EditWatch.For(s);
        s.Recompute();
        q.Settle();
        foreach (var (f, k) in edits) s.SetBase(f, s.GetBase(f) * k);
        q.Settle();
        q.Pump(() => watch.Edits == 1);
        return (q, watch);
    }

    [Fact]
    public async Task The_sheet_names_the_re_fit_and_shows_no_acting_together_line_for_one_change()
    {
        Loc.Use("en");
        var (q, watch) = Edited(Xml(seeded: true), SettingsFor(bnp1: true), (Fields.Charge, 1.03));
        using var _ = q;
        Assert.True(watch.Last!.Now.Seeded);
        var vm = new LearnViewModel { CurrentLoad = () => q.Session, WhyWork = w => Task.FromResult(w()) };
        vm.Open(UnitSet.Metric);
        await vm.Working;
        Assert.True(vm.HasWhy);
        var why = WhyChanged.Of(watch.Last!, Ct);
        Assert.Single(vm.WhyLines, l => l.IsInput);
        Assert.DoesNotContain(vm.WhyLines, l => l.IsRest || l.Name == Loc.T("Learn.Why.Together"));
        var refit = Assert.Single(vm.WhyLines, l => l.IsRefit);
        Assert.Equal("Burn rate re-fitted by GMP", refit.Name);
        Assert.True(refit.IsMuted);
        var vu = UnitSet.Metric.Result(Quantity.Velocity);
        Assert.Equal(Format.Signed((vu.FromBase(why.RefitVelocityMs) - vu.FromBase(0)).ToString("+0.0;-0.0;0.0", Loc.Culture)), refit.Velocity);
        Assert.True(vm.WhyLines[^1].IsWhole);
        Assert.Contains("re-fitted", Loc.T("Learn.Why.Note"));
        Assert.Contains("model estimate", Loc.T("Learn.Why.Note"), StringComparison.OrdinalIgnoreCase);
    }

    // ── S13 ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_input_GMP_refuses_alone_keeps_a_row_with_no_numbers_and_a_reason_left_out_of_the_sum()
    {
        // the charge cut to half alone is "charge too small" in Gordon's model (no numbers: its peak pressure is under an
        // eighth of the pressure limit); with the pressure limit cut to a quarter as well the load runs. Before the engine
        // gave a too-small charge no result, this was the charge at 30 % with the start pressure cut to a quarter; the
        // start pressure no longer rescues a charge that small, so the pair is now charge and pressure limit.
        var settings = new Settings();
        var thenLoad = Xml(seeded: false);
        var nowLoad = With(With(thenLoad, Fields.Charge, 0.5), Fields.MaxPressure, 0.25);
        var then = Simulation.Run(thenLoad, settings);
        var now = Simulation.Run(nowLoad, settings);
        Assert.True(now.HasNumbers);
        Assert.False(Simulation.Run(With(thenLoad, Fields.Charge, 0.5), settings).HasNumbers);
        var alonePs = Simulation.Run(With(thenLoad, Fields.MaxPressure, 0.25), settings);
        Assert.True(alonePs.HasNumbers);

        var why = WhyChanged.Of(new EditPair(thenLoad, then, nowLoad, now, settings, true), Ct);
        Assert.Equal(2, why.Rows.Count);
        var ps = why.Rows[0];
        Assert.Equal(Fields.MaxPressure, ps.Field);
        Assert.True(ps.HasNumbers);
        Assert.Equal(alonePs.Result.MuzzleVelocity - then.Result.MuzzleVelocity, ps.VelocityMs);
        var charge = why.Rows[1];
        Assert.Equal(Fields.Charge, charge.Field);
        Assert.False(charge.HasNumbers);
        Assert.Null(charge.VelocityPercent);
        Assert.Null(charge.PressurePercent);
        // left out of the sum: the remainder is the whole move less the one share that has numbers
        Assert.Equal(why.TotalVelocityMs - ps.VelocityMs, why.RestVelocityMs);
        Assert.Equal(why.TotalPressureBar - ps.PressureBar, why.RestPressureBar);

        // the sheet keeps the row, with dashes and the reason
        Loc.Use("en");
        var (q, watch) = Edited(thenLoad, settings, (Fields.Charge, 0.5), (Fields.MaxPressure, 0.25));
        using var _ = q;
        var vm = new LearnViewModel { CurrentLoad = () => q.Session, WhyWork = w => Task.FromResult(w()) };
        vm.Open(UnitSet.Metric);
        await vm.Working;
        var inputs = vm.WhyLines.Where(l => l.IsInput).ToList();
        Assert.Equal(2, inputs.Count);
        var refused = inputs.Single(l => l.Name == Fields.Charge.FullLabel);
        Assert.Equal("GMP gives no result with this change alone", refused.Note);
        Assert.True(refused.HasNote);
        Assert.Equal(["–", "–", "–", "–"], new[] { refused.Velocity, refused.VelocityShare, refused.Pressure, refused.PressureShare });
        Assert.Contains(refused.Note, refused.Spoken);
        Assert.False(inputs.Single(l => l.Name == Fields.MaxPressure.FullLabel).HasNote);
    }

    // ── N3 ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_remainder_and_re_fit_lines_show_at_the_cores_thresholds_in_fps_and_psi()
    {
        Loc.Use("en");
        var (q, _) = Edited(Xml(seeded: false), new Settings(), (Fields.Charge, 0.98), (Fields.CaseVolume, 1.02));
        using var __ = q;
        // 0.04 m/s is 0.13 fps and 0.4 bar is 5.8 psi: both would show at one decimal or in whole psi, but are below
        // the core's 0.05 m/s and 0.5 bar (WhyChanged.MinVelocityMs, MinPressureBar)
        WhyResult Result(double rest, double restBar, double refit, double refitBar) => WhyChanged.Of(new Explanation(
            [new(Fields.Charge, 1, 2, 20, 200), new(Fields.CaseVolume, 1, 2, -5, -60)], 15 + rest + refit, 140 + restBar + refitBar, refit, refitBar));
        async Task<List<WhyLine>> Lines(WhyResult r)
        {
            var vm = new LearnViewModel { CurrentLoad = () => q.Session, WhyWork = _ => Task.FromResult(r) };
            vm.Open(UnitSet.Imperial);
            await vm.Working;
            Assert.True(vm.HasWhy);
            return [.. vm.WhyLines];
        }
        var small = Result(0.04, 0.4, 0.04, 0.4);
        Assert.False(small.ShowsRest);
        Assert.False(small.ShowsRefit);
        var lines = await Lines(small);
        Assert.DoesNotContain(lines, l => l.IsRest);
        Assert.DoesNotContain(lines, l => l.IsRefit);
        // at the threshold in base units the lines show, in any units
        lines = await Lines(Result(0.05, 0, 0, 0.5));
        Assert.Single(lines, l => l.IsRest);
        Assert.Single(lines, l => l.IsRefit);
    }
}
