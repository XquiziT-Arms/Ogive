using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;

namespace Ogive.Tests;

/// <summary>Fixes for "Predicted and measured": predictions go when the sheet closes, two sheets of the
/// same title keep their own picks, a re-pick keeps the record's unknown fields, one-shot strings are left out of the
/// runs, a dropped pick is said, and the plural and seed words of the language files.</summary>
public sealed partial class Round15MeasuredTests
{
    static readonly double[] Five = [800, 805, 810, 795, 802];

    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    static Dictionary<string, Dictionary<string, string>> Languages() =>
        Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f)!,
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);

    // ── M1: predictions after a close ──

    [Fact]
    public async Task Predictions_go_when_the_sheet_closes_so_a_load_changed_meanwhile_never_shows_old_ones()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, Five), (41 * Gr, Five)));
        var m = sheet.M;
        await m.Compare();
        Assert.True(m.HasResult);
        Assert.All(m.Rows, r => Assert.True(r.HasPrediction));
        sheet.Vm.Close();
        double barrel = LoadEdit.GetBase(sheet.Load.Doc, Fields.BarrelLength);
        LoadEdit.SetBase(sheet.Load.Doc, Fields.BarrelLength, barrel - 0.0508);
        sheet.Vm.Open(UnitSet.Metric);
        Assert.False(m.HasResult);
        Assert.Equal("", m.EsNote);
        Assert.All(m.Rows, r =>
        {
            Assert.False(r.HasPrediction);
            Assert.Null(r.Verdict);
            Assert.Equal("", r.VerdictText);
        });
        Assert.True(m.CanCompare);
    }

    // ── S8: two sheets with one title ──

    static LoadSession TwoLadders(double massKg)
    {
        var s = OpenCopy(GmpLoads.Examples[0]);
        for (int i = 0; i < 2; i++)
        {
            long id = Measurements.NewSheet(s.Doc, "Ladder");
            int c = Measurements.AddCharge(s.Doc, id);
            Assert.True(Measurements.SetChargeMass(s.Doc, id, c, massKg));
            Assert.True(Measurements.AddShots(s.Doc, id, c, Five.Select(v => (v + i, (double?)null)).ToList()));
        }
        return s;
    }

    [Fact]
    public void Two_sheets_with_the_same_title_keep_their_own_picks_and_an_old_record_is_the_first_sheets()
    {
        double mass = 40 * Gr;
        RangeDay? cold = null;
        using var sheet = new Sheet(TwoLadders(mass), before: s => s.Days(cold = Day(s.Link, "2026-12-01", -10)));
        Assert.Equal([0, 1], sheet.M.Rows.Select(r => r.String.TitleIndex));
        sheet.M.Rows[1].DayPick = sheet.M.Rows[1].DayChoices.Single(c => c.Id == cold!.Id);
        sheet.Reopen();
        var rows = sheet.M.Rows;
        Assert.Null(rows[0].TempC);
        Assert.NotEqual(cold!.Id, rows[0].DayPick!.Id);
        Assert.Equal(-10, rows[1].TempC);
        Assert.Equal(cold.Id, rows[1].DayPick!.Id);
        var f = SideStore.ReadOne(StringDays.Kind, sheet.Store.PathOf(StringDays.Name))!;
        Assert.Equal("", StringDays.PickOf(f, sheet.Link, "Ladder", 0, 0, mass));
        Assert.Equal(cold.Id, StringDays.PickOf(f, sheet.Link, "Ladder", 1, 0, mass));

        // a record written without the index (before it was kept) is the first sheet of that title
        using var old = new Sheet(TwoLadders(mass), before: s =>
        {
            s.Days(cold = Day(s.Link, "2026-12-01", -10));
            WriteStringDays(s, new JsonObject { ["sheet"] = "Ladder", ["charge"] = 0, ["massKg"] = mass, ["day"] = cold.Id });
        });
        Assert.Equal(-10, old.M.Rows[0].TempC);
        Assert.Null(old.M.Rows[1].TempC);
    }

    /// <summary>Writes string-days.json by hand, as another (older or later) Ogive would: one load, these strings.</summary>
    static void WriteStringDays(Sheet s, params JsonObject[] strings) =>
        File.WriteAllText(s.Store.PathOf(StringDays.Name), new JsonObject
        {
            ["schema"] = StringDays.Schema,
            ["loads"] = new JsonArray(new JsonObject { ["load"] = JsonSerializer.SerializeToNode(s.Link, SideStore.Json), ["strings"] = new JsonArray(strings) }),
        }.ToJsonString());

    // ── S9: a re-pick keeps the record ──

    [Fact]
    public void A_re_pick_changes_the_record_in_place_and_keeps_its_unknown_fields()
    {
        double mass = 40 * Gr;
        RangeDay? a = null, b = null;
        using var sheet = new Sheet(WithStrings((mass, Five)), before: s =>
        {
            s.Days(a = Day(s.Link, "2026-11-01", 20), b = Day(s.Link, "2026-12-01", -10));
            // a later Ogive wrote a field this one does not know
            WriteStringDays(s, new JsonObject { ["sheet"] = "Ladder", ["charge"] = 0, ["massKg"] = mass, ["day"] = a.Id, ["future"] = 7 });
        });
        string file = sheet.Store.PathOf(StringDays.Name);
        Assert.Equal(a!.Id, sheet.M.Rows[0].DayPick!.Id);
        sheet.M.Rows[0].DayPick = sheet.M.Rows[0].DayChoices.Single(c => c.Id == b!.Id);
        var str = Assert.Single(JsonNode.Parse(File.ReadAllText(file))!["loads"]![0]!["strings"]!.AsArray())!;
        Assert.Equal(b!.Id, (string)str["day"]!);
        Assert.Equal(7, (int)str["future"]!);
        Assert.Empty(sheet.Problems);
    }

    // ── N16: one-shot strings, the pick menu, a dropped pick ──

    [Fact]
    public async Task A_one_shot_string_is_left_out_of_the_runs()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, [800]), (41 * Gr, Five)));
        var m = sheet.M;
        Assert.True(m.CanCompare);
        Assert.Equal("", m.CompareNote);
        var gate = new TaskCompletionSource();
        m.RunWork = async work => { await gate.Task; return work(); };
        var run = m.Compare();
        // one Monte Carlo (200 samples), for the 5-shot string only
        Assert.Equal(Loc.F("Spreads.Progress", Format.Number(0, 0), Format.Number(200, 0)), m.ProgressText);
        gate.SetResult();
        await run;
        var one = m.Rows.Single(r => r.String.Spread.Shots == 1);
        var five = m.Rows.Single(r => r.String.Spread.Shots == 5);
        Assert.False(one.HasPrediction);
        Assert.Equal("", one.VerdictText);
        Assert.True(five.HasPrediction);
        string Count(SdVerdict v) => five.Verdict == v ? "1" : "0";
        Assert.Equal(Loc.F("Spreads.Measured.Spoken", "1", Count(SdVerdict.Inside), Count(SdVerdict.MeasuredBigger), Count(SdVerdict.PredictedBigger)), sheet.Said[^1]);

        // with only one-shot strings there is nothing to compare, and the note says why
        using var ones = new Sheet(WithStrings((40 * Gr, [800]), (41 * Gr, [805])));
        Assert.True(ones.M.HasStrings);
        Assert.False(ones.M.CanCompare);
        Assert.Equal(Loc.T("Spreads.Measured.OnlyOneShot"), ones.M.CompareNote);
    }

    [Fact]
    public async Task A_change_that_stops_a_comparison_gives_the_day_menus_back_at_once()
    {
        using var sheet = new Sheet(WithStrings((40 * Gr, Five), (41 * Gr, Five)));
        var m = sheet.M;
        Assert.All(m.Rows, r => Assert.True(r.CanPick));
        var gate = new TaskCompletionSource();
        m.RunWork = async work => { await gate.Task; return work(); };
        var run = m.Compare();
        Assert.All(m.Rows, r => Assert.False(r.CanPick));
        sheet.Vm.Rows.Single(r => r.Input == McInput.Charge).SdText = "0.03";
        Assert.True(sheet.Vm.Commit());
        Assert.False(m.Running);
        Assert.All(m.Rows, r => Assert.True(r.CanPick));
        gate.SetResult();
        await run;
    }

    [Fact]
    public void Each_day_menu_is_named_with_its_rows_title()
    {
        using var sheet = new Sheet(TwoLadders(40 * Gr));
        foreach (var row in sheet.M.Rows)
        {
            Assert.False(string.IsNullOrEmpty(row.Title));
            Assert.Equal(Loc.F("Spreads.Measured.DayPickFor", row.Title), row.DayPickName);
            Assert.Contains(row.Title, row.DayPickName, StringComparison.Ordinal);
        }
        string axaml = File.ReadAllText(Path.Combine(LangFolder(), "..", "Features", "Spreads", "MeasuredView.axaml"));
        Assert.Contains("AutomationProperties.Name=\"{Binding DayPickName}\"", axaml, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pick_that_can_no_longer_be_used_is_said()
    {
        double mass = 40 * Gr;
        RangeDay? cold = null;
        using var sheet = new Sheet(WithStrings((mass, Five)), before: s => s.Days(cold = Day(s.Link, "2026-12-01", -10)));
        string gone = Loc.F("Spreads.Measured.PickGone", T(RangeDays.PowderMinC), T(RangeDays.PowderMaxC));
        Assert.DoesNotContain(gone, sheet.M.Rows[0].DayText, StringComparison.Ordinal);
        sheet.M.Rows[0].DayPick = sheet.M.Rows[0].DayChoices.Single(c => c.Id == cold!.Id);
        sheet.Reopen();
        Assert.DoesNotContain(gone, sheet.M.Rows[0].DayText, StringComparison.Ordinal);

        // its powder temperature outside what the range days keep
        Assert.True(RangeDays.Open(sheet.Store).Change(f => f.Days.Single().AmmoTempC = RangeDays.PowderMaxC + 10));
        sheet.Reopen();
        var row = Assert.Single(sheet.M.Rows);
        Assert.Null(row.TempC);
        Assert.EndsWith(" " + gone, row.DayText, StringComparison.Ordinal);

        // the day deleted
        Assert.True(RangeDays.Open(sheet.Store).Change(f => f.Days.Clear()));
        sheet.Reopen();
        row = Assert.Single(sheet.M.Rows);
        Assert.Null(row.TempC);
        Assert.Equal(Loc.F("Spreads.Measured.NoDay", T(OwnTemp(sheet.Load))) + " " + gone, row.DayText);
    }

    // ── S10, N17: the language files ──

    [Fact]
    public void Few_shots_reads_with_any_count_in_the_slavic_languages()
    {
        // these languages say a plural that changes with the number; the count goes in brackets after a word that fits all
        var all = Languages();
        foreach (var lang in new[] { "ru", "uk", "pl", "cs", "sk", "sl", "hr" })
        {
            string v = all[lang]["Spreads.Measured.FewShots"];
            Assert.Contains("({0})", v, StringComparison.Ordinal);
            Assert.DoesNotMatch(new Regex(@"\{0\}\s*\p{L}"), v);
            Assert.False(Regex.IsMatch(v.Split("({0})")[0], @"\d"), $"{lang}: {v}");
        }
    }

    [Fact]
    public void The_seed_is_one_word_on_the_spreads_sheet_and_the_range_plan()
    {
        var all = Languages();
        Assert.Equal(27, all.Count);
        foreach (var (lang, keys) in all)
            Assert.True(keys["Spreads.Seed"] == keys["Plan.Seed"], $"{lang}: Spreads.Seed \"{keys["Spreads.Seed"]}\", Plan.Seed \"{keys["Plan.Seed"]}\"");
    }

    [Fact]
    public void No_spreads_line_in_hungarian_or_norwegian_keeps_the_old_seed_word()
    {
        var all = Languages();
        foreach (var (lang, old) in new[] { ("hu", "kezdőérték"), ("nb", "seed") })
            foreach (var (key, value) in all[lang])
                if (key.StartsWith("Spreads.", StringComparison.Ordinal))
                    Assert.False(value.Contains(old, StringComparison.OrdinalIgnoreCase), $"{lang} {key}: {value}");
    }
}
