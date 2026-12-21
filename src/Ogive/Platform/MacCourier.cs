namespace Ogive.Platform;

/// <summary>A Mac start that only carries Finder's files to the Ogive already running. When a
/// load is double-clicked and LaunchServices starts a different Ogive.app than the one running (another version, the
/// other architecture's zip), that start has no files on its command line: Finder sends them afterwards as an Apple
/// event, which arrives only once the app's run loop runs. So such a start does not hand over at once and end (the file
/// was lost that way): it starts without a window, waits for the event, and then
/// <list type="bullet">
/// <item>hands the files to the running Ogive through the same hand-over a later start uses, and ends;</item>
/// <item>if that Ogive does not answer, opens them in a window of its own (as a start whose hand-over failed always
/// ran alone), so the file is never dropped;</item>
/// <item>if no file comes within <see cref="Wait"/> (the app itself was double-clicked), asks the running Ogive to come
/// to the front, as any later start does, and ends; or, if it does not answer, opens its own window.</item>
/// </list>
/// Files that come after it chose go the same way: to the running Ogive, or to its own window.</summary>
public sealed class MacCourier(Func<IReadOnlyList<string>, Task<bool>> send, Action<IReadOnlyList<string>> openHere, Action quit)
{
    /// <summary>How long a start with no files waits for Finder's event before it takes itself for a plain start.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    enum State { Waiting, Sending, HandedOver, Here }
    State _state;
    readonly List<string> _late = [];

    /// <summary>Where files go once this start opened its own window (<see cref="Handoff.Receive"/> on it).</summary>
    public Action<IReadOnlyList<string>>? After { get; set; }

    /// <summary>True once it has decided (handed over, or opened here).</summary>
    public bool Decided => _state is State.HandedOver or State.Here;

    /// <summary>Finder's files (an activation). Call on the UI thread.</summary>
    public void Files(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        switch (_state)
        {
            case State.Waiting: _ = Choose(paths); break;
            case State.Sending: _late.AddRange(paths); break;
            case State.HandedOver: _ = send(paths); break;
            case State.Here: After?.Invoke(paths); break;
        }
    }

    /// <summary>No file came within <see cref="Wait"/>: a plain start, which asks the running Ogive to come forward.</summary>
    public void TimeUp()
    {
        if (_state == State.Waiting) _ = Choose([]);
    }

    async Task Choose(IReadOnlyList<string> paths)
    {
        _state = State.Sending;
        bool taken;
        try { taken = await send(paths); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException) { taken = false; }
        var late = _late.ToList();
        _late.Clear();
        if (taken)
        {
            _state = State.HandedOver;
            if (late.Count > 0) await send(late);
            quit();
            return;
        }
        _state = State.Here;
        openHere([.. paths, .. late]);
    }
}
