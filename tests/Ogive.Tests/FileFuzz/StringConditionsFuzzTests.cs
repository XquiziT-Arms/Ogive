using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Weather;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged string-conditions.json never stops Ogive and is never written over. Whatever
/// is on disk, the store reads something usable (dates and times that read or none, numbers in GMP's range or not there,
/// one record per string), keeps the damaged file beside it, the sheet opens on it, and what it then writes reads back.</summary>
public class StringConditionsFuzzTests
{
    static StringConditionsFile Good()
    {
        var f = new StringConditionsFile { Schema = StringConditions.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadStringConditions
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Strings = Enumerable.Range(0, 3).Select(k => new StringCondition
                {
                    Id = $"s{i}{k}", Sheet = $"Ladder ünï {i}", TitleIndex = k, Charge = k + 1, MassKg = 0.0025 + k * 1e-5,
                    Date = "2026-12-0" + (k + 1), From = "14:0" + k, To = k == 1 ? "" : "14:3" + k, AirTempC = 5 + k, PressurePa = 90000 + k,
                    PressureKind = k == 2 ? RangeDay.SeaLevel : RangeDay.Station, HumidityPct = 50, WindSpeedMs = 3, WindFromDeg = 45 * k, AmmoTempC = k == 0 ? 22 : null,
                }).ToList(),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(StringConditionsFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            _ = LoadLinks.FingerprintOf(l.Load);
            Assert.NotEmpty(l.Strings);
            Assert.True(l.Strings.Count <= StringDays.MaxStrings, what);
            Assert.Equal(l.Strings.Count, l.Strings.Select(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Distinct().Count());
            foreach (var s in l.Strings)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Id), what);
                Assert.NotNull(s.Sheet);
                Assert.False(StringConditions.Empty(s), what);
                Assert.True(s.Date.Length == 0 || EntryDates.Parse(s.Date) != null, what);
                Assert.True(s.From.Length == 0 || StringConditions.ClockOf(s.From) != null, what);
                Assert.True(s.To.Length == 0 || StringConditions.ClockOf(s.To) != null, what);
                Assert.True(s.PressureKind is RangeDay.Station or RangeDay.SeaLevel, what);
                Assert.True(s.AirTempC is null || RangeDays.AirOk(s.AirTempC.Value), what);
                Assert.True(s.AmmoTempC is null || RangeDays.PowderOk(s.AmmoTempC.Value), what);
                Assert.True(s.PressurePa is null || RangeDays.PressureOk(s.PressurePa.Value), what);
                Assert.True(s.HumidityPct is null || RangeDays.HumidityOk(s.HumidityPct.Value), what);
                Assert.True(s.WindSpeedMs is null || RangeDays.WindOk(s.WindSpeedMs.Value), what);
                Assert.True(s.WindFromDeg is null || RangeDays.DirectionOk(s.WindFromDeg.Value), what);
                var r = RangeConditions.Resolve(s, null, null);
                _ = RangeConditions.DensityAltitudeM(r);
                _ = RangeConditions.AsDay(r, "x", s.Date);
            }
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("6.5 Test", "B", "P", "after"));
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("conds-fuzz"));
            File.WriteAllBytes(store.PathOf(StringConditions.Name), bytes);
            SideBook<StringConditionsFile> book;
            try { book = StringConditions.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None) { fine++; Assert.Empty(kept); Assert.Null(book.Notice); }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
                Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice, StringComparison.Ordinal);
            }
            Assert.True(book.Change(f => StringConditions.Set(f, link, "after", 0, 1, 0.002, c => c.AmmoTempC = 21), out var problem), $"{name}: {problem}");
            var back = store.Read(StringConditions.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Equal(21, StringConditions.Of(back.Data, link, "after", 0, 1, 0.002)!.AmmoTempC);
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
            var store = new SideStore(TestHome.NewFolder("conds-fuzz-bak"));
            string file = store.PathOf(StringConditions.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = StringConditions.Open(store);
            if (book.Problem == SideProblem.None) continue;
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Loads.Count);
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("conds-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(StringConditions.Name), bytes);
            var problems = new List<string>();
            var vm = new WeatherViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); vm.Relocalize(); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            vm.Close();
        }
    }
}
