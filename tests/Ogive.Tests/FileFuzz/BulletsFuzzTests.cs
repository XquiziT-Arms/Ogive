using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged bullets.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (the sort, the stats, the magazine check and the drawing all work on it), keeps
/// the damaged file renamed beside it, and what it then writes reads back as a good file.</summary>
public class BulletsFuzzTests
{
    static BulletFile Good()
    {
        var f = new BulletFile { Schema = BulletLots.Schema, Tools = new SeatingTools { ComparatorOffsetM = -0.0254, MagazineM = 0.0745, LandsAs = SeatingTools.Comparator } };
        for (int i = 0; i < 3; i++)
        {
            var l = new BulletLot { Id = "l" + i, Name = $"Lot {i} ünïcode", Bullet = "180 Hybrid", Date = "2026-11-0" + (i + 1), Notes = "a\nb" };
            for (int n = 1; n <= 12; n++)
                l.Pieces.Add(new BulletPiece { No = n, WeightKg = 0.01166 + n * 1e-6, BtoM = 0.0240 + n * 1e-5, BearingM = 0.0105, LengthM = 0.0393 + n * 2e-5 });
            f.Lots.Add(l);
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(BulletFile f, string what)
    {
        Assert.NotNull(f.Lots); Assert.NotNull(f.Tools);
        Assert.Equal(f.Lots.Count, f.Lots.Select(l => l.Id).Distinct().Count());
        Assert.Contains(f.Tools.LandsAs, SeatingTools.LandsKinds);
        Assert.True(f.Tools.ComparatorOffsetM is null || BulletLots.OffsetOk(f.Tools.ComparatorOffsetM.Value), what);
        Assert.True(f.Tools.MagazineM is null || BulletLots.MagazineOk(f.Tools.MagazineM.Value), what);
        foreach (var l in f.Lots)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Id), what);
            Assert.NotNull(l.Name); Assert.NotNull(l.Bullet); Assert.NotNull(l.Date); Assert.NotNull(l.Notes); Assert.NotNull(l.Pieces);
            Assert.True(l.Pieces.Count <= BulletLots.MaxPieces, what);
            foreach (var p in l.Pieces)
            {
                Assert.NotNull(p);
                Assert.InRange(p.No, 1, BulletLots.MaxNo);
                Assert.True(p.WeightKg is null || BulletLots.WeightOk(p.WeightKg.Value), what);
                foreach (var len in new[] { p.BtoM, p.BearingM, p.LengthM })
                    Assert.True(len is null || BulletLots.LengthOk(len.Value), what);
            }
            Assert.True(BulletLots.NextNo(l) is >= 1 and <= BulletLots.MaxNo, what);
            foreach (var m in Enum.GetValues<BulletMeasure>())
            {
                _ = BulletSort.Stats(l.Pieces, m);
                var (bins, groups) = BulletSort.Sort(l.Pieces, m, v => v * 1000);
                Assert.Equal(groups.Sum(g => g.Cases.Count), l.Pieces.Count(p => BulletSort.ValueOf(p, m) != null));
                _ = bins;
            }
            var (bto, bearing, length, _) = BulletSort.Means(l.Pieces);
            _ = BulletShape.Build(0.00782, length ?? 0.039, 1, 0.004, 0.00782, 0.0065, bearing, bto);
            var lengths = new SeatingLengths(0.0515, 0.039, 0.007, 0.0835, null, null, 0.00782, 1, 0.004, 0.00782, 0.0065);
            _ = Seating.Fit(Seating.Longest(lengths, 0.0835, l.Pieces), f.Tools.MagazineM);
        }
    }

    [Fact]
    public void Every_damaged_bullets_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("bullets-fuzz"));
            string file = store.PathOf(BulletLots.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<BulletFile> book;
            try { book = BulletLots.Open(store); }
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
            Assert.True(book.Change(f => f.Lots.Add(new BulletLot { Id = BulletLots.NewId(), Name = "after", Pieces = [new BulletPiece { No = 1, WeightKg = 0.01 }] }), out var problem), $"{name}: {problem}");
            var back = store.Read(BulletLots.Kind);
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
            var store = new SideStore(TestHome.NewFolder("bullets-fuzz-bak"));
            string file = store.PathOf(BulletLots.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = BulletLots.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Lots.Count);
            Assert.Equal(36, book.Data.Lots.Sum(l => l.Pieces.Count));
            Assert.Equal(0.0745, book.Data.Tools.MagazineM);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void A_salvaged_file_keeps_every_lot_bullet_measurement_and_tool_that_still_reads()
    {
        // one bad weight, one bad bullet, one bad tool: the rest of the lot, bullet and tools is kept
        string json = """
        { "schema": 1, "lots": [ { "id": "l", "name": "Kept", "pieces": [
            { "no": 1, "weightKg": "heavy", "btoM": 0.024 }, { "no": 2, "weightKg": 0.0117 }, 7 ] },
            { "id": "m", "name": "Other", "notes": 3 } ],
          "tools": { "magazineM": "long", "comparatorOffsetM": -0.02, "landsAs": "sideways" } }
        """;
        var store = new SideStore(TestHome.NewFolder("bullets-salvage"));
        File.WriteAllText(store.PathOf(BulletLots.Name), json);
        var book = BulletLots.Open(store);
        Assert.Equal(SideProblem.Salvaged, book.Problem);
        Assert.Equal(2, book.Data.Lots.Count);
        var l = book.Data.Lots[0];
        Assert.Equal("Kept", l.Name);
        Assert.Equal(2, l.Pieces.Count);
        Assert.Null(l.Pieces[0].WeightKg);
        Assert.Equal(0.024, l.Pieces[0].BtoM!.Value, 12);
        Assert.Equal(0.0117, l.Pieces[1].WeightKg!.Value, 12);
        Assert.Equal("Other", book.Data.Lots[1].Name);
        Assert.Equal("", book.Data.Lots[1].Notes);
        Assert.Null(book.Data.Tools.MagazineM);
        Assert.Equal(-0.02, book.Data.Tools.ComparatorOffsetM!.Value, 12);
        Assert.Equal(SeatingTools.Overall, book.Data.Tools.LandsAs);
        AssertUsable(book.Data, "salvaged");
    }
}
