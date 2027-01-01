using Grt.App.Services;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.BulletDrag;
using Ogive.Features.Group;
using Ogive.Features.Ladder;
using Xunit;

namespace Ogive.Tests;

/// <summary>What is chosen on a sheet stays: the drag sheet's boundary layer with the bullet, the shot group's units
/// while it is open, the ladder's ranges over a unit that is none of theirs, and a photo that fails says so.</summary>
[Collection("Language")]
public sealed class UnitChangeKeepTests
{
    static LoadSession Load(int i = 0) => LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[i]));

    static double Num(string text) => double.Parse(text, Loc.Culture);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheDragSheetKeepsTheBoundaryLayerWithTheBullet(int layer)
    {
        using var session = Load();
        var book = BulletLots.Open(new SideStore(TestHome.NewFolder("drag-layer" + layer)));
        var vm = new BulletDragViewModel();
        vm.Open(() => session, () => book, UnitSet.Metric);
        vm.NoseText = Format.Number(16, 1);
        vm.LayerIndex = layer;
        var cd = vm.Rows.Select(r => r.Cd).ToList();
        vm.Save();
        Assert.Equal(layer, Assert.Single(book.Data.Shapes).Layer);

        var again = new BulletDragViewModel();
        again.Open(() => session, () => book, UnitSet.Metric);
        Assert.Equal(layer, again.LayerIndex);
        Assert.Equal(cd, again.Rows.Select(r => r.Cd).ToList());
    }

    [Fact]
    public void AnOpenShotGroupFollowsTheUnits()
    {
        using var session = Load();
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, UnitSet.Metric);
        vm.NewSheetCommand.Execute(null);
        string length = vm.LengthUnit, distance = vm.DistanceUnit;
        double ring = Num(vm.RingText);
        vm.RefDistanceText = Format.Number(50.8, 1);

        vm.SetUnits(UnitSet.Imperial);

        Assert.NotEqual(length, vm.LengthUnit);
        Assert.NotEqual(distance, vm.DistanceUnit);
        Assert.Equal(ring / 25.4, Num(vm.RingText), 2);
        Assert.Equal(2.0, Num(vm.RefDistanceText), 2);
        Assert.Equal(10, vm.Prefs!.GroupRingMm, 6);   // a units change writes no rounded ring back
    }

    [Fact]
    public void TheShellPassesAUnitsChangeToTheShotGroup()
    {
        using var session = Load();
        var shell = TestHome.Shell();
        shell.UseMetricCommand.Execute(null);
        shell.Group.Open(session, shell.Units);
        string length = shell.Group.LengthUnit;
        shell.UseImperialCommand.Execute(null);
        Assert.NotEqual(length, shell.Group.LengthUnit);
    }

    [Fact]
    public void TheWindowsBuildPinsTheDotNetRuntime()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) d = d.Parent;
        foreach (var script in new[] { "package.sh", "setup.sh" })
            Assert.Contains("-p:RuntimeFrameworkVersion=", File.ReadAllText(Path.Combine(d!.FullName, "packaging", script)));
    }

    [Fact]
    public void TheLadderKeepsItsRangesWhenAnotherUnitChanges()
    {
        using var session = Load(2);
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(session, UnitSet.Metric);
        var first = ladder.Axis;
        var other = Enum.GetValues<Ogive.Core.LadderAxis>().First(a => a != first);
        ladder.From.Nudge(0.1);
        string from = ladder.From.Text, to = ladder.To.Text;
        ladder.Axis = other;
        ladder.From.Nudge(0.1);
        string otherFrom = ladder.From.Text;

        ladder.SetUnits(UnitSet.Metric.CycleResult(Quantity.Pressure));

        Assert.Equal(otherFrom, ladder.From.Text);
        ladder.Axis = first;
        Assert.Equal((from, to), (ladder.From.Text, ladder.To.Text));
    }

    [Fact]
    public void APressureUnitChangeDoesNotRunTheGridAgain()
    {
        using var session = Load();
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(session, UnitSet.Metric);
        grid.SetPair(GridAcross.Charge, GridDown.Temperature);
        grid.RefreshNow();
        var before = grid.Grid;
        var running = grid.Running;

        grid.SetUnits(UnitSet.Metric.CycleResult(Quantity.Pressure));

        Assert.Same(running, grid.Running);
        Assert.Same(before, grid.Grid);
    }

    [Fact]
    public async Task APhotoThatFailsSaysSo()
    {
        using var session = Load();
        var vm = new GroupViewModel { Prefs = new Prefs(), PickPhoto = () => throw new IOException("gone") };
        vm.Open(session, false);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal(Loc.T("Group.PhotoUnreadable"), vm.Problem);
        Assert.Null(vm.Sheet);
    }
}
