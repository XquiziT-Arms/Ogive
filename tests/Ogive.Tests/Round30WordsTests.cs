using System.Text.Json;
using System.Text.RegularExpressions;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>The 3.4 sheets' words in all 27 files. One word per idea
/// in each file (case capacity, headspace, load ratio, the burnout point, quote marks, register), the important fixes
/// (W1 charge, da-1, fr-1, it-1, hu-1), E1/E2 and the per-language minors stay fixed. The fit check's two word checks
/// (F2) are tested in Ogive.UiTests (Round30FitWordsUiTests).</summary>
public sealed class Round30WordsTests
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

    static string T(string lang, string key) => All.Value[lang][key];

    static void Report(List<string> bad) => Assert.True(bad.Count == 0, string.Join("\n", bad));

    // ── the important ones ───────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("fi", "Yours.PanelCharge", "Panoksen liukusäädin")]
    [InlineData("cs", "Yours.PanelCharge", "Posuvník navážky")]
    [InlineData("hu", "Yours.PanelCharge", "Lőporadag-csúszka")]
    [InlineData("ru", "Yours.PanelCharge", "Ползунок навески")]
    [InlineData("da", "Yours.Change", "Ændr")]
    [InlineData("da", "Yours.ChangeKeysOf", "Ændr tasterne for {0}")]
    [InlineData("fr", "Yours.CanvasTitle", "L'atelier")]
    [InlineData("it", "Yours.CanvasTitle", "L'area di lavoro")]
    [InlineData("hu", "Batch.Formula.UnknownName", "Nincs {0} nevű eredmény vagy bemenet.")]
    [InlineData("hu", "Batch.Csv.UnknownColumn", "Nincs {0} nevű bemenet.")]
    public void The_important_words_are_fixed(string lang, string key, string text) => Assert.Equal(text, T(lang, key));

    [Fact]
    public void The_charge_is_never_the_load_and_the_load_never_the_cartridge_in_make_it_yours()
    {
        // W1: cs/sk Yours.Intro "changes nothing in your loads" used the charge (náplň) and the cartridge (náboj)
        Assert.Contains("laboracích", T("cs", "Yours.Intro"));
        Assert.DoesNotContain("náplních", T("cs", "Yours.Intro"));
        Assert.Contains("náložiach", T("sk", "Yours.Intro"));
        Assert.DoesNotContain("nábojoch", T("sk", "Yours.Intro"));
    }

    [Fact]
    public void Danish_never_tells_the_user_to_press_shift_to_change_keys()
    {
        Assert.StartsWith("Tryk på Ændr,", T("da", "Yours.KeysNote"));
        foreach (var k in new[] { "Yours.Change", "Yours.ChangeKeysOf", "Yours.KeysNote" }) Assert.DoesNotContain("Skift", T("da", k));
    }

    [Theory]
    [InlineData("fr", "canevas", "atelier")]
    [InlineData("it", "canvas", "area di lavoro")]
    public void The_canvas_has_the_tabs_one_name_in_french_and_italian(string lang, string old, string word)
    {
        var bad = new List<string>();
        foreach (var k in new[] { "Yours.CanvasTitle", "Yours.TodaysLook", "Yours.TodaysLookBack", "Yours.OneTileStays", "Yours.LayoutsNote", "Yours.ShowTileDetail" })
        {
            if (T(lang, k).Contains(old, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k}: {old}");
            if (!T(lang, k).Contains(word, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k}: no {word}");
        }
        Assert.Contains(word, T(lang, "Shell.Canvas"), StringComparison.OrdinalIgnoreCase);
        Report(bad);
    }

    // ── E1, E2 ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_table_thrown_away_says_cleared_not_put_away_or_set_aside()
    {
        Assert.Contains("were cleared", T("en", "Batch.Changed"));
        Assert.Contains("was cleared", T("en", "Batch.UnitsChanged"));
        // each file's old "set aside" words (the table is gone, not kept somewhere)
        var aside = new Dictionary<string, string>
        {
            ["en"] = "put away", ["af"] = "eenkant", ["cs"] = "odlož", ["da"] = "lagt væk", ["hu"] = "félre", ["nb"] = "lagt bort",
            ["nl"] = "weggelegd", ["pl"] = "odłożono", ["pt"] = "de lado", ["ro"] = "deoparte", ["sk"] = "odlož", ["sl"] = "odlož",
            ["sv"] = "undan", ["ru"] = "убран", ["uk"] = "прибрано", ["fr"] = "écarté",
        };
        var bad = new List<string>();
        foreach (var (lang, word) in aside)
            foreach (var k in new[] { "Batch.Changed", "Batch.UnitsChanged" })
                if (T(lang, k).Contains(word, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k}: \"{word}\"");
        Report(bad);
    }

    [Fact]
    public void The_variations_tip_and_the_guide_say_a_decimal_comma_needs_semicolons_or_tabs_in_all_27()
    {
        // Core/BatchVariations: a decimal comma is read only when the cells are not separated by commas
        Assert.EndsWith("With semicolons or tabs, a decimal comma works too.", T("en", "Batch.VariationsTip"));
        Assert.Contains("Commas, semicolons or tabs separate the cells. With semicolons or tabs, a decimal comma works too.", T("en", "Guide.batch.Body"));
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            // the same sentence ends the tip and the guide's paragraph on the CSV
            string tip = s["Batch.VariationsTip"], para = s["Guide.batch.Body"].Split("\n\n")[1];
            string en = All.Value["en"]["Batch.VariationsTip"];
            if (tip == All.Value["en"]["Batch.VariationsTip"] && lang != "en") bad.Add($"{lang}: tip untranslated");
            var last = Regex.Match(tip, @"[^.。]+[.。]$").Value.Trim();
            if (last.Length < 10 || !para.EndsWith(last, StringComparison.Ordinal)) bad.Add($"{lang}: the guide does not end with \"{last}\"");
            _ = en;
        }
        Assert.Equal(27, All.Value.Count);
        Report(bad);
    }

    // ── one word per idea ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Case_capacity_is_the_loads_own_word_on_cases_in_all_27()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            if (s["Cases.Axis.Capacity"] != s["Fields.CaseCapacity"]) bad.Add($"{lang}: axis \"{s["Cases.Axis.Capacity"]}\", field \"{s["Fields.CaseCapacity"]}\"");
            if (s["Cases.Capacity"] != s["Cases.By.Capacity"]) bad.Add($"{lang}: Cases.Capacity and Cases.By.Capacity differ");
            if (!s["Fields.CaseCapacity"].Contains(s["Cases.Capacity"], StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang}: \"{s["Cases.Capacity"]}\" is not in \"{s["Fields.CaseCapacity"]}\"");
        }
        Report(bad);
    }

    [Fact]
    public void Headspace_has_one_word_in_each_file()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            string kind = s["Cases.Kind.headspace"];
            if (!s["Entries.Group.Headspace"].Contains(kind, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang}: input group \"{s["Entries.Group.Headspace"]}\", cases \"{kind}\"");
            // the files that had two words (W3); the others say it in their own inflected form on Cases
            if (lang is "de" or "nl" or "es" or "es-419" or "fr" or "pt")
                foreach (var k in new[] { "Cases.Intro", "Cases.Detail", "Cases.LogAction" })
                    if (!s[k].Contains(kind, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {k}: no \"{kind}\"");
        }
        Report(bad);
    }

    [Theory]
    [InlineData("es", "Relación de llenado", "relación de carga")]
    [InlineData("es-419", "Relación de llenado", "relación de carga")]
    // sv's glossary word is GMP's "Laddningsförhållande", so the older "Fyllnadsgrad" is now "fyllnadsgrad"
    [InlineData("sv", "Laddningsförhållande", "fyllnadsgrad")]
    public void The_load_ratio_is_the_glossarys_word(string lang, string word, string old)
    {
        Assert.Equal(word, T(lang, "Gloss.loadratio.Term"));
        Assert.Equal(word, T(lang, "Batch.Col.LoadRatio").Replace("\u00AD", ""));   // sv's heading has a soft hyphen
        Assert.Contains(word, T(lang, "Guide.cli.Body"), StringComparison.OrdinalIgnoreCase);
        // GMP's own strings keep GMP's words (one-name test): sv GMP says "fyllnadsgrad" in these
        var bad = All.Value[lang].Where(kv => !GmpsOwn(kv.Key) && kv.Value.Contains(old, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
        Report(bad);
    }

    static bool GmpsOwn(string key) =>
        key.StartsWith("Synth.") || key.StartsWith("Assist.Pcd") || key.StartsWith("Tips.Help.")
        || key is "Calib.Warn.CaseNotFull" or "Assist.McIntro";

    [Fact]
    public void The_burnout_column_is_the_point_not_the_event_in_all_27()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            if (s["Batch.Col.Burnout"] == s["Gloss.burnout.Term"]) bad.Add($"{lang}: \"{s["Batch.Col.Burnout"]}\" is the glossary's event");
            if (!s["Guide.cli.Body"].Contains(s["Batch.Col.Burnout"], StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang}: the command-line guide does not name \"{s["Batch.Col.Burnout"]}\"");
        }
        Report(bad);
    }

    [Fact]
    public void The_recipe_lines_use_the_files_own_quote_marks()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            // W6: no straight quotes around the name where the file writes its own marks
            var m = Regex.Match(s["Manual.PowderNoMatch"], @"(\S\s?)\{0\}(\s?\S)");
            if (!m.Success || m.Value.Contains('"')) continue;   // a file that writes straight quotes (or none) there
            foreach (var k in new[] { "Batch.RecipeLoaded", "Batch.RecipeSaved", "Batch.RecipeDeleted" })
                if (s[k].Contains("\"{0}\"", StringComparison.Ordinal) || s[k].Contains("'{0}'", StringComparison.Ordinal)) bad.Add($"{lang} {k}: \"{s[k]}\", not {m.Value}");
        }
        foreach (var (lang, quoted) in new[] { ("fr", "« {0} »"), ("de", "„{0}“"), ("ko", "“{0}”") })
        {
            var s = All.Value[lang];
            foreach (var k in new[] { "Batch.RecipeLoaded", "Batch.RecipeSaved", "Batch.RecipeDeleted" })
                if (!s[k].Contains(quoted, StringComparison.Ordinal)) bad.Add($"{lang} {k}: \"{s[k]}\", not {quoted}");
        }
        Report(bad);
    }

    [Fact]
    public void Make_it_yours_keeps_each_files_register()
    {
        var bad = new List<string>();
        foreach (var (k, v) in All.Value["ko"].Where(kv => kv.Key.StartsWith("Yours.")))
            if (v.Contains("세요")) bad.Add($"ko {k}: -세요");
        foreach (var (k, v) in All.Value["zh"].Where(kv => kv.Key.StartsWith("Yours.")))
            if (v.Contains('你')) bad.Add($"zh {k}: 你");
        foreach (var (k, v) in All.Value["nl"].Where(kv => kv.Key.StartsWith("Yours.")))
            if (Regex.IsMatch(v, @"\b(je|jou|jouw)\b", RegexOptions.IgnoreCase)) bad.Add($"nl {k}: je/jou");
        Assert.Equal("Naar uw hand", T("nl", "Yours.Title"));
        Report(bad);
    }

    // ── per language ─────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("da", "Manual.PickHint", "Vælg et krudt eller en patron for kun at vise prikkerne for det valgte i diagrammerne; vælg det igen for at vise alle.")]
    [InlineData("fr", "Yours.PanelInspector", "Entrées")]
    [InlineData("fr", "Yours.ShowInspector", "Afficher les entrées")]
    [InlineData("it", "Yours.PanelViews", "Selettore di vista e confronti fissati")]
    [InlineData("hu", "Cases.Kind.neckwall", "Nyakfalvastagság")]
    [InlineData("el", "Manual.Stat", "συστηματική απόκλιση {0} {1} ({2}), διασπορά {3} {1}")]
    [InlineData("el", "Yours.PanelCharge", "Ρυθμιστικό γόμωσης")]
    [InlineData("el", "Manual.PowderHint", "Κενό: της γόμωσης")]
    [InlineData("hr", "Batch.Col.Charge", "Količina baruta")]
    [InlineData("hr", "Yours.PanelCharge", "Klizač količine baruta")]
    [InlineData("sl", "Batch.Col.Charge", "Količina smodnika")]
    [InlineData("sl", "Yours.PanelCharge", "Drsnik količine smodnika")]
    [InlineData("ru", "Cases.LabelsCaps", "МЕТКИ ПАРТИИ")]
    [InlineData("cs", "Yours.NextTab", "Další karta")]
    [InlineData("cs", "Yours.PreviousTab", "Předchozí karta")]
    [InlineData("cs", "Yours.SampleLayout", "U pracovního stolu")]
    [InlineData("cs", "Batch.Cancelled", "Dávkový běh byl zrušen.")]
    [InlineData("sk", "Cases.Kind.neckwall", "Stena krčka")]
    [InlineData("pt", "Batch.AtCharacter", "no caráter {0}:")]
    [InlineData("pt", "Yours.NextTab", "Separador seguinte")]
    [InlineData("es", "Yours.TileTime", "Tiempo en el cañón")]
    [InlineData("es-419", "Yours.TileTime", "Tiempo en el cañón")]
    [InlineData("af", "Yours.Close", "Sluit")]
    [InlineData("de", "Yours.Waiting", "Tasten drücken…")]
    [InlineData("pl", "Yours.MoveTabRight", "Przesuń zakładkę w prawo")]
    [InlineData("pl", "Yours.MoveTabLeft", "Przesuń zakładkę w lewo")]
    [InlineData("pl", "Yours.FixedAddRow", "Dodaj wpisaną pozycję")]
    [InlineData("pl", "Manual.LoadsOwn", "Z elaboracji")]
    [InlineData("ja", "Cases.Fill", "入力欄に戻す")]
    [InlineData("zh", "Cases.Bin", "分档")]
    public void The_per_language_words_are_fixed(string lang, string key, string text) => Assert.Equal(text, T(lang, key));

    [Theory]
    [InlineData("fr", "Manual.PowderManyMatch", "Saisissez une plus grande partie du nom.", "davantage du nom")]
    [InlineData("it", "Manual.PowderManyMatch", "Scrivi una parte più lunga del nome.", "più del nome")]
    [InlineData("hr", "Manual.PowderManyMatch", "Upišite duži dio naziva.", "više naziva")]
    [InlineData("hu", "Manual.ChartIntro", "a szórás a különbségek szórása.", "ennek szórása")]
    [InlineData("el", "Manual.ChartIntro", "Η συστηματική απόκλιση είναι η μέση διαφορά", "τυπική της απόκλιση")]
    [InlineData("el", "Manual.PressureNote", "μετρητή σύνθλιψης", "συμπιεστή")]
    [InlineData("el", "Manual.BarrelBad", "για το μήκος της γόμωσης", "δικό της μήκος")]
    [InlineData("el", "Manual.OalBad", "για το μήκος της γόμωσης", "δικό της μήκος")]
    [InlineData("ru", "Manual.Private", "ни во что, чем Ogive делится", "никуда")]
    [InlineData("ru", "Manual.PressureNote", "и оно измерено датчиком", "единице и измерено")]
    [InlineData("uk", "Batch.ImportProblems", "частина його не читається", "частину")]
    [InlineData("uk", "Batch.FixVariations", "частина з них не читається", "частину")]
    [InlineData("uk", "Batch.FixFormulas", "частина з них не читається", "частину")]
    [InlineData("ro", "Manual.CalibIntro", "se abate", "singur")]
    [InlineData("ro", "Manual.CalibIntro", "Porniți de la", "Pornește")]
    [InlineData("ro", "Batch.NotALoad", "Verificați fiecare încărcătură cu datele de încărcare publicate.", "Consultați")]
    [InlineData("sk", "Cases.Intro", "steny krčka", "hrdla")]
    [InlineData("sk", "Cases.Detail", "steny krčka", "hrdla")]
    [InlineData("sk", "Cases.LogAction", "stenu krčka", "hrdla")]
    [InlineData("pt", "Cases.Detail", "ordenação em classes", "separação")]
    [InlineData("pt-br", "Manual.NotAdvice", "não são dados de carga nem conselhos", "não dá conselhos")]
    public void The_per_language_sentences_are_fixed(string lang, string key, string has, string old)
    {
        Assert.Contains(has, T(lang, key));
        Assert.DoesNotContain(old, T(lang, key));
    }

    [Fact]
    public void Korean_says_not_run_one_way()
    {
        foreach (var k in new[] { "Manual.NoPowder", "Manual.LoadMoved", "Manual.LoadChanged", "Manual.OutOfRange", "Manual.Refused" })
        {
            Assert.StartsWith(T("ko", "Manual.NotRun").Split(':')[0] + ":", T("ko", k));
            Assert.DoesNotContain("실행 안 됨", T("ko", k));
        }
    }

    [Fact]
    public void Every_option_in_the_command_line_help_starts_its_words_in_one_column_in_all_27()
    {
        // af-2: "--recipe <naam>" had one space too few; the column is the one English uses (22)
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
            foreach (var line in s["Batch.Cli.Usage"].Split('\n').Where(l => l.StartsWith("  --")))
            {
                var m = Regex.Match(line, @"^  --.*?\S {2,}(?=\S)");
                if (!m.Success || m.Length != 22) bad.Add($"{lang}: \"{line}\" (column {(m.Success ? m.Length : -1)})");
            }
        Report(bad);
    }

    // ── F2: the Manual check's units sit under their headings ────────────────────────────────────────────────────

    [Theory]
    [InlineData("Opublikowane (ft/s)", "ft/s", "Opublikowane\n(ft/s)")]
    [InlineData("Opublikowane ciśnienie (psi)", "psi", "Opublikowane ciśnienie\n(psi)")]
    [InlineData("已发布（ft/s）", "ft/s", "已发布\n（ft/s）")]   // full-width brackets move down too (zh broke at the slash at 960x540)
    [InlineData("Source", "ft/s", "Source")]
    public void A_manual_heading_puts_its_unit_on_a_line_of_its_own(string heading, string unit, string shown) =>
        Assert.Equal(shown, ManualViewModel.UnitBelow(heading, unit));

    [Theory]
    [InlineData("Mündungsenergie [ft·lbf]", "Mündungsenergie\n[ft·lbf]")]
    [InlineData("Ladingsverhouding [%]", "Ladingsverhouding\n[%]")]
    [InlineData("Ladung", "Ladung")]
    [InlineData("speed [x] per run", "speed [x] per run")]
    public void A_batch_heading_puts_its_unit_on_a_line_of_its_own_on_screen_only(string heading, string shown) =>
        Assert.Equal(shown, Ogive.Features.Batch.BatchViewModel.UnitBelow(heading));
}
