using System.Runtime.CompilerServices;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Integration: a shell that has run a load is let go once it is disposed. Before, every job it
/// posted to the UI thread waited in a dispatcher queue that never ran here, and its started timers sat in the
/// dispatcher's timer list, so every shell the tests made stayed alive and the run grew to 19 GB.</summary>
public sealed class Round13IntegrateTests
{
    [Fact]
    public async Task A_disposed_shell_that_ran_a_load_is_collected()
    {
        var gone = RunAndDispose();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(60);   // the zone sweep it started may still be running
        while (gone.IsAlive && DateTime.UtcNow < until)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (gone.IsAlive) await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        Assert.False(gone.IsAlive);
    }

    [Fact]
    public void The_test_host_drops_ui_jobs_and_the_app_does_not_run_them_inline()
    {
        bool ran = false;
        UiJobs.Post(() => ran = true);
        Assert.False(ran);   // dropped here, as it was never run before; never run on the caller's thread
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference RunAndDispose()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Say("posted");                 // starts the toast timer
        shell.Canvas.RefreshZonesSoon();     // starts the zone timer
        shell.Canvas.RefreshZones();         // a background sweep that posts its result
        var weak = new WeakReference(shell);
        shell.Dispose();
        return weak;
    }
}
