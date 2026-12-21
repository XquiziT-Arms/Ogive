using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>Downrange.json, the trajectory inputs kept per load. Whatever is on disk, the file
/// opens, every record holds numbers GMP's calculator takes (its own ranges, a known drag table, a BC Ogive keeps), the
/// Downrange sheet opens and flies on it, and a record then written reads back.</summary>
public class DownrangeFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new DownrangeFile { Schema = DownrangeStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            var r = DownrangeStore.FromState(DownrangeStore.Defaults(i == 1));
            r.Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i));
            r.WindSpeedMs = 3 + i;
            r.Drag = i == 2 ? DownrangeStore.G7 : "";
            r.Bc = i == 2 ? 0.315 : 0;
            r.Day = i == 0 ? "day-1" : "";
            f.Loads.Add(r);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(DownrangeFile f, string what)
    {
        Assert.NotNull(f.Loads);
        var d = DownrangeStore.Defaults(false);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.NotNull(l.Day);
            Assert.True(l.Drag is "" or DownrangeStore.G1 or DownrangeStore.G7, $"{what}: drag {l.Drag}");
            Assert.True(double.IsFinite(l.Bc) && l.Bc >= 0 && l.Bc <= DownrangeStore.MaxBc, $"{what}: bc {l.Bc}");
            var s = DownrangeStore.ToState(l, false);
            Assert.Equal(s, s.Checked(d));   // GMP's own ranges
            foreach (var v in new[] { l.SightHeightM, l.ZeroRangeM, l.RangeStartM, l.RangeStepM, l.RangeMaxM, l.TemperatureC, l.PressurePa,
                         l.AltitudeM, l.HumidityPct, l.WindSpeedMs, l.WindFromDeg })
                Assert.True(double.IsFinite(v), $"{what}: {v}");
            Assert.True(l.ZeroRangeM > 0 && l.RangeStepM > 0, what);
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_records_GMP_takes_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"zeroRangeM\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("downrange-fuzz"));
            File.WriteAllBytes(store.PathOf(DownrangeStore.Name), bytes);
            SideBook<DownrangeFile> book;
            try { book = DownrangeStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f =>
            {
                var r = DownrangeStore.For(f, link, () => DownrangeStore.FromState(DownrangeStore.Defaults(false)));
                r.ZeroRangeM = 250.5;
                r.Drag = DownrangeStore.G1;
                r.Bc = 0.5;
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(DownrangeStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Loads.Single(l => l.Load.Path == link.Path);
            Assert.Equal(250.5, mine.ZeroRangeM);
            Assert.Equal((DownrangeStore.G1, 0.5), (mine.Drag, mine.Bc));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Numbers_out_of_range_or_of_the_wrong_kind_take_the_default_and_the_other_records_are_kept()
    {
        var store = new SideStore(TestHome.NewFolder("downrange-fuzz-range"));
        File.WriteAllText(store.PathOf(DownrangeStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"zeroRangeM":1e300,"rangeStepM":-5,"bc":1e9,"drag":"g9"},
              {"load":{"path":"/b.grtload"},"zeroRangeM":"far","windSpeedMs":"x","bc":-1,"drag":7,"day":null},
              {"load":{"path":"/c.grtload"},"zeroRangeM":300,"bc":0.42,"drag":"g7","day":"d1"},
              {"load":"not a link","zeroRangeM":200},
              null,
              {"load":{"path":"/c.grtload"},"zeroRangeM":400,"bc":0.43,"drag":"g1"}
            ]}
            """);
        var book = DownrangeStore.Open(store);
        AssertRecords(book.Data, "range");
        var d = DownrangeStore.Defaults(false);
        LoadDownrange Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p);
        Assert.Equal(d.ZeroRangeM, Of("/a.grtload").ZeroRangeM);
        Assert.Equal(d.RangeStepM, Of("/a.grtload").RangeStepM);
        Assert.Equal((0.0, ""), (Of("/a.grtload").Bc, Of("/a.grtload").Drag));
        Assert.Equal(d.ZeroRangeM, Of("/b.grtload").ZeroRangeM);
        Assert.Equal("", Of("/b.grtload").Day);
        Assert.Equal((400.0, 0.43, DownrangeStore.G1), (Of("/c.grtload").ZeroRangeM, Of("/c.grtload").Bc, Of("/c.grtload").Drag));   // one record per path: the last
        Assert.Equal(3, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_and_flies_on_every_damaged_file_and_keeps_a_typed_zero()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("downrange-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        // a damaged copy of a file that has this load's record in it
        var f0 = JsonSerializer.Deserialize<DownrangeFile>(good, SideStore.Json)!;
        f0.Loads[0].Load = link;
        var mine = JsonSerializer.SerializeToUtf8Bytes(f0, SideStore.Json);
        foreach (var (name, bytes) in Corpus.Json(mine).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("downrange-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(DownrangeStore.Name), bytes);
            var vm = new DownrangeViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                Assert.DoesNotContain(vm.Boxes, b => b.Bad);
                vm.Zero.Text = "300";
                Assert.True(vm.Commit(), name);
                Assert.False(vm.HasDraft, name);
                var kept = DownrangeStore.ToState(DownrangeStore.LoadOf(store.Read(DownrangeStore.Kind).Data, link)!, false);
                Assert.Equal(300 * Grt.Engine.Units.Yard, kept.ZeroRangeM, 9);
                if (Downrange.Ranges(kept) == null)   // a table that ends before it starts: the sheet says so, as when typed
                    Assert.Equal(Loc.F("Downrange.BadRows", Format.Number(Downrange.MaxRows, 0)), vm.ResultNote);
                else
                {
                    Assert.True(vm.HasResult, $"{name}: {vm.ResultNote}");
                    Assert.Equal(300 * Grt.Engine.Units.Yard, vm.Result!.Shot.Conditions.ZeroRangeM, 9);
                }
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }

    /// <summary>The aerodynamic jump's switch and twist hand. Every damaged file still opens with records
    /// GMP takes, a broken record keeps the parts that read (the switch and the hand among them), a value of the wrong kind
    /// reads as off and right-hand, and the sheet opens and flies with the jump on.</summary>
    static byte[] JumpBytes()
    {
        var f = JsonSerializer.Deserialize<DownrangeFile>(GoodBytes(), SideStore.Json)!;
        f.Loads[0].AeroJump = true;
        f.Loads[1].AeroJump = true;
        f.Loads[1].LeftTwist = true;
        f.Loads[2].LeftTwist = true;
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    [Fact]
    public void Every_damaged_file_with_the_aerodynamic_jump_opens_and_a_written_switch_reads_back()
    {
        var good = JumpBytes();
        Assert.Contains("\"aeroJump\":true", System.Text.Encoding.UTF8.GetString(good).Replace(" ", ""));
        Assert.Contains("\"leftTwist\":true", System.Text.Encoding.UTF8.GetString(good).Replace(" ", ""));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("downrange-fuzz-jump"));
            File.WriteAllBytes(store.PathOf(DownrangeStore.Name), bytes);
            SideBook<DownrangeFile> book;
            try { book = DownrangeStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            foreach (var l in book.Data.Loads)
            {
                var st = DownrangeStore.ToState(l, false);
                Assert.Equal((l.AeroJump, !l.LeftTwist), (st.AeroJump, st.TwistRightHand));
            }
            var link = LoadLinks.Of("/loads/jump.grtload", new LoadIdentity("C", "B", "P", "jump"));
            Assert.True(book.Change(f =>
            {
                var r = DownrangeStore.For(f, link, () => DownrangeStore.FromState(DownrangeStore.Defaults(false)));
                r.AeroJump = true;
                r.LeftTwist = true;
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(DownrangeStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = back.Data.Loads.Single(l => l.Load.Path == link.Path);
            Assert.Equal((true, true), (mine.AeroJump, mine.LeftTwist));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void A_switch_of_the_wrong_kind_reads_as_off_and_a_broken_record_keeps_its_switch()
    {
        var store = new SideStore(TestHome.NewFolder("downrange-fuzz-jump-kind"));
        File.WriteAllText(store.PathOf(DownrangeStore.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"aeroJump":"yes","leftTwist":1},
              {"load":{"path":"/b.grtload"},"aeroJump":true,"leftTwist":true,"zeroRangeM":"far"},
              {"load":{"path":"/c.grtload"},"aeroJump":null,"leftTwist":true},
              {"load":{"path":"/d.grtload"},"zeroRangeM":300}
            ]}
            """);
        var book = DownrangeStore.Open(store);
        AssertRecords(book.Data, "jump kind");
        LoadDownrange Of(string p) => book.Data.Loads.Single(l => l.Load.Path == p);
        Assert.Equal((false, false), (Of("/a.grtload").AeroJump, Of("/a.grtload").LeftTwist));
        Assert.Equal((true, true), (Of("/b.grtload").AeroJump, Of("/b.grtload").LeftTwist));
        Assert.Equal(DownrangeStore.Defaults(false).ZeroRangeM, Of("/b.grtload").ZeroRangeM);
        Assert.Equal((false, true), (Of("/c.grtload").AeroJump, Of("/c.grtload").LeftTwist));
        Assert.Equal((false, false), (Of("/d.grtload").AeroJump, Of("/d.grtload").LeftTwist));   // written in earlier versions
        Assert.Equal(4, book.Data.Loads.Count);
    }

    [Fact]
    public void The_sheet_opens_and_flies_with_the_aerodynamic_jump_on_every_damaged_file()
    {
        string path = Path.Combine(TestHome.NewFolder("downrange-fuzz-jump-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        var f0 = JsonSerializer.Deserialize<DownrangeFile>(JumpBytes(), SideStore.Json)!;
        f0.Loads[1].Load = link;   // the jump on, left-hand twist
        var mine = JsonSerializer.SerializeToUtf8Bytes(f0, SideStore.Json);
        foreach (var (name, bytes) in Corpus.Json(mine).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("downrange-fuzz-jump-sheet"));
            File.WriteAllBytes(store.PathOf(DownrangeStore.Name), bytes);
            var vm = new DownrangeViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.AeroJump = true;
                vm.RightHand = !vm.RightHand;
                var kept = DownrangeStore.LoadOf(store.Read(DownrangeStore.Kind).Data, link)!;
                Assert.True(kept.AeroJump, name);
                Assert.Equal(!vm.RightHand, kept.LeftTwist);
                if (Downrange.Ranges(DownrangeStore.ToState(kept, false)) != null)
                {
                    Assert.True(vm.HasResult, $"{name}: {vm.ResultNote}");
                    Assert.True(vm.HasJump, name);
                    Assert.All(vm.Lines, l => Assert.Equal(12, l.Cells.Length));
                    Assert.Equal(12, vm.Headers.Count);
                }
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
        }
    }
}
