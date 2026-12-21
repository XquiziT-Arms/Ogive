using Avalonia;
using Avalonia.Headless;

[assembly: AssemblyFixture(typeof(Ogive.Tests.HeadlessUi.Starter))]
// One UI thread runs every body: with classes in parallel, a body's Settle (RunJobs) ran another class's whole test
// inside it, which could switch the language (Loc is global) or close windows in the middle of an assert.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Ogive.Tests;

/// <summary>One headless Avalonia (no drawing) for the tests that make controls; each body runs on its UI thread.
/// Avalonia's UI dispatcher belongs to the first thread that touches it. In Ogive.Tests, view models post through
/// <c>Dispatcher.UIThread</c> from parallel tests (and rely on those posts never running there), so a headless session
/// in that process either fails to start or runs their stray posts: these tests have their own process, and the session
/// starts as an assembly fixture, before any test.</summary>
public static class HeadlessUi
{
    static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp), AvaloniaTestIsolationLevel.PerAssembly);

    /// <summary>xUnit makes this once, before the first test.</summary>
    public sealed class Starter { public Starter() => Run(() => { }); }

    /// <summary>Like <see cref="Run"/> for a body that awaits (the UI thread keeps pumping while it waits).</summary>
    public static void RunAsync(Func<Task> body)
    {
        if (_wedged) throw new TimeoutException("The UI thread is stuck in an earlier test that never returned.");
        Session.Dispatch(async () => { await body(); return 0; }, CancellationToken.None).GetAwaiter().GetResult();
    }

    static volatile bool _wedged;

    /// <summary>Like <see cref="Run"/>, but a body that does not return within <paramref name="limit"/> (a loop that never
    /// ends, drawing on the UI thread) FAILS the test with a timeout instead of hanging the run.
    /// The UI thread cannot be stopped from outside, so after a timeout it is lost: every later body fails at once with
    /// a message that says so, rather than waiting forever behind it.</summary>
    public static void RunWithin(TimeSpan limit, Action body)
    {
        if (_wedged) throw new TimeoutException("The UI thread is stuck in an earlier test that never returned.");
        var task = Session.Dispatch(() => { body(); return 0; }, CancellationToken.None);
        if (!task.Wait(limit))
        {
            _wedged = true;
            throw new TimeoutException($"The body did not return within {limit.TotalSeconds:0} s: it is stuck on the UI thread (a loop that never ends).");
        }
        task.GetAwaiter().GetResult();
    }

    /// <summary><see cref="RunWithin"/> with the limit the no-hang tests use: far more than any of them needs.</summary>
    public static void RunNoHang(Action body) => RunWithin(TimeSpan.FromSeconds(30), body);

    public static void Run(Action body)
    {
        if (_wedged) throw new TimeoutException("The UI thread is stuck in an earlier test that never returned.");
        Session.Dispatch(() => { body(); return 0; }, CancellationToken.None).GetAwaiter().GetResult();
    }
}

/// <summary>The real application (its styles, resources and key handling), started without a desktop lifetime: no
/// window opens by itself, the tests make their own.</summary>
public sealed class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Ogive.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}
