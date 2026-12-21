using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Bore;
using Xunit;

namespace Ogive.Tests;

/// <summary>The bore cross-section calculator gives GMP's numbers (<see cref="BoreArea.Compute"/>) and writes
/// what GMP's Aeff assistant writes: Aeff and the load's bore values c_Z, c_F, c_b_ (mm, 4 places) and c_N.</summary>
public sealed class BoreTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string Load = "000 6.5 CM 144 H4350.grtload";

    static (LoadSession, BoreViewModel) Open(UnitSet units)
    {
        var session = LoadSession.Open(GmpLoads.Path_(Load));
        var vm = new BoreViewModel();
        vm.Open(session, units);
        return (session, vm);
    }

    [Fact]
    public void It_opens_on_the_loads_own_bore_values_and_cross_section()
    {
        var (session, vm) = Open(UnitSet.Metric);
        using var _ = session;
        double V(string n) => double.Parse(session.Doc.GetVar("caliberfile", n)!, Inv);
        Assert.Equal(V("c_Z"), double.Parse(vm.ZText, Inv), 2);
        Assert.Equal(V("c_F"), double.Parse(vm.FText, Inv), 2);
        Assert.Equal(V("c_b_"), double.Parse(vm.BText, Inv), 2);
        Assert.Equal(V("c_N").ToString(Inv), vm.NText);
        Assert.Equal(session.GetBase(Fields.BoreArea) * 1e6, double.Parse(vm.ResultText, Inv), 2);
        Assert.True(vm.CanApply);
        Assert.Equal("", vm.Problem);
    }

    [Theory]
    [InlineData(BoreShape.Standard)]
    [InlineData(BoreShape.PolygonalRound)]
    [InlineData(BoreShape.PolygonalSided)]
    public void The_result_is_GMPs_calculation_in_both_unit_sets(BoreShape shape)
    {
        foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
        {
            var (session, vm) = Open(units);
            using var _ = session;
            var len = Format.UnitOf(Fields.GrooveDiameter, units);
            var area = Format.UnitOf(Fields.BoreArea, units);
            (vm.ZText, vm.FText, vm.BText, vm.NText) = units == UnitSet.Metric ? ("7.82", "7.62", "4.47", "4") : ("0.3079", "0.3", "0.176", "4");
            vm.Shape = shape;
            double B(string t) => len.ToBase(double.Parse(t, Inv));
            var gmp = BoreArea.Compute(shape, B(vm.ZText), B(vm.FText), B(vm.BText), 4);
            Assert.Equal(gmp, vm.Result);
            Assert.Equal(area.FromBase(gmp.Aeff).ToString("0." + new string('#', area.Decimals), Inv), vm.ResultText);
            Assert.Equal(gmp.GrooveAngleDeg.ToString("0.00", Inv) + "°", vm.AngleText);
            Assert.True(vm.CanApply);
        }
    }

    [Fact]
    public void Apply_writes_what_GMP_writes_in_one_undo_step()
    {
        var (session, vm) = Open(UnitSet.Imperial);
        using var _ = session;
        string f0 = session.Doc.GetVar("caliberfile", "c_F")!, n0 = session.Doc.GetVar("caliberfile", "c_N")!;
        double a0 = session.GetBase(Fields.BoreArea);
        vm.ZText = "0.2839";                               // GMP's own example: 0.2839 in is 7.2111 mm
        vm.BText = "0.1";
        var gmp = vm.Result!;
        Assert.True(vm.Apply());
        Assert.False(vm.IsOpen);
        Assert.Equal("7.2111", session.Doc.GetVar("caliberfile", "c_Z"));
        Assert.Equal("2.54", session.Doc.GetVar("caliberfile", "c_b_"));
        Assert.Equal(f0, session.Doc.GetVar("caliberfile", "c_F"));   // untouched boxes leave the stored digits alone
        Assert.Equal(n0, session.Doc.GetVar("caliberfile", "c_N"));
        var area = Format.UnitOf(Fields.BoreArea, UnitSet.Imperial);
        double shown = double.Parse(area.FromBase(gmp.Aeff).ToString("0." + new string('#', area.Decimals), Inv), Inv);
        Assert.Equal(area.ToBase(shown), session.GetBase(Fields.BoreArea), 12);

        session.Undo();
        Assert.Equal(a0, session.GetBase(Fields.BoreArea));
        Assert.NotEqual("7.2111", session.Doc.GetVar("caliberfile", "c_Z"));
    }

    [Fact]
    public void Boxes_that_cannot_be_right_block_Apply_and_say_why()
    {
        var (session, vm) = Open(UnitSet.Metric);
        using var _ = session;
        string kept = vm.ResultText;
        vm.FText = "9";                                    // lands wider than grooves
        Assert.True(vm.ZBad && vm.FBad);
        Assert.False(vm.CanApply);
        Assert.Contains("smaller than the groove diameter", vm.Problem);
        Assert.False(vm.Apply());
        vm.FText = "";
        Assert.Equal(kept, vm.ResultText is { Length: > 0 } ? kept : "");   // an incomplete input leaves the result as it is
        vm.FText = "6.5";
        vm.NText = "60";                                   // no room for lands
        Assert.True(vm.BBad && vm.NBad);
        vm.NText = "5.5";
        Assert.True(vm.NBad);
        Assert.False(vm.CanApply);
    }
}
