using System.Globalization;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Assist;
using Ogive.Features.Cases;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Pcd assistant keeps its weights per brass lot without its sums changing (they stay
/// GMP's); brass-cases.json tidies what it reads; the cases sort into bins worked out from the data; the Cases sheet's
/// weights, sorting, labels and logs, each change one undo step; the shell opens it; the words in every language.</summary>
[Collection("Language")]
public sealed class Round27CasesTests
{
    const string Load = "000 6.5 CM 144 H4350.grtload";
    const double Grain = 6.479891e-5;
    static readonly DateOnly Day = new(2026, 12, 6);

    static BrassFile Brass(params string[] names)
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        for (int i = 0; i < names.Length; i++) f.Lots.Add(new BrassLot { Id = "lot" + i, Name = names[i], Cartridge = "6.5 Creedmoor" });
        return f;
    }

    static PcdViewModel Pcd(BrassFile brass, SideBook<CasesFile> book, List<string>? said = null) => new()
    {
        BrassData = () => brass,
        CasesBook = () => book,
        Today = () => Day,
        Say = t => said?.Add(t),
    };

    static void Type(PcdCaseViewModel row, string empty, string powder, string water) =>
        (row.EmptyText, row.PowderFilledText, row.WaterFilledText) = (empty, powder, water);

    // ── the Pcd assistant: keep and fill, the sums untouched ────────────────────────────────────────────────

    [Fact]
    public void Keeping_and_filling_never_change_the_assistants_sums_which_stay_GMPs()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Load));
        var store = new SideStore(TestHome.NewFolder("pcd-keep"));
        var book = BrassCases.Open(store);
        var brass = Brass("Lapua 2026");
        var said = new List<string>();
        var vm = Pcd(brass, book, said);
        vm.Open(session, UnitSet.Imperial);
        Assert.True(vm.HasLots);
        Assert.Null(vm.Lot);                                      // the load uses no lot: none chosen
        Assert.False(vm.CanKeep);
        vm.Lot = vm.Lots[0];
        Assert.Equal("1", vm.Cases[0].NumberText);
        Type(vm.Cases[0], "180", "225", "232");
        Type(vm.Cases[1], "181.5", "226.5", "231.5");
        double pcd = vm.Result!.Value, cv = vm.CaseVolume!.Value;
        // GMP's sums: the mean of each case's powder over water, by BulkDensity (the Pcd calculation is not Ogive's)
        var gmp = BulkDensity.Of([new(180 * Grain, 225 * Grain, 232 * Grain), new(181.5 * Grain, 226.5 * Grain, 231.5 * Grain)], false)!.Value;
        Assert.Equal(gmp.Pcd!.Value, pcd, 12);
        Assert.Equal(45.0 / 51 * 998, pcd, 9);
        Assert.Equal(51 * Grain * BulkDensity.WaterVolumePerKg, cv, 15);

        Assert.True(vm.KeepInLot());
        Assert.Equal(pcd, vm.Result!.Value);                       // keeping changed nothing on the sheet
        Assert.Equal(cv, vm.CaseVolume!.Value);
        var set = Assert.Single(BrassCases.Of(book.Data, "lot0")!.Sets);
        Assert.Equal("2026-12-06", set.Date);
        Assert.Equal([1, 2], set.Cases.Select(c => c.Number));
        Assert.Equal(180 * Grain, set.Cases[0].EmptyKg!.Value, 12);
        Assert.Contains(said, s => s.Contains("Lapua 2026"));

        // the boxes cleared and filled back from the lot: the same sums to the last digit
        foreach (var row in vm.Cases) Type(row, "", "", "");
        Assert.Null(vm.Result);
        Assert.True(vm.CanFill);
        vm.FillFromLot();
        Assert.Equal(pcd, vm.Result!.Value, 12);
        Assert.Equal(cv, vm.CaseVolume!.Value, 15);
        Assert.Equal("3", vm.Cases[2].NumberText);                 // the next free number

        // keeping after a fill replaces the set rather than adding a copy
        vm.Cases[1].EmptyText = "181.4";
        Assert.True(vm.KeepInLot());
        Assert.Single(BrassCases.Of(book.Data, "lot0")!.Sets);
        Assert.Equal(181.4 * Grain, BrassCases.Latest(BrassCases.Of(book.Data, "lot0"))[1].EmptyKg!.Value, 9);

        // a new opening numbers on from the lot
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        Assert.Equal("3", vm.Cases[0].NumberText);
        Assert.Equal("12", vm.Cases[9].NumberText);
    }

    [Fact]
    public void A_box_that_is_not_a_weight_is_never_kept_and_a_read_only_file_offers_no_keep()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Load));
        var store = new SideStore(TestHome.NewFolder("pcd-bad"));
        var book = BrassCases.Open(store);
        var vm = Pcd(Brass("A"), book);
        vm.Open(session, UnitSet.Metric);
        vm.Lot = vm.Lots[0];
        Assert.False(vm.KeepInLot());
        Assert.Equal(Loc.T("Cases.KeepNothing"), vm.LotNote);
        Type(vm.Cases[0], "11.66", "abc", "15.03");
        Assert.False(vm.KeepInLot());
        Assert.Equal(Loc.F("Cases.KeepBadBox", "1"), vm.LotNote);
        Assert.Empty(book.Data.Lots);
        Assert.False(File.Exists(store.PathOf(BrassCases.Name)));

        // no lots: the row says where to make one
        var none = Pcd(new BrassFile(), book);
        none.Open(session, UnitSet.Metric);
        Assert.True(none.NoLots);
        Assert.False(none.CanKeep);

        // a cases file that cannot be read: nothing is kept
        string folder = TestHome.NewFolder("pcd-ro");
        var roStore = new SideStore(folder);
        Directory.CreateDirectory(roStore.PathOf(BrassCases.Name));   // a folder where the file should be
        var ro = BrassCases.Open(roStore);
        if (ro.ReadOnly)
        {
            var vm2 = Pcd(Brass("A"), ro);
            vm2.Open(session, UnitSet.Metric);
            vm2.Lot = vm2.Lots[0];
            Assert.True(vm2.CasesReadOnly);
            Assert.False(vm2.CanKeep);
        }
    }

    [Fact]
    public void The_assistant_chooses_the_open_loads_lot()
    {
        string dir = TestHome.NewFolder("pcd-uses");
        string path = Path.Combine(dir, "load.grtload");
        File.Copy(GmpLoads.Path_(Load), path);
        using var session = LoadSession.Open(path);
        var brass = Brass("A", "B");
        brass.Uses.Add(new BrassUse { Lot = "lot1", Load = LoadLinks.For(session)! });
        var vm = Pcd(brass, BrassCases.Open(new SideStore(TestHome.NewFolder("pcd-uses-store"))));
        vm.Open(session, UnitSet.Metric);
        Assert.Equal("lot1", vm.Lot?.Id);
    }

    // ── the store ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Tidy_keeps_only_cases_and_entries_that_read()
    {
        var f = new CasesFile
        {
            Lots =
            [
                new LotCases
                {
                    Lot = "a",
                    Sets =
                    [
                        new WeighSet { Id = "s", Date = "2026-12-01", Cases =
                        [
                            new CaseWeight { Number = 1, EmptyKg = 0.0116, WaterKg = double.NaN },
                            new CaseWeight { Number = 1, EmptyKg = 0.0117 },               // a second case 1
                            new CaseWeight { Number = 0, EmptyKg = 0.0116 },               // no number
                            new CaseWeight { Number = 3, EmptyKg = -1, PowderKg = 5 },      // no weight that reads
                            new CaseWeight { Number = 4, PowderKg = 0.0145 },
                        ] },
                        new WeighSet { Id = "s", Date = "2026-12-02", Cases = [new CaseWeight { Number = 9, EmptyKg = 0.012 }] },
                        new WeighSet { Id = "e", Cases = [] },
                    ],
                    Logs =
                    [
                        new CaseMeasure { Id = "m", Kind = CaseMeasure.Runout, ValueM = 0.00005, Case = 0 },
                        new CaseMeasure { Id = "m", Kind = CaseMeasure.NeckWall, ValueM = 0.0004 },
                        new CaseMeasure { Id = "n", ValueM = double.PositiveInfinity },
                        new CaseMeasure { Id = "o", ValueM = 2 },
                        new CaseMeasure { Id = "p", Kind = "later-kind", ValueM = 0.001 },
                    ],
                },
                new LotCases { Lot = "", Sets = [new WeighSet { Cases = [new CaseWeight { Number = 1, EmptyKg = 0.01 }] }] },
                new LotCases { Lot = "empty" },
                null!,
            ],
        };
        BrassCases.Tidy(f);
        var lot = Assert.Single(f.Lots);
        Assert.Equal(2, lot.Sets.Count);
        Assert.Equal([1, 4], lot.Sets[0].Cases.Select(c => c.Number));
        Assert.Equal(0.0116, lot.Sets[0].Cases[0].EmptyKg);
        Assert.Null(lot.Sets[0].Cases[0].WaterKg);
        Assert.NotEqual(lot.Sets[0].Id, lot.Sets[1].Id);            // ids unique in the lot
        Assert.Equal(3, lot.Logs.Count);
        Assert.Null(lot.Logs[0].Case);
        Assert.Equal(3, lot.Logs.Select(m => m.Id).Distinct().Count());
        Assert.Equal("later-kind", lot.Logs[2].Kind);
        Assert.Equal([1, 4, 9], BrassCases.Latest(lot).Select(c => c.Number));
        Assert.Equal(10, BrassCases.NextNumber(lot));
    }

    [Fact]
    public void A_case_weighed_again_shows_its_newest_weights_and_deleting_it_empties_its_sets()
    {
        var f = new CasesFile();
        BrassCases.Keep(f, "a", new WeighSet { Id = "1", Cases = [new() { Number = 1, EmptyKg = 0.011 }, new() { Number = 2, EmptyKg = 0.012 }] });
        BrassCases.Keep(f, "a", new WeighSet { Id = "2", Cases = [new() { Number = 2, EmptyKg = 0.0125 }] });
        Assert.Equal(0.0125, BrassCases.Latest(BrassCases.Of(f, "a"))[1].EmptyKg);
        BrassCases.DeleteCase(f, "a", 2);
        Assert.Single(BrassCases.Of(f, "a")!.Sets);
        Assert.Equal([1], BrassCases.Latest(BrassCases.Of(f, "a")).Select(c => c.Number));
        Assert.Equal(1, BrassCases.NextNumber(null));
    }

    // ── sorting ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Bins_are_worked_out_from_the_data_round_and_between_two_and_eight()
    {
        double[] grains = [180.12, 180.31, 180.35, 180.42, 180.47, 180.51, 180.55, 180.58, 180.66, 180.71, 180.74, 180.93, 181.05, 181.32];
        var shown = grains.Select((g, i) => new SortedCase(i + 1, g)).ToList();
        double w = CaseSort.SuggestWidth(grains)!.Value;
        // Freedman–Diaconis: 2·IQR/∛14 ≈ 0.27 gr; four bins over the 1.2 gr range give a round 0.5
        var sorted = grains.OrderBy(x => x).ToArray();
        double fd = 2 * (CaseSort.Quantile(sorted, 0.75) - CaseSort.Quantile(sorted, 0.25)) / Math.Cbrt(14);
        Assert.InRange(fd, 0.2, 0.35);
        Assert.Contains(w, new[] { 0.1, 0.2, 0.25, 0.5 });
        var bins = CaseSort.Bins(shown, w);
        Assert.InRange(bins.Count, CaseSort.FewestBins, CaseSort.MostBins);
        Assert.Equal(14, bins.Sum(b => b.Cases.Count));
        Assert.Equal("A", bins[0].Letter);
        Assert.Equal(CaseSort.Letter(bins.Count - 1), bins[^1].Letter);
        foreach (var b in bins)
            foreach (int n in b.Cases)
                Assert.InRange(grains[n - 1], b.Low - 1e-9, b.High + 1e-9);
        Assert.Equal(14, CaseSort.Histogram(shown, w).Counts.Sum());

        // all the same: one bin; one case: one bin; none: no width
        var same = CaseSort.SuggestWidth([180.5, 180.5, 180.5])!.Value;
        Assert.True(same > 0);
        Assert.Single(CaseSort.Bins([new(1, 180.5), new(2, 180.5), new(3, 180.5)], same));
        Assert.Single(CaseSort.Bins([new(7, 180.5)], CaseSort.SuggestWidth([180.5])!.Value));
        Assert.Null(CaseSort.SuggestWidth([]));
        // a wide lot never gives more than eight bins
        var wide = Enumerable.Range(0, 200).Select(i => 170 + i * 0.1 + (i % 7) * 0.013).ToList();
        Assert.InRange(CaseSort.Bins(wide.Select((v, i) => new SortedCase(i + 1, v)).ToList(), CaseSort.SuggestWidth(wide)!.Value).Count, 2, CaseSort.MostBins);
    }

    [Fact]
    public void Capacity_is_the_assistants_water_volume_and_the_helpers_read_right()
    {
        var lot = new LotCases { Lot = "a", Sets = [new() { Cases = [new() { Number = 1, EmptyKg = 180 * Grain, WaterKg = 232 * Grain }, new() { Number = 2, EmptyKg = 181 * Grain }] }] };
        var cap = Assert.Single(CaseSort.Values(lot, CaseSortBy.Capacity));
        Assert.Equal(BulkDensity.CaseVolume(BulkDensity.Net(180 * Grain, 232 * Grain)!.Value), cap.Value, 1e-18);
        Assert.Equal(52, UnitCatalog.GrainH2O.FromBase(cap.Value), 9);
        Assert.Equal(2, CaseSort.Values(lot, CaseSortBy.Weight).Count);

        Assert.Equal("1–4, 7, 9–10", CaseSort.Ranges([4, 2, 3, 1, 7, 10, 9, 9], CultureInfo.InvariantCulture));
        Assert.Equal("Z", CaseSort.Letter(25));
        Assert.Equal("AA", CaseSort.Letter(26));
        var s = CaseSort.Stats([1, 2, 3, 4])!.Value;
        Assert.Equal(2.5, s.Mean, 12);
        Assert.Equal(Math.Sqrt(5.0 / 3), s.Sd!.Value, 12);
        Assert.Equal(3, s.Spread, 12);
        Assert.Null(CaseSort.Stats([5])!.Value.Sd);
        Assert.Null(CaseSort.Stats([]));
        Assert.Equal(2, CasesViewModel.Decimals(0.25));
        Assert.Equal(0, CasesViewModel.Decimals(2));
        Assert.Equal(1, CasesViewModel.Decimals(0.5));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly CasesViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("cases-sheet"));
        public readonly List<string> Said = [], Problems = [], Copied = [];
        public BrassFile Brass = Round27CasesTests.Brass("Lapua 2026", "Peterson");
        public Sheet(UnitSet units)
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.BrassData = () => Brass;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Copy = t => { Copied.Add(t); return Task.CompletedTask; };
            var book = Vm.Book();
            book.Change(f =>
            {
                double[] empty = [180.12, 180.31, 180.35, 180.42, 180.47, 180.51, 180.55, 180.58, 180.66, 180.71];
                BrassCases.Keep(f, "lot0", new WeighSet
                {
                    Id = "s1", Date = "2026-12-01",
                    Cases = empty.Select((g, i) => new CaseWeight { Number = i + 1, EmptyKg = g * Grain, WaterKg = (g + 52 + i * 0.1) * Grain }).ToList(),
                });
            });
            Vm.Open(units);
        }
    }

    [Fact]
    public void The_sheet_shows_a_lots_weights_bins_and_labels()
    {
        Loc.Use("en");
        var sheet = new Sheet(UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.IsOpen);
        Assert.Equal(2, vm.Lots.Count);
        Assert.Equal("lot0", vm.SelectedId);
        Assert.Contains("10", vm.Lots[0].Detail);
        Assert.Equal(10, vm.Cases.Count);
        Assert.Equal("180.120", vm.Cases[0].Empty);
        Assert.Single(vm.Sets);
        Assert.Equal("gr", vm.MassUnit);

        vm.ChoosePart(vm.Parts.First(p => p.Key == CasesViewModel.Sorting));
        Assert.True(vm.ShowsSorting && !vm.ShowsWeights);
        Assert.True(vm.HasSorted);
        Assert.InRange(vm.Bins.Count, 2, 8);
        Assert.Equal(vm.Bins.Count, vm.LabelsText.Split(Environment.NewLine).Length);
        Assert.StartsWith("Lapua 2026 · bin A · ", vm.LabelsText);
        Assert.All(vm.Cases, c => Assert.Matches("^[A-H]$", c.Bin));
        Assert.Equal("gr", vm.SortUnit);
        Assert.Equal(10, vm.Chart.Bins.Counts.Sum());
        Assert.Contains(vm.Chart.Marks, m => m.Kind == Ogive.Controls.HistMarkKind.Mean);

        // a width typed: two bins of a whole grain; one that does not read is marked and the data's is used
        vm.WidthText = "1";
        Assert.Single(vm.Bins);
        Assert.Equal("180–181 gr", vm.Bins[0].Range);
        vm.WidthText = "abc";
        Assert.True(vm.WidthBad);
        Assert.InRange(vm.Bins.Count, 2, 8);
        vm.UseSuggested();
        Assert.Equal("", vm.WidthText);

        // by capacity, in grains of water
        vm.ChooseSort(vm.SortChoices.First(c => c.Key == CasesViewModel.ByCapacity));
        Assert.Equal(vm.VolumeUnit, vm.SortUnit);
        Assert.True(vm.HasSorted);

        vm.CopyLabelsCommand.Execute(null);
        Assert.Equal(vm.LabelsText, Assert.Single(sheet.Copied));

        // a lot with nothing kept
        vm.SelectLot("lot1");
        Assert.True(vm.NoCases);
        Assert.False(vm.HasSorted);
    }

    [Fact]
    public void Logs_take_several_values_at_once_and_every_change_is_one_undo_step()
    {
        Loc.Use("en");
        var sheet = new Sheet(UnitSet.Metric);
        var vm = sheet.Vm;
        vm.ChoosePart(vm.Parts.First(p => p.Key == CasesViewModel.Logs));
        Assert.Equal("mm", vm.LengthUnit);
        vm.NewCase = "3";
        vm.NewValues = "0.03 0.05; 0.04";
        vm.NewNote = "after sizing";
        vm.AddMeasure();
        Assert.Equal(3, vm.Measures.Count);
        Assert.All(vm.Measures, m => Assert.Equal("Case 3", m.CaseText));
        Assert.Equal("0.050 mm", vm.Measures.Select(m => m.Value).Max());
        Assert.Contains("mean 0.040", vm.StatsText);
        Assert.Equal("", vm.NewValues);
        var data = BrassCases.Of(vm.Data!, "lot0")!;
        Assert.Equal(0.00005, data.Logs[1].ValueM, 12);
        Assert.Equal("2026-12-06", data.Logs[0].Date);

        // a comma is not a separator, a negative or unreadable value adds nothing
        vm.NewValues = "0,03 x";
        Assert.True(vm.NewValuesBad);
        vm.AddMeasure();
        Assert.Equal(3, vm.Measures.Count);
        vm.NewCase = "0";
        Assert.True(vm.NewCaseBad);
        vm.NewCase = "";

        // another kind keeps its own log
        vm.ChooseKind(vm.Kinds.First(k => k.Key == CaseMeasure.Headspace));
        Assert.Empty(vm.Measures);
        vm.ChooseKind(vm.Kinds.First(k => k.Key == CaseMeasure.Runout));

        vm.DeleteMeasure(vm.Measures[0]);
        Assert.Equal(2, vm.Measures.Count);
        vm.Undo();
        Assert.Equal(3, vm.Measures.Count);
        vm.Undo();                                                  // the three values were one step
        Assert.Empty(vm.Measures);
        vm.Redo();
        Assert.Equal(3, vm.Measures.Count);

        // deleting a case and a set
        vm.DeleteCase(vm.Cases.First(c => c.Number == 2));
        Assert.Equal(9, vm.Cases.Count);
        vm.DeleteSet(vm.Sets[0]);
        Assert.Empty(vm.Cases);
        vm.Undo();
        vm.Undo();
        Assert.Equal(10, vm.Cases.Count);
        Assert.Empty(sheet.Problems);

        // what was written reads back
        var back = new SideStore(sheet.Store.Folder).Read(BrassCases.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        Assert.Equal(10, BrassCases.Latest(BrassCases.Of(back.Data, "lot0")).Count);
    }

    [Fact]
    public void Cases_opens_from_the_search_box_and_the_Brass_sheet_and_closes_with_Escape()
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("shell-cases");
        shell.Brass.Store = () => new SideStore(folder);
        shell.Cases.Store = () => new SideStore(folder);
        shell.OpenBrass();
        shell.Brass.NewLot();
        shell.Brass.Name = "From the shell";
        string id = shell.Brass.SelectedId;
        shell.Brass.OpenCasesCommand.Execute(null);
        Assert.False(shell.Brass.IsOpen);
        Assert.True(shell.Cases.IsOpen);
        Assert.Equal(id, shell.Cases.SelectedId);
        Assert.Equal("From the shell", shell.Cases.LotTitle);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.Escape());
        Assert.False(shell.Cases.IsOpen);

        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Cases.SortAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Cases.SortAction")).Run();
        Assert.True(shell.Cases.IsOpen);
        Assert.True(shell.Cases.ShowsSorting);
        shell.CloseSheets();
        Assert.False(shell.Cases.IsOpen);

        // the assistant keeps in the same book the sheet shows
        Assert.Same(shell.Cases.Book(), shell.AssistPcd.CasesBook());
        Assert.Equal(id, Assert.Single(shell.AssistPcd.BrassData()!.Lots).Id);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_cases_words_are_in_every_language_and_give_no_advice_in_English()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var ours = en.Keys.Where(k => k.StartsWith("Cases.") || k == "Store.Kind.brass-cases").ToList();
        Assert.True(ours.Count > 80);
        foreach (var k in ours)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
        }
        var holes = new Regex(@"\{\d+\}");
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            int same = 0;
            foreach (var k in ours)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", v);
                Assert.Equal(holes.Matches(en[k]).Select(m => m.Value).Order(), holes.Matches(v!).Select(m => m.Value).Order());
                if (v == en[k]) same++;
            }
            if (!file.EndsWith("en.json")) Assert.True(same < 8, $"{Path.GetFileName(file)}: {same} keys left in English");
            Assert.NotEqual(t["Brass.Title"], t["Cases.Title"]);
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
