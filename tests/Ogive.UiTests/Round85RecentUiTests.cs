using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Library;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary>× on a Recent loads card (or a right click on it) takes the load off that list, and nothing else.</summary>
public sealed class Round85RecentUiTests
{
    static List<Button> Crosses(Visual library) => library.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("unrecent") && b.IsEffectivelyVisible).ToList();

    /// <summary>The first load is in the Loads folder, the others beside it; "a" is the newest.</summary>
    static string[] Loads(Home home)
    {
        string first = home.CopyExample(GmpLoads.Examples[0]);
        var other = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(home.Loads)!, "elsewhere-" + Guid.NewGuid().ToString("N")[..6])).FullName;
        var b = Path.Combine(other, "b" + Path.GetExtension(first));
        var c = Path.Combine(other, "c" + Path.GetExtension(first));
        File.Copy(first, b); File.Copy(first, c);
        return [first, b, c];
    }

    static void Seed(Home home, string[] paths) => home.Seed(p =>
    {
        p.TourDone = true;
        foreach (var path in paths.Reverse()) p.Remember(new RecentLoad(path, Path.GetFileNameWithoutExtension(path), "", "", "", 0, 0, 0, 0, [], DateTime.Now));
    });

    [Fact]
    public void The_cross_takes_only_that_load_off_the_list_and_keeps_the_file() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        var paths = Loads(home);
        Seed(home, paths);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        Assert.Equal(paths, run.Shell.Library.Recent.Select(r => r.Path));
        var crosses = Crosses(library);
        Assert.Equal(3, crosses.Count);
        Assert.Equal(Loc.F("Library.Remove0FromRecent", run.Shell.Library.Recent[0].Title), AutomationProperties.GetName(crosses[0]));

        int told = 0;
        run.Shell.RecentChanged += () => told++;
        run.Click(crosses[0], "the first card's cross");
        run.Settle();
        Assert.Equal(paths[1..], run.Shell.Library.Recent.Select(r => r.Path));
        Assert.Equal(paths[1..], run.Shell.Prefs.Recent.Select(r => r.Path));
        Assert.Equal(1, told);
        Assert.All(paths, p => Assert.True(File.Exists(p)));
        Assert.Empty(run.Shell.Tabs);                                               // the card under it was not opened
        Assert.Contains(run.Shell.Library.Folder, f => f.Path == paths[0]);         // a load in the Loads folder is still listed there

        // opening it again puts it back
        run.Shell.OpenRecentCommand.Execute(paths[0]);
        await run.Until(() => run.Shell.Prefs.Recent.FirstOrDefault()?.Path == paths[0], "the load back on the list");
    });

    [Fact]
    public void With_the_keyboard_the_keys_stay_on_the_list_until_it_is_empty() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        var paths = Loads(home);
        Seed(home, paths);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        Crosses(library)[1].Focus(NavigationMethod.Tab);
        run.Settle();
        run.Press(PhysicalKey.Enter);
        run.Settle();
        Assert.Equal([paths[0], paths[2]], run.Shell.Library.Recent.Select(r => r.Path));
        Assert.Same(Crosses(library)[1], run.Focused);                              // the one that moved up
        run.Press(PhysicalKey.Enter);
        run.Settle();
        Assert.Same(Crosses(library)[0], run.Focused);                              // the last one left
        run.Press(PhysicalKey.Enter);
        run.Settle();
        Assert.Empty(run.Shell.Library.Recent);
        Assert.False(run.Shell.Library.HasRecent);
        Assert.True(run.Focused is Button { IsEffectivelyVisible: true });
    });

    [Fact]
    public void A_right_click_on_the_card_offers_it_by_name() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        var paths = Loads(home);
        Seed(home, paths);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        var card = (Control)Crosses(library)[0].GetVisualParent()!;
        var at = card.TranslatePoint(new Point(40, 60), run.Window)!.Value;
        run.Window.MouseDown(at, MouseButton.Right);
        run.Window.MouseUp(at, MouseButton.Right);
        run.Settle();
        Assert.Empty(run.Shell.Tabs);
        var item = Assert.Single(run.Window.GetVisualDescendants().OfType<MenuItem>()
            .Concat(((Visual)TopLevel.GetTopLevel(card)!).GetVisualDescendants().OfType<MenuItem>()).Distinct(),
            i => Equals(i.Header, Loc.T("Library.RemoveFromRecent")));
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        run.Settle();
        Assert.Equal(paths[1..], run.Shell.Library.Recent.Select(r => r.Path));
        Assert.True(File.Exists(paths[0]));
    });
}
