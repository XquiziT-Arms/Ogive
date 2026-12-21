using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Assist;
using Ogive.Features.Batch;
using Xunit;

namespace Ogive.Tests;

/// <summary>A second Keep never writes over an earlier set's cases (W1); a recipe is never cut short
/// (W2); the recipes file never grows past what reads back, and a file past the limit is said as too big, kept once and
/// never lost (W3, W7); the batch table and Export wait for a new run after the boxes change (W4); Delete recipe asks
/// (W5); the command line never writes over an input (W6); weights for sorting only are not marked wrong (WN5).</summary>
[Collection("Language")]
public sealed class Round30DataTests
{
    const string Load = "000 6.5 CM 144 H4350.grtload";
    const double Grain = 6.479891e-5;
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static string Mb => Format.Number(SideStore.MaxBytes >> 20, 0);

    // ── W1, WN5: the Pcd assistant's lot ──────────────────────────────────────────────────────────────────────────

    static BrassFile Brass()
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        f.Lots.Add(new BrassLot { Id = "lot0", Name = "Lapua 2026", Cartridge = "6.5 Creedmoor" });
        return f;
    }

    static PcdViewModel Pcd(SideBook<CasesFile> book) => new()
    {
        BrassData = Brass,
        CasesBook = () => book,
        Today = () => new DateOnly(2026, 12, 7),
    };

    static void Type(PcdCaseViewModel row, string empty, string powder, string water) =>
        (row.EmptyText, row.PowderFilledText, row.WaterFilledText) = (empty, powder, water);

    [Fact]
    public void A_second_keep_makes_a_set_of_its_own_and_never_writes_over_the_first_sets_cases()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Load));
        var book = BrassCases.Open(new SideStore(TestHome.NewFolder("r30-keep")));
        var vm = Pcd(book);
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        Type(vm.Cases[0], "180", "", "");
        Type(vm.Cases[1], "181", "", "");
        Assert.True(vm.KeepInLot());
        Assert.Equal("3", vm.Cases[0].NumberText);                      // the rows number on from the lot
        Assert.Contains(Loc.F("Cases.KeptNext", "3"), vm.LotNote);
        // the same boxes kept again: refused, not a copy
        Assert.False(vm.KeepInLot());
        Assert.Equal(Loc.T("Cases.KeptAlready"), vm.LotNote);
        Assert.Single(BrassCases.Of(book.Data, "lot0")!.Sets);

        // new weights typed over the boxes: a set of their own, cases 3 and 4; the first set keeps 1 and 2 as they were
        Type(vm.Cases[0], "179", "", "");
        Type(vm.Cases[1], "178", "", "");
        Assert.True(vm.KeepInLot());
        var sets = BrassCases.Of(book.Data, "lot0")!.Sets;
        Assert.Equal(2, sets.Count);
        var first = Assert.Single(sets, s => s.Cases.Any(c => c.Number == 1));
        Assert.Equal([1, 2], first.Cases.Select(c => c.Number));
        Assert.Equal(180 * Grain, first.Cases[0].EmptyKg!.Value, 12);
        Assert.Equal(181 * Grain, first.Cases[1].EmptyKg!.Value, 12);
        var second = Assert.Single(sets, s => s != first);
        Assert.Equal([3, 4], second.Cases.Select(c => c.Number));
        Assert.Equal(179 * Grain, second.Cases[0].EmptyKg!.Value, 12);
        Assert.Equal("5", vm.Cases[0].NumberText);

        // correcting a set still goes through Fill: the filled set is replaced, no third set
        vm.FillSet = vm.Sets.Single(s => s.Id == first.Id);
        vm.FillFromLot();
        vm.Cases[1].EmptyText = "181.5";
        Assert.True(vm.KeepInLot());
        sets = BrassCases.Of(book.Data, "lot0")!.Sets;
        Assert.Equal(2, sets.Count);
        Assert.Equal(181.5 * Grain, sets.Single(s => s.Id == first.Id).Cases[1].EmptyKg!.Value, 9);
        Assert.Equal(179 * Grain, sets.Single(s => s.Id == second.Id).Cases[0].EmptyKg!.Value, 12);
    }

    [Fact]
    public void Empty_weights_only_are_for_sorting_with_a_lot_and_not_marked_wrong_while_the_sums_stay_GMPs()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Load));
        var book = BrassCases.Open(new SideStore(TestHome.NewFolder("r30-empty-only")));
        var vm = Pcd(book);
        vm.Open(session, UnitSet.Imperial);
        // no lot: GMP's marks, a row with only its empty weight is incomplete
        Type(vm.Cases[0], "180", "", "");
        Type(vm.Cases[1], "181", "", "");
        Assert.False(vm.EmptyOnly);
        Assert.True(vm.Cases[0].IsBad);
        Assert.True(vm.Cases[0].PowderBad);
        Assert.Equal(Loc.T("Assist.PcdIncomplete"), vm.Problem);

        // with a lot: weights for sorting; nothing is marked wrong, the note says what each use needs, no sums
        vm.Lot = vm.Lots[0];
        Assert.True(vm.EmptyOnly);
        Assert.False(vm.AnyBad);
        Assert.All(vm.Cases.Take(2), c => Assert.False(c.IsBad || c.PowderBad || c.WaterBad || c.EmptyBad));
        Assert.Equal("", vm.Problem);
        Assert.Equal(Loc.T("Assist.PcdEmptyOnly"), vm.Note);
        Assert.Null(vm.Result);
        Assert.Null(vm.CaseVolume);
        Assert.False(vm.CanApply);
        // an empty weight that does not read is still wrong
        vm.Cases[1].EmptyText = "abc";
        Assert.True(vm.Cases[1].IsBad);
        Assert.True(vm.Cases[1].EmptyBad);
        vm.Cases[1].EmptyText = "181";

        // one complete case typed too: it is for bulk density, so GMP's marks hold again and the sum is GMP's
        Type(vm.Cases[2], "182", "227", "234");
        Assert.False(vm.EmptyOnly);
        Assert.True(vm.Cases[0].IsBad);
        Assert.True(vm.Cases[0].PowderBad);
        Assert.Equal(Loc.T("Assist.PcdIncomplete"), vm.Problem);
        Type(vm.Cases[0], "", "", "");
        Type(vm.Cases[1], "", "", "");
        var gmp = BulkDensity.Of([new(182 * Grain, 227 * Grain, 234 * Grain)], false)!.Value;
        Assert.Equal(gmp.Pcd!.Value, vm.Result!.Value, 12);
        Assert.NotEqual(Loc.T("Assist.PcdEmptyOnly"), vm.Note);
    }

    // ── W2–W5: the batch sheet ────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly BatchViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public readonly LoadSession Load;
        public Sheet(SideStore? store = null)
        {
            Store = store ?? new SideStore(TestHome.NewFolder("r30-sheet"));
            string dir = TestHome.NewFolder("r30-load");
            string path = Path.Combine(dir, "load.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            Load = LoadSession.Open(path);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(UnitSet.Metric);
        }
        public void Dispose() => Load.Dispose();
    }

    [Fact]
    public void A_recipe_too_long_to_keep_is_refused_and_never_cut_short()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.RecipeName = "Long";
        vm.VariationsText = "name,charge [gr]\n" + new string('1', BatchRecipes.MaxVariations);
        vm.SaveRecipe();
        Assert.Equal(Loc.F("Batch.RecipeVariationsTooLong", Format.Number(vm.VariationsText.Length, 0), Format.Number(BatchRecipes.MaxVariations, 0)), vm.RunNote);
        Assert.Empty(vm.RecipeNames);
        Assert.False(File.Exists(sheet.Store.PathOf(BatchRecipes.Name)));

        vm.VariationsText = "charge [gr]\n40\n";
        vm.FormulasText = "x = " + string.Join(" + ", Enumerable.Repeat("velocity", BatchRecipes.MaxFormulas / 10));
        Assert.True(vm.FormulasText.Length > BatchRecipes.MaxFormulas);
        vm.SaveRecipe();
        Assert.Equal(Loc.F("Batch.RecipeFormulasTooLong", Format.Number(vm.FormulasText.Length, 0), Format.Number(BatchRecipes.MaxFormulas, 0)), vm.RunNote);
        Assert.Empty(vm.RecipeNames);
        Assert.False(File.Exists(sheet.Store.PathOf(BatchRecipes.Name)));

        // at the limit it is kept whole
        vm.FormulasText = "per_grain = velocity / charge";
        vm.VariationsText = ("charge [gr]\n" + string.Concat(Enumerable.Repeat("40.5\n", BatchRecipes.MaxVariations)))[..BatchRecipes.MaxVariations];
        vm.SaveRecipe();
        Assert.Equal(["Long"], vm.RecipeNames);
        Assert.Equal(vm.VariationsText, sheet.Store.Read(BatchRecipes.Kind).Data.Recipes.Single().Variations);
    }

    static string BigVariations(int i) =>
        ("name,charge [gr]\n" + string.Concat(Enumerable.Range(0, 80_000).Select(k => $"r{i}_{k},40.{k % 1000:000}\n")))[..960_000];

    [Fact]
    public void Twenty_big_recipes_never_make_a_file_past_the_read_limit_nor_lose_or_set_aside_anything()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        var accepted = new List<string>();
        for (int i = 1; i <= 20; i++)
        {
            vm.RecipeName = $"Big {i:00}";
            vm.VariationsText = BigVariations(i);
            vm.RunNote = "";
            vm.SaveRecipe();
            if (vm.RunNote == Loc.F("Batch.RecipesFull", Mb)) continue;
            Assert.Equal(vm.RecipeName, vm.RecipePick);
            accepted.Add(vm.RecipeName);
        }
        Assert.InRange(accepted.Count, 10, 19);                         // some fit, the rest are refused and said
        Assert.Empty(sheet.Problems);
        Assert.Equal(accepted, vm.RecipeNames);
        string file = sheet.Store.PathOf(BatchRecipes.Name);
        Assert.InRange(new FileInfo(file).Length, 1, SideStore.MaxBytes);
        Assert.Empty(Directory.GetFiles(sheet.Store.Folder, "*.damaged-*"));
        Assert.Empty(Directory.GetFiles(sheet.Store.Folder, "*.too-big-*"));
        // it reads back whole: no false "damaged", every accepted recipe there
        var read = sheet.Store.Read(BatchRecipes.Kind);
        Assert.Equal(SideProblem.None, read.Problem);
        Assert.Equal(accepted, read.Data.Recipes.Select(r => r.Name));
        Assert.Equal(BigVariations(1), read.Data.Recipes[0].Variations);
        using var again = new Sheet(sheet.Store);
        Assert.False(again.Vm.HasFileNote);
        Assert.Equal(accepted, again.Vm.RecipeNames);
    }

    [Fact]
    public void A_recipes_file_already_past_the_limit_is_said_too_big_kept_once_and_never_written_over()
    {
        var store = new SideStore(TestHome.NewFolder("r30-recipes-big"));
        var big = new BatchRecipesFile { Schema = BatchRecipes.Schema };
        for (int i = 1; i <= 20; i++) big.Recipes.Add(new BatchRecipe { Name = $"Big {i:00}", Variations = BigVariations(i) });
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(big, SideStore.Json);
        Assert.True(bytes.LongLength > SideStore.MaxBytes);
        string file = store.PathOf(BatchRecipes.Name);
        File.WriteAllBytes(file, bytes);

        using var sheet = new Sheet(store);
        string kept = Assert.Single(Directory.GetFiles(store.Folder, "*.too-big-*"));
        Assert.Equal(Loc.F("Store.TooBigEmpty", Loc.T("Store.Kind." + BatchRecipes.Name), Path.GetFileName(kept), Mb), sheet.Vm.FileNote);
        Assert.DoesNotContain(Loc.T("Common.Trouble.Damaged"), sheet.Vm.FileNote);
        Assert.Empty(Directory.GetFiles(store.Folder, "*.damaged-*"));
        // saving after it, twice, sets nothing more aside, and the large file is kept as it was
        var vm = sheet.Vm;
        vm.VariationsText = "charge [gr]\n40\n";
        vm.RecipeName = "Small";
        vm.SaveRecipe();
        vm.RecipeName = "Small 2";
        vm.SaveRecipe();
        Assert.Equal(["Small", "Small 2"], vm.RecipeNames);
        Assert.Single(Directory.GetFiles(store.Folder, "*.too-big-*"));
        Assert.Empty(Directory.GetFiles(store.Folder, "*.damaged-*"));
        Assert.Equal(bytes, File.ReadAllBytes(kept));
        using var again = new Sheet(store);
        Assert.False(again.Vm.HasFileNote);
        Assert.Single(Directory.GetFiles(store.Folder, "*.too-big-*"));
    }

    [Fact]
    public async Task The_table_and_export_are_marked_out_of_date_when_the_boxes_change_after_a_run()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.VariationsText = "name,seating [mm]\nshort,3\nlong,5\n";
        await vm.Run();
        Assert.True(vm.HasTable);
        Assert.False(vm.Stale);
        Assert.True(vm.CanExport);
        Assert.False(vm.HasStaleNote);

        vm.VariationsText = "name,seating [mm]\nshort,3\n";
        Assert.True(vm.Stale);
        Assert.True(vm.HasTable);                                       // still shown, said as from the last run
        Assert.True(vm.HasStaleNote);
        Assert.False(vm.CanExport);
        bool asked = false;
        vm.PickSave = (_, _, _) => { asked = true; return Task.FromResult<string?>(Path.Combine(TestHome.NewFolder("r30-export"), "out.csv")); };
        await vm.ExportCsv();
        Assert.False(asked);
        Assert.Equal(Loc.T("Batch.TableOld"), vm.RunNote);

        await vm.Run();
        Assert.False(vm.Stale);
        Assert.True(vm.CanExport);
        Assert.Single(vm.Lines);
        vm.FormulasText = "per_mm = velocity / seating";
        Assert.True(vm.Stale);
        await vm.Run();
        Assert.False(vm.Stale);

        // a box changed while the run worked: its table is already out of date
        var go = new TaskCompletionSource<BatchTable>();
        Func<BatchTable>? work = null;
        vm.RunWork = w => { work = w; return go.Task; };
        var run = vm.Run();
        vm.VariationsText = "name,seating [mm]\nlong,5\n";
        go.SetResult(work!());
        await run;
        Assert.True(vm.HasTable);
        Assert.True(vm.Stale);
        Assert.False(vm.CanExport);
    }

    [Fact]
    public async Task Delete_recipe_asks_first_and_keeps_it_when_the_answer_is_no()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.VariationsText = "charge [gr]\n40\n";
        vm.RecipeName = "Ladder";
        vm.SaveRecipe();
        var asked = new List<string>();
        bool answer = false;
        vm.Ask = (title, text, yes, no) => { asked.Add(title); Assert.Equal(Loc.T("Batch.DeleteRecipeText"), text); Assert.Equal(Loc.T("Entries.Delete"), yes); return Task.FromResult(answer); };
        await vm.DeleteRecipe();
        Assert.Equal([Loc.F("Batch.DeleteRecipeAsk", "Ladder")], asked);
        Assert.Equal(["Ladder"], vm.RecipeNames);
        Assert.Single(sheet.Store.Read(BatchRecipes.Kind).Data.Recipes);
        // nothing to ask with: nothing deleted
        vm.Ask = null;
        await vm.DeleteRecipe();
        Assert.Equal(["Ladder"], vm.RecipeNames);
        answer = true;
        vm.Ask = (title, _, _, _) => { asked.Add(title); return Task.FromResult(answer); };
        await vm.DeleteRecipe();
        Assert.Empty(vm.RecipeNames);
        Assert.Empty(sheet.Store.Read(BatchRecipes.Kind).Data.Recipes);
        Assert.Equal("charge [gr]\n40\n", vm.VariationsText);            // what is typed stays
    }

    // ── W6, W7: the command line, the readers ─────────────────────────────────────────────────────────────────────

    static (int Code, string Error) Cli(SideStore store, params string[] args)
    {
        var error = new StringWriter();
        int code = BatchCli.Run(args, error, new StringWriter(), new Settings(), store, new Prefs { Imperial = false }, Ct);
        return (code, error.ToString());
    }

    [Fact]
    public void The_command_line_never_writes_its_results_over_an_input()
    {
        string dir = TestHome.NewFolder("r30-cli-out");
        var store = new SideStore(TestHome.NewFolder("r30-cli-store"));
        string load = Path.Combine(dir, "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), load);
        string vary = Path.Combine(dir, "vary.csv");
        File.WriteAllText(vary, "name,seating [mm]\nshort,3\n");
        byte[] varyBefore = File.ReadAllBytes(vary);
        string db = Path.Combine(dir, "powders.csv");
        File.WriteAllText(db, "not read");
        string recipes = store.PathOf(BatchRecipes.Name);
        foreach (var (outArg, extra) in new[]
                 {
                     (vary, Array.Empty<string>()),
                     (Path.Combine(dir, ".", "vary.csv"), []),
                     (db, ["--db", db]),
                     (recipes, []),
                     (SideStore.BakOf(recipes), []),
                 })
        {
            var run = Cli(store, ["--run", load, "--vary", vary, "--out", outArg, .. extra]);
            Assert.Equal(BatchCli.Exit.Usage, run.Code);
            Assert.Contains(Loc.F("Batch.Cli.OutNotCsv", outArg), run.Error);
        }
        Assert.Equal(varyBefore, File.ReadAllBytes(vary));
        Assert.Equal("not read", File.ReadAllText(db));
        Assert.False(File.Exists(recipes));
        // a new file is still fine
        var ok = Cli(store, "--run", load, "--vary", vary, "--out", Path.Combine(dir, "results.csv"));
        Assert.True(ok.Code == BatchCli.Exit.AllRan, ok.Error);
    }

    static string WellFormedCsv(string folder, long bytes)
    {
        string path = Path.Combine(folder, "big.csv");
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.Write("name,seating [mm]\n");
        long n = 18;
        for (int i = 0; n < bytes; i++)
        {
            string line = $"r{i},3\n";
            w.Write(line);
            n += line.Length;
        }
        w.Flush();
        Assert.True(new FileInfo(path).Length > BatchVariations.MaxChars * 4L);
        return path;
    }

    [Fact]
    public async Task A_well_formed_file_past_a_readers_limit_is_said_too_big_not_damaged()
    {
        Assert.Equal("TooBig", Trouble.Kind(new FileTooLargeException("x.csv", 1)));
        Assert.Equal("TooBig", Trouble.Kind(new SideFileTooBigException("x.json", SideStore.MaxBytes)));
        Assert.True(Trouble.IsFileProblem(new SideFileTooBigException("x.json", SideStore.MaxBytes)));
        string tooBig = Loc.T("Common.Trouble.TooBig");
        string dir = TestHome.NewFolder("r30-too-big");
        string csv = WellFormedCsv(dir, BatchVariations.MaxChars * 4L + 1);

        // the command line's --vary
        string load = Path.Combine(dir, "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), load);
        var run = Cli(new SideStore(TestHome.NewFolder("r30-too-big-store")), "--run", load, "--vary", csv, "--out", Path.Combine(dir, "out.csv"));
        Assert.Equal(BatchCli.Exit.Input, run.Code);
        Assert.Contains(Loc.F("Batch.Cli.CantRead", csv, tooBig), run.Error);

        // the sheet's Import CSV
        using var sheet = new Sheet();
        sheet.Vm.PickOpen = () => Task.FromResult<string?>(csv);
        await sheet.Vm.ImportCsv();
        Assert.Equal([Loc.F("Batch.CouldntRead", "big.csv", tooBig)], sheet.Problems);

        // a backup or a bundle holding a side file past the limit
        string backup = Path.Combine(dir, "backup.zip");
        using (var zip = ZipFile.Open(backup, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry(BrassLots.Name + ".json").Open()) s.Write(new byte[SideStore.MaxBytes + 1]);
            using (var s = zip.CreateEntry("manifest.json").Open()) s.Write("{}"u8);
        }
        Assert.Null(Backups.Check(backup, out var problem));
        Assert.Equal("YourData.Backup.TooBig", problem);
        File.Copy(backup, Path.Combine(dir, "bundle" + Bundles.Extension));
        Assert.Null(Bundles.Read(Path.Combine(dir, "bundle" + Bundles.Extension), TestHome.NewFolder("r30-scratch"), out problem));
        Assert.Equal("YourData.Bundle.TooLarge", problem);
    }

    // ── the words ─────────────────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] Keys =
    [
        "Common.Trouble.TooBig", "Store.TooBigFromBak", "Store.TooBigEmpty", "Store.TooBigReplaced", "YourData.Backup.TooBig",
        "Batch.RecipeVariationsTooLong", "Batch.RecipeFormulasTooLong", "Batch.RecipesFull", "Batch.TableOld",
        "Batch.DeleteRecipeAsk", "Batch.DeleteRecipeText", "Assist.PcdEmptyOnly", "Assist.PcdSortHint", "Cases.KeptAlready", "Cases.KeptNext",
    ];

    [Fact]
    public void The_new_words_are_in_every_language_as_one_block_with_the_same_holes()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal)\b", RegexOptions.IgnoreCase);
        var holes = new Regex(@"\{\d+\}");
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var t = Lang(file);
            // one unbroken block in the same order (it was the last block until the late rounds' words came after it)
            var all = t.Keys.ToList();
            int at = all.IndexOf(Keys[0]);
            Assert.True(at >= 0, Path.GetFileName(file));
            Assert.Equal(Keys, all.Skip(at).Take(Keys.Length));
            foreach (var k in Keys)
            {
                string v = t[k];
                Assert.True(v.Trim().Length > 0, $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                Assert.Equal(holes.Matches(en[k]).Select(m => m.Value).Order(), holes.Matches(v).Select(m => m.Value).Order());
                if (file.EndsWith("en.json", StringComparison.Ordinal)) Assert.False(banned.IsMatch(v), $"{k}: {v}");
            }
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path)
    {
        // in file order (a Dictionary keeps insertion order while nothing is removed)
        var d = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var p in doc.RootElement.EnumerateObject()) d[p.Name] = p.Value.GetString()!;
        return d;
    }
}
