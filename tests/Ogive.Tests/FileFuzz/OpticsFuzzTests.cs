using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Ogive.Features.Optics;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>Optics.json, the scopes with their tall-target tests and zeros. Whatever is on disk, the
/// file opens, every number in it is one the sheet takes (a sight height, a click, a factor of 0.5 to 2, distances, turrets
/// and air in range, ids unique), the Optics &amp; zero sheet and the Downrange sheet open on it, and a scope then written
/// reads back.</summary>
public class OpticsFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new OpticsFile { Schema = OpticsStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            string id = "scope-" + i;
            f.Scopes.Add(new ScopeRecord
            {
                Id = id, Name = "Scope " + i, Rifle = i == 2 ? "" : "Rifle " + i, SightHeightM = 0.04 + i * 0.005,
                ClickValue = i == 1 ? 0.1 : 0.25, ClickUnit = i == 1 ? OpticsMath.Mil : OpticsMath.Moa, Factor = i == 0 ? 0.98 : null, Notes = "n",
            });
            f.Tests.Add(new TallTargetTest { Id = "t" + i, Scope = id, Date = "2026-11-0" + (i + 1), DistanceM = 91.44, Clicks = 100, MeasuredM = 0.63 });
            f.Zeros.Add(new ZeroRecord
            {
                Id = "z" + i, Scope = id, Date = "2026-11-1" + i, RangeM = 100, AmmoLot = "L" + i, ElevationClicks = 10 + i, WindageClicks = -i,
                AirTempC = 8, PressurePa = 92000, HumidityPct = 40,
                Load = i == 1 ? LoadLinks.Of("/loads/load.grtload", new LoadIdentity("6.5 Test", "B", "P", "load")) : null,
            });
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(OpticsFile f, string what)
    {
        Assert.NotNull(f.Scopes);
        Assert.NotNull(f.Tests);
        Assert.NotNull(f.Zeros);
        foreach (var s in f.Scopes)
        {
            Assert.NotNull(s);
            Assert.False(string.IsNullOrWhiteSpace(s.Id), what);
            Assert.NotNull(s.Name); Assert.NotNull(s.Rifle); Assert.NotNull(s.Notes);
            Assert.True(s.ClickUnit is OpticsMath.Moa or OpticsMath.Mil, $"{what}: unit {s.ClickUnit}");
            Assert.True(s.SightHeightM is null || OpticsStore.SightOk(s.SightHeightM.Value), $"{what}: sight {s.SightHeightM}");
            Assert.True(s.ClickValue is null || OpticsStore.ClickOk(s.ClickValue.Value), $"{what}: click {s.ClickValue}");
            Assert.True(s.Factor is null || OpticsStore.FactorOk(s.Factor.Value), $"{what}: factor {s.Factor}");
        }
        foreach (var t in f.Tests)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Id), what);
            Assert.NotNull(t.Scope); Assert.NotNull(t.Date); Assert.NotNull(t.Notes);
            Assert.True(t.DistanceM is null || OpticsStore.DistanceOk(t.DistanceM.Value), what);
            Assert.True(t.Clicks is null || OpticsStore.DialledOk(t.Clicks.Value), what);
            Assert.True(t.MeasuredM is null || OpticsStore.MeasuredOk(t.MeasuredM.Value), what);
        }
        foreach (var z in f.Zeros)
        {
            Assert.False(string.IsNullOrWhiteSpace(z.Id), what);
            Assert.NotNull(z.Scope); Assert.NotNull(z.Date); Assert.NotNull(z.AmmoLot); Assert.NotNull(z.Notes);
            Assert.True(z.RangeM is null || OpticsStore.DistanceOk(z.RangeM.Value), what);
            foreach (var c in new[] { z.ElevationClicks, z.WindageClicks }) Assert.True(c is null || OpticsStore.TurretOk(c.Value), what);
            Assert.True(z.AirTempC is null || RangeDays.AirOk(z.AirTempC.Value), what);
            Assert.True(z.PressurePa is null || RangeDays.PressureOk(z.PressurePa.Value), what);
            Assert.True(z.HumidityPct is null || RangeDays.HumidityOk(z.HumidityPct.Value), what);
            Assert.True(z.Load is null || z.Load.Path.Length > 0, what);
        }
        Assert.Equal(f.Scopes.Count, f.Scopes.Select(s => s.Id).Distinct().Count());
        Assert.Equal(f.Tests.Count, f.Tests.Select(t => t.Id).Distinct().Count());
        Assert.Equal(f.Zeros.Count, f.Zeros.Select(z => z.Id).Distinct().Count());
        // what the sheet works out from it is a number or nothing
        foreach (var s in f.Scopes)
        {
            var zeros = OpticsStore.ZerosOf(f, s.Id);
            foreach (var shift in OpticsMath.Shifts(s, zeros))
                foreach (var v in new[] { shift.ElevationClicks, shift.WindageClicks, shift.ElevationAngle, shift.WindageAngle, shift.ElevationMoveM, shift.WindageMoveM })
                    Assert.True(v is null || double.IsFinite(v.Value), what);
            foreach (var t in OpticsStore.TestsOf(f, s.Id))
                if (t is { Clicks: { } n, DistanceM: { } d, MeasuredM: { } m } && s.ClickValue is { } c)
                    Assert.True(OpticsMath.Factor(n, c, s.ClickUnit, d, m) is not { } x || double.IsFinite(x), what);
        }
    }

    [Fact]
    public void Every_damaged_file_opens_with_numbers_the_sheet_takes_and_a_written_scope_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"clickValue\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("optics-fuzz"));
            File.WriteAllBytes(store.PathOf(OpticsStore.Name), bytes);
            SideBook<OpticsFile> book;
            try { book = OpticsStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            if (book.ReadOnly) { count++; continue; }   // a newer schema: kept as it is, never written
            Assert.True(book.Change(f =>
            {
                f.Scopes.Add(new ScopeRecord { Id = "after", Name = "After", ClickValue = 0.1, ClickUnit = OpticsMath.Mil, Factor = 1.02, SightHeightM = 0.045 });
                f.Zeros.Add(new ZeroRecord { Id = "after-zero", Scope = "after", RangeM = 100, ElevationClicks = 3 });
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(OpticsStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Scopes.Single(s => s.Id == "after");
            Assert.Equal((0.1, OpticsMath.Mil, 1.02, 0.045), (mine.ClickValue!.Value, mine.ClickUnit, mine.Factor!.Value, mine.SightHeightM!.Value));
            Assert.Single(back.Data.Zeros, z => z.Id == "after-zero");
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Numbers_out_of_range_or_of_the_wrong_kind_are_dropped_and_the_rest_of_the_record_is_kept()
    {
        var store = new SideStore(TestHome.NewFolder("optics-fuzz-range"));
        File.WriteAllText(store.PathOf(OpticsStore.Name), """
            {"schema":1,"scopes":[
              {"id":"a","name":"A","sightHeightM":1e300,"clickValue":-0.25,"clickUnit":"furlong","factor":7},
              {"id":"b","name":"B","sightHeightM":"high","clickValue":0.1,"clickUnit":"mil","factor":0.97,"rifle":null},
              {"id":"a","name":"Same id","clickValue":0.25},
              null,
              "not a scope"
            ],
            "tests":[{"id":"t","scope":"a","distanceM":-1,"clicks":1e9,"measuredM":"far"},{"scope":"b","distanceM":100,"clicks":100,"measuredM":0.6}],
            "zeros":[{"id":"z","scope":"b","rangeM":100,"elevationClicks":1e7,"windageClicks":-4,"humidityPct":400,"load":{"path":""}},{"id":"z","scope":"b","load":"x"}]
            }
            """);
        var book = OpticsStore.Open(store);
        AssertRecords(book.Data, "range");
        Assert.Equal(3, book.Data.Scopes.Count);
        var a = book.Data.Scopes[0];
        Assert.Equal(("a", "A", OpticsMath.Moa), (a.Id, a.Name, a.ClickUnit));
        Assert.Null(a.SightHeightM);
        Assert.Null(a.ClickValue);
        Assert.Null(a.Factor);
        var b = book.Data.Scopes[1];
        Assert.Equal(("B", "", 0.1, OpticsMath.Mil, 0.97), (b.Name, b.Rifle, b.ClickValue!.Value, b.ClickUnit, b.Factor!.Value));
        Assert.Null(b.SightHeightM);
        Assert.NotEqual("a", book.Data.Scopes[2].Id);   // a second "a" gets an id of its own
        Assert.Equal("Same id", book.Data.Scopes[2].Name);
        Assert.Equal(2, book.Data.Tests.Count);
        Assert.Equal((null, null, null), (book.Data.Tests[0].DistanceM, book.Data.Tests[0].Clicks, book.Data.Tests[0].MeasuredM));
        Assert.Equal(100, book.Data.Tests[1].DistanceM);
        var z = book.Data.Zeros[0];
        Assert.Equal((100.0, null, -4.0, null), (z.RangeM!.Value, z.ElevationClicks, z.WindageClicks!.Value, z.HumidityPct));
        Assert.Null(z.Load);
        Assert.Equal(2, book.Data.Zeros.Count);
    }

    [Fact]
    public void The_optics_and_downrange_sheets_open_on_every_damaged_file_and_keep_a_typed_scope()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("optics-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("optics-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(OpticsStore.Name), bytes);
            var vm = new OpticsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                foreach (var row in vm.Scopes.ToList())
                {
                    vm.SelectCommand.Execute(row);
                    Assert.False(vm.SightBad || vm.ClickBad, name);
                    _ = (vm.Tests, vm.Zeros, vm.Shifts, vm.FactorText);
                }
                if (vm.CanEdit)
                {
                    vm.NewScope();
                    vm.ClickText = "0.25";
                    vm.SightText = "1.5";
                    Assert.True(vm.Commit(), name);
                    Assert.False(vm.HasDraft, name);
                    var kept = OpticsStore.Find(store.Read(OpticsStore.Kind).Data, vm.SelectedId)!;
                    Assert.Equal(1.5 * 0.0254, kept.SightHeightM!.Value, 9);
                    Assert.Equal(0.25, kept.ClickValue);
                }
            }
            catch (Exception e) { Assert.Fail($"{name}: the optics sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
            // the dope card reads the same file and never writes it
            byte[] before = File.ReadAllBytes(store.PathOf(OpticsStore.Name));
            var dr = new DownrangeViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { }, RunWork = work => Task.FromResult(work()) };
            try
            {
                dr.Open(UnitSet.Metric);
                foreach (var c in dr.ScopeChoices.ToList()) dr.ChooseScope(c);
                Assert.True(dr.ClickLines.Count == 0 || dr.ClickLines.Count == dr.Lines.Count, name);
            }
            catch (Exception e) { Assert.Fail($"{name}: the downrange sheet threw {e.GetType().Name}: {e.Message}"); return; }
            dr.Close();
            Assert.Equal(before, File.ReadAllBytes(store.PathOf(OpticsStore.Name)));
        }
    }
}
