using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;

namespace Ogive.Tests;

/// <summary>The predicted velocity SD beside each measured string. The measured SD's 90 %
/// interval is the chi-square one (checked against the printed table); the prediction is GMP's engine through the
/// Monte Carlo at the string's charge and at the powder temperature of the range day it was shot on (the plan link,
/// or the user's pick, kept in string-days.json); the comparison says only inside or outside, per string.</summary>
[Collection("Language")]
public sealed partial class Round15MeasuredTests
{
    const double Gr = 0.00006479891;
    static int _copies;

    static LoadSession OpenCopy(string example)
    {
        string path = Path.Combine(TestHome.NewFolder("measured-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    /// <summary>A load with no measurement sheet of its own, given one sheet with a string per (mass, velocities).</summary>
    static LoadSession WithStrings(params (double MassKg, double[] Ms)[] strings)
    {
        var s = OpenCopy(GmpLoads.Examples[0]);
        Assert.Empty(MeasuredSpread.Strings(s.Doc));
        long id = Measurements.NewSheet(s.Doc, "Ladder");
        foreach (var (mass, ms) in strings)
        {
            int c = Measurements.AddCharge(s.Doc, id);
            if (mass > 0) Assert.True(Measurements.SetChargeMass(s.Doc, id, c, mass));
            Assert.True(Measurements.AddShots(s.Doc, id, c, ms.Select(v => (v, (double?)null)).ToList()));
        }
        return s;
    }

    static double LoadCharge(LoadSession s) => LoadEdit.GetBase(s.Doc, Fields.Charge);

    /// <summary>A powder temperature as the section writes it (metric).</summary>
    static string T(double c)
    {
        var u = RangeDays.TemperatureUnit(UnitSet.Metric);
        return $"{Format.In(c, u, 1)} {Format.Label(u)}";
    }

    static double OwnTemp(LoadSession s) => MonteCarlo.OwnValue(s.Doc.Snapshot(), McInput.Temperature);

    sealed class Sheet : IDisposable
    {
        public readonly SpreadsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("measured-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly LoadSession Load;
        public Sheet(LoadSession load, bool spread = true, Action<Sheet>? before = null)
        {
            Load = load;
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.NewSeed = () => 4242;
            before?.Invoke(this);
            Vm.Open(UnitSet.Metric);
            if (spread)
            {
                Vm.Rows.Single(r => r.Input == McInput.Charge).On = true;
                Vm.Rows.Single(r => r.Input == McInput.Charge).SdText = "0.02";
                Vm.SamplesText = "200";
                Assert.True(Vm.Commit());
            }
        }
        public MeasuredViewModel M => Vm.Measured;
        public LoadLink Link => LoadLinks.For(Load)!;
        public void Days(params RangeDay[] days) => Assert.True(RangeDays.Open(Store).Change(f => f.Days.AddRange(days)));
        public void Plans(params RangePlan[] plans) => Assert.True(RangePlans.Open(Store).Change(f => f.Plans.AddRange(plans)));
        public void Reopen() { Vm.Close(); Assert.False(Vm.IsOpen); Vm.Open(UnitSet.Metric); }
        public void Dispose() => Load.Dispose();
    }

    static RangeDay Day(LoadLink link, string date, double powderC, string plan = "") => new()
    {
        Id = RangeDays.NewId(), Date = date, AirTempC = 10, AmmoTemp = RangeDay.Measured, AmmoTempC = powderC, Load = link, Plan = plan,
    };

    static RangePlan Plan(LoadLink link, params double[] massesKg) => new()
    {
        Id = RangePlans.NewId(), Name = "Plan", Created = "2026-12-05", Source = RangePlan.Typed, Shots = 5, Seed = 77, Load = link,
        Charges = massesKg.Select(m => new PlanCharge { MassKg = m }).ToList(),
    };

    static ChargeSpread Spread(params double[] ms) => ShotStats.Of(new Charge("", 0, "", false, ms.Select(v => new Shot("", v, 0, "")).ToList()));

    /// <summary>Ten velocities with SD exactly 10 m/s: mean 800, ±√90 on each side.</summary>
    static double[] TenWithSd10()
    {
        double d = Math.Sqrt(90.0);
        return Enumerable.Range(0, 10).Select(i => 800 + (i % 2 == 0 ? d : -d)).ToArray();
    }

    // ── the interval against the table ──

    [Fact]
    public void The_measured_interval_is_the_chi_square_one_of_the_printed_table()
    {
        var m = Spread(TenWithSd10());
        Assert.Equal(10, m.Shots);
        Assert.Equal(10, m.SdMs!.Value, 9);
        // 10·√(9/16.919) … 10·√(9/3.325)
        Assert.Equal(7.293, m.SdLowMs!.Value, 2);
        Assert.Equal(16.452, m.SdHighMs!.Value, 2);
        // n = 20, s = 10: 10·√(19/30.144) … 10·√(19/10.117)
        var (lo, hi) = ShotStats.SdInterval(10, 20);
        Assert.Equal(7.939, lo!.Value, 2);
        Assert.Equal(13.704, hi!.Value, 2);
        // n = 5, s = 12: 12·√(4/9.488) … 12·√(4/0.711)
        (lo, hi) = ShotStats.SdInterval(12, 5);
        Assert.Equal(7.792, lo!.Value, 2);
        Assert.Equal(28.468, hi!.Value, 2);
    }

    // ── inside or outside ──

    [Fact]
    public void The_predicted_SD_is_inside_below_or_above_the_interval_and_its_ends_count_as_inside()
    {
        var m = Spread(TenWithSd10());
        double lo = m.SdLowMs!.Value, hi = m.SdHighMs!.Value;
        Assert.Equal(SdVerdict.Inside, MeasuredSpread.Compare(10, m));
        Assert.Equal(SdVerdict.Inside, MeasuredSpread.Compare(lo, m));
        Assert.Equal(SdVerdict.Inside, MeasuredSpread.Compare(hi, m));
        Assert.Equal(SdVerdict.MeasuredBigger, MeasuredSpread.Compare(Math.BitDecrement(lo), m));
        Assert.Equal(SdVerdict.MeasuredBigger, MeasuredSpread.Compare(2, m));
        Assert.Equal(SdVerdict.PredictedBigger, MeasuredSpread.Compare(Math.BitIncrement(hi), m));
        Assert.Equal(SdVerdict.PredictedBigger, MeasuredSpread.Compare(40, m));
        Assert.Equal(SdVerdict.NoPrediction, MeasuredSpread.Compare(null, m));
        Assert.Equal(SdVerdict.NoPrediction, MeasuredSpread.Compare(double.NaN, m));
    }

    [Fact]
    public void One_shot_has_no_interval_and_few_shots_are_said_to_give_a_wide_one()
    {
        var one = Spread(800);
        Assert.Equal(SdVerdict.TooFewShots, MeasuredSpread.Compare(5, one));
        Assert.Null(one.SdLowMs);
        // three shots: an interval, and wide
        var three = Spread(795, 800, 806);
        Assert.True(three.Few);
        Assert.NotEqual(SdVerdict.TooFewShots, MeasuredSpread.Compare(5, three));
        Assert.True(three.SdHighMs!.Value / three.SdLowMs!.Value > 5);

        double m = 2 * Gr * 20;
        using var sheet = new Sheet(WithStrings((m, [800]), (m + Gr, [795, 800, 806]), (m + 2 * Gr, TenWithSd10())));
        var rows = sheet.M.Rows;
        Assert.Equal(3, rows.Count);
        Assert.Equal(Loc.T("Spreads.Measured.OneShot"), rows[0].FewNote);
        Assert.Equal("–", rows[0].MeasuredSd);
        Assert.Equal("–", rows[0].MeasuredInterval);
        Assert.Equal(Loc.F("Spreads.Measured.FewShots", Format.Number(3, 0)), rows[1].FewNote);
        Assert.Equal("", rows[2].FewNote);
        Assert.Equal(Loc.F("Spreads.Measured.Interval", Format.Number(three.SdLowMs.Value, 1), Format.Number(three.SdHighMs.Value, 1)), rows[1].MeasuredInterval);
    }

    [Fact]
    public async Task Each_string_gets_its_own_verdict_and_never_a_word_about_the_load()
    {
        double own;
        using (var probe = OpenCopy(GmpLoads.Examples[0])) own = LoadCharge(probe);
        // one string far wider than a 0.02 g charge spread explains, one far tighter (two shots the same)
        using var sheet = new Sheet(WithStrings((own, [700, 760, 820, 880, 940, 1000]), (own, [800, 800.01, 800, 800.01, 800, 800.01])));
        var m = sheet.M;
        Assert.True(m.CanCompare);
        await m.Compare();
        Assert.True(m.HasResult);
        Assert.Equal(SdVerdict.MeasuredBigger, m.Rows[0].Verdict);
        Assert.Equal(Loc.T("Spreads.Measured.MeasuredBigger"), m.Rows[0].VerdictText);
        Assert.Equal(SdVerdict.PredictedBigger, m.Rows[1].Verdict);
        Assert.Equal(Loc.T("Spreads.Measured.PredictedBigger"), m.Rows[1].VerdictText);
        // the plain words: something not in the model, no guess at which; never good or bad
        string en = Loc.T("Spreads.Measured.MeasuredBigger");
        foreach (var word in new[] { "neck tension", "primer", "rifle" }) Assert.Contains(word, en, StringComparison.OrdinalIgnoreCase);
        foreach (var row in m.Rows)
            foreach (var bad in new[] { " good", " bad", "safe", "consistent", "best" })
                Assert.DoesNotContain(bad, row.VerdictText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(sheet.Said, s => s == Loc.F("Spreads.Measured.Spoken", "2", "0", "1", "1"));
        // both at the load's charge and the sheet's temperature: one run, the Spreads sheet's own
        Assert.Same(m.Rows[0].Result, m.Rows[1].Result);
        var direct = MonteCarlo.Run(sheet.Load.Doc.Snapshot(), sheet.Load.Settings, sheet.Vm.CurrentSpreads, sheet.Vm.CurrentOptions, ct: TestContext.Current.CancellationToken);
        Assert.Equal(direct.Velocity, m.Rows[0].Result!.Velocity);
        Assert.Equal(Format.Number(direct.VelocityStats!.Sd!.Value, 1), m.Rows[0].PredictedSd);
    }

    // ── the range day's powder temperature ──

    [Fact]
    public async Task A_string_on_a_range_days_plan_is_predicted_at_its_charge_and_that_days_powder_temperature()
    {
        double own;
        using (var probe = OpenCopy(GmpLoads.Examples[0])) own = LoadCharge(probe);
        double mass = own - 0.5 * Gr;
        RangeDay? day = null;
        using var sheet = new Sheet(WithStrings((mass, [790, 795, 800, 805, 810])), before: s =>
        {
            var plan = Plan(s.Link, own - Gr, mass, own);
            s.Plans(plan);
            day = Day(s.Link, "2026-11-20", 35, plan.Id);
            s.Days(Day(s.Link, "2026-10-01", -5), day);   // another day, on no plan
        });
        var m = sheet.M;
        var row = Assert.Single(m.Rows);
        var str = MeasuredSpread.Strings(sheet.Load.Doc).Single();
        var found = MeasuredSpread.DayOf(str, "", MeasuredSpread.DaysOf(SideStore.ReadOne(RangeDays.Kind, sheet.Store.PathOf(RangeDays.Name)), sheet.Link),
            SideStore.ReadOne(RangePlans.Kind, sheet.Store.PathOf(RangePlans.Name)));
        Assert.Equal(DaySource.Plan, found.Source);
        Assert.Equal(day!.Id, found.Day!.Id);
        Assert.Equal(35, row.TempC);
        Assert.Equal(Loc.F("Spreads.Measured.FromPlan", T(35)), row.DayText);

        await m.Compare();
        row = Assert.Single(m.Rows);   // the rows are filled again with the result
        var r = row.Result!;
        Assert.Equal(35, r.CentreTempC);
        // bit for bit the Monte Carlo on the load at the string's charge, centred on the day's 35 °C
        var load = sheet.Load.Doc.Snapshot();
        var at = MeasuredSpread.LoadFor(load, mass);
        Assert.Equal(mass, LoadEdit.GetBase(new LoadDocument(new XDocument(at)), Fields.Charge));
        Assert.Equal(own, LoadEdit.GetBase(sheet.Load.Doc, Fields.Charge));   // the load itself is not changed
        var direct = MonteCarlo.Run(at, sheet.Load.Settings, sheet.Vm.CurrentSpreads, sheet.Vm.CurrentOptions with { CentreTempC = 35 }, ct: TestContext.Current.CancellationToken);
        Assert.Equal(direct.Velocity, r.Velocity);
        Assert.Equal(direct.VelocityStats!.Sd, r.VelocityStats!.Sd);
        // its own (every spread at zero) is GMP's simulation at that charge and temperature, and not the sheet's
        var gmp = Simulation.Run(RangeRun.AtTemperature(at, 35), LadderSweep.Pinned(RangeRun.AtTemperature(at, 35), sheet.Load.Settings));
        Assert.Equal(gmp.Result.MuzzleVelocity, r.OwnVelocity);
        var sheetTemp = MonteCarlo.Run(at, sheet.Load.Settings, sheet.Vm.CurrentSpreads, sheet.Vm.CurrentOptions, ct: TestContext.Current.CancellationToken);
        Assert.NotEqual(sheetTemp.OwnVelocity, r.OwnVelocity);

        // the sheet's temperature said on purpose: no plan link is looked for, and the prediction goes (a temperature changed)
        Assert.Equal(StringDays.SheetTemperature, row.DayChoices[1].Id);
        row.DayPick = row.DayChoices[1];
        sheet.Reopen();
        row = Assert.Single(m.Rows);
        Assert.Null(row.TempC);
        Assert.False(row.HasPrediction);
        Assert.Equal(Loc.F("Spreads.Measured.FromSheetPicked", T(OwnTemp(sheet.Load))), row.DayText);
        Assert.Equal(StringDays.SheetTemperature, row.DayPick!.Id);
    }

    [Fact]
    public void Several_days_whose_plans_hold_the_charge_take_none_and_say_so()
    {
        double mass = 40 * Gr;
        using var sheet = new Sheet(WithStrings((mass, [800, 805, 810])), before: s =>
        {
            var a = Plan(s.Link, mass);
            var b = Plan(s.Link, mass, 41 * Gr);
            s.Plans(a, b);
            s.Days(Day(s.Link, "2026-11-01", 20, a.Id), Day(s.Link, "2026-11-02", 30, b.Id));
        });
        var row = Assert.Single(sheet.M.Rows);
        Assert.Null(row.TempC);
        Assert.Equal(Loc.F("Spreads.Measured.PlanSeveral", T(OwnTemp(sheet.Load))), row.DayText);
        // a string with no mass is never matched through a plan
        var noMass = new MeasuredString(0, "Ladder", 0, "x", 0, Spread(800, 801));
        var days = MeasuredSpread.DaysOf(SideStore.ReadOne(RangeDays.Kind, sheet.Store.PathOf(RangeDays.Name)), sheet.Link);
        Assert.Equal(2, days.Count);
        var plans = SideStore.ReadOne(RangePlans.Kind, sheet.Store.PathOf(RangePlans.Name));
        Assert.Equal(DaySource.None, MeasuredSpread.DayOf(noMass, "", days, plans).Source);
        Assert.Equal(DaySource.None, MeasuredSpread.DayOf(noMass with { MassKg = 39 * Gr }, "", days, plans).Source);
        Assert.Equal(DaySource.PickedSheet, MeasuredSpread.DayOf(noMass, StringDays.SheetTemperature, days, plans).Source);
        Assert.Equal(DaySource.Picked, MeasuredSpread.DayOf(noMass, days[1].Id, days, plans).Source);
        Assert.Equal(DaySource.None, MeasuredSpread.DayOf(noMass, "gone", days, plans).Source);
    }

    [Fact]
    public void A_picked_day_is_kept_in_the_side_file_and_its_temperature_used()
    {
        double mass = 40 * Gr;
        RangeDay? cold = null;
        using var sheet = new Sheet(WithStrings((mass, [800, 805, 810, 799])), before: s => s.Days(Day(s.Link, "2026-11-01", 20), cold = Day(s.Link, "2026-12-01", -10)));
        var row = Assert.Single(sheet.M.Rows);
        Assert.Null(row.TempC);
        Assert.True(row.CanPick);
        Assert.Equal(3, row.DayChoices.Count);   // found by itself (the sheet's temperature), then the two days
        row.DayPick = row.DayChoices.Single(c => c.Id == cold!.Id);
        var f = SideStore.ReadOne(StringDays.Kind, sheet.Store.PathOf(StringDays.Name))!;
        Assert.Equal(cold!.Id, StringDays.PickOf(f, sheet.Link, "Ladder", 0, 0, mass));
        sheet.Reopen();
        row = Assert.Single(sheet.M.Rows);
        Assert.Equal(-10, row.TempC);
        Assert.Equal(cold.Id, row.DayPick!.Id);
        Assert.Equal(Loc.F("Spreads.Measured.FromPick", T(-10)), row.DayText);
        // with no day found by itself, "found by itself" is the sheet's temperature: picking it takes the pick away
        Assert.DoesNotContain(row.DayChoices, c => c.Id == StringDays.SheetTemperature);
        row.DayPick = row.DayChoices[0];
        f = SideStore.ReadOne(StringDays.Kind, sheet.Store.PathOf(StringDays.Name))!;
        Assert.Empty(f.Loads);
        Assert.Empty(sheet.Problems);
    }

    // ── no measured data, no spreads ──

    [Fact]
    public void A_load_with_no_measured_strings_shows_none_and_cannot_compare()
    {
        using var sheet = new Sheet(OpenCopy(GmpLoads.Examples[0]));
        var m = sheet.M;
        Assert.Empty(m.Rows);
        Assert.False(m.HasStrings);
        Assert.False(m.CanCompare);
        Assert.Equal("", m.CompareNote);
        Assert.False(File.Exists(sheet.Store.PathOf(StringDays.Name)));
        // a charge with no shot that counts is no string
        long id = Measurements.NewSheet(sheet.Load.Doc, "Empty");
        Measurements.AddCharge(sheet.Load.Doc, id);
        Assert.Empty(MeasuredSpread.Strings(sheet.Load.Doc));
    }

    [Fact]
    public async Task With_no_spread_entered_there_is_nothing_to_compare()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, [800, 805, 810])), spread: false);
        var m = sheet.M;
        Assert.True(m.HasStrings);
        Assert.False(m.CanCompare);
        Assert.Equal(Loc.T("Spreads.Measured.NeedsSpread"), m.CompareNote);
        await m.Compare();
        Assert.False(m.HasResult);
        Assert.Null(m.Rows[0].Result);
    }

    // ── late results ──

    [Fact]
    public async Task A_result_that_comes_after_the_sheet_closed_is_dropped()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, [800, 805, 810, 795, 802])));
        var m = sheet.M;
        var gate = new TaskCompletionSource();
        m.RunWork = async work => { await gate.Task; return work(); };
        var run = m.Compare();
        Assert.True(m.Running);
        sheet.Vm.Close();
        Assert.False(sheet.Vm.IsOpen);
        Assert.False(m.Running);
        gate.SetResult();
        await run;
        Assert.False(m.HasResult);
        Assert.All(m.Rows, r => Assert.Null(r.Result));
        Assert.Empty(sheet.Said);
        sheet.Vm.Open(UnitSet.Metric);
        Assert.False(m.HasResult);
        Assert.True(m.CanCompare);
    }

    [Fact]
    public async Task A_result_for_spreads_that_changed_while_it_ran_is_dropped_and_a_kept_one_goes_with_a_change()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, [800, 805, 810, 795, 802])));
        var m = sheet.M;
        var gate = new TaskCompletionSource();
        m.RunWork = async work => { await gate.Task; return work(); };
        var run = m.Compare();
        sheet.Vm.Rows.Single(r => r.Input == McInput.Charge).SdText = "0.03";
        Assert.True(sheet.Vm.Commit());
        Assert.False(m.Running);
        gate.SetResult();
        await run;
        Assert.False(m.HasResult);
        Assert.Equal("", m.RunNote);
        // a finished one stays while nothing changes, and goes when the spreads change
        m.RunWork = work => Task.Run(work);
        await m.Compare();
        Assert.True(m.HasResult);
        sheet.Vm.Relocalize();
        Assert.True(m.HasResult);
        sheet.Vm.Rows.Single(r => r.Input == McInput.Charge).SdText = "0.04";
        Assert.True(sheet.Vm.Commit());
        Assert.False(m.HasResult);
    }

    // ── the predicted ES and the side file ──

    [Fact]
    public void The_predicted_ES_is_GMPs_ES_of_string_sized_groups_averaged()
    {
        using var s = OpenCopy(GmpLoads.Examples[0]);
        var spreads = new McSpreads(new McSpread(true, 0.02e-3), new McSpread(false, 0), new McSpread(false, 0), new McSpread(false, 0), new McSpread(false, 0));
        var r = MonteCarlo.Run(s.Doc.Snapshot(), s.Settings, spreads, new McOptions(Samples: 200, Seed: 9), ct: TestContext.Current.CancellationToken);
        var ran = r.Velocity.Where((v, i) => r.Outcome[i] == McOutcome.Ran && v > 0).ToList();
        double sum = 0;
        int groups = ran.Count / 5;
        for (int g = 0; g < groups; g++)
        {
            var part = ran.Skip(g * 5).Take(5).ToList();
            sum += part.Max() - part.Min();
        }
        Assert.Equal(sum / groups, MeasuredSpread.EsFor(r, 5)!.Value, 9);
        Assert.Null(MeasuredSpread.EsFor(r, 1));
        Assert.Null(MeasuredSpread.EsFor(r, ran.Count));   // one group only
        Assert.True(MeasuredSpread.EsFor(r, 10) > MeasuredSpread.EsFor(r, 3));
    }

    [Fact]
    public void The_side_file_keeps_one_pick_per_string_and_follows_a_moved_load()
    {
        var link = new LoadLink { Path = "/a/load.grtload", Caliber = "c", Bullet = "b", Powder = "p", FileName = "load" };
        link.Fingerprint = LoadLinks.FingerprintOf(link);
        var f = new StringDaysFile();
        StringDays.Pick(f, link, "Ladder", 0, 0, 40 * Gr, "d1", _ => false);
        StringDays.Pick(f, link, "Ladder", 0, 0, 40 * Gr, "d2", _ => false);
        StringDays.Pick(f, link, "Ladder", 0, 1, 41 * Gr, StringDays.SheetTemperature, _ => false);
        Assert.Equal(2, Assert.Single(f.Loads).Strings.Count);
        Assert.Equal("d2", StringDays.PickOf(f, link, "Ladder", 0, 0, 40 * Gr));
        Assert.Equal("", StringDays.PickOf(f, link, "Other", 0, 0, 40 * Gr));
        Assert.Equal("", StringDays.PickOf(f, link, "Ladder", 1, 0, 40 * Gr));   // the second sheet titled "Ladder"
        // moved: found by identity and relinked
        var moved = new LoadLink { Path = "/b/load.grtload", Caliber = "c", Bullet = "b", Powder = "p", FileName = "load", Fingerprint = link.Fingerprint };
        Assert.Equal("d2", StringDays.PickOf(f, moved, "Ladder", 0, 0, 40 * Gr));
        StringDays.Pick(f, moved, "Ladder", 0, 0, 40 * Gr, "", _ => false);
        Assert.Equal("/b/load.grtload", Assert.Single(f.Loads).Load.Path);
        Assert.Single(f.Loads[0].Strings);
        // tidy: nulls made empty; a place or mass out of range names no string and is dropped, not held in range (where it
        // could take another string's pick); empty picks and loads dropped
        f.Loads.Add(new LoadStringDays { Load = new LoadLink { Path = "" }, Strings = [new StringDay { Day = "x" }] });
        f.Loads[0].Strings.Add(new StringDay { Sheet = null!, Charge = 3, MassKg = 42 * Gr, Day = "d3" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = -4, MassKg = 40 * Gr, Day = "d4" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = StringDays.MaxCharge + 1, MassKg = 40 * Gr, Day = "d5" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = 1, MassKg = double.NaN, Day = "d6" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = 1, MassKg = -Gr, Day = "d7" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = 1, MassKg = 1, Day = "d8" });
        f.Loads[0].Strings.Add(new StringDay { Sheet = "s", Charge = 1, MassKg = 0, Day = "" });
        StringDays.Tidy(f);
        var l = Assert.Single(f.Loads);
        Assert.Equal(["d3", StringDays.SheetTemperature], l.Strings.Select(s => s.Day).Order(StringComparer.Ordinal));
        Assert.Contains(l.Strings, s => s.Sheet == "" && s.Charge == 3 && s.MassKg == 42 * Gr && s.Day == "d3");
    }
}
