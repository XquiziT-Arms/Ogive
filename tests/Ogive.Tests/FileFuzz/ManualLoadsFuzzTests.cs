using System.Text.Json;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>manual-loads.json, the published loads the user types in from their own manuals. Whatever
/// is on disk, the file opens, every row kept holds numbers in range with an id of its own, one record per load, the Manual
/// check sheet opens and runs on it, and a row then written reads back. Every number here is a MADE-UP TEST NUMBER.</summary>
[Collection("Language")]
public class ManualLoadsFuzzTests
{
    /// <summary>MADE-UP TEST NUMBERS, not from any manual.</summary>
    static byte[] GoodBytes()
    {
        var f = new ManualLoadsFile { Schema = ManualLoads.Schema };
        for (int i = 0; i < 3; i++)
        {
            var l = new ManualLoadSet { Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) };
            for (int j = 0; j < 3; j++)
                l.Rows.Add(new PublishedLoad
                {
                    Id = $"row-{i}-{j}", Source = $"Made-up source {j}", Powder = j == 2 ? "Alpha Other" : "", PowderUser = j == 2,
                    ChargeKg = 0.0025 + 0.0001 * j, VelocityMs = 800 + 10 * j, PressureBar = j == 1 ? 0 : 3000 + 50 * j,
                    BarrelM = j == 0 ? 0 : 0.6, OalM = j == 2 ? 0.07 : 0,
                });
            f.Loads.Add(l);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(ManualLoadsFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.NotNull(l.Load.Path);
            Assert.True(l.Load.Path.Length > 0, what);
            Assert.NotEmpty(l.Rows);
            Assert.True(l.Rows.Count <= ManualLoads.MaxRows, what);
            foreach (var r in l.Rows)
            {
                Assert.True(r.Id.Length > 0 && r.Id.Length <= ManualLoads.MaxText, what);
                Assert.True(r.Source.Length <= ManualLoads.MaxText && r.Powder.Length <= ManualLoads.MaxText, what);
                Assert.True(ManualLoads.InRange(r), $"{what}: {r.ChargeKg} {r.VelocityMs} {r.PressureBar} {r.BarrelM} {r.OalM}");
            }
            Assert.Equal(l.Rows.Count, l.Rows.Select(r => r.Id).Distinct().Count());
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_rows_in_range_and_a_written_row_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"velocityMs\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("manual-fuzz"));
            File.WriteAllBytes(store.PathOf(ManualLoads.Name), bytes);
            SideBook<ManualLoadsFile> book;
            try { book = ManualLoads.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            if (book.ReadOnly) { count++; continue; }   // a newer file: kept as it is, never written over
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            var row = new PublishedLoad { Id = "after-1", Source = "Made-up", ChargeKg = 0.003, VelocityMs = 850.5, PressureBar = 3200 };
            Assert.True(book.Change(f => ManualLoads.Put(f, link, row), out var problem), $"{name}: {problem}");
            var back = store.Read(ManualLoads.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Loads.Single(l => l.Load.Path == link.Path).Rows.Single();
            Assert.Equal((0.003, 850.5, 3200.0), (mine.ChargeKg, mine.VelocityMs, mine.PressureBar));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Rows_out_of_range_or_of_the_wrong_kind_are_dropped_and_the_others_kept()
    {
        var store = new SideStore(TestHome.NewFolder("manual-fuzz-range"));
        // MADE-UP TEST NUMBERS
        File.WriteAllText(store.PathOf(ManualLoads.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"rows":[
                {"id":"a1","chargeKg":0.003,"velocityMs":800},
                {"id":"a2","chargeKg":-1,"velocityMs":800},
                {"id":"a3","chargeKg":0.003,"velocityMs":1e300},
                {"id":"a4","chargeKg":0.003,"velocityMs":800,"pressureBar":-5},
                {"id":"a5","chargeKg":"lots","velocityMs":800},
                {"id":"","chargeKg":0.003,"velocityMs":800},
                {"chargeKg":0.003,"velocityMs":800},
                null,
                {"id":"a6","chargeKg":0.003,"velocityMs":810,"barrelM":99}
              ]},
              {"load":{"path":"/b.grtload"},"rows":[{"id":"b1","chargeKg":0,"velocityMs":800}]},
              {"load":"not a link","rows":[{"id":"x","chargeKg":0.003,"velocityMs":800}]},
              {"load":{"path":"/c.grtload"},"rows":[{"id":"c1","chargeKg":0.003,"velocityMs":800}]},
              null,
              {"load":{"path":"/c.grtload"},"rows":[{"id":"c1","chargeKg":0.004,"velocityMs":900},{"id":"c1","chargeKg":0.0041,"velocityMs":901}]}
            ]}
            """);
        var book = ManualLoads.Open(store);
        AssertRecords(book.Data, "range");
        ManualLoadSet Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p);
        Assert.Equal(["a1"], Of("/a.grtload").Rows.Select(r => r.Id));
        Assert.DoesNotContain(book.Data.Loads, l => l.Load.Path == "/b.grtload");   // no row left: no record
        var c = Assert.Single(Of("/c.grtload").Rows);   // one record per path and one row per id: the last
        Assert.Equal((0.0041, 901.0), (c.ChargeKg, c.VelocityMs));
        Assert.Equal(2, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_and_runs_on_every_damaged_file_and_keeps_a_typed_row()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("manual-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        double kg = LoadEdit.GetBase(new LoadDocument(new XDocument(session.Doc.Snapshot())), Fields.Charge);
        // a damaged copy of a file that has this load's record in it
        var f0 = JsonSerializer.Deserialize<ManualLoadsFile>(good, SideStore.Json)!;
        f0.Loads[0].Load = link;
        foreach (var r in f0.Loads[0].Rows) { r.ChargeKg = kg * 0.98; r.BarrelM = 0; r.OalM = 0; }
        var mine = JsonSerializer.SerializeToUtf8Bytes(f0, SideStore.Json);
        foreach (var (name, bytes) in Corpus.Json(mine).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("manual-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(ManualLoads.Name), bytes);
            var vm = new ManualViewModel
            {
                Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { }, RunWork = work => Task.FromResult(work()),
            };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                vm.AllLoads = true;
                vm.AllLoads = false;
                if (vm.CanEdit)
                {
                    vm.ChargeText = Format.ChargeUnit(UnitSet.Imperial).FromBase(kg).ToString("0.00", Loc.Culture);
                    vm.VelocityText = "2700";   // MADE-UP TEST NUMBER
                    vm.SaveRow();
                    Assert.Equal("", vm.FormNote);
                    Assert.False(vm.HasDraft, name);
                    var kept = ManualLoads.LoadOf(store.Read(ManualLoads.Kind).Data, link)!;
                    Assert.Contains(kept.Rows, r => Math.Abs(r.VelocityMs - 2700 * Grt.Engine.Units.Foot) < 1e-9);
                    Assert.Contains(vm.Lines, l => l.Mine && l.Model != "—");
                }
                else Assert.True(vm.HasFileNote || vm.HasLoadNote, name);
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
