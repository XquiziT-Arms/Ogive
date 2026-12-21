using Ogive.Core;

namespace Ogive.Tests;

/// <summary>(files): the command line's file names (N7), what a path names before it is opened (N8,
/// N12) and which exceptions count as a file's trouble (I9).</summary>
public sealed class Review012FileTests
{
    [Fact]
    public void A_file_whose_name_starts_with_a_dash_is_still_a_file()
    {
        string dir = TestHome.NewFolder("dash");
        string dashed = Path.Combine(dir, "-old.txt");
        File.WriteAllText(dashed, "x");
        var files = Program.Files(["--db", "/x/g.db", "-loads 2.grtload", dashed, "-psn_0_123", "", "  ", "a.grtload", "--", "--db", "-x"], out var db);
        Assert.Equal("/x/g.db", db);
        Assert.Equal(["-loads 2.grtload", dashed, "a.grtload", "--db", "-x"], files);
        Assert.Empty(Program.Files(["--selftest-like", "-v"], out db));
        Assert.Null(db);
    }

    [Fact]
    public void A_folder_is_not_a_load_file_and_a_plain_file_or_a_missing_one_is_left_to_the_open()
    {
        string dir = TestHome.NewFolder("plain");
        string folder = Path.Combine(dir, "Looks like a load.grtload");
        Directory.CreateDirectory(folder);
        Assert.True(PlainFile.IsSomethingElse(folder));
        string file = Path.Combine(dir, "real.grtload");
        File.WriteAllText(file, "<x/>");
        Assert.False(PlainFile.IsSomethingElse(file));
        Assert.False(PlainFile.IsSomethingElse(Path.Combine(dir, "gone.grtload")));
        Assert.False(PlainFile.IsSomethingElse(""));
    }

    [Fact]
    public void Windows_device_and_pipe_paths_are_not_load_files()
    {
        Assert.True(PlainFile.IsWindowsDevice(@"\\.\pipe\load.grtload"));
        Assert.True(PlainFile.IsWindowsDevice(@"\\.\CON"));
        Assert.True(PlainFile.IsWindowsDevice(@"\\?\GLOBALROOT\Device\Null"));
        Assert.False(PlainFile.IsWindowsDevice(@"\\?\C:\Loads\a.grtload"));
        Assert.False(PlainFile.IsWindowsDevice(@"\\?\UNC\server\share\a.grtload"));
        Assert.False(PlainFile.IsWindowsDevice(@"C:\Loads\a.grtload"));
        Assert.False(PlainFile.IsWindowsDevice(@"\\server\share\a.grtload"));
    }

    [Fact]
    public async Task A_named_pipe_with_a_load_name_is_refused_at_once_and_does_not_hang()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Windows has no FIFO in the file system; its pipe paths are tested by name"); return; }
        string fifo = Path.Combine(TestHome.NewFolder("fifo"), "pipe.grtload");
        Assert.Equal(0, mkfifo(fifo, 0x180));   // libc's mkfifo: no mkfifo tool needed
        var check = Task.Factory.StartNew(() => PlainFile.IsSomethingElse(fifo), TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);   // a thread of its own: the limit times the check, not a wait for a pool thread
        Assert.True(await check.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        // and the shell says "not a load file" instead of freezing in the open
        using var shell = TestHome.Shell();
        var open = Task.Factory.StartNew(() => shell.OpenPaths([fifo]), TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Equal(0, await open.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(Loc.F("Shell.CouldntOpen0ItDoesnt", "pipe.grtload"), shell.ConfirmTitle);
    }

    [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
    static extern int mkfifo([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, int mode);

    [Fact]
    public void Only_a_file_s_own_troubles_count_as_file_problems()
    {
        Assert.True(Trouble.IsFileProblem(new IOException()));
        Assert.True(Trouble.IsFileProblem(new FileNotFoundException()));
        Assert.True(Trouble.IsFileProblem(new Grt.Core.FileTooLargeException("x", 1)));
        Assert.True(Trouble.IsFileProblem(new System.Xml.XmlException()));
        Assert.True(Trouble.IsFileProblem(new FormatException()));
        Assert.True(Trouble.IsFileProblem(new InvalidDataException()));
        Assert.True(Trouble.IsFileProblem(new UnauthorizedAccessException()));
        // bugs in Ogive or GMP are not "this file is damaged": they go to the crash report
        Assert.False(Trouble.IsFileProblem(new ArgumentOutOfRangeException()));
        Assert.False(Trouble.IsFileProblem(new ArgumentException()));
        Assert.False(Trouble.IsFileProblem(new ObjectDisposedException("x")));
        Assert.False(Trouble.IsFileProblem(new InvalidOperationException()));
        Assert.False(Trouble.IsFileProblem(new NotSupportedException()));
        Assert.False(Trouble.IsFileProblem(new OverflowException()));
        Assert.False(Trouble.IsFileProblem(new NullReferenceException()));
    }
}
