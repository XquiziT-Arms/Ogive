using Avalonia;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;
using Xunit;

namespace Ogive.Tests;

/// <summary>Gordon's pressure zone (Pmax −15 % to −25 %) on the pressure charts: there with a max pressure, at 75 % and
/// 85 % of it, absent without one; its words in every language; its colours readable in both themes; its label kept off
/// the curve.</summary>
[Collection("Language")]
public sealed class PressureZoneTests
{
    static readonly double[] Times = [0, 0.5, 1];
    static readonly double[] Bars = [0, 3000, 500];

    [Fact]
    public void A_limit_gives_the_zone_from_75_to_85_percent_of_it()
    {
        var zone = PressureZone.Of(4000);
        Assert.NotNull(zone);
        Assert.Equal(3000, zone!.Low, 9);
        Assert.Equal(3400, zone.High, 9);
        Assert.Equal(new PressureZone(3000, 3400), new ChartModel(Times, Bars, ChartTone.Pressure, "ms", "bar") { Limit = 4000 }.Zone);
        Assert.Equal(new PressureZone(45000, 51000),
            new LadderChartModel([new(40, 800, 50000, true), new(41, 820, 52000, true)], "gr", "fps", "psi") { PressureLimit = 60000 }.Zone);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-3800.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void No_max_pressure_no_zone(double? limit)
    {
        Assert.Null(PressureZone.Of(limit));
        Assert.Null(new ChartModel(Times, Bars, ChartTone.Pressure, "ms", "bar") { Limit = limit }.Zone);
        Assert.Null(new LadderChartModel([new(40, 800, 3000, true), new(41, 820, 3100, true)], "gr", "m/s", "bar") { PressureLimit = limit }.Zone);
        Assert.Null(ChartModel.Empty.Zone);
    }

    [Fact]
    public void The_canvas_pressure_charts_carry_the_zone_of_the_loads_limit_and_velocity_and_burn_do_not()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var sim = shell.Session!.RunNow();
        shell.Canvas.Show(sim);
        Assert.True(sim.MaxAllowedBar > 0);
        foreach (var chart in new[] { shell.Canvas.PressureChart!, shell.Canvas.TravelChart! })
        {
            var zone = Assert.IsType<PressureZone>(chart.Zone);
            Assert.Equal(chart.Limit!.Value * 0.75, zone.Low, 9);
            Assert.Equal(chart.Limit!.Value * 0.85, zone.High, 9);
        }
        Assert.Null(shell.Canvas.VelocityChart!.Zone);
        Assert.Null(shell.Canvas.BurnChart!.Zone);
    }

    [Fact]
    public void The_label_is_written_in_every_language_with_its_own_percent()
    {
        try
        {
            Loc.Use("en");
            Assert.Equal("Pmax −15 % to −25 %", PressureZone.Label);
            Loc.Use("de");
            Assert.Equal("Pmax −15 % bis −25 %", PressureZone.Label);
            Loc.Use("ja");
            Assert.Equal("Pmax −15%〜−25%", PressureZone.Label);
            foreach (var code in Loc.Languages.Select(l => l.Code))
            {
                Loc.Use(code);
                Assert.True(Loc.Texts(code).ContainsKey("Chart.PmaxZone"), code);
                Assert.StartsWith("Pmax", PressureZone.Label);
                Assert.Contains("15", PressureZone.Label);
                Assert.Contains("25", PressureZone.Label);
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void A_screen_reader_hears_the_zone_with_its_values()
    {
        Loc.Use("en");
        Assert.Equal("Pmax −15 % to −25 %: from 3,000 bar to 3,400 bar", new PressureZone(3000, 3400).Words(0, "bar"));
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void The_zone_shows_and_its_label_reads_at_4_5_to_1_on_it_in_both_themes(string theme)
    {
        var p = theme == "dark" ? Palette.Dark : Palette.Light;
        var onCard = Palette.Over(PressureZone.Wash(p), p.Surface);
        Assert.NotEqual(p.Surface, onCard);   // the shade is there
        // the ladder's pressure panel is tinted green under the limit and red past it
        foreach (var under in new[] { p.Surface, Palette.Over(Palette.Mix(p.Ok, 0.05), p.Surface), Palette.Over(Palette.Mix(p.Danger, 0.07), p.Surface) })
        {
            var shade = Palette.Over(PressureZone.Wash(p), under);
            double ratio = Palette.Contrast(PressureZone.Ink(p), shade);
            Assert.True(ratio >= 4.5, $"{theme}: the zone's label is {ratio:0.00}:1 on the shade");
        }
        // quieter than the limit line: the shade stays far under the curve and the limit in contrast
        Assert.True(Palette.Contrast(p.Pressure, onCard) >= 2.5, $"{theme}: the pressure curve on the zone is {Palette.Contrast(p.Pressure, onCard):0.00}:1");
        Assert.True(Palette.Contrast(p.Danger, onCard) >= 3, $"{theme}: the limit on the zone is {Palette.Contrast(p.Danger, onCard):0.00}:1");
    }

    static readonly Rect Plot = new(46, 10, 400, 200);
    static readonly Size Label = new(110, 13);

    [Fact]
    public void The_label_goes_inside_the_zone_on_the_right_when_the_curve_is_elsewhere()
    {
        // the curve peaks on the left and ends low on the right
        IReadOnlyList<Point> curve = [new(46, 210), new(120, 20), new(200, 150), new(446, 190)];
        var at = PressureZone.Place(Plot, 60, 90, Label, [curve]);
        Assert.Equal(Plot.Right - 6 - Label.Width, at.X, 9);
        Assert.InRange(at.Y, 60, 90 - Label.Height);
    }

    [Fact]
    public void The_label_moves_left_when_the_curve_runs_through_or_above_the_right()
    {
        // the curve stays high on the right (a sense chart rising with temperature)
        IReadOnlyList<Point> curve = [new(46, 200), new(200, 180), new(446, 40)];
        var at = PressureZone.Place(Plot, 60, 90, Label, [curve]);
        Assert.Equal(Plot.Left + 6, at.X, 9);
        Assert.InRange(at.Y, 60, 90 - Label.Height);
        Assert.True(PressureZone.Free(new Rect(at, Label), [curve], under: true));
    }

    [Fact]
    public void A_zone_too_thin_for_its_label_puts_it_just_above_and_off_anything_taken()
    {
        IReadOnlyList<Point> curve = [new(46, 205), new(446, 205)];
        var at = PressureZone.Place(Plot, 60, 66, Label, [curve]);
        Assert.Equal(60 - Label.Height - 2, at.Y, 9);
        Assert.Equal(Plot.Right - 6 - Label.Width, at.X, 9);
        // the limit's words sit there: the label goes to the left
        var taken = new Rect(Plot.Right - 60, 40, 60, 14);
        var moved = PressureZone.Place(Plot, 60, 66, Label, [curve], [taken]);
        Assert.Equal(Plot.Left + 6, moved.X, 9);
        Assert.False(taken.Intersects(new Rect(moved, Label)));
    }
}
