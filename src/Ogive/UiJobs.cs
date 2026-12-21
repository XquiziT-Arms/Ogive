using Avalonia.Threading;

namespace Ogive;

/// <summary>The one way the view models hand work back to the UI thread: a finished background run, a database
/// that has opened, the system's motion setting. In the app the job goes to Avalonia's dispatcher. A host with no
/// dispatcher loop (the engine tests) sets <see cref="Sink"/>, because there a queued job never runs, and the
/// dispatcher's queue would hold it, and the view model, session and results it closes over, for the rest of the
/// process (the test run grew to 19 GB that way).</summary>
public static class UiJobs
{
    static Action<Action> _sink = a => Dispatcher.UIThread.Post(a);

    public static void Post(Action job) => _sink(job);

    /// <summary>Where <see cref="Post"/> sends a job. Only a host with no dispatcher loop changes it.</summary>
    internal static Action<Action> Sink { get => _sink; set => _sink = value ?? throw new ArgumentNullException(nameof(value)); }
}
