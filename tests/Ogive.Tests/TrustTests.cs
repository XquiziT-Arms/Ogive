using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>the trust rules: nothing on a page reads as a recommended maximum, nothing points at more powder
/// when that would cross the pressure limit or come near it, and the numbers on screen agree with each other.</summary>
public class TrustTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    /// <summary>A charge ladder of the first example that runs well past its limit.</summary>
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
        int under = Enumerable.Range(0, points.Count).Last(i => points[i].Valid && points[i].Sim.Level != PressureLevel.Over && i < over);
        return (shell, under, over);
    }

    [Fact]
    public void The_ladder_opens_on_the_loads_own_step_not_on_the_highest_under_the_limit()
    {
        var (shell, _, _) = LadderPastTheLimit();
        using var _shell = shell;
        var ladder = shell.Ladder;
        Assert.True(ladder.HasSelection);
        Assert.True(ladder.Rows[ladder.Selected].IsLoad);
    }

    [Fact]
    public void A_step_over_the_limit_is_not_applied_with_one_click()
    {
        var (shell, under, over) = LadderPastTheLimit();
        using var _shell = shell;
        var (ladder, session) = (shell.Ladder, shell.Session!);
        double charge = session.GetBase(Fields.Charge);

        ladder.Select(over);
        Assert.True(ladder.SelectedOverLimit);
        Assert.False(ladder.ApplySelected());
        Assert.Equal(charge, session.GetBase(Fields.Charge));

        // the button asks first, and the only way on is the quiet second button
        var asked = shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.True(shell.ConfirmOpen);
        Assert.Equal("", shell.ConfirmPrimary);
        Assert.Contains("simulation, not load data", shell.ConfirmText);
        shell.Answer("cancel");
        Assert.True(asked.IsCompleted);
        Assert.Equal(charge, session.GetBase(Fields.Charge));

        asked = shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");
        Assert.True(asked.IsCompleted);
        Assert.Equal(ladder.Sweep!.Points[over].Value, session.GetBase(Fields.Charge), 9);
        shell.Undo();
        Assert.Equal(charge, session.GetBase(Fields.Charge), 9);

        // a step under the limit needs no question
        ladder.RefreshNow();
        ladder.Select(under);
        Assert.False(ladder.SelectedOverLimit);
        asked = shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.False(shell.ConfirmOpen);
        Assert.True(asked.IsCompleted);
        Assert.Equal(ladder.Sweep!.Points[under].Value, session.GetBase(Fields.Charge), 9);
    }

    [Fact]
    public void The_ladder_counts_the_steps_under_the_limit_and_names_no_maximum()
    {
        var (shell, _, _) = LadderPastTheLimit();
        using var _shell = shell;
        var ladder = shell.Ladder;
        var points = ladder.Sweep!.Points;
        int under = points.Count(p => p.Valid && p.Sim.Level != PressureLevel.Over);
        Assert.Equal($"{under} of {points.Count(p => p.Valid)}", ladder.UnderTitle);
        Assert.StartsWith("The simulation crosses the limit between", ladder.UnderDetail);
    }

    // ── barrel-time advice ───────────────────────────────────────────────────────────────────────────────────

    static LadderSweep ChargeSweep(System.Xml.Linq.XDocument load, Simulation sim, double upTo = 1.3) =>
        LadderSweep.Run(load, new Settings(), sim.ChargeKg * 0.8, sim.ChargeKg * upTo, 24);

    /// <summary>The peak-pressure ratio of the load at the charge that gives a barrel time.</summary>
    static double RatioAtBarrelTime(System.Xml.Linq.XDocument load, Simulation sim, double ms)
    {
        double lo = sim.ChargeKg, hi = sim.ChargeKg * 1.6;
        for (int i = 0; i < 40; i++)
        {
            double mid = (lo + hi) / 2;
            var at = Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, mid), new Settings());
            if (!at.HasNumbers || at.Result.BulletLeadTime10Pmax < ms) hi = mid; else lo = mid;
        }
        return Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, lo), new Settings()).PressureRatio;
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void More_powder_is_only_named_for_a_node_clear_of_the_limit(string name)
    {
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var sim = Simulation.Run(load, new Settings());
        Assert.True(sim.MaxAllowedBar > 0);
        var sweep = ChargeSweep(load, sim);
        int more = 0;
        foreach (var node in BarrelTiming.Of(sim).Nodes)
        {
            var reach = BarrelTiming.Reach(node, sim, sweep);
            if (node.Toward != ObtTool.Powder.More) { Assert.Equal(NodeReach.Open, reach); continue; }
            more++;
            double ratio = RatioAtBarrelTime(load, sim, node.TimeMs);
            // the sweep is read between its steps, so allow one percent at the borders
            if (reach == NodeReach.Open) Assert.True(ratio < 0.91, $"{node.Name}: open at {ratio:P1}");
            if (reach == NodeReach.NearLimit) Assert.InRange(ratio, 0.89, 1.01);
            if (reach == NodeReach.PastLimit) Assert.True(ratio > 0.99, $"{node.Name}: past at {ratio:P1}");
            Assert.NotEqual(NodeReach.Unknown, reach);
        }
        Assert.True(more > 0);
    }

    [Fact]
    public void Over_the_limit_no_node_asks_for_more_powder_and_without_a_sweep_nothing_is_promised()
    {
        var load = GrtLoadFile.Open(Load(0)).Snapshot();
        var sim = Simulation.Run(load, new Settings());
        foreach (var node in BarrelTiming.Of(sim).Nodes.Where(n => n.Toward == ObtTool.Powder.More))
            Assert.NotEqual(NodeReach.Open, BarrelTiming.Reach(node, sim, null));

        var hot = Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, sim.ChargeKg * 1.25), new Settings());
        Assert.Equal(PressureLevel.Over, hot.Level);
        foreach (var node in BarrelTiming.Of(hot).Nodes.Where(n => n.Toward == ObtTool.Powder.More))
            Assert.Equal(NodeReach.PastLimit, BarrelTiming.Reach(node, hot, null));
    }

    [Fact]
    public void The_canvas_never_says_more_powder_for_a_node_past_or_near_the_limit()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var session = shell.Session!;
        var sim = session.RunNow();
        var canvas = shell.Canvas;
        canvas.Show(sim);
        // before the charge sweep has come back nothing is promised
        Assert.DoesNotContain(canvas.TimingRows, r => r.Hint == "More powder");
        // the canvas's own zone sweep (started by the load opening) is dropped and waited out: only the sweep shown
        // here is on the canvas, and it is the one every row is checked against
        canvas.DropZoneSweep();
        var charges = ChargeSweep(session.Doc.Snapshot(), sim);
        canvas.ShowZones(charges);
        Assert.False(canvas.ZonesStale);
        var nodes = BarrelTiming.Of(sim, canvas.HalfNodes).Nodes;
        Assert.Equal(nodes.Count, canvas.TimingRows.Count);
        for (int i = 0; i < nodes.Count; i++)
        {
            var reach = BarrelTiming.Reach(nodes[i], sim, charges);
            var row = canvas.TimingRows[i];
            if (row.Hint == "More powder") Assert.Equal(NodeReach.Open, reach);
            if (reach == NodeReach.PastLimit && nodes[i].Level == ObtTool.NodeLevel.Normal)
            {
                Assert.Equal("Past the limit", row.Hint);
                Assert.Equal("lock", row.Icon);
            }
        }
        Assert.Equal(canvas.TimingRows.Any(r => r.Hint == "Past the limit"), canvas.HasReachNote);
    }

    // ── numbers that agree with each other ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(2878.4, 2799.6, "+78 ft/s")]     // 2,878 beside 2,800: never +79
    [InlineData(2799.6, 2878.4, "−78 ft/s")]
    [InlineData(2800.4, 2799.6, "±0 ft/s")]
    [InlineData(61234.5, 60000.2, "+1,235 ft/s")]
    public void A_difference_is_the_difference_of_the_numbers_shown(double now, double then, string expected) =>
        Assert.Equal(expected, CanvasViewModel.Signed(now, then, "ft/s"));

    [Theory]
    [InlineData(0.874, "87")]
    [InlineData(0.8664, "87")]     // Rounded, not cut (86.64 % was "86")
    [InlineData(0.8999, "90")]
    [InlineData(0.9, "90")]
    [InlineData(0.98, "98")]
    [InlineData(0.9894, "99")]
    [InlineData(0.99, "99.0")]     // a tenth between 99 and 101 %
    [InlineData(0.994, "99.4")]
    [InlineData(0.99496, "99.4")]  // never "at the limit" (99.5) while the badge says near
    [InlineData(0.9962, "99.6")]   // never "100 %" beside "Near the limit"
    [InlineData(0.99999, "99.9")]
    [InlineData(1.0, "100.0")]     // at the limit is over: never under 100
    [InlineData(1.0163, "102")]    // 101.63 % was "101"
    [InlineData(1.0096, "101.0")]
    [InlineData(1.049, "105")]
    public void Percent_of_the_limit_is_rounded_and_never_crosses_a_level(double ratio, string expected) =>
        Assert.Equal(expected, Format.OfLimit(ratio));

    /// <summary>The percent of the limit and the badge never disagree, at any ratio near the levels.</summary>
    [Fact]
    public void Percent_of_the_limit_and_the_badge_never_disagree()
    {
        for (int i = 85_000; i <= 105_000; i++)
        {
            double ratio = i / 100_000.0, shown = double.Parse(Format.OfLimit(ratio), Loc.Culture);
            if (ratio < 1) Assert.True(shown < 100, $"{ratio}: {shown}");
            else Assert.True(shown >= 100, $"{ratio}: {shown}");
            if (ratio < 0.995) Assert.True(shown < 99.5, $"{ratio}: {shown}");
            Assert.True(Math.Abs(shown - ratio * 100) <= 0.5 + 1e-9, $"{ratio}: {shown}");
        }
    }

    [Fact]
    public void The_footer_does_not_repeat_the_badge()
    {
        var load = GrtLoadFile.Open(Load(0)).Snapshot();
        var sim = Simulation.Run(load, new Settings());
        double kg = sim.ChargeKg;
        Simulation near = sim;
        for (int i = 0; i < 60 && near.Level != PressureLevel.Near; i++)
            near = Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, kg *= near.Level == PressureLevel.Over ? 0.99 : 1.01), new Settings());
        Assert.Equal(PressureLevel.Near, near.Level);
        Assert.Contains(near.Notices(), n => n.RepeatsBadge);

        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.Canvas.Show(near);
        Assert.Equal("Near the limit", shell.Canvas.LevelText);
        Assert.DoesNotContain(shell.Canvas.Notices, n => n.Text.Contains("within 10 %"));
    }
}

/// <summary>the craft rules that can be said in numbers.</summary>
public class CraftTests
{
    [Theory]
    [InlineData(2736, 3000)]      // was 4,000: a third of the plot empty
    [InlineData(63091, 70000)]    // was 80,000
    [InlineData(100, 125)]
    public void A_chart_leaves_little_air_above_its_highest_value(double highest, double top)
    {
        Assert.Equal(top, Ogive.Controls.CurveChart.Top(highest), 9);
        Assert.True(Ogive.Controls.CurveChart.Top(highest) >= highest * 1.06 - 1e-9);
    }

    [Theory]
    [InlineData(Avalonia.Input.Key.K, true)]
    [InlineData(Avalonia.Input.Key.S, true)]
    [InlineData(Avalonia.Input.Key.D, false)]   // no pinning a variant from inside a text box
    [InlineData(Avalonia.Input.Key.U, false)]   // nor switching units
    [InlineData(Avalonia.Input.Key.L, false)]
    [InlineData(Avalonia.Input.Key.B, false)]
    [InlineData(Avalonia.Input.Key.Z, false)]   // the box has its own undo
    [InlineData(Avalonia.Input.Key.Y, false)]
    public void Shortcuts_that_change_the_load_or_the_view_do_not_fire_while_typing(Avalonia.Input.Key key, bool runs) =>
        Assert.Equal(runs, Shortcuts.RunsWhileTyping(key, false));

    public static IEnumerable<TheoryDataRow<string, string, string, double>> TextPairs()
    {
        // (theme, text token, background token, least contrast): WCAG AA for text is 4.5
        foreach (string theme in new[] { "dark", "light" })
        {
            foreach (string text in new[] { "Text", "TextMuted", "TextFaint", "AccentInk", "Ok", "Warn", "Danger" })
            foreach (string on in new[] { "Bg", "Surface", "Raised", "Hover" })   // Hover: a row or field under the pointer
                yield return new(theme, text, on, 4.5);
            yield return new(theme, "Velocity", "Hover", 4.5);
            yield return new(theme, "AccentText", "Accent", 4.5);
            yield return new(theme, "AccentText", "AccentHover", 4.5);
            yield return new(theme, "AccentChip", "AccentSoft/Surface", 4.5);
            yield return new(theme, "Ok", "OkSoft/Surface", 4.5);
            yield return new(theme, "Warn", "WarnSoft/Surface", 4.5);
            yield return new(theme, "Danger", "DangerSoft/Surface", 4.5);
            // the ★ assistants: an icon, so WCAG's 3:1 for non-text, on everything its button sits on or
            // turns into (Hover under the pointer, Border pressed; the search box draws it on Raised)
            foreach (string on in new[] { "Bg", "Surface", "Raised", "Hover", "Border" })
                yield return new(theme, "Star", on, 3);
            yield return new(theme, "StarHover", "Hover", 3);
            yield return new(theme, "StarHover", "Border", 3);
        }
    }

    [Theory]
    [MemberData(nameof(TextPairs))]
    public void Text_colours_meet_AA_in_both_themes(string theme, string text, string on, double least)
    {
        var p = theme == "dark" ? Ogive.Design.Palette.Dark : Ogive.Design.Palette.Light;
        Avalonia.Media.Color Get(string name) => (Avalonia.Media.Color)typeof(Ogive.Design.Palette).GetProperty(name)!.GetValue(p)!;
        var parts = on.Split('/');
        var background = parts.Length == 2 ? Ogive.Design.Palette.Over(Get(parts[0]), Get(parts[1])) : Get(parts[0]);
        double ratio = Ogive.Design.Palette.Contrast(Get(text), background);
        Assert.True(ratio >= least, $"{theme}: {text} on {on} is {ratio:0.00}:1");
    }

    [Theory]
    [InlineData("dark", "Accent")]
    [InlineData("dark", "Warn")]
    [InlineData("dark", "Danger")]
    [InlineData("light", "Accent")]
    [InlineData("light", "Warn")]
    [InlineData("light", "Danger")]
    public void The_star_orange_is_its_own_colour_apart_from_the_brass_and_the_states(string theme, string other)
    {
        // The ★ is orange, but must not read as the brass accent, a warning or a danger (CIE76 distance);
        // Its hover colour too, and the distance gives (19 or more)
        var p = theme == "dark" ? Ogive.Design.Palette.Dark : Ogive.Design.Palette.Light;
        var o = (Avalonia.Media.Color)typeof(Ogive.Design.Palette).GetProperty(other)!.GetValue(p)!;
        foreach (var (name, star) in new[] { ("Star", p.Star), ("StarHover", p.StarHover) })
        {
            double d = DeltaE(star, o);
            Assert.True(d >= 19, $"{theme}: {name} and {other} are only {d:0.0} apart");
        }
    }

    static double DeltaE(Avalonia.Media.Color a, Avalonia.Media.Color b)
    {
        static (double L, double A, double B) Lab(Avalonia.Media.Color c)
        {
            static double Lin(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            double r = Lin(c.R), g = Lin(c.G), bl = Lin(c.B);
            double x = (r * 0.4124 + g * 0.3576 + bl * 0.1805) / 0.95047, y = r * 0.2126 + g * 0.7152 + bl * 0.0722,
                z = (r * 0.0193 + g * 0.1192 + bl * 0.9505) / 1.08883;
            static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
            return (116 * F(y) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
        }
        var (l1, a1, b1) = Lab(a);
        var (l2, a2, b2) = Lab(b);
        return Math.Sqrt((l1 - l2) * (l1 - l2) + (a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void The_three_text_levels_are_a_clear_step_apart_in_both_themes(string theme)
    {
        // 0.8 review: light TextFaint was 1.11:1 from TextMuted, so the two levels looked the same
        var p = theme == "dark" ? Ogive.Design.Palette.Dark : Ogive.Design.Palette.Light;
        Assert.True(Ogive.Design.Palette.Contrast(p.TextMuted, p.TextFaint) >= 1.25, $"{theme}: TextMuted and TextFaint too close");
        Assert.True(Ogive.Design.Palette.Contrast(p.Text, p.TextMuted) >= 2, $"{theme}: Text and TextMuted too close");
    }
}

/// <summary>Less motion switches the app-wide tween switch, which every shell sets as it is built: run alone, so no
/// shell built by a test running alongside sets it back between the switch and the look (seen under load).</summary>
[Collection("Language")]
public class MotionTests
{
    [Fact]
    public void Less_motion_is_remembered_and_switches_every_tween_off()
    {
        var prefs = new Prefs { ReduceMotion = false };
        TestHome.Scope();
        using var shell = new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        Assert.True(shell.MotionOn);
        Assert.True(Ogive.Design.Tokens.Motion);
        shell.ToggleReduceMotion();
        Assert.True(prefs.ReduceMotion);
        Assert.False(shell.MotionOn);
        Assert.False(Ogive.Design.Tokens.Motion);
        shell.ToggleReduceMotion();
        Assert.True(Ogive.Design.Tokens.Motion);
    }
}
