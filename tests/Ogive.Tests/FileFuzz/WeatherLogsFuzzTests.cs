using System.Text.Json;
using Grt.Core;
using Ogive.Core.Store;
using Ogive.Features.Weather;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged weather-logs.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (every reading timed, in time order, every number in GMP's range or not there,
/// no log over its caps), keeps the damaged file beside it, the sheet opens on it, and what it then writes reads back.</summary>
public class WeatherLogsFuzzTests
{
    static WeatherLogFile Good()
    {
        var f = new WeatherLogFile { Schema = WeatherLogs.Schema };
        for (int i = 0; i < 3; i++)
            f.Logs.Add(new WeatherLog
            {
                Id = "log" + i, Name = $"Meter {i} ünïcode", Imported = "2026-12-0" + (i + 1),
                Readings = Enumerable.Range(0, 6).Select(k => new WeatherReading
                {
                    At = $"2026-12-0{i + 1}T14:{k * 5:00}:00", AirTempC = -5.5 + k, PressurePa = 88000 + k, HumidityPct = 40 + k,
                    PressureKind = k == 2 ? RangeDay.SeaLevel : RangeDay.Station, WindSpeedMs = 2.5, WindFromDeg = 30 * k, AmmoTempC = k == 3 ? 20 : null,
                }).ToList(),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(WeatherLogFile f, string what)
    {
        Assert.NotNull(f.Logs);
        Assert.True(f.Logs.Count <= WeatherLogs.MaxLogs, what);
        Assert.Equal(f.Logs.Count, f.Logs.Select(l => l.Id).Distinct().Count());
        Assert.True(f.Logs.Sum(l => l.Readings.Count) <= WeatherLogs.MaxReadings, what);
        foreach (var l in f.Logs)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Id), what);
            Assert.NotNull(l.Name); Assert.NotNull(l.Imported);
            Assert.True(l.Name.Length <= WeatherLogs.MaxName, what);
            Assert.InRange(l.Readings.Count, 1, WeatherLogs.MaxPerLog);
            Assert.Equal(l.Readings.Select(r => r.At).Order(StringComparer.Ordinal), l.Readings.Select(r => r.At));
            foreach (var r in l.Readings)
            {
                Assert.NotNull(WeatherLogs.TimeOf(r.At));
                Assert.True(WeatherLogs.HasValue(r), what);
                Assert.True(r.PressureKind is RangeDay.Station or RangeDay.SeaLevel, what);
                Assert.True(r.AirTempC is null || RangeDays.AirOk(r.AirTempC.Value), what);
                Assert.True(r.AmmoTempC is null || RangeDays.PowderOk(r.AmmoTempC.Value), what);
                Assert.True(r.PressurePa is null || RangeDays.PressureOk(r.PressurePa.Value), what);
                Assert.True(r.HumidityPct is null || RangeDays.HumidityOk(r.HumidityPct.Value), what);
                Assert.True(r.WindSpeedMs is null || RangeDays.WindOk(r.WindSpeedMs.Value), what);
                Assert.True(r.WindFromDeg is null || RangeDays.DirectionOk(r.WindFromDeg.Value), what);
            }
            _ = WeatherLogs.SpanOf(l);
        }
        var d = new DateTime(2026, 12, 2);
        _ = Ogive.Core.RangeConditions.Between(f, d.AddHours(14), d.AddHours(15));
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("weather-fuzz"));
            File.WriteAllBytes(store.PathOf(WeatherLogs.Name), bytes);
            SideBook<WeatherLogFile> book;
            try { book = WeatherLogs.Open(store); }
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
            Assert.True(book.Change(f => WeatherLogs.Add(f, "after", [new WeatherReading { At = "2026-12-06T10:00:00", AirTempC = 5 }], new DateTime(2026, 12, 6)), out var problem), $"{name}: {problem}");
            var back = store.Read(WeatherLogs.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Logs, l => l.Name == "after");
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
            var store = new SideStore(TestHome.NewFolder("weather-fuzz-bak"));
            string file = store.PathOf(WeatherLogs.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = WeatherLogs.Open(store);
            if (book.Problem == SideProblem.None) continue;
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Logs.Count);
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("weather-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(WeatherLogs.Name), bytes);
            var problems = new List<string>();
            var vm = new WeatherViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.ChooseTab(vm.Tabs[1]); vm.SetUnits(UnitSet.Imperial); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            Assert.Equal(vm.LogData!.Logs.Count, vm.Logs.Count);
            if (vm.Logs.Count > 0) { vm.ChooseLog(vm.Logs[^1]); vm.DeleteLog(); }
            vm.Close();
        }
    }
}
