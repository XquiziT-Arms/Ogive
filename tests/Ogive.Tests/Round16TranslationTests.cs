using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ogive.Tests;

// Fixes for the Explorer translations: the not-a-load line, the term words
// (charge, peak pressure, seating depth, SD, fill, burnout) and no advice words in English.
public sealed class Round16TranslationTests
{
    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    static Dictionary<string, Dictionary<string, string>> Languages() =>
        Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f)!,
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);

    static readonly Dictionary<string, string> NotALoad = new()
    {
        ["af"] = "nie ’n lading om te gebruik nie", ["cs"] = "ne laborace k použití", ["da"] = "ikke en ladning til brug",
        ["de"] = "keine Ladung zur Verwendung", ["el"] = "όχι γόμωση προς χρήση", ["en"] = "not a load to use",
        ["es"] = "no una carga para usar", ["es-419"] = "no una carga para usar", ["fi"] = "ei käytettävä lataus",
        ["fr"] = "pas une charge à utiliser", ["hr"] = "ne punjenje za uporabu", ["hu"] = "nem használandó töltet",
        ["it"] = "non un carico da usare", ["ja"] = "使用するロードではありません", ["ko"] = "사용할 로드가 아닙니다",
        ["nb"] = "ikke en lading til bruk", ["nl"] = "geen lading om te gebruiken", ["pl"] = "nie elaboracja do użycia",
        ["pt"] = "não uma carga a usar", ["pt-br"] = "não uma carga para usar", ["ro"] = "nu o încărcătură de folosit",
        ["ru"] = "снаряжение для использования", ["sk"] = "nie nálož na použitie", ["sl"] = "ne polnitev za uporabo",
        ["sv"] = "inte en laddning att använda", ["uk"] = "навіска для використання", ["zh"] = "不是可供使用的装药",
    };

    // The file's word for a powder charge, as its older keys use it.
    static readonly Dictionary<string, string> Charge = new()
    {
        ["af"] = "lading", ["cs"] = "navážka", ["da"] = "ladning", ["de"] = "pulvermasse", ["el"] = "ποσότητα",
        ["en"] = "charge", ["es"] = "carga", ["es-419"] = "carga", ["fi"] = "panos", ["fr"] = "charge",
        ["hr"] = "količina", ["hu"] = "adag", ["it"] = "carica", ["ja"] = "装薬量", ["ko"] = "장약", ["nb"] = "ladning",
        ["nl"] = "lading", ["pl"] = "naważka", ["pt"] = "carga", ["pt-br"] = "carga", ["ro"] = "încărcătur",
        ["ru"] = "навеска", ["sk"] = "náplň", ["sl"] = "količina", ["sv"] = "laddning", ["uk"] = "заряд", ["zh"] = "装药量",
    };

    // Words for good, which Trade.NotAdvice must not use even in a negation.
    static readonly Dictionary<string, string> Good = new()
    {
        ["af"] = "goed", ["cs"] = "dobr", ["da"] = "god", ["de"] = "gut", ["el"] = "καλ", ["en"] = "good",
        ["es"] = "buen", ["es-419"] = "buen", ["fi"] = "hyv", ["fr"] = "bon", ["hr"] = "dobr", ["hu"] = "jó",
        ["it"] = "buon", ["ja"] = "良", ["ko"] = "좋", ["nb"] = "god", ["nl"] = "goed", ["pl"] = "dobr", ["pt"] = "boa",
        ["pt-br"] = "boa", ["ro"] = "bun", ["ru"] = "хорош", ["sk"] = "dobr", ["sl"] = "dobr", ["sv"] = "bra",
        ["uk"] = "добр", ["zh"] = "好",
    };

    // Peak-pressure stems for the languages the review fixed.
    static readonly Dictionary<string, string> Peak = new()
    {
        ["fr"] = "pression de pointe", ["it"] = "pressione di picco", ["pl"] = "ciśnienie maksymalne",
        ["sk"] = "maximálny tlak", ["sl"] = "najvišji tlak", ["ro"] = "maximă", ["ko"] = "최대 압력",
    };

    static readonly Dictionary<string, string> Seating = new()
    {
        ["es"] = "asentamiento", ["es-419"] = "asentamiento", ["cs"] = "zapuštění", ["fi"] = "luotisyvyy",
        ["pt-br"] = "assentamento",
    };

    // Older words the review replaced; none may come back in an Explorer key.
    static readonly Dictionary<string, string[]> OldWords = new()
    {
        ["de"] = ["gefundene Ladung", "Ladung, bei der"], ["zh"] = ["可直接使用"], ["pl"] = ["szczytow"],
        ["sk"] = ["špičkov", "zaplnen"], ["sl"] = ["koničn", "polnost"], ["ro"] = ["de vârf"], ["ko"] = ["최고 압력"],
        ["pt-br"] = ["encaix"], ["ru"] = ["движк"], ["uk"] = ["руші"], ["cs"] = ["usazení", "zaplnění"],
        ["fi"] = ["palo loppu", "asetussyvyy"], ["es"] = ["profundidad de asentado"], ["es-419"] = ["profundidad de asentado"],
    };

    static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Every_language_has_a_table_entry()
    {
        foreach (var lang in Languages().Keys)
        {
            Assert.True(NotALoad.ContainsKey(lang), $"{lang}: no not-a-load phrase");
            Assert.True(Charge.ContainsKey(lang), $"{lang}: no charge word");
            Assert.True(Good.ContainsKey(lang), $"{lang}: no good word");
        }
    }

    [Fact]
    public void Each_not_a_load_line_says_not_a_load_to_use()
    {
        foreach (var (lang, s) in Languages())
            foreach (var key in new[] { "Explorer.NotALoad", "Explorer.Trade.NotALoad", "Explorer.Seek.NotALoad", "Explorer.Opened" })
                Assert.True(s[key].Contains(NotALoad[lang]), $"{lang}: {key} lacks \"{NotALoad[lang]}\"");
    }

    [Fact]
    public void Explorer_charge_columns_use_the_files_charge_word()
    {
        foreach (var (lang, s) in Languages())
        {
            // Greek's older keys say the quantity of powder; the others pin it in Ladder.TheLoadsCharge.
            string older = lang == "el" ? "Stock.NotCountedNoCharge" : "Ladder.TheLoadsCharge";
            foreach (var key in new[] { "Explorer.Col.Charge", "Explorer.Seek.Charge", older })
                Assert.True(Has(s[key], Charge[lang]), $"{lang}: {key} lacks \"{Charge[lang]}\"");
        }
    }

    [Fact]
    public void Peak_pressure_is_one_term_per_language()
    {
        foreach (var (lang, s) in Languages())
        {
            // pl abbreviates the axis ("Ciśn. maks.") so it fits (W7); the other keys keep the full term.
            if (lang != "pl") Assert.Equal(s["Canvas.PeakPressure"], s["Explorer.Trade.Axis.Pressure"]);
            Assert.Equal(s["Canvas.PeakPressure"], s["Explorer.Seek.PeakPressure"]);
            if (!Peak.TryGetValue(lang, out var stem)) continue;
            foreach (var key in new[] { "Explorer.Trade.Axis.Pressure", "Explorer.Trade.Intro", "Explorer.Trade.CeilingNotDrawn", "Explorer.CeilingTip" })
                if (!(lang == "pl" && key == "Explorer.Trade.Axis.Pressure")) Assert.True(Has(s[key], stem), $"{lang}: {key} lacks \"{stem}\"");
        }
        var all = Languages();
        Assert.DoesNotContain("maximale", all["fr"]["Explorer.Trade.Axis.Pressure"]);
        Assert.DoesNotContain("massima", all["it"]["Explorer.Trade.Axis.Pressure"]);
    }

    [Fact]
    public void Seating_depth_matches_the_files_older_term()
    {
        foreach (var (lang, s) in Languages())
        {
            Assert.Equal(s["Tips.Name.projectile.gdepth"], s["Explorer.Seek.SeatingDepth"]);
            if (!Seating.TryGetValue(lang, out var stem)) continue;
            foreach (var key in new[] { "Explorer.Seek.SeatingDepth", "Explorer.PowdersIntro", "Explorer.Trade.Intro", "Explorer.Seek.Intro" })
                Assert.True(Has(s[key], stem), $"{lang}: {key} lacks \"{stem}\"");
        }
    }

    [Fact]
    public void Spread_fill_and_burnout_columns_match_their_axes()
    {
        foreach (var (lang, s) in Languages())
        {
            Assert.True(s["Explorer.Col.Spread"] == "SD", $"{lang}: Explorer.Col.Spread is \"{s["Explorer.Col.Spread"]}\"");
            Assert.True(s["Explorer.Trade.Axis.Fill"].StartsWith(s["Explorer.Col.Fill"].TrimEnd('.')),
                $"{lang}: Col.Fill \"{s["Explorer.Col.Fill"]}\" is not Trade.Axis.Fill \"{s["Explorer.Trade.Axis.Fill"]}\"");
        }
        var fi = Languages()["fi"];
        // The column title wraps at its soft hyphen (HyphenText)
        Assert.Equal("Loppuunpalo", fi["Explorer.Col.Burnout"].Replace("\u00AD", ""));
        // The axis (room for it) takes GMP's long term; the narrow column keeps the short one
        Assert.Equal("Palamisen päättyminen", fi["Explorer.Trade.Axis.Burnout"]);
    }

    [Fact]
    public void Replaced_words_stay_out_of_the_Explorer_keys()
    {
        foreach (var (lang, s) in Languages())
        {
            if (!OldWords.TryGetValue(lang, out var words)) continue;
            foreach (var (key, value) in s.Where(p => p.Key.StartsWith("Explorer.")))
                foreach (var w in words)
                    Assert.False(Has(value, w), $"{lang}: {key} still says \"{w}\"");
        }
    }

    [Fact]
    public void Not_advice_line_has_no_word_for_good()
    {
        foreach (var (lang, s) in Languages())
            Assert.False(Has(s["Explorer.Trade.NotAdvice"], Good[lang]), $"{lang}: Trade.NotAdvice says \"{Good[lang]}\"");
    }

    [Fact]
    public void No_English_Explorer_key_gives_advice()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        foreach (var (key, value) in Languages()["en"].Where(p => p.Key.StartsWith("Explorer.")))
            Assert.False(banned.IsMatch(value), $"en: {key} says \"{banned.Match(value).Value}\"");
    }
}
