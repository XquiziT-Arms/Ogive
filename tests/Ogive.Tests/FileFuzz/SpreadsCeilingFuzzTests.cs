using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests.FileFuzz;

/// <summary>The pressure ceiling kept in spreads.json. Whatever is on disk, every ceiling read is
/// finite, at least 0 and no more than Ogive keeps, the sheet and its Distribution region open on it, and a ceiling then
/// written reads back.</summary>
public class SpreadsCeilingFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new SpreadsFile { Schema = SpreadStore.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadSpreads
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Charge = new() { On = true, Sd = 0.003e-3 },
                Samples = 500, Seed = 4242 + i, Day = "",
                Ceiling = i == 1 ? 0 : 4100.5 + i,
            });
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertCeilings(SpreadsFile f, string what)
    {
        foreach (var l in f.Loads)
            Assert.True(double.IsFinite(l.Ceiling) && l.Ceiling >= 0 && l.Ceiling <= SpreadStore.MaxCeilingBar, $"{what}: {l.Ceiling}");
    }

    [Fact]
    public void Every_damaged_file_reads_with_a_ceiling_in_range_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"ceiling\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("ceiling-fuzz"));
            File.WriteAllBytes(store.PathOf(SpreadStore.Name), bytes);
            SideBook<SpreadsFile> book;
            try { book = SpreadStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertCeilings(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f => SpreadStore.For(f, link).Ceiling = 3800.25, out var problem), $"{name}: {problem}");
            var back = store.Read(SpreadStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertCeilings(back.Data, name);
            Assert.Equal(3800.25, back.Data.Loads.Single(l => l.Load.Path == link.Path).Ceiling);
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Ceilings_out_of_range_or_of_the_wrong_kind_are_held_in_range_and_the_rest_of_the_record_kept()
    {
        var store = new SideStore(TestHome.NewFolder("ceiling-fuzz-range"));
        File.WriteAllText(store.PathOf(SpreadStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"ceiling":1e300,"seed":11},
              {"load":{"path":"/b.grtload"},"ceiling":-40,"seed":12},
              {"load":{"path":"/c.grtload"},"ceiling":"high","seed":13},
              {"load":{"path":"/d.grtload"},"ceiling":4123.5,"charge":"oops","seed":14}
            ]}
            """);
        var book = SpreadStore.Open(store);
        AssertCeilings(book.Data, "range");
        double Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p).Ceiling;
        Assert.Equal(SpreadStore.MaxCeilingBar, Of("/a.grtload"));
        Assert.Equal(0, Of("/b.grtload"));
        Assert.Equal(0, Of("/c.grtload"));
        Assert.Equal(4123.5, Of("/d.grtload"));
        Assert.Equal(13, book.Data.Loads.Single(l => l.Load.Path == "/c.grtload").Seed);
    }

    [Fact]
    public void The_distribution_region_opens_on_every_damaged_file()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("ceiling-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("ceiling-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(SpreadStore.Name), bytes);
            var vm = new SpreadsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                var d = vm.Distribution;
                vm.SetUnits(UnitSet.Imperial);
                Assert.False(d.CeilingBad, name);
                d.CeilingText = "58000";
                Assert.True(vm.Commit(), name);
                Assert.False(d.HasDraft, name);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
        }
    }
}
