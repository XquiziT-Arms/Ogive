using System.Globalization;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.AutoFit;
using TestSupport;
using Xunit;

namespace Ogive.Tests;

/// <summary>OBT Auto Fit uses GMP's shared guard. A fit that matches the speeds by moving its burn values a
/// long way, or whose predicted pressure falls as its speed rises, is never called a good fit: a caution says why, the
/// peak pressures show before and after, and Use stays (the user decides). An honest small fit still says good.</summary>
public sealed class AutoFitGuardTests
{
    static readonly Settings S = new() { HalfNodes = true };
    const string Base = "000 6.5 CM 144 H4350.grtload";

    /// <summary>The fixture's load as a file, opened as Ogive opens one.</summary>
    static LoadSession Session(System.Xml.Linq.XDocument load)
    {
        string path = Path.Combine(TestHome.NewFolder("guard"), "7 Creedmoor.grtload");
        load.Save(path);
        return new LoadSession(GrtLoadFile.Open(path), live: false);
    }

    static ReloadingDb EmptyDb()
    {
        var folder = TestHome.NewFolder("plaindb");
        UserDb.WriteFile("propellant", [], Path.Combine(folder, "propellant.xml"));
        return ReloadingDb.Open(folder);
    }

    static async Task<AutoFitViewModel> Fitted(System.Xml.Linq.XDocument load)
    {
        Loc.Use("en");
        var vm = new AutoFitViewModel { Post = a => a(), Today = () => new DateTime(2026, 12, 23) };
        Assert.True(vm.Open(Session(load), EmptyDb(), new UserDb(TestHome.NewFolder("userdb")), new Prefs { ChronoDistanceM = 0 }, S, UnitSet.Imperial));
        vm.FitKolbe = false;   // Gordon's model: the guard's own case
        await vm.WhenChecked();
        Assert.True(vm.Step == 1, vm.Warning + vm.InputProblem);
        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(vm.Step == 3, vm.Warning);
        return vm;
    }

    [Fact(Timeout = 300000)]
    public async Task The_runaway_7_Creedmoor_fit_gets_a_caution_with_its_pressures_and_Use_stays()
    {
        var vm = await Fitted(SevenCreedmoorFixture.Load(GmpLoads.Path_(Base)));
        Assert.True(vm.Cautioned, vm.Verdict);
        Assert.Equal("warn", vm.VerdictTone);
        Assert.DoesNotContain("Good fit", vm.Verdict);
        var lines = vm.Verdict.Split('\n');
        Assert.StartsWith("Careful:", lines[0]);
        Assert.Contains(lines, l => l.StartsWith("The burn values moved a long way", StringComparison.Ordinal) && l.Contains("a0") && l.Contains("Ba"));
        Assert.Contains(lines, l => l.Contains("predicted peak pressure went down") && l.Contains("psi"));
        Assert.True(vm.CanUse);   // the user decides
        Assert.True(vm.UseCommand.CanExecute(null));
        // the highest ticked charge: speed and pressure before → after
        Assert.Contains("At the highest ticked charge", vm.PressureText);
        Assert.Contains("psi", vm.PressureText);
        Assert.Contains("psi", vm.PeakHeader);
        // every ticked row shows its peak pressure before and after
        Assert.All(vm.Rows.Where(r => r.IsTicked), r => { Assert.NotEqual("", r.Peak); Assert.NotEqual("", r.PeakAfter); });
        // the pressure fell as the speed rose at the top ticked charge
        var top = vm.Rows.Where(r => r.IsTicked).Last();
        Assert.True(Number(top.PeakAfter) < Number(top.Peak), $"{top.Peak} → {top.PeakAfter}");
    }

    [Fact(Timeout = 300000)]
    public async Task A_small_honest_fit_is_still_a_good_fit()
    {
        var original = PowderModel.From(SevenCreedmoorFixture.Bare(GmpLoads.Path_(Base)));
        var vm = await Fitted(SevenCreedmoorFixture.ShotWith(GmpLoads.Path_(Base), original.With("Ba", original.Get("Ba") * 1.04), S));
        Assert.False(vm.Cautioned, vm.Verdict);
        Assert.Equal("ok", vm.VerdictTone);
        Assert.StartsWith("Good fit", vm.Verdict);
        Assert.True(vm.CanUse);
        Assert.Contains("At the highest ticked charge", vm.PressureText);
        var top = vm.Rows.Where(r => r.IsTicked).Last();
        Assert.True(Number(top.PeakAfter) > Number(top.Peak), $"{top.Peak} → {top.PeakAfter}");
    }

    static double Number(string shown) => double.Parse(shown.Replace(",", ""), CultureInfo.InvariantCulture);

    /// <summary>The badge's "rifle ahead" uses GMP's shared speed caution: over many rows and charges, the rule Ogive used
    /// before (kept here word for word) and GMP's <see cref="ChronoVsSim.Ahead(ChronoVsSimResult, double)"/> give
    /// the same answer and the same numbers.</summary>
    [Fact]
    public void The_speed_caution_is_GMPs_and_gives_the_answer_Ogives_own_rule_gave()
    {
        static (double Ms, double Share) Old(IReadOnlyList<ChronoVsSimRow> rows, double kg)
        {
            var with = rows.Where(r => r.DiffMs is not null && r.MeasuredMs > 0).ToList();
            if (with.Count == 0 || !(kg > 0)) return (double.NaN, double.NaN);
            var near = with.Where(r => Math.Abs(r.ChargeKg - kg) / kg <= 0.05).ToList();
            if (near.Count == 0) near = [with.MinBy(r => Math.Abs(r.ChargeKg - kg))!];
            return (near.Average(r => r.DiffMs!.Value), near.Average(r => r.DiffMs!.Value / r.MeasuredMs));
        }
        Assert.Equal(0.02, TrustCheck.AheadShare);
        var rng = new Random(1325);
        int ahead = 0, cases = 4000;
        for (int n = 0; n < cases; n++)
        {
            var rows = Enumerable.Range(0, rng.Next(0, 7)).Select(i =>
            {
                double kg = 0.0025 + rng.NextDouble() * 0.0015, measured = 700 + rng.NextDouble() * 300;
                double? sim = rng.Next(8) == 0 ? null : measured / (1 + (rng.NextDouble() - 0.4) * 0.1);
                return new ChronoVsSimRow("s" + i, kg, 5, rng.Next(10) == 0 ? 0 : measured, null, 0, sim);
            }).ToList();
            double at = rng.Next(20) == 0 ? 0 : 0.0024 + rng.NextDouble() * 0.0018;
            var (ms, share) = Old(rows, at);
            var gmp = ChronoVsSim.Ahead(new ChronoVsSimResult(rows, null, 0, null), at);
            Assert.Equal(share > 0.02, gmp is not null);
            var mine = TrustCheck.Ahead(rows, at);
            Assert.Equal(double.IsNaN(share), double.IsNaN(mine.Share));
            if (!double.IsNaN(share)) { Assert.Equal(ms, mine.Ms, 9); Assert.Equal(share, mine.Share, 12); }
            if (gmp is null) continue;
            ahead++;
            Assert.Equal(ms, gmp.MeanGapMs, 9);
            Assert.Equal(share, gmp.MeanPercent / 100, 12);
        }
        Assert.InRange(ahead, cases / 10, cases * 9 / 10);   // both answers well represented
    }
}
