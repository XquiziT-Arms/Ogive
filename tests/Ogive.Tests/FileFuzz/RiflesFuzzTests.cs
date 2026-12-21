using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;
using RifleStore = Ogive.Core.Store.Rifles;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged rifles.json never stops Ogive and is never written over. Whatever is on disk, the
/// store reads something usable (the round counts, the log, the lands checks, the velocity chart all work on it), keeps the
/// damaged file renamed beside it, and what it then writes reads back as a good file.</summary>
public class RiflesFuzzTests
{
    static RifleFile Good()
    {
        var f = new RifleFile { Schema = RifleStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            var r = new Rifle { Id = "r" + i, Name = $"Rifle {i} ünïcode", Notes = "a\nb" };
            for (int j = 0; j < 2; j++)
            {
                var b = new Barrel
                {
                    Id = $"b{i}{j}", Name = "Barrel " + j, LengthM = 0.6 + j * 0.05, TwistM = 0.2032, ThroatM = 0.0035,
                    Fitted = "2026-0" + (j + 1) + "-01", RoundsBefore = 50 * j, Notes = "n",
                };
                b.Events.Add(new BarrelEvent { Id = "f" + i + j, Kind = BarrelEvent.Fired, Date = "2026-04-01", Rounds = 60 });
                b.Events.Add(new BarrelEvent { Id = "c" + i + j, Kind = BarrelEvent.Cleaned, Date = "2026-04-02" });
                b.Events.Add(new BarrelEvent { Id = "l" + i + j, Kind = BarrelEvent.Lands, Date = "2026-04-03", LengthM = 0.0712, Note = "n" });
                r.Barrels.Add(b);
            }
            f.Rifles.Add(r);
            f.Uses.Add(new BarrelUse { Barrel = $"b{i}1", Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) });
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(RifleFile f, string what)
    {
        Assert.NotNull(f.Rifles); Assert.NotNull(f.Uses);
        Assert.Equal(f.Rifles.Count, f.Rifles.Select(r => r.Id).Distinct().Count());
        var barrels = f.Rifles.SelectMany(r => r.Barrels).ToList();
        Assert.Equal(barrels.Count, barrels.Select(b => b.Id).Distinct().Count());
        foreach (var r in f.Rifles)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Id), what);
            Assert.NotNull(r.Name); Assert.NotNull(r.Notes); Assert.NotNull(r.Barrels);
        }
        foreach (var b in barrels)
        {
            Assert.False(string.IsNullOrWhiteSpace(b.Id), what);
            Assert.NotNull(b.Name); Assert.NotNull(b.Fitted); Assert.NotNull(b.Notes); Assert.NotNull(b.Events);
            foreach (var len in new[] { b.LengthM, b.TwistM, b.ThroatM })
                Assert.True(len is null || RifleStore.LengthOk(len.Value), what);
            Assert.InRange(b.RoundsBefore, 0, RifleStore.MaxRounds);
            Assert.Equal(b.Events.Count, b.Events.Select(e => e.Id).Distinct().Count());
            foreach (var e in b.Events)
            {
                Assert.NotNull(e.Kind); Assert.NotNull(e.Date); Assert.NotNull(e.Note);
                Assert.True(e.Rounds is null || (e.Rounds >= 0 && e.Rounds <= RifleStore.MaxRounds), what);
                Assert.True(e.LengthM is null || RifleStore.LengthOk(e.LengthM.Value), what);
            }
            Assert.InRange(RifleStore.Rounds(b), 0, RifleStore.MaxRounds);
            Assert.InRange(RifleStore.RoundsAt(b, new DateTime(2026, 4, 1)), 0, RifleStore.MaxRounds);
            _ = RifleStore.Log(b);
            _ = RifleStore.LandsLog(b);
            _ = RifleStore.RoundsSinceCleaning(b);
            _ = BarrelVelocity.For(b, [], null, null, null);
        }
        Assert.Equal(f.Uses.Count, f.Uses.Select(u => u.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var u in f.Uses)
        {
            Assert.Contains(barrels, b => b.Id == u.Barrel);
            Assert.False(string.IsNullOrEmpty(u.Load.Path), what);
            _ = LoadLinks.FingerprintOf(u.Load);
        }
    }

    [Fact]
    public void Every_damaged_rifles_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("rifles-fuzz"));
            string file = store.PathOf(RifleStore.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<RifleFile> book;
            try { book = RifleStore.Open(store); }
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
            Assert.True(book.Change(f => f.Rifles.Add(new Rifle { Name = "after", Barrels = [new Barrel { Name = "after" }] }), out var problem), $"{name}: {problem}");
            var back = store.Read(RifleStore.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Rifles, r => r.Name == "after");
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
            var store = new SideStore(TestHome.NewFolder("rifles-fuzz-bak"));
            string file = store.PathOf(RifleStore.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = RifleStore.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Rifles.Count);
            Assert.Equal(6, book.Data.Rifles.Sum(r => r.Barrels.Count));
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void A_salvaged_file_keeps_every_rifle_barrel_and_entry_that_still_reads()
    {
        // one bad barrel length and one bad entry: the rest of the rifle, barrel and log is kept
        string json = """
        { "schema": 1, "rifles": [ { "id": "r", "name": "Kept", "barrels": [
            { "id": "b", "name": "B", "lengthM": "long", "events": [ { "id": "e1", "kind": "fired", "rounds": "many" }, { "id": "e2", "kind": "fired", "rounds": 40 } ] },
            { "id": "c", "name": "C", "twistM": 0.2032 } ] } ],
          "uses": [ { "barrel": "c", "load": { "path": "/l/x.grtload" } }, { "barrel": 3 } ] }
        """;
        var store = new SideStore(TestHome.NewFolder("rifles-salvage"));
        File.WriteAllText(store.PathOf(RifleStore.Name), json);
        var book = RifleStore.Open(store);
        Assert.Equal(SideProblem.Salvaged, book.Problem);
        var r = Assert.Single(book.Data.Rifles);
        Assert.Equal("Kept", r.Name);
        Assert.Equal(2, r.Barrels.Count);
        Assert.Equal(40, RifleStore.Rounds(r.Barrels[0]));
        Assert.Equal(0.2032, r.Barrels[1].TwistM!.Value, 9);
        Assert.Equal("c", Assert.Single(book.Data.Uses).Barrel);
        AssertUsable(book.Data, "salvaged");
    }
}
