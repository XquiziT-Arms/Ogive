using System.Diagnostics;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The longer tour, its steps, its way out, and the READ ME of the Windows zip.</summary>
public class Round9TourTests
{
    static ShellViewModel Shell()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        return shell;
    }

    [Fact]
    public void The_tour_walks_the_pages_in_order_and_never_writes_to_the_load()
    {
        using var shell = Shell();
        var session = shell.Session!;
        double charge = session.GetBase(Fields.Charge);
        Assert.False(session.Changed);
        shell.StartTour();
        var seen = new List<(string Id, Page Page)>();
        while (shell.TourOpen)
        {
            seen.Add((shell.TourId, shell.Page));
            Assert.Equal(seen.Count, shell.TourStep);
            Assert.Equal(ShellViewModel.TourAll.Length, shell.TourSteps);
            Assert.False(string.IsNullOrWhiteSpace(shell.TourTitle));
            Assert.False(string.IsNullOrWhiteSpace(shell.TourText));
            Assert.DoesNotContain("{", shell.TourText);
            shell.TourNext();
        }
        Assert.Equal(ShellViewModel.TourAll, seen.Select(s => s.Id).ToArray());
        Assert.Equal(Page.Ladder, seen.Single(s => s.Id == "ladder").Page);
        Assert.Equal(Page.Measured, seen.Single(s => s.Id == "measured").Page);
        Assert.All(seen.Where(s => s.Id is not ("ladder" or "measured")), s => Assert.Equal(Page.Canvas, s.Page));
        Assert.Equal("find", seen[^1].Id);              // the search box and the note come last
        Assert.True(shell.Prefs.TourDone);
        Assert.False(session.Changed);                   // the tour moved between pages and nothing else
        Assert.Equal(charge, session.GetBase(Fields.Charge));
        Assert.Equal(Page.Canvas, shell.Page);
    }

    [Fact]
    public void A_tour_begun_with_nothing_open_ends_on_Home_and_closes_its_empty_load()
    {
        // After the tour, the "Welcome to Ogive" page
        using var shell = TestHome.Shell();
        Assert.Null(shell.Session);
        shell.StartTour();
        Assert.Single(shell.Tabs);                       // an empty load, so there is something to point at
        while (shell.TourOpen) shell.TourNext();
        Assert.Equal(Page.Library, shell.Page);
        Assert.Empty(shell.Tabs);
        Assert.False(shell.HasLoad);
        Assert.True(shell.Prefs.TourDone);
    }

    [Fact]
    public void A_tours_empty_load_that_was_changed_stays_open()
    {
        using var shell = TestHome.Shell();
        shell.StartTour();
        var session = shell.Session!;
        session.SetBase(Fields.Charge, session.GetBase(Fields.Charge) + 1);
        Assert.True(session.Changed);
        while (shell.TourOpen) shell.TourNext();
        Assert.Single(shell.Tabs);
        Assert.Same(session, shell.Session);
    }

    [Fact]
    public void Escape_skips_to_the_note_then_ends_the_tour_and_returns_to_the_page_it_began_on()
    {
        using var shell = Shell();
        shell.Page = Page.Ladder;
        shell.StartTour();
        Assert.Equal(1, shell.TourStep);
        Assert.Equal(Page.Canvas, shell.Page);
        Assert.True(shell.Escape());                     // from any step: the note
        Assert.True(shell.TourOpen && shell.TourLast);
        Assert.True(shell.Escape());                     // the note was seen: out
        Assert.False(shell.TourOpen);
        Assert.True(shell.Prefs.TourDone);
        Assert.Equal(Page.Ladder, shell.Page);
        Assert.False(shell.Session!.Changed);
    }

    [Fact]
    public void A_step_with_nothing_on_screen_is_left_out_and_the_steps_are_renumbered()
    {
        using var shell = Shell();
        shell.StartTour();
        shell.TourNext(); shell.TourNext();              // 3: assist
        Assert.Equal("assist", shell.TourId);
        shell.TourDrop();
        Assert.Equal(ShellViewModel.TourAll.Length - 1, shell.TourSteps);
        Assert.Equal(3, shell.TourStep);
        Assert.Equal("pin", shell.TourId);               // going on: the next one takes its number
        Assert.Equal(Loc.F("Tour.StepOf", 3, shell.TourSteps), shell.TourCount);
        shell.TourBack();
        Assert.Equal("drag", shell.TourId);
        shell.TourDrop();                                // going back: the one before
        Assert.Equal("pick", shell.TourId);
        Assert.Equal(1, shell.TourStep);
        shell.TourSkip();
        Assert.True(shell.TourLast);
        int steps = shell.TourSteps;
        shell.TourDrop();                                // the note is never left out
        Assert.Equal(steps, shell.TourSteps);
        Assert.Equal("find", shell.TourId);
    }

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "readme.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/readme.py");
    }

    [Fact]
    public void The_zips_READ_ME_comes_in_every_language_and_ends_with_the_apps_own_safety_sentence()
    {
        string root = Root(), outDir = TestHome.NewFolder("readme");
        ProcessStartInfo Start(string exe) => new(exe) { ArgumentList = { Path.Combine(root, "packaging", "readme.py"), Path.Combine(root, "src", "Ogive", "Lang"), "9.9.9", outDir }, RedirectStandardError = true, RedirectStandardOutput = true };
        Process? run = null;
        foreach (var exe in new[] { "python3", "python" })
            try { run = Process.Start(Start(exe)); if (run != null) break; } catch (System.ComponentModel.Win32Exception) { }
        if (run == null) { Assert.Skip("no Python on this machine"); return; }
        run.WaitForExit();
        Assert.Equal(0, run.ExitCode);
        var langs = Directory.GetFiles(Path.Combine(root, "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, langs.Length);
        foreach (var file in langs)
        {
            string code = Path.GetFileNameWithoutExtension(file);
            var strings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string body = File.ReadAllText(Path.Combine(outDir, "READ ME languages", $"READ ME {code}.txt"));
            Assert.Contains("9.9.9", body);
            Assert.DoesNotContain("{", body);
            // the app's own words, not a copy (wrapped: a break takes the place of a space, or sits between two CJK characters)
            static string Squash(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
            Assert.EndsWith(Squash(strings["About.ASimulationIsNotLoad"]), Squash(body));
            Assert.EndsWith("\r\n", body);
            Assert.DoesNotContain("\n", body.Replace("\r\n", ""));
            // wrapped at about 100 columns (Windows 10 Notepad does not wrap)
            // (CJK, Hangul and full-width characters take two columns)
            Assert.All(body.TrimStart('\uFEFF').Split("\r\n"), line => Assert.True(line.Sum(c => c is >= '\u2E80' and <= '\uFFDC' ? 2 : 1) <= 100, code + ": " + line));
            Assert.Contains("Ogive.exe", body);
            Assert.Contains("GordonsReloadingTool.db", body);
        }
        Assert.Equal(File.ReadAllText(Path.Combine(outDir, "READ ME languages", "READ ME en.txt")), File.ReadAllText(Path.Combine(outDir, "READ ME.txt")));
    }
}
