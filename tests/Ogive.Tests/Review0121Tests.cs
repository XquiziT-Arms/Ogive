using Grt.Core;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>Re-check: an unexpected error while a load opens (N25) and the New entry sheet's load (N27).</summary>
[Collection("Language")]   // sets the language: Loc.Changed reaches every live shell, so it must not run beside the others
public sealed class Review0121Tests
{
    static string Copy(string folder, int i, string name)
    {
        string path = Path.Combine(folder, name);
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[i]), path);
        return path;
    }

    [Fact]
    public void A_bug_while_a_load_opens_is_reported_and_Ogive_keeps_running_with_the_other_loads_untouched()
    {
        Loc.Use("en");
        string loads = TestHome.NewFolder("n25");
        string reports = TestHome.NewFolder("n25-reports");
        using var shell = TestHome.Shell();
        shell.CrashFolder = reports;
        Assert.True(shell.OpenPath(Copy(loads, 0, "kept.grtload")));
        var kept = shell.Session!;
        kept.SetBase(Fields.Charge, kept.GetBase(Fields.Charge) * 0.98);   // unsaved work in the other tab
        Assert.True(kept.Changed);

        // a reader bug: what no bad file throws, with a message that quotes a path and a name
        string other = Copy(loads, 1, "Smith private.grtload");
        shell.Loader = path => throw new KeyNotFoundException("no key in " + path);

        Assert.False(shell.OpenPath(other));   // no exception: the app would have ended here

        Assert.Single(shell.Tabs);
        Assert.Same(kept, shell.Session);
        Assert.True(kept.Changed);
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.F("Shell.CouldntOpen0Because1", "Smith private.grtload", Loc.T("Common.Trouble.Other")), shell.ConfirmTitle);

        // reported through the crash log, with its privacy rules; not told at the next start as a crash
        string report = Assert.Single(CrashLog.Reports(reports));
        Assert.Contains(CrashLog.CaughtTail, Path.GetFileName(report));
        string text = File.ReadAllText(report);
        Assert.Contains("KeyNotFoundException", text);
        Assert.Contains("kept running", text);
        Assert.DoesNotContain("Smith", text);
        Assert.DoesNotContain("private", text);
        Assert.DoesNotContain(loads, text);
        Assert.Null(CrashLog.TakePending(reports));

        // and the next open works as before
        shell.Answer("cancel");
        shell.Loader = path => LoadSession.Open(path, shell.Settings);
        Assert.True(shell.OpenPath(Copy(loads, 2, "next.grtload")));
        Assert.Equal(2, shell.Tabs.Count);
    }

    [Fact]
    public void A_real_crash_report_is_still_told_when_a_caught_one_is_newer()
    {
        string reports = TestHome.NewFolder("n25-both");
        var t = new DateTime(2026, 12, 5, 10, 0, 0);
        string crash = CrashLog.Write(new InvalidOperationException(), reports, t)!;
        Assert.NotNull(CrashLog.WriteCaught(new KeyNotFoundException(), reports, t.AddMinutes(1)));
        Assert.Equal(crash, CrashLog.TakePending(reports));
        Assert.Null(CrashLog.TakePending(reports));
    }

    [Fact]
    public void The_New_entry_sheet_lets_go_of_its_load_when_it_closes()
    {
        Loc.Use("en");
        string loads = TestHome.NewFolder("n27");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy(loads, 0, "entry.grtload")));
        shell.KeepEntry("bullet");
        Assert.Same(shell.Session, shell.EntryFor);
        shell.Entry.Close();
        Assert.Null(shell.EntryFor);
    }
}
