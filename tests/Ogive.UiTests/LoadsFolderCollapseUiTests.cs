using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Library;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary>Home's Loads folder heading is a button that hides or shows the list, and a restart brings back the choice.</summary>
public sealed class LoadsFolderCollapseUiTests
{
    [Fact]
    public void A_click_on_the_heading_hides_the_list_and_a_restart_keeps_it_hidden() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        for (int i = 0; i < 3; i++) File.WriteAllText(Path.Combine(home.Loads, $"Folder load {i}.grtload"), "");
        using (var run = home.Start(width: 1440, height: 900))
        {
            await run.DatabaseReady;
            run.Settle();
            var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
            var header = library.GetVisualDescendants().OfType<SectionButton>().Single(b => b.Name == "LoadsFolderHeader");
            var list = library.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadsFolderList");
            Assert.True(header.IsEffectivelyVisible);
            Assert.Equal(Loc.T("Library.LoadsFolder"), AutomationProperties.GetName(header));
            Assert.True(header.IsOpen);
            Assert.True(list.IsVisible);
            header.Command!.Execute(null);
            run.Settle();
            Assert.False(header.IsOpen);
            Assert.False(list.IsVisible);
        }
        using var again = home.Start(width: 1440, height: 900);
        await again.DatabaseReady;
        again.Settle();
        var lib2 = again.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        Assert.False(lib2.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LoadsFolderList").IsVisible);
    });
}
