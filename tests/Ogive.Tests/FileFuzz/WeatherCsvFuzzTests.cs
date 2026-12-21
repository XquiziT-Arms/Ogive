using System.Globalization;
using System.Text;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A weather meter's CSV is untrusted. Whatever bytes it holds, reading it never throws,
/// never holds more than its caps (rows, cells, characters, no control characters), the guess and the import never throw,
/// and every reading imported is timed and in GMP's range.</summary>
public class WeatherCsvFuzzTests
{
    static byte[] Good()
    {
        var b = new StringBuilder("FORMATTED DATE_TIME,Temperature,Relative Humidity,Station Pressure,Wind Speed,Compass,Powder\r\n");
        b.Append("yyyy-MM-dd hh:mm:ss a,°F,%,inHg,mph,Deg,°F\r\n");
        for (int i = 0; i < 40; i++)
            b.Append(CultureInfo.InvariantCulture, $"2026-12-06 {1 + i / 12}:{i % 12 * 5:00}:00 PM,{40 + i * 0.5:0.0},{50 - i * 0.2:0.0},\"25.{10 + i % 9}\",{i % 7}.5,{i * 9 % 360},{60 + i % 5}\r\n");
        return Encoding.UTF8.GetBytes(b.ToString());
    }

    static void AssertBounded(CsvTable t, string what)
    {
        if (t.Problem.Length > 0) { Assert.Empty(t.Rows); Assert.StartsWith("Weather.Csv.", t.Problem); return; }
        Assert.True(t.Rows.Count <= WeatherCsv.MaxRows, what);
        Assert.True(t.Columns.Count <= WeatherCsv.MaxColumns, what);
        foreach (var r in t.Rows)
        {
            Assert.True(r.Length <= WeatherCsv.MaxColumns, what);
            foreach (var c in r)
            {
                Assert.True(c.Length <= WeatherCsv.MaxCell, what);
                Assert.DoesNotContain(c, char.IsControl);
            }
        }
        Assert.All(t.Columns, c => Assert.True(c.Length <= WeatherCsv.MaxCell * 2 + 4, what));
        foreach (bool imperial in new[] { false, true })
        {
            var m = WeatherCsv.Guess(t, imperial, CultureInfo.InvariantCulture);
            foreach (var mapping in new[] { m, m with { LineOfFireDeg = 90 }, m with { Order = DateOrder.DayMonthYear, PressureKind = RangeDay.SeaLevel } })
            {
                var a = WeatherCsv.Apply(t, mapping);
                Assert.Equal(t.Rows.Count, a.Rows);
                Assert.Equal(a.Rows, a.Readings.Count + a.Skipped);
                foreach (var r in a.Readings)
                {
                    Assert.NotNull(WeatherLogs.TimeOf(r.At));
                    Assert.True(WeatherLogs.HasValue(r), what);
                    Assert.True(r.AirTempC is null || RangeDays.AirOk(r.AirTempC.Value), what);
                    Assert.True(r.AmmoTempC is null || RangeDays.PowderOk(r.AmmoTempC.Value), what);
                    Assert.True(r.PressurePa is null || RangeDays.PressureOk(r.PressurePa.Value), what);
                    Assert.True(r.HumidityPct is null || RangeDays.HumidityOk(r.HumidityPct.Value), what);
                    Assert.True(r.WindSpeedMs is null || RangeDays.WindOk(r.WindSpeedMs.Value), what);
                    Assert.True(r.WindFromDeg is null || RangeDays.DirectionOk(r.WindFromDeg.Value), what);
                }
                var f = new WeatherLogFile();
                WeatherLogs.Add(f, what, a.Readings, new DateTime(2026, 12, 6));
                Assert.True(f.Logs.Sum(l => l.Readings.Count) <= WeatherLogs.MaxPerLog, what);
            }
        }
    }

    [Fact]
    public void The_good_file_imports_every_row()
    {
        var t = WeatherCsv.Parse(Good());
        Assert.Equal("", t.Problem);
        var a = WeatherCsv.Apply(t, WeatherCsv.Guess(t, true, CultureInfo.InvariantCulture) with { LineOfFireDeg = 0 });
        Assert.Equal(40, a.Readings.Count);
        Assert.All(a.Readings, r => Assert.NotNull(r.AmmoTempC));
    }

    [Fact]
    public void Every_damaged_or_hostile_file_reads_bounded_and_imports_only_good_readings()
    {
        var good = Good();
        int n = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good, 48))
        {
            CsvTable t;
            try { t = WeatherCsv.Parse(bytes); }
            catch (Exception e) { Assert.Fail($"{name}: threw {e.GetType().Name}: {e.Message}"); return; }
            AssertBounded(t, name);
            n++;
        }
        foreach (var (name, text) in Hostile())
        {
            var t = WeatherCsv.Parse(Encoding.UTF8.GetBytes(text));
            AssertBounded(t, name);
            n++;
        }
        Assert.True(n > 80, n.ToString(CultureInfo.InvariantCulture));
    }

    static IEnumerable<(string, string)> Hostile()
    {
        yield return ("formulas", "Time,Temp,Hum\n=NOW(),=1+1,@SUM(A1)\n2026-12-06 10:00,\"=HYPERLINK(\"\"http://x\"\")\",-5\n");
        yield return ("unclosed quote", "Time,Temp\n2026-12-06 10:00,\"5\n2026-12-06 10:05,6\n");
        yield return ("quotes everywhere", string.Concat(Enumerable.Repeat("\"\"\"\",", 5000)));
        yield return ("one huge cell", "Time,Temp\n2026-12-06 10:00," + new string('9', 100_000) + "\n");
        yield return ("a thousand columns", "Time," + string.Join(",", Enumerable.Range(0, 1000)) + "\n2026-12-06 10:00," + string.Join(",", Enumerable.Range(0, 1000)) + "\n");
        yield return ("only delimiters", new string(',', 50_000));
        yield return ("only line breaks", string.Concat(Enumerable.Repeat("\r\n", 50_000)));
        yield return ("many rows", "Time,Temp\n" + string.Concat(Enumerable.Repeat("2026-12-06 10:00,5\n", WeatherCsv.MaxRows + 100)));
        yield return ("huge and tiny numbers", "Time,Temp,Press,Wind,Dir\n2026-12-06 10:00,1e308,-1e308,1e-300,1e5\n2026-12-06 10:01,99999999999999999999999,0,-0,NaN\n");
        yield return ("bidi and zero-width", "Time,‮Temp​\n2026-12-06 10:00,‮5​\n");
        yield return ("tabs and semicolons", "Time\tTemp;Hum\n2026-12-06 10:00\t5;5\n");
        yield return ("dates out of range", "Time,Temp\n0000-00-00 99:99,5\n9999-12-31 23:59,5\n2026-13-01 10:00,5\n31/31/2026 10:00,5\n");
        yield return ("deep nesting", string.Concat(Enumerable.Repeat("[{\"a\":", 10_000)));
        yield return ("xml", "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"aaaa\">]><x>&a;&a;</x>");
    }
}
