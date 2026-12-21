namespace Ogive.Core;

/// <summary>The long runs (a ladder, a two-way grid, a Monte Carlo, a search) told to the taskbar.
/// The batch runner and the ladders call <see cref="Begin"/>; one run is followed at a time, and a run begun while
/// another is followed (the powder finder's Monte Carlo inside its own batch) is not followed on its own. Nothing is
/// followed until the app sets <see cref="Sink"/>, so the tests, the self-test and the Mac see no change. The taskbar
/// shows progress once a run has taken <see cref="ShowAfter"/>; a run that took <see cref="NotifyAfter"/> or more tells
/// the user it has finished when Ogive is not the window in front (<see cref="Notifies"/>).</summary>
public static class LongRuns
{
    /// <summary>What the app does with a followed run. Called from the threads that run it.</summary>
    public interface ISink
    {
        /// <summary>A share done, 0 to 1, of a run that has taken <see cref="ShowAfter"/> at least.</summary>
        void Progress(string kindKey, double fraction);

        /// <summary>The run ended: <paramref name="shown"/> when its progress was shown, <paramref name="cancelled"/>
        /// when it was stopped or failed.</summary>
        void Finished(string kindKey, TimeSpan took, bool cancelled, bool shown);
    }

    /// <summary>Progress shows once a run has taken this long, so short runs never blink on the taskbar.</summary>
    public static readonly TimeSpan ShowAfter = TimeSpan.FromSeconds(1);

    /// <summary>A run that took this long or more tells the user it has finished, when Ogive is not in front.</summary>
    public static readonly TimeSpan NotifyAfter = TimeSpan.FromSeconds(10);

    /// <summary>The kind of run when nothing says which: the language key of its name.</summary>
    public const string AnyKind = "Win.Run.Any";

    public static ISink? Sink { get; set; }

    /// <summary>The clock (tests set their own).</summary>
    public static Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    static readonly AsyncLocal<string?> _kind = new();
    static readonly AsyncLocal<ISink?> _flowSink = new();
    static int _followed;

    /// <summary>(tests): a sink seen only by the runs begun on this flow and the tasks it starts, until disposed.
    /// A run another test left going in the background sees no sink, so it never takes the one slot or tells this sink;
    /// the slot is waited for first, should a run still hold it.</summary>
    internal static IDisposable FlowSink(ISink sink, TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (Volatile.Read(ref _followed) != 0)
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("a long run still holds the taskbar slot");
            Thread.Sleep(10);
        }
        var was = _flowSink.Value;
        _flowSink.Value = sink;
        return new Restore(() => _flowSink.Value = was);
    }

    /// <summary>Whether a run that ended this way tells the user it has finished.</summary>
    public static bool Notifies(TimeSpan took, bool cancelled, bool ogiveInFront) =>
        !cancelled && !ogiveInFront && took >= NotifyAfter;

    /// <summary>Names the runs begun inside it on this flow (a Monte Carlo's batch is a Monte Carlo).</summary>
    public static IDisposable Kind(string kindKey)
    {
        var was = _kind.Value;
        _kind.Value = kindKey;
        return new Restore(() => _kind.Value = was);
    }

    /// <summary>A run of <paramref name="total"/> steps begins: null (nothing to do) when no sink is set, the run is
    /// empty, or another run is followed.</summary>
    public static Run? Begin(int total, string? kindKey = null)
    {
        var sink = _flowSink.Value ?? Sink;
        if (sink == null || total <= 0) return null;
        if (Interlocked.CompareExchange(ref _followed, 1, 0) != 0) return null;
        return new Run(sink, kindKey ?? _kind.Value ?? AnyKind, total, Clock());
    }

    /// <summary>One followed run. <see cref="Report"/> from any thread; <see cref="Dispose"/> ends it (a run not
    /// told <see cref="Done"/> ended by a cancel or a failure).</summary>
    public sealed class Run : IDisposable
    {
        readonly ISink _sink;
        readonly DateTime _start;
        readonly int _total;
        int _lastShare = -1, _ended;
        bool _done, _shown;

        internal Run(ISink sink, string kind, int total, DateTime start) => (_sink, Kind, _total, _start) = (sink, kind, total, start);

        public string Kind { get; }

        /// <summary><paramref name="done"/> of the run's steps are done. Told on at most every hundredth.</summary>
        public void Report(int done)
        {
            if (Volatile.Read(ref _ended) != 0) return;
            if (Clock() - _start < ShowAfter) return;
            int share = (int)(Math.Clamp(done, 0, _total) * 100L / _total);
            int last = Volatile.Read(ref _lastShare);
            if (share <= last || Interlocked.CompareExchange(ref _lastShare, share, last) != last) return;
            _shown = true;
            _sink.Progress(Kind, share / 100.0);
        }

        /// <summary>The run finished whole (not cancelled).</summary>
        public void Done() => _done = true;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            Volatile.Write(ref _followed, 0);
            _sink.Finished(Kind, Clock() - _start, !_done, _shown);
        }
    }

    sealed class Restore(Action undo) : IDisposable
    {
        Action? _undo = undo;
        public void Dispose() { Interlocked.Exchange(ref _undo, null)?.Invoke(); }
    }
}
