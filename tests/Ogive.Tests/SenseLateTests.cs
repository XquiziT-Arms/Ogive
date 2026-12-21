using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The sensitivity sweep runs in the background. Its answer must land only on the load
/// and the result it was asked for: not on the tab shown after it, and not on a result that has no numbers.</summary>
public class SenseLateTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    [Fact]
    public async Task A_late_sweep_never_lands_on_the_next_tab()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var canvas = shell.Canvas;
        var a = shell.Session!;
        var posted = new List<Action>();
        canvas.Post = posted.Add;                      // the sweep's answer waits, as on a busy UI thread
        canvas.Show(a.RunNow());
        canvas.ShowSenseCommand.Execute(null);
        Assert.True(canvas.IsSense);

        // another load is shown before A's sweep has landed, and has no result yet
        using var b = new LoadSession(GrtLoadFile.Open(Load(1)), live: false);
        canvas.Attach(b, shell.Units);
        await canvas.Sensing;
        foreach (var p in posted.ToList()) p();
        Assert.False(canvas.HasSense);
        Assert.Same(ChartModel.Empty, canvas.SenseChart);
        Assert.Empty(canvas.SenseLines);
    }

    [Fact]
    public async Task A_late_sweep_never_lands_after_its_tab_is_closed()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var canvas = shell.Canvas;
        var posted = new List<Action>();
        canvas.Post = posted.Add;
        canvas.Show(shell.Session!.RunNow());
        canvas.ShowSenseCommand.Execute(null);
        await shell.CloseTabAsync();                   // unchanged: closes without a question; the canvas shows no load
        Assert.False(shell.HasLoad);
        await canvas.Sensing;
        foreach (var p in posted.ToList()) p();
        Assert.False(canvas.HasSense);
        Assert.Same(ChartModel.Empty, canvas.SenseChart);
    }

    [Fact]
    public async Task A_late_sweep_never_lands_on_a_result_with_no_numbers()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var canvas = shell.Canvas;
        var s = shell.Session!;
        var posted = new List<Action>();
        canvas.Post = posted.Add;
        canvas.Show(s.RunNow());
        canvas.ShowSenseCommand.Execute(null);

        // the load is changed so that it cannot be simulated, before the sweep of the old result lands
        s.SetBase(Fields.Charge, 0);
        var none = s.RunNow();
        Assert.False(none.HasNumbers);
        canvas.Show(none);
        await canvas.Sensing;
        foreach (var p in posted.ToList()) p();
        Assert.False(canvas.HasSense);
        Assert.Same(ChartModel.Empty, canvas.SenseChart);
    }
}
