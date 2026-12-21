using System.Text.Json;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged brass-lots.json, or a damaged exported lot, never stops Ogive and is never written
/// over. Whatever is on disk, the store reads something usable, keeps the damaged file renamed beside it, and what it
/// then writes reads back as a good file.</summary>
public class BrassFuzzTests
{
    static BrassFile Good()
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        for (int i = 0; i < 3; i++)
        {
            var lot = new BrassLot { Id = "lot" + i, Name = $"Lot {i} ünïcode", Maker = "Maker", Cartridge = "6.5 Test", Count = 100 + i, Bought = "2026-0" + (i + 1) + "-15", Notes = "a\nb" };
            lot.Events.Add(new BrassEvent { Id = "f" + i, Kind = BrassEvent.Fired, Date = "2026-04-01" });
            lot.Events.Add(new BrassEvent { Id = "t" + i, Kind = BrassEvent.Trimmed, Date = "2026-04-02", LengthM = 0.0486 });
            lot.Events.Add(new BrassEvent { Id = "l" + i, Kind = BrassEvent.Lost, Date = "2026-04-03", Cases = 2, Note = "n" });
            f.Lots.Add(lot);
            f.Uses.Add(new BrassUse { Lot = lot.Id, Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) });
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(BrassFile f, string what)
    {
        Assert.NotNull(f.Lots); Assert.NotNull(f.Uses);
        Assert.Equal(f.Lots.Count, f.Lots.Select(l => l.Id).Distinct().Count());
        foreach (var lot in f.Lots)
        {
            Assert.False(string.IsNullOrWhiteSpace(lot.Id), what);
            Assert.NotNull(lot.Name); Assert.NotNull(lot.Maker); Assert.NotNull(lot.Cartridge); Assert.NotNull(lot.Bought); Assert.NotNull(lot.Notes);
            Assert.InRange(lot.Count, 0, BrassLots.MaxCount);
            Assert.InRange(BrassLots.CasesLeft(lot), 0, lot.Count);
            Assert.True(BrassLots.Firings(lot) >= 0);
            foreach (var e in lot.Events)
            {
                Assert.NotNull(e.Kind); Assert.NotNull(e.Date); Assert.NotNull(e.Note);
                Assert.True(e.LengthM is null || (double.IsFinite(e.LengthM.Value) && e.LengthM > 0 && e.LengthM <= 1), what);
                Assert.True(e.Cases is null || e.Cases >= 0, what);
            }
            _ = BrassLots.Log(lot);
        }
        foreach (var u in f.Uses)
        {
            Assert.Contains(f.Lots, l => l.Id == u.Lot);
            Assert.False(string.IsNullOrEmpty(u.Load.Path), what);
            _ = LoadLinks.FingerprintOf(u.Load);
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("brass-fuzz"));
            string file = store.PathOf(BrassLots.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<BrassFile> book;
            try { book = BrassLots.Open(store); }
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
            Assert.True(book.Change(f => f.Lots.Add(new BrassLot { Name = "after" }), out var problem), $"{name}: {problem}");
            var back = store.Read(BrassLots.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Lots, l => l.Name == "after");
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
            var store = new SideStore(TestHome.NewFolder("brass-fuzz-bak"));
            string file = store.PathOf(BrassLots.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = BrassLots.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Lots.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Every_damaged_exported_lot_is_refused_or_imports_one_usable_lot_and_is_never_changed()
    {
        var one = BrassLots.Export(Good(), "lot1");
        var good = JsonSerializer.SerializeToUtf8Bytes(one, SideStore.Json);
        string dir = TestHome.NewFolder("brass-fuzz-import");
        int refused = 0, imported = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            string path = Path.Combine(dir, "lot" + BrassLots.Extension);
            File.WriteAllBytes(path, bytes);
            BrassLot? lot;
            try { lot = BrassLots.ImportOne(path); }
            catch (Exception e) { Assert.Fail($"{name}: import threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
            if (lot == null) { refused++; continue; }
            imported++;
            var f = new BrassFile { Lots = [lot] };
            BrassLots.Tidy(f);
            AssertUsable(f, name);
        }
        Assert.True(refused > 20 && imported > 0, $"{refused} refused, {imported} imported");
    }
}
