using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged spreads.json never stops Ogive and is never written over. Whatever is on disk,
/// the store reads something usable (every SD finite, at least 0 and at most what Ogive keeps, the sample count and the
/// seed in range, one record per load), keeps the damaged file renamed beside it, the sheet opens on it, and what it then
/// writes reads back as a good file.</summary>
public class SpreadsFuzzTests
{
    static SpreadsFile Good()
    {
        var f = new SpreadsFile { Schema = SpreadStore.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadSpreads
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load ünï " + i)),
                Charge = new() { On = true, Sd = 0.003e-3 * (i + 1) },
                CaseVolume = new() { On = i == 1, Sd = 0.1e-6 },
                BulletWeight = new() { On = false, Sd = 0.005e-3 },
                Seating = new() { On = i == 2, Sd = 0.05e-3 },
                Temperature = new() { On = true, Sd = 2.5 },
                Samples = 500 + 1000 * i, Seed = 4242 + i, Day = i == 0 ? "day0" : "",
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(SpreadsFile f, string what)
    {
        Assert.NotNull(f.Loads);
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load); Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotNull(l.Day);
            Assert.InRange(l.Samples, MonteCarlo.MinSamples, MonteCarlo.MaxSamples);
            Assert.InRange(l.Seed, RangePlans.MinSeed, RangePlans.MaxSeed);
            foreach (var input in McSpreads.Inputs)
            {
                var s = SpreadStore.Input(l, input);
                Assert.NotNull(s);
                Assert.True(double.IsFinite(s.Sd) && s.Sd >= 0 && s.Sd <= SpreadStore.MaxSd(input), $"{what}: {input} {s.Sd}");
            }
            _ = LoadLinks.FingerprintOf(l.Load);
            _ = SpreadStore.ToCore(l);
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("spreads-fuzz"));
            string file = store.PathOf(SpreadStore.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<SpreadsFile> book;
            try { book = SpreadStore.Open(store); }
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
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f => SpreadStore.For(f, link).Charge.Sd = 0.002e-3, out var problem), $"{name}: {problem}");
            var back = store.Read(SpreadStore.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Loads, l => l.Load.Path == link.Path && l.Charge.Sd == 0.002e-3);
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
            var store = new SideStore(TestHome.NewFolder("spreads-fuzz-bak"));
            string file = store.PathOf(SpreadStore.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = SpreadStore.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Loads.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_are_held_in_range_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("spreads-fuzz-range"));
        File.WriteAllText(store.PathOf(SpreadStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"charge":{"on":true,"sd":1e300},"caseVolume":{"on":true,"sd":-4},"samples":5,"seed":-7,"day":null},
              {"load":{"path":"/b.grtload"},"charge":"oops","temperature":{"on":true,"sd":3},"samples":99999999999,"seed":12},
              {"load":{"path":""},"charge":{"on":true,"sd":1}},
              null
            ]}
            """);
        var book = SpreadStore.Open(store);
        AssertUsable(book.Data, "range");
        var a = book.Data.Loads.Single(l => l.Load.Path == "/a.grtload");
        Assert.Equal(SpreadStore.MaxSd(McInput.Charge), a.Charge.Sd);
        Assert.Equal(0, a.CaseVolume.Sd);
        Assert.Equal(MonteCarlo.MinSamples, a.Samples);
        var b = book.Data.Loads.Single(l => l.Load.Path == "/b.grtload");
        Assert.True(b.Temperature.On);
        Assert.Equal(3, b.Temperature.Sd);
        Assert.Equal(12, b.Seed);
        Assert.Equal(2, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("spreads-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("spreads-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(SpreadStore.Name), bytes);
            var problems = new List<string>();
            var vm = new SpreadsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            vm.Rows[0].On = true;
            Assert.True(vm.Rows[0].On, name);
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
