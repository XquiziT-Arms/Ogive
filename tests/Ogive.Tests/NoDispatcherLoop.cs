using System.Runtime.CompilerServices;

namespace Ogive.Tests;

/// <summary>The engine tests run no dispatcher loop, so a job posted to the UI thread would never run; queued, it
/// would keep its shell, session and results alive for the whole run (19 GB). Dropped, it is what it was:
/// not run. Only in this project: Ogive.UiTests (which links <see cref="TestHome"/>) runs the headless dispatcher and
/// needs its jobs.</summary>
static class NoDispatcherLoop
{
    [ModuleInitializer]
    public static void Init() => UiJobs.Sink = _ => { };
}
