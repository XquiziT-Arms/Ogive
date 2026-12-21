using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Season;
using Xunit;
using RifleStore = Ogive.Core.Store.Rifles;
using StockStore = Ogive.Core.Store.Stock;

namespace Ogive.Tests;

/// <summary>A season summary from the user's own records between two days. Barrel rounds are the
/// barrel log's own counts; cost is the Cost.Spent to the cent; the lowest SD and ES are the measured numbers of
/// strings with enough shots, listed with their shots; groups carry GMP's figures; measured against the model is the
/// offset (GMP's Chrono vs Sim) over the dated strings, whole range and per month; reading writes nothing; a late
/// result is dropped; the PDF holds every section; the words are in all 27 languages.</summary>
[Collection("Language")]
public class Round58SeasonTests
{
    static int _copies;
    static readonly DateTime From = new(2026, 1, 1), To = new(2026, 12, 6);
    static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    static readonly Lazy<string> Measured = new(() => Directory.GetFiles(GmpLoads.Folder, "*.grtload")
        .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
        .First(n => ChronoSim.Usable(Measurements.Sheets(GrtLoadFile.Open(GmpLoads.Path_(n!))).SelectMany(s => s.Charges).ToList()))!);

    static string CopyOf(string example)
    {
        string path = Path.Combine(TestHome.NewFolder("season-load"), $"season load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return path;
    }

    static InsightSource SourceOf(string path)
    {
        var doc = GrtLoadFile.Open(path);
        return new(LoadLinks.Of(path, LoadLinks.IdentityOf(doc, path)), doc);
    }

    static double MatchedMass(InsightSource src, Settings settings)
    {
        var snap = src.Doc.Snapshot();
        foreach (var s in MeasuredSpread.Strings(src.Doc).Where(s => s.MassKg > 0))
            if (ChronoSim.Compute(snap, settings, LotOffsets.ChargesOf(src.Doc, [s])).Rows.FirstOrDefault() is { SimMs: not null })
                return s.MassKg;
        Assert.Fail("no matched string");
        return 0;
    }

    static RangeDay Day(LoadLink link, string date) => new() { Id = RangeDays.NewId(), Date = date, AirTempC = 15, HumidityPct = 40, Load = link };

    static double[] Shots(double mean, int n) => Enumerable.Range(0, n).Select(i => mean + (i % 2 == 0 ? 1.5 : -1.5) + i * 0.1).ToArray();

    static readonly double[][] Strings =
    [
        Shots(800, 5),                      // 0: March
        [790, 800, 810, 805, 795],          // 1: March, wide
        [800, 800.1, 800.2, 800.3],         // 2: March, four shots: lowest SD but too few to list
        Shots(805, 6),                      // 3: April
        [810, 810.1, 810.2, 810.3, 810.4],  // 4: 2025, outside the dates
    ];
    static readonly int[] DayOfString = [0, 0, 0, 1, 2];

    static ShotGroupSheet Groups(string title, double distanceM, params (string Name, (double R, double U)[] Hits)[] groups)
    {
        var sheet = ShotGroups.NewSheet(title, groups[0].Name, distanceM);
        var list = new List<ShotGroup>();
        foreach (var (name, hits) in groups)
        {
            var g = new ShotGroup(name);
            foreach (var (r, u) in hits) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
            list.Add(g);
        }
        return sheet with { Groups = list };
    }

    static readonly (double, double)[] Box = [(0, 0), (4, 0), (0, 3), (4, 3)];

    /// <summary>A copy of a GMP example with five strings on a "Season" sheet, each picked to a range day (two in 2026, one
    /// in 2025), and a group sheet with a small, a large and a two-hit group.</summary>
    sealed class Records
    {
        public readonly Settings Settings = new();
        public readonly string Path;
        public readonly InsightSource Src;
        public readonly RangeDayFile Days = new();
        public readonly StringDaysFile Picks = new();
        public InsightFiles Files => new(Days, Picks, null, null, null);
        public List<MeasuredString> Mine => MeasuredSpread.Strings(Src.Doc).Where(s => s.Sheet == "Season").ToList();

        public Records()
        {
            Path = CopyOf(Measured.Value);
            var src = SourceOf(Path);
            double mass = MatchedMass(src, Settings);
            long id = Measurements.NewSheet(src.Doc, "Season");
            foreach (var ms in Strings)
            {
                int c = Measurements.AddCharge(src.Doc, id);
                Assert.True(Measurements.SetChargeMass(src.Doc, id, c, mass));
                Assert.True(Measurements.AddShots(src.Doc, id, c, ms.Select(v => (v, (double?)null)).ToList()));
            }
            ShotGroups.Add(src.Doc, Groups("Targets", 100, ("Small", Box), ("Large", Box.Select(b => (b.Item1 * 3, b.Item2 * 3)).ToArray()),
                ("Two", [(0, 0), (1, 1)])));
            GrtLoadFile.Save(src.Doc, Path);
            Src = SourceOf(Path);
            Days.Days.AddRange([Day(Src.Link, "2026-03-14"), Day(Src.Link, "2026-04-18"), Day(Src.Link, "2025-06-01")]);
            var mine = Mine;
            Assert.Equal(5, mine.Count);
            for (int i = 0; i < mine.Count; i++)
                StringDays.Pick(Picks, Src.Link, mine[i].Sheet, mine[i].TitleIndex, mine[i].Charge, mine[i].MassKg, Days.Days[DayOfString[i]].Id);
        }
    }

    // ── measured strings and the model ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Measured_against_the_model_is_round_36s_offset_over_the_dated_strings_whole_range_and_each_month()
    {
        var rec = new Records();
        var files = SeasonFiles.None with { Insight = rec.Files };
        var result = Season.Compute([rec.Src], rec.Settings, files, From, To, Ct);

        var mine = rec.Mine;
        var all = Insights.StringsOf([rec.Src], rec.Settings, rec.Files, Ct).Where(o => o.String.Sheet == "Season").ToList();
        Assert.Equal(5, all.Count);
        string SheetDate(InsightString o) => rec.Days.Days[DayOfString[mine.FindIndex(m => m.Charge == o.String.Charge)]].Date;
        var inside = all.Where(o => SheetDate(o).StartsWith("2026", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, inside.Count);

        void Same(Insight? want, Insight? got)
        {
            Assert.NotNull(want);
            Assert.NotNull(got);
            Assert.Equal(want!.Value, got!.Value);
            Assert.Equal((want.Strings, want.Shots, want.Low, want.High, want.Verdict), (got.Strings, got.Shots, got.Low, got.High, got.Verdict));
        }
        Same(Insights.Offset(InsightKind.Powder, "", inside), result.Model.All);
        Assert.Equal(["2026-03", "2026-04"], result.Model.Months.Select(m => m.Month));
        Same(Insights.Offset(InsightKind.Powder, "2026-03", inside.Where(o => SheetDate(o).StartsWith("2026-03", StringComparison.Ordinal)).ToList()),
            result.Model.Months[0].Offset);
        Same(Insights.Offset(InsightKind.Powder, "2026-04", inside.Where(o => SheetDate(o).StartsWith("2026-04", StringComparison.Ordinal)).ToList()),
            result.Model.Months[1].Offset);
        Assert.Equal(0, result.Model.NoModel);

        // the example's own strings carry no day: counted as undated, never in the dates
        int others = MeasuredSpread.Strings(rec.Src.Doc).Count - 5;
        Assert.Equal((4, others, 1), (result.Strings, result.UndatedStrings, result.LoadsRead));
        Assert.Equal(SeasonModel.None, Season.ModelOf([]));
    }

    [Fact]
    public void The_lowest_SD_and_ES_are_measured_strings_with_enough_shots_listed_with_their_shots()
    {
        var rec = new Records();
        var result = Season.Compute([rec.Src], rec.Settings, SeasonFiles.None with { Insight = rec.Files }, From, To, Ct);
        var mine = rec.Mine;
        // the four-shot string has the lowest SD of all but is never listed; the 2025 string is outside the dates
        Assert.True(mine[2].Spread.SdMs < mine.Take(2).Append(mine[3]).Min(s => s.Spread.SdMs));
        var listed = new[] { mine[0], mine[1], mine[3] };
        Assert.Equal(listed.OrderBy(s => s.Spread.SdMs).Select(s => s.Spread.SdMs), result.LowestSd.Select(s => s.SdMs));
        Assert.Equal(listed.OrderBy(s => s.Spread.EsMs).Select(s => s.Spread.EsMs), result.LowestEs.Select(s => s.EsMs));
        Assert.All(result.LowestSd.Concat(result.LowestEs), s => Assert.True(s.Shots >= Season.MinShots));
        Assert.DoesNotContain(result.LowestSd, s => s.Shots == 4 || s.Date.StartsWith("2025", StringComparison.Ordinal));

        var sheet = Measurements.Sheets(rec.Src.Doc).Single(s => s.Title == "Season");
        foreach (var s in result.LowestSd)
        {
            var m = mine.Single(x => x.Spread.SdMs == s.SdMs);
            Assert.Equal(ShotStats.Velocities(sheet.Charges[m.Charge]), s.Velocities);
            Assert.Equal((m.Spread.MeanMs, m.Spread.EsMs, m.Spread.Shots, m.MassKg), (s.MeanMs, s.EsMs, s.Shots, s.MassKg));
            Assert.Equal(rec.Days.Days[DayOfString[mine.IndexOf(m)]].Date, s.Date);
        }
        Assert.Equal(Strings[1], result.LowestEs[^1].Velocities);
    }

    // ── groups ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_smallest_groups_carry_GMPs_figures_dated_by_their_loads_range_days_and_an_undated_load_is_counted()
    {
        var rec = new Records();
        var bare = SourceOf(CopyOf(GmpLoads.Examples[0]));
        ShotGroups.Add(bare.Doc, Groups("Bare", 100, ("Lone", Box)));
        var (groups, undated) = Season.GroupsOf([rec.Src, bare], rec.Days, From, To, Ct);
        Assert.Equal(1, undated);
        Assert.Equal(["Small", "Large"], groups.Select(g => g.Group));   // the two-hit group is never compared
        var sheet = ShotGroups.Sheets(rec.Src.Doc).Single(s => s.Title == "Targets").Sheet;
        foreach (var g in groups)
        {
            var fig = ShotGroups.Figures(sheet, sheet.Groups.Single(x => x.Name == g.Group))!;
            Assert.Equal((fig.Count, fig.EsMm, fig.MeanRadiusMm, fig.DistanceM), (g.Shots, g.EsMm, g.MeanRadiusMm, g.DistanceM));
            Assert.Equal(ShotGroupUnits.Mil(fig.EsMm, fig.DistanceM), g.EsMil);
            Assert.Equal("2026-04-18", g.Date);   // the latest range day of the load inside the dates
        }
        Assert.Equal(5, groups[0].EsMm, 6);
        // a load whose range days are all outside the dates gives none
        Assert.Empty(Season.GroupsOf([rec.Src], rec.Days, new DateTime(2024, 1, 1), new DateTime(2024, 12, 31), Ct).Groups);

        var result = Season.Compute([rec.Src, bare], rec.Settings, SeasonFiles.None with { Insight = rec.Files }, From, To, Ct);
        Assert.Equal((2, 1), (result.Groups, result.UndatedGroups));
        Assert.Equal("Small", result.SmallestGroups[0].Group);
    }

    // ── barrels and matches ────────────────────────────────────────────────────────────────────────────────────

    static RifleFile RifleLog()
    {
        BarrelEvent Ev(string kind, string date, int? rounds = null) => new() { Id = Guid.NewGuid().ToString("N"), Kind = kind, Date = date, Rounds = rounds };
        var b1 = new Barrel { Id = "b1", Name = " Bartlein ", RoundsBefore = 100 };
        b1.Events.AddRange([Ev(BarrelEvent.Fired, "2025-12-20", 50), Ev(BarrelEvent.Fired, "2026-02-01", 20), Ev(BarrelEvent.Cleaned, "2026-03-01"),
            Ev(BarrelEvent.Fired, "2026-05-01", 30), Ev(BarrelEvent.Fired, "2027-01-01", 10), Ev(BarrelEvent.Fired, "someday", 5),
            Ev(BarrelEvent.Cleaned, "2025-01-01")]);
        var b2 = new Barrel { Id = "b2", Name = "Old", RoundsBefore = 900 };
        b2.Events.Add(Ev(BarrelEvent.Fired, "2024-06-01", 40));
        var f = new RifleFile();
        f.Rifles.Add(new Rifle { Id = "r1", Name = "Match rifle", Barrels = [b1, b2] });
        return f;
    }

    [Fact]
    public void A_barrels_rounds_are_the_barrel_logs_own_counts_and_matches_count_by_rifle_name()
    {
        var f = RifleLog();
        var b1 = f.Rifles[0].Barrels[0];
        var row = Assert.Single(Season.Barrels(f, From, To));   // the old barrel fired nothing in the dates
        Assert.Equal(new SeasonBarrel("r1", "Match rifle", "b1", "Bartlein", RifleStore.RoundsAt(b1, From.AddDays(-1)), RifleStore.RoundsAt(b1, To), 50, 1), row);
        Assert.Equal((155, 205), (row.AtStart, row.AtEnd));
        Assert.Empty(Season.Barrels(null, From, To));

        var m = new MatchFile();
        m.Matches.AddRange([
            new MatchEntry { Id = "1", Date = "2026-03-01", Rifle = "Match rifle", RoundsFired = 20 },
            new MatchEntry { Id = "2", Date = "2026-06-01", Rifle = "match RIFLE ", RoundsFired = 30 },
            new MatchEntry { Id = "3", Date = "2025-05-01", Rifle = "Match rifle", RoundsFired = 10 },
            new MatchEntry { Id = "4", Date = "2026-07-01", Rifle = "", RoundsFired = 15 },
            new MatchEntry { Id = "5", Date = "bad", Rifle = "Match rifle", RoundsFired = 15 }]);
        var (count, rifles) = Season.MatchRounds(m, From, To);
        Assert.Equal(3, count);
        Assert.Equal([new SeasonMatchRifle("Match rifle", 2, 50)], rifles);
    }

    // ── cost ───────────────────────────────────────────────────────────────────────────────────────────────────

    static StockFile StockLog(bool bulletPriced)
    {
        var f = new StockFile { Schema = StockStore.Schema };
        f.Items.AddRange([
            new StockItem { Id = "pw", Kind = StockItem.Powder, Name = "Powder A", OnHand = 1, PackPrice = 52.99m, PackSize = UnitCatalog.Pound.ToBase(1) },
            new StockItem { Id = "pr", Kind = StockItem.Primer, Name = "Primer B", OnHand = 1000, PackPrice = 109.99m, PackSize = 1000 },
            new StockItem { Id = "bu", Kind = StockItem.Bullet, Name = "Bullet C", OnHand = 100, PackPrice = bulletPriced ? 54.99m : null, PackSize = 100 }]);
        StockUse Use(string id, string date, int rounds) => new()
        {
            Id = id, Date = date, Rounds = rounds, Load = "a",
            Taken = [new StockTaken { Item = "pw", Kind = StockItem.Powder, Name = "Powder A", Amount = rounds * 0.0028 },
                new StockTaken { Item = "pr", Kind = StockItem.Primer, Name = "Primer B", Amount = rounds },
                new StockTaken { Item = "bu", Kind = StockItem.Bullet, Name = "Bullet C", Amount = rounds }],
        };
        f.Log.AddRange([Use("u1", "2026-02-10", 20), Use("u2", "2026-06-10", 30), Use("u3", "2025-06-10", 40)]);
        return f;
    }

    [Fact]
    public void The_cost_is_round_74s_spent_to_the_cent_with_the_parts_added_up_and_no_figure_without_prices()
    {
        var f = StockLog(true);
        var cost = Season.CostOf(SeasonFiles.None with { Stock = f }, From, To, _ => 0)!;
        var spent = Cost.Spent(f, From, To);
        Assert.Equal((spent.Total, spent.Rounds), (cost.Spent.Total, cost.Spent.Rounds));
        Assert.Equal(50, cost.Spent.Rounds);
        Assert.Equal(spent.Total / 50, cost.PerRound);
        Assert.Equal([StockItem.Powder, StockItem.Primer, StockItem.Bullet], cost.Parts.Select(p => p.Kind));
        Assert.Equal(50 * 0.0028, cost.Parts[0].Amount, 9);
        Assert.Equal(new SeasonPart(StockItem.Primer, "Primer B", 50, 2), cost.Parts[1]);
        Assert.Equal(0, cost.Matches.Rounds);

        var unpriced = Season.CostOf(SeasonFiles.None with { Stock = StockLog(false) }, From, To, _ => 0)!;
        Assert.Null(unpriced.PerRound);
        Assert.Contains("Bullet C", unpriced.Spent.Unpriced);
        Assert.Null(Season.CostOf(SeasonFiles.None, From, To, _ => 0));
    }

    // ── loads developed and kept ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Workups_started_in_the_dates_count_with_the_kept_ones_and_loads_saved_count_their_saves()
    {
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("6.5 Test", "B", "P", "a"));
        var other = LoadLinks.Of("/loads/b.grtload", new LoadIdentity("6.5 Test", "B", "P", "b"));
        WorkupString Str(params double?[] v) => new() { Id = Guid.NewGuid().ToString("N"), MassKg = 0.0028, Shots = v.Select(x => new WorkupShot { VelocityMs = x }).ToList() };
        var wf = new WorkupFile();
        wf.Workups.AddRange([
            new Workup { Id = "w1", Name = "Ladder", Created = "2026-04-02", Load = link, Strings = [Str(800, 805, null), Str(810, 812, 815)], PickedKg = 0.0029 },
            new Workup { Id = "w2", Name = "", Created = "2026-05-02", Load = other, Strings = [Str(800)] },
            new Workup { Id = "w3", Name = "Old", Created = "2025-05-02", Load = link, PickedKg = 0.003 }]);
        LoadVersion V(string saved, string how = LoadHistory.HowSaved) => new() { Id = Guid.NewGuid().ToString("N"), Saved = saved, How = how };
        var hf = new HistoryFile();
        hf.Loads.AddRange([
            new LoadVersions { Load = link, Versions = [V("2026-03-10T12:00:00Z"), V("2026-04-10T12:00:00Z"), V("2026-05-10T12:00:00Z", LoadHistory.HowOpened)] },
            new LoadVersions { Load = other, Versions = [V("2025-03-10T12:00:00Z"), V("2026-08-10T12:00:00Z")] },
            new LoadVersions { Load = other, Versions = [V("2025-03-10T12:00:00Z")] }]);
        var loads = Season.LoadsOf(SeasonFiles.None with { Workups = wf, History = hf }, From, To);
        Assert.Equal(["w1:Ladder", "w2:"], loads.Workups.Select(w => (w.Created == "2026-04-02" ? "w1:" : "w2:") + w.Name));
        Assert.Equal((2, 5, 0.0029), (loads.Workups[0].Steps, loads.Workups[0].Shots, loads.Workups[0].PickedKg));
        Assert.Equal(1, loads.Kept);
        Assert.Equal(2, loads.Saved.Count);
        Assert.Equal((2, true, "2026-04-10"), (loads.Saved[0].Saves, loads.Saved[0].New, loads.Saved[0].Last));
        Assert.Equal((1, false), (loads.Saved[1].Saves, loads.Saved[1].New));
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly SeasonViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("season-store"));
        public readonly List<string> Said = [], Problems = [];
        public readonly Records Rec = new();
        public Sheet()
        {
            Loc.Use("en");
            Store.Write(RangeDays.Kind, Rec.Days);
            Store.Write(StringDays.Kind, Rec.Picks);
            Store.Write(RifleStore.Kind, RifleLog());
            Store.Write(StockStore.Kind, StockLog(true));
            Vm.Store = () => Store;
            Vm.LoadPaths = () => [Rec.Path, System.IO.Path.Combine(TestHome.NewFolder("season-gone"), "gone.grtload")];
            Vm.Today = () => To;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
        }
    }

    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void Reading_the_summary_writes_nothing_and_shows_every_section()
    {
        var sheet = new Sheet();
        var before = Directory.GetFiles(sheet.Store.Folder).Append(sheet.Rec.Path).ToDictionary(f => f, Hash);
        var vm = sheet.Vm;
        vm.Open(UnitSet.Metric);
        Assert.False(vm.Running);
        Assert.NotNull(vm.Result);
        Assert.Equal(before, Directory.GetFiles(sheet.Store.Folder).Append(sheet.Rec.Path).ToDictionary(f => f, Hash));
        Assert.Empty(sheet.Problems);

        Assert.Equal((new DateTime(2026, 1, 1), To), (vm.Result!.From, vm.Result.To));   // this year so far
        Assert.Equal(8, vm.Sections.Count);
        Assert.Equal(new[] { "Season.RiflesCaps", "Season.CostCaps", "Season.LoadsCaps", "Season.SavedCaps", "Season.SdCaps", "Season.EsCaps", "Season.GroupsCaps",
            "Season.ModelCaps" }.Select(Loc.T), vm.Sections.Select(s => s.Heading));
        Assert.Equal(4, vm.Result.Strings);
        Assert.Contains(Loc.F("Season.UnreadCount", 1), vm.Summary);
        Assert.Equal(vm.Summary, sheet.Said[^1]);
        var sd = vm.Sections[4];
        Assert.Equal(3, sd.Rows.Count);
        Assert.All(sd.Rows, r => Assert.StartsWith(Loc.F("Season.ShotsLine", "m/s", "")[..6], r.Line));
        Assert.Equal(Format.Number(50, 0), vm.Sections[0].Rows.Single().Cells[1]);
        Assert.Contains(vm.Sections[1].Lines, l => l.StartsWith(Loc.F("Season.PerRound", "")[..5], StringComparison.Ordinal));
        Assert.Equal(2, vm.Sections[6].Rows.Count);
        Assert.Equal(3, vm.Sections[7].Rows.Count);   // March, April, the whole range

        // last year: the 2025 string and nothing else
        vm.LastYearCommand.Execute(null);
        Assert.Equal((new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)), (vm.Result!.From, vm.Result.To));
        Assert.Equal(1, vm.Result.Strings);
        Assert.Equal("2025-06-01", Assert.Single(vm.Result.LowestSd).Date);
        Assert.Equal(50, Assert.Single(vm.Result.Barrels).Fired);   // the December 2025 firing
    }

    [Fact]
    public void A_date_that_does_not_read_or_a_range_too_long_is_said_and_nothing_is_read()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.Open(UnitSet.Metric);
        var first = vm.Result;
        vm.FromText = "not a day";
        vm.RefreshCommand.Execute(null);
        Assert.Equal(Loc.F("Season.BadDate", EntryDates.Example(Loc.Culture)), vm.DateNote);
        Assert.Equal(vm.DateNote, sheet.Said[^1]);
        Assert.Same(first, vm.Result);
        vm.FromText = EntryDates.Show("2026-12-31", Loc.Culture);
        vm.RefreshCommand.Execute(null);
        Assert.Equal(Loc.T("Season.BadRange"), vm.DateNote);
        vm.FromText = EntryDates.Show("2000-01-01", Loc.Culture);
        vm.RefreshCommand.Execute(null);
        Assert.Equal(Loc.T("Season.BadRange"), vm.DateNote);
        vm.ThisYearCommand.Execute(null);
        Assert.Equal("", vm.DateNote);
        Assert.NotSame(first, vm.Result);
    }

    [Fact]
    public async Task A_late_result_after_the_sheet_closed_is_dropped_and_a_cancel_says_so()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        var tcs = new TaskCompletionSource<SeasonResult>();
        Func<SeasonResult>? held = null;
        vm.RunWork = work => { held = work; return tcs.Task; };
        vm.IsOpen = true;
        vm.FromText = EntryDates.Show("2026-01-01", Loc.Culture);
        vm.ToText = EntryDates.Show("2026-12-06", Loc.Culture);
        var reading = vm.Read();
        Assert.True(vm.Running);
        var late = held!();
        Assert.Equal(4, late.Strings);
        vm.Close();
        tcs.SetResult(late);
        await reading;
        Assert.Null(vm.Result);
        Assert.Empty(vm.Sections);
        Assert.False(vm.Running);

        tcs = new TaskCompletionSource<SeasonResult>();
        vm.IsOpen = true;
        reading = vm.Read();
        vm.Cancel();
        tcs.SetCanceled(Ct);
        await reading;
        Assert.Null(vm.Result);
        Assert.Equal(Loc.T("Season.Cancelled"), vm.Note);
        Assert.False(vm.Running);
    }

    [Fact]
    public void The_PDF_holds_every_section_and_the_shots_and_fits_its_pages()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.Null(vm.Sheet());
        vm.Open(UnitSet.Imperial);
        var card = vm.Sheet()!;
        Assert.Equal(8, card.Sections.Count);
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var (bottoms, height) = SeasonPdf.PageFit(card, paper);
            Assert.NotEmpty(bottoms);
            foreach (var b in bottoms) Assert.True(b <= height - SeasonPdf.FooterRoom + 1e-6, $"{paper}: {b} of {height}");
            var texts = SeasonPdf.PageTexts(card, paper);
            foreach (var s in card.Sections)
                Assert.Contains(texts, t => t.Contains(s.Heading, StringComparison.OrdinalIgnoreCase));
            var shots = card.Sections[4].Rows[0].Line;
            Assert.Contains(texts, t => t.Contains(shots[..Math.Min(20, shots.Length)]));
            Assert.Contains(texts, t => t.Contains(Loc.T("Season.NotAdvice")[..20]));
            Assert.DoesNotContain(texts, t => t.Contains("GRT"));
            var pdf = SeasonPdf.ToBytes(card, paper);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        }
        string path = System.IO.Path.Combine(TestHome.NewFolder("season-pdf"), "season.pdf");
        SeasonPdf.Write(card, path, CardPaper.A4);
        Assert.True(new FileInfo(path).Length > 1000);
    }

    // ── words ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_words_are_in_all_27_languages_with_the_same_holes_and_say_no_advice()
    {
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "Lang");
        if (!Directory.Exists(dir)) dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../../src/Ogive/Lang"));
        var en = JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "en.json")))!.AsObject();
        var keys = en.Select(p => p.Key).Where(k => k.StartsWith("Season.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count > 100);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (var k in keys)
            {
                Assert.True(lang.ContainsKey(k), $"{System.IO.Path.GetFileName(file)}: {k}");
                string v = (string)lang[k]!, e = (string)en[k]!;
                Assert.False(string.IsNullOrWhiteSpace(v), $"{System.IO.Path.GetFileName(file)}: {k}");
                Assert.Equal(Holes(e), Holes(v));
            }
        }
        foreach (var k in keys)
        {
            string v = ((string)en[k]!).ToLowerInvariant();
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "grt", "cup" })
                Assert.DoesNotMatch($@"\b{word}", v);
        }
        static string Holes(string s) => string.Join(",", Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
    }
}
