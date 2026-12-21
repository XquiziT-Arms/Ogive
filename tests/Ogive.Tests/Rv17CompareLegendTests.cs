using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Design;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>Compare's legend names each load's line as both charts draw it (four places, four line
/// styles from one <see cref="CurveChart.LineFor"/>), the first load's colour is the one both charts draw it in, and the
/// result cells use the language's own % and ms labels.</summary>
[Collection("Language")]
public class Rv17CompareLegendTests
{
    static async Task<YourDataViewModel> Compared(int slots)
    {
        var store = new SideStore(TestHome.NewFolder("rv17-compare"));
        var vm = new YourDataViewModel
        {
            Store = () => store, Say = _ => { }, SayProblem = (_, _) => { }, CurrentLoad = () => null, OpenLoads = () => [],
            FileWork = work => Task.FromResult(work()), RunCompare = work => Task.FromResult(work()),
        };
        vm.Open(UnitSet.Metric, YourDataViewModel.CompareTab);
        while (vm.Slots.Count < slots) vm.AddSlotCommand.Execute(null);
        for (int i = 0; i < slots; i++)
        {
            string n = GmpLoads.Examples[i % GmpLoads.Examples.Length];
            string path = GmpLoads.Path_(n);   // found now, so a GMP checkout without the loads skips here
            var src = new CompareSource("file:" + i + n, n, () => XDocument.Load(path));
            vm.CompareSources.Add(src);
            vm.Slots[i].Source = src;
        }
        await vm.CompareCommand.ExecuteAsync(null);
        Assert.True(vm.HasCurves);
        return vm;
    }

    [Fact]
    public async Task Four_loads_have_four_line_words_and_the_charts_stroke_each_with_its_own()
    {
        var vm = await Compared(YourDataViewModel.MaxSlots);
        Assert.Equal(4, vm.Slots.Select(s => s.Line).Distinct().Count());
        Assert.Equal(4, vm.CompareHeads.Select(h => h.Line).Distinct().Count());
        Assert.Equal(vm.Slots.Select(s => s.Line), vm.CompareHeads.Select(h => h.Line));
        // the drawing and the legend from the same place: each overlay's line style is the word of its head
        foreach (var chart in new[] { vm.ComparePressure, vm.CompareVelocity })
        {
            Assert.Equal(3, chart.Overlays.Count);
            for (int k = 0; k < 3; k++)
            {
                var o = chart.Overlays[k];
                Assert.Equal(k + 1, o.Slot);
                Assert.Equal(Loc.T("YourData.Compare." + CurveChart.LineFor(o.Slot)), vm.CompareHeads[k + 1].Line);
                Assert.Equal("pin" + o.ColorIndex, vm.CompareHeads[k + 1].Tone);
            }
        }
    }

    [Fact]
    public void Each_place_has_its_own_dash_pattern_and_the_first_is_solid()
    {
        Assert.Null(CurveChart.DashFor(0));
        var dashes = Enumerable.Range(1, 3).Select(i => CurveChart.DashFor(i)).ToList();
        Assert.All(dashes, d => Assert.NotNull(d));
        Assert.Equal(3, dashes.Select(d => string.Join(",", d!)).Distinct().Count());
        Assert.Equal([LineStyle.Solid, LineStyle.Dashed, LineStyle.Dotted, LineStyle.DashDot], Enumerable.Range(0, 4).Select(CurveChart.LineFor));
        // a pinned variant keeps its dashed line
        Assert.Equal(LineStyle.Dashed, CurveChart.LineFor(new ChartOverlay("pin", [0, 1], [0, 1], 0).Slot));
        // every word is in English
        foreach (var style in Enum.GetValues<LineStyle>()) Assert.True(Loc.Has("YourData.Compare." + style), style.ToString());
    }

    [Fact]
    public async Task The_first_loads_legend_colour_is_the_one_both_charts_draw_it_in()
    {
        var vm = await Compared(2);
        Assert.Equal(vm.ComparePressure.Tone, vm.CompareVelocity.Tone);
        foreach (var p in new[] { Palette.Dark, Palette.Light })
            Assert.Equal(CurveChart.ToneColor(p, vm.ComparePressure.Tone), CurveChart.ToneColor(p, vm.CompareVelocity.Tone));
        Assert.Equal(CurveChart.ToneName(vm.ComparePressure.Tone), vm.CompareHeads[0].Tone);
        Assert.Equal(CurveChart.ToneName(vm.CompareVelocity.Tone), vm.CompareHeads[0].Tone);
        Assert.Equal(vm.CompareHeads[0].Tone, vm.Slots[0].Tone);
        Assert.False(string.IsNullOrEmpty(vm.CompareHeads[0].Tone));
    }

    [Fact]
    public async Task Percent_and_milliseconds_cells_use_the_languages_labels()
    {
        try
        {
            Loc.Use("ja");   // "{0}%": no space before the sign
            var vm = await Compared(2);
            var gmp = Interior.Run(XDocument.Load(GmpLoads.Path_(GmpLoads.Examples[0])), new Settings());
            string Cell(string key) => vm.CompareResults.Single(l => l.Label == Loc.T(key)).Cells[0].Text;
            Assert.Equal(Loc.F("Common.Percent", Format.Percent(gmp.LoadRatio, 1)), Cell("YourData.Compare.Fill"));
            Assert.EndsWith("%", Cell("YourData.Compare.Fill"));
            Assert.DoesNotContain(" %", Cell("YourData.Compare.Fill"));
            Assert.Equal(Loc.F("Common.Percent", Format.Percent(gmp.z, 1)), Cell("YourData.Compare.Burnt"));
            Assert.Equal(Loc.F("Common.Milliseconds", Format.Milliseconds(gmp.MuzzleTime)), Cell("YourData.Compare.BarrelTime"));
        }
        finally { Loc.Use("en"); }
    }
}
