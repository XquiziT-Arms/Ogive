using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The code fixes.</summary>
public class FinalReviewTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);
    static XDocument Doc(int i) => GrtLoadFile.Open(Load(i)).Snapshot();

    static Simulation At(XDocument load, double chargeKg) => Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, chargeKg), new Settings());

    /// <summary>A run that gives no numbers: the load with no powder in it.</summary>
    static Simulation Invalid(XDocument load)
    {
        var sim = At(load, 0);
        Assert.False(sim.HasNumbers);
        return sim;
    }

    /// <summary>The charge at which the load's peak pressure is a share of its limit.</summary>
    static double ChargeAtRatio(XDocument load, double ratio)
    {
        var sim = Simulation.Run(load, new Settings());
        double lo = sim.ChargeKg * 0.5, hi = sim.ChargeKg * 1.6;
        for (int i = 0; i < 50; i++)
        {
            double mid = (lo + hi) / 2;
            if (At(load, mid).PressureRatio < ratio) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    // ── S1: a point that did not run is not "under the limit" ────────────────────────────────────────────────

    [Fact]
    public void A_crossing_next_to_a_step_that_did_not_run_is_still_found()
    {
        var load = Doc(0);
        var sim = Simulation.Run(load, new Settings());
        var sweep = LadderSweep.Run(load, new Settings(), sim.ChargeKg * 0.9, sim.ChargeKg * 1.4, 12, TestContext.Current.CancellationToken);
        var points = sweep.Points.ToList();
        int over = points.FindIndex(p => p.Valid && p.PressureBar >= sweep.MaxAllowedBar);
        Assert.True(over >= 2);
        double whole = sweep.CrossingKg(1.0)!.Value;

        // the last step under the limit did not run: the crossing is between the step before it and the first one over
        points[over - 1] = new(points[over - 1].Value, Invalid(load));
        var holed = sweep with { Points = points };
        var crossing = holed.Crossing(1.0);
        Assert.NotNull(crossing);
        Assert.Same(points[over - 2], crossing.Value.Below);
        Assert.Same(points[over], crossing.Value.AtOrOver);
        Assert.InRange(holed.CrossingKg(1.0)!.Value, points[over - 2].Value, points[over].Value);
        Assert.Equal(whole, holed.CrossingKg(1.0)!.Value, whole * 0.02);
        Assert.NotNull(holed.LeadTimeAt(1.0));

        // and so is the first step over it: the next one that ran is the other side
        points = sweep.Points.ToList();
        points[over] = new(points[over].Value, Invalid(load));
        holed = sweep with { Points = points };
        Assert.Same(points[over - 1], holed.Crossing(1.0)!.Value.Below);
        Assert.Same(points[over + 1], holed.Crossing(1.0)!.Value.AtOrOver);
    }

    [Fact]
    public void The_temperature_line_steps_over_a_point_that_did_not_run()
    {
        var load = Doc(0);
        var under = At(load, ChargeAtRatio(load, 0.8));
        var over = At(load, ChargeAtRatio(load, 1.05));
        double limit = under.MaxAllowedBar;
        var e = new Sensitivity([], [new(260, under), new(280, Invalid(load)), new(300, over)], 280, limit);
        Assert.InRange(e.LimitTemperature!.Value, 260, 300);
        Assert.False(e.OverThroughout);
        Assert.Same(over, e.Highest!.Sim);

        // over at the cold end only is not "over at every temperature"
        Assert.False(new Sensitivity([], [new(260, over), new(300, under)], 280, limit).OverThroughout);
        Assert.True(new Sensitivity([], [new(260, over), new(280, Invalid(load)), new(300, over)], 280, limit).OverThroughout);
    }

    // ── S2: advice from the sweep before the change is not shown ─────────────────────────────────────────────

    [Fact]
    public void Node_advice_waits_for_the_sweep_of_the_load_as_it_is_now()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        var sim = session.RunNow();
        canvas.Show(sim);
        var sweep = LadderSweep.Run(session.Doc.Snapshot(), new Settings(), sim.ChargeKg * 0.8, sim.ChargeKg * 1.3, 24, TestContext.Current.CancellationToken);
        canvas.ShowZones(sweep);
        Assert.False(canvas.ZonesStale);
        Assert.Contains(canvas.TimingRows, r => r.Hint is "More powder" or "Past the limit" or "Near the limit");

        // the load changes: until the new sweep lands, the old one says nothing
        canvas.RefreshZonesSoon();
        Assert.True(canvas.ZonesStale);
        var nodes = BarrelTiming.Of(sim, canvas.HalfNodes).Nodes;
        for (int i = 0; i < nodes.Count; i++)
            if (BarrelTiming.Reach(nodes[i], sim, null) != BarrelTiming.Reach(nodes[i], sim, sweep))
                Assert.NotEqual(Hint(BarrelTiming.Reach(nodes[i], sim, sweep)), canvas.TimingRows[i].Hint);
        Assert.DoesNotContain(canvas.TimingRows, r => r.Hint == "More powder");

        canvas.ShowZones(sweep);
        Assert.False(canvas.ZonesStale);

        static string Hint(NodeReach reach) => reach switch { NodeReach.Open => "More powder", NodeReach.PastLimit => "Past the limit", _ => "Near the limit" };
    }

    // ── S3: the temperature line is never a calm "under the limit" from 90 % on ──────────────────────────────

    [Fact]
    public void The_temperature_line_says_near_the_limit_from_ninety_percent()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Show(session.RunNow());
        var load = session.Doc.Snapshot();
        var calm = At(load, ChargeAtRatio(load, 0.80));
        var mild = At(load, ChargeAtRatio(load, 0.85));
        var near = At(load, ChargeAtRatio(load, 0.95));
        Assert.Equal(PressureLevel.Near, near.Level);
        double limit = near.MaxAllowedBar;

        canvas.ShowSense(new Sensitivity([], [new(260, calm), new(300, mild)], 280, limit));
        Assert.StartsWith("Under the limit", canvas.SenseLimitText);
        Assert.Equal("muted", canvas.SenseLimitTone);

        canvas.ShowSense(new Sensitivity([], [new(260, calm), new(300, near)], 280, limit));
        Assert.StartsWith("Near the limit at ", canvas.SenseLimitText);
        Assert.Contains("less than 10 % below it", canvas.SenseLimitText);
        Assert.Equal("warn", canvas.SenseLimitTone);
        Assert.DoesNotContain("Under the limit", canvas.SenseLimitText);
    }

    // ── S4: the question's answer applies the step the question was about ────────────────────────────────────

    static (ShellViewModel Shell, int Under, int Over) LadderPastTheLimit()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.Page = Page.Ladder;
        var ladder = shell.Ladder;
        ladder.RefreshNow();
        double to = double.Parse(ladder.To.Text, Loc.Culture);
        for (int i = 0; i < 12 && !ladder.Sweep!.Points.Any(p => p.Valid && p.Sim.Level == PressureLevel.Over); i++)
        {
            to *= 1.06;
            Assert.True(ladder.To.Commit(to.ToString(Loc.Culture)));
            ladder.RefreshNow();
        }
        var points = ladder.Sweep!.Points;
        int over = Enumerable.Range(0, points.Count).First(i => points[i].Valid && points[i].Sim.Level == PressureLevel.Over);
        return (shell, over - 1, over);
    }

    [Fact]
    public void Set_it_anyway_sets_the_step_that_was_asked_about()
    {
        var (shell, under, over) = LadderPastTheLimit();
        using var _shell = shell;
        var (ladder, session) = (shell.Ladder, shell.Session!);
        double asked = ladder.Sweep!.Points[over].Value;

        ladder.Select(over);
        var question = shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.True(shell.ConfirmOpen);
        Assert.Contains(ladder.OverLimitQuestion().Text, shell.ConfirmText);
        // the selection moves while the question is open (a key, a click that got through)
        ladder.Select(over + 1 < ladder.Sweep.Points.Count ? over + 1 : under);
        shell.Answer("secondary");
        Assert.True(question.IsCompleted);
        Assert.Equal(asked, session.GetBase(Fields.Charge), 9);
    }

    [Fact]
    public void A_step_of_a_ladder_that_was_run_again_is_not_applied()
    {
        var (shell, _, over) = LadderPastTheLimit();
        using var _shell = shell;
        var (ladder, session) = (shell.Ladder, shell.Session!);
        double charge = session.GetBase(Fields.Charge);

        ladder.Select(over);
        var step = ladder.Picked()!;
        Assert.True(step.OverLimit);
        Assert.False(ladder.Apply(step));   // not without the question
        ladder.RefreshNow();                // the ladder is run again: the step belongs to the one before
        Assert.NotSame(step.Sweep, ladder.Sweep);
        Assert.False(ladder.Apply(step, overLimitConfirmed: true));
        Assert.Equal(charge, session.GetBase(Fields.Charge));
        Assert.Equal("The ladder changed. Check the step again.", shell.Toast);
    }

    // ── S5: the question is announced ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_question_is_spoken_title_first()
    {
        var (shell, _, over) = LadderPastTheLimit();
        using var _shell = shell;
        shell.Ladder.Select(over);
        var question = shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.True(shell.ConfirmOpen);
        Assert.StartsWith(shell.ConfirmTitle, shell.ConfirmSpoken);
        Assert.Contains(shell.ConfirmText, shell.ConfirmSpoken);
        shell.Answer("cancel");
        Assert.True(question.IsCompleted);
    }

    // ── S7: the explanation card ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_what_changed_run_is_cancelled_by_the_next_one_and_by_closing_the_card()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Post = a => a();
        canvas.Show(session.RunNow());
        Assert.True(canvas.PinCurrent());
        var pin = canvas.Pins[0];
        pin.ExplainCommand.Execute(null);   // opening the card does not wait
        await canvas.Explaining.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.True(canvas.HasExplain && canvas.ExplainEmpty);

        // a change of the load waits first; the next change takes its place before it ever runs
        canvas.ExplainDelay = TimeSpan.FromMinutes(5);
        session.SetBase(Fields.Charge, session.GetBase(Fields.Charge) * 0.98);
        canvas.Show(session.RunNow());
        var first = canvas.Explaining;
        Assert.False(first.IsCompleted);
        session.SetBase(Fields.Charge, session.GetBase(Fields.Charge) * 0.99);
        canvas.Show(session.RunNow());
        var second = canvas.Explaining;
        Assert.NotSame(first, second);
        await first.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);
        Assert.Empty(canvas.ExplainRows);

        // closing the card stops the one that is waiting
        pin.ExplainCommand.Execute(null);
        Assert.False(canvas.HasExplain);
        await second.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Empty(canvas.ExplainRows);

        // and without the wait the lines come as before
        canvas.ExplainDelay = TimeSpan.Zero;
        pin.ExplainCommand.Execute(null);
        await canvas.Explaining.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Single(canvas.ExplainRows, r => !r.Rest);
        Assert.False(canvas.ExplainModelChanged);
    }

    [Fact]
    public async Task The_card_says_when_the_model_changed_since_the_pin()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Post = a => a();
        canvas.ExplainDelay = TimeSpan.Zero;
        canvas.Show(session.RunNow());
        Assert.True(canvas.PinCurrent());
        canvas.Pins[0].ExplainCommand.Execute(null);
        await canvas.Explaining.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.False(canvas.ExplainModelChanged);

        shell.Bnp1 = true;
        canvas.Show(session.RunNow());
        await canvas.Explaining.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(canvas.ExplainModelChanged);

        shell.Bnp1 = false;
        canvas.Show(session.RunNow());
        await canvas.Explaining.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.False(canvas.ExplainModelChanged);
    }

    // ── S6: the database is looked for where GMP keeps it ────────────────────────────────────────────────────

    [Fact]
    public void The_database_is_looked_for_beside_Ogive_first_then_where_GMP_keeps_it()
    {
        string root = TestHome.NewFolder("pc");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive-0.11.1-win-x64", "Ogive")).FullName;
        string appData = Directory.CreateDirectory(Path.Combine(root, "AppData", "GRTMultiPlatform")).FullName;
        string plain = ReloadingDb.PlainFolder(appData);

        // nothing anywhere: the file beside Ogive is the first place, GMP's user folder is not named without its files
        var none = Database.Candidates(null, ogive, appData).ToList();
        Assert.Equal(Path.Combine(ogive, Database.FileName), none[0]);
        Assert.DoesNotContain(plain, none);

        // the database imported in GMP: its plain files, right after the file beside Ogive
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "propellant.xml"), "<x/>");
        Assert.True(ReloadingDb.HasPlainFiles(plain));
        var found = Database.Candidates(null, ogive, appData).ToList();
        Assert.Equal([Path.Combine(ogive, Database.FileName), plain], found.Take(2));

        // an older GMP unzipped beside Ogive's zip folder, with the database beside its exe
        string old = Directory.CreateDirectory(Path.Combine(root, "Downloads", "GMP-old", "GMP")).FullName;
        File.WriteAllText(Path.Combine(old, "GRTMultiPlatform.exe"), "");
        // a portable GMP with its own imported database
        string portable = Directory.CreateDirectory(Path.Combine(root, "Downloads", "GMP-portable")).FullName;
        File.WriteAllText(Path.Combine(portable, "GRTMultiPlatform.exe"), "");
        string portablePlain = ReloadingDb.PlainFolder(Path.Combine(portable, UserDb.PortableFolderName));
        Directory.CreateDirectory(portablePlain);
        File.WriteAllText(Path.Combine(portablePlain, "propellant.xml"), "<x/>");
        // a folder that is not GMP's
        Directory.CreateDirectory(Path.Combine(root, "Downloads", "Photos"));

        Assert.Equal(2, Database.GmpFoldersNear(ogive).Count);
        Assert.True(Database.IsGmpFolder(old) && Database.IsGmpFolder(portable));
        found = Database.Candidates(null, ogive, appData).ToList();
        Assert.Equal(Path.Combine(ogive, Database.FileName), found[0]);
        Assert.Equal(plain, found[1]);
        Assert.Contains(Path.Combine(old, Database.FileName), found);
        Assert.True(found.IndexOf(portablePlain) < found.IndexOf(Path.Combine(portable, Database.FileName)));
        Assert.True(found.IndexOf(portablePlain) > 1);
        Assert.DoesNotContain(found, f => f.Contains("Photos"));

        // an explicit path is the only place
        Assert.Equal(["/somewhere/else.db"], Database.Candidates("/somewhere/else.db", ogive, appData));
        // the home folder is never searched
        Assert.Empty(Database.GmpFoldersNear(ogive, home: Path.Combine(root, "Downloads", "Ogive-0.11.1-win-x64", "Ogive", "x")));
    }

    // ── nits ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Whole_shares_add_up_however_far_off_the_total_is()
    {
        Assert.Equal([3, -2, 1], CanvasViewModel.Allot([2.6, -2.4, 0.4], 2));
        Assert.Equal(10, CanvasViewModel.Allot([1.2, 1.2, 1.2], 10).Sum());
        Assert.Equal(-9, CanvasViewModel.Allot([0.4, 0.4], -9).Sum());
        Assert.Empty(CanvasViewModel.Allot([], 3));
    }

    [Theory]
    [InlineData("COM0")]
    [InlineData("lpt0.txt")]
    [InlineData("COM¹")]
    [InlineData("LPT³")]
    [InlineData("con")]
    public void Every_Windows_device_name_is_kept_out_of_file_names(string name) => Assert.StartsWith("_", Format.FileName(name));

    [Fact]
    public void Sweeps_do_not_run_the_other_model_for_every_point()
    {
        var settings = new Settings { Model = InteriorModel.Bnp1, CompareGrt = true, Bnp1Powder = _ => null };
        Assert.False(LadderSweep.Pinned(Doc(0), settings).CompareGrt);
        Assert.True(settings.CompareGrt);
    }

    [Fact]
    public void A_card_without_a_limit_shows_no_unit_after_the_dash()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var session = shell.Session!;
        shell.Canvas.Show(session.RunNow());
        Assert.True(shell.LoadCard()!.HasLimit);
        session.SetBase(Fields.MaxPressure, 0);
        shell.Canvas.Show(session.RunNow());
        var card = shell.LoadCard()!;
        Assert.Equal("–", card.LimitText);
        Assert.False(card.HasLimit);
    }

    [Fact]
    public void Japanese_Chinese_and_Korean_fonts_are_named_for_every_system()
    {
        var ja = Fonts.Fallbacks("ja");
        foreach (var family in new[] { "Yu Gothic UI", "Microsoft YaHei", "Malgun Gothic", "Hiragino Sans", "PingFang SC", "Apple SD Gothic Neo", "Noto Sans CJK JP" })
            Assert.Contains(family, ja);
        Assert.Equal("Yu Gothic UI", ja[0]);
        Assert.StartsWith("Microsoft YaHei", Fonts.Fallbacks("zh")[0]);
        Assert.Equal("Malgun Gothic", Fonts.Fallbacks("ko-KR")[0]);
        Assert.Equal("Yu Gothic UI", Fonts.Fallbacks("")[0]);
        Assert.Equal(Fonts.Fallbacks("de").Count, Fonts.Options("de").FontFallbacks!.Count);
    }
}
