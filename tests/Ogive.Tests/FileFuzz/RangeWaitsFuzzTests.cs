using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeHands;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>range-waits.json, the wait and barrel temperature beside each shot, per load. Whatever
/// is on disk, the file opens with strings of their own key, shots numbered 1, 2, … and every wait, temperature and speed
/// in range, the bench opens and logs on it, and a shot then logged reads back.</summary>
[Collection("Language")]
public class RangeWaitsFuzzTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    static byte[] GoodBytes(LoadLink? first = null)
    {
        var f = new RangeWaitsFile { Schema = RangeWaitsStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            var link = i == 0 && first != null ? first : LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i));
            for (int s = 0; s < 2; s++)
                for (int n = 0; n < 3; n++)
                    RangeWaitsStore.Log(f, link, "b" + (s + 1), "String " + (s + 1), T0.AddSeconds(60 * (s * 3 + n)), n == 1 ? 31.5 : null, 850 + n);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(RangeWaitsFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.NotEqual("", l.Load.Path);
            Assert.Equal(l.Strings.Count, l.Strings.Select(s => s.Key).Distinct().Count());
            foreach (var s in l.Strings)
            {
                Assert.True(s.Key.Length is > 0 and <= RangeWaitsStore.MaxKey, what);
                Assert.DoesNotContain('\n', s.Title);
                Assert.Equal(Enumerable.Range(1, s.Shots.Count), s.Shots.Select(x => x.N));
                foreach (var x in s.Shots)
                {
                    Assert.True(x.WaitS is null or (>= 0 and <= RangeWaitsStore.MaxWaitS), $"{what}: wait {x.WaitS}");
                    Assert.True(x.BarrelC is null || RangeWaitsStore.BarrelOk(x.BarrelC.Value), $"{what}: barrel {x.BarrelC}");
                    Assert.True(x.VelocityMs is null || RangeWaitsStore.VelocityOk(x.VelocityMs.Value), $"{what}: speed {x.VelocityMs}");
                }
            }
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_waits_in_range_and_a_logged_shot_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"barrelC\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("waits-fuzz"));
            File.WriteAllBytes(store.PathOf(RangeWaitsStore.Name), bytes);
            SideBook<RangeWaitsFile> book;
            try { book = RangeWaitsStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            WaitShot? shot = null;
            Assert.True(book.Change(f => shot = RangeWaitsStore.Log(f, link, "b1", "String 1", T0, 42, 851.5), out var problem), $"{name}: {problem}");
            Assert.NotNull(shot);
            var back = store.Read(RangeWaitsStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = RangeWaitsStore.LoadOf(back.Data, link)!.Strings.Single().Shots.Single();
            Assert.Equal((42.0, 851.5), (mine.BarrelC, mine.VelocityMs));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Values_out_of_range_or_of_the_wrong_kind_are_dropped_and_the_rest_kept()
    {
        var store = new SideStore(TestHome.NewFolder("waits-fuzz-range"));
        File.WriteAllText(store.PathOf(RangeWaitsStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"strings":[
                {"key":"b1","title":"one\ntwo","shots":[
                  {"n":7,"at":"2026-12-06T10:00:00+00:00","waitS":-1,"barrelC":999,"velocityMs":1e9},
                  {"n":"x","at":"not a time","waitS":"long","barrelC":30.5,"velocityMs":850},
                  null,
                  {"n":3,"at":"1066-10-14T09:00:00+00:00","waitS":100000,"barrelC":-80,"velocityMs":-2}]},
                {"key":"b1","shots":[]},
                {"shots":"none"},
                null]},
              {"load":"broken","strings":[]},
              {"load":{"path":"/a.grtload"},"strings":[{"key":"k","shots":[{"waitS":12}]}]}
            ]}
            """);
        var book = RangeWaitsStore.Open(store);
        AssertRecords(book.Data, "range");
        var l = book.Data.Loads.Single();   // one record per path: the last
        Assert.Equal(12.0, l.Strings.Single().Shots.Single().WaitS);

        File.WriteAllText(store.PathOf(RangeWaitsStore.Name), """
            {"schema":1,"loads":[{"load":{"path":"/a.grtload"},"strings":[
                {"key":"b1","title":"one\ntwo","shots":[
                  {"n":7,"at":"2026-12-06T10:00:00+00:00","waitS":-1,"barrelC":999,"velocityMs":1e9},
                  {"n":"x","at":"not a time","waitS":"long","barrelC":30.5,"velocityMs":850},
                  {"n":3,"at":"1066-10-14T09:00:00+00:00","waitS":100000,"barrelC":-80,"velocityMs":-2}]},
                {"key":"b1","shots":[]}]}]}
            """);
        book = RangeWaitsStore.Open(store);
        AssertRecords(book.Data, "range 2");
        var strings = book.Data.Loads.Single().Strings;
        Assert.Equal("one two", strings[0].Title);
        Assert.NotEqual(strings[0].Key, strings[1].Key);
        var shots = strings[0].Shots;
        Assert.Equal(3, shots.Count);
        Assert.Equal((null, null, null), (shots[0].WaitS, shots[0].BarrelC, shots[0].VelocityMs));
        Assert.Equal((30.5, 850.0), (shots[1].BarrelC, shots[1].VelocityMs));
        Assert.Null(shots[2].At);
    }

    [Fact]
    public void The_bench_opens_and_logs_on_every_damaged_file()
    {
        string path = Path.Combine(TestHome.NewFolder("waits-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        foreach (var (name, bytes) in Corpus.Json(GoodBytes(link)).Take(30))
        {
            Loc.Use("en");
            var store = new SideStore(TestHome.NewFolder("waits-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(RangeWaitsStore.Name), bytes);
            var vm = new RangeHandsViewModel
            {
                Store = () => store, MakeVoice = () => new FakeVoice(), CurrentLoad = () => session, Now = () => T0.AddHours(1),
                SayProblem = (_, _) => { }, Say = _ => { },
            };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                vm.PrevString();
                vm.NextString();
                vm.SayStatsNow();
                int before = vm.Shots.Count;
                vm.VelocityText = "2800";
                vm.LogShot();
                if (!vm.ReadOnly && before < RangeWaitsStore.MaxShots) Assert.Equal(before + 1, vm.Shots.Count);
                vm.TakeBack();
                vm.Tick();
            }
            catch (Exception e) { Assert.Fail($"{name}: the bench threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
