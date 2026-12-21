using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ogive.Tests;

/// <summary>The words (part a): the rifle log, workup and range mode counts in the colon form
/// (W1: U4 test walks the three namespaces; this adds the English pins and the typed-count unit it cannot
/// see), "calibers" (E1), the rounds question (E2), the reuse rule that
/// keeps the workup guide's help page word for word with the sheet (W5, W6), the "New workup" button and the help list
/// that make room for the longer languages (W7), and the per-language slips for en, af, cs, da, de, el, es, es-419, fi,
/// fr, hr, hu and it.</summary>
public sealed class Round25WordsATests
{
    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    static readonly Lazy<Dictionary<string, Dictionary<string, string>>> All = new(() =>
        Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f)!,
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!));

    static Dictionary<string, string> L(string lang) => All.Value[lang];

    static string View(params string[] parts) => File.ReadAllText(Path.Combine([LangFolder(), "..", "Features", .. parts]));

    // ── W1: counts in the colon form ─────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Rifles.BarrelsShort", "Barrels: {0}")]
    [InlineData("Rifles.FiredRounds", "Rounds: {0}")]
    [InlineData("Rifles.RoundsWithBefore", "Rounds fired: {0} (before the log: {1})")]
    [InlineData("Workup.ConfirmShots", "Confirmation shots: {0}, no stop rule met.")]
    public void English_counts_read_label_colon_number(string key, string value) => Assert.Equal(value, L("en")[key]);

    /// <summary>Where the colon test stops: the unit beside a typed round count has no placeholder, so it cannot
    /// see it. A Slavic plural must agree with the number (1, 2–4, 5+), so these files abbreviate it instead.</summary>
    [Theory]
    [InlineData("pl", "strz.")]
    [InlineData("cs", "výstř.")]
    [InlineData("sk", "výstr.")]
    [InlineData("hr", "hit.")]
    [InlineData("ru", "выстр.")]
    [InlineData("uk", "постр.")]
    public void The_unit_after_a_typed_round_count_does_not_take_a_plural(string lang, string unit) =>
        Assert.Equal(unit, L(lang)["Rifles.RoundsUnit"]);

    // ── E1, E2: English slips ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void English_spells_calibers_the_American_way()
    {
        var bad = L("en").Where(e => Regex.IsMatch(e.Value, @"\bcalibres?\b", RegexOptions.IgnoreCase)).Select(e => e.Key).ToList();
        Assert.True(bad.Count == 0, string.Join(", ", bad));
        Assert.Contains("calibers", L("en")["Rifles.Bullet"]);
    }

    [Fact]
    public void The_rounds_question_asks_how_many_rounds_were_fired() =>
        Assert.Equal("Enter how many rounds were fired.", L("en")["Rifles.RoundsNeeded"]);

    // ── W5, W6: the workup guide's help page repeats the sheet word for word ──────────────────────────────────────

    /// <summary>The help page on the workup guide quotes the sheet's own sentences, so a fix to one is a fix to both:
    /// in every language each of these keys sits inside Guide.workup.Body exactly as the sheet shows it.</summary>
    [Theory]
    [InlineData("Workup.Intro")]
    [InlineData("Workup.RulesIntro")]
    [InlineData("Workup.PickIntro")]
    [InlineData("RangeMode.Opened")]
    [InlineData("Workup.NotAdvice")]
    public void The_workup_help_page_quotes_the_sheet_word_for_word(string key)
    {
        var bad = All.Value.Where(l => !l.Value["Guide.workup.Body"].Contains(l.Value[key], StringComparison.Ordinal))
            .Select(l => l.Key).OrderBy(x => x).ToList();
        Assert.True(bad.Count == 0, $"{key} is not in Guide.workup.Body in: {string.Join(", ", bad)}");
    }

    /// <summary>Range mode's "landed" line names the Undo button by the word the shell's own Undo uses.</summary>
    [Fact]
    public void Range_mode_names_Undo_as_the_shell_does()
    {
        var bad = All.Value.Where(l => !l.Value["Workup.RangeLanded"].Contains(l.Value["Shell.Undo"], StringComparison.Ordinal))
            .Select(l => l.Key).ToList();
        Assert.True(bad.Count == 0, string.Join(", ", bad));
    }

    // ── W7: room for the longer languages ───────────────────────────────────────────────────────────────────────

    /// <summary>"Nouvelle mise au point" and six more ran past the workup list's 210 px column: the button's words now
    /// wrap (a grid that passes its width on, not a horizontal panel that never wraps).</summary>
    [Fact]
    public void The_New_workup_button_wraps_its_words()
    {
        string x = View("Workup", "WorkupView.axaml");
        var label = Regex.Match(x, @"<TextBlock[^>]*Text=""\{l:T Workup\.New\}""[^>]*/>");
        Assert.True(label.Success, "the New workup label");
        Assert.Contains(@"TextWrapping=""Wrap""", label.Value);
        int at = label.Index;
        int grid = x.LastIndexOf("<Grid", at, StringComparison.Ordinal);
        int stack = x.LastIndexOf("<StackPanel", at, StringComparison.Ordinal);
        Assert.True(grid > stack, "the label sits in a grid, not a horizontal panel");
    }

    /// <summary>In Japanese the help page titles made the list taller than the card: the list scrolls now.</summary>
    [Fact]
    public void The_help_page_list_scrolls()
    {
        string x = View("Learn", "LearnView.axaml");
        int scroll = x.IndexOf(@"x:Name=""PageListScroll""", StringComparison.Ordinal);
        Assert.True(scroll > 0, "the help list's scroller");
        int page = x.IndexOf(@"x:Name=""PageScroll""", StringComparison.Ordinal);
        Assert.True(page > scroll && x.IndexOf("</ScrollViewer>", scroll, StringComparison.Ordinal) < page, "the list closes before the page");
    }

    // ── the per-language findings (en, af, cs, da, de, el, es, es-419, fi, fr, hr, hu, it) ─────────────────────────

    static readonly string[] LandsKeys = ["Rifles.Intro", "Guide.rifles.Body", "Rifles.NoLands", "Rifles.LandsOne", "Rifles.LandsLonger",
        "Rifles.LandsShorter", "Rifles.Kind.lands", "Rifles.LandsTip", "Rifles.LengthNeeded", "Rifles.LandsCaps", "Rifles.LandsCaption",
        "Rifles.LandsChartEmpty", "Rifles.LandsSpoken"];

    static readonly string[] EjectorKeys = ["Workup.Reason.Ejector", "Workup.RuleEjector", "Workup.EjectorMarks", "Workup.ShotEjectorCaps",
        "Workup.ShotEjector", "RangeMode.EjectorCaps", "RangeMode.EjectorTap"];

    /// <summary>The important findings, each kept from coming back: a word that named the wrong thing (the grooves or
    /// the rifling for the lands, the extractor for the ejector, the ogive for the bullet, a load for a charge, "theft"
    /// for wear, a picnic for a range day) is not in the keys it was in. No key list means anywhere in the file.</summary>
    [Theory]
    [InlineData("af", null, "(?i)rifling")]                                    // Lands are "velde", rifling "groewe"
    [InlineData("da", "lands", "(?i)trækkene")]                                // "trækkene" are the grooves (TwistTip keeps it)
    [InlineData("de", "lands", "(?i)züge")]                                    // "Züge" are the grooves (TwistTip keeps it)
    [InlineData("hu", null, "(?i)golyóütköz")]                                 // A bullet trap, not the lands
    [InlineData("hu", null, "(?i)toroklop")]                                   // "throat theft"
    [InlineData("it", "ejector", "(?i)estrattore")]                            // The extractor
    [InlineData("el", "ejector", "(?i)εξολκ")]                                 // The extractor
    [InlineData("el", null, "σημαίνεται|(?<!επι)σημασμένο")]                   // "flags" the step
    [InlineData("fr", "Workup.Checked", "ogive")]                              // The bullet maker
    [InlineData("it", "Workup.Checked", "ogiva")]                              // The bullet maker
    [InlineData("fi", "RangeMode.NoSteps", "latauksia")]                       // Charges, not loads
    [InlineData("hr", "RangeMode.NoSteps", "nijedno punjenje")]                // Charges, not loads
    [InlineData("de", "Guide.yourdata.Body", "Explorer-Läufe")]                // Runs, not barrels
    [InlineData("de", "Win.Run.MonteCarlo", "(?<!Durch)[Ll]auf ist")]
    [InlineData("fi", "Guide.yourdata.Body", "pitää siitä")]                   // What Ogive keeps, not likes
    [InlineData("es", null, "(?i)d[ií]as? de campo")]                          // A range day is "día de tiro"
    [InlineData("af", "Rifles.RoundsNeeded", "het nodig")]                     // The broken question
    [InlineData("af", "Workup.RuleModelTip", "stap se lading")]                // The step's charge
    [InlineData("de", "Workup.RuleModelTip", "Ladung der Stufe")]              // The step's charge
    [InlineData("el", "Workup.RuleModelTip", "γόμωση στη γόμωση")]             // The step's charge
    public void A_wrong_word_the_audit_found_does_not_come_back(string lang, string? keys, string pattern)
    {
        var s = L(lang);
        IEnumerable<string> ks = keys switch { null => s.Keys, "lands" => LandsKeys, "ejector" => EjectorKeys, _ => [keys] };
        var bad = ks.Where(k => Regex.IsMatch(s[k], pattern)).Select(k => $"{k}: {s[k]}").ToList();
        Assert.True(bad.Count == 0, $"{lang} /{pattern}/:\n" + string.Join("\n", bad));
    }

    /// <summary>The charge column is the charge word, not the load word it stood beside.</summary>
    [Theory]
    [InlineData("de", "PULVERMASSE", "Ladung")]
    [InlineData("af", "KRUITLADING", "lading")]
    public void The_charge_column_is_not_named_the_load(string lang, string charge, string load)
    {
        Assert.Equal(charge, L(lang)["Workup.ColCharge"]);
        Assert.NotEqual(load.ToUpperInvariant(), L(lang)["Workup.ColCharge"]);
        Assert.Contains(load.ToUpperInvariant(), L(lang)["Workup.ColMeasured"]);   // the measured column beside it stays "in the load"
    }

    /// <summary>W7: the chart titles the audit found cut are its shorter forms (fit-checked by the shots tool).</summary>
    [Theory]
    [InlineData("el", "Rifles.LandsCaps", "ΑΠΟΣΤΑΣΗ ΑΠΟ ΤΑ ΠΕΔΙΑ ΑΝΑ ΒΟΛΕΣ")]
    [InlineData("hu", "Rifles.LandsCaps", "TÁVOLSÁG A MEZŐKIG LÖVÉSSZÁM SZERINT")]
    [InlineData("fr", "Rifles.LandsCaps", "DISTANCE AUX CLOISONS PAR COUPS")]
    [InlineData("es", "Rifles.LandsCaps", "DISTANCIA AL ESTRIADO POR DISPAROS")]
    [InlineData("es-419", "Rifles.LandsCaps", "DISTANCIA AL ESTRIADO POR DISPAROS")]
    [InlineData("it", "Rifles.LandsCaps", "DISTANZA DAI PIENI PER COLPI")]
    [InlineData("it", "Rifles.PressureCaps", "PRESSIONE DI STAZIONE")]
    [InlineData("pl", "Rifles.AirTempCaps", "TEMP. POWIETRZA")]
    [InlineData("el", "RangeMode.NotSavedMark", "αναποθήκευτη")]
    [InlineData("it", "RangeMode.NotSavedMark", "non salvato")]
    [InlineData("ro", "RangeMode.NotSavedMark", "nesalvat")]
    // German range mode ran past its buttons on these two (the coordinator's fit run): the short forms
    [InlineData("de", "RangeMode.NotSavedMark", "ungespeichert")]
    [InlineData("de", "Workup.Primer.pierced", "gelocht")]
    [InlineData("de", "Workup.Rule.Pierced", "gelocht")]
    // and at 1366 x 768 (this part's fit run): the fr mark and the el flattened primer
    [InlineData("fr", "RangeMode.NotSavedMark", "non enregistré")]
    [InlineData("el", "Workup.Primer.flattened", "πλατυσμένο")]
    [InlineData("it", "Workup.Bolt.sticky", "rigido")]
    public void The_cut_titles_use_the_shorter_words(string lang, string key, string value) => Assert.Equal(value, L(lang)[key]);
}
