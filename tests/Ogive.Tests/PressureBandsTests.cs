using System.Xml.Linq;
using Avalonia.Media;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Canvas;
using Xunit;

namespace Ogive.Tests;

/// <summary>The pressure colours from the user's spec: where they start (ten times the shot-start
/// pressure, at most Pmax −30 %), their colour and strength at each band, the three dashed lines, and the slider's
/// charges for them from a real charge sweep.</summary>
[Collection("Language")]
public sealed class PressureBandsTests
{
    static readonly Color Silver = Color.Parse("#C3CED9"), Orange = Color.Parse("#FF7A14"), Red = Color.Parse("#DC2626");

    [Fact]
    public void The_colours_start_at_ten_times_the_shot_start_or_Pmax_minus_30_percent_if_that_is_lower()
    {
        Assert.Equal(2000, PressureBands.Of(4000, 200)!.Start, 9);      // 10 × 200 = 2,000, under 2,800
        Assert.Equal(2800, PressureBands.Of(4000, 300)!.Start, 9);      // 10 × 300 = 3,000 is above Pmax −30 %
        Assert.Equal(2800, PressureBands.Of(4000, null)!.Start, 9);     // no shot start: Pmax −30 %
        Assert.Equal(2800, PressureBands.Of(4000, 0)!.Start, 9);
        Assert.Equal(2800, PressureBands.Of(4000, double.NaN)!.Start, 9);
        foreach (double? none in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity })
            Assert.Null(PressureBands.Of(none, 200));
    }

    [Fact]
    public void Each_band_has_the_specs_colour_and_strength()
    {
        Assert.Equal(Silver, PressureBands.Silver);
        Assert.Equal(Orange, PressureBands.Orange);
        Assert.Equal(Red, PressureBands.Red);
        var b = PressureBands.Of(4000, 200)!;
        void Is(double bar, Color colour, double alpha)
        {
            var (c, a) = b.At(bar);
            Assert.Equal(alpha, a, 6);
            if (alpha > 0) Assert.Equal(colour, c);
        }
        Is(0, Silver, 0);            // 0 to IP×10: clear
        Is(1999, Silver, 0);
        Is(2000, Silver, 0);         // IP×10 to −25 %: clear to silver 28 %
        Is(2500, Silver, 0.14);
        Is(2999.999, Silver, 0.28);
        Is(3000, Silver, 0.32);      // −25 % to −15 %: silver 32 %
        Is(3399, Silver, 0.32);
        Is(3400, Silver, 0.28);      // −15 % to −10 %: silver 28 % to orange 42 %
        Assert.Equal(0.35, b.At(3500).Alpha, 6);
        Is(3600, Orange, 0.42);      // −10 % to −5 %: orange 42 %
        Is(3750, Orange, 0.42);
        Is(3800, Orange, 0.42);      // −5 % to Pmax: orange 42 % to red 32 %
        Assert.Equal(0.37, b.At(3900).Alpha, 6);
        Is(4000, Red, 0.32);         // above Pmax: red 32 %
        Is(9000, Red, 0.32);
        Assert.Equal([3000, 3400, 4000], b.Lines);
    }

    [Fact]
    public void A_slider_charge_for_each_band_from_a_real_sweep_climbs_with_the_pressure()
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        double mc = LoadEdit.GetBase(new LoadDocument(new XDocument(xml)), Fields.Charge);
        var sweep = LadderSweep.Run(xml, new Settings(), mc * 0.6, mc * 1.3, 24, TestContext.Current.CancellationToken);
        Assert.True(sweep.MaxAllowedBar > 0);
        var at = CanvasViewModel.BandCharges(sweep);
        Assert.Equal(5, at.Length);
        var found = at.Where(c => !double.IsNaN(c)).ToList();
        Assert.True(found.Count >= 2, "the sweep should reach at least two bands");
        for (int i = 1; i < found.Count; i++) Assert.True(found[i] >= found[i - 1], "the band charges go down");
        // −25 %: the peak pressure there is 75 % of the limit
        if (!double.IsNaN(at[1]) && at[1] > sweep.Points[0].Value)
        {
            var one = LadderSweep.Run(xml, new Settings(), at[1], at[1], 2, TestContext.Current.CancellationToken).Points[0];
            Assert.InRange(one.PressureBar / sweep.MaxAllowedBar, 0.74, 0.76);
        }
    }

    [Fact]
    public void Line_words_are_kept_apart_and_inside()
    {
        var tops = CurveChart.LabelTops([100, 96, 60], 12, 0, 200);
        Assert.Equal(100 - 6, tops[0], 9);
        Assert.True(tops[1] <= tops[0] - 12, "−15 % overlaps −25 %");
        Assert.Equal(60 - 6, tops[2], 9);
        var squeezed = CurveChart.LabelTops([5, 3, 1], 12, 0, 200);
        Assert.True(squeezed.All(t => t >= 0));
        Assert.True(squeezed[0] >= squeezed[1] + 12 && squeezed[1] >= squeezed[2] + 12);
    }
}
