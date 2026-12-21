using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;
using ExplorerStore = Ogive.Core.Store.Explorer;

namespace Ogive.Tests.FileFuzz;

/// <summary>The goal-seek part of explorer.json (the target kind, the velocity and pressure typed, the
/// node picked). Whatever is on disk, the file opens, every seek value read is a known kind, finite and in range, the node
/// one GMP lists or 0, the Explorer sheet's goal seek opens on it, and inputs then written read back.</summary>
public class ExplorerSeekFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new ExplorerFile { Schema = ExplorerStore.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadExplorer
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Ceiling = 4100.5 + i,
                Seek = i == 2 ? null : new ExplorerSeek
                {
                    Target = i == 0 ? ExplorerSeek.ByVelocity : ExplorerSeek.ByPressure,
                    Velocity = 850.5 + i, Pressure = 3900.25 + i, Node = 4.5 + i,
                },
            });
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertSeeks(ExplorerFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            if (l.Seek is not { } s) continue;
            Assert.False(string.IsNullOrEmpty(s.Target), $"{what}: {s.Target}");   // a kind this version does not know is kept as it is
            Assert.True(double.IsFinite(s.Velocity) && s.Velocity >= 0 && s.Velocity <= ExplorerSeeks.MaxVelocity, $"{what}: {s.Velocity}");
            Assert.True(double.IsFinite(s.Pressure) && s.Pressure >= 0 && s.Pressure <= ExplorerStore.MaxCeilingBar, $"{what}: {s.Pressure}");
            Assert.True(s.Node == 0 || (s.Node >= ExplorerSeeks.FirstNode && s.Node <= ExplorerSeeks.LastNode && s.Node * 2 == Math.Round(s.Node * 2)),
                $"{what}: node {s.Node}");
        }
    }

    [Fact]
    public void Every_damaged_file_opens_with_seek_values_in_range_and_written_ones_read_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"seek\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("explorer-seek-fuzz"));
            File.WriteAllBytes(store.PathOf(ExplorerStore.Name), bytes);
            SideBook<ExplorerFile> book;
            try { book = ExplorerStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertSeeks(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f => ExplorerStore.For(f, link).Seek =
                new ExplorerSeek { Target = ExplorerSeek.ByPressure, Velocity = 870, Pressure = 4050.5, Node = 5.5 }, out var problem), $"{name}: {problem}");
            var back = store.Read(ExplorerStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertSeeks(back.Data, name);
            var s = back.Data.Loads.Single(l => l.Load.Path == link.Path).Seek!;
            Assert.Equal((ExplorerSeek.ByPressure, 870.0, 4050.5, 5.5), (s.Target, s.Velocity, s.Pressure, s.Node));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Seek_values_out_of_range_or_of_the_wrong_kind_are_held_in_range_and_the_rest_kept()
    {
        var store = new SideStore(TestHome.NewFolder("explorer-seek-fuzz-range"));
        File.WriteAllText(store.PathOf(ExplorerStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"ceiling":4000,"seek":{"target":"pressure","velocity":1e300,"pressure":1e300,"node":25}},
              {"load":{"path":"/b.grtload"},"ceiling":4000,"seek":{"target":"sideways","velocity":-40,"pressure":-1,"node":4.3}},
              {"load":{"path":"/c.grtload"},"ceiling":4000,"seek":{"target":7,"velocity":"fast","pressure":[1],"node":"#4"}},
              {"load":{"path":"/d.grtload"},"ceiling":4000,"seek":"not a record"},
              {"load":{"path":"/e.grtload"},"ceiling":"high","seek":{"target":"velocity","velocity":880,"pressure":3950,"node":0.5}},
              {"load":{"path":"/f.grtload"},"seek":{"node":26,"velocity":810}}
            ]}
            """);
        var book = ExplorerStore.Open(store);
        AssertSeeks(book.Data, "range");
        ExplorerSeek? Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p).Seek;
        Assert.Equal((ExplorerSeek.ByPressure, ExplorerSeeks.MaxVelocity, ExplorerStore.MaxCeilingBar, 25.0),
            (Of("/a.grtload")!.Target, Of("/a.grtload")!.Velocity, Of("/a.grtload")!.Pressure, Of("/a.grtload")!.Node));
        Assert.Equal(("sideways", 0.0, 0.0, 0.0),
            (Of("/b.grtload")!.Target, Of("/b.grtload")!.Velocity, Of("/b.grtload")!.Pressure, Of("/b.grtload")!.Node));
        Assert.Equal((ExplorerSeek.ByVelocity, 0.0, 0.0, 0.0),
            (Of("/c.grtload")!.Target, Of("/c.grtload")!.Velocity, Of("/c.grtload")!.Pressure, Of("/c.grtload")!.Node));
        Assert.Null(Of("/d.grtload"));
        Assert.Equal((880.0, 3950.0, 0.0), (Of("/e.grtload")!.Velocity, Of("/e.grtload")!.Pressure, Of("/e.grtload")!.Node));
        Assert.Equal(0, book.Data.Loads.Single(l => l.Load.Path == "/e.grtload").Ceiling);
        Assert.Equal((810.0, 0.0), (Of("/f.grtload")!.Velocity, Of("/f.grtload")!.Node));
        Assert.Equal(6, book.Data.Loads.Count);
    }

    [Fact]
    public void The_goal_seek_opens_on_every_damaged_file_and_keeps_typed_inputs()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("explorer-seek-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("explorer-seek-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(ExplorerStore.Name), bytes);
            var vm = new ExplorerViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.ChooseTab(vm.Tabs[1]);
                vm.SetUnits(UnitSet.Imperial);
                Assert.False(vm.SeekTargetBad, name);
                Assert.NotEmpty(vm.SeekNodes);
                Assert.NotNull(vm.SeekNodePick);
                vm.SeekPressure();
                vm.SeekTargetText = "52000";
                Assert.True(vm.CommitTarget(), name);
                vm.SeekNodePick = vm.SeekNodes[0];
                var stored = ExplorerStore.LoadOf(store.Read(ExplorerStore.Kind).Data, LoadLinks.For(session)!)!.Seek!;
                Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).ToBase(52000), stored.Pressure, 6);
                Assert.Equal(ExplorerSeek.ByPressure, stored.Target);
                Assert.Equal(vm.SeekNodes[0].Number, stored.Node);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
