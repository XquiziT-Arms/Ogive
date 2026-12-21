using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Batch;
using Xunit;

namespace Ogive.Tests;

/// <summary>Fixes: F1 or the Help button inside Batch keeps a run and its table for the way
/// back, as Import keeps its files (S1); the command line never writes its results over the database Ogive finds by itself
/// or over Ogive's saved data (N3).</summary>
[Collection("Language")]
public sealed class Review400FixTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static int _copies;

    static string CopyOfLoad(string dir)
    {
        string path = Path.Combine(dir, $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    static Ogive.Features.Shell.ShellViewModel BatchShell(out TaskCompletionSource<BatchTable> go)
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(CopyOfLoad(TestHome.NewFolder("r400-load"))));
        var gate = new TaskCompletionSource<BatchTable>();
        go = gate;
        shell.Batch.Store = () => new SideStore(TestHome.NewFolder("r400-batch"));
        shell.Batch.RunWork = _ => gate.Task;
        shell.OpenBatch();
        shell.Batch.VariationsText = "seating [mm]\n3\n5\n";
        return shell;
    }

    static BatchTable TableOf(LoadSession s) =>
        BatchTable.Run([new BatchLoad("x", s.Doc.Snapshot())], BatchVariations.None, [], new Settings(), UnitSet.Metric, ct: Ct);

    // ── S1: F1 inside Batch keeps the run ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task F1_during_a_batch_run_keeps_the_run_and_shows_its_table_on_the_way_back()
    {
        using var shell = BatchShell(out var go);
        var run = shell.Batch.Run();
        Assert.True(shell.Batch.Running);

        Assert.True(shell.OpenHelpFromSheet());           // F1: the sheet makes way for its page
        Assert.True(shell.Learn.IsOpen);
        Assert.Equal("batch", shell.Learn.PageId);
        Assert.False(shell.Batch.IsOpen);
        Assert.True(shell.Batch.IsParked);
        Assert.True(shell.Batch.Running);                 // the run goes on while the help is open

        go.SetResult(TableOf(shell.Session!));
        await run;
        Assert.NotNull(shell.Batch.Table);                // its result is kept, not dropped
        Assert.Equal("", shell.Batch.RunNote);

        shell.Escape();                                   // back from the help
        Assert.False(shell.Learn.IsOpen);
        shell.OpenBatch();
        Assert.True(shell.Batch.IsOpen);
        Assert.False(shell.Batch.IsParked);
        Assert.False(shell.Batch.Running);
        Assert.True(shell.Batch.HasTable);
        Assert.True(shell.Batch.CanExport);
        Assert.Equal("seating [mm]\n3\n5\n", shell.Batch.VariationsText);
    }

    [Fact]
    public async Task Back_from_the_help_while_the_run_goes_on_the_sheet_shows_it_running_then_its_table()
    {
        using var shell = BatchShell(out var go);
        var run = shell.Batch.Run();
        shell.ShowHelpCommand.Execute(null);              // the Help button takes the same way as F1
        Assert.Equal("batch", shell.Learn.PageId);
        Assert.True(shell.Batch.IsParked);
        shell.Escape();
        shell.OpenBatch();
        Assert.True(shell.Batch.IsOpen);
        Assert.True(shell.Batch.Running);                 // still going
        Assert.False(shell.Batch.CanRun);
        go.SetResult(TableOf(shell.Session!));
        await run;
        Assert.False(shell.Batch.Running);
        Assert.True(shell.Batch.HasTable);
    }

    [Fact]
    public async Task A_kept_run_goes_when_the_load_or_the_units_changed_or_the_sheet_is_closed()
    {
        // the load changed while the help was open: the run is stopped and the sheet says why
        using (var shell = BatchShell(out var go))
        {
            var run = shell.Batch.Run();
            Assert.True(shell.OpenHelpFromSheet());
            shell.Escape();
            LoadEdit.SetBase(shell.Session!.Doc, Fields.Charge, LoadEdit.GetBase(shell.Session.Doc, Fields.Charge) * 0.98);
            shell.OpenBatch();
            Assert.False(shell.Batch.Running);
            Assert.False(shell.Batch.HasTable);
            Assert.Equal(Loc.T("Batch.Changed"), shell.Batch.RunNote);
            go.SetResult(TableOf(shell.Session!));
            await run;
            Assert.False(shell.Batch.HasTable);           // its late result never lands
        }

        // the units changed while the help was open: the finished table goes
        using (var shell = BatchShell(out var go))
        {
            var run = shell.Batch.Run();
            go.SetResult(TableOf(shell.Session!));
            await run;
            Assert.True(shell.Batch.HasTable);
            Assert.True(shell.OpenHelpFromSheet());
            shell.Escape();
            Assert.True(shell.Batch.IsParked);
            shell.Batch.Open(ReferenceEquals(shell.Units, UnitSet.Imperial) ? UnitSet.Metric : UnitSet.Imperial);
            Assert.False(shell.Batch.HasTable);
            Assert.Equal(Loc.T("Batch.UnitsChanged"), shell.Batch.RunNote);
        }

        // Esc (the sheet's own close) still stops the run and lets the table go
        using (var shell = BatchShell(out var go))
        {
            var run = shell.Batch.Run();
            shell.Escape();
            Assert.False(shell.Batch.IsOpen);
            Assert.False(shell.Batch.IsParked);
            Assert.False(shell.Batch.Running);
            go.SetResult(TableOf(shell.Session!));
            await run;
            Assert.Null(shell.Batch.Table);
        }

        // a sheet with nothing run closes for the help as before (nothing to keep)
        using (var shell = BatchShell(out _))
        {
            Assert.True(shell.OpenHelpFromSheet());
            Assert.False(shell.Batch.IsOpen);
            Assert.False(shell.Batch.IsParked);
        }
    }

    // ── N4, N5: words ──────────────────────────────────────────────────────────────────────────────────────────────

    static string T(string lang, string key) => Loc.Texts(lang)[key];

    [Fact]
    public void The_translation_slips_the_review_named_are_gone()
    {
        // ja: the button is 「入力欄に戻す」 since the words audit, and the Keep notes name it so
        string fill = T("ja", "Cases.Fill");
        foreach (var k in new[] { "Cases.KeptAlready", "Cases.KeptNext" }) Assert.Contains("「" + fill + "」", T("ja", k));
        // the place of the tiles has the tab's name
        foreach (var lang in new[] { "fr", "it", "pt-br", "ro" })
            Assert.Contains(T(lang, "Shell.Canvas"), T(lang, "Yours.ShowTileDetail"), StringComparison.OrdinalIgnoreCase);
        // the spin is not the twist
        Assert.DoesNotContain("βήμα ράβδωσης, σε krpm", T("el", "Guide.results.Body"));
        Assert.DoesNotContain("paso de estría, en krpm", T("es-419", "Guide.results.Body"));
        // pl: BT is the barrel time, as on the Results page
        Assert.Contains("czas w lufie BT", T("pl", "Guide.cli.Body"));
        Assert.DoesNotContain("czas przebiegu pocisku BT", T("pl", "Guide.cli.Body"));
        Assert.Contains("så den börjar tom", T("sv", "Store.TooBigEmpty"));
        Assert.Contains("pa počinje prazna", T("hr", "Store.TooBigEmpty"));
        Assert.Contains("proto začíná prázdný", T("cs", "Store.TooBigEmpty"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(T("fi", "Gloss.ejectormark.Text"), "vasten"));
        Assert.DoesNotContain("rundkjøring", T("nb", "Guide.cases.Body"));
        Assert.Contains(T("nb", "Cases.Kind.runout").ToLowerInvariant(), T("nb", "Guide.cases.Body"));
    }

    /// <summary>N5: hu put its suffix on the share of the limit, so with no limit ("–") a screen reader heard "–-a".</summary>
    [Fact]
    public void The_hungarian_ladder_step_reads_without_a_limit_too()
    {
        string step = T("hu", "Ladder.StepSpoken");
        Assert.DoesNotContain("{4}-", step);
        Assert.Contains("a határ", step);                  // still a share of the limit
        string spoken = string.Format(step, "800", "m/s", "3000", "bar", "–", "95 %");
        Assert.DoesNotContain("–-", spoken);
    }

    // ── N3: --out never over the database found or Ogive's saved data ─────────────────────────────────────────────

    [Fact]
    public void The_command_line_never_writes_over_the_database_it_finds_or_Ogives_saved_data()
    {
        Loc.Use("en");
        string dir = TestHome.NewFolder("r400-cli");
        var store = new SideStore(TestHome.NewFolder("r400-cli-store"));
        string load = CopyOfLoad(dir);
        // a GMP folder the user chose, with its plain database files (made up: only the file names matter)
        string gmp = TestHome.NewFolder("r400-gmp");
        File.WriteAllText(Path.Combine(gmp, "GRTMultiPlatform"), "");
        string plain = ReloadingDb.PlainFolder(Path.Combine(gmp, UserDb.PortableFolderName));
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "propellant.xml"), "<made-up/>");
        var prefs = new Prefs { Imperial = false, ChosenDatabase = gmp };
        foreach (var outArg in new[]
                 {
                     Path.Combine(plain, "propellant.xml"),         // the plain database files found without --db
                     Path.Combine(plain, "results.csv"),            // nor anything new among them
                     Path.Combine(gmp, Database.FileName),          // the database file in the folder chosen
                     Path.Combine(dir, Database.FileName),          // a database by its name, anywhere
                     store.PathOf(Rifles.Name),                     // the other side files, their copies and prefs
                     SideStore.BakOf(store.PathOf(ManualLoads.Name)),
                     Path.Combine(store.Folder, "prefs.json"),
                 })
        {
            var error = new StringWriter();
            int code = BatchCli.Run(["--run", load, "--out", outArg], error, new StringWriter(), new Settings(), store, prefs, Ct);
            Assert.True(code == BatchCli.Exit.Usage, outArg + ": " + error);
            Assert.Contains(Loc.F("Batch.Cli.OutNotCsv", outArg), error.ToString());
        }
        Assert.Equal("<made-up/>", File.ReadAllText(Path.Combine(plain, "propellant.xml")));
        Assert.False(File.Exists(Path.Combine(plain, "results.csv")));
        Assert.False(File.Exists(store.PathOf(Rifles.Name)));
        // a CSV in Ogive's data folder, or anywhere else new, is still fine
        foreach (var outArg in new[] { Path.Combine(store.Folder, "results.csv"), Path.Combine(dir, "results.csv") })
        {
            var error = new StringWriter();
            int code = BatchCli.Run(["--run", load, "--out", outArg], error, new StringWriter(), new Settings(), store, prefs, Ct);
            Assert.True(code == BatchCli.Exit.AllRan, outArg + ": " + error);
        }
    }
}
