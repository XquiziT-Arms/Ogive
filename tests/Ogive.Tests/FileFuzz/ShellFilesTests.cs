using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests.FileFuzz;

/// <summary>Opening and saving through the shell, with files that cannot be had.</summary>
public class ShellFilesTests
{
    static string Good(string dir, string name = "good.grtload") { string p = Path.Combine(dir, name); File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), p); return p; }

    [Fact]
    public void A_file_that_cannot_be_opened_says_why_in_calm_words_and_the_open_loads_stay()
    {
        string dir = TestHome.NewFolder("shell-open");
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Good(dir)));
        Assert.Single(shell.Tabs);

        string locked = Good(dir, "locked.grtload");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(shell.OpenPath(locked));
            Said(shell, Loc.F("Shell.CouldntOpen0Because1", "locked.grtload", Loc.T("Common.Trouble.Busy")));
        }
        Assert.False(shell.OpenPath(Path.Combine(dir, "missing.grtload")));
        Said(shell, Loc.F("Shell.CouldntOpen0Because1", "missing.grtload", Loc.T("Common.Trouble.Gone")));

        string notLoad = Path.Combine(dir, "text.grtload");
        File.WriteAllText(notLoad, "hello");
        Assert.False(shell.OpenPath(notLoad));
        Said(shell, Loc.F("Shell.CouldntOpen0ItDoesnt", "text.grtload"));

        string huge = Path.Combine(dir, "huge.grtload");
        using (var f = File.Create(huge)) f.SetLength(BoundedFile.MaxBytes + 1);
        Assert.False(shell.OpenPath(huge));
        Said(shell, Loc.F("Shell.CouldntOpen0Because1", "huge.grtload", Loc.T("Common.Trouble.TooBig")));   // Too big, not "not a load"

        foreach (var odd in new[] { dir, "", "bad\0name.grtload", new string('a', 5000) + ".grtload" })   // a folder, nothing, a name no system has, a name too long
        {
            Assert.False(shell.OpenPath(odd));
            Assert.True(shell.ConfirmOpen, $"no notice for {odd[..Math.Min(odd.Length, 20)]}");
            shell.Answer("cancel");
        }
        Assert.Single(shell.Tabs);
        Assert.Equal(1, shell.OpenPaths([notLoad, Good(dir, "second.grtload")]));
        Said(shell, Loc.F("Shell.CouldntOpen0ItDoesnt", "text.grtload"));
        Assert.Equal(0, shell.OpenPaths([notLoad, Path.Combine(dir, "missing.grtload")]));
        Said(shell, Loc.F("Shell.FilesCouldntBeOpened", 2));
    }

    /// <summary>A failed open is the notice (title, the system's text as its details, only Close), not a message that fades.</summary>
    static void Said(ShellViewModel shell, string title)
    {
        Assert.True(shell.ConfirmOpen, "no notice for: " + title);
        Assert.Equal(title, shell.ConfirmTitle);
        Assert.Equal("", shell.ConfirmPrimary);
        shell.Answer("cancel");
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public void Saving_over_a_file_the_person_may_not_write_says_not_allowed_not_busy()
    {
        // GMP's save wraps the permission error in an IOException; the inner cause is the reason
        var wrapped = new IOException("Access to the path is denied.", new UnauthorizedAccessException("Access to the path is denied."));
        Assert.Equal("Denied", Trouble.Kind(wrapped));
        Assert.Equal("Gone", Trouble.Kind(new IOException("x", new DirectoryNotFoundException("x"))));
        Assert.Equal("Busy", Trouble.Kind(new IOException("x", new IOException("held"))));
        Assert.Equal("TooBig", Trouble.Kind(new FileTooLargeException("big.grtload", BoundedFile.MaxBytes)));
        if (OperatingSystem.IsWindows()) return;   // a read-only folder does not stop writes there

        // and through the shell, with a real read-only folder and file, as GMP's own save throws it
        string dir = TestHome.NewFolder("shell-readonly");
        string file = Good(dir);
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(file));
        var s = shell.Session!;
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.95);
        var mode = File.GetUnixFileMode(file);
        try
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead);
            using (ReadOnlyFolder(dir)) shell.SaveCommand.Execute(null);
        }
        finally { File.SetUnixFileMode(file, mode); }
        Assert.True(s.Changed);
        Said(shell, Loc.F("Shell.CouldntSave0", Loc.T("Common.Trouble.Denied")));
    }

    /// <summary>Makes saving over the file fail the way the system does: on Windows another program holds the file; elsewhere
    /// (a lock there does not stop a rename) the folder takes no new files.</summary>
    static IDisposable Unwritable(string file)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        return ReadOnlyFolder(Path.GetDirectoryName(file)!);
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    static IDisposable ReadOnlyFolder(string dir)
    {
        var was = File.GetUnixFileMode(dir);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Undo(() => File.SetUnixFileMode(dir, was));
    }

    sealed class Undo(Action undo) : IDisposable { public void Dispose() => undo(); }

    [Fact]
    public void A_load_that_cannot_be_saved_says_so_keeps_its_changes_and_leaves_the_old_file_whole()
    {
        string dir = TestHome.NewFolder("shell-save");
        string file = Good(dir);
        var before = File.ReadAllBytes(file);
        var shell = TestHome.Shell();
        shell.OpenPath(file);
        var s = shell.Session!;
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.9);
        Assert.True(s.Changed);

        // the file cannot be replaced: another program holds it
        using (Unwritable(file))
            shell.SaveCommand.Execute(null);
        Assert.True(s.Changed);                         // nothing is lost
        Assert.True(shell.ConfirmOpen);                 // a notice, with only Close
        Assert.Equal(before, File.ReadAllBytes(file));  // and the file is as it was
        Assert.Empty(Directory.GetFiles(dir, "*.tmp*")); // no half-written file left beside it
        shell.Escape();

        // the folder is gone (a disk taken out, a share dropped)
        var gone = Path.Combine(dir, "vanished", "x.grtload");
        Assert.Throws<DirectoryNotFoundException>(() => s.Save(gone));
        Assert.True(s.Changed);

        // and when it can be written again, it is saved
        shell.SaveCommand.Execute(null);
        Assert.False(s.Changed);
        Assert.NotEqual(before, File.ReadAllBytes(file));
        using var back = LoadSession.Open(file);
        Assert.Equal(s.GetBase(Fields.Charge), back.GetBase(Fields.Charge), 12);
    }
}
