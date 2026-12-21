using System.Text.RegularExpressions;
using Xunit;

namespace Ogive.Tests;

/// <summary>The fixes of the 13.0 words audit (W1, W2, W5, W7, W8, E1), the walkthroughs' text lines and privacy's P4,
/// in all 27 language files.</summary>
public sealed class Round76WordsTests
{
    static Dictionary<string, Dictionary<string, string>> All => Review170WordsTests.Languages();

    static readonly string[] Translations = ["af", "cs", "da", "de", "el", "es", "es-419", "fi", "fr", "hr", "hu", "it", "ja",
        "ko", "nb", "nl", "pl", "pt", "pt-br", "ro", "ru", "sk", "sl", "sv", "uk", "zh"];

    // ── every file ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every file keeps exactly en.json's keys, and every value keeps English's placeholders.</summary>
    [Fact]
    public void Every_file_has_en_keys_and_en_placeholders()
    {
        var en = All["en"];
        Assert.Equal(27, All.Count);
        static string Ph(string v) => string.Join(",", Regex.Matches(v, @"\{\d+\}").Select(m => m.Value).Order(StringComparer.Ordinal));
        var bad = new List<string>();
        foreach (var (lang, s) in All)
        {
            if (!s.Keys.Where(k => !k.StartsWith("Guide.tribute.")).ToHashSet().SetEquals(en.Keys.Where(k => !k.StartsWith("Guide.tribute.")))) bad.Add($"{lang}: key set differs ({s.Count} against {en.Count})");
            foreach (var (k, v) in en)
                if (s.TryGetValue(k, out var t) && Ph(t) != Ph(v)) bad.Add($"{lang} {k}: {t}");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── W1: the load ratio ───────────────────────────────────────────────────────────────────────────────────────

    static readonly string[] RatioKeys = ["Lessons.CaseFill", "Lessons.fill.Title", "Lessons.fill.Body", "Lessons.fill.Look",
        "Lessons.seating.Look", "Trust.Compressed.No", "Trust.Compressed.Yes", "Trust.Compressed.TooHigh"];

    /// <summary>The old "case fill" word of each file (any form of it), from an earlier version.</summary>
    static readonly Dictionary<string, string> OldFill = new()
    {
        ["af"] = @"dopvulling", ["cs"] = @"plněn\w* nábojnic", ["da"] = @"hylsterfyld", ["de"] = @"hülsenfüll",
        ["el"] = @"πλήρωσ\w* (του )?κάλυκα", ["es"] = @"llenado de la vaina", ["es-419"] = @"llenado de la vaina",
        ["fi"] = @"hylsyn täyt", ["fr"] = @"remplissage de l.étui", ["hr"] = @"popunjenost\w* čahur",
        ["hu"] = @"hüvely\w* töltöttség", ["it"] = @"riempimento del bossolo", ["ja"] = @"ケース充填", ["ko"] = @"탄피 충전",
        ["nb"] = @"hylsefyll", ["nl"] = @"hulsvulling", ["pl"] = @"wypełnieni\w* łusk",
        ["pt"] = @"enchimento do estojo", ["pt-br"] = @"enchimento do estojo", ["ro"] = @"umpler\w* tubului",
        ["ru"] = @"заполнени\w* гильз", ["sk"] = @"plneni\w* nábojnic", ["sl"] = @"polnjenj\w* tulc",
        ["sv"] = @"hylsfyll", ["uk"] = @"заповненн\w* гільз", ["zh"] = @"弹壳填充",
    };

    /// <summary>The file's own Gloss.loadratio.Term, or the stem every key holds where the grammar inflects it.</summary>
    static readonly Dictionary<string, string> RatioStem = new()
    {
        ["af"] = "ladingsverhouding", ["cs"] = "poměr", ["da"] = "fyldningsgrad", ["de"] = "ladeverhältnis",
        ["el"] = "πλήρωσης", ["es"] = "relación de llenado", ["es-419"] = "relación de llenado", ["fi"] = "täyttösuh",
        ["fr"] = "rapport de chargement", ["hr"] = "punjenja", ["hu"] = "töltési arány", ["it"] = "rapporto di carico",
        ["ja"] = "装填率", ["ko"] = "충전율", ["nb"] = "ladeforhold", ["nl"] = "laadratio", ["pl"] = "współczynnik",
        ["pt"] = "relação de carga", ["pt-br"] = "razão de carga", ["ro"] = "de încărcare", ["ru"] = "коэффициент",
        ["sk"] = "pomer nálože", ["sl"] = "razmerj", ["sv"] = "laddningsförhållande", ["uk"] = "коефіцієнт",
        ["zh"] = "装填比",
    };

    /// <summary>W1: the late merge turned English "Case fill" into "Load ratio" in eight keys and left the translations;
    /// each now says its file's own load-ratio word, and none keeps the old fill word.</summary>
    [Fact]
    public void The_load_ratio_keys_use_each_files_own_load_ratio_word()
    {
        var bad = new List<string>();
        foreach (string lang in Translations)
        {
            var s = All[lang];
            Assert.Contains(RatioStem[lang], s["Gloss.loadratio.Term"], StringComparison.OrdinalIgnoreCase);
            foreach (string k in RatioKeys)
            {
                if (Regex.IsMatch(s[k], OldFill[lang], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) bad.Add($"{lang} {k} keeps the fill word: {s[k]}");
                if (!s[k].Contains(RatioStem[lang], StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k} lacks \"{RatioStem[lang]}\": {s[k]}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── W2: counts ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The count lines the audit found in "{0} noun" form (and the few more a script found beside them).</summary>
    static readonly string[] CountKeys =
    [
        "Lots.Shots", "Lots.OffsetLine", "Lots.ResultOffset", "Lots.OtherInLoad", "Lots.ChartName",
        "Paper.Labels.PerSheet", "Paper.Labels.FormatNote", "Paper.Report.Strings", "Paper.Binder.Skipped",
        "Insights.ThinRule", "RangeHands.StatsLine", "RangeHands.Full", "GroupStats.GroupTitle",
        "GroupStats.TogetherTitle", "GroupStats.ShotsInGroups", "GroupStats.LeftOut", "GroupStats.SizeSetup",
        "GroupStats.SizeSpoken", "GroupStats.SheetTitle", "GroupStats.LadderSpoken", "GroupStats.ChartSpoken",
        "GroupStats.LadderPooled", "Equip.Scale.DaysAgo", "Equip.Scale.LastChecked", "Equip.Scale.DriftRange",
        "Equip.Throw.Count", "Equip.Throw.CostHeader", "Equip.Chrono.Shots", "Equip.Upkeep.Left",
        "Equip.Upkeep.Since", "Weather.Truncated", "Weather.Thinned", "Optics.TestDetail", "Optics.Turrets",
        "Optics.ShiftUp", "Optics.ShiftUpClicks", "Optics.ShiftUpAngle", "Optics.ShiftRight",
        "Optics.ShiftRightClicks", "Optics.ShiftRightAngle", "Cost.ForRounds", "Cost.How.BrassFired",
        "Suppressor.RoundsShort", "Suppressor.RoundsThrough", "Suppressor.SinceCleaned", "Suppressor.ReminderAt",
        "Suppressor.ReminderDue", "Suppressor.RoundsN", "Suppressor.RoundsTagged", "Suppressor.ShotsN",
        "Suppressor.HitsN", "Suppressor.RoundsAdded", "Suppressor.Counts", "Season.Spent", "Season.MatchCost",
        "Season.StringsIntro", "Season.StringsNone", "Season.GroupsIntro",
    ];

    /// <summary>W2: each of these is now "label: {0}" in English, so the extended Wave36 count test covers it, and no
    /// language puts a noun after its count.</summary>
    [Fact]
    public void The_round_41_to_75_count_lines_are_in_the_colon_form_in_every_language()
    {
        var bad = new List<string>();
        foreach (string k in CountKeys)
        {
            var at = Wave36IntegTests.CountPlaceholders(All["en"][k]);
            if (at.Count == 0) { bad.Add($"en {k} is not in the colon form: {All["en"][k]}"); continue; }
            foreach (var (lang, s) in All)
                foreach (var hit in Review170WordsTests.CountNouns(k, s[k]))
                    if (at.Contains(hit[1])) bad.Add($"{lang} {k}: {hit}");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── W5: the lands ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The stem of each file's word for the lands, as the Bullets sheet uses it. El, fr, it,
    /// pt and ro now say the Rifles sheet's precise word everywhere (πεδία, cloisons, pieni, cheios, câmpuri), not the
    /// rifling (ράβδωση, champs, rigatura, raiado, ghinturi).</summary>
    static readonly Dictionary<string, string> Lands = new()
    {
        ["af"] = "velde", ["cs"] = "pol", ["da"] = "felterne", ["de"] = "Felder", ["el"] = "πεδί",
        ["es"] = "estriado", ["es-419"] = "estriado", ["fi"] = "vetoihin", ["fr"] = "cloisons", ["hr"] = "polj",
        ["hu"] = "mező", ["it"] = "pieni", ["ja"] = "ランド", ["ko"] = "랜드", ["nb"] = "rifling", ["nl"] = "velde",
        ["pl"] = "gwint", ["pt"] = "cheios", ["pt-br"] = "raias", ["ro"] = "câmp", ["ru"] = "нарез", ["sk"] = "pol",
        ["sl"] = "polj", ["sv"] = "räffling", ["uk"] = "наріз", ["zh"] = "膛线",
    };

    /// <summary>W5: the typo check names the lands with the Bullets sheet's word (nb said "trådene", the threads).</summary>
    [Fact]
    public void The_typo_check_names_the_lands_as_the_bullets_sheet_does()
    {
        var bad = new List<string>();
        foreach (var (lang, stem) in Lands)
            foreach (string k in new[] { "Typo.Kind.lands", "Typo.Why.Lands", "Bullets.Jump", "Bullets.NoLands" })
                if (!All[lang][k].Contains(stem, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k} lacks \"{stem}\": {All[lang][k]}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── W7, W8 ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>W7: {2} is the temperature span and {3} its unit; ja, ko and zh had the unit alone as the amount and the
    /// span as a count of shots.</summary>
    [Theory]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("zh")]
    public void The_thin_rule_writes_the_temperature_span_with_its_unit(string lang)
    {
        string v = All[lang]["Insights.ThinRule"];
        Assert.Matches(@"\{2\}[  ]?\{3\}", v);
    }

    /// <summary>W8: es-419 "Agregir/agregido" is not Spanish; pt-br ran "dos seus" and "todo o seu" together.</summary>
    [Fact]
    public void No_made_up_or_run_together_words_in_es_419_and_pt_br()
    {
        var bad = All["es-419"].Where(e => e.Value.Contains("agregi", StringComparison.OrdinalIgnoreCase)).Select(e => $"es-419 {e.Key}: {e.Value}")
            .Concat(All["pt-br"].Where(e => e.Value.Contains("dseu", StringComparison.OrdinalIgnoreCase) || e.Value.Contains("todseu", StringComparison.OrdinalIgnoreCase))
                .Select(e => $"pt-br {e.Key}: {e.Value}")).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── The English ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_english_lines_say_what_the_audits_asked()
    {
        var en = All["en"];
        Assert.Contains("Gordon's model", en["Second.Detail"], StringComparison.Ordinal);       // E1, shortened
        Assert.Contains("at the first pressure sign, stop and do not fire", en["Checklists.Starter.Bench3"], StringComparison.Ordinal);   // WN3
        Assert.Equal(2, Regex.Matches(en["Guide.yourdata.Body"], Regex.Escape("every record Ogive keeps beside")).Count);  // WN4
        Assert.Contains("(the profile in use)", en["Guide.yourdata.Body"], StringComparison.Ordinal);
        Assert.Contains("Open a load, which takes several files at once", en["MoveIn.Skip.LoadsGordons"], StringComparison.Ordinal);
        Assert.DoesNotContain("look in their folder", en["MoveIn.Skip.LoadsGordons"], StringComparison.Ordinal);
        Assert.EndsWith("save, print or copy it, or open a link.", en["Privacy.NoNetwork"], StringComparison.Ordinal);  // P4
    }

    /// <summary>E1: every file names Gordon's in the second opinion's line.</summary>
    [Fact]
    public void Every_file_names_gordons_in_the_second_opinion_line()
    {
        foreach (var (lang, s) in All)
            Assert.True(s["Second.Detail"].Contains("Gordon's", StringComparison.Ordinal), $"{lang}: {s["Second.Detail"]}");
    }
}
