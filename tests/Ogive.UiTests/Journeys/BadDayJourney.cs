using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests.Journeys;

/// <summary>Journey 5: a bad day. A database that is not there, a database that cannot be written, a load file that will
/// not open, a disk that is full when the person saves. Each says so in calm words (the notice over everything for
/// what the person did and lost; a message for what they only asked) and loses nothing.</summary>
public class BadDayJourney
{
    static readonly string[] SystemWords = ["Access to the path", "denied", "Exception", "System.", "HRESULT", "0x"];

    static void Calm(string text)
    {
        foreach (var w in SystemWords) Assert.DoesNotContain(w, text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The notice over everything is up, says this much, and closes with its one button (Esc too).</summary>
    static void TheNotice(Run run, string startsWith)
    {
        var shell = run.Shell;
        Assert.True(shell.ConfirmOpen, "no notice came");
        Assert.StartsWith(startsWith, shell.ConfirmTitle);
        Calm(shell.ConfirmTitle);
        Assert.Equal("", shell.ConfirmPrimary);
        Assert.Equal(Loc.T("About.Close"), shell.ConfirmCancelText);
        run.Press(Avalonia.Input.PhysicalKey.Escape);
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public void No_database_is_a_quiet_page_not_a_stop() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start(database: Path.Combine(home.Root, "gone", "GordonsReloadingTool.db"));
        await run.DatabaseReady;
        run.Settle();
        var shell = run.Shell;
        Assert.False(shell.HasDatabase);
        Assert.False(shell.Library.DatabaseFound);
        Assert.Equal(Loc.T("Library.NoDatabaseFoundPutYour"), shell.Library.DatabaseText);
        Assert.False(shell.ConfirmOpen);                              // a missing database is not an alarm on start
        Assert.False(shell.DatabaseLoading);

        // searching the library says why there is nothing, in words
        shell.ShowPalette("propellant");
        Assert.True(shell.Palette.IsOpen);
        Assert.Equal(Loc.T("Shell.TheDatabaseOfGordonsReloading"), shell.Palette.EmptyReason?.Invoke("", "propellant"));
        shell.Palette.Close();

        // and the work goes on: open a load, change it, save it
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        double kg = shell.Session!.GetBase(Fields.Charge);
        await run.Recomputed(() => shell.Session.SetBase(Fields.Charge, kg * 1.02));
        await shell.SaveAsync();
        Assert.False(shell.Session.Changed);
        Assert.Equal(kg * 1.02, LoadEdit.GetBase(GrtLoadFile.Open(file), Fields.Charge), 9);
        Assert.True(await run.QuitAsync());
    });

    [Fact]
    public void A_database_that_cannot_be_written_says_so_and_keeps_the_load() => HeadlessUi.RunAsync(async () =>
    {
        // a folder's read-only flag does not stop writes there: shown as skipped, not passed
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows: a folder's read-only flag does not stop writes there"); return; }
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        double kg = shell.Session!.GetBase(Fields.Charge);
        await run.Recomputed(() => shell.Session.SetBase(Fields.Charge, kg * 1.03));
        var mode = File.GetUnixFileMode(home.UserDb);
        try
        {
            File.SetUnixFileMode(home.UserDb, UnixFileMode.UserRead | UnixFileMode.UserExecute);   // read-only
            shell.KeepEntry("propellant");
            Assert.True(shell.Entry.IsOpen);
            shell.Entry.Name += " mine";
            shell.Entry.ConfirmCommand.Execute(null);
            run.Settle();
            TheNotice(run, "Couldn't save to your database");
        }
        finally { File.SetUnixFileMode(home.UserDb, mode); }
        Assert.False(File.Exists(shell.User.PathOf("propellant")));   // nothing half written
        // the load is as the person left it, still unsaved, still undoable; the database came right at once
        Assert.True(shell.Session.Changed);
        Assert.Equal(kg * 1.03, shell.Session.GetBase(Fields.Charge), 12);
        Assert.True(shell.Session.CanUndo);
        shell.KeepEntry("propellant");
        shell.Entry.Name += " mine";
        shell.Entry.ConfirmCommand.Execute(null);
        run.Settle();
        Assert.False(shell.ConfirmOpen);
        Assert.True(File.Exists(shell.User.PathOf("propellant")));
        await shell.SaveAsync();
        Assert.False(shell.Session.Changed);
    });

    [Theory]
    [InlineData("empty")]
    [InlineData("text")]
    [InlineData("half")]
    [InlineData("folder")]
    [InlineData("gone")]
    public void A_file_that_will_not_open_is_said_calmly_and_the_open_load_is_untouched(string kind) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string good = home.CopyExample(GmpLoads.Examples[0]);
        string bad = Path.Combine(home.Loads, "Bad load.grtload");
        switch (kind)
        {
            case "empty": File.WriteAllBytes(bad, []); break;
            case "text": File.WriteAllText(bad, "this is a shopping list, not a load\n"); break;
            case "half": File.WriteAllBytes(bad, File.ReadAllBytes(good)[..2000]); break;
            case "folder": Directory.CreateDirectory(bad); break;
        }
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(good));
        await run.Computed();
        double kg = shell.Session!.GetBase(Fields.Charge);
        await run.Recomputed(() => shell.Session.SetBase(Fields.Charge, kg * 1.04));   // work not saved yet
        int tabs = shell.Tabs.Count;

        Assert.Equal(0, shell.OpenPaths([bad]));
        run.Settle();
        Assert.Equal(tabs, shell.Tabs.Count);
        Assert.Equal(good, shell.Session.Path);
        Assert.Equal(kg * 1.04, shell.Session.GetBase(Fields.Charge), 12);
        Assert.True(shell.Session.Changed);                                      // the unsaved work is still unsaved, and there
        Assert.True(shell.Session.CanUndo);
        // the word for it: the notice, in plain words, naming the file
        TheNotice(run, kind switch
        {
            "gone" => Loc.F("Shell.CouldntOpen0Because1", "Bad load.grtload", Loc.T("Common.Trouble.Gone")),
            _ => Loc.F("Shell.CouldntOpen0ItDoesnt", "Bad load.grtload"),   // a folder too: not a load file, not "not allowed"
        });

        // Command+O with the same file in the dialog: the same, and the keys still work after it
        run.Host.OpenAnswers.Enqueue([bad]);
        await shell.OpenCommand.ExecuteAsync(null);
        run.Settle();
        TheNotice(run, "Couldn't open");
        Assert.Equal(good, shell.Session.Path);
        Assert.False(shell.ConfirmOpen);
        // nothing of it is remembered among the recent loads
        Assert.DoesNotContain(shell.Prefs.Recent, r => r.Path == bad);
        // and the work is still saved by the same keys
        await shell.SaveAsync();
        Assert.False(shell.Session.Changed);
        Assert.Equal(kg * 1.04, LoadEdit.GetBase(GrtLoadFile.Open(good), Fields.Charge), 9);
    });

    [Fact]
    public void A_full_disk_at_save_gives_a_notice_keeps_the_file_and_the_work_and_a_retry_works() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples[0]);
        byte[] before = File.ReadAllBytes(file);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        var s = shell.Session!;
        double kg = s.GetBase(Fields.Charge);
        await run.Recomputed(() => s.SetBase(Fields.Charge, kg * 1.05));

        var was = LoadSession.Saver;
        long reached = 0;
        try
        {
            // The disk fills up inside the write. The load is laid out as GMP lays it out and goes
            // through GMP's own AtomicFile (its temp file beside the target, then the rename), the stream failing after
            // 4 KB: the old file must survive and the temp file must be gone
            LoadSession.Saver = (doc, path) =>
            {
                string layout = Path.Combine(home.Root, "layout-" + Guid.NewGuid().ToString("N"));
                GrtLoadFile.Write(doc.Snapshot(), layout);
                byte[] bytes = File.ReadAllBytes(layout);
                File.Delete(layout);
                AtomicFile.Write(path, fs =>
                {
                    var full = new FullDisk(fs, 4096);
                    try { full.Write(bytes); }
                    finally { Interlocked.Add(ref reached, full.Written); }
                });
            };
            await shell.SaveAsync();
            run.Settle();
            TheNotice(run, "Couldn't save");
            Assert.True(Interlocked.Read(ref reached) >= 4096, "the save never reached the disk");
            Assert.Equal(before, File.ReadAllBytes(file));              // the old file is exactly as it was
            Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));   // and no temp file is left beside it
            Assert.True(s.Changed);                                    // still unsaved, so quitting still asks
            Assert.True(shell.MustAskToQuit);
            Assert.Equal(kg * 1.05, s.GetBase(Fields.Charge), 12);
            Assert.True(s.CanUndo);
            Assert.Contains("*", shell.Title.Length > 0 ? shell.Title + (shell.Changed ? "*" : "") : "*");
            Assert.True(shell.Changed);
            // Save As to another place that is full too: the same, and the session keeps its own file
            run.Host.SaveAnswers.Enqueue(Path.Combine(home.Out, "copy.grtload"));
            await shell.SaveAsAsync();
            run.Settle();
            TheNotice(run, "Couldn't save");
            Assert.False(File.Exists(Path.Combine(home.Out, "copy.grtload")));
            Assert.Empty(Directory.GetFiles(home.Out));                  // no temp file there either
            Assert.Equal(file, s.Path);
        }
        finally { LoadSession.Saver = was; }

        // room again: the same keys save it
        run.Chord(Avalonia.Input.PhysicalKey.S);
        await run.Until(() => !s.Changed, "the retry to save");
        Assert.False(shell.ConfirmOpen);
        Assert.Equal(kg * 1.05, LoadEdit.GetBase(GrtLoadFile.Open(file), Fields.Charge), 9);
        Assert.True(await run.QuitAsync());
    });

    [Fact]
    public void A_file_the_person_may_not_write_keeps_its_old_content_and_says_so() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string folder = Directory.CreateDirectory(Path.Combine(home.Root, "locked")).FullName;
        string file = home.CopyExample(GmpLoads.Examples[0], folder);
        byte[] before = File.ReadAllBytes(file);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        var s = shell.Session!;
        await run.Recomputed(() => s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 1.01));
        if (OperatingSystem.IsWindows())
        {
            // Windows has no read-only folder that stops a write, so another program holds the
            // file with no sharing at all (as a spreadsheet or a sync tool does): the rename over it fails
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                await shell.SaveAsync();
                run.Settle();
                TheNotice(run, "Couldn't save");
                Assert.True(s.Changed);
            }
        }
        else
        {
            var mode = File.GetUnixFileMode(folder);
            try
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                File.SetUnixFileMode(file, UnixFileMode.UserRead);
                await shell.SaveAsync();
                run.Settle();
                TheNotice(run, Loc.F("Shell.CouldntSave0", Loc.T("Common.Trouble.Denied")));   // not allowed, not "busy"
                Assert.True(s.Changed);
            }
            finally { File.SetUnixFileMode(folder, mode); File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        }
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Equal([file], Directory.GetFiles(folder));   // no half-written leftovers
    });

    [Fact]
    public void A_ladder_that_cannot_be_exported_and_a_card_that_cannot_be_saved_say_so_in_a_notice() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        shell.Page = Page.Ladder;
        run.Settle();
        shell.Ladder.RefreshNow();
        string nowhere = Path.Combine(home.Root, "unplugged", "drive", "ladder.csv");   // the folder is not there
        run.Host.TableAnswers.Enqueue(nowhere);
        await shell.ExportLadderAsync();
        run.Settle();
        TheNotice(run, "Couldn't save");
        Assert.False(File.Exists(nowhere));

        shell.Page = Page.Canvas;
        run.Settle();
        run.Host.CardAnswers.Enqueue(Path.Combine(home.Root, "unplugged", "drive", "card.pdf"));
        await shell.SaveCardAsync();
        if (shell.CardExtra.IsOpen) shell.CardExtra.SaveCommand.Execute(null);
        await shell.CardWork;
        run.Settle();
        TheNotice(run, "Couldn't save");
        Assert.False(shell.Session!.Changed);
    });

    /// <summary>A disk that is full after <c>room</c> bytes: the write that would pass it fails as Windows says it.</summary>
    sealed class FullDisk(Stream inner, long room) : Stream
    {
        public long Written { get; private set; }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            long fits = Math.Min(buffer.Length, room - Written);
            if (fits > 0) { inner.Write(buffer[..(int)fits]); Written += fits; }
            if (fits < buffer.Length) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        }
        public override void Flush() => inner.Flush();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Written; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
