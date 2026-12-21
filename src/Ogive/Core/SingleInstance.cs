using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Ogive.Core;

/// <summary>What one later start handed over: its files (absolute paths), and how many more it named than one hand-over
/// carries (<see cref="SingleInstance.MaxPaths"/>), so the running Ogive can say they were not opened.</summary>
public sealed record Handover(IReadOnlyList<string> Paths, int NotSent = 0);

/// <summary>How this start of Ogive goes on (<see cref="SingleInstance.Begin"/>).</summary>
public enum StartRole
{
    /// <summary>The first Ogive of this user: it holds the name and listens for the later starts.</summary>
    First,
    /// <summary>Another Ogive is running and took this start's files (none: it comes to the front); this start ends.</summary>
    HandedOver,
    /// <summary>Another Ogive holds the name but did not answer: this start runs on its own rather than not at all.</summary>
    Alone,
    /// <summary>Another Ogive holds the name and this start (a Mac start with no files on its
    /// command line) waits for Finder's files, then hands them over (<see cref="Platform.MacCourier"/>). Nothing has
    /// been sent yet; this start holds no name.</summary>
    Courier,
}

/// <summary>One Ogive window per user. Every later start hands its files to the Ogive that is running and
/// ends (a start with no file too; the running Ogive then comes to the front). The first Ogive
/// holds a named mutex and listens on a named pipe that only this user can open, from before its window is built;
/// what comes in before the window is there waits for it. Nothing leaves the computer.
/// Wire format: the paths, one per line; then, when the start named more files than one hand-over carries, the line
/// ":more N" (no absolute path starts with a colon); an empty line to end. The answer is "ok". At most
/// <see cref="MaxPaths"/> paths and <see cref="MaxBytes"/> bytes are read from one caller.</summary>
public sealed class SingleInstance : IDisposable
{
    public const int MaxPaths = 32, MaxBytes = 64 * 1024;
    const string MoreLine = ":more ";

    readonly string _mutexName, _pipeName;
    /// <summary>What names this set of instances (the mutex and the pipe carry it).</summary>
    public string Name { get; }
    Mutex? _mutex;
    CancellationTokenSource? _stop;
    Task? _loop;
    readonly object _gate = new();
    Action<Handover>? _receiver;
    readonly List<Handover> _waiting = [];
    TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once a pipe is open and waiting for the next caller (a new task after each caller). Tests
    /// wait on this, not on a fixed time: a listener whose loop has not started yet (a busy thread pool) has no pipe,
    /// and a caller's Connect would time out.</summary>
    internal Task Ready { get { lock (_gate) return _ready.Task; } }

    /// <summary>How long one caller may take to send its paths before it is dropped (3 s; tests that judge what is
    /// sent, not how fast, give it longer, so a busy machine cannot turn a size check into a timing one).</summary>
    internal TimeSpan CallerLimit { get; init; } = TimeSpan.FromSeconds(3);

    /// <param name="name">What tells this Ogive from another set of them (tests); the default is per user.</param>
    public SingleInstance(string? name = null)
    {
        name ??= DefaultName();
        Name = name;
        _mutexName = "Local\\Ogive.main." + name;
        _pipeName = "Ogive.open." + name;
    }

    static string DefaultName()
    {
        string who = Environment.UserDomainName + "\\" + Environment.UserName;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(who)))[..16].ToLowerInvariant();
    }

    /// <summary>True for the first Ogive of this user; it then owns the name until it ends.</summary>
    /// <summary>The name was had because its holder looked gone. A mutex counts as given up when the thread that took
    /// it ends, even while its Ogive runs on and listens, so <see cref="Begin"/> asks first whether one still answers.</summary>
    public bool Abandoned { get; private set; }

    public bool Claim()
    {
        try
        {
            var m = new Mutex(false, _mutexName, out _);
            bool got;
            try { got = m.WaitOne(0); }
            catch (AbandonedMutexException) { got = Abandoned = true; }   // the one that held it died, or only seems to
            if (!got) { m.Dispose(); return false; }
            _mutex = m;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ArgumentException)
        {
            return true;   // no way to tell: start normally rather than not at all
        }
    }

    /// <summary>Decides how this start goes on. The first start claims the name and starts
    /// listening at once (before any window: a later start must not time out while this one builds it); a later start
    /// hands its files over (an empty list: "come to the front"). When the one holding the name does not answer, the
    /// name is tried once more (it may just have ended), else this start runs alone.</summary>
    /// <param name="files">This start's files.</param>
    /// <param name="timeoutMs">How long the running Ogive has to answer.</param>
    /// <param name="filesComeLater">(S4): this start's files may still come (a Mac start: Finder sends
    /// them as an event once the app runs). With no files yet and another Ogive holding the name, nothing is sent now:
    /// the start is a <see cref="StartRole.Courier"/>, which hands over what comes.</param>
    public StartRole Begin(IReadOnlyList<string> files, int timeoutMs = 4000, bool filesComeLater = false)
    {
        bool courier = filesComeLater && files.Count == 0;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (Claim())
            {
                if (Abandoned && Send(files, Math.Min(timeoutMs, 1000)))   // its holder is alive after all
                {
                    if (!courier) return StartRole.HandedOver;
                    Let();   // it answers: the name is its own, and what Finder sends goes to it
                    return StartRole.Courier;
                }
                Listen();
                return StartRole.First;
            }
            if (courier) return StartRole.Courier;
            if (Send(files, timeoutMs)) return StartRole.HandedOver;
        }
        return StartRole.Alone;
    }

    /// <summary>Gives back a name this start took (on the thread that took it).</summary>
    void Let()
    {
        try { _mutex?.ReleaseMutex(); }
        catch (Exception e) when (e is ApplicationException or ObjectDisposedException) { }
        _mutex?.Dispose();
        _mutex = null;
    }

    /// <summary>Hands the paths (made absolute here, the other Ogive has another current folder) to the running Ogive.
    /// True when it took them; false when none answered within <paramref name="timeoutMs"/>. No paths at all asks it to
    /// come to the front. What does not fit one hand-over (<see cref="MaxPaths"/>, <see cref="MaxBytes"/>) is counted,
    /// so the running Ogive can say how many did not open.</summary>
    public bool Send(IEnumerable<string> paths, int timeoutMs = 4000)
    {
        try
        {
            AllowForeground();
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            var bytes = new UTF8Encoding(false).GetBytes(Body(paths));
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            using var cts = new CancellationTokenSource(timeoutMs);
            using var reader = new StreamReader(client, new UTF8Encoding(false));
            return reader.ReadLineAsync(cts.Token).AsTask().GetAwaiter().GetResult() == "ok";
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>What <see cref="Send"/> writes (public for tests).</summary>
    public static string Body(IEnumerable<string> paths)
    {
        var utf8 = new UTF8Encoding(false);
        var sb = new StringBuilder();
        int sent = 0, more = 0, size = 64;   // room kept for the ":more" line and the end
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;   // not a file at all
            if (p.Contains('\0') || p.Contains('\n') || p.Contains('\r')) { more++; continue; }   // a name the wire cannot carry
            string full;
            try { full = Path.GetFullPath(p); } catch (Exception) { more++; continue; }
            int bytes = utf8.GetByteCount(full) + 1;
            if (sent >= MaxPaths || full.Length > 32767 || size + bytes > MaxBytes) { more++; continue; }
            sb.Append(full).Append('\n');
            size += bytes;
            sent++;
        }
        if (more > 0) sb.Append(MoreLine).Append(more.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        return sb.Append('\n').ToString();
    }

    /// <summary>Starts answering other starts (once), and with <paramref name="received"/> says where what they hand over
    /// goes: on a background thread, and what came in before there was anywhere to go (the window was being built) goes
    /// there first.</summary>
    public void Listen(Action<Handover>? received = null)
    {
        if (received != null)
        {
            List<Handover> early;
            lock (_gate) { _receiver = received; early = [.. _waiting]; _waiting.Clear(); }
            foreach (var h in early) received(h);
        }
        if (_loop != null) return;
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _loop = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    TaskCompletionSource ready;
                    lock (_gate) ready = _ready;
                    ready.TrySetResult();
                    await server.WaitForConnectionAsync(token);
                    lock (_gate) if (_ready == ready) _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(CallerLimit);
                    var handed = await ReadPaths(server, limit.Token);
                    if (handed != null)
                    {
                        Deliver(handed);
                        await server.WriteAsync("ok\n"u8.ToArray(), limit.Token);
                        await server.FlushAsync(limit.Token);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { await Task.Delay(200, CancellationToken.None); }
            }
        });
    }

    void Deliver(Handover handed)
    {
        Action<Handover>? to;
        lock (_gate)
        {
            to = _receiver;
            if (to == null) { _waiting.Add(handed); return; }
        }
        to(handed);
    }

    /// <summary>Reads one caller's paths; null when it sent too much or nonsense.</summary>
    static async Task<Handover?> ReadPaths(Stream s, CancellationToken token)
    {
        var paths = new List<string>();
        int notSent = 0;
        var buf = new byte[1024];
        var line = new List<byte>();
        int total = 0;
        while (true)
        {
            int n = await s.ReadAsync(buf, token);
            if (n == 0) return null;   // closed before the end line
            total += n;
            if (total > MaxBytes) return null;
            for (int i = 0; i < n; i++)
            {
                if (buf[i] != (byte)'\n') { line.Add(buf[i]); continue; }
                if (line.Count == 0) return new Handover(paths, notSent);   // the empty line: done
                string path = Encoding.UTF8.GetString(line.ToArray());
                line.Clear();
                if (path.StartsWith(MoreLine, StringComparison.Ordinal))
                {
                    if (!int.TryParse(path.AsSpan(MoreLine.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out notSent)) return null;
                    continue;
                }
                if (paths.Count >= MaxPaths || path.Contains('\0') || path.Length > 32767) return null;
                paths.Add(path);
            }
        }
    }

    public void Dispose()
    {
        try { _stop?.Cancel(); } catch (ObjectDisposedException) { }
        try { _loop?.Wait(500); } catch (Exception) { }
        _stop?.Dispose();
        _stop = null;
        _loop = null;
        _mutex?.Dispose();   // not released by hand: this may not be the thread that took it; the end of the process frees it
        _mutex = null;
    }

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Windows lets only the program in front put a window in front; this lets the Ogive that is running do it
    /// for the file the user just started.</summary>
    static void AllowForeground()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { AllowSetForegroundWindow(-1); }   // ASFW_ANY
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
}
