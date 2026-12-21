using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>brass-lots.json with the new fields (retired, its note, the user's retire rules, lengths
/// measured, pocket feel notes, firings from range days), damaged every way the corpus knows. The store reads something
/// usable and keeps the damaged file beside it; every life sum and reminder works on what came out; what is then written
/// reads back as a good file.</summary>
public class BrassLifeFuzzTests
{
    static BrassFile Good()
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        for (int i = 0; i < 3; i++)
        {
            var lot = new BrassLot
            {
                Id = "lot" + i, Name = $"Lot {i} ünïcode", Count = 100, Bought = "2026-01-15",
                Retired = i == 2 ? "2026-11-30" : null, RetiredNote = i == 2 ? "necks split" : null,
                Rules = new BrassRules { RetireFirings = 8, AnnealEvery = 3, TrimAtM = 0.0487, RemindLoose = true },
            };
            lot.Events.Add(new BrassEvent { Id = "m" + i, Kind = BrassEvent.Measured, Date = "2026-04-01", LengthM = 0.0486 });
            lot.Events.Add(new BrassEvent { Id = "f" + i, Kind = BrassEvent.Fired, Date = "2026-04-02", Day = "day" + i, Note = "Club" });
            lot.Events.Add(new BrassEvent { Id = "n" + i, Kind = BrassEvent.Measured, Date = "2026-04-03", LengthM = 0.0487 });
            lot.Events.Add(new BrassEvent { Id = "t" + i, Kind = BrassEvent.Trimmed, Date = "2026-04-03", LengthM = 0.04855 });
            lot.Events.Add(new BrassEvent { Id = "a" + i, Kind = BrassEvent.Annealed, Date = "2026-04-04" });
            lot.Events.Add(new BrassEvent { Id = "p" + i, Kind = BrassEvent.Pocket, Date = "2026-04-05", Feel = BrassLife.Loose, Note = "slid in" });
            f.Lots.Add(lot);
            f.Uses.Add(new BrassUse { Lot = lot.Id, Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) });
        }
        return f;
    }

    static RangeDayFile Days() => new()
    {
        Days = [new RangeDay { Id = "day0", Date = "2026-04-02", Place = "Club", Load = LoadLinks.Of("/loads/load 0.grtload", new LoadIdentity("6.5 Test", "B", "P", "load 0")) },
                new RangeDay { Id = "day9", Date = "2026-05-02", Place = "North", Load = LoadLinks.Of("/loads/load 1.grtload", new LoadIdentity("6.5 Test", "B", "P", "load 1")) }],
    };

    static void AssertLives(BrassFile f, string what)
    {
        foreach (var lot in f.Lots)
        {
            Assert.True(lot.Retired is null || lot.Retired.Trim().Length > 0, what);
            Assert.True(lot.RetiredNote is null || lot.Retired != null, what);
            if (lot.Rules is { } r)
            {
                Assert.True(r.RetireFirings is null or (>= 1 and <= BrassLife.MaxFirings), what);
                Assert.True(r.AnnealEvery is null or (>= 1 and <= BrassLife.MaxFirings), what);
                Assert.True(r.TrimAtM is null || (double.IsFinite(r.TrimAtM.Value) && r.TrimAtM > 0 && r.TrimAtM <= 1), what);
                Assert.True(r.RemindLoose is null or true, what);
            }
            foreach (var e in lot.Events)
            {
                Assert.True(e.Feel is null || e.Feel.Trim().Length > 0, what);
                Assert.True(e.Day is null || e.Day.Trim().Length > 0, what);
            }
            var points = BrassLife.Lengths(lot);
            Assert.All(points, p => Assert.True(double.IsFinite(p.LengthM) && p.Firing >= 0, what));
            var growth = BrassLife.GrowthPerFiring(points);
            Assert.True(growth is null || double.IsFinite(growth.Value), what);
            _ = BrassLife.FiringsSince(lot, BrassEvent.Annealed);
            _ = BrassLife.NewestFeel(lot);
            foreach (var rem in BrassLife.Reminders(lot)) Assert.True(double.IsFinite(rem.Now) && double.IsFinite(rem.Limit), what);
            var days = BrassLife.DaysNotLogged(f, Days(), lot.Id);
            Assert.All(days, d => Assert.DoesNotContain(lot.Events, e => e.Kind == BrassEvent.Fired && e.Day == d.Id));
            _ = BrassLife.Cases(null, lot.Id);
        }
    }

    [Fact]
    public void Every_damaged_brass_file_with_life_fields_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("brass-life-fuzz"));
            File.WriteAllBytes(store.PathOf(BrassLots.Name), bytes);
            SideBook<BrassFile> book;
            try { book = BrassLots.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.False(book.ReadOnly, name);
            try { AssertLives(book.Data, name); }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException) { Assert.Fail($"{name}: a sum threw {e.GetType().Name}: {e.Message}"); }
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None) { fine++; Assert.Empty(kept); }
            else
            {
                damaged++;
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
            }
            // a change through the life part writes and reads back as a good file
            string? id = book.Data.Lots.FirstOrDefault()?.Id;
            Assert.True(book.Change(f =>
            {
                if (id == null) f.Lots.Add(new BrassLot { Id = id = "after" });
                BrassLife.Retire(f, id!, "2026-12-06", "fuzz");
                BrassLife.AddDayFirings(f, id!, BrassLife.DaysNotLogged(f, Days(), id!));
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(BrassLots.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            Assert.Equal("2026-12-06", BrassLots.Find(back.Data, id!)!.Retired);
            AssertLives(back.Data, name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void An_exported_lot_keeps_its_life_and_a_damaged_one_imports_usable_or_not_at_all()
    {
        var one = BrassLots.Export(Good(), "lot2");
        var good = JsonSerializer.SerializeToUtf8Bytes(one, SideStore.Json);
        string dir = TestHome.NewFolder("brass-life-fuzz-import");
        string path = Path.Combine(dir, "lot" + BrassLots.Extension);
        File.WriteAllBytes(path, good);
        var lot = BrassLots.ImportOne(path)!;
        Assert.Equal(("2026-11-30", "necks split", 8), (lot.Retired, lot.RetiredNote, lot.Rules!.RetireFirings));
        Assert.Contains(lot.Events, e => e.Kind == BrassEvent.Pocket && e.Feel == BrassLife.Loose);
        foreach (var (name, bytes) in Corpus.Json(good))
        {
            File.WriteAllBytes(path, bytes);
            BrassLot? got;
            try { got = BrassLots.ImportOne(path); }
            catch (Exception e) { Assert.Fail($"{name}: import threw {e.GetType().Name}: {e.Message}"); return; }
            if (got == null) continue;
            var f = new BrassFile { Lots = [got] };
            BrassLots.Tidy(f);
            AssertLives(f, name);
        }
    }
}
