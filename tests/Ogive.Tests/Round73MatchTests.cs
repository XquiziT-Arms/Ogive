using System.Text.Json.Nodes;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Match;
using Xunit;

namespace Ogive.Tests;

/// <summary>The match log in matches.json. Matches (date, place, discipline, conditions as typed,
/// rifle, ammo lot, rounds fired, score, stages, misses by cause) and the ammo lots they were shot with, with each lot's
/// results across its matches. No scoring rules: scores are text, never added up. Nothing is sent anywhere.</summary>
public sealed class Round73MatchTests
{
    static readonly DateOnly Day = new(2026, 12, 6);
    static int _copies;

    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("match-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot().Save(path);
        return LoadSession.Open(path);
    }

    sealed class Sheet
    {
        public readonly MatchViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("match-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public BrassFile? Brass;
        public Sheet(UnitSet? units = null)
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.BrassData = () => Brass;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PickFolder = _ => Task.FromResult<string?>(null);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public MatchEntry Selected => MatchLog.Find(Vm.Data!, Vm.SelectedId)!;
        public AmmoLot SelectedLot => MatchLog.FindLot(Vm.Data!, Vm.SelectedLotId)!;
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_file_round_trips_keeps_unknown_fields_and_is_tidied_on_read()
    {
        var store = new SideStore(TestHome.NewFolder("match-file"));
        string file = store.PathOf(MatchLog.Name);
        File.WriteAllText(file, """
            { "schema": 1, "newer": { "x": 1 },
              "lots": [
                { "id": "L", "name": "Lot A", "loaded": "2026-03-01", "rounds": 200, "brassLot": "b1", "extra": true,
                  "load": { "path": "/x/y.grtload", "caliber": "c", "bullet": "b", "powder": "p", "fileName": "y", "fingerprint": "f" } },
                { "id": "L", "rounds": -5, "load": { "path": "" } },
                null
              ],
              "matches": [
                { "id": "a", "date": "2026-11-30", "place": "P", "discipline": "F-Class", "rifle": "R1", "ammoLot": "L", "roundsFired": 66,
                  "airTempC": 12.5, "humidityPct": 40, "windSpeedMs": 2, "windFromDeg": -45, "score": "592-38X", "relay": 3,
                  "stages": [ { "id": "s", "name": "300 m", "missWind": 2, "missMe": 1, "missAmmo": 0, "flag": "x" }, { "id": "s", "missMe": -1, "missAmmo": 100000 }, null ] },
                { "id": "a", "ammoLot": "gone", "roundsFired": 2000000, "airTempC": 150, "humidityPct": 101, "windSpeedMs": -1, "windFromDeg": 400 },
                null
              ] }
            """);
        var book = MatchLog.Open(store);
        Assert.Equal(SideProblem.None, book.Problem);
        var f = book.Data;
        Assert.Equal(2, f.Lots.Count);
        Assert.NotEqual("L", f.Lots[1].Id);
        Assert.Null(f.Lots[1].Rounds);
        Assert.Null(f.Lots[1].Load);
        Assert.Equal(2, f.Matches.Count);
        var a = f.Matches[0];
        Assert.Equal(("L", 66, 12.5, 40.0, 2.0, -45.0, "592-38X"), (a.AmmoLot, a.RoundsFired!.Value, a.AirTempC!.Value, a.HumidityPct!.Value, a.WindSpeedMs!.Value, a.WindFromDeg!.Value, a.Score));
        Assert.Equal(2, a.Stages.Count);
        Assert.NotEqual(a.Stages[0].Id, a.Stages[1].Id);
        Assert.Equal((0, 0), (a.Stages[1].MissMe, a.Stages[1].MissAmmo));
        var b = f.Matches[1];
        Assert.NotEqual("a", b.Id);
        Assert.Equal("", b.AmmoLot);   // a lot not in the file is let go
        Assert.True(b.RoundsFired is null && b.AirTempC is null && b.HumidityPct is null && b.WindSpeedMs is null && b.WindFromDeg is null);
        // a change writes the unknown fields back, at every level
        Assert.True(book.Change(x => x.Matches[0].Place = "Q", out _));
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, (int)json["newer"]!["x"]!);
        Assert.Equal(3, (int)json["matches"]![0]!["relay"]!);
        Assert.Equal("x", (string?)json["matches"]![0]!["stages"]![0]!["flag"]);
        Assert.True((bool)json["lots"]![0]!["extra"]!);
        Assert.Equal("Q", (string?)json["matches"]![0]!["place"]);
        Assert.True(File.Exists(SideStore.BakOf(file)));
        Assert.Null(json["matches"]![1]!["airTempC"]);   // a number never typed is not written
    }

    [Fact]
    public void Matches_and_lots_are_newest_first_and_a_text_date_is_kept_as_typed()
    {
        var f = new MatchFile();
        f.Matches.Add(new MatchEntry { Id = "1", Date = "2026-10-01" });
        f.Matches.Add(new MatchEntry { Id = "2", Date = "last spring" });
        f.Matches.Add(new MatchEntry { Id = "3", Date = "2026-11-01" });
        Assert.Equal(["3", "1", "2"], MatchLog.Ordered(f).Select(m => m.Id));
        f.Lots.Add(new AmmoLot { Id = "a", Loaded = "2026-01-01" });
        f.Lots.Add(new AmmoLot { Id = "b", Loaded = "2026-05-01" });
        Assert.Equal(["b", "a"], MatchLog.OrderedLots(f).Select(l => l.Id));
        var sheet = new Sheet();
        sheet.Vm.NewMatch();
        Assert.Equal("2026-12-06", sheet.Selected.Date);
        sheet.Vm.DateText = "not a date";
        Assert.True(sheet.Vm.DateBad);
        Assert.False(sheet.Vm.Commit());
        Assert.Equal("2026-12-06", sheet.Selected.Date);
        sheet.Vm.DateText = EntryDates.Show("2026-07-04", Loc.Culture);
        Assert.True(sheet.Vm.Commit());
        Assert.Equal("2026-07-04", sheet.Selected.Date);
    }

    // ── what the log adds up ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_lots_results_add_up_its_matches_and_what_is_left_is_never_below_0()
    {
        var f = new MatchFile();
        f.Lots.Add(new AmmoLot { Id = "L", Rounds = 100 });
        f.Lots.Add(new AmmoLot { Id = "U" });
        f.Matches.Add(new MatchEntry { Id = "1", Date = "2026-10-01", AmmoLot = "L", RoundsFired = 60, Score = "590",
            Stages = [new MatchStage { Id = "s", MissWind = 2, MissMe = 1 }, new MatchStage { Id = "t", MissAmmo = 3 }] });
        f.Matches.Add(new MatchEntry { Id = "2", Date = "2026-11-01", AmmoLot = "L", RoundsFired = 30, Score = "not a number" });
        f.Matches.Add(new MatchEntry { Id = "3", Date = "2026-11-02", AmmoLot = "", RoundsFired = 500 });
        f.Matches.Add(new MatchEntry { Id = "4", AmmoLot = "U" });
        var r = MatchLog.ResultOf(f, "L");
        Assert.Equal((2, 90, (int?)10, 2, 1, 3), (r.Matches, r.Fired, r.Left, r.MissWind, r.MissMe, r.MissAmmo));
        Assert.Equal(["2", "1"], r.Shot.Select(m => m.Id));
        f.Matches.Add(new MatchEntry { Id = "5", AmmoLot = "L", RoundsFired = 40 });
        Assert.Equal(0, MatchLog.ResultOf(f, "L").Left);
        var u = MatchLog.ResultOf(f, "U");
        Assert.Equal((1, 0), (u.Matches, u.Fired));
        Assert.Null(u.Left);   // the rounds loaded were not typed
        Assert.Equal(0, MatchLog.ResultOf(f, "").Matches);   // matches with no lot are no lot's
        Assert.Equal((2, 1, 3), MatchLog.Misses(f.Matches[0]));
    }

    [Fact]
    public void Rounds_fired_add_up_by_rifle_as_typed_ignoring_case_and_spaces()
    {
        var f = new MatchFile();
        f.Matches.Add(new MatchEntry { Id = "1", Rifle = "Savage 6.5", RoundsFired = 60 });
        f.Matches.Add(new MatchEntry { Id = "2", Rifle = " savage 6.5 ", RoundsFired = 40 });
        f.Matches.Add(new MatchEntry { Id = "3", Rifle = "Other", RoundsFired = null });
        f.Matches.Add(new MatchEntry { Id = "4", Rifle = "", RoundsFired = 5 });
        var by = MatchLog.RoundsByRifle(f);
        Assert.Equal([("Other", 0), ("Savage 6.5", 100)], by);
        var sheet = new Sheet();
        sheet.Vm.NewMatch();
        sheet.Vm.Rifle = "R";
        sheet.Vm.RoundsText = "60";
        sheet.Vm.Commit();
        sheet.Vm.NewMatch();   // takes the newest match's rifle
        Assert.Equal("R", sheet.Selected.Rifle);
        sheet.Vm.RoundsText = "20";
        sheet.Vm.Commit();
        Assert.Equal(Loc.F("Match.RifleRounds", Format.Number(80, 0)), sheet.Vm.RifleRounds);
        sheet.Vm.RoundsText = "-1";
        Assert.True(sheet.Vm.RoundsBad);
        sheet.Vm.RoundsText = "1.5";
        Assert.True(sheet.Vm.RoundsBad);
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Boxes_commit_as_one_undo_step_through_the_units_and_untouched_values_do_not_drift()
    {
        var sheet = new Sheet(UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewMatch();
        vm.Place = "Club";
        vm.Discipline = "F-Class";
        vm.Score = "592-38X";
        vm.AirText = Format.Number(50, 1);   // °F
        vm.WindText = Format.Number(10, 1);  // mph
        vm.HumidityText = "40";
        vm.FromText = "270";
        vm.ConditionsNote = "mirage\r\nboiling";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var m = sheet.Selected;
        Assert.Equal(10.0, m.AirTempC!.Value, 9);
        Assert.Equal(4.4704, m.WindSpeedMs!.Value, 9);
        Assert.Equal((40.0, 270.0, "mirage\nboiling"), (m.HumidityPct!.Value, m.WindFromDeg!.Value, m.ConditionsNote));
        vm.Place = "Club 2";
        vm.Commit();
        vm.Undo();
        Assert.Equal("Club", sheet.Selected.Place);
        vm.Undo();   // the boxes were one step
        Assert.Equal("", sheet.Selected.Place);
        Assert.Null(sheet.Selected.AirTempC);
        vm.Redo();
        Assert.Equal("Club", sheet.Selected.Place);
        Assert.Equal(10.0, sheet.Selected.AirTempC!.Value, 9);
        // a box that does not read keeps the sheet open and marked
        vm.HumidityText = "140";
        Assert.True(vm.HumidityBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.HumidityText = "";   // an emptied box clears
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Null(sheet.Selected.HumidityPct);
    }

    [Fact]
    public void Stages_keep_their_typed_score_and_notes_and_misses_by_cause_never_go_below_0()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewMatch();
        Assert.False(vm.HasStages);
        vm.AddStage();
        vm.AddStage();
        Assert.Equal(2, vm.Stages.Count);
        Assert.Equal(Loc.F("Match.StageNumber", Format.Number(2, 0)), vm.Stages[1].Heading);
        var s = vm.Stages[0];
        s.Name = "300 m";
        s.Score = "198-12X";
        s.Notes = "lost a 9 to a let-off";
        Assert.True(vm.HasDraft);
        s.WindUpCommand.Execute(null);   // commits the stage's boxes first
        vm.Stages[0].WindUpCommand.Execute(null);
        vm.Stages[0].MeUpCommand.Execute(null);
        vm.Stages[0].AmmoDownCommand.Execute(null);   // already 0
        vm.Stages[1].AmmoUpCommand.Execute(null);
        var st = sheet.Selected.Stages[0];
        Assert.Equal(("300 m", "198-12X", "lost a 9 to a let-off"), (st.Name, st.Score, st.Notes));
        Assert.Equal((2, 1, 0), (st.MissWind, st.MissMe, st.MissAmmo));
        Assert.Equal((2, 1, 1), MatchLog.Misses(sheet.Selected));
        Assert.Equal(Loc.F("Match.MissTotals", "2", "1", "1"), vm.MissText);
        Assert.Equal(Loc.F("Match.MissWindCount", "2"), vm.Stages[0].WindText);
        Assert.True(vm.Stages[0].HasWind);
        Assert.False(vm.Stages[0].HasAmmo);
        vm.Stages[0].WindDownCommand.Execute(null);
        Assert.Equal(1, sheet.Selected.Stages[0].MissWind);
        vm.Undo();
        Assert.Equal(2, sheet.Selected.Stages[0].MissWind);
        vm.Stages[1].RemoveCommand.Execute(null);
        Assert.Single(vm.Stages);
        Assert.Single(sheet.Selected.Stages);
        // the score is the user's text: nothing adds it up or checks it
        vm.Score = "4th of 31";
        vm.Commit();
        Assert.Equal("4th of 31", sheet.Selected.Score);
        Assert.Contains("4th of 31", vm.Matches[0].Detail);
    }

    [Fact]
    public void A_new_match_follows_the_last_and_deleting_a_match_or_a_lot_is_one_undo_step()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        Assert.True(vm.ShowLots);
        vm.LotName = "Lot A";
        vm.LotRoundsText = "100";
        vm.ShowMatchList();   // commits the lot
        Assert.Equal(("Lot A", (int?)100), (sheet.SelectedLot.Name, sheet.SelectedLot.Rounds));
        vm.NewMatch();
        Assert.Equal(Loc.T("Match.NoLotChosen"), vm.LotText);
        Assert.Equal(2, vm.LotChoices.Count);
        vm.ChooseLot(vm.LotChoices[1]);
        Assert.Equal(sheet.SelectedLot.Id, sheet.Selected.AmmoLot);
        Assert.Equal(Loc.F("Match.LotShot", "Lot A"), vm.LotText);
        vm.Discipline = "PRS";
        vm.Rifle = "R";
        vm.RoundsText = "60";
        vm.NewMatch();   // commits, and follows the last one
        Assert.Equal(2, vm.Matches.Count);
        Assert.Equal(("PRS", "R", sheet.SelectedLot.Id), (sheet.Selected.Discipline, sheet.Selected.Rifle, sheet.Selected.AmmoLot));
        Assert.Null(sheet.Selected.RoundsFired);
        vm.RoundsText = "30";
        vm.Commit();
        vm.ShowLotList();
        Assert.Equal(Loc.F("Match.ResultMatches", "2"), vm.ResultMatches);
        Assert.Equal(Loc.F("Match.ResultFired", "90"), vm.ResultFired);
        Assert.Equal(Loc.F("Match.ResultLeft", "10"), vm.ResultLeft);
        Assert.Equal(2, vm.LotMatches.Count);
        Assert.Equal(Loc.F("Match.LotRowDetail", "2", "90"), vm.Lots[0].Detail);
        // a lot's match opens on the match list
        string older = vm.LotMatches[1].Id;
        vm.OpenMatch(vm.LotMatches[1]);
        Assert.False(vm.ShowLots);
        Assert.Equal(older, vm.SelectedId);
        // deleting the lot lets go of it in its matches, and Undo brings both back
        vm.ShowLotList();
        vm.DeleteLot();
        Assert.Empty(vm.Lots);
        Assert.Contains(Loc.T("Match.LotDeleted"), sheet.Said);
        Assert.All(vm.Data!.Matches, m => Assert.Equal("", m.AmmoLot));
        vm.Undo();
        Assert.Single(vm.Lots);
        Assert.All(vm.Data!.Matches, m => Assert.Equal(sheet.SelectedLot.Id, m.AmmoLot));
        vm.ShowMatchList();
        vm.DeleteMatch();
        Assert.Single(vm.Matches);
        Assert.Contains(Loc.T("Match.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal(2, vm.Matches.Count);
        Assert.Equal(Loc.F("Match.MatchCount", "2"), vm.MatchCount);
        Assert.Equal(Loc.F("Match.LotCount", "1"), vm.LotCount);
    }

    [Fact]
    public void A_lot_links_the_open_load_and_a_brass_lot_by_id_and_neither_file_is_written()
    {
        var sheet = new Sheet { Load = OpenCopy(), Brass = new BrassFile { Lots = [new BrassLot { Id = "b1", Name = "Brass Q7" }, new BrassLot { Id = "b2" }] } };
        byte[] before = File.ReadAllBytes(sheet.Load.Path!);
        var vm = sheet.Vm;
        vm.NewLot();
        Assert.NotNull(sheet.SelectedLot.Load);   // a new lot takes the open load
        Assert.Equal(LinkState.Found, LoadLinks.Check(sheet.SelectedLot.Load!));
        Assert.Equal(Loc.T("Match.LoadFound"), vm.LoadStateText);
        Assert.False(vm.CanLinkOpenLoad);
        vm.UnlinkLoad();
        Assert.Null(sheet.SelectedLot.Load);
        Assert.Equal(Loc.T("Match.NoLoadLinked"), vm.LoadText);
        vm.LinkOpenLoad();
        Assert.Equal(sheet.Load!.Path, sheet.SelectedLot.Load!.Path);

        Assert.Equal(3, vm.BrassChoices.Count);
        Assert.Equal(Loc.T("Match.BrassPick"), vm.BrassText);
        Assert.Equal(Loc.T("Match.UnnamedBrass"), vm.BrassChoices[2].Title);
        vm.ChooseBrass(vm.BrassChoices[1]);
        Assert.Equal("b1", sheet.SelectedLot.BrassLot);
        Assert.Equal(Loc.F("Match.BrassLinked", "Brass Q7"), vm.BrassText);
        var json = JsonNode.Parse(File.ReadAllText(sheet.Store.PathOf(MatchLog.Name)))!;
        Assert.Equal("b1", (string?)json["lots"]![0]!["brassLot"]);
        Assert.DoesNotContain("Brass Q7", json.ToJsonString(), StringComparison.Ordinal);
        // the brass lot is gone on the Brass sheet: said, not shown by id, and kept
        sheet.Brass = new BrassFile();
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Match.BrassGone"), vm.BrassText);
        Assert.Equal("b1", sheet.SelectedLot.BrassLot);
        sheet.Brass = null;
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasBrassChoices);
        // the load moved: Find it again looks near it
        string moved = Path.Combine(TestHome.NewFolder("match-moved"), Path.GetFileName(sheet.Load.Path!));
        File.Move(sheet.Load.Path!, moved);
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Match.LoadMoved"), vm.LoadStateText);
        Assert.True(vm.CanFindLoad);
        Assert.Equal(before, File.ReadAllBytes(moved));
    }

    [Fact]
    public void A_units_change_shows_the_same_stored_value_in_the_new_unit()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewMatch();
        vm.AirText = Format.Number(20, 1);
        vm.Commit();
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal(Format.In(20, RangeDays.TemperatureUnit(UnitSet.Imperial), 1), vm.AirText);
        Assert.False(vm.HasDraft);
        Assert.Equal(20.0, sheet.Selected.AirTempC!.Value, 9);
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_match_log_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Match.Store = () => new SideStore(TestHome.NewFolder("shell-match"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Match.NewMatchAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Match.NewMatchAction")).Run();
        Assert.True(shell.Match.IsOpen);
        Assert.True(shell.Match.HasSelected);
        shell.Match.Place = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Match.IsOpen);
        Assert.Equal("typed, not left", shell.Match.Data!.Matches[0].Place);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Match.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Match.Title"));
    }

    [Fact]
    public void Every_key_exists_in_every_language_and_a_damaged_file_is_said()
    {
        Assert.True(Loc.Has("Store.Kind." + MatchLog.Name));
        foreach (var p in Enum.GetValues<SideProblem>().Where(p => p != SideProblem.None))
            Assert.False(string.IsNullOrWhiteSpace(SideBook<MatchFile>.NoticeFor(MatchLog.Name, p, "x.damaged")));
        var store = new SideStore(TestHome.NewFolder("match-damaged"));
        File.WriteAllText(store.PathOf(MatchLog.Name), "{ \"matches\": [ {\"id\": ");
        var problems = new List<string>();
        var vm = new MatchViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
        vm.Open(UnitSet.Metric);
        Assert.Single(problems);
        Assert.Equal(problems[0], vm.FileNote);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    [Fact]
    public void The_words_say_no_scoring_rules_no_upload_and_no_advice()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Lang");
        if (!Directory.Exists(dir)) dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Ogive/Lang"));
        var en = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "en.json")))!.AsObject();
        var keys = en.Select(p => p.Key).Where(k => k.StartsWith("Match.", StringComparison.Ordinal)).Append("Store.Kind.matches").ToList();
        Assert.True(keys.Count > 100);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var lang = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (var k in keys)
            {
                Assert.True(lang.ContainsKey(k), $"{Path.GetFileName(file)}: {k}");
                string v = (string)lang[k]!, e = (string)en[k]!;
                Assert.False(string.IsNullOrWhiteSpace(v), $"{Path.GetFileName(file)}: {k}");
                Assert.Equal(Holes(e), Holes(v));
            }
        }
        foreach (var k in keys)
        {
            string v = ((string)en[k]!).ToLowerInvariant();
            foreach (var word in new[] { "safe", "best", "recommended", "optimal", "grt", "cup" })
                Assert.DoesNotMatch($@"\b{word}\b", v);
        }
        static string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
    }
    // The match's rounds through the cost seam
    [Fact]
    public void A_match_shows_what_its_rounds_cost_at_the_prices_typed_in_Stock_and_nothing_without_prices()
    {
        using var load = OpenCopy();
        var link = LoadLinks.For(load)!;
        var store = new SideStore(TestHome.NewFolder("match-cost"));
        Assert.True(MatchLog.Open(store).Change(f =>
        {
            f.Lots.Add(new AmmoLot { Id = "L", Name = "Lot A", Load = link, BrassLot = "lot1" });
            f.Matches.Add(new MatchEntry { Id = "m", Date = "2026-12-06", Place = "Club", AmmoLot = "L", RoundsFired = 20 });
        }, out _));
        MatchViewModel Opened()
        {
            var vm = new MatchViewModel { Store = () => store, Today = () => Day };
            vm.Open(UnitSet.Metric);
            Assert.Equal("m", vm.SelectedId);
            return vm;
        }
        Assert.Equal("", Opened().MatchCost);   // no prices typed: no line, no made-up figure

        Assert.True(Ogive.Core.Store.Stock.Open(store).Change(f =>
        {
            f.Items.AddRange([
                new StockItem { Id = "pw", Kind = StockItem.Powder, Name = "pw", PackPrice = 50m, PackSize = 0.45 },
                new StockItem { Id = "pr", Kind = StockItem.Primer, Name = "pr", PackPrice = 100m, PackSize = 1000 },
                new StockItem { Id = "bu", Kind = StockItem.Bullet, Name = "bu", PackPrice = 50m, PackSize = 100 }]);
            f.Loads.Add(new StockLoad { Load = link, Powder = "pw", Primer = "pr", Bullet = "bu" });
        }, out _));
        double charge = Cost.ChargeOf(link.Path);
        Assert.True(charge > 0);
        var partial = Cost.OfShots(store.Read(Ogive.Core.Store.Stock.Kind).Data, null, [new ShotsFired("2026-12-06", link, charge, 20)]);
        Assert.False(partial.Complete);   // the brass has no price yet
        Assert.Equal(Loc.F("Match.CostPartial", Money.Show(partial.Total!.Value)), Opened().MatchCost);

        // brass priced and linked on the Brass sheet: the whole round
        Assert.True(BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lot1", Name = "Lot 1", Count = 100 });
            f.Uses.Add(new BrassUse { Lot = "lot1", Load = link });
        }, out _));
        Assert.True(Ogive.Core.Store.Stock.Open(store).Change(f => f.Brass.Add(new StockBrass { Lot = "lot1", PackPrice = 100m, PackSize = 100, Firings = 5 }), out _));
        var whole = Cost.OfShots(store.Read(Ogive.Core.Store.Stock.Kind).Data, store.Read(BrassLots.Kind).Data, [new ShotsFired("2026-12-06", link, charge, 20)]);
        Assert.True(whole.Complete);
        Assert.Equal(Loc.F("Match.Cost", Money.Show(whole.Total!.Value)), Opened().MatchCost);
    }

    // The weather logs fill a match's empty conditions boxes over the match's date
    [Fact]
    public void Fill_from_weather_logs_takes_the_mean_over_the_match_date_and_keeps_typed_boxes()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewMatch();   // dated Day
        vm.FillFromLogs();
        Assert.Equal(Loc.T("Match.FromLogNone"), sheet.Said[^1]);
        Assert.True(WeatherLogs.Open(sheet.Store).Change(f => f.Logs.Add(new WeatherLog { Id = "w", Name = "Meter", Readings =
        [
            new() { At = "2026-12-05T23:55:00", AirTempC = 40, HumidityPct = 90 },   // the day before: not taken
            new() { At = "2026-12-06T09:00:00", AirTempC = 10, HumidityPct = 40, WindSpeedMs = 2, WindFromDeg = 80 },
            new() { At = "2026-12-06T11:00:00", AirTempC = 14, HumidityPct = 50, WindSpeedMs = 4, WindFromDeg = 100 },
        ] }), out _));
        vm.HumidityText = "33";   // typed: stays
        vm.FillFromLogs();
        Assert.Equal(Loc.F("Match.FromLogDone", Format.Number(2, 0)), sheet.Said[^1]);
        Assert.False(vm.HasDraft);
        var m = sheet.Selected;
        Assert.Equal(12.0, m.AirTempC!.Value, 6);
        Assert.Equal(33.0, m.HumidityPct!.Value, 6);
        Assert.Equal(3.0, m.WindSpeedMs!.Value, 1);
        Assert.Equal(90.0, m.WindFromDeg!.Value, 6);
        vm.FillFromLogs();
        Assert.Equal(Loc.T("Match.FromLogFull"), sheet.Said[^1]);
        vm.Undo();   // one step
        Assert.Null(sheet.Selected.AirTempC);
        vm.DateText = "";
        vm.Commit();
        vm.FillFromLogs();
        Assert.Equal(Loc.T("Match.FromLogNoDate"), sheet.Said[^1]);
    }
}
