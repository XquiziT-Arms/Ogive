using System.Diagnostics;
using System.Globalization;
using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Paper;
using Ogive.Features.Shell;
using Ogive.Features.YourData;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>A year of use. A fixed-seed generator (<see cref="Year"/>) makes what a keen handloader
/// has after a year: 300 loads with a 10-shot string each (3,000 shots) on 300 range days, every load with History
/// versions, 20 rifles with their barrels and barrel logs, 50 workups with pressure signs, big notes and 60 backups. The
/// tests check that nothing of it is lost, and that start-up, opening each sheet, search, History compare, a backup and
/// a bundle export stay under the times stated here (each a few times the baseline measured on the Mac). In the Timed
/// collection: they run alone (they point OGIVE_DATA at the year's folder while they run) and their times are not those
/// of a machine running 1,000 other tests. Category YearOfUse; set OGIVE_YEAR_REPORT to a file to have the timings
/// written there too. The year also holds the late side files of (<see cref="YearLateA"/>, <see cref="YearLateB"/>,
/// <see cref="YearLateC"/>), every late sheet is timed on it, and again with every switch on.</summary>
[Collection("Timed")]
[Trait("Category", "YearOfUse")]
public sealed class YearOfUseTests(YearOfUseTests.Year year) : IClassFixture<YearOfUseTests.Year>
{
    // the year is made from GMP's example loads: where GMP's checkout has none, each test skips
    readonly bool _made = year.Made || Skip();

    static bool Skip()
    {
        Assert.Skip("GMP's validation loads are not in this GMP checkout");
        return false;
    }

    // ── the limits (ms) ──────────────────────────────────────────────────────────────────────────────────────────
    const double StartUpMs = 2000, SheetMs = 750, SearchMs = 500, HistoryMs = 750, CompareMs = 5000, BackupMs = 2000, RestoreMs = 2000, BundleMs = 750;

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_year_of_data_is_all_there()
    {
        var store = year.Store;
        // loads: every file opens, with its string of shots
        int shots = 0, notes = 0;
        foreach (var path in year.Paths)
        {
            var doc = GrtLoadFile.Open(path);
            shots += Measurements.Sheets(doc).Where(s => s.Title.StartsWith(Year.SheetPrefix, StringComparison.Ordinal)).Sum(s => s.Charges.Sum(c => c.Shots.Count));
            notes += Notes.List(doc).Count(n => n.Title == Year.NoteTitle);
        }
        Assert.Equal(Year.LoadCount, year.Paths.Length);
        Assert.Equal(Year.LoadCount * Year.ShotsPerLoad, shots);
        Assert.Equal(Year.LoadCount / 10, notes);
        Assert.Equal(Year.DayCount, RangeDays.Open(store).Data.Days.Count);
        var strings = StringDays.Open(store).Data;
        Assert.Equal(Year.LoadCount, strings.Loads.Count);
        Assert.All(strings.Loads, l => Assert.Single(l.Strings));
        // History: every version's copy is there and the newest is the file as it is
        var history = LoadHistory.Open(store).Data;
        Assert.Equal(Year.LoadCount, history.Loads.Count);
        Assert.Equal(year.Versions, history.Loads.Sum(l => l.Versions.Count));
        Assert.All(history.Loads, l => Assert.True(File.Exists(LoadHistory.BlobPath(store, l.Versions[^1].Hash))));
        Assert.All(history.Loads.SelectMany(l => l.Versions), v => Assert.True(File.Exists(LoadHistory.BlobPath(store, v.Hash))));
        foreach (var l in history.Loads.Take(12))
            Assert.Equal(LoadHistory.HashOf(File.ReadAllBytes(l.Load.Path)), l.Versions[^1].Hash);
        // rifles, barrels and their logs; workups and their shots; the backups
        var rifles = Rifles.Open(store).Data;
        Assert.Equal(Year.RifleCount, rifles.Rifles.Count);
        Assert.Equal(year.BarrelEvents, rifles.Rifles.SelectMany(r => r.Barrels).Sum(b => b.Events.Count));
        Assert.Equal(Year.LoadCount, rifles.Uses.Count);
        var workups = WorkupStore.Open(store).Data;
        Assert.Equal(Year.WorkupCount, workups.Workups.Count);
        Assert.Equal(year.WorkupShots, workups.Workups.Sum(w => w.Strings.Sum(s => s.Shots.Count)));
        Assert.True(Backups.List(store).Count >= Year.BackupCount);
        Assert.Equal(Year.WorkupCount, RangePlans.Open(store).Data.Plans.Count);
        Assert.Equal(Year.LoadCount, Spreads.Open(store).Data.Loads.Count);
        Assert.Equal(Year.LoadCount, BrassLots.Open(store).Data.Uses.Count);
        Assert.Equal(Year.LoadCount / 3, Explorer.Open(store).Data.Loads.Count);
        // Cases, published loads, recipes, and the prefs' layouts, favourites and keys
        var cases = BrassCases.Open(store).Data;
        Assert.Equal(Year.LotCount, cases.Lots.Count);
        Assert.All(cases.Lots, l => Assert.Equal((Year.SetsPerLot, Year.LogsPerLot), (l.Sets.Count, l.Logs.Count)));
        var manual = ManualLoads.Open(store).Data;
        Assert.Equal(Year.LoadCount, manual.Loads.Count);
        Assert.Equal(Year.LoadCount * Year.PublishedPerLoad, manual.Loads.Sum(l => l.Rows.Count));
        Assert.Equal(Year.RecipeCount, BatchRecipes.Open(store).Data.Recipes.Count);
        var prefs = year.Prefs();
        Assert.Equal(Year.LayoutCount, prefs.Layouts.Count);
        Assert.Equal(Year.FavouriteCount, prefs.FavPowders.Count + prefs.FavBullets.Count);
        Assert.NotEmpty(prefs.KeyOverrides);
        // The late side files are all there, read back from a new store
        var late = new SideStore(year.Data);
        Assert.Equal(Year.LateMatches, MatchLog.Open(late).Data.Matches.Count);
        Assert.Equal(Year.LateCanEvents, Suppressors.Open(late).Data.Cans.Sum(c => c.Events.Count));
        Assert.Equal(Year.LateChecklistRuns, Checklists.Open(late).Data.Runs.Count);
        Assert.Equal(Year.LateBulletPieces, BulletLots.Open(late).Data.Lots.Sum(l => l.Pieces.Count));
        Assert.Equal(Year.LateTraces, PressureTraces.Count(PressureTraces.Open(late).Data));
        Assert.Equal(Year.LoadCount, DownrangeStore.Open(late).Data.Loads.Count);
        Report("late side files: " + string.Join("; ", year.Late));
        Report($"year: {year.Paths.Length} loads, {shots} shots, {year.Versions} versions, {year.BarrelEvents} barrel-log lines, {year.WorkupShots} workup shots, "
               + $"{Backups.List(store).Count} backups; data folder {year.DataMb:0.0} MB, loads {year.LoadsMb:0.0} MB; made in {year.Built.TotalSeconds:0.0} s");
    }

    [Fact]
    public void Start_up_stays_quick()
    {
        using var _ = year.AsDataFolder();
        double best = double.MaxValue;
        for (int i = 0; i < 2; i++)
        {
            var watch = Stopwatch.StartNew();
            var prefs = year.Prefs();
            using var shell = year.Shell(prefs);
            using var quiet = Year.QuietAfter(shell);
            shell.Library.Show(prefs, shell.Units, year.LoadsFolder, false);
            Backups.Daily(new SideStore());   // App.axaml.cs starts it off the screen's thread; here it is counted in
            Assert.True(shell.OpenPath(year.Paths[0]));
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            Assert.Equal(Year.LoadCount, shell.Library.Folder.Count + shell.Library.Recent.Count(r => r.Path.StartsWith(year.LoadsFolder, StringComparison.Ordinal)));
            Assert.Single(shell.Tabs);
        }
        Report($"start-up (shell, Library, daily backup, first load): {best:0} ms (limit {StartUpMs:0})");
        Assert.True(best < StartUpMs, $"start-up took {best:0} ms");
        // the daily backup kept them all (the year's keep-count is the most there is)
        Assert.True(Backups.List(year.Store).Count >= Year.BackupCount);
    }

    [Fact]
    public async Task Each_sheet_opens_quickly()
    {
        using var _ = year.AsDataFolder();
        var prefs = year.Prefs();
        using var shell = year.Shell(prefs);
        using var quiet = Year.QuietAfter(shell);
        Assert.True(shell.OpenPath(year.Paths[0]));
        // Manual check's runs go on off this thread; the test waits for them at the end, so none runs on
        var manualRuns = new List<Task>();
        var runManual = shell.Manual.RunWork;
        shell.Manual.RunWork = work => { var t = runManual(work); manualRuns.Add(t); return t; };
        var sheets = new (string Name, Action Open, Action Close)[]
        {
            ("Test plan", shell.OpenPlan, shell.Plan.Close),
            ("Stock", shell.OpenStock, shell.Stock.Close),
            ("Brass", shell.OpenBrass, shell.Brass.Close),
            ("Range days", shell.OpenConditions, shell.Conditions.Close),
            ("Spreads", shell.OpenSpreads, shell.Spreads.Close),
            ("Explorer", shell.OpenExplorer, shell.Explorer.Close),
            ("Downrange", shell.OpenDownrange, shell.Downrange.Close),
            ("Rifles", shell.OpenRifles, shell.Rifles.Close),
            ("Workup", shell.OpenWorkup, shell.Workup.Close),
            ("Range mode", () => Assert.True(shell.OpenRangeMode(year.FirstWorkup)), shell.RangeMode.Close),
            ("Notes", shell.OpenNotes, () => shell.CloseSheets()),
            ("Your data: History", () => shell.OpenYourData(YourDataViewModel.HistoryTab), shell.YourData.Close),
            ("Your data: Compare", () => shell.OpenYourData(YourDataViewModel.CompareTab), shell.YourData.Close),
            ("Your data: Bundles", () => shell.OpenYourData(YourDataViewModel.BundlesTab), shell.YourData.Close),
            ("Your data: Backups", () => shell.OpenYourData(YourDataViewModel.BackupsTab), shell.YourData.Close),
            // The round-26–29 sheets on the year's recipes, cases, layouts, favourites and published loads
            ("Batch", shell.OpenBatch, shell.Batch.Close),
            ("Cases", () => shell.OpenCases(), shell.Cases.Close),
            ("Make it yours", shell.OpenYours, shell.Yours.Close),
            ("Manual check", () => { shell.OpenManual(); Assert.True(shell.Manual.IsOpen); }, shell.Manual.Close),
            ("Manual check: All loads", () => { shell.OpenManual(); shell.Manual.UseAllLoadsCommand.Execute(null); Assert.True(shell.Manual.AllLoads); }, shell.Manual.Close),
        };
        var times = new List<string>();
        double worst = TimeSheets(shell, sheets, times, "");
        // what they show is the year's
        shell.OpenRifles();
        Assert.Equal(Year.RifleCount, shell.Rifles.Rifles.Count);
        shell.Rifles.Close();
        shell.OpenYourData(YourDataViewModel.BackupsTab);
        Assert.True(shell.YourData.BackupRows.Count >= Year.BackupCount);
        shell.YourData.Close();
        shell.OpenYourData(YourDataViewModel.HistoryTab);
        Assert.Equal(year.VersionsOf(0), shell.YourData.Versions.Count);
        shell.YourData.Close();
        shell.OpenBatch();
        Assert.Equal(Year.RecipeCount, shell.Batch.RecipeNames.Count);
        shell.Batch.Close();
        shell.OpenCases();
        Assert.Equal(Year.LotCount, shell.Cases.Lots.Count);
        shell.Cases.Close();
        shell.OpenYours();
        Assert.Equal((Year.LayoutCount, Year.FavouriteCount), (shell.Yours.Layouts.Count, shell.Yours.Powders.Count + shell.Yours.Bullets.Count));
        shell.Yours.Close();
        Assert.NotEmpty(manualRuns);   // All loads ran its 3,000 rows off this thread
        await Task.WhenAll(manualRuns).WaitAsync(TimeSpan.FromMinutes(5), Ct);
        Report($"sheets (ms, best of 2; limit {SheetMs:0} each, worst {worst:0}): " + string.Join(", ", times));

        // The late sheets on the year's late side files, once Manual check's runs are
        // done (each is timed on its own, not against 3,000 rows being worked out)
        var lateRuns = new List<Task>();
        var offThread = new List<string>();
        var late = new List<string>();
        try { worst = TimeSheets(shell, LateSheets(shell, switchesOn: false, lateRuns, offThread), late, ""); }
        finally { await Quietly(lateRuns); }
        shell.OpenBullets();
        Assert.Equal(Year.LateBulletPieces / 25, shell.Bullets.Pieces.Count);   // the last lot's pieces (25 lots of 400)
        shell.CloseSheets();
        shell.OpenSuppressor();
        Assert.True(shell.Suppressor.Events.Count >= Year.LateCanEvents / 6, $"the can's log held {shell.Suppressor.Events.Count}");
        shell.CloseSheets();
        Report($"late sheets (ms, best of 2; limit {SheetMs:0} each, worst {worst:0}): " + string.Join(", ", late));
        Report("late sheets' work off the screen's thread (ms): " + string.Join(", ", offThread));
    }

    /// <summary>Opens each sheet twice (the best time counts), checks it opened and closes it again; the worst time back.</summary>
    static double TimeSheets(ShellViewModel shell, IEnumerable<(string Name, Action Open, Action Close)> sheets, List<string> times, string how)
    {
        double worst = 0;
        foreach (var (name, open, close) in sheets)
        {
            double best = double.MaxValue;
            for (int i = 0; i < 2; i++)
            {
                var watch = Stopwatch.StartNew();
                open();
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                Assert.True(shell.AnyOverlay, name + " opened" + how);
                close();
                shell.CloseSheets();
            }
            times.Add($"{name} {best:0}");
            worst = Math.Max(worst, best);
            Assert.True(best < SheetMs, $"{name} took {best:0} ms to open{how}");
        }
        return worst;
    }

    /// <summary>Waits for the late sheets' runs; one a closed sheet called off (cancelled) is fine.</summary>
    static async Task Quietly(List<Task> runs)
    {
        Task[] all;
        lock (runs) all = [.. runs];
        foreach (var t in all)
        {
            try { await t.WaitAsync(TimeSpan.FromMinutes(5), Ct); }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested) { }
        }
    }

    /// <summary>The late sheets again with every switch on (Imperial, the BNP1 model and its covolume,
    /// Gordon's compare, the access switches: easy reading, wide spacing, big targets, chart tables, the inspector on the
    /// right; and the rest), and the Profiles sheet with as many profiles as there may be.</summary>
    [Fact]
    public async Task Each_late_sheet_opens_quickly_with_every_switch_on()
    {
        using var _ = year.AsDataFolder();
        var prefs = Year.SwitchedOn(year.Prefs());
        Assert.True(prefs.EasyRead && prefs.WideSpacing && prefs.BigTargets && prefs.ChartTables && prefs.Bnp1Model);
        using var shell = year.Shell(prefs);
        using var quiet = Year.QuietAfter(shell);
        Assert.True(shell.OpenPath(year.Paths[0]));
        var profiles = new ProfileService(TestHome.NewFolder("year-profiles"));
        var made = Stopwatch.StartNew();
        for (int i = 0; i < ProfileBook.MaxProfiles; i++) profiles.Create($"Bench {i + 1}", year.Prefs(), new DateTime(2026, 12, 8));
        double make = made.Elapsed.TotalMilliseconds;
        var lateRuns = new List<Task>();
        var offThread = new List<string>();
        var times = new List<string>();
        double worst;
        try { worst = TimeSheets(shell, LateSheets(shell, switchesOn: true, lateRuns, offThread, profiles), times, " with every switch on"); }
        finally { await Quietly(lateRuns); }
        shell.OpenProfiles();
        Assert.True(shell.Profiles.Rows.Count >= ProfileBook.MaxProfiles, $"the Profiles sheet listed {shell.Profiles.Rows.Count}");
        shell.CloseSheets();
        Report($"late sheets, every switch on (ms, best of 2; limit {SheetMs:0} each, worst {worst:0}; {ProfileBook.MaxProfiles} profiles made in {make:0} ms): " + string.Join(", ", times));
        Report("late sheets' work off the screen's thread, every switch on (ms): " + string.Join(", ", offThread));
    }

    /// <summary>The late sheets, each opened from the shell as a user does. Insights, Season, Find and
    /// Traces do their work off the screen's thread: each run is kept in <paramref name="runs"/> (the test waits for them
    /// at the end, so none runs on into the next test) and its time in <paramref name="offThread"/>. With the switches
    /// off, the BNP1 list and the burn-rate chart have no sheet (they need the BNP1 model); with them on, Auto Fit has none
    /// (it is the GMP model's).</summary>
    static List<(string Name, Action Open, Action Close)> LateSheets(ShellViewModel shell, bool switchesOn, List<Task> runs, List<string> offThread, ProfileService? profiles = null)
    {
        Func<Func<T>, Task<T>> Follow<T>(Func<Func<T>, Task<T>> run, string name) => work =>
        {
            var t = run(() =>
            {
                var watch = Stopwatch.StartNew();
                var r = work();
                lock (offThread) offThread.Add($"{name} {watch.Elapsed.TotalMilliseconds:0}");
                return r;
            });
            lock (runs) runs.Add(t);
            return t;
        };
        shell.Insights.RunWork = Follow(shell.Insights.RunWork, "Insights");
        shell.Season.RunWork = Follow(shell.Season.RunWork, "Season");
        shell.Find.RunWork = Follow(shell.Find.RunWork, "Find");
        shell.Traces.RunWork = Follow(shell.Traces.RunWork, "Traces run");
        shell.Traces.ReadWork = Follow(shell.Traces.ReadWork, "Traces read");
        var scratch = profiles ?? new ProfileService(TestHome.NewFolder("year-profiles"));
        shell.Profiles.Service = () => scratch;
        static void None() { }
        var list = new List<(string, Action, Action)>
        {
            ("Access", shell.OpenAccess, None), ("Barrel", shell.OpenBarrel, None), ("Bore", shell.OpenBore, None),
            ("Brass life", shell.OpenBrassLife, None), ("Bullets", shell.OpenBullets, None), ("Calibration", shell.OpenCalibration, None),
            ("Cast", shell.OpenCast, None), ("Checklists", shell.OpenChecklists, None), ("Database changes", shell.OpenDbChange, None),
            ("Edit history", shell.OpenEditHistory, None), ("Equipment", () => shell.OpenEquipment(), None), ("Explain", shell.OpenExplain, None),
            ("Find", shell.OpenFind, None), ("Flat spots", shell.OpenFlatSpots, None), ("Glossary", () => shell.OpenGlossary(), None),
            ("Groups", shell.OpenGroups, None), ("Group stats", shell.OpenGroupStats, None), ("Handguns", shell.OpenHandguns, None),
            ("Insights", shell.OpenInsights, None), ("Learn", () => shell.OpenLearn(), None), ("Lessons", () => shell.OpenLessons(), None),
            ("Lots", shell.OpenLots, None), ("Matches", shell.OpenMatches, None), ("Move in", shell.OpenMoveIn, None),
            ("Optics", shell.OpenOptics, None), ("Labels", () => shell.OpenPaper(PaperKind.Labels), None),
            ("Report", () => shell.OpenPaper(PaperKind.Report), None), ("Binder", () => shell.OpenPaper(PaperKind.Binder), None),
            ("Privacy", shell.OpenPrivacy, None), ("Profiles", shell.OpenProfiles, None), ("Range hands", shell.OpenRangeHands, None),
            ("Season", shell.OpenSeason, None), ("Second opinion", shell.OpenSecondOpinion, None), ("Suppressor", shell.OpenSuppressor, None),
            ("Synth", shell.OpenSynth, None), ("Traces", shell.OpenTraces, None),
            ("Transfer", shell.OpenTransfer, None),   // sheet
            ("Trust", shell.OpenTrust, None),
            ("Typo", shell.OpenTypo, None), ("Weather", shell.OpenWeather, None), ("Wildcat", shell.OpenWildcat, None), ("Bullet drag", shell.OpenBulletDrag, None),
        };
        if (switchesOn) list.Add(("Burn rate", shell.OpenBurnRate, None));
        else list.Add(("Auto Fit", shell.OpenAutoFit, None));
        return list;
    }

    [Fact]
    public void Search_stays_quick()
    {
        using var _ = year.AsDataFolder();
        var prefs = year.Prefs();
        using var shell = year.Shell(prefs);
        using var quiet = Year.QuietAfter(shell);
        foreach (var p in year.Paths.Take(4)) Assert.True(shell.OpenPath(p));
        var times = new List<string>();
        foreach (var query in new[] { "6.5", "Shehane", "back", "rifle", "work" })
        {
            double best = double.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var watch = Stopwatch.StartNew();
                shell.Palette.Open();
                shell.Palette.Query = query;
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                shell.Palette.Close();
            }
            times.Add($"\"{query}\" {best:0}");
            Assert.True(best < SearchMs, $"the search for {query} took {best:0} ms");
        }
        double library = Best(3, () => shell.Library.Show(prefs, shell.Units, year.LoadsFolder, false));
        Assert.True(library < SearchMs, $"the Library list took {library:0} ms");
        Report($"search (ms, best of 3; limit {SearchMs:0}): {string.Join(", ", times)}; Library list of {Year.LoadCount} loads {library:0}");
    }

    [Fact]
    public async Task History_and_compare_stay_quick()
    {
        var store = year.Store;
        var sessions = year.Paths.Take(3).Select(p => LoadSession.Open(p)).ToList();
        try
        {
            var vm = new YourDataViewModel
            {
                Store = () => store, CurrentLoad = () => sessions[0], OpenLoads = () => sessions,
                FileWork = work => Task.FromResult(work()), RunCompare = work => Task.FromResult(work()),
                Confirm = (_, _, _, _, _, _) => Task.FromResult("cancel"),
            };
            var watch = Stopwatch.StartNew();
            vm.Open(UnitSet.Metric, YourDataViewModel.HistoryTab);
            vm.DiffFrom = vm.Versions[^1];
            double history = watch.Elapsed.TotalMilliseconds;
            Assert.Equal(year.VersionsOf(0), vm.Versions.Count);
            Assert.Contains(vm.DiffLines, l => l.Label == Fields.Charge.Label && l.Changed);
            // each version against the newest, as a user steps down the list
            watch.Restart();
            foreach (var v in vm.Versions.Skip(1)) vm.DiffFrom = v;
            double steps = watch.Elapsed.TotalMilliseconds / Math.Max(1, vm.Versions.Count - 1);

            vm.ChooseTab(vm.Tabs.First(t => t.Id == YourDataViewModel.CompareTab));
            while (vm.Slots.Count < 3) vm.AddSlotCommand.Execute(null);
            for (int i = 0; i < 3; i++) vm.Slots[i].Source = vm.CompareSources[i];
            watch.Restart();
            await vm.Compare();
            double compare = watch.Elapsed.TotalMilliseconds;
            Assert.True(vm.CompareResults.Count > 0);
            vm.Close();
            Report($"History: open with the diff {history:0} ms (limit {HistoryMs:0}), each further version {steps:0} ms; compare of 3 loads {compare:0} ms (limit {CompareMs:0})");
            Assert.True(history < HistoryMs, $"History took {history:0} ms");
            Assert.True(steps < HistoryMs, $"a version's diff took {steps:0} ms");
            Assert.True(compare < CompareMs, $"the compare took {compare:0} ms");
        }
        finally
        {
            foreach (var s in sessions) s.Dispose();
        }
    }

    [Fact]
    public void A_backup_and_its_restore_stay_quick_and_lose_nothing()
    {
        var store = year.Store;
        var before = year.Counts(store);
        var watch = Stopwatch.StartNew();
        string? made = Backups.Make(store, new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Local));
        double backup = watch.Elapsed.TotalMilliseconds;
        Assert.NotNull(made);
        watch.Restart();
        var result = Backups.Restore(store, made!, out string problem, new DateTime(2026, 12, 31, 23, 30, 0, DateTimeKind.Local));
        double restore = watch.Elapsed.TotalMilliseconds;
        Assert.True(result != null, problem);
        foreach (var f in Backups.SideFiles(store)) SideStore.Replaced(f);
        Assert.Equal(before, year.Counts(store));
        Report($"backup of the year's side files {backup:0} ms (limit {BackupMs:0}, {new FileInfo(made!).Length / 1e6:0.00} MB); restore {restore:0} ms (limit {RestoreMs:0})");
        Assert.True(backup < BackupMs, $"the backup took {backup:0} ms");
        Assert.True(restore < RestoreMs, $"the restore took {restore:0} ms");
    }

    [Fact]
    public void A_bundle_export_stays_quick_and_its_import_loses_nothing()
    {
        var store = year.Store;
        string path = year.Paths[0];
        byte[] bytes = File.ReadAllBytes(path);
        var id = LoadLinks.Read(path)!;
        string bundle = Path.Combine(TestHome.NewFolder("year-bundle"), "year" + Bundles.Extension);
        BundleContent? content = null;
        double gather = Best(3, () => content = Bundles.Gather(store, bytes, path, id));
        double write = Best(3, () => Bundles.Write(content!, bundle));
        double export = gather + write;
        Assert.True(File.Exists(bundle));
        // into a new data folder: the load byte for byte, its range days and its string's day with it
        var other = new SideStore(TestHome.NewFolder("year-other"));
        var back = Bundles.Read(bundle, other.Folder, out string problem);
        Assert.True(back != null, problem);
        Assert.Equal(bytes, back!.Load);
        string dest = Path.Combine(TestHome.NewFolder("year-dest"), Path.GetFileName(path));
        Bundles.Import(other, back, dest);
        Assert.Equal(bytes, File.ReadAllBytes(dest));
        var strings = StringDays.Open(other).Data;
        var day = Assert.Single(Assert.Single(strings.Loads).Strings).Day;
        Assert.NotNull(RangeDays.Find(RangeDays.Open(other).Data, day));
        Assert.Single(Spreads.Open(other).Data.Loads);
        Assert.Single(BrassLots.Open(other).Data.Uses);
        Assert.Single(RangePlans.Open(other).Data.Plans);   // the first workup's plan
        Assert.Single(Explorer.Open(other).Data.Loads);
        Report($"bundle export of one load from the year {export:0} ms (gather {gather:0}, write {write:0}; limit {BundleMs:0}, {new FileInfo(bundle).Length / 1e3:0} kB)");
        Assert.True(export < BundleMs, $"the bundle export took {export:0} ms");
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    static double Best(int n, Action a)
    {
        double best = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var watch = Stopwatch.StartNew();
            a();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    static void Report(string line)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        if (Environment.GetEnvironmentVariable("OGIVE_YEAR_REPORT") is { Length: > 0 } file)
            lock (typeof(YearOfUseTests)) File.AppendAllText(file, line + Environment.NewLine);
    }

    /// <summary>A year of use, made once for the class with a fixed seed in its own folder (never the user's).</summary>
    public sealed class Year
    {
        public const int Seed = 2025, LoadCount = 300, DayCount = 300, ShotsPerLoad = 10, RifleCount = 20, WorkupCount = 50, BackupCount = 60;
        // The round-26–29 sheets' share of the year
        public const int LotCount = 12, SetsPerLot = 3, LogsPerLot = 100, PublishedPerLoad = 10, RecipeCount = 50, LayoutCount = 20, FavouriteCount = 40;
        // What the late side files hold (YearLateA, B and C)
        public const int LateMatches = 60, LateCanEvents = 3000, LateChecklistRuns = 1500, LateBulletPieces = 10_000, LateTraces = 14 * 12;   // Traces under PressureTraces.MaxInFile (170, data A3), as YearOfUseLate writes them
        public const string SheetPrefix = "Year ", NoteTitle = "Year notes";

        public string Root { get; }
        public string Data { get; }
        public string LoadsFolder { get; }
        public string UserDb { get; }
        public string[] Paths { get; }
        public int Versions { get; private set; }
        public int BarrelEvents { get; private set; }
        public int WorkupShots { get; private set; }
        public string FirstWorkup { get; private set; } = "";
        public TimeSpan Built { get; }
        /// <summary>What the late side files hold, a line each (read back from a new store).</summary>
        public IReadOnlyList<string> Late { get; } = [];
        public double DataMb => Size(Data) / 1e6;
        public double LoadsMb => Size(LoadsFolder) / 1e6;
        public SideStore Store => new(Data);
        readonly Dictionary<int, int> _versions = [];

        public int VersionsOf(int load) => _versions[load];

        /// <summary>False where GMP's checkout has no example loads: nothing is made and each test skips.</summary>
        public bool Made { get; }

        public Year()
        {
            if (!GmpLoads.Present)
            {
                Root = Data = LoadsFolder = UserDb = "";
                Paths = [];
                return;
            }
            Made = true;
            var watch = Stopwatch.StartNew();
            Root = TestHome.NewFolder("year-of-use");
            Data = Path.Combine(Root, "data");
            LoadsFolder = Path.Combine(Root, "Loads");
            UserDb = Path.Combine(Root, "userdb");
            foreach (var d in new[] { Data, LoadsFolder, UserDb }) Directory.CreateDirectory(d);
            var rnd = new Random(Seed);
            var store = Store;

            // range days: 300 of the year's days, the weather of the seasons
            var start = new DateOnly(2025, 1, 1);
            var dayNumbers = Enumerable.Range(0, 365).OrderBy(_ => rnd.Next()).Take(DayCount).Order().ToList();
            var days = dayNumbers.Select((n, i) => new RangeDay
            {
                Id = $"year-day-{i:000}", Date = start.AddDays(n).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Place = i % 3 == 0 ? "Club range, 300 m" : i % 3 == 1 ? "Home range, 100 m" : "Long range, 1000 yd",
                AirTempC = Math.Round(8 - 14 * Math.Cos(2 * Math.PI * n / 365) + rnd.NextDouble() * 4, 1),
                PressurePa = Math.Round(84000 + rnd.NextDouble() * 1500), HumidityPct = Math.Round(30 + rnd.NextDouble() * 50),
                WindSpeedMs = Math.Round(rnd.NextDouble() * 6, 1), WindFromDeg = rnd.Next(360), Notes = $"Day {i + 1} of the year.",
            }).ToList();

            // loads: GMP's three examples in turn, each with its own charge, a 10-shot string on a range day, a big note
            // on every tenth, and History versions (the last the file as it is)
            var history = new List<LoadVersions>();
            var picks = new List<(LoadLink Link, string Sheet, int Charge, double Kg, string Day)>();
            var links = new List<LoadLink>();
            var charges = new List<double>();
            Paths = new string[LoadCount];
            for (int i = 0; i < LoadCount; i++)
            {
                string template = GmpLoads.Examples[i % GmpLoads.Examples.Length];
                string path = Path.Combine(LoadsFolder, i % 3 == 0 ? "" : $"Rifle {i % 4 + 1}", $"{i:000} {Path.GetFileNameWithoutExtension(template)}.grtload");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var day = days[i * DayCount / LoadCount];
                var saved = new List<byte[]>();
                using (var s = LoadSession.Open(GmpLoads.Path_(template)))
                {
                    double kg = s.GetBase(Fields.Charge) * (0.95 + 0.001 * (i % 50));
                    if (i < 3)
                    {
                        // a few loads with real edits between their versions (what History compare shows)
                        foreach (double f in new[] { 0.97, 0.98, 0.99 })
                        {
                            s.SetBase(Fields.Charge, kg * f);
                            s.Save(path);
                            saved.Add(File.ReadAllBytes(path));
                        }
                    }
                    s.SetBase(Fields.Charge, kg);
                    string title = SheetPrefix + day.Date;
                    long sheet = Measurements.NewSheet(s.Doc, title);
                    int c = Measurements.AddCharge(s.Doc, sheet);
                    Measurements.SetChargeMass(s.Doc, sheet, c, kg);
                    double v0 = 780 + rnd.NextDouble() * 120;
                    Measurements.AddShots(s.Doc, sheet, c, Enumerable.Range(0, ShotsPerLoad).Select(_ => (v0 + rnd.NextDouble() * 12 - 6, (double?)null)).ToList());
                    if (i % 10 == 0)
                    {
                        long note = Notes.Add(s.Doc, NoteTitle, day.Date is var d ? DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null);
                        Notes.SetText(s.Doc, note, BigNote(rnd, 20_000 + rnd.Next(30_000)));
                    }
                    s.Save(path);
                    var link = LoadLinks.Of(path, LoadLinks.IdentityOf(s.Doc, path));
                    links.Add(link);
                    charges.Add(kg);
                    picks.Add((link, title, c, kg, day.Id));
                    if (i % 5 == 0) day.Load = link;
                }
                byte[] bytes = File.ReadAllBytes(path);
                if (saved.Count == 0)
                    for (int v = 0, n = 2 + rnd.Next(3); v < n; v++)
                        saved.Add([.. bytes, .. Encoding.UTF8.GetBytes($"\n<!-- year of use: version {v + 1} -->\n")]);
                saved.Add(bytes);
                var record = new LoadVersions { Load = links[^1] };
                var when = DateTime.SpecifyKind(day.Date is var dd ? DateTime.ParseExact(dd, "yyyy-MM-dd", CultureInfo.InvariantCulture) : default, DateTimeKind.Utc).AddHours(18);
                for (int v = 0; v < saved.Count; v++)
                    record.Versions.Add(new LoadVersion
                    {
                        Id = LoadHistory.NewId(), Saved = when.AddMinutes(v * 7).ToString("o", CultureInfo.InvariantCulture),
                        Hash = LoadHistory.Put(store, saved[v]), Bytes = saved[v].LongLength, How = v == 0 ? LoadHistory.HowOpened : LoadHistory.HowSaved,
                    });
                history.Add(record);
                _versions[i] = saved.Count;
                Versions += saved.Count;
                Paths[i] = path;
            }
            Check(RangeDays.Open(store).Change(f => f.Days.AddRange(days), out var problem), problem);
            Check(StringDays.Open(store).Change(f => { foreach (var p in picks) StringDays.Pick(f, p.Link, p.Sheet, 0, p.Charge, p.Kg, p.Day); }, out problem), problem);
            Check(LoadHistory.Open(store).Change(f => f.Loads.AddRange(history), out problem), problem);

            // rifles: 20, with one to three barrels each and a log of 50 lines a barrel; every load used in one of them
            var barrels = new List<string>();
            Check(Rifles.Open(store).Change(f =>
            {
                for (int r = 0; r < RifleCount; r++)
                {
                    var rifle = new Rifle { Id = Rifles.NewId(), Name = $"Rifle {r + 1}", Notes = BigNote(rnd, 2_000) };
                    for (int b = 0, nb = 1 + rnd.Next(3); b < nb; b++)
                    {
                        var barrel = new Barrel
                        {
                            Id = Rifles.NewId(), Name = $"Barrel {b + 1}", LengthM = 0.6 + rnd.Next(10) * 0.01, TwistM = 0.2032,
                            Fitted = start.AddDays(-rnd.Next(900)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), RoundsBefore = rnd.Next(1500),
                        };
                        for (int e = 0; e < 50; e++)
                        {
                            string kind = e % 5 == 4 ? BarrelEvent.Cleaned : e % 10 == 9 ? BarrelEvent.Lands : BarrelEvent.Fired;
                            barrel.Events.Add(new BarrelEvent
                            {
                                Id = Rifles.NewId(), Kind = kind, Date = start.AddDays(e * 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                Rounds = kind == BarrelEvent.Fired ? 10 + rnd.Next(50) : null, LengthM = kind == BarrelEvent.Lands ? 0.0712 + e * 1e-6 : null,
                                Note = kind == BarrelEvent.Cleaned ? "Copper solvent, 20 patches." : "",
                            });
                        }
                        rifle.Barrels.Add(barrel);
                        barrels.Add(barrel.Id);
                        BarrelEvents += barrel.Events.Count;
                    }
                    f.Rifles.Add(rifle);
                }
                for (int i = 0; i < links.Count; i++) Rifles.Use(f, barrels[i % barrels.Count], links[i]);
            }, out problem), problem);

            // workups: 50, six steps of five shots each from a test plan, signs showing on the top steps
            var plans = new List<RangePlan>();
            Check(WorkupStore.Open(store).Change(f =>
            {
                for (int w = 0; w < WorkupCount; w++)
                {
                    int load = w * (LoadCount / WorkupCount);
                    var steps = Enumerable.Range(0, 6).Select(k => charges[load] * (0.95 + 0.01 * k)).ToList();
                    var plan = new RangePlan
                    {
                        Id = RangePlans.NewId(), Name = $"Ladder {w + 1}", Created = days[load].Date, Load = links[load],
                        Charges = steps.Select(kg => new PlanCharge { MassKg = kg }).ToList(), Shots = 5, Seed = Seed + w,
                    };
                    plans.Add(plan);
                    var workup = WorkupStore.Add(f, links[load], $"Workup {w + 1}", days[load].Date, plan.Id, steps);
                    workup.Barrel = barrels[load % barrels.Count];
                    for (int k = 0; k < workup.Strings.Count; k++)
                    {
                        var str = workup.Strings[k];
                        str.Day = days[(load + k) % DayCount].Id;
                        for (int n = 0; n < 5; n++)
                            str.Shots.Add(new WorkupShot
                            {
                                VelocityMs = 780 + 8 * k + rnd.NextDouble() * 6,
                                Primer = k >= 4 && n == 4 ? Signs.Flattened : Signs.Normal,
                                Ejector = k == 5 && n == 3,
                                Bolt = k == 5 && n == 4 ? Signs.Sticky : Signs.Normal,
                            });
                        WorkupShots += str.Shots.Count;
                    }
                    if (w % 2 == 0) workup.PickedKg = workup.Strings[3].MassKg;
                    if (w == 0) FirstWorkup = workup.Id;
                }
            }, out problem), problem);

            Check(RangePlans.Open(store).Change(f => f.Plans.AddRange(plans), out problem), problem);

            // the rest a year leaves: brass lots used by every load, Monte Carlo settings for every load, Explorer
            // ceilings for every third, and a test plan for each workup
            var lots = new List<string>();
            Check(BrassLots.Open(store).Change(f =>
            {
                for (int b = 0; b < LotCount; b++)
                    f.Lots.Add(new BrassLot { Id = BrassLots.NewId(), Name = $"Lot {b + 1}", Maker = "Lapua", Count = 100, Bought = days[b * 20].Date, Notes = BigNote(rnd, 500) });
                for (int i = 0; i < links.Count; i++) f.Uses.Add(new BrassUse { Lot = f.Lots[i % f.Lots.Count].Id, Load = links[i] });
                lots.AddRange(f.Lots.Select(l => l.Id));
            }, out problem), problem);

            // Every lot's cases weighed three times (ten a set) with a log of 100 runouts; ten published loads
            // for every load (MADE-UP, never a manual's); 50 Batch recipes
            Check(BrassCases.Open(store).Change(f =>
            {
                foreach (var lot in lots)
                {
                    for (int k = 0; k < SetsPerLot; k++)
                        BrassCases.Keep(f, lot, new WeighSet
                        {
                            Id = BrassCases.NewId(), Date = days[k * 90].Date,
                            Cases = Enumerable.Range(1, BulkDensity.MaxCases).Select(n => new CaseWeight
                            {
                                Number = k * BulkDensity.MaxCases + n, EmptyKg = (180 + rnd.NextDouble()) * Grain, WaterKg = (232 + rnd.NextDouble()) * Grain,
                            }).ToList(),
                        });
                    BrassCases.AddMeasures(f, lot, Enumerable.Range(0, LogsPerLot).Select(n => new CaseMeasure
                    {
                        Id = BrassCases.NewId(), Kind = CaseMeasure.Runout, Date = days[n * 3].Date, Case = 1 + n % (SetsPerLot * BulkDensity.MaxCases),
                        ValueM = (1 + rnd.Next(80)) * 1e-6,
                    }));
                }
            }, out problem), problem);
            Check(ManualLoads.Open(store).Change(f =>
            {
                for (int i = 0; i < links.Count; i++)
                    for (int k = 0; k < PublishedPerLoad; k++)
                        ManualLoads.Put(f, links[i], new PublishedLoad
                        {
                            Id = ManualLoads.NewId(), Source = $"Year manual {i % 7 + 1}, p. {100 + k}", ChargeKg = charges[i] * (0.95 + 0.01 * k),
                            VelocityMs = 760 + 9 * k + rnd.NextDouble() * 5, BarrelM = 0.61,
                        });
            }, out problem), problem);
            Check(BatchRecipes.Open(store).Change(f =>
            {
                for (int r = 0; r < RecipeCount; r++)
                    BatchRecipes.Put(f, $"Recipe {r + 1}", "charge [gr]\n" + string.Join("\n", Enumerable.Range(0, 10).Select(k => (40 + 0.3 * k + r * 0.01).ToString("0.00", CultureInfo.InvariantCulture))), "");
            }, out problem), problem);
            Check(Spreads.Open(store).Change(f =>
            {
                for (int i = 0; i < links.Count; i++)
                {
                    var l = Spreads.For(f, links[i], () => Seed + i);
                    l.Charge = new() { On = true, Sd = 0.1 * 64.79891e-6 };
                    l.Temperature = new() { On = true, Sd = 3 };
                    l.Day = picks[i].Day;
                }
            }, out problem), problem);
            Check(Explorer.Open(store).Change(f => { for (int i = 0; i < links.Count; i += 3) Explorer.For(f, links[i]).Ceiling = 4000 + i; }, out problem), problem);

            // backups: 60 through the year, and a keep-count that holds them
            Check(Backups.Open(store).Change(f => f.KeepBackups = Backups.MaxKeep, out problem), problem);
            for (int b = 0; b < BackupCount; b++)
                Check(Backups.Make(store, start.AddDays(b * 6).ToDateTime(new TimeOnly(21, 0))) != null, null);

            // The late side files of (after the 60 backups, which stay as they were:
            // the backup test makes one with them), each part from its own fixed seed
            var lateLines = new List<string>();
            lateLines.AddRange(YearLateA.Fill(store, links, Paths, new Random(Seed + 'A')));
            lateLines.AddRange(YearLateB.Fill(store, links, Paths, new Random(Seed + 'B')));
            lateLines.AddRange(YearLateC.Fill(store, links, Paths, new Random(Seed + 'C')));
            Late = lateLines;
            Built = watch.Elapsed;
        }

        const double Grain = 6.479891e-5;

        static void Check(bool ok, Exception? problem)
        {
            if (!ok) throw new InvalidOperationException("the year could not be written", problem);
        }

        /// <summary>A note of about <paramref name="chars"/> characters: lines of a range diary.</summary>
        static string BigNote(Random rnd, int chars)
        {
            string[] words = ["Wind", "from", "the", "left", "at", "nine", "o'clock", "primers", "flat", "but", "no", "craters", "group", "opened", "at", "the", "top",
                "seated", "0.020", "off", "lands", "brass", "fired", "three", "times", "annealed", "trimmed", "velocity", "steady", "mirage", "heavy"];
            var sb = new StringBuilder(chars + 100);
            while (sb.Length < chars)
            {
                for (int w = 0, n = 8 + rnd.Next(10); w < n; w++) sb.Append(words[rnd.Next(words.Length)]).Append(' ');
                sb.Length--;
                sb.Append(".\n");
            }
            return sb.ToString();
        }

        static long Size(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

        /// <summary>What a restore must keep: the counts of every side file the year wrote.</summary>
        public string Counts(SideStore store)
        {
            var rifles = Rifles.Open(store).Data;
            var workups = WorkupStore.Open(store).Data;
            var brass = BrassLots.Open(store).Data;
            var cases = BrassCases.Open(store).Data;
            return $"days {RangeDays.Open(store).Data.Days.Count}, strings {StringDays.Open(store).Data.Loads.Sum(l => l.Strings.Count)}, "
                + $"versions {LoadHistory.Open(store).Data.Loads.Sum(l => l.Versions.Count)}, rifles {rifles.Rifles.Count}, "
                + $"log {rifles.Rifles.SelectMany(r => r.Barrels).Sum(b => b.Events.Count)}, uses {rifles.Uses.Count}, workups {workups.Workups.Count}, "
                + $"shots {workups.Workups.Sum(w => w.Strings.Sum(s => s.Shots.Count))}, plans {RangePlans.Open(store).Data.Plans.Count}, "
                + $"brass {brass.Lots.Count}/{brass.Uses.Count}, spreads {Spreads.Open(store).Data.Loads.Count}, explorer {Explorer.Open(store).Data.Loads.Count}, "
                + $"cases {cases.Lots.Sum(l => l.Sets.Sum(x => x.Cases.Count))}/{cases.Lots.Sum(l => l.Logs.Count)}, "
                + $"published {ManualLoads.Open(store).Data.Loads.Sum(l => l.Rows.Count)}, recipes {BatchRecipes.Open(store).Data.Recipes.Count}, "
                // The late side files
                + $"matches {MatchLog.Open(store).Data.Matches.Count}, can log {Suppressors.Open(store).Data.Cans.Sum(c => c.Events.Count)}, "
                + $"checklist runs {Checklists.Open(store).Data.Runs.Count}, weather {WeatherLogs.Open(store).Data.Logs.Sum(l => l.Readings.Count)}, "
                + $"casts {CastLog.Open(store).Data.Casts.Count}, handgun checks {Handguns.Open(store).Data.Guns.Sum(g => g.Checks.Count)}, "
                + $"scales {Equipment.Open(store).Data.Scales.Count}, zeros {OpticsStore.Open(store).Data.Zeros.Count}, "
                + $"pieces {BulletLots.Open(store).Data.Lots.Sum(l => l.Pieces.Count)}, labels {AmmoLabels.Open(store).Data.Loads.Count}, "
                + $"group stats {GroupStatsStore.Open(store).Data.Loads.Count}, traces {PressureTraces.Count(PressureTraces.Open(store).Data)}, "
                + $"lots {LotsData.Open(store).Data.Lots.Count}, marks {FindMarks.Open(store).Data.Marks.Count}, db choices {DbChanges.Open(store).Data.Choices.Count}, "
                + $"typo {TypoChecks.Open(store).Data.Loads.Count}, downrange {DownrangeStore.Open(store).Data.Loads.Count}, stock {Stock.Open(store).Data.Items.Count}";
        }

        /// <summary>Preferences that know the first ten loads as recent ones (as a year of use leaves them); with
        /// 20 saved layouts, 40 favourites (20 powders, 20 bullets) and a few keys moved.</summary>
        public Prefs Prefs()
        {
            var prefs = new Prefs();
            foreach (var p in Paths.Take(10).Reverse()) prefs.Recent.Add(new RecentLoad(p, Path.GetFileNameWithoutExtension(p), "", "", "", 0, 0, 0, 0, [], DateTime.Now));
            for (int i = 0; i < LayoutCount; i++)
                prefs.Layouts.Add(new ScreenLayout($"Layout {i + 1}", [], [], i % 4 == 0 ? [CanvasPanels.Charge] : [], i % 2 == 1, i % 3 == 0 ? 1.1 : null));
            for (int i = 0; i < FavouriteCount / 2; i++)
            {
                prefs.FavPowders.Add(Favourites.PowderKey("Year maker", $"Year powder {i + 1}"));
                prefs.FavBullets.Add(Favourites.BulletKey("Year maker", $"Year bullet {i + 1}", 140 + i, 6.706));
            }
            prefs.KeyOverrides["card"] = "Shift+K";
            prefs.KeyOverrides["pin"] = "";
            return prefs;
        }

        /// <summary>Waits, when disposed, for the work an open load starts in the background (sensing, the explanation,
        /// the card preview, the ladder) to finish, so none of it runs on into the next test: a ladder still running
        /// would take the taskbar's one followed run (<see cref="LongRuns"/>) from Round24LongRunTests.</summary>
        public static IDisposable QuietAfter(ShellViewModel shell) => new Quiet(shell);

        sealed class Quiet(ShellViewModel s) : IDisposable
        {
            public void Dispose()
            {
                Task[] work = [s.Canvas.Sensing, s.Canvas.SensingPair, s.Canvas.Explaining, s.CardExtra.Previewing, s.Bnp1List.Listing, s.Ladder.Running];
                try { Task.WaitAll(work, TimeSpan.FromSeconds(60)); }
                catch (AggregateException) { }   // a failed background job is that job's test's business, not this one's
            }
        }

        /// <summary>Every switch of the preferences on (each writable yes/no one).</summary>
        public static Prefs SwitchedOn(Prefs prefs)
        {
            foreach (var p in typeof(Prefs).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite)) p.SetValue(prefs, true);
            return prefs;
        }

        public ShellViewModel Shell(Prefs prefs) =>
            new(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), LoadsFolder, new UserDb(UserDb));

        /// <summary>Points OGIVE_DATA at the year's data folder until disposed (the shell's sheets read it there).</summary>
        public IDisposable AsDataFolder() => new DataFolder(Data);

        sealed class DataFolder : IDisposable
        {
            readonly string? _was = Environment.GetEnvironmentVariable("OGIVE_DATA");
            public DataFolder(string folder) => Environment.SetEnvironmentVariable("OGIVE_DATA", folder);
            public void Dispose() => Environment.SetEnvironmentVariable("OGIVE_DATA", _was);
        }
    }
}

/// <summary>The year-of-use run found that reading a side file that is not there waited 160 ms (the retry meant
/// for a file a scanner holds), so a bundle export with no brass, plans, spreads or Explorer data took 0.65 s.</summary>
[Collection("Timed")]
public sealed class MissingSideFileTests
{
    [Fact]
    public void A_missing_side_file_reads_without_waiting()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ogive-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string missing = Path.Combine(folder, BrassLots.Name + ".json");
            double best = double.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var watch = Stopwatch.StartNew();
                Assert.Null(SideStore.ReadOne(BrassLots.Kind, missing));
                Assert.Null(SideStore.ReadOne(BrassLots.Kind, Path.Combine(folder, "gone", "x.json")));
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            Assert.True(best < 60, $"two reads of missing side files took {best:F0} ms");
        }
        finally { Directory.Delete(folder, true); }
    }
}
