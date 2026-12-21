using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Equipment;
using Xunit;
using EquipStore = Ogive.Core.Store.Equipment;

namespace Ogive.Tests;

/// <summary>The Equipment sheet. Scale checks with their drift and a "check your scale" reminder,
/// powder thrower tests (GMP's mean, SD and ES, and the velocity cost through the Monte Carlo on GMP's engine, to
/// the last digit), two chronographs on the same shots, die settings and upkeep by round count. Reminders never block.</summary>
public class Round47EquipmentTests
{
    static readonly DateOnly Day = new(2026, 12, 6);
    static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

    static int _copies;
    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("equip-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    sealed class Sheet : IDisposable
    {
        public readonly EquipmentViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load = null, UnitSet? units = null, string? tab = null)
        {
            Load = load;
            Store = new SideStore(TestHome.NewFolder("equip-sheet"));
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(units ?? UnitSet.Metric, tab);
        }
        public EquipmentFile Stored => SideStore.ReadOne(EquipStore.Kind, Store.PathOf(EquipStore.Name))!;
        public EquipField Field(string id) => Vm.Fields.Single(f => f.Id == id);
        public void Type(string id, string text) { Field(id).Text = text; Assert.True(Vm.Commit(), id); }
        public void Tab(string id) => Vm.ChooseTab(Vm.Tabs.Single(t => t.Id == id));
        public void Dispose() => Load?.Dispose();
    }

    // ── the side file ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_file_is_tidied_numbers_out_of_range_go_ids_stay_unique_and_the_upkeep_count_holds()
    {
        var f = new EquipmentFile
        {
            Scales = [new ScaleRecord { Id = "x", CheckKg = 5, ToleranceKg = -1, EveryDays = 0, Checks = [new ScaleCheck { Id = "x", ReadKg = double.NaN }] }],
            Chronos = [new ChronoPair { Id = "x", Shots = [new ChronoShot(), new ChronoShot { A = 900, B = 99999 }, new ChronoShot(), new ChronoShot { B = -1 }] }],
            Upkeep = [new UpkeepTask { Id = "", Rounds = 100, DoneAt = 500, Every = 0 }],
        };
        EquipStore.Tidy(f);
        var s = f.Scales[0];
        Assert.Null(s.CheckKg);
        Assert.Null(s.ToleranceKg);
        Assert.Null(s.EveryDays);
        Assert.Null(s.Checks[0].ReadKg);
        var ids = new[] { s.Id, f.Chronos[0].Id, f.Upkeep[0].Id };   // records are unique across the file, checks within their scale
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.All(ids, id => Assert.False(string.IsNullOrWhiteSpace(id)));
        Assert.Equal(2, f.Chronos[0].Shots.Count);   // a shot neither read stays in its line between two; at the end it goes
        Assert.Null(f.Chronos[0].Shots[0].A ?? f.Chronos[0].Shots[0].B);
        Assert.Equal(900, f.Chronos[0].Shots[1].A);
        Assert.Null(f.Chronos[0].Shots[1].B);
        Assert.Equal(100, f.Upkeep[0].DoneAt);
        Assert.Null(f.Upkeep[0].Every);
    }

    // ── GMP's statistics ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_throws_mean_SD_and_ES_are_GMPs_ChargeStats_to_the_last_digit()
    {
        var gr = UnitCatalog.Grain.Factor;
        double[] throws = [42.1 * gr, 41.9 * gr, 42.3 * gr, 42.0 * gr, 41.8 * gr, 42.2 * gr];
        var mine = EquipmentMath.Of(throws)!;
        var gmp = ChargeStats.For(new Charge("", 0, "", false, throws.Select(t => new Shot("", t, 0, "")).ToList()), null)!.Velocity!;
        Assert.Equal(Bits(gmp.Avg), Bits(mine.Avg));
        Assert.Equal(Bits(gmp.Sd!.Value), Bits(mine.Sd!.Value));
        Assert.Equal(Bits(gmp.Es), Bits(mine.Es));
        Assert.Null(EquipmentMath.Of([]));
        Assert.Null(EquipmentMath.Of([42 * gr])!.Sd);   // one throw: no SD, as GMP
    }

    [Fact]
    public void Throws_typed_in_grains_are_kept_in_kg_and_the_sheet_shows_GMPs_numbers()
    {
        using var sheet = new Sheet(units: UnitSet.Imperial, tab: EquipmentViewModel.ThrowerTab);
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Equip.Throw.Empty"), vm.EmptyText);
        vm.New();
        Assert.True(vm.HasSelected);
        sheet.Type("throws", "42.1\n41.9\n\n42.3");
        Assert.Equal("gr", sheet.Field("throws").Unit);
        var kept = sheet.Stored.Throws.Single().ThrowsKg;
        Assert.Equal([42.1, 41.9, 42.3], kept.Select(k => Math.Round(k / UnitCatalog.Grain.Factor, 9)));
        var st = EquipmentMath.Of(kept)!;
        Assert.Equal(Format.In(st.Avg, UnitCatalog.Grain), vm.ThrowMean);
        Assert.Equal(Format.In(st.Sd!.Value, UnitCatalog.Grain, 3), vm.ThrowSd);
        Assert.Equal(Format.In(st.Es, UnitCatalog.Grain), vm.ThrowEs);
        Assert.Equal("3", vm.ThrowCount);
        // a line that does not read is marked and not written
        sheet.Field("throws").Text = "42.1\nabc";
        Assert.True(sheet.Field("throws").Bad);
        Assert.False(vm.Commit());
        Assert.Equal(3, sheet.Stored.Throws.Single().ThrowsKg.Count);
    }

    // ── what a thrower's spread costs: the model, GMP's engine ─────────────────────────────────────────────

    [Fact]
    public void The_cost_is_round_15s_Monte_Carlo_on_GMPs_engine_to_the_last_digit()
    {
        var load = Round15McTests.Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        double sd = 0.1 * UnitCatalog.Grain.Factor;
        var mine = EquipmentMath.Cost(load, settings, sd, ct: TestContext.Current.CancellationToken);
        var direct = MonteCarlo.Run(load, settings, McSpreads.None.With(McInput.Charge, new McSpread(true, sd)),
            new McOptions(MonteCarlo.DefaultSamples, 1), null, TestContext.Current.CancellationToken);
        Assert.Equal(direct.Ran, mine.Ran);
        Assert.Equal(direct.Velocity.Length, mine.Velocity.Length);
        for (int i = 0; i < direct.Velocity.Length; i++) Assert.Equal(Bits(direct.Velocity[i]), Bits(mine.Velocity[i]));
        Assert.Equal(Bits(direct.VelocityStats!.Sd!.Value), Bits(mine.VelocityStats!.Sd!.Value));
        Assert.Equal(Bits(direct.PressureStats!.Sd!.Value), Bits(mine.PressureStats!.Sd!.Value));
        // the load as it is: GMP's own result
        var gmp = Interior.Run(load, settings);
        Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(mine.OwnVelocity));
        Assert.True(mine.VelocityStats.Sd > 0);
        // only the charge is varied
        var spreads = EquipmentMath.CostSpreads(sd);
        Assert.Equal(sd, spreads.Charge.Sd);
        Assert.True(spreads.Charge.On);
        Assert.False(spreads.CaseVolume.On || spreads.BulletWeight.On || spreads.Seating.On || spreads.Temperature.On);
    }

    [Fact]
    public void A_spread_of_zero_gives_GMPs_own_result_in_every_sample()
    {
        var load = Round15McTests.Xml(GmpLoads.Examples[0]);
        var settings = new Settings();
        var gmp = Interior.Run(load, settings);
        var r = MonteCarlo.Run(load, settings, EquipmentMath.CostSpreads(0), new McOptions(50, EquipmentMath.CostSeed, Workers: 2), null,
            TestContext.Current.CancellationToken);
        Assert.All(r.Velocity, v => Assert.Equal(Bits(gmp.MuzzleVelocity), Bits(v)));
        Assert.All(r.Pressure, p => Assert.Equal(Bits(gmp.MaxPressure), Bits(p)));
    }

    [Fact]
    public void The_sheet_runs_the_cost_on_the_open_load_shows_a_model_estimate_and_leaves_the_load_alone()
    {
        using var sheet = new Sheet(OpenCopy(), tab: EquipmentViewModel.ThrowerTab);
        var vm = sheet.Vm;
        byte[] before = File.ReadAllBytes(sheet.Load!.Path!);
        vm.New();
        Assert.False(vm.CanRun);
        Assert.Equal(Loc.T("Equip.Throw.TooFew"), vm.RunNote);
        sheet.Type("throws", "2.70\n2.74\n2.66\n2.72\n2.68");
        Assert.True(vm.CanRun);
        vm.RunCommand.Execute(null);
        Assert.True(vm.HasCost);
        var kept = sheet.Stored.Throws.Single().ThrowsKg;
        var direct = EquipmentMath.Cost(sheet.Load.Doc.Snapshot(), sheet.Load.Settings, EquipmentMath.Of(kept)!.Sd!.Value, ct: TestContext.Current.CancellationToken);
        var v = UnitSet.Metric.Result(Quantity.Velocity);
        Assert.Equal(Format.Number(direct.VelocityStats!.Sd!.Value / v.Factor, Math.Max(1, v.Decimals)), vm.CostVelocitySd);
        Assert.Equal(Loc.F("Equip.Throw.CostHeader", Format.Number(MonteCarlo.DefaultSamples, 0), "1"), vm.CostHeader);
        Assert.Contains(sheet.Said, s => s == Loc.F("Equip.Throw.RanSpoken", vm.ThrowSd, vm.MassUnit, vm.CostVelocitySd, vm.SpeedUnit));
        Assert.Equal(before, File.ReadAllBytes(sheet.Load.Path!));
        // a changed throw drops the result
        sheet.Type("throws", "2.70\n2.74\n2.66\n2.72\n2.60");
        Assert.False(vm.HasCost);
        // no load: nothing to run
        sheet.Load.Dispose();
        sheet.Load = null;
        sheet.Type("note", "no load now");
        Assert.False(vm.CanRun);
        Assert.Equal(Loc.T("Equip.Throw.NoLoad"), vm.RunNote);
    }

    // ── the scale ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_scale_reminds_when_never_checked_past_its_interval_or_off_its_tolerance()
    {
        var s = new ScaleRecord { Id = "s", CheckKg = 0.050, EveryDays = 30, ToleranceKg = 0.0001 };
        var st = EquipmentMath.State(s, Day);
        Assert.True(st.NeverChecked && st.Remind);
        s.Checks.Add(new ScaleCheck { Id = "a", Date = "2026-11-20", ReadKg = 0.05005 });
        st = EquipmentMath.State(s, Day);
        Assert.Equal(16, st.DaysSince);
        Assert.False(st.Overdue || st.OffTolerance || st.Remind);
        Assert.Equal(0.05005 - 0.050, st.LastDriftKg!.Value, 15);
        s.Checks.Add(new ScaleCheck { Id = "b", Date = "2026-10-01", ReadKg = 0.0503 });   // older: not the last
        Assert.False(EquipmentMath.State(s, Day).OffTolerance);
        Assert.Equal([0.0503 - 0.050, 0.05005 - 0.050], EquipmentMath.Drifts(s));
        Assert.True(EquipmentMath.State(s, Day.AddDays(15)).Overdue);
        s.Checks.Add(new ScaleCheck { Id = "c", Date = "2026-12-06", ReadKg = 0.0498 });
        st = EquipmentMath.State(s, Day);
        Assert.True(st.OffTolerance && st.Remind);
        Assert.Equal(0, st.DaysSince);
    }

    [Fact]
    public void Logging_checks_on_the_sheet_draws_the_drift_and_says_check_your_scale()
    {
        using var sheet = new Sheet(units: UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.IsScaleTab);
        vm.New();
        Assert.Equal(Loc.F("Equip.Reminder", "1", "0"), vm.Reminder);
        sheet.Type("check", "771.6");      // a 50 g weight, in grains
        sheet.Type("tolerance", "0.2");
        sheet.Type("every", "60");
        vm.CheckDateText = "2026-11-01";
        vm.CheckReadText = "771.7";
        vm.AddCheck();
        vm.CheckDateText = "2026-12-05";
        vm.CheckReadText = "772.0";
        vm.AddCheck();
        var s = sheet.Stored.Scales.Single();
        Assert.Equal(2, s.Checks.Count);
        Assert.Equal(2, vm.Drifts!.Length);
        Assert.Equal(0.1, vm.Drifts[0], 9);
        Assert.Equal(0.4, vm.Drifts[1], 9);
        Assert.Equal(0.2, vm.DriftTolerance, 9);
        Assert.True(vm.ScaleRemind);
        Assert.Contains(Loc.T("Equip.Scale.Off"), vm.ScaleState);
        Assert.Contains(sheet.Said, x => x == Loc.F("Equip.Scale.Logged", vm.ScaleState));
        Assert.Equal(Loc.F("Equip.Reminder", "1", "0"), vm.Reminder);
        Assert.Equal(2, vm.Checks.Count);
        Assert.True(vm.Checks[0].Off);   // newest first
        vm.RemoveCheck(vm.Checks[0]);
        Assert.False(vm.ScaleRemind);
        Assert.Equal("", vm.Reminder);
        // a reading that does not read is not logged
        vm.CheckReadText = "heavy";
        Assert.True(vm.CheckReadBad);
        vm.AddCheck();
        Assert.Single(sheet.Stored.Scales.Single().Checks);
        // the reminder never blocks: the sheet closes
        vm.Undo();
        Assert.True(vm.ScaleRemind);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    // ── two chronographs ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Two_chronographs_agree_by_the_offset_the_SD_of_the_differences_and_the_limits()
    {
        var p = new ChronoPair
        {
            Shots = [new() { A = 800, B = 803 }, new() { A = 810, B = 812 }, new() { A = 805, B = 809 }, new() { A = 790 }, new() { B = 820 }],
        };
        var ag = EquipmentMath.Agree(p)!;
        Assert.Equal(3, ag.Pairs);
        Assert.Equal(1, ag.OnlyA);
        Assert.Equal(1, ag.OnlyB);
        Assert.Equal(3.0, ag.OffsetMs, 12);
        Assert.Equal(1.0, ag.SdMs!.Value, 12);
        Assert.Equal(3 - 1.96, ag.LowMs!.Value, 12);
        Assert.Equal(3 + 1.96, ag.HighMs!.Value, 12);
        var gmpA = EquipmentMath.Of([800, 810, 805])!;
        Assert.Equal(Bits(gmpA.Sd!.Value), Bits(ag.A.Sd!.Value));
        Assert.Null(EquipmentMath.Agree(new ChronoPair { Shots = [new() { A = 800 }] }));
        Assert.Null(EquipmentMath.Agree(new ChronoPair { Shots = [new() { A = 800, B = 801 }] })!.SdMs);
    }

    [Fact]
    public void Readings_typed_line_by_line_pair_up_and_a_dash_is_a_missed_shot()
    {
        using var sheet = new Sheet(tab: EquipmentViewModel.ChronoTab);
        var vm = sheet.Vm;
        vm.New();
        sheet.Type("nameA", "Magneto");
        sheet.Type("a", "800\n810\n-\n805");
        sheet.Type("b", "803\n812\n820\n809");
        var shots = sheet.Stored.Chronos.Single().Shots;
        Assert.Equal(4, shots.Count);
        Assert.Null(shots[2].A);
        Assert.Equal(820, shots[2].B);
        Assert.True(vm.HasAgreement);
        Assert.Equal("3", vm.AgreePairs);
        Assert.Equal("+3.0", vm.AgreeOffset);
        Assert.Equal("Magneto", vm.AgreeHeaderA);
        Assert.Equal(Loc.T("Equip.Chrono.B"), vm.AgreeHeaderB);
        Assert.Equal(Loc.F("Equip.Chrono.Missed", "0", "1"), vm.AgreeNote);
        // shown again as typed
        Assert.Equal("800\n810\n-\n805", sheet.Field("a").Text);
        // B ahead of A shown in ft/s
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("+" + Format.Number(3 / UnitSet.Imperial.Result(Quantity.Velocity).Factor, 1), vm.AgreeOffset);
    }

    // ── dies, upkeep ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_die_set_takes_the_open_loads_cartridge_and_keeps_the_settings_typed()
    {
        using var load = OpenCopy();
        using var sheet = new Sheet(load, tab: EquipmentViewModel.DiesTab);
        sheet.Vm.New();
        string caliber = LoadLinks.IdentityOf(load).Caliber;
        Assert.Equal(caliber, sheet.Stored.Dies.Single().Cartridge);
        sheet.Type("sizerRing", "mark at 2 o'clock");
        sheet.Type("seaterSetting", "0.312 in on the micrometer");
        var d = sheet.Stored.Dies.Single();
        Assert.Equal("mark at 2 o'clock", d.SizerRing);
        Assert.Equal("0.312 in on the micrometer", d.SeaterSetting);
        Assert.Equal(caliber, sheet.Vm.Rows.Single().Title);
    }

    [Fact]
    public void An_upkeep_task_counts_rounds_shows_due_and_starts_again_when_marked_done()
    {
        using var sheet = new Sheet(tab: EquipmentViewModel.UpkeepTab);
        var vm = sheet.Vm;
        vm.New();
        sheet.Type("what", "Barrel");
        sheet.Type("task", "Clean");
        sheet.Type("every", "150");
        vm.AddRoundsText = "100";
        vm.AddRounds();
        Assert.Equal(100, sheet.Stored.Upkeep.Single().Rounds);
        Assert.False(vm.UpkeepDue);
        Assert.Equal(Loc.F("Equip.Upkeep.Left", "50"), vm.Rows.Single().Detail);
        vm.AddRoundsText = "60";
        vm.AddRounds();
        Assert.True(vm.UpkeepDue);
        Assert.True(vm.Rows.Single().Due);
        Assert.Equal(Loc.F("Equip.Reminder", "0", "1"), vm.Reminder);
        vm.MarkDone();
        var u = sheet.Stored.Upkeep.Single();
        Assert.Equal(160, u.DoneAt);
        Assert.Equal("2026-12-06", u.DoneDate);
        Assert.False(vm.UpkeepDue);
        Assert.Equal(new UpkeepState(0, 150, false), EquipmentMath.State(u));
        vm.AddRoundsText = "0";
        Assert.True(vm.AddRoundsBad);
    }

    // ── undo, the shell ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_change_is_one_undo_step_and_a_box_that_does_not_read_keeps_the_sheet_open()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.New();
        sheet.Type("name", "Bench scale");
        Assert.Equal("Bench scale", vm.Rows.Single().Title);
        vm.Undo();
        Assert.Equal(Loc.T("Equip.Scale.Unnamed"), vm.Rows.Single().Title);
        vm.Redo();
        Assert.Equal("Bench scale", sheet.Stored.Scales.Single().Name);
        vm.Delete();
        Assert.Empty(sheet.Stored.Scales);
        vm.Undo();
        Assert.Single(sheet.Stored.Scales);
        sheet.Field("every").Text = "a month";
        Assert.True(sheet.Field("every").Bad);
        vm.Close();
        Assert.True(vm.IsOpen);
        sheet.Field("every").Text = "";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Null(sheet.Stored.Scales.Single().EveryDays);
    }

    [Fact]
    public void Equipment_opens_from_the_search_box_on_each_region_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        var folder = TestHome.NewFolder("shell-equip");
        shell.Equipment.Store = () => new SideStore(folder);
        foreach (var (key, tab) in new[] { ("Equip.Action.Scale", EquipmentViewModel.ScaleTab), ("Equip.Action.Thrower", EquipmentViewModel.ThrowerTab),
                     ("Equip.Action.Chrono", EquipmentViewModel.ChronoTab), ("Equip.Action.Dies", EquipmentViewModel.DiesTab), ("Equip.Action.Upkeep", EquipmentViewModel.UpkeepTab) })
        {
            shell.ShowPalette();
            shell.Palette.Query = Loc.T(key);
            shell.Palette.Items.First(i => i.Title == Loc.T(key)).Run();
            Assert.True(shell.Equipment.IsOpen, key);
            Assert.Equal(tab, shell.Equipment.Tab);
            Assert.True(shell.SheetHoldsLoad);
            Assert.True(shell.Escape());
            Assert.False(shell.Equipment.IsOpen);
        }
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Equip.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Equip.Title"));
        shell.Palette.Close();
        shell.OpenEquipment(EquipmentViewModel.DiesTab);
        shell.Equipment.New();
        shell.Equipment.Fields.Single(f => f.Id == "press").Text = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Equipment.IsOpen);
        Assert.Equal("typed, not left", shell.Equipment.Data!.Dies.Single().Press);
        Assert.False(shell.MustAskToQuit);
    }

    [Fact]
    public void A_reminder_due_never_asks_before_quitting_and_never_holds_a_sheet_open()
    {
        var shell = TestHome.Shell();
        var folder = TestHome.NewFolder("shell-equip-due");
        EquipStore.Open(new SideStore(folder)).Change(f => f.Upkeep.Add(new UpkeepTask { Id = "u", What = "Barrel", Every = 10, Rounds = 50 }), out _);
        shell.Equipment.Store = () => new SideStore(folder);
        shell.OpenEquipment(EquipmentViewModel.UpkeepTab);
        Assert.True(shell.Equipment.UpkeepDue);
        Assert.True(shell.Equipment.HasReminder);
        Assert.False(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Equipment.IsOpen);
    }

    [Fact]
    public void Every_language_has_the_equipment_words_with_the_same_placeholders_and_none_of_the_banned_words()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        static Dictionary<string, string> Read(string f) => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!;
        var en = Read(Path.Combine(dir, "en.json"));
        var keys = en.Keys.Where(k => k.StartsWith("Equip.", StringComparison.Ordinal)).Append("Store.Kind.equipment").ToList();
        Assert.True(keys.Count > 100);
        Assert.DoesNotContain(keys, k => System.Text.RegularExpressions.Regex.IsMatch(en[k], @"\b(safe|best|recommended|optimal)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        Assert.Contains("model estimate", en["Equip.Throw.RanSpoken"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("check your scale", en["Equip.Scale.Off"], StringComparison.OrdinalIgnoreCase);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        static string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Order());
        foreach (var file in files)
        {
            var lang = Read(file);
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Holes(en[k]), Holes(v!));
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
            }
        }
    }
}
