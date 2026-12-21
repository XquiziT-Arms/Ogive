using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Handguns;
using Xunit;
using H = Ogive.Core.Store.Handguns;

namespace Ogive.Tests.FileFuzz;

/// <summary>Handguns.json, the user's handguns and each handgun load's measured speed, threshold,
/// coldest temperature and crimps. Whatever is on disk, the file opens, every record holds numbers in range (a gap only on a
/// revolver), every gun and entry has an id of its own, the Handguns sheet opens on it, and a record then written reads back.</summary>
[Collection("Language")]
public class HandgunsFuzzTests
{
    static byte[] GoodBytes(LoadLink? first = null)
    {
        var f = new HandgunFile { Schema = H.Schema };
        for (int i = 0; i < 3; i++)
        {
            f.Guns.Add(new Handgun
            {
                Id = "g" + i, Name = "Gun " + i, Kind = i == 1 ? H.Revolver : H.Pistol, BarrelM = 0.1 + i * 0.02,
                GapM = i == 1 ? 0.00015 : null, Notes = "notes " + i,
                Checks = [new GunCheck { Id = "c" + i, Date = "2026-12-0" + (i + 1), Kind = i == 2 ? H.Feed : H.Plunk, Result = i == 0 ? H.Passed : "", Load = "load " + i, Note = "n" }],
            });
            f.Loads.Add(new LoadHandgun
            {
                Load = i == 0 && first != null ? first : LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity(".45 Test", "B", "P", "load " + i)),
                VelocityMs = 250 + i * 10, MeasuredAtC = i == 2 ? 5 : null, Threshold = 165, ColdC = -10,
                Crimps = [new CrimpEntry { Id = "k" + i, Date = "2026-11-2" + i, Type = i == 1 ? H.Roll : H.Taper, DiameterM = i == 2 ? null : 0.0119, Note = "m" }],
            });
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(HandgunFile f, string what)
    {
        Assert.NotNull(f.Guns);
        Assert.NotNull(f.Loads);
        var ids = new List<string>();
        foreach (var g in f.Guns)
        {
            Assert.NotNull(g.Name);
            Assert.NotNull(g.Notes);
            Assert.Contains(g.Kind, H.Kinds);
            Assert.True(g.BarrelM is null || H.BarrelOk(g.BarrelM.Value), $"{what}: barrel {g.BarrelM}");
            Assert.True(g.GapM is null || g.Kind == H.Revolver && H.GapOk(g.GapM.Value), $"{what}: gap {g.GapM}");
            ids.Add(g.Id);
            foreach (var c in g.Checks)
            {
                Assert.Contains(c.Kind, H.CheckKinds);
                Assert.Contains(c.Result, H.Results);
                Assert.NotNull(c.Date); Assert.NotNull(c.Load); Assert.NotNull(c.Note);
                ids.Add(c.Id);
            }
        }
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load?.Path);
            Assert.NotEqual("", l.Load.Path);
            Assert.True(l.VelocityMs is null || PowerFactor.VelocityOk(l.VelocityMs.Value), $"{what}: v {l.VelocityMs}");
            Assert.True(l.Threshold is null || PowerFactor.ThresholdOk(l.Threshold.Value), $"{what}: t {l.Threshold}");
            Assert.True(l.ColdC is null || RangeDays.PowderOk(l.ColdC.Value), $"{what}: cold {l.ColdC}");
            Assert.True(l.MeasuredAtC is null || RangeDays.PowderOk(l.MeasuredAtC.Value), $"{what}: at {l.MeasuredAtC}");
            foreach (var c in l.Crimps)
            {
                Assert.Contains(c.Type, H.CrimpTypes);
                Assert.True(c.DiameterM is null || H.DiameterOk(c.DiameterM.Value), $"{what}: d {c.DiameterM}");
                ids.Add(c.Id);
            }
        }
        Assert.All(ids, id => Assert.False(string.IsNullOrWhiteSpace(id), what));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_records_in_range_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"gapM\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("handguns-fuzz"));
            File.WriteAllBytes(store.PathOf(H.Name), bytes);
            SideBook<HandgunFile> book;
            try { book = H.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            string gun = H.NewId();
            Assert.True(book.Change(f =>
            {
                var r = H.For(f, link);
                r.VelocityMs = 260.5;
                r.Threshold = 125;
                r.Crimps.Add(new CrimpEntry { Id = H.NewId(), Date = "2026-12-06", Type = H.Profile, DiameterM = 0.0095 });
                f.Guns.Add(new Handgun { Id = gun, Name = "After", Kind = H.Revolver, GapM = 0.0001 });
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(H.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Loads.Single(l => l.Load.Path == link.Path);
            Assert.Equal((260.5, 125.0), (mine.VelocityMs!.Value, mine.Threshold!.Value));
            Assert.Contains(mine.Crimps, c => c.Type == H.Profile && c.DiameterM == 0.0095);
            Assert.Equal(0.0001, H.Find(back.Data, gun)!.GapM);
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Numbers_out_of_range_or_of_the_wrong_kind_are_dropped_and_the_other_records_are_kept()
    {
        var store = new SideStore(TestHome.NewFolder("handguns-fuzz-range"));
        File.WriteAllText(store.PathOf(H.Name), """
            {"schema":1,"guns":[
              {"id":"a","name":"A","kind":"pistol","barrelM":1e300,"gapM":0.0002,"checks":[{"id":"x","kind":"sniff","result":"maybe"},null]},
              {"id":"a","name":"B","kind":"revolver","barrelM":"long","gapM":-1,"notes":null},
              {"id":"c","name":"C","kind":"rifle","barrelM":0.127,"checks":"none"},
              null, 7
            ],"loads":[
              {"load":{"path":"/a.grtload"},"velocityMs":1e9,"threshold":-5,"coldC":-400,"measuredAtC":"warm","crimps":[{"type":"star","diameterM":3}]},
              {"load":{"path":"/b.grtload"},"velocityMs":"fast","threshold":165,"crimps":[{"id":"k","type":"roll","diameterM":0.0119},{"id":"k","type":"taper"}]},
              {"load":"not a link","velocityMs":300},
              {"load":{"path":"/b.grtload"},"velocityMs":280,"threshold":170}
            ]}
            """);
        var book = H.Open(store);
        AssertRecords(book.Data, "range");
        var g = book.Data.Guns;
        Assert.Equal(new[] { "A", "B", "C" }, g.Select(x => x.Name));
        Assert.Equal((null, null), (g[0].BarrelM, g[0].GapM));   // a pistol has no gap; no barrel a metre long
        Assert.Equal((H.Plunk, ""), (g[0].Checks.Single().Kind, g[0].Checks.Single().Result));
        Assert.NotEqual("a", g[1].Id);   // two guns never share an id
        Assert.Equal((H.Revolver, (double?)null, ""), (g[1].Kind, g[1].GapM, g[1].Notes));
        Assert.Equal((H.Pistol, 0.127), (g[2].Kind, g[2].BarrelM!.Value));
        LoadHandgun Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p);
        var a = Of("/a.grtload");
        Assert.Equal(((double?)null, (double?)null, (double?)null, (double?)null), (a.VelocityMs, a.Threshold, a.ColdC, a.MeasuredAtC));
        Assert.Equal((H.Taper, (double?)null), (a.Crimps.Single().Type, a.Crimps.Single().DiameterM));
        Assert.Equal((280.0, 170.0), (Of("/b.grtload").VelocityMs!.Value, Of("/b.grtload").Threshold!.Value));   // one record per path: the last
        Assert.Equal(2, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_keeps_a_typed_velocity()
    {
        Loc.Use("en");
        string path = Path.Combine(TestHome.NewFolder("handguns-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        var mine = GoodBytes(link);   // a damaged copy of a file that has this load's record in it
        foreach (var (name, bytes) in Corpus.Json(mine).Take(30).Concat(Corpus.Bytes(mine).Take(10)))
        {
            var store = new SideStore(TestHome.NewFolder("handguns-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(H.Name), bytes);
            var vm = new HandgunsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { }, Say = _ => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                Assert.DoesNotContain(vm.LoadBoxes.Concat(vm.GunBoxes), b => b.Bad);
                foreach (var row in vm.Guns.ToList()) vm.SelectCommand.Execute(row);
                vm.Velocity.Text = "900";
                Assert.True(vm.Commit(), name);
                Assert.False(vm.HasDraft, name);
                var kept = H.LoadOf(store.Read(H.Kind).Data, link)!;
                Assert.Equal(900 * Grt.Engine.Units.Foot, kept.VelocityMs!.Value, 9);
                Assert.NotNull(vm.Pf);
                Assert.Equal(H.Newest(kept.Crimps, c => c.Date).Count, vm.Crimps.Count);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
