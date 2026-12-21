using System.Text;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeMode;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged range journal never stops Ogive. Whatever is in the file, reading it never
/// throws and gives either nothing or a state whose every shot is one the workups file takes (signs it knows, velocities
/// in range, real charges, no more than the limits); the Workup guide still opens on it and what it writes reads back as
/// a good workups.json; range mode still opens and saves.</summary>
[Collection("Language")]
public class RangeJournalFuzzTests
{
    static RangeJournalState Good()
    {
        var s = new RangeJournalState { Seq = 7, Workup = "w1", Name = "Ladder ünïcode", Load = LoadLinks.Of("/loads/ladder.grtload", new LoadIdentity("6.5 Test", "B", "P", "ladder")) };
        for (int i = 0; i < 3; i++)
            s.Strings.Add(new RangeJournalString
            {
                Id = "s" + i, MassKg = 0.0025 + 0.0001 * i, Confirm = i == 2,
                Shots = Enumerable.Range(0, 3).Select(n => new WorkupShot { VelocityMs = n == 2 ? null : 800 + n, Primer = Signs.PrimerLooks[n % 4], Ejector = n == 1, Bolt = Signs.BoltLifts[n % 3], Note = "n" }).ToList(),
            });
        return s;
    }

    static byte[] GoodLine() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(RangeJournalState? s, string what)
    {
        if (s == null) return;
        Assert.False(string.IsNullOrWhiteSpace(s.Workup), what);
        Assert.NotNull(s.Name); Assert.NotNull(s.Load); Assert.NotNull(s.Load.Path); Assert.NotNull(s.Strings);
        Assert.True(s.Strings.Count <= WorkupStore.MaxStrings, what);
        foreach (var x in s.Strings)
        {
            Assert.NotNull(x.Id);
            Assert.True(RangePlans.GoodMass(x.MassKg), what);
            Assert.True(x.Shots.Count <= WorkupStore.MaxShots, what);
            foreach (var y in x.Shots)
            {
                Assert.Contains(y.Primer, Signs.PrimerLooks);
                Assert.Contains(y.Bolt, Signs.BoltLifts);
                Assert.NotNull(y.Note);
                Assert.True(y.VelocityMs is null || WorkupStore.VelocityOk(y.VelocityMs.Value), what);
                Assert.True(y.ExpansionM is null || WorkupStore.ExpansionOk(y.ExpansionM.Value), what);
            }
        }
    }

    static IEnumerable<(string Name, byte[] Bytes)> Damaged()
    {
        var good = GoodLine();
        foreach (var x in Corpus.Bytes(good).Concat(Corpus.Json(good))) yield return x;
        // as the journal is on the disk: an older good line, then the damaged one (a torn write, a bad sector)
        byte[] older = Encoding.UTF8.GetBytes("\n" + JsonSerializer.Serialize(new RangeJournalState { Seq = 1, Workup = "w1", Strings = [new RangeJournalString { Id = "s0", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 801 }] }] }, new JsonSerializerOptions(SideStore.Json) { WriteIndented = false }) + "\n");
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(12)) yield return ("after a good line: " + name, [.. older, .. bytes]);
    }

    [Fact]
    public void Every_damaged_journal_reads_as_nothing_or_something_usable_and_never_throws()
    {
        int none = 0, some = 0;
        foreach (var (name, bytes) in Damaged())
        {
            RangeJournalState? s;
            try { s = RangeJournal.Parse(bytes); }
            catch (Exception e) { Assert.Fail($"{name}: Parse threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(s, name);
            if (s == null) none++; else some++;
            if (name.StartsWith("after a good line")) Assert.NotNull(s);   // the good line before it is never lost
        }
        Assert.True(none > 10 && some > 10, $"{none} unreadable, {some} read");
    }

    [Fact]
    public void The_Workup_guide_and_range_mode_open_on_every_damaged_journal_and_what_they_write_reads_back()
    {
        Loc.Use("en");
        foreach (var (name, bytes) in Damaged().Take(70))
        {
            var store = new SideStore(TestHome.NewFolder("journal-fuzz"));
            var book = WorkupStore.Open(store);
            Assert.True(book.Change(f =>
            {
                var w = new Workup { Id = "w1", Name = "Ladder", Load = LoadLinks.Of("/loads/ladder.grtload", new LoadIdentity("6.5 Test", "B", "P", "ladder")) };
                w.Strings.Add(new WorkupString { Id = "s0", MassKg = 0.0025 });
                f.Workups.Add(w);
            }, out _), name);
            string journal = RangeJournal.PathOf(store, "w1");
            Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
            File.WriteAllBytes(journal, bytes);
            int expected = RangeJournal.Count(RangeJournal.Parse(bytes));

            // range mode takes them up (still not saved), and lands them
            var vm = new RangeModeViewModel { Book = () => book, Store = () => store, Today = () => new DateOnly(2026, 12, 6) };
            try { Assert.True(vm.Open("w1", UnitSet.Metric), name); }
            catch (Exception e) { Assert.Fail($"{name}: range mode threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.Equal(expected, vm.PendingCount);
            vm.Key("8"); vm.Key("0"); vm.Key("0"); vm.Enter();
            vm.Close();
            Assert.False(File.Exists(journal), name);

            // a second damaged journal, left for the Workup guide to land
            File.WriteAllBytes(journal, bytes);
            var sheet = new Ogive.Features.Workup.WorkupViewModel { Store = () => store, Today = () => new DateOnly(2026, 12, 6), CurrentLoad = () => null };
            try { sheet.Open(UnitSet.Metric); }
            catch (Exception e) { Assert.Fail($"{name}: the Workup guide threw {e.GetType().Name}: {e.Message}"); return; }
            var back = store.Read(WorkupStore.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: workups.json reads back as {back.Problem}");
            int total = back.Data.Workups.Sum(w => w.Strings.Sum(x => x.Shots.Count));
            Assert.Equal(2 * expected + 1, total);
            Assert.False(File.Exists(journal) && expected > 0, name);
        }
    }

    [Fact]
    public void Round25_W1_a_damaged_journal_that_also_cannot_be_read_is_never_written_over_or_removed()
    {
        Loc.Use("en");
        foreach (var (name, bytes) in Damaged().Where((_, i) => i % 7 == 0).Take(12).Prepend(("good", GoodLine())))
        {
            var store = new SideStore(TestHome.NewFolder("journal-unread"));
            var book = WorkupStore.Open(store);
            Assert.True(book.Change(f =>
            {
                var w = new Workup { Id = "w1", Name = "Ladder", Load = LoadLinks.Of("/loads/ladder.grtload", new LoadIdentity("6.5 Test", "B", "P", "ladder")) };
                w.Strings.Add(new WorkupString { Id = "s0", MassKg = 0.0025 });
                f.Workups.Add(w);
            }, out _), name);
            string journal = RangeJournal.PathOf(store, "w1");
            Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
            File.WriteAllBytes(journal, bytes);
            var problems = new List<string>();
            using (Round25RangeTests.Unreadable(journal))
            {
                var vm = new RangeModeViewModel { Book = () => book, Store = () => store, Today = () => new DateOnly(2026, 12, 6), SayProblem = (t, _) => problems.Add(t) };
                try { Assert.False(vm.Open("w1", UnitSet.Metric), name); }
                catch (Exception e) { Assert.Fail($"{name}: range mode threw {e.GetType().Name}: {e.Message}"); return; }
                Assert.Equal([Loc.T("RangeMode.Unread")], problems);
                var sheet = new Ogive.Features.Workup.WorkupViewModel { Store = () => store, Today = () => new DateOnly(2026, 12, 6), CurrentLoad = () => null, SayProblem = (t, _) => problems.Add(t) };
                try { sheet.Open(UnitSet.Metric); }
                catch (Exception e) { Assert.Fail($"{name}: the Workup guide threw {e.GetType().Name}: {e.Message}"); return; }
                Assert.Equal(2, problems.Count);
                Assert.True(store.Read(WorkupStore.Kind).Problem == SideProblem.None, name);
            }
            // the bytes are as they were (no .bad copy, no rewrite), for a later read to land
            Assert.Equal(bytes, File.ReadAllBytes(journal));
            Assert.False(File.Exists(journal + ".bad"), name);
        }
    }
}
