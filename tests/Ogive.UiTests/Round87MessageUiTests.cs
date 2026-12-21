using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.Tests.Journeys;
using Xunit;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>The short message at the foot goes soon, at a click, and with the page it is about.</summary>
public sealed class Round87MessageUiTests
{
    static Point Middle(Run run)
    {
        var box = run.Window.FindControl<Border>("ToastBox")!;
        return box.TranslatePoint(new Point(box.Bounds.Width / 2, box.Bounds.Height / 2), run.Window)!.Value;
    }

    [Fact]
    public void Off_recent_loads_is_gone_once_another_load_is_open() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        string a = home.CopyExample(GmpLoads.Examples[0]), b = home.CopyExample(GmpLoads.Examples[1]);
        home.Seed(p =>
        {
            p.TourDone = true;
            foreach (var path in new[] { a, b }) p.Remember(new RecentLoad(path, Path.GetFileNameWithoutExtension(path), "", "", "", 0, 0, 0, 0, [], DateTime.Now));
        });
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        run.Click(run.Window.GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("unrecent")), "the first cross");
        run.Settle();
        Assert.True(run.Shell.ToastOpen);
        Assert.Equal(Loc.F("Library.Removed0FromRecent", Path.GetFileNameWithoutExtension(b)), run.Shell.Toast);
        run.Shell.OpenRecentCommand.Execute(a);
        await run.Until(() => run.Shell.Page == Page.Canvas, "the load");
        Assert.False(run.Shell.ToastOpen && run.Shell.Toast.Contains(Path.GetFileNameWithoutExtension(b)), "the message about the other load is still up");

        run.Shell.Say("Saved.");                     // a message that is not about a page stays when the page changes
        run.Shell.Page = Page.Library;
        run.Settle();
        Assert.True(run.Shell.ToastOpen);
    });

    [Fact]
    public void The_pointer_holds_it_only_when_moved_onto_it_and_a_click_sends_it_away() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        home.Seed(p => p.TourDone = true);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Window.Activate();
        run.Settle();
        run.Shell.Say("Saved.");
        run.Settle();
        var at = Middle(run);
        run.Shell.CloseToast();
        run.Window.MouseMove(at);
        run.Settle();

        // lying where it comes up: its time runs
        var clock = Stopwatch.StartNew();
        run.Shell.Say("Saved.");
        run.Settle();
        Assert.False(run.Shell.ToastHeld);
        await run.Until(() => !run.Shell.ToastOpen, "the message to go");
        Assert.InRange(clock.Elapsed.TotalSeconds, 2, 8);

        // moved onto it: it waits, then goes soon after
        run.Shell.Say("Saved.");
        run.Settle();
        run.Window.MouseMove(at + new Vector(3, 0));
        run.Settle();
        Assert.True(run.Shell.ToastHeld);
        await Task.Delay(ShellViewModel.ToastTime("Saved.") + TimeSpan.FromSeconds(1));
        run.Settle();
        Assert.True(run.Shell.ToastOpen);
        run.Window.MouseMove(new Point(5, 400));
        run.Settle();
        Assert.False(run.Shell.ToastHeld);
        await run.Until(() => !run.Shell.ToastOpen, "the message to go");

        run.Shell.Say("Saved.");
        run.Settle();
        run.Window.MouseMove(at);
        run.Window.MouseDown(at, MouseButton.Left);
        run.Window.MouseUp(at, MouseButton.Left);
        run.Settle();
        Assert.False(run.Shell.ToastOpen);
        Assert.False(run.Shell.ToastHeld);
    });
}
