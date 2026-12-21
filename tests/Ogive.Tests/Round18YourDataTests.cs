using System.Text.Json;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Your data sheet. Every save kept and restorable as a new save, two versions field
/// by field, two to four loads compared through GMP's engine to the last digit, a bundle whose load file is byte-exact
/// and whose import never overwrites without asking, and dated backups of the side files with a keep-count.</summary>
public class Round18YourDataTests
{
    /// <summary>The path is found now, so a GMP checkout without its example loads skips the test here.</summary>
    static Func<XDocument> Loader(string name)
    {
        string path = GmpLoads.Path_(name);
        return () => XDocument.Load(path);
    }

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A load saved by GMP's own code, with an identity made up here and a charge.</summary>
    static string SaveLoad(string folder, string name, double chargeKg = 0.0028)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        s.SetBase(Fields.Charge, chargeKg);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    static void Resave(string path, double chargeKg)
    {
        using var s = LoadSession.Open(path);
        s.SetBase(Fields.Charge, chargeKg);
        s.Save(path);
    }

    sealed class Sheet
    {
        public readonly YourDataViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [], Replaced = [], Opened = [];
        public string Answer = "primary";
        public LoadSession? Current;

        public Sheet(string? folder = null)
        {
            Store = new SideStore(folder ?? TestHome.NewFolder("yourdata"));
            Vm.Store = () => Store;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Confirm = (_, _, _, _, _, _) => Task.FromResult(Answer);
            Vm.FileReplaced = Replaced.Add;
            Vm.OpenLoad = Opened.Add;
            Vm.CurrentLoad = () => Current;
            Vm.OpenLoads = () => Current == null ? [] : [Current];
            Vm.FileWork = work => Task.FromResult(work());
            Vm.RunCompare = work => Task.FromResult(work());
        }

        public LoadVersion? Keep(string path, string how = LoadHistory.HowSaved)
        {
            using var s = LoadSession.Open(path);
            return Vm.Keep(s, how);
        }
    }

    // ── history ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_save_is_kept_once_and_each_version_reads_back_byte_exact()
    {
        var t = new Sheet();
        string path = SaveLoad(TestHome.NewFolder("loads"), "History");
        byte[] first = File.ReadAllBytes(path);
        Assert.NotNull(t.Keep(path, LoadHistory.HowOpened));
        Assert.Null(t.Keep(path));   // the same bytes again: nothing added
        Resave(path, 0.0029);
        byte[] second = File.ReadAllBytes(path);
        Assert.NotEqual(first, second);
        Assert.NotNull(t.Keep(path));

        var record = Assert.Single(t.Vm.History.Data.Loads);
        Assert.Equal(2, record.Versions.Count);
        Assert.Equal([LoadHistory.HowOpened, LoadHistory.HowSaved], record.Versions.Select(v => v.How));
        Assert.Equal(first, LoadHistory.Get(t.Store, record.Versions[0].Hash));
        Assert.Equal(second, LoadHistory.Get(t.Store, record.Versions[1].Hash));
        Assert.NotNull(LoadHistory.OpenVersion(t.Store, record.Versions[0]));
        // the index reads back from disk as written
        var back = t.Store.Read(LoadHistory.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        Assert.Equal(record.Versions.Select(v => v.Hash), Assert.Single(back.Data.Loads).Versions.Select(v => v.Hash));
    }

    [Fact]
    public void Two_versions_differ_field_by_field_and_only_changes_shows_just_the_charge()
    {
        string folder = TestHome.NewFolder("diff");
        var a = GrtLoadFile.Open(SaveLoad(folder, "A", 0.0028));
        var b = GrtLoadFile.Open(SaveLoad(folder, "B", 0.0029));
        var all = LoadDiff.Of(a, b, UnitSet.Metric);
        var changed = LoadDiff.Of(a, b, UnitSet.Metric, onlyChanged: true);
        Assert.True(all.Count > changed.Count);
        var row = Assert.Single(changed);
        Assert.Equal(Fields.Charge.Label, row.Label);
        Assert.True(row.Changed);
        Assert.NotEqual(row.Before, row.After);
        Assert.Empty(LoadDiff.Of(a, a, UnitSet.Metric, onlyChanged: true));
        // the table holds up to four loads, a column each
        var table = LoadDiff.Table([a, b, a], UnitSet.Metric, onlyChanged: true);
        Assert.All(table, r => Assert.Equal(3, r.Values.Count));
    }

    [Fact]
    public async Task A_restore_writes_the_old_version_back_as_a_new_save_and_says_so()
    {
        var t = new Sheet();
        string path = SaveLoad(TestHome.NewFolder("loads"), "Restore");
        byte[] old = File.ReadAllBytes(path);
        t.Keep(path, LoadHistory.HowOpened);
        Resave(path, 0.0030);
        t.Keep(path);
        using var open = LoadSession.Open(path);
        t.Current = open;
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.HistoryTab);
        Assert.Equal(2, t.Vm.Versions.Count);
        Assert.True(t.Vm.Versions[0].Latest);
        Assert.Equal(t.Vm.Versions[1], t.Vm.DiffFrom);
        Assert.Contains(t.Vm.DiffLines, l => l.Label == Fields.Charge.Label && l.Changed);

        var older = t.Vm.Versions[1];
        await t.Vm.RestoreCommand.ExecuteAsync(older);
        Assert.Equal(old, File.ReadAllBytes(path));
        var versions = Assert.Single(t.Vm.History.Data.Loads).Versions;
        Assert.Equal(3, versions.Count);   // nothing overwritten: the restore is a new version
        Assert.Equal(LoadHistory.HowRestored, versions[^1].How);
        Assert.Equal(older.Version.Id, versions[^1].From);
        Assert.Equal(older.Version.Hash, versions[^1].Hash);
        Assert.Equal(path, Assert.Single(t.Replaced));
        Assert.Single(t.Said);
        Assert.Empty(t.Problems);
        Assert.Equal(3, t.Vm.Versions.Count);
    }

    [Fact]
    public async Task A_cancelled_restore_writes_nothing()
    {
        var t = new Sheet { Answer = "cancel" };
        string path = SaveLoad(TestHome.NewFolder("loads"), "Cancel");
        t.Keep(path);
        Resave(path, 0.0031);
        t.Keep(path);
        byte[] now = File.ReadAllBytes(path);
        t.Vm.Open(UnitSet.Metric);
        await t.Vm.RestoreCommand.ExecuteAsync(t.Vm.Versions[1]);
        Assert.Equal(now, File.ReadAllBytes(path));
        Assert.Equal(2, Assert.Single(t.Vm.History.Data.Loads).Versions.Count);
        Assert.Empty(t.Replaced);
    }

    [Fact]
    public async Task The_shell_keeps_a_version_on_open_and_on_each_save()
    {
        using var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-history"));
        shell.YourData.Store = () => store;
        string path = SaveLoad(TestHome.NewFolder("loads"), "Shell");
        shell.OpenPath(path);
        await shell.YourData.Keeping;   // The version is written off the screen's thread
        Assert.Single(Assert.Single(shell.YourData.History.Data.Loads).Versions);
        shell.Session!.SetBase(Fields.Charge, 0.0032);
        await shell.SaveAsync();
        await shell.YourData.Keeping;
        var versions = Assert.Single(shell.YourData.History.Data.Loads).Versions;
        Assert.Equal([LoadHistory.HowOpened, LoadHistory.HowSaved], versions.Select(v => v.How));
        Assert.Equal(File.ReadAllBytes(path), LoadHistory.Get(store, versions[^1].Hash));
    }

    // ── compare ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Compare_runs_each_load_through_GMPs_engine_to_the_last_digit()
    {
        var settings = new Settings();
        var picks = GmpLoads.Examples.Select(n => new CompareSource("file:" + n, n, Loader(n))).ToList();
        var run = YourDataViewModel.Run(picks, settings, Ct);
        Assert.Equal(picks.Count, run.Sims.Count);
        for (int i = 0; i < picks.Count; i++)
        {
            var gmp = Interior.Run(XDocument.Load(GmpLoads.Path_(GmpLoads.Examples[i])), settings);
            var sim = run.Sims[i]!;
            Assert.True(sim.HasNumbers);
            Assert.Equal(gmp.MuzzleVelocity, sim.Result.MuzzleVelocity);
            Assert.Equal(gmp.MaxPressure, sim.Result.MaxPressure);
            Assert.Equal(gmp.MuzzleEnergy, sim.Result.MuzzleEnergy);
            Assert.Equal(gmp.LoadRatio, sim.Result.LoadRatio);
            Assert.Equal(gmp.MuzzleTime, sim.Result.MuzzleTime);
        }
    }

    [Fact]
    public async Task The_compare_table_shows_GMPs_numbers_and_overlays_a_curve_per_load()
    {
        var t = new Sheet();
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.CompareTab);
        Assert.Equal(YourDataViewModel.MinSlots, t.Vm.Slots.Count);
        t.Vm.AddSlotCommand.Execute(null);
        Assert.Equal(3, t.Vm.Slots.Count);
        for (int i = 0; i < 3; i++)
        {
            string n = GmpLoads.Examples[i];
            var src = new CompareSource("file:" + n, n, Loader(n));
            t.Vm.CompareSources.Add(src);
            t.Vm.Slots[i].Source = src;
        }
        Assert.True(t.Vm.CanCompare);
        await t.Vm.CompareCommand.ExecuteAsync(null);
        Assert.True(t.Vm.HasCompare);
        Assert.Equal(3, t.Vm.CompareHeads.Count);
        var mv = t.Vm.CompareResults[0];
        for (int i = 0; i < 3; i++)
        {
            var gmp = Interior.Run(XDocument.Load(GmpLoads.Path_(GmpLoads.Examples[i])), new Settings());
            Assert.Equal(Format.Velocity(gmp.MuzzleVelocity, UnitSet.Metric), mv.Cells[i].Text);
        }
        Assert.True(t.Vm.HasCurves);
        Assert.Equal(2, t.Vm.ComparePressure.Overlays.Count);
        Assert.Equal(2, t.Vm.CompareVelocity.Overlays.Count);
        Assert.Contains(t.Vm.CompareInputs, l => l.Changed);
        // a slot changed: the table no longer stands for the slots
        t.Vm.Slots[2].Source = t.Vm.CompareSources[0];
        Assert.False(t.Vm.HasCompare);
    }

    [Fact]
    public async Task A_late_compare_result_never_writes_into_a_closed_sheet()
    {
        var t = new Sheet();
        var gate = new TaskCompletionSource<CompareRun>();
        Func<CompareRun>? work = null;
        t.Vm.RunCompare = w => { work = w; return gate.Task; };
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.CompareTab);
        for (int i = 0; i < 2; i++)
        {
            string n = GmpLoads.Examples[i];
            var src = new CompareSource("file:" + n, n, Loader(n));
            t.Vm.CompareSources.Add(src);
            t.Vm.Slots[i].Source = src;
        }
        var picks = t.Vm.Slots.Select(s => s.Source!).ToList();
        var running = t.Vm.CompareCommand.ExecuteAsync(null);
        Assert.True(t.Vm.Running);
        Assert.NotNull(work);
        t.Vm.Close();
        Assert.False(t.Vm.IsOpen);
        // the run ends after the sheet closed, with numbers (as a run past its last cancellation check would)
        gate.SetResult(YourDataViewModel.Run(picks, new Settings(), CancellationToken.None));
        await running;
        Assert.False(t.Vm.HasCompare);
        Assert.Null(t.Vm.LastRun);
        Assert.Empty(t.Vm.CompareResults);
    }

    // ── bundles ──────────────────────────────────────────────────────────────────────────────────────────────────

    static (SideStore Store, string Path, string PlanId, string DayId) LoadWithRecords(string name)
    {
        var store = new SideStore(TestHome.NewFolder("bundle-src"));
        string path = SaveLoad(TestHome.NewFolder("loads"), name);
        var id = LoadLinks.Read(path)!;
        var link = LoadLinks.Of(path, id);
        var plan = new RangePlan { Id = "plan1", Name = "Ladder", Load = link, Charges = [new PlanCharge { MassKg = 0.0028 }] };
        var day = new RangeDay { Id = "day1", Date = "2026-12-05", Place = "Range", Plan = plan.Id, Load = link };
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(plan), out _));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(day), out _));
        Assert.True(BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lotA", Name = "Lot A", Cartridge = "6.5 Test", Count = 50 });
            f.Uses.Add(new BrassUse { Lot = "lotA", Load = link });
        }, out _));
        return (store, path, plan.Id, day.Id);
    }

    [Fact]
    public void A_bundle_carries_the_load_byte_exact_and_its_records_follow_it_to_where_it_is_imported()
    {
        var (src, path, planId, dayId) = LoadWithRecords("Bundled");
        byte[] bytes = File.ReadAllBytes(path);
        var content = Bundles.Gather(src, bytes, path, LoadLinks.Read(path)!);
        Assert.Single(content.Plans.Plans);
        Assert.Single(content.Days.Days);
        Assert.Single(content.Brass.Lots);
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Bundled" + Bundles.Extension);
        Bundles.Write(content, bundle);

        var dst = new SideStore(TestHome.NewFolder("bundle-dst"));
        var read = Bundles.Read(bundle, dst.Folder, out var problem);
        Assert.NotNull(read);
        Assert.Equal(bytes, read!.Load);
        Assert.Equal("Bundled.grtload", read.FileName);
        string dest = Path.Combine(TestHome.NewFolder("imported"), read.FileName);
        Assert.False(Bundles.Taken(dst, dest));
        var changed = Bundles.Import(dst, read, dest);
        Assert.Equal(bytes, File.ReadAllBytes(dest));   // GMP's file, byte for byte
        Assert.Contains(RangePlans.Name, changed);
        var plans = dst.Read(RangePlans.Kind).Data;
        var plan = Assert.Single(plans.Plans);
        Assert.Equal(planId, plan.Id);
        Assert.Equal(Path.GetFullPath(dest), plan.Load.Path);
        var day = Assert.Single(dst.Read(RangeDays.Kind).Data.Days);
        Assert.Equal(dayId, day.Id);
        Assert.Equal(plan.Id, day.Plan);
        var brass = dst.Read(BrassLots.Kind).Data;
        Assert.Equal("lotA", Assert.Single(brass.Lots).Id);
        Assert.Equal(Path.GetFullPath(dest), Assert.Single(brass.Uses).Load.Path);
        Assert.Empty(Directory.GetFiles(dst.Folder, ".ogive-open-*"));
        Assert.True(Bundles.Taken(dst, dest));
    }

    // The new side files travel in the bundle too
    [Fact]
    public void A_bundle_carries_the_waits_groups_handgun_cast_equipment_and_hands_records_and_adds_bench_records_by_id()
    {
        var (src, path, _, _) = LoadWithRecords("Sides");
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        Assert.True(RangeWaitsStore.Open(src).Change(f => f.Loads.Add(new LoadWaits { Load = link,
            Strings = [new WaitString { Key = "b1", Title = "1", Shots = [new WaitShot { N = 1, VelocityMs = 800 }] }] }), out _));
        Assert.True(GroupStatsStore.Open(src).Change(f => f.Loads.Add(new LoadGroupStats { Load = link,
            Together = [new GroupPick { Sheet = "A", Group = "1" }], Charges = [new GroupCharge { Sheet = "A", Group = "1", ChargeKg = 0.0028 }] }), out _));
        Assert.True(Ogive.Core.Store.Handguns.Open(src).Change(f =>
        {
            f.Guns.Add(new Handgun { Id = "g1", Name = "Bench gun" });
            f.Loads.Add(new LoadHandgun { Load = link, VelocityMs = 300, Crimps = [new CrimpEntry { Id = "c1" }] });
        }, out _));
        Assert.True(CastLog.Open(src).Change(f =>
        {
            f.Slugs.Add(new CastSlug { Id = "s1", Name = "Barrel slug" });
            f.Slugs.Add(new CastSlug { Id = "s2", Name = "Other slug" });
            f.Casts.Add(new CastEntry { Id = "k1", Mix = "WW", Slug = "s1" });
            f.Casts.Add(new CastEntry { Id = "k2", Mix = "Other" });
            f.Loads.Add(new CastLoad { Load = link, Notes = [new LeadingNote { Id = "n1", Cast = "k1", Level = LeadingNote.Light }] });
        }, out _));
        Assert.True(Ogive.Core.Store.Equipment.Open(src).Change(f => f.Scales.Add(new ScaleRecord { Id = "sc1", Name = "Bench scale" }), out _));
        Assert.True(RangeHandsStore.Open(src).Change(f => f.CoolShotS = 90, out _));

        var content = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Equal(["k1"], content.Cast.Casts.Select(x => x.Id));   // only the casting the load's notes name, and its slug
        Assert.Equal(["s1"], content.Cast.Slugs.Select(x => x.Id));
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Sides" + Bundles.Extension);
        Bundles.Write(content, bundle);

        // the store it goes into has a gun and a scale of the same ids already, and hands-free settings of its own
        var dst = new SideStore(TestHome.NewFolder("bundle-dst"));
        Assert.True(Ogive.Core.Store.Handguns.Open(dst).Change(f => f.Guns.Add(new Handgun { Id = "g1", Name = "Mine" }), out _));
        Assert.True(Ogive.Core.Store.Equipment.Open(dst).Change(f => f.Scales.Add(new ScaleRecord { Id = "sc1", Name = "My scale" }), out _));
        Assert.True(RangeHandsStore.Open(dst).Change(f => f.CoolShotS = 30, out _));

        var read = Bundles.Read(bundle, dst.Folder, out _);
        Assert.NotNull(read);
        string dest = Path.Combine(TestHome.NewFolder("imported"), read!.FileName);
        Assert.False(Bundles.Taken(dst, dest));
        var changed = Bundles.Import(dst, read, dest);
        Assert.Contains(RangeWaitsStore.Name, changed);
        Assert.Contains(GroupStatsStore.Name, changed);
        Assert.Contains(CastLog.Name, changed);
        Assert.DoesNotContain(RangeHandsStore.Name, changed);
        string full = Path.GetFullPath(dest);
        Assert.Equal(full, Assert.Single(dst.Read(RangeWaitsStore.Kind).Data.Loads).Load.Path);
        Assert.Equal(800, Assert.Single(dst.Read(RangeWaitsStore.Kind).Data.Loads).Strings.Single().Shots.Single().VelocityMs);
        Assert.Equal(full, Assert.Single(dst.Read(GroupStatsStore.Kind).Data.Loads).Load.Path);
        var guns = dst.Read(Ogive.Core.Store.Handguns.Kind).Data;
        Assert.Equal("Mine", Assert.Single(guns.Guns).Name);   // a gun already there keeps its own content
        Assert.Equal("c1", Assert.Single(Assert.Single(guns.Loads, l => l.Load.Path == full).Crimps).Id);
        var cast = dst.Read(CastLog.Kind).Data;
        Assert.Equal("k1", Assert.Single(cast.Casts).Id);
        Assert.Equal("s1", Assert.Single(cast.Slugs).Id);
        Assert.Equal("k1", Assert.Single(Assert.Single(cast.Loads).Notes).Cast);
        Assert.Equal("My scale", Assert.Single(dst.Read(Ogive.Core.Store.Equipment.Kind).Data.Scales).Name);
        Assert.Equal(30, dst.Read(RangeHandsStore.Kind).Data.CoolShotS);   // this computer's settings stay
        Assert.True(Bundles.Taken(dst, dest));

        // into a store with no hands-free settings, the bundle's come in, and new bench records are added
        var fresh = new SideStore(TestHome.NewFolder("bundle-dst"));
        var read2 = Bundles.Read(bundle, fresh.Folder, out _)!;
        var changed2 = Bundles.Import(fresh, read2, Path.Combine(TestHome.NewFolder("imported"), read2.FileName));
        Assert.Contains(RangeHandsStore.Name, changed2);
        Assert.Equal(90, fresh.Read(RangeHandsStore.Kind).Data.CoolShotS);
        Assert.Equal("Bench gun", Assert.Single(fresh.Read(Ogive.Core.Store.Handguns.Kind).Data.Guns).Name);
        Assert.Equal("Bench scale", Assert.Single(fresh.Read(Ogive.Core.Store.Equipment.Kind).Data.Scales).Name);
    }

    // The conditions, weather logs and optics records travel in the bundle too
    [Fact]
    public void A_bundle_carries_the_load_conditions_its_weather_logs_and_its_zeros_with_their_scopes()
    {
        var (src, path, _, _) = LoadWithRecords("Conditions");
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        string other = SaveLoad(TestHome.NewFolder("loads"), "OtherZero");
        var otherLink = LoadLinks.Of(other, LoadLinks.Read(other)!);
        Assert.True(StringConditions.Open(src).Change(f => f.Loads.Add(new LoadStringConditions { Load = link,
            Strings = [new StringCondition { Id = "c1", Sheet = "A", MassKg = 0.0028, Date = "2026-06-01", From = "10:00", To = "10:20", AirTempC = 21 }] }), out _));
        static WeatherReading At(string at) => new() { At = at, AirTempC = 20 };
        Assert.True(WeatherLogs.Open(src).Change(f =>
        {
            f.Logs.Add(new WeatherLog { Id = "w1", Name = "June", Readings = [At("2026-06-01T09:55:00"), At("2026-06-01T10:30:00")] });
            f.Logs.Add(new WeatherLog { Id = "w2", Name = "May", Readings = [At("2026-05-01T09:00:00"), At("2026-05-01T10:00:00")] });
        }, out _));
        Assert.True(OpticsStore.Open(src).Change(f =>
        {
            f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Bench scope" });
            f.Scopes.Add(new ScopeRecord { Id = "s2", Name = "Other scope" });
            f.Tests.Add(new TallTargetTest { Id = "t1", Scope = "s1", DistanceM = 91.44, Clicks = 40, MeasuredM = 0.1 });
            f.Tests.Add(new TallTargetTest { Id = "t2", Scope = "s2", DistanceM = 91.44, Clicks = 40, MeasuredM = 0.1 });
            f.Zeros.Add(new ZeroRecord { Id = "z1", Scope = "s1", Load = link, RangeM = 91.44, ElevationClicks = 12 });
            f.Zeros.Add(new ZeroRecord { Id = "z2", Scope = "s2", Load = otherLink, RangeM = 91.44 });
        }, out _));

        var content = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Equal(["w1"], content.Weather.Logs.Select(x => x.Id));   // only the log the string's time falls in
        Assert.Equal(["s1"], content.Optics.Scopes.Select(x => x.Id));   // only the load's zero, its scope and that scope's test
        Assert.Equal(["t1"], content.Optics.Tests.Select(x => x.Id));
        Assert.Equal(["z1"], content.Optics.Zeros.Select(x => x.Id));
        Assert.Equal(Path.GetFileName(path), content.Optics.Zeros[0].Load!.Path);   // no folders leave with it
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Conditions" + Bundles.Extension);
        Bundles.Write(content, bundle);
        foreach (var name in new[] { StringConditions.Name, WeatherLogs.Name, OpticsStore.Name }) Assert.Contains(name, Bundles.Parts);

        // the store it goes into has a log and a scope of the same ids already
        var dst = new SideStore(TestHome.NewFolder("bundle-dst"));
        Assert.True(WeatherLogs.Open(dst).Change(f => f.Logs.Add(new WeatherLog { Id = "w1", Name = "Mine", Readings = [At("2026-01-01T09:00:00")] }), out _));
        Assert.True(OpticsStore.Open(dst).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "My scope" }), out _));
        var read = Bundles.Read(bundle, dst.Folder, out _);
        Assert.NotNull(read);
        string dest = Path.Combine(TestHome.NewFolder("imported"), read!.FileName);
        Assert.False(Bundles.Taken(dst, dest));
        var changed = Bundles.Import(dst, read, dest);
        Assert.Contains(StringConditions.Name, changed);
        Assert.Contains(OpticsStore.Name, changed);
        Assert.DoesNotContain(WeatherLogs.Name, changed);
        string full = Path.GetFullPath(dest);
        var cond = Assert.Single(dst.Read(StringConditions.Kind).Data.Loads);
        Assert.Equal(full, cond.Load.Path);
        Assert.Equal("10:20", Assert.Single(cond.Strings).To);
        Assert.Equal("Mine", Assert.Single(dst.Read(WeatherLogs.Kind).Data.Logs).Name);   // a log already there keeps its own content
        var optics = dst.Read(OpticsStore.Kind).Data;
        Assert.Equal("My scope", Assert.Single(optics.Scopes).Name);
        Assert.Equal("t1", Assert.Single(optics.Tests).Id);
        Assert.Equal(full, Assert.Single(optics.Zeros).Load!.Path);
        Assert.True(Bundles.Taken(dst, dest));

        // into an empty store, the log and the scope come in as they were
        var fresh = new SideStore(TestHome.NewFolder("bundle-dst"));
        var read2 = Bundles.Read(bundle, fresh.Folder, out _)!;
        var changed2 = Bundles.Import(fresh, read2, Path.Combine(TestHome.NewFolder("imported"), read2.FileName));
        Assert.Contains(WeatherLogs.Name, changed2);
        Assert.Equal("June", Assert.Single(fresh.Read(WeatherLogs.Kind).Data.Logs).Name);
        Assert.Equal("Bench scope", Assert.Single(fresh.Read(OpticsStore.Kind).Data.Scopes).Name);
    }

    // Checklists, case records, batch recipes, suppressors and the match log travel too; the user's
    // published loads (manual-loads.json) never do
    [Fact]
    public void A_bundle_carries_checklists_cases_recipes_suppressors_and_matches_but_never_the_manual_loads()
    {
        var (src, path, _, _) = LoadWithRecords("Bench");
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        var other = new LoadLink { Path = Path.Combine(TestHome.NewFolder("elsewhere"), "Other.grtload") };
        Assert.True(Ogive.Core.Store.Checklists.Open(src).Change(f =>
        {
            f.Lists.Add(new Checklist { Id = "cl1", Name = "Loading", Steps = [new ChecklistStep { Id = "st1", Text = "Check the scale" }] });
            f.Runs.Add(new ChecklistRun { Id = "run1", List = "cl1", ListName = "Loading", Date = "2026-12-06", Load = link });
            f.Runs.Add(new ChecklistRun { Id = "run2", List = "cl1", ListName = "Loading", Date = "2026-12-06", Load = other });
        }, out _));
        Assert.True(BrassCases.Open(src).Change(f =>
        {
            f.Lots.Add(new LotCases { Lot = "lotA", Sets = [new WeighSet { Id = "w1", Date = "2026-12-06", Cases = [new CaseWeight { Number = 1, EmptyKg = 0.0105 }] }] });
            f.Lots.Add(new LotCases { Lot = "lotZ" });
        }, out _));
        Assert.True(BatchRecipes.Open(src).Change(f => f.Recipes.Add(new BatchRecipe { Name = "Seating", Variations = "charge\n2.8 g" }), out _));
        Assert.True(Ogive.Core.Store.Suppressors.Open(src).Change(f =>
        {
            f.Cans.Add(new Can { Id = "can1", Name = "Bench can" });
            f.Loads.Add(new LoadCanTags { Load = link, Groups = [new GroupTag { Sheet = "A", Group = 1, Can = "can1" }] });
        }, out _));
        Assert.True(MatchLog.Open(src).Change(f =>
        {
            f.Lots.Add(new AmmoLot { Id = "am1", Name = "Match lot", Load = link, BrassLot = "lotA" });
            f.Lots.Add(new AmmoLot { Id = "am2", Name = "Other lot", Load = other });
            f.Matches.Add(new MatchEntry { Id = "m1", Date = "2026-12-06", Place = "Club", AmmoLot = "am1", RoundsFired = 20 });
            f.Matches.Add(new MatchEntry { Id = "m2", Date = "2026-12-06", Place = "Club", AmmoLot = "am2", RoundsFired = 10 });
        }, out _));
        Assert.True(ManualLoads.Open(src).Change(f => f.Loads.Add(new ManualLoadSet { Load = link,
            Rows = [new PublishedLoad { Id = "r1", Source = "My manual", ChargeKg = 0.0028, VelocityMs = 800 }] }), out _));

        Assert.DoesNotContain(ManualLoads.Name, Bundles.Parts);
        foreach (var n in new[] { Ogive.Core.Store.Checklists.Name, BrassCases.Name, BatchRecipes.Name, Ogive.Core.Store.Suppressors.Name, MatchLog.Name })
            Assert.Contains(n, Bundles.Parts);
        var content = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Equal(["run1"], content.Checklists.Runs.Select(r => r.Id));   // only this load's runs; every list
        Assert.Equal(["lotA"], content.Cases.Lots.Select(l => l.Lot));       // only the lots the bundle carries
        Assert.Equal(["am1"], content.Matches.Lots.Select(l => l.Id));       // this load's ammo lots and their matches
        Assert.Equal(["m1"], content.Matches.Matches.Select(m => m.Id));
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Bench" + Bundles.Extension);
        Bundles.Write(content, bundle);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(bundle))
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith(ManualLoads.Name, StringComparison.Ordinal));

        // the store it goes into has a can of the same id already
        var dst = new SideStore(TestHome.NewFolder("bundle-dst"));
        Assert.True(Ogive.Core.Store.Suppressors.Open(dst).Change(f => f.Cans.Add(new Can { Id = "can1", Name = "My can" }), out _));
        var read = Bundles.Read(bundle, dst.Folder, out _);
        Assert.NotNull(read);
        string dest = Path.Combine(TestHome.NewFolder("imported"), read!.FileName);
        Assert.False(Bundles.Taken(dst, dest));
        var changed = Bundles.Import(dst, read, dest);
        string full = Path.GetFullPath(dest);
        foreach (var n in new[] { Ogive.Core.Store.Checklists.Name, BrassCases.Name, BatchRecipes.Name, Ogive.Core.Store.Suppressors.Name, MatchLog.Name })
            Assert.Contains(n, changed);
        Assert.DoesNotContain(ManualLoads.Name, changed);
        Assert.False(File.Exists(dst.PathOf(ManualLoads.Name)));
        var lists = dst.Read(Ogive.Core.Store.Checklists.Kind).Data;
        Assert.Equal("cl1", Assert.Single(lists.Lists).Id);
        Assert.Equal(full, Assert.Single(lists.Runs).Load.Path);
        Assert.Equal("w1", Assert.Single(Assert.Single(dst.Read(BrassCases.Kind).Data.Lots).Sets).Id);
        Assert.Equal("Seating", Assert.Single(dst.Read(BatchRecipes.Kind).Data.Recipes).Name);
        var cans = dst.Read(Ogive.Core.Store.Suppressors.Kind).Data;
        Assert.Equal("My can", Assert.Single(cans.Cans).Name);   // a can already there keeps its own content
        Assert.Equal(full, Assert.Single(cans.Loads).Load.Path);
        var matches = dst.Read(MatchLog.Kind).Data;
        Assert.Equal(full, Assert.Single(matches.Lots).Load!.Path);
        Assert.Equal(20, Assert.Single(matches.Matches).RoundsFired);
        Assert.True(Bundles.Taken(dst, dest));

        // a second import into the same store adds nothing twice
        var again = Bundles.Read(bundle, dst.Folder, out _)!;
        Bundles.Import(dst, again, dest);
        Assert.Single(dst.Read(Ogive.Core.Store.Checklists.Kind).Data.Runs);
        Assert.Single(dst.Read(MatchLog.Kind).Data.Matches);
        Assert.Single(dst.Read(BrassCases.Kind).Data.Lots);
    }

    [Fact]
    public void An_import_into_a_store_with_the_same_plan_id_gives_it_a_new_one_and_its_day_follows()
    {
        var (src, path, planId, _) = LoadWithRecords("Remap");
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Remap" + Bundles.Extension);
        Bundles.Write(Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!), bundle);
        // the store it goes into has a plan of another load under the same id, and a different day under the same id
        var dst = new SideStore(TestHome.NewFolder("bundle-dst"));
        string other = SaveLoad(TestHome.NewFolder("loads"), "Other");
        var otherLink = LoadLinks.Of(other, LoadLinks.Read(other)!);
        Assert.True(RangePlans.Open(dst).Change(f => f.Plans.Add(new RangePlan { Id = planId, Name = "Mine", Load = otherLink }), out _));
        Assert.True(RangeDays.Open(dst).Change(f => f.Days.Add(new RangeDay { Id = "day1", Date = "2025-01-01", Place = "Elsewhere" }), out _));

        var read = Bundles.Read(bundle, dst.Folder, out _)!;
        string dest = Path.Combine(TestHome.NewFolder("imported"), read.FileName);
        Bundles.Import(dst, read, dest);
        var plans = dst.Read(RangePlans.Kind).Data.Plans;
        Assert.Equal(2, plans.Count);
        var mine = Assert.Single(plans, p => p.Id == planId);
        Assert.Equal("Mine", mine.Name);   // the plan already there is kept as it is
        var imported = Assert.Single(plans, p => p.Id != planId);
        Assert.Equal(Path.GetFullPath(dest), imported.Load.Path);
        var days = dst.Read(RangeDays.Kind).Data.Days;
        Assert.Equal(2, days.Count);
        var importedDay = Assert.Single(days, d => d.Place == "Range");
        Assert.NotEqual("day1", importedDay.Id);
        Assert.Equal(imported.Id, importedDay.Plan);
    }

    [Fact]
    public async Task An_import_onto_a_taken_name_asks_and_keep_both_never_overwrites()
    {
        var (src, path, _, _) = LoadWithRecords("Taken");
        string bundle = Path.Combine(TestHome.NewFolder("bundles"), "Taken" + Bundles.Extension);
        Bundles.Write(Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!), bundle);
        string folder = TestHome.NewFolder("imported");
        string there = SaveLoad(folder, "Taken", 0.0033);
        byte[] thereBytes = File.ReadAllBytes(there);

        var t = new Sheet { Answer = "primary" };   // Keep both
        int asked = 0;
        t.Vm.Confirm = (_, _, _, _, _, _) => { asked++; return Task.FromResult(t.Answer); };
        t.Vm.PickOpen = (_, _, _) => Task.FromResult<string?>(bundle);
        t.Vm.PickFolder = _ => Task.FromResult<string?>(folder);
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Equal(1, asked);
        Assert.Equal(thereBytes, File.ReadAllBytes(there));   // never overwritten
        string kept = Assert.Single(t.Opened);
        Assert.NotEqual(Path.GetFullPath(there), Path.GetFullPath(kept));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(kept));
        Assert.Empty(t.Replaced);

        // Cancel: nothing is written
        t.Answer = "cancel";
        int files = Directory.GetFiles(folder).Length;
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Equal(files, Directory.GetFiles(folder).Length);
        Assert.Single(t.Opened);

        // Replace: the file there is kept in its history first, then written over, and an open tab is told
        t.Answer = "secondary";
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(there));
        Assert.Equal(Path.GetFullPath(there), Path.GetFullPath(Assert.Single(t.Replaced)));
        var record = LoadHistory.Find(t.Vm.History.Data, Path.GetFullPath(there));
        Assert.NotNull(record);
        Assert.Equal(thereBytes, LoadHistory.Get(t.Store, Assert.Single(record!.Versions, v => v.How == LoadHistory.HowReplaced).Hash));
    }

    [Fact]
    public void A_damaged_bundle_is_refused_with_a_calm_reason_and_nothing_is_written()
    {
        var store = new SideStore(TestHome.NewFolder("bundle-bad"));
        string bad = Path.Combine(TestHome.NewFolder("bundles"), "bad" + Bundles.Extension);
        File.WriteAllBytes(bad, [0x50, 0x4b, 3, 4, 1, 2, 3]);
        Assert.Null(Bundles.Read(bad, store.Folder, out var problem));
        Assert.True(Loc.Has(problem), problem);
        Assert.Null(Bundles.Read(bad + ".missing", store.Folder, out problem));
        Assert.Equal("YourData.Bundle.Missing", problem);
        Assert.Empty(Directory.GetFiles(store.Folder));
        Assert.Equal("Load.grtload", Bundles.SafeName("../"));
        Assert.Equal("a.grtload", Bundles.SafeName("../../a.grtload"));
    }

    // ── backups ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Backups_are_dated_pruned_to_the_keep_count_and_restore_after_a_backup_of_now()
    {
        var (store, _, _, _) = LoadWithRecords("Backed");
        string plans = store.PathOf(RangePlans.Name);
        byte[] before = File.ReadAllBytes(plans);
        var day = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 4; i++) Assert.NotNull(Backups.Make(store, day.AddDays(i)));
        Assert.Equal(4, Backups.List(store).Count);
        Assert.True(Backups.List(store)[0].Made > Backups.List(store)[^1].Made);   // newest first
        Assert.Equal(2, Backups.Prune(store, 2));
        var left = Backups.List(store);
        Assert.Equal(2, left.Count);
        Assert.NotNull(Backups.Check(left[0].Path, out _));

        // a book open on the plans sees the restored file (the store marks it replaced)
        var book = RangePlans.Open(store);
        Assert.True(book.Change(f => f.Plans.Clear(), out _));
        Assert.Empty(book.Data.Plans);
        var result = Backups.Restore(store, left[0].Path, out var problem, day.AddDays(10));
        Assert.NotNull(result);
        Assert.Contains(RangePlans.Name + ".json", result!.Restored);
        Assert.NotNull(result.Before);
        Assert.Equal(before, File.ReadAllBytes(plans));
        Assert.Single(book.Data.Plans);
        Assert.Equal(3, Backups.List(store).Count);   // the backup of how it was is there too
    }

    [Fact]
    public void The_daily_backup_is_made_once_a_day_and_not_when_turned_off()
    {
        var (store, _, _, _) = LoadWithRecords("Daily");
        var day = new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Utc);
        Assert.NotNull(Backups.Daily(store, day));
        Assert.Null(Backups.Daily(store, day.AddHours(5)));
        Assert.NotNull(Backups.Daily(store, day.AddDays(1)));
        Assert.True(Backups.Open(store).Change(f => f.AutoBackup = false, out _));
        Assert.Null(Backups.Daily(store, day.AddDays(2)));
        Assert.Null(Backups.Daily(new SideStore(Path.Combine(TestHome.NewFolder("none"), "missing")), day));   // never throws
    }

    [Fact]
    public async Task The_keep_count_is_checked_written_and_a_bad_one_holds_the_sheet_open()
    {
        var (store, _, _, _) = LoadWithRecords("Keep");
        var t = new Sheet(store.Folder);
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BackupsTab);
        Assert.Equal(Backups.DefaultKeep.ToString(Loc.Culture), t.Vm.KeepText);
        t.Vm.KeepText = "0";
        Assert.True(t.Vm.KeepBad);
        Assert.True(t.Vm.HasDraft);
        t.Vm.Close();
        Assert.True(t.Vm.IsOpen);   // held open, marked
        t.Vm.KeepText = "2";
        Assert.False(t.Vm.KeepBad);
        for (int i = 0; i < 3; i++) Assert.NotNull(Backups.Make(store, new DateTime(2026, 11, 1 + i, 0, 0, 0, DateTimeKind.Utc)));
        await t.Vm.BackUpNowCommand.ExecuteAsync(null);
        Assert.Equal(2, store.Read(Backups.Kind).Data.KeepBackups);
        Assert.Equal(2, Backups.List(store).Count);
        Assert.Equal(2, t.Vm.BackupRows.Count);
        t.Vm.AutoBackup = false;
        Assert.False(store.Read(Backups.Kind).Data.AutoBackup);
        t.Vm.Close();
        Assert.False(t.Vm.IsOpen);
        Assert.False(t.Vm.HasDraft);
    }

    [Fact]
    public void Backups_hold_side_files_only_never_prefs_the_sheets_own_settings_or_load_files()
    {
        Assert.True(Backups.IsSideName("brass-lots.json"));
        Assert.False(Backups.IsSideName("prefs.json"));
        Assert.False(Backups.IsSideName(Backups.Name + ".json"));
        Assert.False(Backups.IsSideName("x.grtload"));
        var json = JsonSerializer.Serialize(new LoadVersion { Saved = "2026-12-06T00:00:00Z" }, SideStore.Json);
        Assert.DoesNotContain("\"when\"", json, StringComparison.OrdinalIgnoreCase);
    }
}
