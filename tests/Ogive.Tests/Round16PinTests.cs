using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>In BNP1 mode GMP's store seeds a powder with no BNP1 entry from a fit to the other model's
/// velocity for the exact load, charge included. A trade-off line and a finder row resolve their powder once, from the
/// copy at the load's own charge, so each point is the number the charge search's trial and the ladder give at that
/// charge, in both models.</summary>
public class Round16PinTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;

    public static TheoryData<bool> Models => new() { false, true };

    static Settings For(bool bnp1) => bnp1 ? Round15McTests.Bnp1() : new Settings();

    [Theory]
    [MemberData(nameof(Models))]
    public void A_trade_off_point_is_the_charge_searchs_trial_and_the_ladders_step_at_that_charge(bool bnp1)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = session.Doc.Snapshot();
        double kg = Kg(xml);
        // a powder with no BNP1 entry: GMP's store seeds it from the load
        var other = SynthSheetTests.Powder(session.Doc, "Pin test powder", 1.05, maker: "Nobody");
        TradeLine[] lines = [TradeLine.OfLoad(xml), TradeLine.Of(other)];
        double[] charges = [kg * 0.92, kg, kg * 1.04];
        var settings = For(bnp1);
        var run = Tradeoff.Run(xml, settings, lines, charges, 0, ct: Ct);
        for (int i = 0; i < lines.Length; i++)
        {
            var source = lines[i].PinSource(xml);
            for (int j = 0; j < charges.Length; j++)
            {
                var row = run.Rows[i][j];
                Assert.True(row.Ran, $"{i} {j}");
                var trial = ChargeAtLimit.Trial(source, settings, row.ChargeKg, Ct);
                Assert.Equal(trial.MuzzleVelocity, row.VelocityMs);
                Assert.Equal(trial.MaxPressure, row.PressureBar);
                var step = LadderSweep.Run(source, settings, [row.ChargeKg], Ct).Points[0];
                Assert.Equal(step.VelocityMs, row.VelocityMs);
                Assert.Equal(step.PressureBar, row.PressureBar);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void A_finder_row_its_slope_and_its_spread_use_the_powder_resolved_once(bool bnp1)
    {
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = session.Doc.Snapshot();
        var other = SynthSheetTests.Powder(session.Doc, "Pin test powder", 1.05, maker: "Nobody");
        var settings = For(bnp1);
        var copy = PowderSynthesis.WithPropellant(xml, other.Get);
        double ceiling = ChargeAtLimit.Trial(copy, settings, Kg(xml) * 1.03, Ct).MaxPressure;
        var spreads = new McSpreads(new McSpread(true, 0.02e-3), McSpread.Off, McSpread.Off, McSpread.Off, McSpread.Off);
        var options = new McOptions(Samples: 10, Seed: 7);
        var run = PowderFinder.Run(xml, settings, [other], new FinderOptions(ceiling, spreads, options), ct: Ct);
        var row = Assert.Single(run.Rows);
        Assert.Equal(LimitOutcome.Reached, row.Hit.Outcome);
        // the charge and its numbers: the charge search's trial on the copy, the largest grid charge at or under the ceiling
        var trial = ChargeAtLimit.Trial(copy, settings, row.Hit.ChargeKg, Ct);
        Assert.Equal(trial.MuzzleVelocity, row.Hit.Row.VelocityMs);
        Assert.Equal(trial.MaxPressure, row.Hit.Row.PressureBar);
        Assert.True(trial.MaxPressure <= ceiling);
        Assert.True(ChargeAtLimit.Trial(copy, settings, row.Hit.ChargeKg + ChargeAtLimit.StepKg, Ct).MaxPressure > ceiling);
        // the spread: the Monte Carlo at the charge found, with the powder resolved from the copy (not anew there)
        var at = new LoadDocument(new XDocument(copy));
        LoadEdit.SetBase(at, Fields.Charge, row.Hit.ChargeKg);
        var pinned = LadderSweep.Pinned(copy, Batch.Plain(settings, Ct));
        var mc = MonteCarlo.Run(at.Snapshot(), pinned, spreads, options with { Workers = 1 }, null, Ct);
        Assert.True(double.IsFinite(row.VelocitySd));
        Assert.Equal(mc.VelocityStats!.Sd, row.VelocitySd);
    }
}
