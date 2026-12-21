using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Ogive.Features.Spreads;
using Ogive.Features.Weather;
using Xunit;

namespace Ogive.Tests;

/// <summary>A handheld weather meter's CSV log is read as untrusted (size, row and cell caps;
/// no formula is run or read as a number), the user maps its columns, and its readings are matched to measured strings by
/// time; or the conditions are typed. A string's own conditions come before its range day in the Spreads and Insights
/// sheets, Downrange offers them as a day, density altitude is GMP's own formula, and nothing is looked up online.</summary>
[Collection("Language")]
public class Round51ConditionsTests
{
    const double Gr = 0.00006479891;
    static int _copies;

    static CsvTable Csv(string text) => WeatherCsv.Parse(Encoding.UTF8.GetBytes(text));

    static readonly string Kestrel = string.Join("\r\n",
        "FORMATTED DATE_TIME,Temperature,Relative Humidity,Station Pressure,Wind Speed,Compass",
        "yyyy-MM-dd hh:mm:ss a,°F,%,inHg,mph,Deg",
        "2026-12-06 2:05:00 PM,41.0,55.0,25.12,3.4,270",
        "2026-12-06 2:10:00 PM,43.0,53.0,25.10,4.4,280",
        "2026-12-06 2:20:00 PM,45.0,51.0,25.08,5.4,290",
        "2026-12-06 3:40:00 PM,50.0,40.0,25.00,1.0,NW");

    // ── the CSV file: untrusted ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_meter_log_with_a_units_row_reads_and_the_guess_finds_its_columns_and_units()
    {
        var t = Csv(Kestrel);
        Assert.Equal("", t.Problem);
        Assert.Equal(',', t.Delimiter);
        Assert.Equal(4, t.Rows.Count);
        Assert.Equal("Temperature (°F)", t.Columns[1]);
        var m = WeatherCsv.Guess(t, imperial: false, CultureInfo.InvariantCulture);
        Assert.Equal(0, m.TimeColumn);
        Assert.Equal(-1, m.DateColumn);
        Assert.Equal(1, m.AirColumn);
        Assert.Same(UnitCatalog.Fahrenheit, m.AirUnit);
        Assert.Equal(2, m.HumidityColumn);
        Assert.Equal(3, m.PressureColumn);
        Assert.Same(RangeDays.InHg, m.PressureUnit);
        Assert.Equal(RangeDay.Station, m.PressureKind);
        Assert.Equal(4, m.WindColumn);
        Assert.Same(RangeDays.Mph, m.WindUnit);
        Assert.Equal(5, m.DirectionColumn);
        Assert.Equal(-1, m.AmmoColumn);

        // no line of fire: the directions are left out
        var a = WeatherCsv.Apply(t, m);
        Assert.True(a.DirectionsLeftOut);
        Assert.Equal(4, a.Readings.Count);
        Assert.All(a.Readings, r => Assert.Null(r.WindFromDeg));
        var first = a.Readings[0];
        Assert.Equal("2026-12-06T14:05:00", first.At);
        Assert.Equal(UnitCatalog.Fahrenheit.ToBase(41), first.AirTempC!.Value, 9);
        Assert.Equal(RangeDays.InHg.ToBase(25.12), first.PressurePa!.Value, 6);
        Assert.Equal(RangeDays.Mph.ToBase(3.4), first.WindSpeedMs!.Value, 9);
        Assert.Equal(55, first.HumidityPct);

        // with one: clockwise from it, a compass point read too
        a = WeatherCsv.Apply(t, m with { LineOfFireDeg = 260 });
        Assert.False(a.DirectionsLeftOut);
        Assert.Equal([10.0, 20.0, 30.0, 55.0], a.Readings.Select(r => r.WindFromDeg!.Value));
    }

    [Fact]
    public void A_semicolon_file_with_decimal_commas_and_day_first_dates_reads()
    {
        var t = Csv("Datum;Zeit;Temp °C;Luftdruck hPa;Feuchte %;Wind km/h;Pulvertemp °C\n"
                    + "06.12.2026;14:05;5,5;1013,2;61;7,2;12,5\n"
                    + "13.12.2026;14:10;6,5;1012,8;60;3,6;13,0\n");
        Assert.Equal(';', t.Delimiter);
        var m = WeatherCsv.Guess(t, false, CultureInfo.InvariantCulture);
        Assert.Equal(0, m.DateColumn);
        Assert.Equal(1, m.TimeColumn);
        Assert.Equal(DateOrder.DayMonthYear, m.Order);   // 13 can only be a day
        Assert.Equal(2, m.AirColumn);
        Assert.Equal(6, m.AmmoColumn);
        Assert.Same(KmhOf(m), WeatherCsv.KmH);
        var a = WeatherCsv.Apply(t, m);
        Assert.Equal(2, a.Readings.Count);
        Assert.Equal("2026-12-06T14:05:00", a.Readings[0].At);
        Assert.Equal(5.5, a.Readings[0].AirTempC);
        Assert.Equal(101320, a.Readings[0].PressurePa!.Value, 6);
        Assert.Equal(2, a.Readings[0].WindSpeedMs!.Value, 9);
        Assert.Equal(12.5, a.Readings[0].AmmoTempC);
    }

    static UnitDef KmhOf(CsvMapping m) => m.WindUnit;

    [Fact]
    public void Dates_and_times_read_in_every_form_a_meter_writes_and_nothing_else()
    {
        DateTime At(int h, int mi, int s = 0) => new(2026, 3, 4, h, mi, s);
        Assert.Equal(At(14, 5), WeatherCsv.TryTime("2026-03-04 14:05", null, DateOrder.MonthDayYear));
        Assert.Equal(At(14, 5, 9), WeatherCsv.TryTime("2026-03-04T14:05:09Z", null, DateOrder.DayMonthYear));
        Assert.Equal(At(14, 5, 9), WeatherCsv.TryTime("2026-03-04T14:05:09.123+01:00", null, DateOrder.DayMonthYear));
        Assert.Equal(At(14, 5), WeatherCsv.TryTime("03/04/2026 2:05 PM", null, DateOrder.MonthDayYear));
        Assert.Equal(At(0, 5), WeatherCsv.TryTime("03/04/2026 12:05 a.m.", null, DateOrder.MonthDayYear));
        Assert.Equal(At(12, 5), WeatherCsv.TryTime("04.03.26 12:05 PM", null, DateOrder.DayMonthYear));
        Assert.Equal(At(9, 30), WeatherCsv.TryTime("9:30", "2026-03-04", DateOrder.MonthDayYear));
        foreach (var bad in new[] { "", "14:05", "2026-03-04", "2026-02-30 10:00", "2026-03-04 24:00", "2026-03-04 13:00 PM", "=NOW()",
                     "1/2/3 4:05", "99999-01-01 10:00", "2026-03-04 10:60", "1899-12-31 10:00", "45000.5" })
            Assert.Null(WeatherCsv.TryTime(bad, null, DateOrder.MonthDayYear));
    }

    [Fact]
    public void A_formula_or_a_number_that_is_not_one_is_never_read_as_a_number()
    {
        foreach (var cell in new[] { "=1+1", "=SUM(A1:A3)", "+1+1", "@A1", "-2+3", "1e999", "NaN", "Infinity", "1,5,5", "1.5,5", "0x10", "١٢", "12 34" })
            Assert.False(WeatherCsv.TryNumber(cell, ';', out _), cell);
        Assert.True(WeatherCsv.TryNumber("23.4 °F", ',', out double v) && v == 23.4);
        Assert.True(WeatherCsv.TryNumber("45%", ',', out v) && v == 45);
        Assert.True(WeatherCsv.TryNumber("1013,2", ';', out v) && v == 1013.2);
        Assert.False(WeatherCsv.TryNumber("1013,2", ',', out _));   // a comma file: a comma is never a decimal point

        // a formula cell in a value column is skipped, never run
        var t = Csv("Time,Temp\n2026-12-06 10:10,5\n2026-12-06 10:00,=1+1\n2026-12-06 10:05,\"=HYPERLINK(\"\"x\"\")\"\n");
        var a = WeatherCsv.Apply(t, WeatherCsv.Guess(t, false, CultureInfo.InvariantCulture) with { AirUnit = UnitCatalog.Celsius });
        Assert.Equal(5, Assert.Single(a.Readings).AirTempC);
        Assert.Equal(2, a.Skipped);
    }

    [Fact]
    public void A_file_too_big_binary_empty_or_without_data_is_refused_with_a_problem_and_long_ones_are_cut()
    {
        Assert.Equal("Weather.Csv.TooBig", WeatherCsv.Parse(new byte[WeatherCsv.MaxBytes + 1]).Problem);
        Assert.Equal("Weather.Csv.NotText", WeatherCsv.Parse([0x50, 0x4B, 0x03, 0x04, 0, 0, 1]).Problem);
        Assert.Equal("Weather.Csv.NoRows", WeatherCsv.Parse(Encoding.UTF8.GetBytes(" \r\n,,,\n")).Problem);
        Assert.Equal("Weather.Csv.NoData", Csv("a,b,c\nd,e,f\n").Problem);
        Assert.Equal("Weather.Csv.Unreadable", WeatherCsv.Read(Path.Combine(TestHome.NewFolder("csv-gone"), "none.csv")).Problem);

        // past MaxRows rows the file is cut; cells past MaxColumns and characters past MaxCell are dropped
        var b = new StringBuilder("Time,Temp\n");
        for (int i = 0; i < WeatherCsv.MaxRows + 50; i++) b.Append("2026-12-06 10:00,").Append(i % 40).Append('\n');
        var t = Csv(b.ToString());
        Assert.Equal("", t.Problem);
        Assert.True(t.Truncated);
        Assert.Equal(WeatherCsv.MaxRows, t.Rows.Count);
        b = new StringBuilder("Time,Temp\n");
        for (int i = 0; i < 20; i++) b.Append("2026-12-06 10:00,5,").Append(new string('x', 500)).Append(new string(',', 100)).Append('\n');
        t = Csv(b.ToString());
        Assert.Equal(20, t.Rows.Count);
        Assert.All(t.Rows, r => Assert.True(r.Length <= WeatherCsv.MaxColumns && r.All(c => c.Length <= WeatherCsv.MaxCell)));
        Assert.Contains(t.Rows[0], c => c.Length == WeatherCsv.MaxCell);
        Assert.True(t.Columns.Count <= WeatherCsv.MaxColumns);

        // control characters never reach a cell; quoted line breaks stay in one cell
        t = Csv("Time,Note,Temp\n2026-12-06 10:00,\"a\r\nb\u0007\u2028\",5\n");
        Assert.Equal("ab", Assert.Single(t.Rows)[1]);
    }

    [Fact]
    public void A_read_file_is_bounded_and_the_sheet_never_imports_more_than_a_log_holds()
    {
        string path = Path.Combine(TestHome.NewFolder("csv-big"), "big.csv");
        File.WriteAllBytes(path, new byte[WeatherCsv.MaxBytes + 10]);
        Assert.Equal("Weather.Csv.TooBig", WeatherCsv.Read(path).Problem);
        var f = new WeatherLogFile();
        var many = Enumerable.Range(0, WeatherLogs.MaxPerLog * 2).Select(i => new WeatherReading { At = WeatherLogs.Stored(new DateTime(2026, 1, 1).AddMinutes(i)), AirTempC = 5 }).ToList();
        string id = WeatherLogs.Add(f, new string('n', 500), many, new DateTime(2026, 12, 6));
        var log = WeatherLogs.Find(f, id)!;
        Assert.Equal(WeatherLogs.MaxPerLog, log.Readings.Count);
        Assert.Equal(WeatherLogs.MaxName, log.Name.Length);
        Assert.Equal(many[0].At, log.Readings[0].At);
        Assert.Equal(many[^1].At, log.Readings[^1].At);
    }

    // ── matching by time ─────────────────────────────────────────────────────────────────────────────────────────

    static WeatherLogFile Logs(params (string At, double Air)[] readings)
    {
        var f = new WeatherLogFile();
        WeatherLogs.Add(f, "log", readings.Select(r => new WeatherReading { At = r.At, AirTempC = r.Air, PressurePa = 90000, HumidityPct = 50 }), new DateTime(2026, 12, 6));
        return f;
    }

    [Fact]
    public void Readings_inside_a_strings_time_are_averaged_else_the_nearest_within_ten_minutes_is_taken()
    {
        var logs = Logs(("2026-12-06T14:05:00", 4), ("2026-12-06T14:10:00", 6), ("2026-12-06T14:40:00", 20));
        var d = new DateTime(2026, 12, 6);
        var inside = RangeConditions.Between(logs, d.AddHours(14), d.AddHours(14).AddMinutes(30))!;
        Assert.Equal(2, inside.Readings);
        Assert.False(inside.Nearest);
        Assert.Equal(5, inside.AirTempC);
        var near = RangeConditions.Between(logs, d.AddHours(14).AddMinutes(50), d.AddHours(15))!;
        Assert.True(near.Nearest);
        Assert.Equal(20, near.AirTempC);
        Assert.Null(RangeConditions.Between(logs, d.AddHours(16), d.AddHours(17)));
        Assert.Equal(TimeSpan.FromMinutes(10), RangeConditions.MatchSlack);

        // a string's time: date and from (and to, past midnight when earlier)
        var c = new StringCondition { Date = "2026-12-06", From = "23:50", To = "00:20" };
        Assert.Equal((d.AddHours(23).AddMinutes(50), d.AddDays(1).AddMinutes(20)), RangeConditions.Window(c));
        Assert.Equal((d.AddHours(9), d.AddHours(9)), RangeConditions.Window(new StringCondition { Date = "2026-12-06", From = "09:00" }));
        Assert.Null(RangeConditions.Window(new StringCondition { From = "09:00" }));
        Assert.Null(RangeConditions.Window(new StringCondition { Date = "2026-12-06" }));
    }

    [Fact]
    public void Wind_directions_are_averaged_as_vectors_and_a_swinging_wind_gives_none()
    {
        Assert.Equal(0, RangeConditions.Direction([350, 10])!.Value, 9);
        Assert.Equal(90, RangeConditions.Direction([80, 100])!.Value, 9);
        Assert.Null(RangeConditions.Direction([0, 180]));
        Assert.Null(RangeConditions.Direction([]));
    }

    [Fact]
    public void Each_value_is_typed_else_from_the_logs_else_from_the_range_day_and_pressure_keeps_its_kind()
    {
        var logs = Logs(("2026-12-06T14:05:00", 4));
        var day = new RangeDay { Id = "d", AirTempC = 30, PressurePa = 101000, PressureKind = RangeDay.SeaLevel, HumidityPct = 10, WindSpeedMs = 3, AmmoTemp = RangeDay.SameAsAir, AmmoTempC = 40 };
        var typed = new StringCondition { Date = "2026-12-06", From = "14:00", To = "14:10", WindSpeedMs = 1 };
        var r = RangeConditions.Resolve(typed, logs, day);
        Assert.Equal(new ConditionValue(1, ConditionSource.Typed), r.WindSpeedMs);
        Assert.Equal(new ConditionValue(4, ConditionSource.Log), r.AirTempC);
        Assert.Equal(new ConditionValue(90000, ConditionSource.Log), r.PressurePa);
        Assert.Equal(RangeDay.Station, r.PressureKind);
        Assert.Equal(ConditionValue.None, r.AmmoTempC);   // the day's same-as-air ammunition temperature is not a measurement
        Assert.Equal(new ConditionValue(4, ConditionSource.Log), r.PowderTempC);

        // no time: nothing from the logs; the day's sea-level pressure keeps its kind
        r = RangeConditions.Resolve(new StringCondition { AmmoTempC = 25 }, logs, day);
        Assert.Equal(new ConditionValue(30, ConditionSource.Day), r.AirTempC);
        Assert.Equal(RangeDay.SeaLevel, r.PressureKind);
        Assert.Equal(new ConditionValue(25, ConditionSource.Typed), r.PowderTempC);
        Assert.Null(r.Log);
        Assert.False(RangeConditions.Resolve(null, null, null).Any);
    }

    [Fact]
    public void Density_altitude_is_GMPs_own_formula_and_needs_a_station_pressure()
    {
        Assert.True(RangeConditions.DensityAltitudeAvailable);
        var gmp = typeof(Units).Assembly.GetType("Grt.Engine.Exterior.DensityAltitude")!
            .GetMethod("Feet", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var (t, p, h) in new[] { (15.0, 101325.0, 0.0), (30, 85000, 60), (-10, 95000, 20) })
        {
            double feet = (double)gmp.Invoke(null, [t, p, h / 100])!;
            Assert.Equal(feet * Units.Foot, RangeConditions.DensityAltitudeM(t, p, RangeDay.Station, h));
        }
        Assert.InRange(RangeConditions.DensityAltitudeM(15, 101325, RangeDay.Station, 0)!.Value, -30, 30);
        Assert.Null(RangeConditions.DensityAltitudeM(15, 101325, RangeDay.SeaLevel, 0));
        Assert.Null(RangeConditions.DensityAltitudeM(null, 101325, RangeDay.Station, 0));
        Assert.Null(RangeConditions.DensityAltitudeM(15, null, RangeDay.Station, 0));
    }

    [Fact]
    public void Nothing_in_round_51_reaches_the_network()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive"))) d = d.Parent;
        string src = Path.Combine(d!.FullName, "src", "Ogive");
        var files = new[] { "Core/WeatherCsv.cs", "Core/RangeConditions.cs", "Core/Store/WeatherLogs.cs", "Core/Store/StringConditions.cs",
            "Features/Weather/WeatherViewModel.cs", "Features/Weather/WeatherImport.cs", "Features/Weather/WeatherView.axaml.cs",
            "Features/Downrange/DownrangeViewModel.Weather.cs", "Features/Shell/ShellViewModel.Weather.cs" };
        foreach (var f in files)
        {
            string text = File.ReadAllText(Path.Combine(src, f));
            Assert.DoesNotMatch(@"HttpClient|WebClient|System\.Net|Socket|WebRequest|https?://", text);
        }
    }

    // ── the hooks: Spreads, Insights, Downrange ──────────────────────────────────────────────────────────────────

    static LoadSession WithStrings(string example, params (double MassKg, double[] Ms)[] strings)
    {
        string path = Path.Combine(TestHome.NewFolder("w51-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        var s = LoadSession.Open(path);
        long id = Measurements.NewSheet(s.Doc, "Conditions");
        foreach (var (mass, ms) in strings)
        {
            int c = Measurements.AddCharge(s.Doc, id);
            if (mass > 0) Assert.True(Measurements.SetChargeMass(s.Doc, id, c, mass));
            Assert.True(Measurements.AddShots(s.Doc, id, c, ms.Select(v => (v, (double?)null)).ToList()));
        }
        return s;
    }

    static void Type(SideStore store, LoadLink link, MeasuredString s, Action<StringCondition> edit) =>
        Assert.True(StringConditions.Open(store).Change(f => StringConditions.Set(f, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, edit), out _));

    [Fact]
    public void Spreads_takes_a_strings_own_powder_temperature_before_its_range_day_but_never_over_a_pick()
    {
        Loc.Use("en");
        using var load = WithStrings(GmpLoads.Examples[0], (0, [790, 795, 800, 805, 810]));
        var store = new SideStore(TestHome.NewFolder("w51-spreads"));
        var link = LoadLinks.For(load)!;
        var str = MeasuredSpread.Strings(load.Doc).Single(s => s.Sheet == "Conditions");
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay
        {
            Id = "day", Date = "2026-12-06", AirTempC = 10, AmmoTemp = RangeDay.Measured, AmmoTempC = 35, Load = link,
        }), out _));
        Assert.True(StringDays.Open(store).Change(f => StringDays.Pick(f, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg, "day"), out _));
        SpreadsViewModel vm = null!;
        void Open() { vm = new SpreadsViewModel { Store = () => store, CurrentLoad = () => load, NewSeed = () => 4242 }; vm.Open(UnitSet.Metric); }
        var u = RangeDays.TemperatureUnit(UnitSet.Metric);
        string T(double c) => $"{Format.In(c, u, 1)} {Format.Label(u)}";
        MeasuredRow Row() => vm.Measured.Rows.Single(r => r.Title.Contains("Conditions", StringComparison.Ordinal));

        Type(store, link, str, c => c.AmmoTempC = 22);
        Open();
        Assert.Equal(35, Row().TempC);   // the user's pick stays theirs
        vm.Close();

        Assert.True(StringDays.Open(store).Change(f => StringDays.Pick(f, link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg, ""), out _));
        Open();
        Assert.Equal(22, Row().TempC);
        Assert.Equal(Loc.F("Weather.FromConditions", T(22)), Row().DayText);
        vm.Close();

        Type(store, link, str, c => c.AmmoTempC = null);   // nothing of its own left: the record goes
        Assert.Null(StringConditions.Of(SideStore.ReadOne(StringConditions.Kind, store.PathOf(StringConditions.Name)), link, str));
        Open();
        Assert.NotEqual(22, Row().TempC);
        vm.Close();
    }

    [Fact]
    public void Insights_reads_a_strings_own_powder_temperature_from_its_logged_time()
    {
        var settings = new Settings();
        foreach (var example in GmpLoads.Examples)
        {
            using var load = WithStrings(example);
            var src = new InsightSource(LoadLinks.For(load)!, load.Doc);
            var snap = src.Doc.Snapshot();
            var str = MeasuredSpread.Strings(src.Doc).Where(s => s.MassKg > 0)
                .FirstOrDefault(s => ChronoSim.Compute(snap, settings, LotOffsets.ChargesOf(src.Doc, [s])).Rows.FirstOrDefault() is { SimMs: not null });
            if (str == null) continue;
            var logs = new WeatherLogFile();
            WeatherLogs.Add(logs, "meter", [new WeatherReading { At = "2026-12-06T10:05:00", AmmoTempC = 28 }, new WeatherReading { At = "2026-12-06T10:15:00", AmmoTempC = 30 }], new DateTime(2026, 12, 6));
            var conds = new StringConditionsFile();
            StringConditions.Set(conds, src.Link, str.Sheet, str.TitleIndex, str.Charge, str.MassKg, c => (c.Date, c.From, c.To) = ("2026-12-06", "10:00", "10:20"));
            var files = new InsightFiles(null, null, null, null, null) { Conditions = conds, Weather = logs };
            var got = Insights.StringsOf([src], settings, files, TestContext.Current.CancellationToken).Single(o => o.String == str);
            Assert.Equal(29, got.TempC);
            Assert.Null(Insights.StringsOf([src], settings, InsightFiles.None, TestContext.Current.CancellationToken).Single(o => o.String == str).TempC);
            return;
        }
        Assert.Fail("no example with a matched measured string");
    }

    static LoadSession BcCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("w51-downrange"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    [Fact]
    public void Downrange_offers_a_strings_conditions_as_a_day_runs_at_its_powder_temperature_and_takes_its_air_without_writing_them()
    {
        Loc.Use("en");
        using var load = BcCopy();
        var store = new SideStore(TestHome.NewFolder("w51-downrange-sheet"));
        var link = LoadLinks.For(load)!;
        Assert.True(StringConditions.Open(store).Change(f => StringConditions.Set(f, link, "Ladder", 0, 1, 0.0025, c =>
        {
            (c.Date, c.From) = ("2026-12-06", "14:00");
            (c.AirTempC, c.PressurePa, c.HumidityPct, c.WindSpeedMs, c.WindFromDeg, c.AmmoTempC) = (2, 88000, 65, 3, 30, -12);
        }), out _));
        string condsPath = store.PathOf(StringConditions.Name);
        var before = File.ReadAllBytes(condsPath);
        var vm = new DownrangeViewModel { Store = () => store, CurrentLoad = () => load, RunWork = work => Task.FromResult(work()) };
        var said = new List<string>();
        vm.Say = said.Add;
        vm.Open(UnitSet.Metric);
        try
        {
            Assert.True(vm.HasDays);
            var choice = vm.DayChoices.Single(c => c.Id.StartsWith(DownrangeViewModel.StringDayPrefix, StringComparison.Ordinal));
            Assert.Equal(-12, choice.TempC);
            Assert.Contains("Ladder", choice.Title, StringComparison.Ordinal);
            vm.ChooseDay(choice);
            var expected = Downrange.MuzzleVelocity(load.Doc.Snapshot(), load.Settings, -12);
            Assert.Equal(expected.Velocity, vm.Velocity!.Velocity);
            if (expected.Outcome == RangeOutcome.Ran) Assert.Contains("string's powder temperature", vm.VelocityText, StringComparison.Ordinal);
            Assert.True(vm.CanTakeDay);
            vm.TakeDay();
            var kept = DownrangeStore.LoadOf(SideStore.ReadOne(DownrangeStore.Kind, store.PathOf(DownrangeStore.Name))!, link)!;
            Assert.Equal((2.0, 88000.0, 65.0, 3.0, 30.0), (kept.TemperatureC, kept.PressurePa, kept.HumidityPct, kept.WindSpeedMs, kept.WindFromDeg));
            Assert.Equal(choice.Id, kept.Day);
            Assert.Contains(Loc.T("Weather.DownrangeTook"), said);
            // read only: no range day written, the conditions file as it was
            Assert.False(File.Exists(store.PathOf(RangeDays.Name)));
            Assert.Equal(before, File.ReadAllBytes(condsPath));
            Assert.False(File.Exists(store.PathOf(WeatherLogs.Name)));
        }
        finally { vm.Close(); }
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly WeatherViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("w51-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Func<string, Task<string?>> Pick = _ => Task.FromResult<string?>(null);
        public Sheet(LoadSession? load, bool open = true)
        {
            Loc.Use("en");
            Load = load;
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Today = () => new DateOnly(2026, 12, 6);
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.PickOpen = t => Pick(t);
            Vm.ReadWork = work => Task.FromResult(work());
            if (open) Vm.Open(UnitSet.Metric);
        }
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    static string CsvFile(string text)
    {
        string path = Path.Combine(TestHome.NewFolder("w51-csv"), "Range meter.csv");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public async Task The_sheet_types_a_strings_conditions_as_one_undo_step_imports_a_log_and_shows_what_is_used()
    {
        using var sheet = new Sheet(WithStrings(GmpLoads.Examples[0], (0.0025, [800, 801, 802]), (0.0026, [810, 812, 811])));
        var vm = sheet.Vm;
        Assert.True(vm.IsOpen);
        Assert.Equal("", vm.StringsNote);
        Assert.True(vm.Strings.Count >= 2);
        Assert.True(vm.HasSelected);
        vm.ChooseString(vm.Strings.First(r => r.Title.Contains("Conditions", StringComparison.Ordinal)));

        vm.DateText = EntryDates.Show("2026-12-06", Loc.Culture);
        vm.FromText = "14:00";
        vm.ToText = "2:30 PM";
        vm.AmmoText = "25";
        vm.AirText = "999";   // out of GMP's range: not written, stays marked
        Assert.True(vm.AirBad);
        Assert.True(vm.HasDraft);
        Assert.False(vm.Commit());
        vm.AirText = "";
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var c = Assert.Single(Assert.Single(vm.Data!.Loads).Strings);
        Assert.Equal(("2026-12-06", "14:00", "14:30", 25.0), (c.Date, c.From, c.To, c.AmmoTempC!.Value));
        Assert.Null(c.AirTempC);
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Empty(vm.Data!.Loads);
        Assert.Equal("", vm.AmmoText);
        vm.Redo();
        Assert.Equal("25.0", vm.AmmoText);
        Assert.Equal(Loc.T("Weather.LogNone"), vm.LogText);
        Assert.Equal(Loc.T("Weather.SourceTyped"), vm.Lines.Single(l => l.Label == Loc.T("Weather.Ammo")).Source);

        // import a meter log over the string's time
        sheet.Pick = _ => Task.FromResult<string?>(CsvFile(Kestrel));
        vm.ChooseTab(vm.Tabs[1]);
        await vm.ImportCsv();
        Assert.NotNull(vm.Import);
        Assert.Equal("Range meter", vm.Import!.Name);
        Assert.True(vm.Import.CanImport);
        Assert.Equal(Loc.F("Weather.ReadingsCount", "4"), vm.Import.ReadingsText);
        vm.Import.LineText = "260";
        Assert.Equal(55, vm.Import.Result.Readings[^1].WindFromDeg);
        vm.ImportNow();
        Assert.Null(vm.Import);
        var log = Assert.Single(vm.LogData!.Logs);
        Assert.Equal(("Range meter", "2026-12-06"), (log.Name, log.Imported));
        Assert.Contains(Loc.F("Weather.Imported", "4"), sheet.Said);
        Assert.Single(vm.Logs);
        vm.Undo();   // the logs tab undoes the import
        Assert.Empty(vm.LogData!.Logs);
        vm.Redo();
        Assert.Single(vm.LogData!.Logs);

        vm.ChooseTab(vm.Tabs[0]);
        Assert.Equal(Loc.F("Weather.LogReadings", "3"), vm.LogText);
        Assert.Equal(Loc.T("Weather.SourceLog"), vm.Lines.Single(l => l.Label == Loc.T("Weather.Air")).Source);
        Assert.Equal(Loc.T("Weather.SourceTyped"), vm.Lines.Single(l => l.Label == Loc.T("Weather.Ammo")).Source);
        Assert.Contains("25.0", vm.PowderText, StringComparison.Ordinal);
        Assert.StartsWith(Loc.F("Weather.DensityAltitude", "").TrimEnd(), vm.DensityText, StringComparison.Ordinal);

        vm.ClearString();
        Assert.Empty(vm.Data!.Loads);
        vm.DeleteLog();
        Assert.Empty(vm.LogData!.Logs);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public async Task A_file_picked_after_the_sheet_closed_is_dropped_and_a_bad_file_only_says_why()
    {
        using var sheet = new Sheet(null);
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Weather.OpenALoad"), vm.StringsNote);
        var tcs = new TaskCompletionSource<string?>();
        sheet.Pick = _ => tcs.Task;
        var import = vm.ImportCsv();
        Assert.True(vm.Picking);
        vm.Close();
        tcs.SetResult(CsvFile(Kestrel));
        await import;
        Assert.Null(vm.Import);
        Assert.False(vm.IsOpen);
        Assert.False(File.Exists(sheet.Store.PathOf(WeatherLogs.Name)));

        vm.Open(UnitSet.Metric);
        Assert.False(vm.Picking);
        sheet.Pick = _ => Task.FromResult<string?>(CsvFile("not,a\nweather,log\n"));
        await vm.ImportCsv();
        Assert.Null(vm.Import);
        Assert.Contains(Loc.T("Weather.Csv.NoData"), sheet.Said);
    }

    [Fact]
    public void Damaged_side_files_open_with_a_notice_and_the_sheet_still_works()
    {
        using var sheet = new Sheet(null, open: false);
        File.WriteAllText(sheet.Store.PathOf(WeatherLogs.Name), "{ \"schema\": 1, \"logs\": [ { \"id\": 3 ");
        File.WriteAllText(sheet.Store.PathOf(StringConditions.Name), "\u0000\u0001junk");
        sheet.Vm.Open(UnitSet.Imperial);
        Assert.True(sheet.Vm.HasFileNote);
        Assert.Contains(Loc.T("Store.Kind.weather-logs"), sheet.Vm.FileNote, StringComparison.Ordinal);
        Assert.Contains(Loc.T("Store.Kind.string-conditions"), sheet.Vm.FileNote, StringComparison.Ordinal);
        Assert.Equal(2, sheet.Problems.Count);
        sheet.Vm.SetUnits(UnitSet.Metric);
        sheet.Vm.Relocalize();
        Assert.Empty(sheet.Vm.Logs);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_language_has_the_conditions_words_in_one_run_at_the_end_with_the_same_placeholders_and_no_advice_CUP_or_GRT()
    {
        string dir = LangDir();
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        // the keys are one unbroken block (at the end when it was added; later rounds append their own blocks after it).
        // 112, and the Library tile's two
        static bool Mine(string k) => k.StartsWith("Weather.", StringComparison.Ordinal) || k.StartsWith("Store.Kind.", StringComparison.Ordinal);
        var keys = en.Keys.SkipWhile(k => !k.StartsWith("Weather.", StringComparison.Ordinal)).TakeWhile(Mine).ToList();
        Assert.Equal(114, keys.Count);
        Assert.DoesNotContain(en.Keys.SkipWhile(k => !k.StartsWith("Weather.", StringComparison.Ordinal)).Skip(keys.Count), k => k.StartsWith("Weather.", StringComparison.Ordinal));
        Assert.All(keys, k => Assert.True(k.StartsWith("Weather.", StringComparison.Ordinal) || k.StartsWith("Store.Kind.", StringComparison.Ordinal), k));
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|best|recommend\w*|optimal|ideal|should)\b", RegexOptions.IgnoreCase));
        Assert.Contains("not load advice", en["Weather.ModelNote"], StringComparison.Ordinal);
        foreach (var k in keys.Where(k => k.EndsWith("Count", StringComparison.Ordinal)))
            Assert.EndsWith(": {0}", en[k], StringComparison.Ordinal);
        // every key the code and the sheet use is there
        string src = Path.Combine(Path.GetDirectoryName(dir)!);
        var used = Directory.GetFiles(src, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\"(Weather\\.[A-Za-z.]+)\"").Select(m => m.Groups[1].Value)).Distinct();
        Assert.All(used, k => Assert.True(en.ContainsKey(k), k));
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            var order = lang.Keys.ToList();
            Assert.Equal(keys, order.Skip(order.IndexOf(keys[0])).Take(keys.Count));
            foreach (var k in keys)
            {
                Assert.True(lang[k].Trim().Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Regex.Matches(en[k], @"\{\d+\}").Select(m => m.Value).Order(), Regex.Matches(lang[k], @"\{\d+\}").Select(m => m.Value).Order());
                Assert.DoesNotMatch(@"\bCUP\b|\bGRT\b", lang[k]);
            }
            if (!file.EndsWith("en.json", StringComparison.Ordinal))
            {
                Assert.NotEqual(en["Weather.Title"], lang["Weather.Title"]);
                Assert.NotEqual(en["Weather.ModelNote"], lang["Weather.ModelNote"]);
            }
        }
    }
}
