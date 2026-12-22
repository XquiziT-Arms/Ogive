using Grt.Core;
using Ogive.Core;
using Ogive.Features.Library;
using Xunit;

namespace Ogive.Tests;

/// <summary>Home's Loads folder list opens and closes from its heading (122 loads, no reason to show
/// them all). Not chosen yet: open with a few loads, closed with many. The choice is kept in the profile's prefs.</summary>
[Collection("Language")]
public class LoadsFolderCollapseTests
{
    static string FolderWith(int loads)
    {
        string dir = TestHome.NewFolder("loads");
        for (int i = 0; i < loads; i++) File.WriteAllText(Path.Combine(dir, $"Load {i:000}.grtload"), "");
        return dir;
    }

    [Fact]
    public void Not_chosen_yet_it_is_open_with_a_few_loads_and_closed_with_many()
    {
        var vm = new LibraryViewModel();
        vm.Show(new Prefs(), UnitSet.Metric, FolderWith(LibraryViewModel.FolderOpenUpTo), true);
        Assert.True(vm.HasFolder);
        Assert.True(vm.FolderOpen);
        vm.Show(new Prefs(), UnitSet.Metric, FolderWith(LibraryViewModel.FolderOpenUpTo + 1), true);
        Assert.False(vm.FolderOpen);
        Assert.Equal(LibraryViewModel.FolderOpenUpTo + 1, vm.Folder.Count);
    }

    [Fact]
    public void The_heading_opens_and_closes_it_and_the_choice_survives_a_save_and_load()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        string many = FolderWith(30), few = FolderWith(2);
        var prefs = new Prefs();
        var vm = new LibraryViewModel();
        vm.Show(prefs, UnitSet.Metric, many, true);
        Assert.False(vm.FolderOpen);
        vm.ToggleFolderCommand.Execute(null);
        Assert.True(vm.FolderOpen);
        Assert.True(prefs.LoadsFolderOpen);
        vm.ToggleFolderCommand.Execute(null);
        Assert.False(prefs.LoadsFolderOpen);
        prefs.Save(file);
        var again = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, again.Problem);
        Assert.False(again.LoadsFolderOpen);
        // closed by the user stays closed, even with only a few loads
        var vm2 = new LibraryViewModel();
        vm2.Show(again, UnitSet.Metric, few, true);
        Assert.False(vm2.FolderOpen);
        // the "Your database" sections are not touched by it
        Assert.Empty(again.LibraryOpen);
    }

    [Fact]
    public void Every_language_has_the_tip()
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Lang"), "*.json"))
            Assert.Contains("\"Library.FolderToggleTip\":", File.ReadAllText(f));
    }
}
