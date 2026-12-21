using System.Text.Json;
using Grt.Core;
using Ogive.Core.Store;
using Ogive.Features.Conditions;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged range-days.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (every number in GMP's range or not there), keeps the damaged file renamed
/// beside it, the sheet opens on it, and what it then writes reads back as a good file.</summary>
public class RangeDayFuzzTests
{
    static RangeDayFile Good()
    {
        var f = new RangeDayFile { Schema = RangeDays.Schema };
        for (int i = 0; i < 3; i++)
            f.Days.Add(new RangeDay
            {
                Id = "day" + i, Date = "2026-1" + i + "-05", Place = $"Range {i} ünïcode", AirTempC = -5.5 + 10 * i, PressurePa = 95000 + i,
                PressureKind = i == 1 ? RangeDay.SeaLevel : RangeDay.Station, HumidityPct = 40 + i, WindSpeedMs = 2.5, WindFromDeg = 90 * i,
                AmmoTemp = i == 2 ? RangeDay.Measured : RangeDay.SameAsAir, AmmoTempC = i == 2 ? 30 : null, Notes = "a\nb", Plan = i == 0 ? "plan-1" : "",
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(RangeDayFile f, string what)
    {
        Assert.NotNull(f.Days);
        Assert.Equal(f.Days.Count, f.Days.Select(d => d.Id).Distinct().Count());
        foreach (var d in f.Days)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Id), what);
            Assert.NotNull(d.Date); Assert.NotNull(d.Place); Assert.NotNull(d.Notes); Assert.NotNull(d.Plan);
            Assert.True(d.PressureKind is RangeDay.Station or RangeDay.SeaLevel, what);
            Assert.True(d.AmmoTemp is RangeDay.Measured or RangeDay.SameAsAir, what);
            Assert.True(d.AirTempC is null || RangeDays.AirOk(d.AirTempC.Value), what);
            Assert.True(d.AmmoTempC is null || RangeDays.PowderOk(d.AmmoTempC.Value), what);
            Assert.True(d.PressurePa is null || RangeDays.PressureOk(d.PressurePa.Value), what);
            Assert.True(d.HumidityPct is null || RangeDays.HumidityOk(d.HumidityPct.Value), what);
            Assert.True(d.WindSpeedMs is null || RangeDays.WindOk(d.WindSpeedMs.Value), what);
            Assert.True(d.WindFromDeg is null || RangeDays.DirectionOk(d.WindFromDeg.Value), what);
            if (d.Load != null) { Assert.False(string.IsNullOrEmpty(d.Load.Path), what); _ = LoadLinks.FingerprintOf(d.Load); }
            _ = RangeDays.PowderTempC(d);
        }
        _ = RangeDays.Ordered(f);
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("range-fuzz"));
            string file = store.PathOf(RangeDays.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<RangeDayFile> book;
            try { book = RangeDays.Open(store); }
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
            Assert.True(book.Change(f => f.Days.Add(new RangeDay { Id = "after", Place = "after" }), out var problem), $"{name}: {problem}");
            var back = store.Read(RangeDays.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Days, d => d.Place == "after");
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
            var store = new SideStore(TestHome.NewFolder("range-fuzz-bak"));
            string file = store.PathOf(RangeDays.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = RangeDays.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Days.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("range-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(RangeDays.Name), bytes);
            var problems = new List<string>();
            var vm = new ConditionsViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            Assert.Equal(vm.Data!.Days.Count, vm.Days.Count);
            vm.NewDay();
            Assert.True(vm.HasSelected, name);
            vm.Close();
        }
    }
}
