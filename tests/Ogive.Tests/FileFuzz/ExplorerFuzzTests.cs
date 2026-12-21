using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Tests.FileFuzz;

/// <summary>Explorer.json, the pressure ceiling the user typed per load. Whatever is on disk, the
/// file opens, every ceiling read is finite, at least 0 and no more than Ogive keeps, the Explorer sheet opens on it, and
/// a ceiling then written reads back.</summary>
public class ExplorerFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new ExplorerFile { Schema = ExplorerStore.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadExplorer
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Ceiling = i == 1 ? 0 : 4100.5 + i,
            });
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertCeilings(ExplorerFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.True(double.IsFinite(l.Ceiling) && l.Ceiling >= 0 && l.Ceiling <= ExplorerStore.MaxCeilingBar, $"{what}: {l.Ceiling}");
        }
    }

    [Fact]
    public void Every_damaged_file_opens_with_ceilings_in_range_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"ceiling\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("explorer-fuzz"));
            File.WriteAllBytes(store.PathOf(ExplorerStore.Name), bytes);
            SideBook<ExplorerFile> book;
            try { book = ExplorerStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertCeilings(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f => ExplorerStore.For(f, link).Ceiling = 3800.25, out var problem), $"{name}: {problem}");
            var back = store.Read(ExplorerStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertCeilings(back.Data, name);
            Assert.Equal(3800.25, back.Data.Loads.Single(l => l.Load.Path == link.Path).Ceiling);
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Ceilings_out_of_range_or_of_the_wrong_kind_are_held_in_range_and_the_other_records_kept()
    {
        var store = new SideStore(TestHome.NewFolder("explorer-fuzz-range"));
        File.WriteAllText(store.PathOf(ExplorerStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"ceiling":1e300},
              {"load":{"path":"/b.grtload"},"ceiling":-40},
              {"load":{"path":"/c.grtload"},"ceiling":"high"},
              {"load":{"path":"/d.grtload"},"ceiling":4123.5},
              {"load":"not a link","ceiling":4000},
              null,
              {"load":{"path":"/d.grtload"},"ceiling":4200}
            ]}
            """);
        var book = ExplorerStore.Open(store);
        AssertCeilings(book.Data, "range");
        double Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p).Ceiling;
        Assert.Equal(ExplorerStore.MaxCeilingBar, Of("/a.grtload"));
        Assert.Equal(0, Of("/b.grtload"));
        Assert.Equal(0, Of("/c.grtload"));
        Assert.Equal(4200, Of("/d.grtload"));   // one record per path: the last
        Assert.Equal(4, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_keeps_a_typed_ceiling()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("explorer-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("explorer-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(ExplorerStore.Name), bytes);
            var vm = new ExplorerViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                Assert.False(vm.CeilingBad, name);
                vm.CeilingText = "58000";
                Assert.True(vm.Commit(), name);
                Assert.False(vm.HasDraft, name);
                Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).ToBase(58000), vm.Ceiling(out bool typed), 6);
                Assert.True(typed, name);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
