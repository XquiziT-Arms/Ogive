using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.BulletDrag;
using Xunit;

namespace Ogive.Tests;

/// <summary>The bullet drag sheet opens on the load's bullet, waits for the nose length, then gives
/// the table at the report's 24 Mach numbers, the curve against G1/G7 and the twist rows; it refuses sizes that can't
/// be, and keeps the typed shape with the bullet in Ogive's bullets file so the next open starts from it.</summary>
[Collection("Language")]
public sealed class Round93BulletDragSheetTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    static (BulletDragViewModel Vm, LoadSession Session, SideBook<BulletFile> Book) Open(string folder)
    {
        var session = LoadSession.Open(Example);
        var book = BulletLots.Open(new SideStore(TestHome.NewFolder(folder)));
        var vm = new BulletDragViewModel();
        vm.Open(() => session, () => book, UnitSet.Metric);
        return (vm, session, book);
    }

    [Fact]
    public void OpensOnTheLoadsBulletAndWaitsForTheNose()
    {
        var (vm, session, _) = Open("drag-open");
        using var _s = session;
        Assert.True(vm.IsOpen);
        Assert.True(vm.HasBullet);
        Assert.NotEmpty(vm.BulletTitle);
        Assert.NotEmpty(vm.BulletDetail);
        Assert.NotNull(vm.Outline);
        Assert.False(vm.HasTable);
        Assert.False(vm.CanSave);
        Assert.Equal(Loc.T("BulletDrag.TypeNose"), vm.Problem);
        Assert.Equal(3, vm.LayerChoices.Length);
    }

    [Fact]
    public void ATypedNoseGivesTheTableCurveAndTwists()
    {
        var (vm, session, _) = Open("drag-table");
        using var _s = session;
        vm.NoseText = Format.Number(16, 1);
        vm.MeplatText = Format.Number(1.6, 1);
        Assert.Equal("", vm.Problem);
        Assert.Equal(McDrag.Machs.Length, vm.Rows.Count);
        Assert.True(vm.HasTable);
        Assert.Equal(McDrag.Machs.Length, vm.Chart.X.Length);
        Assert.Equal(2, vm.Chart.Overlays.Count);
        Assert.NotEmpty(vm.Twists);
        Assert.All(vm.Rows, r => Assert.NotEqual("–", r.G7));
        Assert.True(vm.CanSave);
        // a secant head (RT/R 0.5) has less drag than a tangent one at Mach 2
        double Cd2() => double.Parse(vm.Rows.First(r => Format.TryParse(r.Mach, out var m) && Math.Abs(m - 2) < 1e-9).Cd, Loc.Culture);
        double tangent = Cd2();
        vm.RtrText = Format.Number(0.5, 1);
        Assert.True(Cd2() < tangent);
    }

    [Theory]
    [InlineData("0", "", "1", "nose")]
    [InlineData("40", "", "1", "nose")]
    [InlineData("16", "7", "1", "meplat")]
    [InlineData("16", "", "1.5", "rtr")]
    public void RefusesSizesThatCantBe(string nose, string meplat, string rtr, string bad)
    {
        var (vm, session, _) = Open("drag-bad-" + bad + nose);
        using var _s = session;
        (vm.NoseText, vm.MeplatText, vm.RtrText) = (nose, meplat, rtr);
        Assert.False(vm.HasTable);
        Assert.False(vm.CanSave);
        Assert.NotEqual("", vm.Problem);
        Assert.Equal(bad == "nose", vm.NoseBad);
        Assert.Equal(bad == "meplat", vm.MeplatBad);
        Assert.Equal(bad == "rtr", vm.RtrBad);
    }

    [Fact]
    public void KeepsTheShapeWithTheBulletForNextTime()
    {
        var (vm, session, book) = Open("drag-keep");
        using var _s = session;
        vm.NoseText = Format.Number(16, 1);
        vm.MeplatText = Format.Number(1.6, 1);
        vm.RtrText = Format.Number(0.5, 1);
        vm.Save();
        Assert.True(vm.HasSaved);
        var note = Assert.Single(book.Data.Shapes);
        Assert.Equal(0.016, note.NoseM!.Value, 9);
        Assert.Equal(0.0016, note.MeplatM!.Value, 9);
        Assert.Equal(0.5, note.RtR!.Value, 9);

        var again = new BulletDragViewModel();
        again.Open(() => session, () => book, UnitSet.Metric);
        Assert.True(Format.TryParse(again.NoseText, out var n) && Math.Abs(n - 16) < 1e-6);
        Assert.True(Format.TryParse(again.RtrText, out var r) && Math.Abs(r - 0.5) < 1e-9);
        Assert.True(again.HasTable);
    }

    [Fact]
    public void UnitsChangeKeepsTheTypedSizes()
    {
        var (vm, session, _) = Open("drag-units");
        using var _s = session;
        vm.NoseText = Format.Number(16, 1);
        vm.SetUnits(UnitSet.Imperial);
        Assert.True(Format.TryParse(vm.NoseText, out var inch) && Math.Abs(inch - 16 / 25.4) < 1e-3);
        Assert.True(vm.HasTable);
    }
}
