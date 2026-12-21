using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.GroupStats;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>group-stats.json, the Group statistics choices kept per load. Whatever is on disk, the
/// file opens, every record holds counts and charges the sheet takes, one record per load, the sheet opens and shows on
/// it, and a record then written reads back.</summary>
[Collection("Language")]
public class GroupStatsFuzzTests
{
    static byte[] GoodBytes(LoadLink? first = null)
    {
        var f = new GroupStatsFile { Schema = GroupStatsStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            var r = new LoadGroupStats
            {
                Load = i == 0 && first != null ? first : LoadLinks.Of($"/loads/load {i} ünïcode.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Shown = new GroupPick { Sheet = "Sheet 1", Group = "Group " + i },
                Shots = 5 + i,
                LadderSheet = "Ladder",
            };
            GroupStatsStore.SetTogether(r, "Sheet 1", "Group 1", true);
            GroupStatsStore.SetTogether(r, "Sheet 2", "Group 2", true);
            GroupStatsStore.SetCharge(r, "Ladder", "41.0", 0.00266);
            GroupStatsStore.SetCharge(r, "Ladder", "41.5", 0.00269);
            f.Loads.Add(r);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(GroupStatsFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l);
            Assert.NotNull(l.Load);
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotNull(l.Shown);
            Assert.NotNull(l.Shown.Sheet);
            Assert.NotNull(l.Shown.Group);
            Assert.NotNull(l.LadderSheet);
            Assert.True(l.Shots == 0 || l.Shots >= 2 && l.Shots <= Ogive.Core.GroupStats.MaxShots, $"{what}: shots {l.Shots}");
            Assert.True(l.Together.Count <= GroupStatsStore.MaxItems && l.Charges.Count <= GroupStatsStore.MaxItems, what);
            Assert.All(l.Together, p => Assert.True(p is { Sheet: not null, Group: not null }, what));
            Assert.Equal(l.Together.Count, l.Together.Select(p => (p.Sheet, p.Group)).Distinct().Count());
            foreach (var c in l.Charges)
            {
                Assert.True(c is { Sheet: not null, Group: not null }, what);
                Assert.True(GroupStatsStore.ChargeOk(c.ChargeKg), $"{what}: charge {c.ChargeKg}");
            }
            Assert.Equal(l.Charges.Count, l.Charges.Select(c => (c.Sheet, c.Group)).Distinct().Count());
            foreach (var s in new[] { l.Shown.Sheet, l.Shown.Group, l.LadderSheet })
                Assert.True(s.Length <= GroupStatsStore.MaxText, what);
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_records_the_sheet_takes_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"ladderSheet\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("groupstats-fuzz"));
            File.WriteAllBytes(store.PathOf(GroupStatsStore.Name), bytes);
            SideBook<GroupStatsFile> book;
            try { book = GroupStatsStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f =>
            {
                var r = GroupStatsStore.For(f, link);
                r.Shots = 12;
                GroupStatsStore.SetCharge(r, "L", "G", 0.0025);
                GroupStatsStore.SetTogether(r, "S", "G", true);
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(GroupStatsStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Loads.Single(l => l.Load.Path == link.Path);
            Assert.Equal(12, mine.Shots);
            Assert.Equal(0.0025, GroupStatsStore.ChargeOf(mine, "L", "G"));
            Assert.True(GroupStatsStore.IsTogether(mine, "S", "G"));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Values_out_of_range_or_of_the_wrong_kind_are_dropped_and_the_other_records_are_kept()
    {
        var store = new SideStore(TestHome.NewFolder("groupstats-fuzz-range"));
        File.WriteAllText(store.PathOf(GroupStatsStore.Name), $$"""
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"shots":1,"charges":[{"sheet":"L","group":"G","chargeKg":-1},{"sheet":"L","group":"H","chargeKg":1e300},{"sheet":"L","group":"I","chargeKg":0.0026}]},
              {"load":{"path":"/b.grtload"},"shots":"many","together":[null,{"sheet":"S","group":"G"},{"sheet":"S","group":"G"},7],"shown":5,"ladderSheet":null},
              {"load":{"path":"/c.grtload"},"shots":10,"ladderSheet":"{{new string('x', 900)}}"},
              {"load":"not a link","shots":7},
              null,
              {"load":{"path":""},"shots":9},
              {"load":{"path":"/c.grtload"},"shots":20,"charges":[{"sheet":"L","group":"G","chargeKg":0.002},{"sheet":"L","group":"G","chargeKg":0.003}]}
            ]}
            """);
        var book = GroupStatsStore.Open(store);
        AssertRecords(book.Data, "range");
        LoadGroupStats Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p);
        Assert.Equal(0, Of("/a.grtload").Shots);
        Assert.Equal(["I"], Of("/a.grtload").Charges.Select(c => c.Group));
        Assert.Equal(0, Of("/b.grtload").Shots);
        Assert.Single(Of("/b.grtload").Together);
        Assert.Equal("", Of("/b.grtload").LadderSheet);
        Assert.Equal(20, Of("/c.grtload").Shots);   // one record per path: the last
        Assert.Equal(0.003, GroupStatsStore.ChargeOf(Of("/c.grtload"), "L", "G"));
        Assert.Equal(3, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_and_shows_on_every_damaged_file_and_keeps_a_typed_count()
    {
        string path = Path.Combine(TestHome.NewFolder("groupstats-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var sheet = ShotGroups.NewSheet("Sheet 1", "Group 1", 100);
        var g = sheet.Groups[0];
        foreach (var (r, u) in new[] { (0.0, 0.0), (5.0, 1.0), (-2.0, 4.0), (1.0, -3.0) }) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
        ShotGroups.Add(session.Doc, sheet with { Groups = [g, g with { Name = "41.5" }] });
        var link = LoadLinks.For(session)!;
        foreach (var (name, bytes) in Corpus.Json(GoodBytes(link)).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("groupstats-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(GroupStatsStore.Name), bytes);
            var vm = new GroupStatsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                Loc.Use("en");
                vm.Open(UnitSet.Metric);
                Assert.Equal(2, vm.Groups.Count);
                Assert.NotNull(vm.Spread);
                vm.ShowTogetherCommand.Execute(null);
                vm.ShowLadderCommand.Execute(null);
                vm.SetUnits(UnitSet.Imperial);
                Assert.DoesNotContain(vm.Charges, b => b.Bad);
                vm.ShowOneCommand.Execute(null);
                vm.ShotsText = "8";
                Assert.True(vm.Commit(), name);
                Assert.False(vm.HasDraft, name);
                if (!vm.ReadOnly)
                    Assert.Equal(8, GroupStatsStore.LoadOf(store.Read(GroupStatsStore.Kind).Data, link)!.Shots);
                Assert.Contains(vm.Sizes, z => z.Shots == 8);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
