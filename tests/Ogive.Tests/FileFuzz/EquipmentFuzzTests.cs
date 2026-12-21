using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Equipment;
using Xunit;
using EquipStore = Ogive.Core.Store.Equipment;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged equipment.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (every number in range or not there, ids unique, an upkeep count never ahead of
/// itself), keeps the damaged file renamed beside it, the sheet opens on it in every region, and what it then writes
/// reads back as a good file.</summary>
public class EquipmentFuzzTests
{
    static readonly DateOnly Day = new(2026, 12, 6);

    static EquipmentFile Good()
    {
        var f = new EquipmentFile { Schema = EquipStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            f.Scales.Add(new ScaleRecord
            {
                Id = "scale" + i, Name = $"Scale {i} ünïcode", CheckKg = 0.05, EveryDays = 30 + i, ToleranceKg = 0.00001,
                Checks = [new() { Id = $"c{i}a", Date = "2026-11-0" + (i + 1), ReadKg = 0.05001, Note = "warm" }, new() { Id = $"c{i}b", Date = "2026-12-01", ReadKg = 0.04999 }],
            });
            f.Throws.Add(new ThrowTest { Id = "throw" + i, Date = "2026-12-0" + (i + 1), Thrower = "Drum", Setting = "12 clicks", Powder = "Varget", ThrowsKg = [0.0027, 0.00271, 0.00269 + i * 1e-6], Note = "a\nb" });
            f.Chronos.Add(new ChronoPair { Id = "chrono" + i, Date = "2026-12-02", NameA = "A", NameB = "B", Shots = [new() { A = 800, B = 803 }, new() { A = 810 }, new() { B = 805 + i }] });
            f.Dies.Add(new DieSet { Id = "die" + i, Cartridge = "6.5 Test " + i, Press = "Rock", ShellHolder = "#2", SizerRing = "2 o'clock", SeaterSetting = "0.312" });
            f.Upkeep.Add(new UpkeepTask { Id = "task" + i, What = "Barrel", Task = "Clean", Every = 150, Rounds = 200 + i, DoneAt = 100, DoneDate = "2026-11-01" });
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(EquipmentFile f, string what)
    {
        Assert.NotNull(f.Scales); Assert.NotNull(f.Throws); Assert.NotNull(f.Chronos); Assert.NotNull(f.Dies); Assert.NotNull(f.Upkeep);
        var ids = f.Scales.Select(s => s.Id).Concat(f.Throws.Select(t => t.Id))
            .Concat(f.Chronos.Select(c => c.Id)).Concat(f.Dies.Select(d => d.Id)).Concat(f.Upkeep.Select(u => u.Id)).ToList();
        Assert.All(ids, id => Assert.False(string.IsNullOrWhiteSpace(id), what));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        foreach (var list in new[] { f.Scales.Count, f.Throws.Count, f.Chronos.Count, f.Dies.Count, f.Upkeep.Count }) Assert.True(list <= EquipStore.ListMax, what);
        foreach (var s in f.Scales)
        {
            Assert.NotNull(s.Name); Assert.NotNull(s.Checks);
            Assert.Equal(s.Checks.Count, s.Checks.Select(c => c.Id).Distinct().Count());
            Assert.True(s.Checks.Count <= EquipStore.ListMax, what);
            Assert.True(s.CheckKg is null || EquipStore.MassOk(s.CheckKg.Value), what);
            Assert.True(s.ToleranceKg is null || EquipStore.ToleranceOk(s.ToleranceKg.Value), what);
            Assert.True(s.EveryDays is null || EquipStore.DaysOk(s.EveryDays.Value), what);
            foreach (var c in s.Checks) { Assert.NotNull(c.Date); Assert.NotNull(c.Note); Assert.True(c.ReadKg is null || EquipStore.MassOk(c.ReadKg.Value), what); }
            _ = EquipmentMath.State(s, Day);
            _ = EquipmentMath.Drifts(s);
        }
        foreach (var t in f.Throws)
        {
            Assert.NotNull(t.Thrower); Assert.NotNull(t.Setting); Assert.NotNull(t.Powder); Assert.NotNull(t.Note); Assert.NotNull(t.Date);
            Assert.All(t.ThrowsKg, k => Assert.True(EquipStore.MassOk(k), what));
            _ = EquipmentMath.Of(t.ThrowsKg);
        }
        foreach (var c in f.Chronos)
        {
            Assert.NotNull(c.NameA); Assert.NotNull(c.NameB); Assert.NotNull(c.Note); Assert.NotNull(c.Shots);
            Assert.All(c.Shots, s => Assert.True((s.A is null || EquipStore.SpeedOk(s.A.Value)) && (s.B is null || EquipStore.SpeedOk(s.B.Value)), what));
            Assert.True(c.Shots.Count == 0 || (c.Shots[^1].A ?? c.Shots[^1].B) != null, what);
            Assert.True(c.Shots.Count <= EquipStore.ListMax, what);
            _ = EquipmentMath.Agree(c);
        }
        foreach (var d in f.Dies)
            foreach (var s in new[] { d.Cartridge, d.Press, d.ShellHolder, d.SizerDie, d.SizerRing, d.SeaterDie, d.SeaterRing, d.SeaterSetting, d.Notes }) Assert.NotNull(s);
        foreach (var u in f.Upkeep)
        {
            Assert.NotNull(u.What); Assert.NotNull(u.Task); Assert.NotNull(u.Notes); Assert.NotNull(u.DoneDate);
            Assert.True(EquipStore.RoundsOk(u.Rounds) && EquipStore.RoundsOk(u.DoneAt) && u.DoneAt <= u.Rounds, what);
            Assert.True(u.Every is null || EquipStore.EveryOk(u.Every.Value), what);
            _ = EquipmentMath.State(u);
        }
        _ = EquipmentMath.Reminders(f, Day);
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("equip-fuzz"));
            string file = store.PathOf(EquipStore.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<EquipmentFile> book;
            try { book = EquipStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None)
            {
                fine++;
                Assert.Empty(kept);
                Assert.Null(book.Notice);
            }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
                Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice, StringComparison.Ordinal);
            }
            // whatever came out writes and reads back as a good file
            Assert.True(book.Change(f => f.Dies.Add(new DieSet { Id = EquipStore.NewId(), Cartridge = "after" }), out var problem), $"{name}: {problem}");
            var back = store.Read(EquipStore.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Dies, d => d.Cartridge == "after");
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_main_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("equip-fuzz-bak"));
            string file = store.PathOf(EquipStore.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = EquipStore.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Scales.Count);
            Assert.Equal(3, book.Data.Upkeep.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_in_every_region_and_says_so_once()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("equip-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(EquipStore.Name), bytes);
            var problems = new List<string>();
            var vm = new EquipmentViewModel { Store = () => store, Today = () => Day, SayProblem = (t, _) => problems.Add(t) };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                foreach (var tab in vm.Tabs.ToList())
                {
                    vm.ChooseTab(tab);
                    Assert.Equal(tab.Id, vm.Tab);
                    vm.New();
                    Assert.True(vm.HasSelected, $"{name} {tab.Id}");
                }
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
