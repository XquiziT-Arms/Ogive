using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;
using Grt.Core.Import.ShotMarker;
using Ogive.Core;
using Ogive.Features.GroupStats;

namespace Ogive.Tests;

/// <summary>ShotMarker in Ogive. The import adds GMP's charges (the strings GMP ticks, with the ladder's
/// masses) and a Shot group tab per string in one undo step; the Group statistics view fits vertical impact on velocity
/// (known points give a known slope and r²), says plainly when a string shows no clear link, and reads each shot's yaw
/// and pitch from the shot log, matched to GMP's own shots.</summary>
public sealed class ShotMarkerTests
{
    static string Fixture(string name) => Path.Combine(GmpLoads.Root, "tests", "TestSupport", "ShotMarker", name);
    static readonly string Tar = Fixture("SM_export_Sep_21.tar"), Csv = Fixture("SM_shotslog_Sep_21.csv");
    static LoadDocument Doc() => GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
    static string Xml(LoadDocument doc) => doc.Snapshot().ToString(SaveOptions.DisableFormatting);

    // ── the line ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_straight_line_gives_its_slope_intercept_and_r2_of_one()
    {
        var fit = ShotMarkerExtras.Fit([(800, 5), (810, 7), (820, 9), (830, 11)])!;
        Assert.Equal(4, fit.N);
        Assert.Equal(0.2, fit.Slope, 12);
        Assert.Equal(5 - 0.2 * 800, fit.Intercept, 9);
        Assert.Equal(1, fit.R2, 12);
    }

    [Fact]
    public void Scattered_points_give_the_least_squares_slope_and_r2()
    {
        // x̄ = 3, ȳ = 3, Sxx = 10, Sxy = 8, Syy = 10: slope 0.8, intercept 0.6, r² = 64/100
        var fit = ShotMarkerExtras.Fit([(1, 1), (2, 3), (3, 2), (4, 5), (5, 4)])!;
        Assert.Equal(0.8, fit.Slope, 12);
        Assert.Equal(0.6, fit.Intercept, 12);
        Assert.Equal(0.64, fit.R2, 12);
        // a falling line: the slope's sign follows, r² does not
        var down = ShotMarkerExtras.Fit([(1, -1), (2, -3), (3, -2), (4, -5), (5, -4)])!;
        Assert.Equal(-0.8, down.Slope, 12);
        Assert.Equal(0.64, down.R2, 12);
    }

    [Fact]
    public void No_line_for_one_point_one_velocity_or_a_value_that_is_not_a_number()
    {
        Assert.Null(ShotMarkerExtras.Fit([]));
        Assert.Null(ShotMarkerExtras.Fit([(800, 1)]));
        Assert.Null(ShotMarkerExtras.Fit([(800, 1), (800, 4), (800, 2)]));
        Assert.Null(ShotMarkerExtras.Fit([(800, 1), (double.NaN, 4)]));
        Assert.Equal(1, ShotMarkerExtras.Fit([(800, 3), (810, 3)])!.R2);   // level: the line passes through every point
    }

    [Fact]
    public void A_clear_link_needs_enough_shots_and_r2()
    {
        var eight = Enumerable.Range(0, 8).Select(i => (800.0 + i, 2.0 * i)).ToList();
        Assert.True(ShotMarkerExtras.ClearLink(ShotMarkerExtras.Fit(eight)));
        Assert.False(ShotMarkerExtras.ClearLink(ShotMarkerExtras.Fit(eight.Take(7).ToList())));   // a perfect line of 7 is too few
        // eight shots whose vertical does not follow the velocity
        var noise = new List<(double, double)> { (800, 3), (801, -2), (802, 4), (803, -3), (804, 3), (805, -4), (806, 2), (807, -1) };
        var weak = ShotMarkerExtras.Fit(noise)!;
        Assert.True(weak.R2 < ShotMarkerExtras.MinR2);
        Assert.False(ShotMarkerExtras.ClearLink(weak));
        Assert.False(ShotMarkerExtras.ClearLink(null));
    }

    [Fact]
    public void Mean_and_sample_SD_and_the_inch_slope()
    {
        var m = ShotMarkerExtras.Stats([1, 2, 3, 4])!;
        Assert.Equal(2.5, m.Mean, 12);
        Assert.Equal(Math.Sqrt(5.0 / 3), m.Sd, 12);
        Assert.True(double.IsNaN(ShotMarkerExtras.Stats([1.5])!.Sd));
        Assert.Null(ShotMarkerExtras.Stats([]));
        Assert.Equal(1.2, ShotMarkerExtras.InchesPer100Fps(1), 12);   // 1 mm per m/s = 1.2 in per 100 fps
    }

    // ── yaw and pitch ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_shot_log_gives_each_counted_shot_its_own_yaw_and_pitch()
    {
        var log = new List<string>();
        var read = ShotMarkerExtras.Read(Csv, log);
        var gmp = ShotMarkerImport.Read(Csv, new List<string>());
        Assert.Equal(gmp.Count, read.Count);
        Assert.True(read.Count >= 2);
        Assert.All(read, x => Assert.True(x.HasAngles));
        // the first string: sighter S1 is left out; shot 1 (1891 fps, 31 mm up) has yaw 2.3°, pitch −3.1°
        var first = read[0];
        var one = first.Shots[0];
        Assert.Equal(1891 * 0.3048, one.VelocityMs, 6);
        Assert.Equal(31, one.VerticalMm, 9);
        Assert.Equal(new ShotAngles(2.3, -3.1), one.Angles);
        Assert.Equal(new ShotAngles(1.7, -2.1), first.Shots[1].Angles);
        Assert.Equal(new ShotAngles(1.0, -1.9), first.Shots[2].Angles);
        // every counted shot is one of GMP's with a velocity, in its order
        for (int i = 0; i < read.Count; i++)
        {
            var want = ShotMarkerImport.VelocityShots(gmp[i]).Where(s => s.IsPlottable).ToList();
            Assert.Equal(want.Select(s => (s.Number, s.VelocityMps!.Value, s.YMm)), read[i].Shots.Select(s => (s.Number, s.VelocityMs, s.VerticalMm)));
            Assert.All(read[i].Shots, s => Assert.NotNull(s.Angles));
            var yaw = ShotMarkerExtras.Stats([.. read[i].Shots.Select(s => s.Angles!.YawDeg)])!;
            Assert.Equal(yaw.Mean, read[i].Yaw!.Mean, 12);
            Assert.Equal(read[i].Shots.Count, read[i].Pitch!.N);
        }
    }

    [Fact]
    public void The_reader_splits_blocks_and_shooters_as_GMPs_does()
    {
        using var text = new StreamReader(Csv);
        var csv = ShotMarkerExtras.CsvStrings(text);
        var gmp = ShotMarkerImport.Read(Csv, new List<string>());
        Assert.Equal(gmp.Count, csv.Count);
        for (int i = 0; i < gmp.Count; i++)
        {
            Assert.Equal(gmp[i].Shots.Count, csv[i].Shots.Count);
            Assert.Equal(gmp[i].Shots.Select(s => (s.XMm, s.YMm)), csv[i].Shots.Select(s => (s.XMm, s.YMm)));
            Assert.NotNull(ShotMarkerExtras.AnglesFor(gmp[i], csv[i]));
        }
        // the quoted cell with commas ("sim_t(28,…)") does not shift the columns: every angle is a small number
        Assert.All(csv.SelectMany(c => c.Shots), s => Assert.True(s.Angles is null || Math.Abs(s.Angles.YawDeg) < 20 && Math.Abs(s.Angles.PitchDeg) < 20));
    }

    [Fact]
    public void Angles_that_do_not_line_up_with_GMPs_shots_are_not_shown()
    {
        var gmp = ShotMarkerImport.Read(Csv, new List<string>());
        using var text = new StreamReader(Csv);
        var csv = ShotMarkerExtras.CsvStrings(text);
        Assert.Null(ShotMarkerExtras.AnglesFor(gmp[0], csv[1]));   // another string's shots
        var moved = new ShotMarkerExtras.CsvString([.. csv[0].Shots.Select((s, i) => i == 2 ? s with { XMm = s.XMm + 1 } : s)]);
        Assert.Null(ShotMarkerExtras.AnglesFor(gmp[0], moved));   // one shot elsewhere
        var x = ShotMarkerExtras.Of(gmp[0], [new ShotAngles(1, 1)]);   // a count that differs
        Assert.False(x.HasAngles);
        Assert.All(x.Shots, s => Assert.Null(s.Angles));
    }

    [Fact]
    public void A_tar_backup_has_the_strings_but_no_angles()
    {
        var read = ShotMarkerExtras.Read(Tar, new List<string>());
        var gmp = ShotMarkerImport.Read(Tar, new List<string>());
        Assert.Equal(gmp.Count, read.Count);
        Assert.NotEmpty(read);
        Assert.All(read, x => { Assert.False(x.HasAngles); Assert.All(x.Shots, s => Assert.Null(s.Angles)); });
        Assert.Contains(read, x => x.Fit != null);
    }

    [Fact]
    public void A_missing_or_foreign_file_reads_as_no_strings()
    {
        string dir = TestHome.NewFolder("sm-extras");
        var log = new List<string>();
        Assert.Empty(ShotMarkerExtras.Read(Path.Combine(dir, "gone.csv"), log));
        string junk = Path.Combine(dir, "junk.csv");
        File.WriteAllText(junk, "a,b,c\n1,2,3\n\"unclosed,4\n");
        Assert.Empty(ShotMarkerExtras.Read(junk, new List<string>()));
        using var empty = new StringReader("");
        Assert.Empty(ShotMarkerExtras.CsvStrings(empty));
    }

    // ── the import ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_ShotMarker_export_is_found_by_its_name_or_its_header()
    {
        Assert.Equal(ImportDevice.ShotMarker, MeasureImport.Guess([Tar]));
        Assert.Equal(ImportDevice.ShotMarker, MeasureImport.Guess([Csv]));
        Assert.Contains(MeasureImport.Kinds, k => k.Device == ImportDevice.ShotMarker && k.Extensions.SequenceEqual(["csv", "tar"]));
    }

    [Fact]
    public void The_import_adds_GMPs_ticked_strings_as_charges_and_a_shot_group_tab_each_in_one_undo_step()
    {
        var doc = Doc();
        string before = Xml(doc);
        int groupsBefore = ShotGroups.Sheets(doc).Count;
        var plan = MeasureImport.Read(doc, ImportDevice.ShotMarker, [Tar]);
        Assert.True(plan.CanAdd);

        var strings = ShotMarkerImport.Read(Tar, new List<string>());
        var fp = ShotMarkerImport.DefaultFiringPoint(strings);
        var ticked = strings.Where(s => ShotMarkerImport.Ticked(s, fp)).ToList();
        Assert.Equal(ticked.Count, plan.Rows.Count);
        Assert.Equal(ticked.Count(s => s.Shots.Any(sh => sh.IsImported)), plan.Groups.Count);
        // GMP's charges: its Charge per string, with the load's ladder masses over them all
        var charges = ticked.Select(ShotMarkerImport.Charge).OfType<XElement>().ToList();
        ImportMass.Apply(charges, ImportMass.Masses(doc.Snapshot()));
        Assert.Equal(MeasureImport.Rows(charges).Select(r => (r.Name, r.MassKg, r.Shots)), plan.Rows.Select(r => (r.Name, r.MassKg, r.Shots)));
        Assert.Equal(Xml(Doc()), before);   // reading wrote nothing

        long id = MeasureImport.AddAsNewSheet(doc, plan, "ShotMarker");
        Assert.NotEqual(0, id);
        Assert.Equal(groupsBefore + plan.Groups.Count, ShotGroups.Sheets(doc).Count);
        // each string's note is sized for 12 px text (the size Ogive draws notes at) on a target about
        // 400 px tall, so every line shows
        foreach (var added in ShotGroups.Sheets(doc).Skip(groupsBefore))
            foreach (var note in added.Sheet.Groups.SelectMany(g => g.Notes))
            {
                int lines = note.Text.Split('\n').Length;
                Assert.True(note.H >= 0.6 - 1e-9 || note.H * 400 >= lines * 12 * 1.35 + 8 - 1e-6, $"{lines} lines in {note.H}");
            }
        doc.Undo();
        Assert.Equal(before, Xml(doc));   // one step takes the charges and the group tabs away together

        long sheet = Measurements.NewSheet(doc, "Day");
        string mid = Xml(doc);
        Assert.True(MeasureImport.AddTo(doc, sheet, plan));
        Assert.Equal(groupsBefore + plan.Groups.Count, ShotGroups.Sheets(doc).Count);
        doc.Undo();
        Assert.Equal(mid, Xml(doc));
    }

    [Fact]
    public void A_damaged_ShotMarker_file_is_a_calm_problem()
    {
        string dir = TestHome.NewFolder("sm-import");
        string bad = Path.Combine(dir, "bad.tar");
        File.WriteAllBytes(bad, [1, 2, 3, 4, 5]);
        var doc = Doc();
        var plan = MeasureImport.Read(doc, ImportDevice.ShotMarker, [bad, Path.Combine(dir, "gone.csv")]);
        Assert.False(plan.CanAdd);
        Assert.Equal(2, plan.Files.Count);
        Assert.Empty(plan.Groups);
    }

    /// <summary>A .tar whose string lists its shots as plain objects in its own "shots" array, with no groups and
    /// "sighter": true on the sighters (GMP's reader takes that layout): Ogive's import and its ShotMarker view both
    /// count the three record shots and leave the sighters and the rejected shots out. Made-up numbers.</summary>
    [Fact]
    public void A_tar_with_plain_shots_and_no_groups_imports_its_record_shots()
    {
        JsonObject Shot(long ts, double x, double y, double v, bool sighter, object text, string? error = null)
        {
            var o = new JsonObject { ["ts"] = ts, ["v"] = v, ["x"] = x, ["y"] = y, ["temp"] = 8.5, ["score"] = 4 };
            if (sighter) o["sighter"] = true;
            o["display_text"] = text is int n ? JsonValue.Create(n) : JsonValue.Create((string)text);
            if (error is not null) o["error"] = error;
            return o;
        }
        var body = new JsonObject
        {
            ["name"] = "synthetic-plain", ["ts"] = 1700000000000, ["face_id"] = "X", ["dist"] = 300, ["dist_unit"] = "m",
            ["width"] = 800, ["height"] = 800,
            ["shots"] = new JsonArray(
                Shot(1700000001000, 1.0, 100.0, 640.0, true, "S1"),
                Shot(1700000002000, 10.0, 80.0, 650.0, true, "S2"),
                Shot(1700000003000, -10.0, 90.0, 651.0, false, 1),
                Shot(1700000004000, -20.0, 91.0, 652.0, false, 2),
                Shot(1700000005000, 5.0, 95.0, 653.0, false, 3)),
            ["shots_invalid"] = new JsonArray(
                Shot(1700000000500, -4000.0, -6000.0, 665.0, true, "", "off target"),
                Shot(1700000003500, -3800.0, -5500.0, 674.0, false, "", "off target")),
            ["groups"] = 0,
        };
        string path = Path.Combine(TestHome.NewFolder("sm-plain"), "plain.tar");
        using (var file = File.Create(path))
        using (var writer = new TarWriter(file, TarEntryFormat.Pax))
        {
            using var compressed = new MemoryStream();
            using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                z.Write(Encoding.UTF8.GetBytes(body.ToJsonString()));
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "string-6666666666666.z")
                { DataStream = new MemoryStream(compressed.ToArray()) });
        }

        var plan = MeasureImport.Read(Doc(), ImportDevice.ShotMarker, [path]);
        Assert.True(plan.CanAdd);
        Assert.Equal(3, Assert.Single(plan.Rows).Shots);

        var read = Assert.Single(ShotMarkerExtras.Read(path, new List<string>()));
        Assert.Equal(new[] { 651.0, 652.0, 653.0 }, read.Shots.Select(s => s.VelocityMs));
    }

    // ── the Group statistics view ───────────────────────────────────────────────────────────────────────────────

    static GroupStatsViewModel Open(UnitSet units)
    {
        var vm = new GroupStatsViewModel { SmWork = f => Task.FromResult(f()) };
        vm.Open(units);
        vm.ShowShotMarkerCommand.Execute(null);
        return vm;
    }

    [Fact]
    public async Task The_view_shows_the_line_the_verdict_and_the_angles_of_the_chosen_string()
    {
        var vm = Open(UnitSet.Imperial);
        Assert.True(vm.IsShotMarker);
        Assert.False(vm.ShowsSpread);
        Assert.False(vm.HasSmString);
        await vm.ReadShotMarker(Csv);
        Assert.Equal("", vm.SmProblem);
        Assert.Equal(vm.SmRead.Count, vm.SmStrings.Count);
        Assert.True(vm.HasSmString);
        var x = vm.SmRead[0];
        Assert.Equal(x.Shots.Count, vm.SmLines.Count);
        Assert.Equal(x.Shots.Count, vm.SmChart.Points.Count);
        Assert.Equal(5, vm.SmHeaders.Count);
        Assert.Contains("ft/s", vm.SmHeaders[1]);
        Assert.Contains("in", vm.SmHeaders[2]);
        Assert.Equal(x.Shots[0].VelocityMs / 0.3048, vm.SmChart.Points[0].X, 6);
        Assert.Equal(x.Shots[0].VerticalMm / 25.4, vm.SmChart.Points[0].Y, 9);
        Assert.Contains("2.30", vm.SmLines[0].Yaw);
        Assert.Contains("3.10", vm.SmLines[0].Pitch);
        Assert.NotEqual("", vm.SmAngles);
        Assert.NotEqual("", vm.SmVerdict);
        if (x.Fit is { } f)
        {
            Assert.Contains(Format.Number(ShotMarkerExtras.InchesPer100Fps(f.Slope), 2), vm.SmFit);
            // the drawn line in the shown units is the same line: at the first shot's velocity it gives the fitted height
            var (slope, intercept) = vm.SmChart.Line!.Value;
            double atV = vm.SmChart.Points[0].X;
            Assert.Equal((f.Intercept + f.Slope * x.Shots[0].VelocityMs) / 25.4, intercept + slope * atV, 6);
            Assert.Equal(x.Clear, vm.SmClear);
            if (!x.Clear) Assert.Contains("no clear link", vm.SmVerdict);
            else Assert.Contains("shows a link", vm.SmVerdict);
        }

        // the metric view of the same string
        vm.Open(UnitSet.Metric);
        vm.ShowShotMarkerCommand.Execute(null);
        Assert.Contains("mm", vm.SmHeaders[2]);
        Assert.Equal(x.Shots[0].VerticalMm, vm.SmChart.Points[0].Y, 9);
        if (x.Fit is { } g) Assert.Contains(Format.Number(g.Slope, 2), vm.SmFit);

        // another string
        vm.SmSelected = vm.SmStrings[1];
        Assert.Equal(vm.SmRead[1].Shots.Count, vm.SmLines.Count);
    }

    [Fact]
    public async Task A_tar_says_where_the_angles_are_and_a_foreign_file_says_it_gave_nothing()
    {
        var vm = Open(UnitSet.Metric);
        await vm.ReadShotMarker(Tar);
        Assert.True(vm.HasSmString);
        Assert.Equal("", vm.SmAngles);
        Assert.Equal(Loc.T("GroupStats.SmNoAnglesTar"), vm.SmAngleNote);
        Assert.All(vm.SmLines, l => Assert.Equal("–", l.Yaw));

        string junk = Path.Combine(TestHome.NewFolder("sm-view"), "junk.csv");
        File.WriteAllText(junk, "nothing here\n");
        await vm.ReadShotMarker(junk);
        Assert.False(vm.HasSmString);
        Assert.Equal(Loc.F("GroupStats.SmUnread", "junk.csv"), vm.SmProblem);
        Assert.Empty(vm.SmLines);
    }

    [Fact]
    public void Few_shots_and_a_weak_line_say_no_clear_link_in_words()
    {
        string few = Loc.F("GroupStats.SmFewShots", 5, ShotMarkerExtras.MinShots);
        Assert.Contains(ShotMarkerExtras.MinShots.ToString(), few);
        foreach (var lang in Review170WordsTests.Languages())
            foreach (var k in new[] { "GroupStats.SmFewShots", "GroupStats.SmWeak", "GroupStats.SmNoLine" })
                Assert.False(string.IsNullOrWhiteSpace(lang.Value[k]), lang.Key + " " + k);
    }
}
