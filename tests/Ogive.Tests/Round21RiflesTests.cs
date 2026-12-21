using System.Collections.Concurrent;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Rifles;
using Xunit;
using RifleStore = Ogive.Core.Store.Rifles;

namespace Ogive.Tests;

/// <summary>The rifle and barrel list in Ogive's own side file, the barrel's log (rounds
/// fired, cleanings, the distance to the lands), the measured muzzle velocity on the round count from the chrono strings
/// already in Ogive, the loads linked to a barrel, and the Rifles sheet. The stability check has its own tests
/// (<see cref="Round21StabilityTests"/>).</summary>
[Collection("Language")]
public sealed class Round21RiflesTests
{
    const double Gr = 0.00006479891, Inch = 0.0254;
    static readonly DateOnly Day = new(2026, 12, 5);
    static int _copies;

    /// <summary>A copy of a GMP example load in a folder of its own, its results posted to a queue the test drains.</summary>
    static LoadSession OpenCopy(ConcurrentQueue<Action>? posted = null, int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("rifles-load"), $"rifle load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        var q = posted ?? new ConcurrentQueue<Action>();
        return LoadSession.Open(path, null, q.Enqueue);
    }

    /// <summary>Runs what the load posted until its newest result has landed.</summary>
    static void Drain(LoadSession s, ConcurrentQueue<Action> q)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < until)
        {
            while (q.TryDequeue(out var a)) a();
            if (s.UpToDate) return;
            Thread.Sleep(5);
        }
        Assert.Fail("the load's result did not land");
    }

    static void AddStrings(LoadSession s, params (double MassKg, double[] Ms)[] strings)
    {
        long id = Measurements.NewSheet(s.Doc, "Barrel");
        foreach (var (mass, ms) in strings)
        {
            int c = Measurements.AddCharge(s.Doc, id);
            if (mass > 0) Assert.True(Measurements.SetChargeMass(s.Doc, id, c, mass));
            Assert.True(Measurements.AddShots(s.Doc, id, c, ms.Select(v => (v, (double?)null)).ToList()));
        }
    }

    static RangeDay DayOn(LoadLink link, string date, string plan, double? pressurePa = null, string kind = RangeDay.Station) => new()
    {
        Id = RangeDays.NewId(), Date = date, AirTempC = 21, PressurePa = pressurePa, PressureKind = kind, HumidityPct = 40, Load = link, Plan = plan,
    };

    static RangePlan PlanOf(LoadLink link, params double[] massesKg) => new()
    {
        Id = RangePlans.NewId(), Name = "Plan", Created = "2026-06-01", Source = RangePlan.Typed, Shots = 3, Seed = 7, Load = link,
        Charges = massesKg.Select(m => new PlanCharge { MassKg = m }).ToList(),
    };

    static Barrel BarrelWith(string fitted, int before, params (string Kind, string Date, int? Rounds, double? LengthM)[] log)
    {
        var b = new Barrel { Id = RifleStore.NewId(), Name = "Krieger", Fitted = fitted, RoundsBefore = before };
        foreach (var (kind, date, rounds, length) in log)
            b.Events.Add(new BarrelEvent { Id = RifleStore.NewId(), Kind = kind, Date = date, Rounds = rounds, LengthM = length });
        return b;
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Rifles_barrels_logs_and_links_are_kept_in_Ogives_own_side_file_and_read_back_as_written()
    {
        var store = new SideStore(TestHome.NewFolder("rifles-file"));
        var barrel = BarrelWith("2026-06-01", 120, (BarrelEvent.Fired, "2026-06-10", 50, null), (BarrelEvent.Lands, "2026-06-10", null, 0.0712));
        (barrel.LengthM, barrel.TwistM, barrel.ThroatM, barrel.Notes) = (0.66, 8 * Inch, 0.0035, "5R, 1 in 8");
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("6.5 Test", "B", "P", "a"));
        var book = RifleStore.Open(store);
        Assert.True(book.Change(f =>
        {
            f.Rifles.Add(new Rifle { Id = "r1", Name = "Tikka ünïcode", Notes = "a\nb", Barrels = [barrel] });
            RifleStore.Use(f, barrel.Id, link);
        }));
        Assert.Equal("rifles.json", Path.GetFileName(book.File));
        var back = new SideStore(store.Folder).Read(RifleStore.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        var r = Assert.Single(back.Data.Rifles);
        Assert.Equal(("Tikka ünïcode", "a\nb"), (r.Name, r.Notes));
        var b = Assert.Single(r.Barrels);
        Assert.Equal((0.66, 8 * Inch, 0.0035, 120, "2026-06-01", "5R, 1 in 8"), (b.LengthM!.Value, b.TwistM!.Value, b.ThroatM!.Value, b.RoundsBefore, b.Fitted, b.Notes));
        Assert.Equal(2, b.Events.Count);
        Assert.Equal(barrel.Id, Assert.Single(back.Data.Uses).Barrel);
        // no load file is written: the link is in the side file only
        Assert.Single(Directory.GetFiles(store.Folder, "*.json"));
    }

    [Fact]
    public void Tidy_clears_nulls_makes_ids_unique_across_rifles_holds_counts_and_drops_lengths_and_links_that_cannot_be()
    {
        var shared = new Barrel { Id = "same", LengthM = -1, TwistM = 9, ThroatM = 0.004, RoundsBefore = -5 };
        var other = new Barrel { Id = "same", RoundsBefore = int.MaxValue, Events = [new BarrelEvent { Id = "e", Rounds = -3 }, new BarrelEvent { Id = "e", Rounds = int.MaxValue, LengthM = 0 }] };
        var f = new RifleFile
        {
            Rifles = [new Rifle { Id = "r", Barrels = [shared] }, new Rifle { Id = "r", Name = null!, Barrels = [null!, other] }, null!],
            Uses =
            [
                new BarrelUse { Barrel = "same", Load = LoadLinks.Of("/l/x.grtload", new LoadIdentity("c", "b", "p", "x")) },
                new BarrelUse { Barrel = "gone", Load = LoadLinks.Of("/l/y.grtload", new LoadIdentity("c", "b", "p", "y")) },
                new BarrelUse { Barrel = "same", Load = new LoadLink { Path = "" } },
                null!,
            ],
        };
        RifleStore.Tidy(f);
        Assert.Equal(2, f.Rifles.Count);
        Assert.Equal(2, f.Rifles.Select(r => r.Id).Distinct().Count());
        Assert.Equal("", f.Rifles[1].Name);
        var barrels = f.Rifles.SelectMany(r => r.Barrels).ToList();
        Assert.Equal(2, barrels.Count);
        Assert.Equal(2, barrels.Select(b => b.Id).Distinct().Count());
        Assert.Equal("same", barrels[0].Id);   // the first keeps its id, so the load linked to it stays linked
        Assert.Null(barrels[0].LengthM);                  // not a length
        Assert.Null(barrels[0].TwistM);                   // 9 m is longer than any barrel
        Assert.Equal(0.004, barrels[0].ThroatM!.Value);
        Assert.Equal(0, barrels[0].RoundsBefore);
        Assert.Equal(RifleStore.MaxRounds, barrels[1].RoundsBefore);
        Assert.Equal(2, barrels[1].Events.Select(e => e.Id).Distinct().Count());
        Assert.Equal(0, barrels[1].Events[0].Rounds);
        Assert.Equal(RifleStore.MaxRounds, barrels[1].Events[1].Rounds);
        Assert.Null(barrels[1].Events[1].LengthM);
        Assert.Equal(RifleStore.MaxRounds, RifleStore.Rounds(barrels[1]));   // held, never past the most
        // the use of a barrel that is gone, and one with no path, are dropped
        Assert.Equal("/l/x.grtload", Assert.Single(f.Uses).Load.Path);
    }

    [Fact]
    public void One_load_is_shot_in_one_barrel_and_deleting_a_barrel_or_a_rifle_drops_its_links()
    {
        var f = new RifleFile();
        var a = new Barrel { Id = "a" };
        var b = new Barrel { Id = "b" };
        f.Rifles.Add(new Rifle { Id = "r", Barrels = [a, b] });
        f.Rifles.Add(new Rifle { Id = "s", Barrels = [new Barrel { Id = "c" }] });
        var x = LoadLinks.Of("/l/x.grtload", new LoadIdentity("c", "b", "p", "x"));
        var y = LoadLinks.Of("/l/y.grtload", new LoadIdentity("c", "b", "p", "y"));
        RifleStore.Use(f, "a", x);
        RifleStore.Use(f, "b", x);   // a later choice replaces the earlier
        RifleStore.Use(f, "c", y);
        Assert.Equal("b", RifleStore.UseOf(f, x)!.Barrel);
        Assert.Equal(2, f.Uses.Count);
        // a moved load is still found by its identity
        var moved = LoadLinks.Of("/elsewhere/x.grtload", new LoadIdentity("c", "b", "p", "x"));
        Assert.Equal("b", RifleStore.UseOf(f, moved)!.Barrel);
        Assert.Equal("r", RifleStore.RifleOf(f, "b")!.Id);
        RifleStore.DeleteBarrel(f, "b");
        Assert.Null(RifleStore.UseOf(f, x));
        RifleStore.Delete(f, "s");
        Assert.Empty(f.Uses);
        Assert.Equal("a", Assert.Single(Assert.Single(f.Rifles).Barrels).Id);
    }

    // ── the log ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_round_count_cleanings_and_lands_checks_follow_the_dated_log()
    {
        var b = BarrelWith("2026-06-01", 100,
            (BarrelEvent.Lands, "2026-06-01", null, 0.0710),
            (BarrelEvent.Fired, "2026-06-10", 60, null),
            (BarrelEvent.Cleaned, "2026-06-10", null, null),
            (BarrelEvent.Fired, "2026-07-01", 40, null),
            (BarrelEvent.Fired, "no date", 5, null),
            (BarrelEvent.Lands, "2026-07-01", null, 0.0716),
            (BarrelEvent.Fired, "2026-08-01", 25, null));
        Assert.Equal(230, RifleStore.Rounds(b));
        // the rounds by the end of a day: those before the log, the undated entry, and the firings that day or before
        Assert.Equal(105, RifleStore.RoundsAt(b, new DateTime(2026, 6, 9)));
        Assert.Equal(165, RifleStore.RoundsAt(b, new DateTime(2026, 6, 10)));
        Assert.Equal(205, RifleStore.RoundsAt(b, new DateTime(2026, 7, 1)));
        Assert.Equal(1, RifleStore.Cleanings(b));
        Assert.Equal("2026-06-10", RifleStore.LastCleaning(b)!.Date);
        Assert.Equal(65, RifleStore.RoundsSinceCleaning(b));   // the firings after the cleaning's day
        var lands = RifleStore.LandsLog(b);
        Assert.Equal([(105, 0.0710), (205, 0.0716)], lands.Select(l => (l.Rounds, l.LengthM)).ToList());
        Assert.Equal("2026-08-01", RifleStore.Log(b)[0].Date);   // newest first
        Assert.Null(RifleStore.RoundsSinceCleaning(new Barrel()));
    }

    // ── velocity on the round count ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_measured_string_is_placed_at_the_rounds_fired_by_the_end_of_its_range_day()
    {
        using var s = OpenCopy();
        double a = 41.0 * Gr, b = 41.5 * Gr, c = 42.0 * Gr, d = 40.0 * Gr;
        AddStrings(s, (a, [800, 810, 790]), (b, [820, 830]), (c, [840, 850]), (d, [780, 781]));
        var link = LoadLinks.For(s)!;
        var plans = new PlanFile { Plans = [PlanOf(link, a), PlanOf(link, b), PlanOf(link, d)] };
        var days = new RangeDayFile
        {
            Days =
            [
                DayOn(link, "2026-06-10", plans.Plans[0].Id),
                DayOn(link, "2026-07-01", plans.Plans[1].Id),
                DayOn(link, "2026-05-01", plans.Plans[2].Id),   // before the barrel was fitted
                DayOn(LoadLinks.Of("/other.grtload", new LoadIdentity("x", "y", "z", "other")), "2026-07-02", ""),
            ],
        };
        var barrel = BarrelWith("2026-06-01", 0, (BarrelEvent.Fired, "2026-06-10", 50, null), (BarrelEvent.Fired, "2026-07-01", 100, null));
        var result = BarrelVelocity.For(barrel, [(link, s.Doc), (LoadLinks.Of("/gone.grtload", new LoadIdentity("", "", "", "gone")), null)], days, null, plans);
        Assert.Equal(2, result.Points.Count);
        Assert.Equal((50, 800.0, 10.0, 3), (result.Points[0].Rounds, result.Points[0].MeanMs, result.Points[0].SdMs!.Value, result.Points[0].Shots));
        Assert.Equal((150, 825.0), (result.Points[1].Rounds, result.Points[1].MeanMs));
        Assert.Equal(("2026-06-10", "2026-07-01"), (result.Points[0].Date, result.Points[1].Date));
        Assert.Equal(1, result.NotDated);       // 42.0 gr: in no plan, no pick
        Assert.Equal(1, result.BeforeFitted);   // 40.0 gr: shot before the barrel was fitted
        Assert.Equal(1, result.Unread);
        // the user's pick in Spreads places a string too
        var picks = new StringDaysFile();
        var str = MeasuredSpread.Strings(s.Doc).Single(x => BarrelVelocity.SameCharge(x.MassKg, c));
        StringDays.Pick(picks, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg, days.Days[1].Id);
        result = BarrelVelocity.For(barrel, [(link, s.Doc)], days, picks, plans);
        Assert.Equal(3, result.Points.Count);
        Assert.Equal(0, result.NotDated);
        Assert.Equal(845.0, result.Points.Single(p => BarrelVelocity.SameCharge(p.MassKg, c)).MeanMs, 9);
        Assert.Equal(150, result.Points.Single(p => BarrelVelocity.SameCharge(p.MassKg, c)).Rounds);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly RiflesViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("rifles-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly ConcurrentQueue<Action> Posted = new();
        public LoadSession? Load;
        public Sheet(bool load = true, Action<Sheet>? before = null)
        {
            if (load) Load = OpenCopy(Posted);
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PickFolder = _ => Task.FromResult<string?>(null);
            before?.Invoke(this);
            Vm.Open(UnitSet.Metric);
        }
        public Rifle Rifle => RifleStore.Find(Vm.Data!, Vm.SelectedId)!;
        public Barrel Barrel => RifleStore.FindBarrel(Vm.Data!, Vm.BarrelId)!;
        public LoadLink Link => LoadLinks.For(Load!)!;
        public void Dispose() => Load?.Dispose();
    }

    [Fact]
    public void A_new_rifle_takes_the_open_loads_rifle_name_barrel_length_and_twist_and_boxes_commit_as_one_step()
    {
        using var sheet = new Sheet(before: s =>
        {
            s.Load!.Doc.Set("gun", "GunName", "Krieger 284");
            s.Load.SetBase(Fields.BarrelLength, 0.660);
            s.Load.SetBase(Fields.Twist, 9 * Inch);
        });
        var vm = sheet.Vm;
        Assert.True(vm.NoRifles);
        vm.NewRifle();
        Assert.True(vm.HasSelected && vm.HasBarrel);
        Assert.Equal("Krieger 284", sheet.Rifle.Name);
        Assert.Equal(0.660, sheet.Barrel.LengthM!.Value, 9);
        Assert.Equal(9 * Inch, sheet.Barrel.TwistM!.Value, 9);
        Assert.Equal("2026-12-05", sheet.Barrel.Fitted);
        Assert.Equal("660.00", vm.LengthText);
        Assert.Equal("mm", vm.LengthUnit);
        vm.BarrelName = "Krieger 5R";
        vm.ThroatText = "3.5";
        vm.BeforeText = "250";
        vm.Name = "Shehane";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        Assert.Equal(("Shehane", "Krieger 5R", 0.0035, 250), (sheet.Rifle.Name, sheet.Barrel.Name, sheet.Barrel.ThroatM!.Value, sheet.Barrel.RoundsBefore));
        Assert.Equal(Loc.F("Rifles.RoundsWithBefore", "250", "250"), vm.RoundsText);
        // one step: undo brings the rifle back as it was made
        vm.Undo();
        Assert.Equal("Krieger 284", sheet.Rifle.Name);
        Assert.Null(sheet.Barrel.ThroatM);
        vm.Redo();
        Assert.Equal("Shehane", vm.Name);
        // a length that does not read stays in its box, marked; what did read is written
        vm.TwistText = "twelve";
        vm.Name = "kept";
        Assert.True(vm.TwistBad);
        Assert.False(vm.Commit());
        Assert.Equal("kept", sheet.Rifle.Name);
        Assert.Equal(9 * Inch, sheet.Barrel.TwistM!.Value, 9);
        vm.Close();
        Assert.True(vm.IsOpen);   // closing would lose the typing
        vm.TwistText = "254";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(0.254, sheet.Barrel.TwistM!.Value, 9);
    }

    [Fact]
    public void A_second_barrel_is_a_rebarrel_and_each_barrel_keeps_its_own_log()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewRifle();
        Assert.Equal(Loc.T("Rifles.NewRifleName"), sheet.Rifle.Name);
        Assert.Null(sheet.Barrel.LengthM);
        string first = vm.BarrelId;
        vm.AddEvent();   // rounds fired needs how many
        Assert.Contains(Loc.T("Rifles.RoundsNeeded"), sheet.Said);
        vm.NewAmount = "1200";
        vm.AddEvent();
        vm.NewBarrel();
        Assert.NotEqual(first, vm.BarrelId);
        Assert.Equal(2, vm.Barrels.Count);
        Assert.Equal(Loc.F("Rifles.BarrelN", 2), vm.Barrels[1].Title);
        Assert.Empty(vm.Events);
        Assert.Equal(Loc.F("Rifles.Rounds", "0"), vm.RoundsText);
        Assert.Equal(Loc.F("Rifles.RoundsShort", "0") + " · " + Loc.F("Rifles.BarrelsShort", "2"), vm.Rifles[0].Detail);
        vm.DeleteBarrel();
        Assert.Equal(first, vm.BarrelId);
        Assert.Contains(Loc.T("Rifles.BarrelDeleted"), sheet.Said);
        Assert.Equal(Loc.F("Rifles.Rounds", "1,200"), vm.RoundsText);
        vm.DeleteRifle();
        Assert.True(vm.NoRifles);
        vm.Undo();
        Assert.Equal(1200, RifleStore.Rounds(sheet.Barrel));
    }

    [Fact]
    public void The_log_takes_firings_cleanings_and_lands_checks_in_the_units_shown()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewRifle();
        vm.NewDate = "2026-06-10";
        vm.NewAmount = "60";
        vm.AddEvent();
        vm.PickKind(BarrelEvent.Cleaned);
        Assert.False(vm.ShowsRounds || vm.ShowsLength);
        vm.AddEvent();
        vm.PickKind(BarrelEvent.Lands);
        Assert.True(vm.ShowsLength);
        Assert.Equal("mm", vm.AmountUnit);
        vm.AddEvent();
        Assert.Contains(Loc.F("Rifles.LengthNeeded", "mm"), sheet.Said);
        vm.NewAmount = "71.10";
        vm.NewDate = "2026-06-01";
        vm.AddEvent();
        vm.NewAmount = "71.60";
        vm.NewDate = "2026-06-10";
        vm.NewNote = "same comparator";
        vm.AddEvent();
        vm.NewDate = "someday";
        vm.AddEvent();
        Assert.Contains(Loc.F("Rifles.DateNotRead", EntryDates.Example(Loc.Culture)), sheet.Said);
        Assert.Equal(4, sheet.Barrel.Events.Count);
        Assert.Equal(0.0716, sheet.Barrel.Events[^1].LengthM!.Value, 9);
        Assert.Equal("same comparator", sheet.Barrel.Events[^1].Note);
        Assert.Equal(Loc.F("Rifles.Cleaned", 1, EntryDates.Show("2026-06-10", Loc.Culture), "0"), vm.CleanText);
        Assert.Equal(Loc.F("Rifles.LandsLonger", "71.60 mm", EntryDates.Show("2026-06-10", Loc.Culture), "0.50 mm", "60"), vm.LandsText);
        Assert.True(vm.HasLandsChart);
        Assert.Equal([(0.0, 71.1), (60.0, 71.6)], vm.LandsChart.Series.Single().Points.Select(p => (p.Rounds, Math.Round(p.Value, 6))).ToList());
        Assert.Equal(Loc.F("Rifles.LandsCaption", "mm"), vm.LandsCaption);
        // in inches the distance is typed and shown in inches
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("in", vm.FineUnit);
        vm.NewDate = "2026-06-11";
        vm.NewAmount = "2.830";
        vm.AddEvent();
        Assert.Equal(2.830 * Inch, sheet.Barrel.Events[^1].LengthM!.Value, 9);
        // deleting an entry is one step
        vm.DeleteEvent(vm.Events[0]);
        Assert.Equal(4, sheet.Barrel.Events.Count);
        vm.Undo();
        Assert.Equal(5, sheet.Barrel.Events.Count);
    }

    [Fact]
    public void The_open_load_is_linked_to_a_barrel_and_its_chrono_strings_go_on_the_barrels_round_count()
    {
        double a = 41.0 * Gr, b = 41.5 * Gr;
        using var sheet = new Sheet(before: s =>
        {
            AddStrings(s.Load!, (a, [800, 810, 790]), (b, [820, 830]), (43 * Gr, [850, 851]));
            AddStrings(s.Load!, (a, [802, 804]));   // the same charge again, on another sheet: the same line
            var plans = new[] { PlanOf(s.Link, a), PlanOf(s.Link, b) };
            Assert.True(RangePlans.Open(s.Store).Change(f => f.Plans.AddRange(plans)));
            Assert.True(RangeDays.Open(s.Store).Change(f => f.Days.AddRange(
                [DayOn(s.Link, "2026-06-10", plans[0].Id, 85000), DayOn(s.Link, "2026-07-01", plans[1].Id, 101000, RangeDay.SeaLevel)])));
        });
        var vm = sheet.Vm;
        vm.NewRifle();
        Assert.Equal(Loc.F("Rifles.OpenLoadUsesNone", sheet.Load!.Title), vm.OpenLoadText);
        Assert.True(vm.CanUseForOpenLoad);
        Assert.False(vm.HasVelocity);
        Assert.Equal(Loc.T("Rifles.VelocityNoLoads"), vm.VelocityNote);
        // the barrel's dated firings
        vm.FittedText = "2026-06-01";
        Assert.True(vm.Commit());
        vm.NewDate = "2026-06-10"; vm.NewAmount = "50"; vm.AddEvent();
        vm.NewDate = "2026-07-01"; vm.NewAmount = "100"; vm.AddEvent();
        var bytes = File.ReadAllBytes(sheet.Link.Path);
        vm.UseForOpenLoad();
        Assert.Contains(Loc.F("Rifles.NowUses", sheet.Load.Title), sheet.Said);
        Assert.True(vm.OpenLoadUsesThis);
        Assert.Equal(sheet.Link.Path, Assert.Single(vm.Loads).Path);
        Assert.Equal(LinkState.Found, vm.Loads[0].State);
        Assert.Equal(sheet.Load.Title, vm.Loads[0].Title.Split(" · ")[0]);
        // the load file is not changed by the link
        Assert.Equal(bytes, File.ReadAllBytes(sheet.Link.Path));
        Assert.True(vm.HasVelocity);
        var points = vm.VelocityChart.Series.SelectMany(s => s.Points).OrderBy(p => p.Rounds).ToList();
        Assert.Equal([(50.0, 800.0, 10.0), (50.0, 803.0, Math.Round(Math.Sqrt(2), 6)), (150.0, 825.0, Math.Round(Math.Sqrt(50), 6))],
            points.Select(p => (p.Rounds, Math.Round(p.Value, 6), Math.Round(p.Whisker!.Value, 6))).ToList());
        Assert.Equal(2, vm.VelocityChart.Series.Count);   // a line per charge
        Assert.Equal(2, vm.VelocityChart.Series[0].Points.Count);
        Assert.Equal(Loc.F("Rifles.VelocityCaption", "m/s"), vm.VelocityCaption);
        Assert.Equal(Loc.F("Rifles.VelocityNotDated", 1), vm.VelocityNote);
        Assert.Contains("800", vm.VelocitySpoken);
        // the air of the newest linked range day: its pressure is a sea-level one, so it is left as it was
        vm.AirFromRangeDay();
        Assert.Equal("21.0", vm.AirTempText);
        Assert.Equal("40", vm.HumidityText);
        Assert.Equal(Format.In(101325, RangeDays.PressureUnit(UnitSet.Metric)), vm.PressureText);
        Assert.Contains(Loc.F("Rifles.AirTakenSeaLevel", EntryDates.Show("2026-07-01", Loc.Culture)), sheet.Said);
        // stop using: the line and the chart go
        vm.StopUsing(vm.Loads[0]);
        Assert.False(vm.HasLoads);
        Assert.False(vm.HasVelocity);
        Assert.Empty(RifleStore.Open(new SideStore(sheet.Store.Folder)).Data.Uses);
    }

    // The note says which of the range day's values were used and which were left as they were
    [Theory]
    [InlineData("none", "Rifles.AirTakenNoPressure")]
    [InlineData("humidity", "Rifles.AirTakenNoHumidity")]
    [InlineData("both", "Rifles.AirTakenTempOnly")]
    [InlineData("all", "Rifles.AirTaken")]
    public void Review240_S3_air_from_a_range_day_says_which_values_were_left_as_they_were(string missing, string key)
    {
        using var sheet = new Sheet(before: s =>
        {
            var plan = PlanOf(s.Link, 41.0 * Gr);
            Assert.True(RangePlans.Open(s.Store).Change(f => f.Plans.Add(plan)));
            var day = DayOn(s.Link, "2026-07-01", plan.Id, missing is "humidity" or "all" ? 90000 : null);
            if (missing is "humidity" or "both") day.HumidityPct = null;
            Assert.True(RangeDays.Open(s.Store).Change(f => f.Days.Add(day)));
        });
        var vm = sheet.Vm;
        vm.NewRifle();
        vm.FittedText = "2026-06-01";
        Assert.True(vm.Commit());
        vm.UseForOpenLoad();
        vm.AirTempText = "15"; vm.PressureText = Format.In(95000, RangeDays.PressureUnit(UnitSet.Metric)); vm.HumidityText = "70";
        string pressureBefore = vm.PressureText;
        vm.AirFromRangeDay();
        Assert.Equal("21.0", vm.AirTempText);
        Assert.Contains(Loc.F(key, EntryDates.Show("2026-07-01", Loc.Culture)), sheet.Said);
        // the values the day does not have stay as they were typed
        Assert.Equal(missing is "humidity" or "all" ? Format.In(90000, RangeDays.PressureUnit(UnitSet.Metric)) : pressureBefore, vm.PressureText);
        Assert.Equal(missing is "humidity" or "both" ? "70" : "40", vm.HumidityText);
    }

    [Fact]
    public async Task A_moved_load_is_shown_moved_and_found_again()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewRifle();
        vm.UseForOpenLoad();
        string old = sheet.Link.Path;
        // Moved into a folder below its old one: the search looks near the old place first and stops after
        // LoadLinks.MaxFiles files, and the folder above holds every other test's files in a full run.
        string to = Path.Combine(Path.GetDirectoryName(old)!, "moved", Path.GetFileName(old));
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        sheet.Load!.Dispose();
        sheet.Load = null;
        File.Move(old, to);
        vm.Close();
        vm.SearchFolders = () => [Path.GetDirectoryName(to)!];
        vm.Open(UnitSet.Metric);
        var row = Assert.Single(vm.Loads);
        Assert.Equal(LinkState.Moved, row.State);
        Assert.True(row.CanFind);
        await vm.FindAgain(row);
        Assert.Contains(Loc.F("Rifles.FoundAt", to), sheet.Said);
        Assert.Equal(to, Assert.Single(vm.Loads).Path);
        Assert.Equal(LinkState.Found, vm.Loads[0].State);
    }

    [Fact]
    public void A_result_that_lands_after_the_sheet_closed_writes_nothing_into_it()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewRifle();
        Assert.True(vm.HasStability);
        Assert.Equal("", vm.VelocityHint);
        Assert.Equal(Loc.T("Rifles.NoVelocity"), vm.StabilityNote);
        // a result that lands while it is open shows its muzzle velocity
        sheet.Load!.Recompute();
        Drain(sheet.Load, sheet.Posted);
        Assert.NotEqual("", vm.VelocityHint);
        Assert.True(vm.HasSg);
        string sg = vm.SgText;
        // one that lands after it closed changes nothing
        vm.Close();
        Assert.False(vm.IsOpen);
        sheet.Load.SetBase(Fields.BulletWeight, sheet.Load.GetBase(Fields.BulletWeight) * 1.5);
        Drain(sheet.Load, sheet.Posted);
        Assert.Equal(sg, vm.SgText);
        vm.Open(UnitSet.Metric);
        Assert.NotEqual(sg, vm.SgText);   // opened again, it shows the load as it is now
    }

    [Fact]
    public void A_damaged_rifles_file_is_kept_beside_it_and_said_and_the_sheet_still_opens()
    {
        var store = new SideStore(TestHome.NewFolder("rifles-damaged"));
        File.WriteAllText(store.PathOf(RifleStore.Name), "{ \"schema\": 1, \"rifles\": [ { \"id\": \"r\", \"name\": \"Kept\", \"barrels\": [ { \"id\": \"b\", \"lengthM\": \"x\", \"events\": [ { \"id\": 1 }, { \"id\": \"e\", \"kind\": \"fired\", \"rounds\": 40 } ] } ] }, 7 ] }");
        using var sheet = new Sheet(load: false, before: s => s.Vm.Store = () => store);
        var vm = sheet.Vm;
        Assert.True(vm.HasFileNote);
        Assert.Contains(vm.FileNote, sheet.Problems);
        Assert.Equal("Kept", Assert.Single(vm.Rifles).Title);
        Assert.Equal(Loc.F("Rifles.Rounds", "40"), vm.RoundsText);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Rifles_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Rifles.Store = () => new SideStore(TestHome.NewFolder("shell-rifles"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Rifles.NewRifleAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Rifles.NewRifleAction")).Run();
        Assert.True(shell.Rifles.IsOpen);
        Assert.True(shell.Rifles.HasSelected);
        Assert.True(shell.AnyOverlay);
        shell.Rifles.Name = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Rifles.IsOpen);
        Assert.Equal("typed, not left", shell.Rifles.Data!.Rifles[0].Name);   // closing writes the draft
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Rifles.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Rifles.Title"));
    }

    // ── wording ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_key_made_from_a_name_exists_and_the_store_names_the_file()
    {
        foreach (var k in BarrelEvent.Kinds) Assert.True(Loc.Has("Rifles.Kind." + k), k);
        foreach (var b in Enum.GetValues<TwistBand>()) Assert.True(Loc.Has("Rifles.Band." + b), b.ToString());
        Assert.True(Loc.Has("Store.Kind." + RifleStore.Name));
        Assert.Contains("rifles.json.damaged-1", SideBook<RifleFile>.NoticeFor(RifleStore.Name, SideProblem.FromBak, "/d/rifles.json.damaged-1"));
    }

    [Fact]
    public void The_rifles_texts_give_no_load_advice_say_model_estimate_and_never_GRT_in_any_language()
    {
        var english = Loc.Texts("en").Where(p => p.Key.StartsWith("Rifles.") || p.Key == "Store.Kind.rifles").ToList();
        Assert.True(english.Count > 150);
        foreach (var (key, text) in english)
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "cup", "GRT" })
                Assert.False(text.Contains(word, StringComparison.OrdinalIgnoreCase), $"{key}: {word}");
        Assert.Contains("model estimate", Loc.T("Rifles.StabilityIntro"), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Model estimate", Loc.T("Rifles.StabilityModel"));
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var (key, en) in english)
            {
                Assert.True(texts.TryGetValue(key, out var t) && t.Trim().Length > 0, $"{code} {key}");
                Assert.DoesNotContain("GRT", t);
                // translated, except words that are the same in that language (Sg, a unit, a number)
                if (code != "en" && en.Length > 14) Assert.True(t != en, $"{code} {key} is not translated");
            }
        }
    }
}
