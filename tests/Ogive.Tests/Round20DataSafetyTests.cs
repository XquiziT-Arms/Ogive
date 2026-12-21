using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Assist;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>The bulk density maths checked against GMP's own source (W1); a bundle never
/// silently leaves out the records of a damaged, deleted or held side file, and says what it holds instead (W2); downrange
/// inputs travel in bundles (W5); and what is typed on an open sheet reaches the bundle (W8).</summary>
public class Round20DataSafetyTests
{
    const string Load = "000 6.5 CM 144 H4350.grtload";

    // ── W1: bulk density against GMP's PcdViewModel ──────────────────────────────────────────────────────────────

    static readonly (string E, string P, string W)[][] Grids =
    [
        [("180", "225", "232")],
        [("180", "225", "232"), ("181.5", "226.5", "231.5")],
        [("180", "225", "232"), ("181.5", "226.5", "231.5"), ("179.25", "224.75", "230.5"), ("182", "227.1", "233.3")],
        [("11.66", "14.58", "15.03"), ("11.7", "14.61", "15.08"), ("11.62", "14.55", "15.0")],
        [("180", "225", "232"), ("181", "", "")],            // a half-weighed case: averages kept, no result
        [("180", "175", "232")],                               // powder not above empty: incomplete
        [("0", "225", "232")],                                 // a zero weight reads as blank
        [("180", "225", "232"), ("", "", ""), ("  ", "", "")], // blank cases are not used
        [("1e2", "1.45e2", "1.52e2"), ("100.000001", "145.0000003", "152.0000007")],
        [("180", "225", "232"), ("180", "225", "232"), ("180", "225", "232"), ("180", "225", "232"), ("180", "225", "232"),
         ("180", "225", "232"), ("180", "225", "232"), ("180", "225", "232"), ("180", "225", "232"), ("180.3", "225.7", "232.9")],
    ];

    [Fact]
    public void Bulk_density_gives_GMPs_own_results_bit_for_bit_in_both_unit_sets()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Load));
        int compared = 0;
        foreach (var units in new[] { UnitSet.Imperial, UnitSet.Metric })
            foreach (var grid in Grids)
            {
                var vm = new PcdViewModel();
                vm.Open(session, units);
                var gmp = GmpPcd.Open(Format.ChargeUnit(units));
                for (int i = 0; i < grid.Length; i++)
                {
                    (vm.Cases[i].EmptyText, vm.Cases[i].PowderFilledText, vm.Cases[i].WaterFilledText) = grid[i];
                    gmp.Type(i, grid[i].E, grid[i].P, grid[i].W);
                    Assert.Equal(gmp.Powder(i), vm.Cases[i].Weighed.Powder);
                    Assert.Equal(gmp.Water(i), vm.Cases[i].Weighed.Water);
                }
                Assert.Equal(gmp.AnyBad, vm.AnyBad);
                Assert.Equal(Bits(gmp.Result), Bits(vm.Result));
                Assert.Equal(Bits(gmp.CaseVolume), Bits(vm.CaseVolume));
                if (gmp.Result != null) compared++;
            }
        Assert.True(compared >= 12, $"only {compared} grids gave a result to compare");
        // the constants as GMP has them
        Assert.Equal(BulkDensity.WaterDensity, PcdViewModelConstants.WaterDensity);
    }

    static long? Bits(double? v) => v is { } d ? BitConverter.DoubleToInt64Bits(d) : null;

    /// <summary>GMP's WaterDensity read from its source as written (a constant the maths uses whole).</summary>
    static class PcdViewModelConstants
    {
        public static double WaterDensity
        {
            get
            {
                string text = File.ReadAllText(GmpPcd.Source);
                const string marker = "public const double WaterDensity = ";
                int at = text.IndexOf(marker, StringComparison.Ordinal);
                Assert.True(at >= 0, "GMP's PcdViewModel has no WaterDensity constant");
                int end = text.IndexOf(';', at);
                return double.Parse(text[(at + marker.Length)..end], CultureInfo.InvariantCulture);
            }
        }
    }

    // ── W2: damaged, deleted or held side files ──────────────────────────────────────────────────────────────────

    static string SaveLoad(string folder, string name)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        s.SetBase(Fields.Charge, 0.0028);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    /// <summary>A store with a load's brass lot and use, its plan, a range day and its downrange inputs (run at a day that is
    /// not linked to the load: only the downrange record names it).</summary>
    static (SideStore Store, string Path) LoadWithRecords(string name)
    {
        var store = new SideStore(TestHome.NewFolder("r20-src"));
        string path = SaveLoad(TestHome.NewFolder("r20-loads"), name);
        var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
        Assert.True(BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lotA", Name = "Lot A", Cartridge = "6.5 Test", Count = 50 });
            f.Uses.Add(new BrassUse { Lot = "lotA", Load = link });
        }, out _));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "plan1", Name = "Ladder", Load = link }), out _));
        Assert.True(RangeDays.Open(store).Change(f =>
        {
            f.Days.Add(new RangeDay { Id = "day1", Date = "2026-12-05", Place = "Range", Plan = "plan1", Load = link });
            f.Days.Add(new RangeDay { Id = "cold", Date = "2026-12-06", Place = "Cold range" });
        }, out _));
        Assert.True(DownrangeStore.Open(store).Change(f => f.Loads.Add(new LoadDownrange
        {
            Load = link, SightHeightM = 0.04, ZeroRangeM = 100, RangeStepM = 50, RangeMaxM = 800, Bc = 0.3, Drag = DownrangeStore.G7, Day = "cold",
        }), out _));
        return (store, path);
    }

    static Dictionary<string, byte[]> Snapshot(string folder) =>
        Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

    static void AssertUntouched(Dictionary<string, byte[]> before, string folder)
    {
        var after = Snapshot(folder);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());   // nothing renamed, set aside or made
        foreach (var (name, bytes) in before) Assert.Equal(bytes, after[name]);
    }

    [Fact]
    public void A_damaged_side_file_goes_into_the_bundle_as_its_last_good_copy_and_nothing_on_disk_changes()
    {
        var (store, path) = LoadWithRecords("Damaged");
        string brass = store.PathOf(BrassLots.Name);
        File.Copy(brass, SideStore.BakOf(brass), overwrite: true);   // the last good copy
        File.WriteAllText(brass, "{ \"Schema\": 1, \"Lots\": [ {\"Id\": ");   // cut off mid-write
        var before = Snapshot(store.Folder);

        var c = Bundles.Gather(store, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Equal("lotA", Assert.Single(c.Brass.Lots).Id);
        var gap = Assert.Single(c.Gaps);
        Assert.Equal((BrassLots.Name, SideProblem.FromBak, true), (gap.Kind, gap.Problem, gap.FromBak));
        AssertUntouched(before, store.Folder);

        // the other files' records still come (the plan, both days, downrange)
        Assert.Single(c.Plans.Plans);
        Assert.Equal(["cold", "day1"], c.Days.Days.Select(d => d.Id).Order());
        Assert.Single(c.Downrange.Loads);
    }

    [Fact]
    public void A_deleted_side_file_with_a_backup_copy_is_restored_into_the_bundle_and_a_lost_one_is_said()
    {
        var (store, path) = LoadWithRecords("Deleted");
        string plans = store.PathOf(RangePlans.Name);
        File.Copy(plans, SideStore.BakOf(plans), overwrite: true);
        File.Delete(plans);
        string brass = store.PathOf(BrassLots.Name);
        File.WriteAllText(brass, "not a side file at all");   // no backup copy, nothing reads
        if (File.Exists(SideStore.BakOf(brass))) File.Delete(SideStore.BakOf(brass));
        var before = Snapshot(store.Folder);

        var c = Bundles.Gather(store, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Equal("plan1", Assert.Single(c.Plans.Plans).Id);
        Assert.Empty(c.Brass.Lots);
        Assert.Equal([(BrassLots.Name, SideProblem.Empty, false), (RangePlans.Name, SideProblem.Restored, true)],
            c.Gaps.Select(g => (g.Kind, g.Problem, g.FromBak)));
        AssertUntouched(before, store.Folder);
        Assert.False(File.Exists(plans));   // Gather never writes the restored copy back
    }

    [Fact]
    public async Task The_bundles_tab_and_the_export_say_what_a_damaged_file_left_in_the_bundle()
    {
        var (store, path) = LoadWithRecords("Told");
        string brass = store.PathOf(BrassLots.Name);
        File.Copy(brass, SideStore.BakOf(brass), overwrite: true);
        File.WriteAllText(brass, "{ broken");
        using var session = LoadSession.Open(path);
        var said = new List<string>();
        var vm = SheetOn(store, session, said);
        string dest = Path.Combine(TestHome.NewFolder("r20-bundles"), "Told" + Bundles.Extension);
        vm.PickSave = (_, _, _, _) => Task.FromResult<string?>(dest);

        vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        Assert.Contains(Loc.F("YourData.Bundle.GapFromBak0", Loc.T("Store.Kind." + BrassLots.Name)), vm.BundleNote.Split('\n'));
        Assert.Contains(Loc.F("YourData.Bundle.PartBrass0", 1), vm.BundleParts);
        Assert.Contains(Loc.F("YourData.Bundle.PartDownrange0", 1), vm.BundleParts);

        await vm.ExportBundleCommand.ExecuteAsync(null);
        Assert.Equal(Loc.F("YourData.Bundle.ExportedGaps0", Path.GetFileName(dest)), Assert.Single(said));
        var read = Bundles.Read(dest, TestHome.NewFolder("r20-check"), out _)!;
        Assert.Equal("lotA", Assert.Single(read.Brass.Lots).Id);

        // whole files again: the plain message, no notes
        File.Copy(SideStore.BakOf(brass), brass, overwrite: true);
        said.Clear();
        await vm.ExportBundleCommand.ExecuteAsync(null);
        Assert.Equal(Loc.F("YourData.Bundle.Exported0", Path.GetFileName(dest)), Assert.Single(said));
        Assert.Equal("", vm.BundleNote);
    }

    [Fact]
    public void Every_gap_line_is_a_real_sentence_in_every_language()
    {
        foreach (string key in new[] { "GapFromBak0", "GapSalvaged0", "GapLost0", "GapHeld0", "GapHeldNone0", "ExportedGaps0", "DraftNotKept", "PartDownrange0" })
            Assert.True(Loc.Has("YourData.Bundle." + key), key);
        foreach (string kind in new[] { BrassLots.Name, RangePlans.Name, RangeDays.Name, StringDays.Name, Spreads.Name, Ogive.Core.Store.Explorer.Name, DownrangeStore.Name })
            Assert.True(Loc.Has("Store.Kind." + kind), kind);
    }

    static YourDataViewModel SheetOn(SideStore store, LoadSession session, List<string> said) => new()
    {
        Store = () => store,
        Say = said.Add,
        SayProblem = (t, _) => said.Add("problem: " + t),
        Confirm = (_, _, _, _, _, _) => Task.FromResult("primary"),
        CurrentLoad = () => session,
        OpenLoads = () => [session],
        FileWork = work => Task.FromResult(work()),
        RunCompare = work => Task.FromResult(work()),
    };

    // ── W5: downrange in bundles ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Downrange_inputs_travel_in_a_bundle_and_their_range_day_follows_a_new_id()
    {
        var (src, path) = LoadWithRecords("Downrange");
        var c = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        var record = Assert.Single(c.Downrange.Loads);
        Assert.Equal(Path.GetFileName(path), record.Load.Path);   // only the file name, never the folders
        Assert.Contains(c.Days.Days, d => d.Id == "cold");       // the day named only by the downrange inputs comes too
        string bundle = Path.Combine(TestHome.NewFolder("r20-bundles"), "Downrange" + Bundles.Extension);
        Bundles.Write(c, bundle);

        // the store it goes into already has a different day under the id "cold"
        var dst = new SideStore(TestHome.NewFolder("r20-dst"));
        Assert.True(RangeDays.Open(dst).Change(f => f.Days.Add(new RangeDay { Id = "cold", Date = "2025-01-01", Place = "Elsewhere" }), out _));
        var read = Bundles.Read(bundle, dst.Folder, out var problem);
        Assert.True(read != null, problem);
        Assert.Single(read!.Downrange.Loads);
        string dest = Path.Combine(TestHome.NewFolder("r20-imported"), read.FileName);
        Assert.False(Bundles.Taken(dst, dest));
        var changed = Bundles.Import(dst, read, dest);
        Assert.Contains(DownrangeStore.Name, changed);

        var got = Assert.Single(dst.Read(DownrangeStore.Kind).Data.Loads);
        Assert.Equal(Path.GetFullPath(dest), got.Load.Path);
        Assert.Equal((0.04, 100.0, 50.0, 800.0, 0.3, DownrangeStore.G7), (got.SightHeightM, got.ZeroRangeM, got.RangeStepM, got.RangeMaxM, got.Bc, got.Drag));
        var days = dst.Read(RangeDays.Kind).Data.Days;
        var cold = Assert.Single(days, d => d.Place == "Cold range");
        Assert.NotEqual("cold", cold.Id);
        Assert.Equal(cold.Id, got.Day);                           // the inputs still run at that day
        Assert.Equal("Elsewhere", Assert.Single(days, d => d.Id == "cold").Place);

        // the downrange record alone makes the name taken
        File.Delete(dest);
        var only = new SideStore(TestHome.NewFolder("r20-only"));
        Assert.True(DownrangeStore.Open(only).Change(f => f.Loads.Add(new LoadDownrange { Load = new LoadLink { Path = Path.GetFullPath(dest) } }), out _));
        Assert.True(Bundles.Taken(only, dest));
    }

    [Fact]
    public void A_bundle_with_no_downrange_inputs_has_no_downrange_part_so_older_Ogive_still_reads_it()
    {
        var store = new SideStore(TestHome.NewFolder("r20-plain"));
        string path = SaveLoad(TestHome.NewFolder("r20-loads"), "Plain");
        var c = Bundles.Gather(store, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        Assert.Empty(c.Downrange.Loads);
        Assert.Empty(c.Gaps);
        string bundle = Path.Combine(TestHome.NewFolder("r20-bundles"), "Plain" + Bundles.Extension);
        Bundles.Write(c, bundle);
        using var zip = System.IO.Compression.ZipFile.OpenRead(bundle);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains(DownrangeStore.Name, StringComparison.Ordinal));
    }

    // ── W8: what is typed on an open sheet reaches the bundle ───────────────────────────────────────────────────

    [Fact]
    public void The_sheet_writes_open_drafts_before_it_gathers_and_says_when_one_does_not_read()
    {
        var (store, path) = LoadWithRecords("Draft");
        using var session = LoadSession.Open(path);
        var vm = SheetOn(store, session, []);
        int order = 0, committedAt = -1;
        vm.CommitSheets = () =>
        {
            committedAt = order++;
            // a sheet's draft: a second plan for the load, written as a box being left writes it
            var link = LoadLinks.Of(path, LoadLinks.Read(path)!);
            Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "plan2", Name = "Typed", Load = link }), out _));
            return true;
        };
        vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        Assert.Equal(0, committedAt);
        Assert.Contains(Loc.F("YourData.Bundle.PartPlans0", 2), vm.BundleParts);
        Assert.Equal("", vm.BundleNote);

        vm.CommitSheets = () => false;   // a box that does not read stays as typed: the bundle holds the records as last kept
        vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        Assert.Equal(Loc.T("YourData.Bundle.DraftNotKept"), vm.BundleNote);
    }

    [Fact]
    public void The_shell_writes_a_test_plan_typed_but_not_left_before_a_bundle_is_gathered()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("r20-shell"));
        shell.Plan.Store = () => store;
        Assert.True(shell.OpenPath(SaveLoad(TestHome.NewFolder("r20-shell-load"), "Shell load"), quiet: true));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Plan.NewPlanAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Plan.NewPlanAction")).Run();
        Assert.True(shell.Plan.IsOpen && shell.Plan.HasSelected);
        shell.Plan.Name = "Typed, never left";
        Assert.True(shell.Plan.HasDraft);

        Assert.True(shell.YourData.CommitSheets());
        Assert.False(shell.Plan.HasDraft);
        Assert.Equal("Typed, never left", RangePlans.Open(store).Data.Plans.Single().Name);

        shell.Plan.ShotsText = "0";   // does not read: kept as typed, marked, and the bundle is told
        Assert.False(shell.YourData.CommitSheets());
        Assert.Equal("0", shell.Plan.ShotsText);
        Assert.True(shell.Plan.HasDraft);
    }
}
