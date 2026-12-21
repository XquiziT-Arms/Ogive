using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The crash report and the hand-over of a file to the running Ogive.</summary>
[Collection("Timed")]   // The hand-off has real time limits (3 s to read, 5 s to answer); a starved thread pool beside 1,000 parallel tests missed them
public sealed class Round12PackageTests
{
    static Exception Thrown(string message)
    {
        try { throw new InvalidOperationException(message); }
        catch (InvalidOperationException e) { return e; }
    }

    // ── the crash log ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_crash_report_names_the_version_the_system_the_screen_and_the_exception()
    {
        string folder = TestHome.NewFolder("crash");
        CrashLog.Screen = "Ladder";
        try
        {
            string? file = CrashLog.Write(Thrown("boom"), folder, new DateTime(2026, 12, 5, 9, 8, 7));
            Assert.Equal("crash-20261205-090807.txt", Path.GetFileName(file));
            string text = File.ReadAllText(file!);
            Assert.Contains("Ogive: " + CrashLog.Version(), text);
            Assert.Contains("Windows: ", text);
            Assert.Contains("Last screen: Ladder", text);
            Assert.Contains("Exception: System.InvalidOperationException", text);
            Assert.DoesNotContain("boom", text);   // A message of its own is never written
            Assert.Contains("Message: " + CrashLog.LeftOut, text);
            Assert.Contains("Thrown", text);   // the stack
        }
        finally { CrashLog.Screen = "start"; }
    }

    [Fact]
    public void A_crash_report_holds_no_paths_under_the_users_name_and_no_file_contents()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string folder = TestHome.NewFolder("crash");
        string secretText = "x7-secret-database-value-91823";
        // a message with the user's folder, another path, and the user name
        string file = CrashLog.Write(Thrown($"open {Path.Combine(home, "Loads", "a.grtload")} and C:\\Users\\Someone Else\\x.db and /var/data/secret/y.db for {Environment.UserName}"), folder, new DateTime(2026, 1, 1))!;
        string text = File.ReadAllText(file);
        Assert.DoesNotContain(home, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Someone Else", text);
        Assert.DoesNotContain("Else", text);
        Assert.DoesNotContain("x.db", text);
        Assert.DoesNotContain("a.grtload", text);
        Assert.DoesNotContain("/var/data/secret", text);
        Assert.DoesNotContain("y.db", text);
        if (Environment.UserName.Length > 3) Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);

        // no exception's own message: not those that quote what they read, not GMP's "'entry' is no longer in path",
        // not an AggregateException's (it joins its inner messages); every inner one is walked the same way
        Exception Faulted()
        {
            var t = Task.WhenAll(Task.Run(() => throw new JsonException(secretText)), Task.Run(() => throw new IOException("D:\\My Loads\\John Smith.grtload")));
            try { t.Wait(TestContext.Current.CancellationToken); } catch (AggregateException a) { return a; }
            throw new InvalidOperationException("the tasks did not fail");
        }
        foreach (Exception e in new Exception[]
                 {
                     new JsonException(secretText), new FormatException(secretText), new System.Xml.XmlException(secretText),
                     new ArgumentException(secretText), new InvalidDataException(secretText), new IOException(secretText),
                     new InvalidOperationException(secretText), new NullReferenceException(secretText),
                     new Grt.Core.UserEntryGoneException($"'{secretText}' is no longer in C:\\Users\\Someone Else\\propellant.xml"),
                     new AggregateException(new JsonException(secretText), new InvalidOperationException("x", new IOException(secretText))),
                     Faulted(),
                 })
        {
            string report = CrashLog.Report(e, DateTime.Now);
            Assert.DoesNotContain(secretText, report);
            Assert.DoesNotContain("Else", report);
            Assert.DoesNotContain("Smith", report);
            Assert.DoesNotContain("My Loads", report);
            Assert.Contains(CrashLog.LeftOut, report);
        }
        // the AggregateException's inner exceptions are all named, each with its own (left out) message
        string agg = CrashLog.Report(new AggregateException(new JsonException(secretText), new InvalidOperationException("x", new IOException(secretText))), DateTime.Now);
        Assert.Contains("Caused by: System.Text.Json.JsonException", agg);
        Assert.Contains("Caused by: System.InvalidOperationException", agg);
        Assert.Contains("Caused by: System.IO.IOException", agg);
        Assert.Equal(4, agg.Split("Message: " + CrashLog.LeftOut).Length - 1);

        // the runtime's own fixed text is kept: it holds nothing of the user's
        Assert.Contains("Message: " + new NullReferenceException().Message, CrashLog.Report(new NullReferenceException(), DateTime.Now));
    }

    [Fact]
    public void A_path_with_spaces_in_a_stack_goes_whole()
    {
        string stack = "   at Ogive.X.Y() in C:\\Users\\John Smith\\My Loads\\a b.cs:line 12\r\n" +
                       "   at Ogive.X.Z() in D:\\My Loads\\John Smith.grtload\r\n" +
                       "   at Ogive.X.W() in /Volumes/My Disk/John Smith/c d.cs:line 3\n" +
                       "   at Ogive.X.V() in \\\\server\\share name\\Jane Doe.cs:line 4";
        string clean = CrashLog.Clean(stack);
        foreach (var leak in new[] { "John", "Smith", "My Loads", "a b.cs", "My Disk", "c d.cs", "share name", "Jane", "Doe" })
            Assert.DoesNotContain(leak, clean);
        Assert.Contains("at Ogive.X.Y() in <path>:line 12", clean);
        Assert.Contains("at Ogive.X.W() in <path>:line 3", clean);
        Assert.Contains("at Ogive.X.Z() in <path>", clean);
        Assert.Contains("at Ogive.X.V() in <path>:line 4", clean);
    }

    [Fact]
    public void Only_the_newest_ten_reports_are_kept_and_a_second_in_the_same_second_gets_its_own_file()
    {
        string folder = TestHome.NewFolder("crash");
        var t = new DateTime(2026, 3, 1, 12, 0, 0);
        for (int i = 0; i < 14; i++) Assert.NotNull(CrashLog.Write(Thrown("x"), folder, t.AddSeconds(i)));
        var kept = CrashLog.Reports(folder);
        Assert.Equal(CrashLog.Keep, kept.Count);
        Assert.Equal("crash-20260301-120013.txt", Path.GetFileName(kept[0]));
        Assert.Equal("crash-20260301-120004.txt", Path.GetFileName(kept[^1]));

        string same = TestHome.NewFolder("crash");
        string a = CrashLog.Write(Thrown("x"), same, t)!, b = CrashLog.Write(Thrown("x"), same, t)!;
        Assert.NotEqual(a, b);
        Assert.Equal(Path.GetFileName(b), Path.GetFileName(CrashLog.Reports(same)[0]));   // the newer one is first
    }

    [Fact]
    public void The_next_start_hears_about_a_crash_once()
    {
        string folder = TestHome.NewFolder("crash");
        Assert.Null(CrashLog.TakePending(folder));
        string first = CrashLog.Write(Thrown("x"), folder, new DateTime(2026, 3, 1, 12, 0, 0))!;
        Assert.Equal(first, CrashLog.TakePending(folder));
        Assert.Null(CrashLog.TakePending(folder));   // told once
        string second = CrashLog.Write(Thrown("x"), folder, new DateTime(2026, 3, 2, 12, 0, 0))!;
        Assert.Equal(second, CrashLog.TakePending(folder));
        Assert.Null(CrashLog.TakePending(folder));
    }

    [Fact]
    public void A_report_that_cannot_be_written_is_no_second_crash()
    {
        string blocker = Path.Combine(TestHome.NewFolder("crash"), "a-file");
        File.WriteAllText(blocker, "x");
        Assert.Null(CrashLog.Write(Thrown("x"), Path.Combine(blocker, "inside")));   // a folder cannot be made under a file
        Assert.Empty(CrashLog.Reports(Path.Combine(blocker, "inside")));
        Assert.Null(CrashLog.TakePending(Path.Combine(blocker, "inside")));
    }

    // ── handing a file to the running Ogive ──────────────────────────────────────────────────────────────────

    static string Unique() => "test" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task The_first_start_claims_the_name_and_a_second_does_not()
    {
        string name = Unique();
        using var first = new SingleInstance(name);
        Assert.True(first.Claim());
        // a mutex is recursive on the thread that owns it, so the second start is a thread of its own (not the pool, whose
        // free thread may be this one)
        // (a test's thread may end while its name is held, which makes the name look abandoned: then the claim succeeds,
        // but says so, and Begin asks the holder before taking over; see A_running_Ogive_whose_name_looks_abandoned…)
        var (second, abandoned) = await Task.Factory.StartNew(() => { using var s = new SingleInstance(name); return (s.Claim(), s.Abandoned); }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(!second || abandoned);
        using var other = new SingleInstance(Unique());
        Assert.True(other.Claim());
    }

    [Fact]
    public async Task A_file_is_handed_to_the_running_instance_as_an_absolute_path()
    {
        string name = Unique();
        using var running = new SingleInstance(name);
        var got = new TaskCompletionSource<IReadOnlyList<string>>();
        running.Listen(p => got.TrySetResult(p.Paths));
        // On the Mac a caller before the listener's socket is open fails at once (2 ms, not the
        // 5 s), so this waits for it, like the refusal test below
        await running.Ready.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(new SingleInstance(name).Send(["relative dir/Ünïcode load.grtload", "/tmp/b.grtload"], 5000));
        var paths = await got.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, paths.Count);
        Assert.Equal(Path.GetFullPath("relative dir/Ünïcode load.grtload"), paths[0]);
        Assert.Equal(Path.GetFullPath("/tmp/b.grtload"), paths[1]);

        // and again: the listener goes on after the first caller
        var again = new TaskCompletionSource<IReadOnlyList<string>>();
        got = again;
        await running.Ready.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(new SingleInstance(name).Send(["/tmp/c.grtload"], 5000));
        Assert.Single(await again.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Nobody_listening_means_the_start_goes_on_by_itself()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(new SingleInstance(Unique()).Send(["/tmp/a.grtload"], 300));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Too_many_paths_or_too_many_bytes_are_refused_not_followed()
    {
        // This waits for the listener to be ready (its pipe open) before each caller, and gives the callers
        // and the listener time enough, rather than fixed seconds that a busy machine can miss: what it checks is what
        // is refused, not how fast. Waits end only with the test's own cancellation or a minute's safety net.
        var ct = TestContext.Current.CancellationToken;
        var enough = TimeSpan.FromSeconds(60);
        string name = Unique();
        using var running = new SingleInstance(name) { CallerLimit = enough };
        int calls = 0;
        running.Listen(_ => Interlocked.Increment(ref calls));
        // a caller sending a huge line gets no "ok" and the listener goes on
        await running.Ready.WaitAsync(enough, ct);
        using (var client = new NamedPipeClientStream(".", "Ogive.open." + name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
        {
            await client.ConnectAsync((int)enough.TotalMilliseconds, ct);
            var big = Encoding.UTF8.GetBytes(new string('a', SingleInstance.MaxBytes + 10) + "\n\n");
            try { client.Write(big, 0, big.Length); client.Flush(); } catch (IOException) { }
            using var reader = new StreamReader(client);
            string? answer = null;
            try { answer = reader.ReadLine(); } catch (IOException) { }
            Assert.NotEqual("ok", answer);
        }
        // a caller that is not the real sender, sending one path more than the listener takes, is refused too
        // (Ready is now the listener's next pipe: the first caller was taken before it was refused)
        await running.Ready.WaitAsync(enough, ct);
        using (var client = new NamedPipeClientStream(".", "Ogive.open." + name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
        {
            await client.ConnectAsync((int)enough.TotalMilliseconds, ct);
            var lines = string.Concat(Enumerable.Range(0, SingleInstance.MaxPaths + 1).Select(i => $"/tmp/{i}.grtload\n")) + "\n";
            var bytes = Encoding.UTF8.GetBytes(lines);
            try { client.Write(bytes, 0, bytes.Length); client.Flush(); } catch (IOException) { }
            using var reader = new StreamReader(client);
            string? answer = null;
            try { answer = reader.ReadLine(); } catch (IOException) { }
            Assert.NotEqual("ok", answer);
        }
        // 40 paths: the first 32 are sent by the real sender, and the 8 left over are counted so they can be told
        var got = new TaskCompletionSource<Handover>();
        using var running2 = new SingleInstance(Unique()) { CallerLimit = enough };
        running2.Listen(p => got.TrySetResult(p));
        // (a different name on purpose: the first listener may still be closing its refused caller)
        var many = Enumerable.Range(0, 40).Select(i => $"/tmp/{i}.grtload").ToList();
        await running2.Ready.WaitAsync(enough, ct);
        Assert.True(new SingleInstance(running2.Name).Send(many, (int)enough.TotalMilliseconds));
        var handed = await got.Task.WaitAsync(enough, ct);
        Assert.Equal(SingleInstance.MaxPaths, handed.Paths.Count);
        Assert.Equal(40 - SingleInstance.MaxPaths, handed.NotSent);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Ready_is_set_only_while_a_pipe_waits_and_renews_after_each_caller()
    {
        var ct = TestContext.Current.CancellationToken;
        string name = Unique();
        using var running = new SingleInstance(name) { CallerLimit = TimeSpan.FromSeconds(60) };
        var first = running.Ready;
        Assert.False(first.IsCompleted);   // nothing listens yet
        var got = new System.Collections.Concurrent.BlockingCollection<Handover>();
        running.Listen(got.Add);
        await first.WaitAsync(TimeSpan.FromSeconds(60), ct);
        Assert.True(new SingleInstance(name).Send(["/tmp/a.grtload"], 60_000));
        Assert.True(got.TryTake(out _, 60_000, ct));
        // after a caller the listener's next pipe is a new readiness, met again once that pipe is open
        var next = running.Ready;
        Assert.NotSame(first, next);
        await next.WaitAsync(TimeSpan.FromSeconds(60), ct);
        Assert.True(new SingleInstance(name).Send(["/tmp/b.grtload"], 60_000));
        Assert.True(got.TryTake(out var second, 60_000, ct));
        Assert.Equal(Path.GetFullPath("/tmp/b.grtload"), second!.Paths.Single());
    }

    /// <summary>A later start runs on a thread of its own (the mutex is recursive per thread).</summary>
    static Task<StartRole> LaterStart(string name, IReadOnlyList<string> files) =>
        Task.Factory.StartNew(() => { using var s = new SingleInstance(name); return s.Begin(files, 5000); },
            TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    [Fact]
    public async Task Every_later_start_hands_over_and_ends_and_one_with_no_file_brings_the_window_forward()
    {
        string name = Unique();
        using var first = new SingleInstance(name);
        Assert.Equal(StartRole.First, first.Begin([]));
        var got = new System.Collections.Concurrent.BlockingCollection<Handover>();
        first.Listen(got.Add);
        Assert.Equal(StartRole.HandedOver, await LaterStart(name, []));   // no file: it still hands over (come to the front)
        Assert.True(got.TryTake(out var front, 5000, TestContext.Current.CancellationToken));
        Assert.Empty(front!.Paths);
        Assert.Equal(0, front.NotSent);
        Assert.Equal(StartRole.HandedOver, await LaterStart(name, ["/tmp/x.grtload", "", "  "]));   // empty arguments are no files
        Assert.True(got.TryTake(out var one, 5000, TestContext.Current.CancellationToken));
        Assert.Equal([Path.GetFullPath("/tmp/x.grtload")], one!.Paths);
        Assert.Equal(0, one.NotSent);
    }

    [Fact]
    public async Task The_first_start_listens_before_its_window_and_keeps_what_came_until_there_is_one()
    {
        string name = Unique();
        using var first = new SingleInstance(name);
        Assert.Equal(StartRole.First, first.Begin(["/tmp/own.grtload"]));
        // the window is still being built: nobody to give the files to yet, but the later start is answered at once
        Assert.Equal(StartRole.HandedOver, await LaterStart(name, ["/tmp/early 1.grtload"]));
        Assert.Equal(StartRole.HandedOver, await LaterStart(name, ["/tmp/early 2.grtload"]));
        var got = new List<Handover>();
        first.Listen(h => { lock (got) got.Add(h); });   // the window is there now
        lock (got)
        {
            Assert.Equal(2, got.Count);
            Assert.Equal(Path.GetFullPath("/tmp/early 1.grtload"), got[0].Paths.Single());
            Assert.Equal(Path.GetFullPath("/tmp/early 2.grtload"), got[1].Paths.Single());
        }
    }

    [Fact]
    public async Task A_running_Ogive_whose_name_looks_abandoned_still_gets_the_later_starts()
    {
        // the thread that took the name has ended (the name now looks abandoned) but the Ogive still listens
        string name = Unique();
        using var first = new SingleInstance(name);
        Assert.Equal(StartRole.First, await Task.Factory.StartNew(() => first.Begin([]), TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        var got = new System.Collections.Concurrent.BlockingCollection<Handover>();
        first.Listen(got.Add);
        Assert.Equal(StartRole.HandedOver, await LaterStart(name, ["/tmp/after.grtload"]));
        Assert.True(got.TryTake(out var h, 5000, TestContext.Current.CancellationToken));
        Assert.Equal(Path.GetFullPath("/tmp/after.grtload"), h!.Paths.Single());
    }

    [Fact]
    public void What_cannot_go_over_the_wire_is_counted_not_dropped()
    {
        string body = SingleInstance.Body(["/a.grtload", "", "/b\n.grtload", "/c.grtload"]);
        Assert.Equal($"{Path.GetFullPath("/a.grtload")}\n{Path.GetFullPath("/c.grtload")}\n:more 1\n\n", body);
        Assert.Equal($"{Path.GetFullPath("/a.grtload")}\n\n", SingleInstance.Body(["/a.grtload"]));
        Assert.Equal("\n", SingleInstance.Body([]));
    }
}
