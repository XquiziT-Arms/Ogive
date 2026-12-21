using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Brass;
using Xunit;

namespace Ogive.Tests;

/// <summary>A brass lot's life. Firings since annealing and trimming, firings filled from range days
/// (once each, one undo step), case lengths and their growth per firing, anneals, primer-pocket feel notes, the user's own
/// retire rules shown as reminders that never block anything, retirement with the history kept, the link to the case
/// measurements, the shell's wiring and the words in every language.</summary>
[Collection("Language")]
public sealed class Round68BrassLifeTests
{
    static readonly DateOnly Day = new(2026, 12, 6);

    static BrassEvent Ev(string kind, string date, double? lengthM = null, string? feel = null) =>
        new() { Id = BrassLots.NewId(), Kind = kind, Date = date, LengthM = lengthM, Feel = feel };

    /// <summary>A lot fired 5 times: measured 48.60 new, fired, fired, measured 48.70, trimmed to 48.55, annealed, fired,
    /// measured 48.60, fired, fired.</summary>
    static BrassLot Lived()
    {
        var lot = new BrassLot { Id = "lot", Name = "Lapua 2026", Count = 100 };
        lot.Events.AddRange([
            Ev(BrassEvent.Measured, "2026-01-01", 0.04860),
            Ev(BrassEvent.Fired, "2026-01-10"), Ev(BrassEvent.Fired, "2026-01-20"),
            Ev(BrassEvent.Measured, "2026-01-21", 0.04870),
            Ev(BrassEvent.Trimmed, "2026-01-21", 0.04855),
            Ev(BrassEvent.Annealed, "2026-01-22"),
            Ev(BrassEvent.Fired, "2026-02-01"),
            Ev(BrassEvent.Measured, "2026-02-02", 0.04860),
            Ev(BrassEvent.Pocket, "2026-02-02", feel: BrassLife.Firm),
            Ev(BrassEvent.Fired, "2026-02-10"), Ev(BrassEvent.Fired, "2026-02-20"),
        ]);
        return lot;
    }

    // ── the sums, from the user's own log ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Firings_since_annealing_and_trimming_and_the_lengths_follow_the_log_in_date_order()
    {
        var lot = Lived();
        // entered out of order: the log's date order counts, not the order typed
        var late = lot.Events.TakeLast(3).ToList();
        lot.Events.RemoveRange(lot.Events.Count - 3, 3);
        lot.Events.InsertRange(0, late);
        Assert.Equal(5, BrassLots.Firings(lot));
        Assert.Equal(3, BrassLife.FiringsSince(lot, BrassEvent.Annealed));
        Assert.Equal(3, BrassLife.FiringsSince(lot, BrassEvent.Trimmed));
        Assert.Null(BrassLife.FiringsSince(new BrassLot(), BrassEvent.Annealed));
        var points = BrassLife.Lengths(lot);
        Assert.Equal([(0, false), (2, false), (2, true), (3, false)], points.Select(p => (p.Firing, p.Trim)));
        // growth: +0.10 mm over 2 firings, then +0.05 mm over 1 firing from the trim = 0.15 mm / 3 firings
        Assert.Equal(0.00005, BrassLife.GrowthPerFiring(points)!.Value, 12);
        Assert.Equal(0.04860, BrassLife.NewestMeasured(points)!.Value, 12);
        Assert.Equal(BrassLife.Firm, BrassLife.NewestFeel(lot));
        // a trim as the newest length: no measurement to remind on
        lot.Events.Add(Ev(BrassEvent.Trimmed, "2026-03-01", 0.04855));
        Assert.Null(BrassLife.NewestMeasured(BrassLife.Lengths(lot)));
        // one length, or two at the same firing: no growth
        Assert.Null(BrassLife.GrowthPerFiring([new(0, 0.0486, false, "")]));
        Assert.Null(BrassLife.GrowthPerFiring([new(2, 0.0486, false, ""), new(2, 0.0487, false, "")]));
    }

    [Fact]
    public void Each_rule_reminds_only_when_reached_and_a_retired_lot_has_none()
    {
        var lot = Lived();
        Assert.Empty(BrassLife.Reminders(lot));
        lot.Rules = new BrassRules { RetireFirings = 6, AnnealEvery = 4, TrimAtM = 0.04870, RemindLoose = true };
        Assert.Empty(BrassLife.Reminders(lot));
        lot.Rules = new BrassRules { RetireFirings = 5, AnnealEvery = 3, TrimAtM = 0.04860, RemindLoose = true };
        lot.Events.Add(Ev(BrassEvent.Pocket, "2026-02-21", feel: BrassLife.Loose));
        var r = BrassLife.Reminders(lot);
        Assert.Equal([BrassReminderKind.Firings, BrassReminderKind.Anneal, BrassReminderKind.Trim, BrassReminderKind.Pockets], r.Select(x => x.Kind));
        Assert.Equal((5.0, 5.0), (r[0].Now, r[0].Limit));
        Assert.Equal((3.0, 3.0), (r[1].Now, r[1].Limit));
        // never annealed: every firing counts toward the anneal rule
        var fresh = new BrassLot { Rules = new BrassRules { AnnealEvery = 2 } };
        fresh.Events.AddRange([Ev(BrassEvent.Fired, "2026-01-01"), Ev(BrassEvent.Fired, "2026-01-02")]);
        Assert.Equal(BrassReminderKind.Anneal, Assert.Single(BrassLife.Reminders(fresh)).Kind);
        // the loose rule follows the newest pocket note only
        lot.Events.Add(Ev(BrassEvent.Pocket, "2026-02-22", feel: BrassLife.Tight));
        Assert.DoesNotContain(BrassLife.Reminders(lot), x => x.Kind == BrassReminderKind.Pockets);
        lot.Retired = "2026-03-01";
        Assert.Empty(BrassLife.Reminders(lot));
    }

    [Fact]
    public void Tidy_drops_rules_out_of_range_and_an_empty_retirement()
    {
        var f = new BrassFile();
        f.Lots.Add(new BrassLot
        {
            Id = "a", Retired = "  ", RetiredNote = "worn",
            Rules = new BrassRules { RetireFirings = 0, AnnealEvery = 5000, TrimAtM = double.NaN, RemindLoose = false },
        });
        f.Lots.Add(new BrassLot { Id = "b", Retired = "2026-12-01", RetiredNote = " ", Rules = new BrassRules { AnnealEvery = 3, TrimAtM = 2 } });
        f.Lots[0].Events.Add(new BrassEvent { Id = "e", Kind = BrassEvent.Pocket, Feel = " ", Day = "" });
        BrassLots.Tidy(f);
        Assert.Null(f.Lots[0].Retired);
        Assert.Null(f.Lots[0].RetiredNote);
        Assert.Null(f.Lots[0].Rules);
        Assert.Null(f.Lots[0].Events[0].Feel);
        Assert.Null(f.Lots[0].Events[0].Day);
        Assert.Equal("2026-12-01", f.Lots[1].Retired);
        Assert.Null(f.Lots[1].RetiredNote);
        Assert.Equal((3, (double?)null), (f.Lots[1].Rules!.AnnealEvery, f.Lots[1].Rules!.TrimAtM));
        // a lot without the new fields writes none of them (an older Ogive's file stays as it was)
        string json = System.Text.Json.JsonSerializer.Serialize(new BrassLot { Id = "c" }, SideStore.Json);
        Assert.DoesNotContain("retired", json);
        Assert.DoesNotContain("rules", json);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly BrassViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("brass-life"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(Action<SideStore>? before = null, UnitSet? units = null)
        {
            before?.Invoke(Store);
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public BrassLot Lot => BrassLots.Find(Vm.Data!, Vm.SelectedId)!;
        public void Life() => Vm.ChoosePart(Vm.Parts.First(p => p.Key == BrassViewModel.LifePart));
    }

    static LoadLink Link(string name) => LoadLinks.Of($"/nowhere/{name}.grtload", new LoadIdentity("6.5 Test", "B 140", "P 1", name));

    [Fact]
    public void Range_days_of_the_lots_loads_are_added_as_firings_once_in_one_undo_step()
    {
        var a = Link("load a");
        var other = Link("load other");
        var sheet = new Sheet(store =>
        {
            BrassLots.Open(store).Change(f =>
            {
                f.Lots.Add(new BrassLot { Id = "lot", Name = "Lot", Count = 50 });
                f.Lots.Add(new BrassLot { Id = "lot2", Name = "Other lot", Count = 50 });
                BrassLots.Use(f, "lot", a);
                BrassLots.Use(f, "lot2", other);
            });
            RangeDays.Open(store).Change(f =>
            {
                f.Days.Add(new RangeDay { Id = "d2", Date = "2026-11-20", Place = "North range", Load = a });
                f.Days.Add(new RangeDay { Id = "d1", Date = "2026-11-02", Place = "Club", Load = a });
                f.Days.Add(new RangeDay { Id = "d3", Date = "2026-11-21", Place = "Elsewhere", Load = other });
                f.Days.Add(new RangeDay { Id = "d4", Date = "2026-11-22", Place = "No load" });
            });
        });
        var vm = sheet.Vm;
        sheet.Life();
        Assert.True(vm.ShowsLife);
        Assert.Equal("lot", vm.SelectedId);
        Assert.Equal(2, vm.Days.Count);
        Assert.Equal(EntryDates.Show("2026-11-02", Loc.Culture), vm.Days[0].DateText);   // oldest first
        Assert.Equal(Loc.F("Brass.Life.DaysToAdd", 2), vm.DaysText);
        vm.AddDayFirings();
        Assert.Equal(2, BrassLots.Firings(sheet.Lot));
        Assert.Equal(["d1", "d2"], sheet.Lot.Events.Select(e => e.Day).Order());
        Assert.Equal("North range", sheet.Lot.Events.Single(e => e.Day == "d2").Note);
        Assert.Equal("2026-11-20", sheet.Lot.Events.Single(e => e.Day == "d2").Date);
        Assert.Contains(Loc.F("Brass.Life.DaysAdded", 2), sheet.Said);
        Assert.Empty(vm.Days);
        Assert.Equal(Loc.F("Brass.Life.DaysAllIn", 2), vm.DaysText);
        // again: nothing more (each day once)
        vm.AddDayFirings();
        Assert.Equal(2, BrassLots.Firings(sheet.Lot));
        // the log says where a firing came from
        Assert.Contains(vm.Events, e => e.Detail == Loc.T("Brass.Life.FromRangeDay"));
        // one undo step takes both back
        vm.Undo();
        Assert.Equal(0, BrassLots.Firings(sheet.Lot));
        Assert.Equal(2, vm.Days.Count);
        // the other lot's day is its own
        vm.SelectCommand.Execute(vm.Lots.First(l => l.Id == "lot2"));
        Assert.Equal("d3", vm.Days.Single().Id);
    }

    [Fact]
    public void A_length_measured_and_trimmed_to_is_one_step_in_the_units_shown_and_charted()
    {
        var sheet = new Sheet(units: UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewLot();
        sheet.Life();
        Assert.False(vm.HasLengths);
        Assert.Equal(Loc.T("Brass.Life.NoGrowth"), vm.GrowthText);
        vm.MeasuredText = "1.910";
        vm.AddLength();
        vm.PickKind(BrassEvent.Fired);
        vm.AddEvent();
        vm.AddEvent();
        vm.MeasuredText = "1.916";
        vm.TrimmedText = "1.905";
        vm.LengthNote = "trimmed back";
        vm.AddLength();
        var lot = sheet.Lot;
        Assert.Equal(3, lot.Events.Count(e => e.LengthM != null));
        Assert.Equal(1.916 * 0.0254, lot.Events.Last(e => e.Kind == BrassEvent.Measured).LengthM!.Value, 9);
        Assert.Equal(1.905 * 0.0254, lot.Events.Single(e => e.Kind == BrassEvent.Trimmed).LengthM!.Value, 9);
        Assert.Equal("trimmed back", lot.Events.Last(e => e.Kind == BrassEvent.Measured).Note);
        Assert.Equal(("", "", ""), (vm.MeasuredText, vm.TrimmedText, vm.LengthNote));
        Assert.True(vm.HasLengths);
        Assert.Equal(3, vm.LengthRows.Count);
        Assert.Equal([(0, 1.910, false), (2, 1.916, false), (2, 1.905, true)],
            vm.LengthChart.Dots.Select(d => (d.Firing, Math.Round(d.Length, 6), d.Trim)));
        Assert.Equal("in", vm.LengthChart.Unit);
        // +0.006 in over 2 firings
        Assert.Contains("0.0030", vm.GrowthText);
        Assert.Contains("in", vm.GrowthText);
        Assert.Contains("1.916", vm.ChartName);
        // the measured-then-trimmed pair is one undo step
        vm.Undo();
        Assert.Single(sheet.Lot.Events, e => e.LengthM != null);
        // a length that does not read is marked and nothing is written
        vm.MeasuredText = "long";
        Assert.True(vm.MeasuredBad);
        vm.AddLength();
        Assert.Single(sheet.Lot.Events, e => e.LengthM != null);
        Assert.Contains(Loc.F("Brass.LengthNeeded", "in"), sheet.Said);
        // a date that does not read is said, not taken
        vm.MeasuredText = "1.912";
        vm.LifeDate = "someday";
        Assert.True(vm.LifeDateBad);
        vm.AddLength();
        Assert.Single(sheet.Lot.Events, e => e.LengthM != null);
    }

    [Fact]
    public void Anneals_and_pocket_notes_go_in_the_log_with_the_firings_by_then()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        sheet.Life();
        vm.PickKind(BrassEvent.Fired);
        vm.AddEvent();
        Assert.Contains(Loc.T("Brass.Life.NotAnnealed"), vm.LifeFiringsText);
        vm.AnnealNote = "flame, 5 s";
        vm.AddAnneal();
        Assert.Contains(Loc.F("Brass.Life.SinceAnneal", 0), vm.LifeFiringsText);
        Assert.Equal("flame, 5 s", Assert.Single(vm.AnnealRows).Note);
        Assert.Equal(Loc.F("Brass.Life.AtFirings", 1), vm.AnnealRows[0].Detail);
        vm.ChooseFeel(vm.Feels.First(f => f.Key == BrassLife.Loose));
        Assert.True(vm.Feels.Single(f => f.On).Key == BrassLife.Loose);
        vm.PocketNote = "primers slid in";
        vm.AddPocket();
        var e = sheet.Lot.Events.Single(x => x.Kind == BrassEvent.Pocket);
        Assert.Equal((BrassLife.Loose, "primers slid in", "2026-12-06"), (e.Feel, e.Note, e.Date));
        Assert.Equal(Loc.T("Brass.Life.Feel.loose"), Assert.Single(vm.PocketRows).Kind);
        // the main log names the new kinds in words
        Assert.Contains(vm.Events, r => r.Kind == Loc.T("Brass.Kind.pocket") && r.Detail == Loc.T("Brass.Life.Feel.loose"));
    }

    [Fact]
    public void The_rule_boxes_write_as_one_step_and_a_box_that_does_not_read_stays_marked()
    {
        var sheet = new Sheet(units: UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewLot();
        sheet.Life();
        vm.RuleFiringsText = "8";
        vm.RuleAnnealText = "3";
        vm.RuleTrimText = "1.920";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var r = sheet.Lot.Rules!;
        Assert.Equal((8, 3), (r.RetireFirings, r.AnnealEvery));
        Assert.Equal(1.920 * 0.0254, r.TrimAtM!.Value, 9);
        Assert.Equal(Loc.F("Brass.Life.RuleTrim", "in"), vm.RuleTrimLabel);
        Assert.Equal("1.9200", vm.RuleTrimText);
        // the check box is written at once
        vm.RuleLoose = true;
        Assert.True(sheet.Lot.Rules!.RemindLoose);
        // a box that does not read: not written, kept, marked, and Close keeps the sheet open
        vm.RuleFiringsText = "eight";
        Assert.True(vm.RuleFiringsBad);
        Assert.False(vm.Commit());
        Assert.Equal("eight", vm.RuleFiringsText);
        Assert.Equal(8, sheet.Lot.Rules!.RetireFirings);
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.RuleFiringsText = "1.5";
        Assert.True(vm.RuleFiringsBad);
        // emptied boxes: no rules at all
        (vm.RuleFiringsText, vm.RuleAnnealText, vm.RuleTrimText) = ("", "", "");
        vm.RuleLoose = false;
        Assert.Null(sheet.Lot.Rules);
        vm.Undo();
        Assert.True(vm.RuleLoose);
        Assert.Equal("8", vm.RuleFiringsText);
    }

    [Fact]
    public void Brass_reminders_never_block_anything()
    {
        string dir = TestHome.NewFolder("brass-life-load");
        string path = SaveLoad(dir, "Load R");
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewLot();
        sheet.Life();
        (vm.RuleFiringsText, vm.RuleAnnealText) = ("1", "1");
        vm.Commit();
        vm.PickKind(BrassEvent.Fired);
        vm.AddEvent();
        Assert.True(vm.HasReminders);
        Assert.Equal(2, vm.Reminders.Count);
        Assert.Equal(Loc.F("Brass.Life.RemindFirings", 1, 1), vm.Reminders[0]);
        Assert.Equal(Loc.F("Brass.Life.LotReminders", 2), vm.LotLifeNote);
        Assert.Contains(Loc.F("Brass.Life.RemindersShort", 2), vm.Lots[0].Detail);
        // every entry still goes in, the load still takes the lot, nothing asks
        vm.AddEvent();
        vm.MeasuredText = "48.7";
        vm.AddLength();
        vm.AddAnneal();
        vm.AddPocket();
        using (sheet.Load = LoadSession.Open(path))
        {
            vm.UseForOpenLoad();
            Assert.Single(BrassLots.UsesOf(vm.Data!, vm.SelectedId));
            // retired: still not blocked
            vm.RetireLot();
            Assert.True(vm.IsRetired);
            vm.AddEvent();
            Assert.Equal(3, BrassLots.Firings(sheet.Lot));
            vm.StopUsing(vm.Loads.Single());
            vm.UseForOpenLoad();
            Assert.Single(BrassLots.UsesOf(vm.Data!, vm.SelectedId));
            Assert.True(vm.CanUseForOpenLoad);
            Assert.EndsWith(Loc.T("Brass.Life.OpenLoadRetired"), vm.OpenLoadText);
            Assert.False(vm.HasReminders);   // a retired lot is out of use
        }
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void A_retired_lot_keeps_its_history_goes_last_and_comes_back()
    {
        var a = Link("load a");
        var sheet = new Sheet(store => BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(Lived());
            f.Lots.Add(new BrassLot { Id = "new", Name = "Newer lot" });
            BrassLots.Use(f, "lot", a);
        }));
        var vm = sheet.Vm;
        sheet.Life();
        int entries = sheet.Lot.Events.Count;
        vm.LifeDate = EntryDates.Show("2026-12-01", Loc.Culture);
        vm.RetireNote = "necks split";
        vm.RetireLot();
        var lot = sheet.Lot;
        Assert.Equal(("2026-12-01", "necks split"), (lot.Retired, lot.RetiredNote));
        Assert.Equal(entries, lot.Events.Count);
        Assert.Single(BrassLots.UsesOf(vm.Data!, "lot"));
        Assert.Equal(Loc.F("Brass.Life.RetiredOnWhy", EntryDates.Show("2026-12-01", Loc.Culture), "necks split"), vm.RetiredText);
        Assert.Equal(vm.RetiredText, vm.LotLifeNote);
        Assert.Equal(["new", "lot"], vm.Lots.Select(l => l.Id));
        Assert.Contains(Loc.T("Brass.Life.RetiredShort"), vm.Lots[1].Detail);
        Assert.Equal("lot", vm.SelectedId);
        Assert.Contains(Loc.T("Brass.Life.Retired"), sheet.Said);
        vm.BringBack();
        Assert.Null(sheet.Lot.Retired);
        Assert.Null(sheet.Lot.RetiredNote);
        Assert.Equal(entries, sheet.Lot.Events.Count);
        Assert.Equal(["lot", "new"], vm.Lots.Select(l => l.Id));
        vm.Undo();
        Assert.True(vm.IsRetired);
        // a date box that does not read retires today
        vm.BringBack();
        vm.LifeDate = "?";
        vm.RetireLot();
        Assert.Equal("2026-12-06", sheet.Lot.Retired);
    }

    [Fact]
    public void The_lots_case_measurements_are_summed_from_round_27s_file()
    {
        var sheet = new Sheet(store =>
        {
            BrassLots.Open(store).Change(f => f.Lots.Add(new BrassLot { Id = "lot", Name = "Lot" }));
            BrassCases.Open(store).Change(f =>
            {
                BrassCases.Keep(f, "lot", new WeighSet
                {
                    Id = "s", Date = "2026-12-01",
                    Cases = [new CaseWeight { Number = 1, EmptyKg = 0.0105 }, new CaseWeight { Number = 2, EmptyKg = 0.0106 }],
                });
                BrassCases.AddMeasures(f, "lot", [new CaseMeasure { Id = "m", Kind = CaseMeasure.Runout, Date = "2026-12-01", Case = 1, ValueM = 0.00005 }]);
            });
        });
        var vm = sheet.Vm;
        Assert.Equal(Loc.F("Brass.Life.Cases", 2, 1, 0, 0), vm.CasesText);
        string? asked = null;
        vm.ShowCases = id => asked = id;
        vm.OpenCasesCommand.Execute(null);
        Assert.Equal("lot", asked);
        // the seam the shell sets wins
        vm.CasesData = () => new CasesFile();
        vm.Relocalize();
        Assert.Equal(Loc.T("Brass.Life.NoCases"), vm.CasesText);
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_shell_reads_the_range_days_and_cases_its_sheets_hold_and_the_search_box_opens_the_life_part()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-brass-life"));
        shell.Brass.Store = () => store;
        shell.Cases.Store = () => store;
        shell.Conditions.Store = () => store;
        Assert.NotNull(shell.Brass.RangeDayData);
        Assert.Null(shell.Brass.RangeDayData!());   // the Range days sheet has not read its file: the Brass sheet reads it
        Assert.Same(shell.Cases.Book().Data, shell.Brass.CasesData!());
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Brass.Life.Action");
        shell.Palette.Items.First(i => i.Title == Loc.T("Brass.Life.Action")).Run();
        Assert.True(shell.Brass.IsOpen);
        Assert.True(shell.Brass.ShowsLife);
        Assert.True(shell.Escape());
        Assert.False(shell.Brass.IsOpen);
    }

    // ── the words ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_key_made_from_a_name_exists()
    {
        foreach (var k in BrassEvent.AllKinds) Assert.True(Loc.Has("Brass.Kind." + k), k);
        foreach (var k in BrassLife.Feels) Assert.True(Loc.Has("Brass.Life.Feel." + k), k);
        foreach (var p in new BrassViewModel().Parts) Assert.False(string.IsNullOrWhiteSpace(p.Title));
    }

    [Fact]
    public void The_brass_life_words_are_in_every_language_and_give_no_advice()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var ours = en.Keys.Where(k => k.StartsWith("Brass.Life.") || k is "Brass.Kind.measured" or "Brass.Kind.pocket").ToList();
        Assert.True(ours.Count > 70);
        foreach (var k in ours)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
            Assert.DoesNotContain("GRT", en[k]);
        }
        var holes = new Regex(@"\{\d+\}");
        Assert.Equal(27, Directory.GetFiles(dir, "*.json").Length);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            int same = 0;
            foreach (var k in ours)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                Assert.Equal(holes.Matches(en[k]).Select(m => m.Value).Order(), holes.Matches(v!).Select(m => m.Value).Order());
                if (v == en[k]) same++;
            }
            if (!file.EndsWith("en.json")) Assert.True(same < 8, $"{Path.GetFileName(file)}: {same} keys left in English");
            // the block is unbroken (later rounds append their own blocks after it)
            var keys = t.Keys.ToList();
            int first = keys.IndexOf(ours[0]);
            Assert.Equal(ours, keys.Skip(first).Take(ours.Count));
        }
    }

    static string SaveLoad(string folder, string name)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
