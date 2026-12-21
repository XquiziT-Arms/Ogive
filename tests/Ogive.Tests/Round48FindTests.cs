using System.Diagnostics;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Find;
using Xunit;
using FindSearch = Ogive.Core.Find;

namespace Ogive.Tests;

/// <summary>One search across all the user's own data. Every side file and the GMP loads are read,
/// never written; a query word may carry typos by its length in every script (accents, ß, final sigma, katakana and
/// hiragana, Chinese inside a run, Hangul by its letters); tags, colour labels, archive and saved filters live in find.json
/// only (one undo step each, every other file byte for byte the same); archive hides and never deletes; the timeline is
/// newest month first; and years of made-up data stay quick.</summary>
[Collection("Language")]
public class Round48FindTests
{
    static readonly DateOnly Today = new(2026, 12, 7);

    static SideStore NewStore(string name) => new(TestHome.NewFolder("find-" + name));

    static FindViewModel Vm(SideStore store, IReadOnlyList<string>? loads = null, List<string>? said = null) => new()
    {
        Store = () => store,
        LoadPaths = () => loads ?? [],
        Today = () => Today,
        RunWork = work => Task.FromResult(work()),
        Say = s => said?.Add(s),
        SayProblem = (t, _) => said?.Add(t),
    };

    /// <summary>A rifle with a barrel and its log, a match with a stage and an ammo lot linked to a load, a scale and a
    /// powder throw test: three side files, records nested two deep.</summary>
    static SideStore Sample(string name, string? loadPath = null)
    {
        var store = NewStore(name);
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle
        {
            Id = "rifle-1", Name = "Tikka T3x varmint", Notes = "Krieger barrel, bedded action",
            Barrels = [new Barrel { Id = "barrel-1", Name = "Krieger 26 inch", Fitted = "2025-03-01",
                Events = [new BarrelEvent { Id = "ev-1", Kind = BarrelEvent.Fired, Date = "2025-04-12", Rounds = 60, Note = "Ladder with Varget" },
                          new BarrelEvent { Id = "ev-2", Kind = BarrelEvent.Cleaned, Date = "2025-06-20", Note = "Copper solvent soak" }] }],
        }), out _));
        Assert.True(MatchLog.Open(store).Change(f =>
        {
            f.Matches.Add(new MatchEntry { Id = "match-1", Date = "2026-05-17", Place = "Bisley", Discipline = "F-Class", Rifle = "Tikka T3x varmint", Score = "592-38X",
                Notes = "Wind switching at 600", Stages = [new MatchStage { Id = "stage-1", Name = "Stage 2 at 900", Score = "146-9X", Notes = "Mirage boiling" }] });
            f.Lots.Add(new AmmoLot { Id = "lot-1", Name = "Match lot 7", Loaded = "2026-05-10", Rounds = 100, Notes = "Lapua brass third firing",
                Load = loadPath == null ? null : new LoadLink { Path = loadPath, FileName = Path.GetFileNameWithoutExtension(loadPath), Caliber = "6.5 Creedmoor", Bullet = "Hybrid 140", Powder = "H4350" } });
        }, out _));
        Assert.True(Equipment.Open(store).Change(f =>
        {
            f.Scales.Add(new ScaleRecord { Id = "scale-zqxjk", Name = "Bench scale", Checks = [new() { Id = "chk-1", Date = "2026-11-02", ReadKg = 0.05001, Note = "check weight 50 g" }] });
            f.Throws.Add(new ThrowTest { Id = "throw-1", Date = "2026-10-03", Thrower = "Drum measure", Setting = "12 clicks", Powder = "Varget", ThrowsKg = [0.0027, 0.00271] });
        }, out _));
        return store;
    }

    static Dictionary<string, byte[]> Others(SideStore store) =>
        Directory.GetFiles(store.Folder).Where(f => !Path.GetFileName(f).StartsWith(FindMarks.Name + ".json", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

    static void Same(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after)
    {
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (k, v) in before) Assert.True(v.AsSpan().SequenceEqual(after[k]), k + " changed");
    }

    // ── the search ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void One_search_finds_records_in_every_file_with_their_sheet_and_id_and_reads_nothing_into_them()
    {
        var store = Sample("across");
        var before = Others(store);
        var index = FindIndex.Build(store, null, TestContext.Current.CancellationToken);
        Assert.Empty(index.Unread);
        Assert.Equal(["equipment", "matches", "rifles"], index.Records.Select(r => r.Sheet).Distinct().Order());
        Assert.Contains(index.Records, r => r is { Sheet: "rifles", Id: "rifle-1", Title: "Tikka T3x varmint" });
        Assert.Contains(index.Records, r => r is { Sheet: "rifles", Id: "ev-2", Date: "2025-06-20", Title: "Krieger 26 inch", Detail: "Copper solvent soak" });
        Assert.Contains(index.Records, r => r is { Sheet: "matches", Id: "stage-1", Title: "Stage 2 at 900" });

        var varget = FindSearch.Search(index, "varget");
        Assert.Equal(["ev-1", "throw-1"], varget.Select(h => h.Id).Order());
        Assert.All(varget, h => Assert.Equal(0, h.Score));
        var hit = Assert.Single(FindSearch.Search(index, "krieger bedded"));
        Assert.Equal(("rifles", "rifle-1"), (hit.Sheet, hit.Id));
        Assert.Equal(hit.Title, index.Get(hit.Sheet, hit.Id)!.Title);
        // a child carries its parent's name: the barrel's log is found by the barrel's name
        Assert.Contains(FindSearch.Search(index, "krieger copper"), h => h.Id == "ev-2");
        // prefix, inside a word, every word must match
        Assert.Contains(FindSearch.Search(index, "bisl"), h => h.Id == "match-1");
        Assert.Empty(FindSearch.Search(index, "bisley varget"));
        // no words: everything, newest first
        var all = FindSearch.Search(index, "");
        Assert.Equal(index.Records.Count, all.Count);
        Assert.Equal(all.Select(h => h.Date).OrderByDescending(d => d, StringComparer.Ordinal), all.Select(h => h.Date));
        // ids are not words
        Assert.Empty(FindSearch.Search(index, "zqxjk"));
        Same(before, Others(store));
        Assert.False(File.Exists(store.PathOf(FindMarks.Name)));
    }

    [Fact]
    public void A_filter_narrows_by_file_tag_colour_and_dates()
    {
        var store = Sample("filter");
        var index = FindIndex.Build(store, null, TestContext.Current.CancellationToken);
        var marks = new FindFile { Marks = [new() { Sheet = "rifles", Id = "ev-1", Tags = ["Ladder"], Colour = FindMarks.Red }] };
        Assert.All(FindSearch.Search(index, "", new FindFilter(["matches"])), h => Assert.Equal("matches", h.Sheet));
        Assert.Equal("ev-1", Assert.Single(FindSearch.Search(index, "", new FindFilter(Tag: "ladder"), marks)).Id);
        Assert.Equal("ev-1", Assert.Single(FindSearch.Search(index, "", new FindFilter(Colour: FindMarks.Red), marks)).Id);
        Assert.Empty(FindSearch.Search(index, "", new FindFilter(Colour: FindMarks.Blue), marks));
        var in2026 = FindSearch.Search(index, "", new FindFilter(From: "2026-01-01", To: "2026-12-31"));
        Assert.NotEmpty(in2026);
        Assert.All(in2026, h => Assert.StartsWith("2026-", h.Date));
        // a tag is a word of its record
        Assert.Contains(FindSearch.Search(index, "sweetspot", marks: new FindFile { Marks = [new() { Sheet = "rifles", Id = "ev-2", Tags = ["sweetspot"] }] }), h => h.Id == "ev-2");
    }

    [Theory]
    [InlineData("Pulverwaage geprüft", "pulverwage")]           // de: a letter dropped
    [InlineData("Pulverwaage geprüft", "geprueft")]             // de: ü typed as ue
    [InlineData("Grüße vom Schießstand", "schiesstand")]        // de: ß as ss
    [InlineData("Винтовка Тикка", "винтовко")]                  // ru: a letter changed
    [InlineData("Чистка ствола", "чситка")]                     // ru: two letters swapped
    [InlineData("Τουφέκι καθαρισμός", "τουφεκι")]               // el: no accent
    [InlineData("Τουφέκι καθαρισμός", "καθαρισμοσ")]            // el: final sigma typed as σ
    [InlineData("ライフルの掃除", "らいふる")]                  // ja: hiragana finds katakana
    [InlineData("ライフルの掃除", "ライフレ")]                  // ja: one kana wrong in four
    [InlineData("步枪清洁记录", "清洁")]                        // zh: inside a run
    [InlineData("步枪清洁记录", "步枪清洗")]                    // zh: one character wrong in four
    [InlineData("소총 청소 일지", "청소")]                      // ko
    [InlineData("소총 청소 일지", "정소")]                      // ko: one letter of a syllable wrong
    [InlineData("Čištění hlavně", "cisteni")]                   // cs: no háček
    [InlineData("Kalibrointi löytyi", "kalibronti")]            // fi
    [InlineData("Ołów i proch", "olow")]                        // pl: ł
    public void A_word_with_a_typo_is_found_in_every_script(string text, string query)
    {
        var store = NewStore("typo");
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle { Id = "r", Name = "x", Notes = text }), out _));
        var index = FindIndex.Build(store, null, TestContext.Current.CancellationToken);
        Assert.Contains(FindSearch.Search(index, query), h => h.Id == "r");
    }

    [Theory]
    [InlineData("6.5 Creedmoor", "6.8")]       // a calibre is never "close enough"
    [InlineData(".308 Winchester", ".338")]
    [InlineData("Lot 4831", "4350")]
    [InlineData("Varget", "vx")]               // two letters: no typo allowed
    [InlineData("步枪", "步抢")]               // Chinese under four: none
    public void Short_words_numbers_and_calibres_allow_no_typo(string text, string query)
    {
        var store = NewStore("strict");
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle { Id = "r", Name = "x", Notes = text }), out _));
        Assert.Empty(FindSearch.Search(FindIndex.Build(store, null, TestContext.Current.CancellationToken), query));
    }

    [Fact]
    public void Folding_and_words_keep_calibres_whole()
    {
        Assert.Equal("strasse cafe oeuvre", FindText.Fold("Straße Café Œuvre"));
        Assert.Equal(["6.5", "creedmoor", ".308", "win", "h4350"], FindText.Words(FindText.Fold("6.5 Creedmoor, .308 Win; H4350")));
        Assert.Equal(["らいふるの", "掃除"], FindText.Words(FindText.Fold("ライフルの 掃除")));
        Assert.Equal(0, FindText.Match("varget", "varget"));
        Assert.Equal(1, FindText.Match("var", "varget"));
        Assert.Equal(2, FindText.Match("rge", "varget"));
        Assert.Equal(3, FindText.Match("vragte", "varget"));
        Assert.Equal(-1, FindText.Match("h4350", "h4831"));
    }

    // ── GMP loads ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void GMP_loads_are_found_by_their_parts_and_notes_and_stay_the_same_byte_for_byte()
    {
        string folder = TestHome.NewFolder("find-loads");
        var paths = GmpLoads.Examples.Take(3).Select((e, i) =>
        {
            string p = Path.Combine(folder, $"load {i}.grtload");
            File.Copy(GmpLoads.Path_(e), p);
            return p;
        }).ToList();
        var bytes = paths.ToDictionary(p => p, File.ReadAllBytes);
        var times = paths.ToDictionary(p => p, File.GetLastWriteTimeUtc);
        var store = Sample("loads", paths[0]);
        var index = FindIndex.Build(store, paths.Append(paths[0]).Append(Path.Combine(folder, "missing.grtload")), TestContext.Current.CancellationToken);
        var loads = index.Records.Where(r => r.Sheet == FindSearch.LoadSheet).ToList();
        Assert.Equal(paths.Order(), loads.Select(l => l.Id).Order());   // each once, a missing file left out
        foreach (var l in loads)
        {
            var id = LoadLinks.IdentityOf(GrtLoadFile.Open(l.Id), l.Id);
            Assert.Equal(id.FileName, l.Title);
            Assert.Equal(l.Id, l.LoadPath);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", l.Date);
            if (id.Powder.Length > 0) Assert.Contains(FindSearch.Search(index, id.Powder), h => h.Id == l.Id);
        }
        // the ammo lot that names a load carries its path, so opening it can open the load first
        Assert.Equal(paths[0], index.Get("matches", "lot-1")!.LoadPath);
        foreach (var p in paths)
        {
            Assert.Equal(bytes[p], File.ReadAllBytes(p));
            Assert.Equal(times[p], File.GetLastWriteTimeUtc(p));
        }
        Assert.Equal(paths.Count, Directory.GetFiles(folder).Length);
    }

    // ── tags, colours, archive ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Tags_colours_and_archive_go_to_find_json_only_one_undo_step_each()
    {
        var store = Sample("marks");
        var before = Others(store);
        var said = new List<string>();
        var vm = Vm(store, said: said);
        vm.Open(UnitSet.Metric);
        Assert.True(vm.HasRows);
        vm.Query = "bisley";
        var row = vm.Rows.Single(r => r.Hit.Id == "match-1");
        vm.Select(row);
        Assert.True(vm.HasSelected);

        vm.NewTag = "  club   match ";
        vm.AddTag();
        Assert.Equal(["club match"], FindMarks.MarkOf(store.Read(FindMarks.Kind).Data, "matches", "match-1")!.Tags);
        Assert.Equal("", vm.NewTag);
        Assert.Single(vm.SelectedTags);
        vm.NewTag = "CLUB MATCH";   // the same tag, case ignored
        vm.AddTag();
        Assert.Single(vm.SelectedTags);
        vm.SetColour(FindMarks.Blue);
        Assert.True(vm.Selected!.IsBlue);
        Assert.Contains(vm.Tags, t => t.Id == "club match");
        // a tag is found by search and by the tag filter
        vm.Query = "club";
        Assert.Contains(vm.Rows, r => r.Hit.Id == "match-1");
        vm.Query = "";
        vm.Tag = vm.Tags.Single(t => t.Id == "club match");
        Assert.Equal("match-1", Assert.Single(vm.Rows).Hit.Id);
        vm.ClearFilters();

        // archive hides, never deletes; Show archived brings it into view; one undo brings it back
        vm.Select(vm.Rows.Single(r => r.Hit.Id == "match-1"));
        vm.ToggleArchive();
        Assert.DoesNotContain(vm.Rows, r => r.Hit.Id == "match-1");
        Assert.True(FindMarks.IsArchived(store, "matches", "match-1"));
        Assert.Equal("2026-12-07", FindMarks.MarkOf(store.Read(FindMarks.Kind).Data, "matches", "match-1")!.ArchivedOn);
        Assert.Contains(store.Read(MatchLog.Kind).Data.Matches, m => m.Id == "match-1");
        vm.WithArchived = true;
        var archived = vm.Rows.Single(r => r.Hit.Id == "match-1");
        Assert.True(archived.Archived);
        Assert.Contains(Loc.T("Find.ArchivedWord"), archived.Spoken);
        vm.WithArchived = false;
        vm.Undo();
        Assert.False(FindMarks.IsArchived(store, "matches", "match-1"));
        Assert.Contains(vm.Rows, r => r.Hit.Id == "match-1");
        vm.Redo();
        Assert.True(FindMarks.IsArchived(store, "matches", "match-1"));
        vm.WithArchived = true;
        vm.Select(vm.Rows.Single(r => r.Hit.Id == "match-1"));
        Assert.Equal(Loc.T("Find.Unarchive"), vm.ArchiveText);
        vm.ToggleArchive();
        Assert.False(FindMarks.IsArchived(store, "matches", "match-1"));

        // colour off, tag off: the mark goes, the file stays good
        vm.SetColour("");
        vm.RemoveTag(vm.SelectedTags.Single());
        Assert.Null(FindMarks.MarkOf(store.Read(FindMarks.Kind).Data, "matches", "match-1"));
        Assert.Equal(SideProblem.None, store.Read(FindMarks.Kind).Problem);
        for (int i = 0; i < 9; i++) vm.Undo();
        Assert.Empty(store.Read(FindMarks.Kind).Data.Marks);
        Assert.Contains(said, s => s == Loc.F("Find.TagSaid", "club match", "Bisley"));
        Same(before, Others(store));
    }

    [Fact]
    public void Saved_filters_keep_the_search_and_bring_it_back()
    {
        var store = Sample("saved");
        var vm = Vm(store);
        vm.Open(UnitSet.Metric);
        vm.Query = "varget";
        vm.Sheet = vm.Sheets.Single(s => s.Id == "equipment");
        vm.From = EntryDates.Show("2026-01-01", Loc.Culture);
        vm.FilterName = "Throws this year";
        vm.SaveFilter();
        Assert.Equal("throw-1", Assert.Single(vm.Rows).Hit.Id);
        var saved = Assert.Single(store.Read(FindMarks.Kind).Data.Filters);
        Assert.Equal(("varget", "equipment", "2026-01-01"), (saved.Query, saved.Sheets.Single(), saved.From));
        // the same name is written over, not added
        vm.FilterName = "throws THIS year";
        vm.SaveFilter();
        Assert.Single(store.Read(FindMarks.Kind).Data.Filters);
        // a bad date is not kept
        vm.To = "not a date";
        vm.FilterName = "Broken";
        vm.SaveFilter();
        Assert.True(vm.ToBad);
        Assert.Single(store.Read(FindMarks.Kind).Data.Filters);

        vm.ClearFilters();
        Assert.True(vm.Rows.Count > 1);
        vm.ApplyFilter(vm.Saved.Single());
        Assert.Equal("varget", vm.Query);
        Assert.Equal("equipment", vm.Sheet!.Id);
        Assert.Equal("throw-1", Assert.Single(vm.Rows).Hit.Id);
        vm.RemoveFilter(vm.Saved.Single());
        Assert.Empty(store.Read(FindMarks.Kind).Data.Filters);
        Assert.False(vm.HasSaved);
        vm.Undo();
        Assert.Single(vm.Saved);
    }

    [Fact]
    public void The_timeline_is_newest_month_first_with_undated_records_last()
    {
        var hits = new[] { "2025-04-12", "", "2026-05-17", "2026-05-02", "2024-12-31", "2026-11-02" }
            .Select((d, i) => new FindHit("x", "p", "id" + i, "t" + i, "", d, null, 0)).ToList();
        var months = FindSearch.Timeline(hits);
        Assert.Equal(["2026-11", "2026-05", "2025-04", "2024-12", ""], months.Select(m => m.Month));
        Assert.Equal(["2026-05-17", "2026-05-02"], months[1].Hits.Select(h => h.Date));

        var vm = Vm(Sample("timeline"));
        vm.Open(UnitSet.Metric);
        vm.ShowTimeline();
        Assert.True(vm.Timeline);
        Assert.False(vm.IsList);
        Assert.Equal(vm.Rows.Count, vm.Months.Sum(m => m.Rows.Count));
        Assert.Contains(vm.Months, m => m.Title.Contains("2026"));
    }

    [Fact]
    public void A_damaged_side_file_is_named_as_not_read_and_the_rest_is_still_found()
    {
        var store = Sample("damaged");
        File.WriteAllText(store.PathOf(Rifles.Name), "{ \"rifles\": [ {\"id\": ");
        File.Delete(SideStore.BakOf(store.PathOf(Rifles.Name)));
        File.WriteAllBytes(store.PathOf(Equipment.Name), [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("{\"scales\":[{\"id\":\"s\",\"name\":\"Bom scale\",}],}")]);
        var before = Others(store);
        var vm = Vm(store);
        vm.Open(UnitSet.Metric);
        Assert.Contains(FindViewModel.SheetTitle("rifles"), vm.Note);
        Assert.Contains(vm.Rows, r => r.Hit.Id == "match-1");
        vm.Query = "bom";
        Assert.Contains(vm.Rows, r => r.Hit.Id == "s");   // a BOM and trailing commas still read
        Same(before, Others(store));
    }

    // ── the shell ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_shell_opens_find_from_the_search_box_escape_closes_it_and_a_hit_opens_where_it_lives()
    {
        using var shell = TestHome.Shell();
        var store = Sample("shell");
        shell.Find.Store = () => store;
        shell.Match.Store = () => store;
        shell.Find.RunWork = work => Task.FromResult(work());
        var actions = typeof(Ogive.Features.Shell.ShellViewModel).GetMethod("Actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var items = ((IEnumerable<Ogive.Features.Palette.PaletteItem>)actions.Invoke(shell, null)!).ToList();
        Assert.Contains(items, i => i.Title == Loc.T("Find.Title"));
        shell.OpenFind();
        Assert.True(shell.Find.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.SheetHoldsLoad);   // like every sheet: no tab switch behind it
        Assert.False(shell.MustAskToQuit);
        Assert.Contains(shell.Find.Rows, r => r.Hit.Id == "match-1");
        Assert.True(shell.Escape());
        Assert.False(shell.Find.IsOpen);

        // a load opens in a tab; a match opens the Match log
        string load = Path.Combine(TestHome.NewFolder("find-shell-load"), "found.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), load);
        shell.OpenFindHit(new FindHit(FindSearch.LoadSheet, "", Path.GetFullPath(load), "found", "", "", load, 0));
        Assert.Equal(Path.GetFullPath(load), Path.GetFullPath(shell.Session!.Path!));
        shell.OpenFind();
        shell.Find.Query = "bisley";
        shell.Find.OpenSelected();
        Assert.False(shell.Find.IsOpen);
        Assert.True(shell.Match.IsOpen);
        shell.Match.Close();
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_find_words_give_no_advice_and_sit_in_one_block_in_every_language()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        bool Mine(string k) => k.StartsWith("Find.", StringComparison.Ordinal) || k == "Store.Kind.find";
        var mine = en.Where(e => Mine(e.Key)).ToList();
        Assert.True(mine.Count >= 70);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.DoesNotContain("GRT", v);
        }
        Assert.Contains("never deletes", en["Find.Intro"]);
        Assert.Contains("only read", en["Find.Intro"]);
        // every key the sheet uses is there
        foreach (var c in FindMarks.Colours) Assert.True(en.ContainsKey("Find.Colour." + c), c);
        foreach (var key in FindViewModel.TitleKeys.Values) Assert.True(en.ContainsKey(key), key);
        foreach (var name in FindSearch.SideNames) Assert.True(FindViewModel.TitleKeys.ContainsKey(name), name);
        string source = string.Join("\n", Directory.GetFiles(Path.Combine(SourceRoot(), "Features", "Find")).Select(File.ReadAllText))
            + File.ReadAllText(Path.Combine(SourceRoot(), "Features", "Shell", "ShellViewModel.Find.cs"));
        foreach (Match m in Regex.Matches(source, @"(?<![\w.])Find\.[A-Z][A-Za-z]+(?=[""}])"))
            if (m.Value is not ("Find.FindViewModel" or "Find.Colour")) Assert.True(en.ContainsKey(m.Value), m.Value);
        // one block, after the files before this round
        var keys = en.Keys.ToList();
        int first = keys.FindIndex(Mine);
        var block = keys.Skip(first).TakeWhile(Mine).ToList();
        Assert.Equal(mine.Count, block.Count);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            var tk = t.Keys.ToList();
            int at = tk.FindIndex(Mine);
            Assert.Equal(block, tk.Skip(at).TakeWhile(Mine).ToList());
            foreach (var k in block)
            {
                string v = t[k];
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                if (en[k].Contains("GMP")) Assert.True(v.Contains("GMP"), $"{Path.GetFileName(file)} {k}: GMP");
                foreach (Match p in Regex.Matches(en[k], @"\{\d\}")) Assert.True(v.Contains(p.Value), $"{Path.GetFileName(file)} {k}: {p.Value}");
            }
            if (!file.EndsWith("en.json")) Assert.NotEqual(en["Find.Intro"], t["Find.Intro"]);
        }
    }

    // ── a year of use, and more ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Six years of made-up records (nothing here is a measurement or a load): a barrel log shot almost every day,
    /// matches with stages, throw tests, scale checks and a few hundred loads; a thousand marks. Building the index and
    /// every search stay well inside generous budgets, and the planted records are found.</summary>
    [Fact]
    public void Six_years_of_made_up_data_stay_quick()
    {
        var store = NewStore("years");
        var rnd = new Random(48);
        string[] made = ["copper", "fouling", "mirage", "tailwind", "headwind", "bench", "bipod", "prone", "rear bag", "ladder", "group",
            "chrono", "cold bore", "lapua", "norma", "peterson", "hornady", "berger", "sierra", "anneal", "trim", "neck", "shoulder",
            "seated", "jump", "lands", "throat", "erosion", "carbon ring", "solvent", "patch", "rod", "boresnake", "cleaning", "zero"];
        string Note() => string.Join(" ", Enumerable.Range(0, 6).Select(_ => rnd.Next(4) == 0 ? "lot" + rnd.Next(10_000, 99_999) : made[rnd.Next(made.Length)]));
        var start = new DateOnly(2021, 1, 1);
        Assert.True(Rifles.Open(store).Change(f =>
        {
            for (int r = 0; r < 4; r++)
            {
                var barrel = new Barrel { Id = $"b{r}", Name = $"Made-up barrel {r}" };
                for (int d = 0; d < 6 * 365; d += 1 + r)
                    barrel.Events.Add(new BarrelEvent { Id = $"e{r}-{d}", Kind = BarrelEvent.Fired, Date = EntryDates.Stored(start.AddDays(d).ToDateTime(TimeOnly.MinValue)), Rounds = 20, Note = Note() });
                f.Rifles.Add(new Rifle { Id = $"r{r}", Name = $"Made-up rifle {r}", Notes = Note(), Barrels = [barrel] });
            }
            f.Rifles[1].Barrels[0].Events[777].Note = "Planted zanzibar note";
        }, out var p1), p1?.Message);
        Assert.True(MatchLog.Open(store).Change(f =>
        {
            for (int m = 0; m < 6 * 40; m++)
                f.Matches.Add(new MatchEntry { Id = $"m{m}", Date = EntryDates.Stored(start.AddDays(m * 9).ToDateTime(TimeOnly.MinValue)), Place = $"Made-up range {m % 12}",
                    Notes = Note(), Stages = Enumerable.Range(0, 8).Select(s => new MatchStage { Id = $"m{m}s{s}", Name = $"Stage {s}", Notes = Note() }).ToList() });
        }, out var p2), p2?.Message);
        Assert.True(Equipment.Open(store).Change(f =>
        {
            for (int t = 0; t < 450; t++)
                f.Throws.Add(new ThrowTest { Id = $"t{t}", Date = EntryDates.Stored(start.AddDays(t * 4).ToDateTime(TimeOnly.MinValue)), Thrower = "Made-up drum", Powder = made[t % made.Length], ThrowsKg = [0.0027] });
            f.Scales.Add(new ScaleRecord { Id = "sc", Name = "Made-up scale", Checks = Enumerable.Range(0, 300).Select(c => new ScaleCheck { Id = $"c{c}", Date = EntryDates.Stored(start.AddDays(c * 7).ToDateTime(TimeOnly.MinValue)), Note = Note() }).ToList() });
        }, out var p3), p3?.Message);
        string loads = TestHome.NewFolder("find-years-loads");
        var paths = Enumerable.Range(0, 200).Select(i =>
        {
            string p = Path.Combine(loads, $"made-up load {i}.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[i % GmpLoads.Examples.Length]), p);
            return p;
        }).ToList();

        var clock = Stopwatch.StartNew();
        var index = FindIndex.Build(store, paths, TestContext.Current.CancellationToken);
        var build = clock.Elapsed;
        Assert.True(index.Records.Count > 7_000, $"{index.Records.Count} records");
        Assert.True(build < TimeSpan.FromSeconds(30), $"building took {build}");

        var marks = new FindFile();
        foreach (var r in index.Records.Where((_, i) => i % 9 == 0).Take(1000))
            marks.Marks.Add(new FindMark { Sheet = r.Sheet, Id = r.Id, Tags = ["made-up tag " + rnd.Next(20)], Archived = rnd.Next(5) == 0, Colour = FindMarks.Colours[rnd.Next(6)] });
        Assert.Equal(SideProblem.None, SideProblemOf(store, marks));

        var times = new List<TimeSpan>();
        foreach (var q in new[] { "", "zanzibar", "zanzibr", "copper fouling", "lot123", "mirage tailwnd", "made-up tag 7", "stage 3 range", "x", "berger lapua anneal" })
        {
            clock.Restart();
            var hits = FindSearch.Search(index, q, new FindFilter(From: "2023-01-01"), marks);
            _ = FindSearch.Timeline(hits);
            times.Add(clock.Elapsed);
            if (q.StartsWith("zanzib")) Assert.Equal("e1-1554", Assert.Single(hits).Id);
        }
        Assert.True(times.Max() < TimeSpan.FromSeconds(3), "slowest search " + times.Max());
        Assert.True(times.Average(t => t.TotalMilliseconds) < 1000, "average search " + times.Average(t => t.TotalMilliseconds) + " ms");

        // the sheet on the same data: open, type, label; the other files untouched
        var before = Others(store);
        var vm = Vm(store, paths);
        clock.Restart();
        vm.Open(UnitSet.Metric);
        vm.Query = "zanzibar";
        vm.Select(Assert.Single(vm.Rows));
        vm.SetColour(FindMarks.Purple);
        vm.Query = "";
        Assert.Equal(FindViewModel.Shown, vm.Rows.Count);
        Assert.Contains(Format.Number(FindViewModel.Shown, 0), vm.CountText);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(45), "the sheet took " + clock.Elapsed);
        Same(before, Others(store));
        Ogive.Tests.FileFuzz.FindFuzzTests.Drop(loads);   // other tests search the shared test folder
        Ogive.Tests.FileFuzz.FindFuzzTests.Drop(store.Folder);
    }

    /// <summary>A thousand marks write and read back as a good find.json through the store.</summary>
    static SideProblem SideProblemOf(SideStore store, FindFile marks)
    {
        var book = FindMarks.Open(store);
        Assert.True(book.Change(f => f.Marks.AddRange(marks.Marks), out _));
        return store.Read(FindMarks.Kind).Problem;
    }

    static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive"));

    static string SourceLang() => Path.Combine(SourceRoot(), "Lang");

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
