using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>A note explains the "user verified" marks when a load with values not verified yet
/// is opened, and once a new load has its caliber, projectile and powder. One note per opening action; silent for a file
/// already open, a restored draft, a load with every value verified and with the switch off; the switch is saved.</summary>
[Collection("Language")]   // reads the English words
public class Round82VerifyNoticeTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    static ShellViewModel Shell(Prefs prefs, UserDb? user = null, string? drafts = null)
    {
        TestHome.Scope();
        var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("r82-loads"), user ?? new UserDb(TestHome.NewFolder("r82-userdb")));
        shell.DraftsFolder = drafts ?? TestHome.NewFolder("r82-drafts");
        return shell;
    }

    static Prefs On() => new() { VerifyNotice = true };

    static string PrefsFile() => Path.Combine(TestHome.NewFolder("r82-prefs"), "prefs.json");

    static int _n;
    /// <summary>A copy of a GMP example load; with <paramref name="verified"/> every one of its eleven values is verified.</summary>
    static string Copy(string name, bool verified = false, int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("r82-load"), $"{name} {Interlocked.Increment(ref _n)}.grtload");
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[example]));
        foreach (var f in Verify.Inputs)
        {
            doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
            if (verified) Measured.Confirm(doc, f.Section, f.Name);
        }
        Assert.Equal(verified, Verify.NotVerified(doc).Count == 0);
        GrtLoadFile.Save(doc, path);
        return path;
    }

    static string Title(string path) => Path.GetFileNameWithoutExtension(path);

    [Fact]
    public void It_defaults_to_on_and_a_file_without_the_key_reads_on()
    {
        Assert.True(Prefs.ShippedVerifyNotice);   // the tests' own default is off (TestHome), the shipped one is on
        string file = PrefsFile();
        File.WriteAllText(file, """{"Theme":"light"}""");
        Assert.Equal(Prefs.DefaultVerifyNotice, Prefs.Load(file).VerifyNotice);   // a file without the key gets the default
        Assert.Contains(nameof(Prefs.VerifyNotice), Ogive.Core.Portable.MoveFile.TravellingSettings);
    }

    [Fact]
    public void Opening_a_load_with_values_not_verified_shows_the_note_once_and_off_stays_silent_and_is_saved()
    {
        Loc.Use("en");
        using var shell = Shell(On());   // saves go to the tests' own folder (OGIVE_DATA)
        string a = Copy("a");
        Assert.True(shell.OpenPath(a));
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Verify.NoticeTitle"), shell.ConfirmTitle);
        Assert.Equal("User verified values", shell.ConfirmTitle);
        Assert.StartsWith(Loc.F("Verify.NoticeOpen", Title(a)), shell.ConfirmText);
        Assert.Contains(Loc.T("Verify.Legend"), shell.ConfirmText);
        Assert.Contains(Loc.T("Verify.NoticeHow"), shell.ConfirmText);
        Assert.Contains(Loc.T("Verify.NoticeWhy"), shell.ConfirmText);
        Assert.EndsWith(Verify.Note(shell.Session!.Doc), shell.ConfirmText);   // which values are left
        Assert.Equal("Don't show this again", shell.ConfirmTick);
        Assert.True(shell.ConfirmHasTick);
        shell.Answer("cancel");   // closed without the tick: still on
        Assert.False(shell.ConfirmOpen);
        Assert.True(shell.VerifyNotice);

        // a file already open: shown again, not explained again
        Assert.True(shell.OpenPath(a));
        Assert.False(shell.ConfirmOpen);

        // every value verified: nothing to explain
        Assert.True(shell.OpenPath(Copy("done", verified: true)));
        Assert.False(shell.ConfirmOpen);

        // the tick turns it off, for good: this run, and the file
        Assert.True(shell.OpenPath(Copy("b")));
        Assert.True(shell.ConfirmOpen);
        shell.ConfirmTicked = true;
        shell.Answer("cancel");
        Assert.False(shell.VerifyNotice);
        Assert.False(Prefs.Load().VerifyNotice);
        Assert.True(shell.OpenPath(Copy("c")));
        Assert.False(shell.ConfirmOpen);
        using (var again = Shell(Prefs.Load()))
        {
            Assert.False(again.VerifyNotice);
            Assert.True(again.OpenPath(Copy("c2")));
            Assert.False(again.ConfirmOpen);
        }

        // the switch turns it back on (the About page's chip and the search box's line run this command)
        shell.ToggleVerifyNoticeCommand.Execute(null);
        Assert.True(shell.VerifyNotice);
        Assert.True(Prefs.Load().VerifyNotice);
        Assert.True(shell.OpenPath(Copy("d")));
        Assert.True(shell.ConfirmOpen);
        shell.Answer("cancel");
        shell.RunCommand("verifyNotice");   // the search box's line
        Assert.False(shell.VerifyNotice);
        shell.RunCommand("verifyNotice");
        Assert.True(shell.VerifyNotice);
    }

    [Fact]
    public void Several_files_opened_together_are_one_note_about_the_last_with_values_left()
    {
        Loc.Use("en");
        using var shell = Shell(On());
        string a = Copy("a"), b = Copy("b", example: 1), done = Copy("done", verified: true);
        Assert.Equal(3, shell.OpenPaths([a, b, done]));
        Assert.True(shell.ConfirmOpen);
        Assert.StartsWith(Loc.F("Verify.NoticeOpen", Title(b)), shell.ConfirmText);   // b: the last that still has values left
        shell.Answer("cancel");
        Assert.False(shell.ConfirmOpen);   // one note, not one each

        // files already open and a failed one add nothing
        Assert.Equal(2, shell.OpenPaths([a, b, Path.Combine(TestHome.Folder, "r82-none.grtload")]));
        Assert.False(shell.ConfirmOpen is true && shell.ConfirmTitle == Loc.T("Verify.NoticeTitle"));
    }

    [Fact]
    public void A_restored_draft_is_silent()
    {
        Loc.Use("en");
        string drafts = TestHome.NewFolder("r82-drafts-kept");
        string path = Copy("draft");
        var first = Shell(On(), drafts: drafts);   // never closed: a crash leaves its drafts
        {
            first.ReadLastRun();
            Assert.True(first.OpenPath(path));
            first.Answer("cancel");
            var s = first.Session!;
            s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.97);
            first.WriteDraftsNow();
            Assert.Single(Drafts.List(drafts));
        }
        using var next = Shell(On(), drafts: drafts);
        next.ReadLastRun();
        next.RecoverDrafts(Drafts.List(drafts), []);
        Assert.Single(next.Tabs);
        Assert.True(next.VerifyNotice);
        Assert.False(next.ConfirmOpen);
    }

    [Fact]
    public void A_what_if_copy_is_silent()
    {
        Loc.Use("en");
        using var shell = Shell(On());
        Assert.True(shell.OpenPath(Copy("w")));
        shell.Answer("cancel");
        shell.StartWhatIf();
        Assert.Equal(2, shell.Tabs.Count);
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public async Task A_new_load_gets_the_note_once_after_its_third_pick()
    {
        Loc.Use("en");
        var user = new UserDb(TestHome.NewFolder("r82-userdb-picks"));
        var from = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (var table in new[] { "caliber", "projectile", "propellant" })
        {
            var (maker, _, lot) = UserEntries.Names(table, from.Doc);
            UserEntries.Save(user, NoLibrary, table, from.Doc, maker, "R82 " + table, lot);
        }
        using var shell = Shell(On(), user);
        await shell.NewLoadAsync();
        Assert.False(shell.ConfirmOpen);

        void Pick(string table)
        {
            shell.ShowPalette(table);
            shell.Palette.Items.First(i => i.Title.Contains("R82 " + table)).Run();
        }
        Pick("caliber");
        Pick("propellant");
        Assert.False(shell.ConfirmOpen);   // two of three
        Pick("projectile");
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Verify.NoticeTitle"), shell.ConfirmTitle);
        Assert.StartsWith(Loc.T("Verify.NoticeNew"), shell.ConfirmText);
        Assert.Contains(Loc.T("Verify.NoticeHow"), shell.ConfirmText);
        Assert.EndsWith(Verify.Note(shell.Session!.Doc), shell.ConfirmText);
        Assert.True(shell.ConfirmHasTick);
        shell.Answer("cancel");

        Pick("propellant");   // another pick: not again
        Assert.False(shell.ConfirmOpen);

        // turned off: a new load stays silent
        shell.VerifyNotice = false;
        await shell.NewLoadAsync();
        Pick("caliber"); Pick("propellant"); Pick("projectile");
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public void The_note_is_there_in_every_language_in_GMPs_words()
    {
        string[] keys = ["Verify.NoticeTitle", "Verify.NoticeOpen", "Verify.NoticeNew", "Verify.NoticeHow", "Verify.NoticeWhy", "Verify.NoticeCmd", "Verify.DontShow"];
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var texts = Loc.Texts(code);
            foreach (var k in keys) Assert.False(string.IsNullOrWhiteSpace(texts[k]), code + " " + k);
            Assert.Contains("{0}", texts["Verify.NoticeOpen"]);
            Assert.DoesNotContain("{", texts["Verify.NoticeNew"]);
            Assert.DoesNotContain("_", texts["Verify.NoticeCmd"]);   // GMP's menu shortcut marks are not kept
        }
    }
}