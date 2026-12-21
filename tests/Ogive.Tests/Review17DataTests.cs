using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>Your data (M1, S2–S6, N4–N7, N10–N13): an import that replaces asks again over unsaved changes,
/// replaces only the kinds the bundle holds after a backup, writes nothing when a side file cannot be read and puts back
/// what it wrote when a write fails; a restore keeps the history kept since and puts back what it wrote when a write fails;
/// backups of one second and backups dated later are ordered and counted right.</summary>
public class Review17DataTests
{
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

    /// <summary>A store with a load's plan, day and brass use; the bundle of it written.</summary>
    static (SideStore Store, string Path, string Bundle) Source(string name, Action<SideStore, LoadLink>? more = null)
    {
        var store = new SideStore(TestHome.NewFolder("rv17-src"));
        string path = SaveLoad(TestHome.NewFolder("rv17-loads"), name);
        var id = LoadLinks.Read(path)!;
        var link = LoadLinks.Of(path, id);
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "planB", Name = "Bundle plan", Load = link }), out _));
        more?.Invoke(store, link);
        string bundle = Path.Combine(TestHome.NewFolder("rv17-bundles"), name + Bundles.Extension);
        Bundles.Write(Bundles.Gather(store, File.ReadAllBytes(path), path, id), bundle);
        return (store, path, bundle);
    }

    sealed class Sheet
    {
        public readonly YourDataViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [], Replaced = [], Opened = [];
        public readonly List<(string Text, string Primary, bool Danger)> Asked = [];
        public readonly Queue<string> Answers = new();
        public LoadSession? Current;

        public Sheet(string? folder = null)
        {
            Store = new SideStore(folder ?? TestHome.NewFolder("rv17-yourdata"));
            Vm.Store = () => Store;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Confirm = (_, text, primary, _, _, danger) => { Asked.Add((text, primary, danger)); return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : "cancel"); };
            Vm.FileReplaced = Replaced.Add;
            Vm.OpenLoad = Opened.Add;
            Vm.CurrentLoad = () => Current;
            Vm.OpenLoads = () => Current == null ? [] : [Current];
            Vm.FileWork = work => Task.FromResult(work());
        }
    }

    // ── M1 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Replacing_a_load_open_with_unsaved_changes_asks_again_marked_and_cancel_keeps_the_tab()
    {
        var (_, _, bundle) = Source("Unsaved");
        string folder = TestHome.NewFolder("rv17-dest");
        string there = SaveLoad(folder, "Unsaved", 0.0033);
        byte[] thereBytes = File.ReadAllBytes(there);
        using var open = LoadSession.Open(there);
        open.SetBase(Fields.Charge, 0.0035);
        Assert.True(open.Changed);

        var t = new Sheet { Current = open };
        t.Vm.PickOpen = (_, _, _) => Task.FromResult<string?>(bundle);
        t.Vm.PickFolder = _ => Task.FromResult<string?>(folder);
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        t.Answers.Enqueue("secondary");   // Replace
        t.Answers.Enqueue("cancel");      // then: no, the unsaved changes stay
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);

        Assert.Equal(2, t.Asked.Count);
        Assert.False(t.Asked[0].Danger);
        Assert.True(t.Asked[1].Danger);   // going ahead loses something
        Assert.Equal(Loc.T("YourData.Bundle.Replace"), t.Asked[1].Primary);
        Assert.Equal(Loc.F("YourData.Bundle.ReplaceUnsaved0", "Unsaved.grtload"), t.Asked[1].Text);
        Assert.Equal(thereBytes, File.ReadAllBytes(there));
        Assert.Empty(t.Replaced);
        Assert.True(open.Changed);
        Assert.Empty(t.Opened);
        Assert.Empty(Backups.List(t.Store));

        // going ahead the second time replaces it, and the tab is told
        t.Asked.Clear();
        t.Answers.Enqueue("secondary");
        t.Answers.Enqueue("primary");
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Equal(2, t.Asked.Count);
        Assert.NotEqual(thereBytes, File.ReadAllBytes(there));
        Assert.Equal(Path.GetFullPath(there), Path.GetFullPath(Assert.Single(t.Replaced)));
    }

    [Fact]
    public async Task Replacing_a_load_with_no_unsaved_changes_asks_once()
    {
        var (_, _, bundle) = Source("Saved");
        string folder = TestHome.NewFolder("rv17-dest");
        string there = SaveLoad(folder, "Saved", 0.0033);
        using var open = LoadSession.Open(there);
        var t = new Sheet { Current = open };
        t.Vm.PickOpen = (_, _, _) => Task.FromResult<string?>(bundle);
        t.Vm.PickFolder = _ => Task.FromResult<string?>(folder);
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        t.Answers.Enqueue("secondary");
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Single(t.Asked);
        Assert.Single(t.Replaced);
    }

    // ── S2 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_replace_keeps_the_kinds_the_bundle_does_not_hold_and_makes_a_backup_first()
    {
        var (_, _, bundle) = Source("Kinds");   // a plan only
        string folder = TestHome.NewFolder("rv17-dest");
        string there = SaveLoad(folder, "Kinds", 0.0033);
        var link = LoadLinks.Of(there, LoadLinks.Read(there)!);
        var t = new Sheet();
        var store = t.Store;
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "planOld", Name = "Old plan", Load = link }), out _));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay { Id = "dayOld", Date = "2026-11-01", Plan = "planOld", Load = link }), out _));
        Assert.True(StringDays.Open(store).Change(f => f.Loads.Add(new LoadStringDays { Load = link, Strings = [new StringDay { Sheet = "S", Day = "dayOld" }] }), out _));
        Assert.True(Spreads.Open(store).Change(f => f.Loads.Add(new LoadSpreads { Load = link, Day = "dayOld" }), out _));
        Assert.True(Explorer.Open(store).Change(f => f.Loads.Add(new LoadExplorer { Load = link }), out _));
        byte[] plansBefore = File.ReadAllBytes(store.PathOf(RangePlans.Name));

        t.Vm.PickOpen = (_, _, _) => Task.FromResult<string?>(bundle);
        t.Vm.PickFolder = _ => Task.FromResult<string?>(folder);
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        t.Answers.Enqueue("secondary");
        await t.Vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Empty(t.Problems);

        // the plans (a kind the bundle holds) are replaced; the day of the plan gone keeps no plan link
        var plans = RangePlans.Open(store).Data.Plans;
        Assert.Equal("planB", Assert.Single(plans).Id);
        Assert.Equal("", Assert.Single(RangeDays.Open(store).Data.Days).Plan);
        // the kinds it does not hold are left as they were
        Assert.Equal("dayOld", Assert.Single(Assert.Single(StringDays.Open(store).Data.Loads).Strings).Day);
        Assert.Equal("dayOld", Assert.Single(Spreads.Open(store).Data.Loads).Day);
        Assert.Single(Explorer.Open(store).Data.Loads);

        // a backup of the side files as they were was made first, and named
        var backup = Assert.Single(Backups.List(store));
        var parts = Backups.Check(backup.Path, out _)!;
        Assert.Equal(plansBefore, parts.Single(p => p.Name == RangePlans.Name + ".json").Bytes);
        Assert.Equal(Loc.F("YourData.Bundle.ImportedBackup01", "Kinds.grtload", Path.GetFileName(backup.Path)), Assert.Single(t.Said));
    }

    [Fact]
    public void A_day_of_a_plan_replaced_by_one_of_the_same_id_keeps_its_link()
    {
        var (_, _, bundle) = Source("SameId");
        var c = Bundles.Read(bundle, TestHome.NewFolder("rv17-scratch"), out _)!;
        string dest = Path.Combine(TestHome.NewFolder("rv17-dest"), c.FileName);
        var store = new SideStore(TestHome.NewFolder("rv17-store"));
        var link = new LoadLink { Path = Path.GetFullPath(dest) };
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "planB", Name = "Was here", Load = link }), out _));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay { Id = "d", Date = "2026-11-01", Plan = "planB" }), out _));
        Bundles.Import(store, c, dest);
        Assert.Equal("Bundle plan", Assert.Single(RangePlans.Open(store).Data.Plans).Name);
        Assert.Equal("planB", Assert.Single(RangeDays.Open(store).Data.Days).Plan);
    }

    // ── S3 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_side_file_that_cannot_be_read_stops_an_import_before_anything_is_written()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Unix file modes make the file unreadable here."); return; }
        var (_, _, bundle) = Source("Unreadable");
        var c = Bundles.Read(bundle, TestHome.NewFolder("rv17-scratch"), out _)!;
        var store = new SideStore(TestHome.NewFolder("rv17-store"));
        Assert.True(Spreads.Open(store).Change(f => f.Loads.Add(new LoadSpreads { Load = new LoadLink { Path = "/elsewhere/x.grtload" } }), out _));
        string spreads = store.PathOf(Spreads.Name);
        string dest = Path.Combine(TestHome.NewFolder("rv17-dest"), c.FileName);
        File.SetUnixFileMode(spreads, UnixFileMode.None);
        try
        {
            Assert.ThrowsAny<IOException>(() => Bundles.Import(store, c, dest));
        }
        finally { File.SetUnixFileMode(spreads, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        Assert.False(File.Exists(dest));   // no load left without its records
        Assert.False(File.Exists(store.PathOf(RangePlans.Name)));
    }

    [Fact]
    public void A_load_that_cannot_be_written_puts_the_side_files_back_and_writes_nothing()
    {
        if (OperatingSystem.IsWindows()) { Assert.Skip("Unix file modes make the folder read-only here."); return; }
        var (_, _, bundle) = Source("Rollback");
        var c = Bundles.Read(bundle, TestHome.NewFolder("rv17-scratch"), out _)!;
        var store = new SideStore(TestHome.NewFolder("rv17-store"));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "other", Name = "Other" }), out _));
        byte[] plansBefore = File.ReadAllBytes(store.PathOf(RangePlans.Name));
        var watcher = RangePlans.Open(store);
        Assert.Single(watcher.Data.Plans);
        string folder = TestHome.NewFolder("rv17-locked");
        string dest = Path.Combine(folder, c.FileName);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.ThrowsAny<Exception>(() => Bundles.Import(store, c, dest, () => Assert.Fail("the load was not written")));
        }
        finally { File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        Assert.False(File.Exists(dest));
        Assert.Equal(plansBefore, File.ReadAllBytes(store.PathOf(RangePlans.Name)));
        Assert.Single(watcher.Data.Plans);
    }

    [Fact]
    public void The_load_is_written_after_its_records_and_says_so()
    {
        var (_, _, bundle) = Source("Order");
        var c = Bundles.Read(bundle, TestHome.NewFolder("rv17-scratch"), out _)!;
        var store = new SideStore(TestHome.NewFolder("rv17-store"));
        string dest = Path.Combine(TestHome.NewFolder("rv17-dest"), c.FileName);
        bool plansThere = false;
        var changed = Bundles.Import(store, c, dest, () => plansThere = File.Exists(store.PathOf(RangePlans.Name)) && File.Exists(dest));
        Assert.True(plansThere);
        Assert.Contains(RangePlans.Name, changed);
    }

    // ── S4 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_restore_keeps_the_load_versions_kept_since_the_backup()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-history"));
        string path = SaveLoad(TestHome.NewFolder("rv17-loads"), "Kept");
        var id = LoadLinks.Read(path)!;
        var book = LoadHistory.Open(store);
        var day = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        Assert.NotNull(LoadHistory.Keep(book, store, path, File.ReadAllBytes(path), id, LoadHistory.HowSaved, now: day));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Monday" }), out _));
        string monday = Backups.Make(store, day)!;
        Assert.True(RangePlans.Open(store).Change(f => f.Plans[0].Name = "Bad edit", out _));
        byte[] later = [.. File.ReadAllBytes(path), (byte)' '];
        Assert.NotNull(LoadHistory.Keep(book, store, path, later, id, LoadHistory.HowSaved, now: day.AddDays(2)));
        Assert.Equal(2, Assert.Single(book.Data.Loads).Versions.Count);

        var result = Backups.Restore(store, monday, out _, day.AddDays(3));
        Assert.NotNull(result);
        Assert.Equal("Monday", Assert.Single(RangePlans.Open(store).Data.Plans).Name);
        var versions = Assert.Single(book.Data.Loads).Versions;   // the book reads the restored index
        Assert.Equal(2, versions.Count);
        Assert.Equal(later, LoadHistory.Get(store, versions[^1].Hash));
    }

    // ── S5 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Backups_of_one_second_list_the_later_first_and_a_prune_keeps_it()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-tie"));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "0" }), out _));
        var at = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local);
        var made = new List<string>();
        for (int i = 0; i < 11; i++)
        {
            Assert.True(RangePlans.Open(store).Change(f => f.Plans[0].Name = i.ToString(System.Globalization.CultureInfo.InvariantCulture), out _));
            made.Add(Backups.Make(store, at)!);
        }
        Assert.EndsWith("-11.zip", made[^1], StringComparison.Ordinal);
        Assert.Equal(Enumerable.Reverse(made), Backups.List(store).Select(b => b.Path));   // -11, -10, … -2, then the one with no suffix
        Backups.Prune(store, 1);
        Assert.Equal(made[^1], Assert.Single(Backups.List(store)).Path);
    }

    // ── S6 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_backup_named_for_a_later_time_never_stops_the_daily_backup_nor_counts_in_a_prune()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-future"));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Plan" }), out _));
        Assert.True(Backups.Open(store).Change(f => f.KeepBackups = 2, out _));
        string future = Backups.Make(store, new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Local))!;
        var day = new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Local);
        Assert.NotNull(Backups.Daily(store, day));
        Assert.Null(Backups.Daily(store, day.AddHours(5)));   // once a day, whatever the later name
        Assert.NotNull(Backups.Daily(store, day.AddDays(1)));
        Assert.NotNull(Backups.Daily(store, day.AddDays(2)));
        var left = Backups.List(store);
        Assert.Equal(3, left.Count);   // two by the keep-count, and the later one left alone
        Assert.Contains(left, b => b.Path == future);
        Assert.Contains(left, b => b.Made.Date == day.AddDays(2).Date);
        Assert.Contains(left, b => b.Made.Date == day.AddDays(1).Date);
    }

    // ── N4 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_bundle_of_many_entries_is_refused_before_the_zip_reader_lists_them()
    {
        string path = Path.Combine(TestHome.NewFolder("rv17-many"), "many" + Bundles.Extension);
        using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            for (int i = 0; i < 30000; i++) zip.CreateEntry("e" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), CompressionLevel.NoCompression);
        long size = new FileInfo(path).Length;
        string scratch = TestHome.NewFolder("rv17-scratch");
        Assert.Null(Bundles.Read(path, scratch, out _));   // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(Bundles.Read(path, scratch, out _));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < size * 2 + (1 << 20), $"{allocated} bytes allocated for a {size}-byte file");
        Assert.True(Backups.TooManyEntries(File.ReadAllBytes(path), Bundles.MaxEntries));
    }

    // ── N5 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_backup_whose_files_together_pass_the_total_cap_is_refused()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-total"));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = new string('x', 4000) }), out _));
        Assert.True(BrassLots.Open(store).Change(f => f.Lots.Add(new BrassLot { Id = "l", Name = new string('y', 4000) }), out _));
        string path = Backups.Make(store, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local))!;
        long each = Backups.Check(path, out _)!.Max(p => p.Bytes.LongLength);
        long all = Backups.Check(path, out _)!.Sum(p => p.Bytes.LongLength);
        Assert.NotNull(Backups.Check(path, out _, all));
        Assert.Null(Backups.Check(path, out var problem, all - 1));   // each file alone is within it, all together are not
        Assert.True(each < all - 1);
        Assert.Equal("YourData.Backup.Damaged", problem);
        Assert.True(Backups.MaxTotalBytes < (long)(Backups.MaxFiles + 1) * SideStore.MaxBytes);
    }

    // ── N6 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_restore_that_fails_part_way_puts_back_what_it_wrote()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-partial"));
        Assert.True(BrassLots.Open(store).Change(f => f.Lots.Add(new BrassLot { Id = "l", Name = "Then" }), out _));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Then" }), out _));
        string backup = Backups.Make(store, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local))!;
        Assert.True(BrassLots.Open(store).Change(f => f.Lots[0].Name = "Now", out _));
        byte[] brassNow = File.ReadAllBytes(store.PathOf(BrassLots.Name));
        // the plans' file cannot be written: a folder stands where it goes (brass-lots.json is written before it)
        File.Delete(store.PathOf(RangePlans.Name));
        Directory.CreateDirectory(store.PathOf(RangePlans.Name));
        var watcher = BrassLots.Open(store);
        Assert.Equal("Now", watcher.Data.Lots[0].Name);

        Assert.ThrowsAny<Exception>(() => Backups.Restore(store, backup, out _, new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Local)));
        Assert.Equal(brassNow, File.ReadAllBytes(store.PathOf(BrassLots.Name)));
        Assert.Equal("Now", watcher.Data.Lots[0].Name);
    }

    [Fact]
    public async Task A_restore_names_the_backup_of_how_the_files_were()
    {
        var t = new Sheet();
        Assert.True(RangePlans.Open(t.Store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Plan" }), out _));
        Assert.NotNull(Backups.Make(t.Store, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local)));
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BackupsTab);
        var row = Assert.Single(t.Vm.BackupRows);
        t.Answers.Enqueue("primary");
        await t.Vm.RestoreBackupCommand.ExecuteAsync(row);
        var before = Backups.List(t.Store).First(b => b.Path != row.Info.Path);
        Assert.Equal(Loc.F("YourData.Backup.RestoredBefore01", row.When, Path.GetFileName(before.Path)), Assert.Single(t.Said));
    }

    // ── N7 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_backup_reads_a_side_file_the_window_holds_open_for_writing()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-held"));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Plan" }), out _));
        // as a save holds it on Windows: open for writing, sharing reads and deletes
        using (new FileStream(store.PathOf(RangePlans.Name), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.NotNull(Backups.Make(store, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Local)));
    }

    // ── N10–N13 ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_range_day_linked_to_the_path_makes_it_taken()
    {
        var store = new SideStore(TestHome.NewFolder("rv17-taken"));
        string dest = Path.Combine(TestHome.NewFolder("rv17-dest"), "Day.grtload");
        Assert.False(Bundles.Taken(store, dest));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay { Id = "d", Date = "2026-12-01", Load = new LoadLink { Path = Path.GetFullPath(dest) } }), out _));
        Assert.True(Bundles.Taken(store, dest));
    }

    [Fact]
    public void A_brass_use_keeps_the_fields_this_Ogive_does_not_know()
    {
        var (_, _, bundle) = Source("Extra", (store, link) => Assert.True(BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lotX", Name = "Lot X", Count = 20 });
            f.Uses.Add(new BrassUse
            {
                Lot = "lotX", Load = link,
                Extra = new() { ["firings"] = JsonDocument.Parse("3").RootElement.Clone() },
            });
        }, out _)));
        var c = Bundles.Read(bundle, TestHome.NewFolder("rv17-scratch"), out _)!;
        var dst = new SideStore(TestHome.NewFolder("rv17-store"));
        Bundles.Import(dst, c, Path.Combine(TestHome.NewFolder("rv17-dest"), c.FileName));
        var use = Assert.Single(BrassLots.Open(dst).Data.Uses);
        Assert.Equal(3, use.Extra!["firings"].GetInt32());
    }

    static byte[] Rezip(byte[] zip, Func<string, byte[], byte[]?> change)
    {
        using var input = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        using var ms = new MemoryStream();
        using (var output = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var e in input.Entries)
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                if (change(e.FullName, m.ToArray()) is { } bytes) Backups.Add(output, e.FullName, bytes);
            }
        return ms.ToArray();
    }

    [Fact]
    public void A_side_part_changed_or_missing_after_the_manifest_was_written_is_refused()
    {
        var (_, _, bundle) = Source("Hashed");
        string scratch = TestHome.NewFolder("rv17-scratch");
        Assert.NotNull(Bundles.Read(bundle, scratch, out _));
        byte[] good = File.ReadAllBytes(bundle);
        string dir = TestHome.NewFolder("rv17-bad");

        string changed = Path.Combine(dir, "changed" + Bundles.Extension);
        File.WriteAllBytes(changed, Rezip(good, (n, b) => n == "range-plans.json" ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("Bundle plan", "Planted plan", StringComparison.Ordinal)) : b));
        Assert.Null(Bundles.Read(changed, scratch, out var problem));
        Assert.Equal("YourData.Bundle.Damaged", problem);

        string missing = Path.Combine(dir, "missing" + Bundles.Extension);
        File.WriteAllBytes(missing, Rezip(good, (n, b) => n == "range-plans.json" ? null : b));
        Assert.Null(Bundles.Read(missing, scratch, out _));
    }

    [Theory]
    [InlineData("CON.grtload", "CON_.grtload")]
    [InlineData("nul", "nul_.grtload")]
    [InlineData("com1.backup.gmpload", "com1.backup_.gmpload")]
    [InlineData("Lpt9 .grtload", "Lpt9_.grtload")]
    [InlineData("Console.grtload", "Console.grtload")]
    [InlineData("Load‮gnp.grtload", "Loadgnp.grtload")]
    [InlineData("​‎﻿.grtload", "Load.grtload")]
    public void A_name_from_a_bundle_is_never_a_device_nor_holds_format_characters(string name, string safe) =>
        Assert.Equal(safe, Bundles.SafeName(name));

    [Fact]
    public void A_long_name_of_wide_characters_fits_a_file_name_and_never_splits_a_character()
    {
        string name = string.Concat(Enumerable.Repeat("\U0001F52B装", 100)) + ".grtload";   // 7 bytes a pair, 700 in all
        string safe = Bundles.SafeName(name);
        string stem = Path.GetFileNameWithoutExtension(safe);
        Assert.InRange(Encoding.UTF8.GetByteCount(stem), 1, Bundles.MaxNameBytes);
        Assert.True(Encoding.UTF8.GetByteCount(safe) <= 255);
        Assert.Equal(safe, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(safe)));   // no half pair
        Assert.EndsWith(".grtload", safe, StringComparison.Ordinal);
        Assert.Equal(safe, Bundles.SafeName(safe));
    }
}
