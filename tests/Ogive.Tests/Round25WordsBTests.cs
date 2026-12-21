using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ogive.Tests;

/// <summary>Words ja–zh: the Workup guide's help page still repeats the
/// guide's own lines in every file, and the per-language fixes for ja, ko, nb, nl, pl, pt, pt-br, ro, ru, sk, sl,
/// sv, uk and zh stay fixed. The count keys (W1) are checked by <see cref="Review170WordsTests"/>.</summary>
public sealed class Round25WordsBTests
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

    static IEnumerable<(string Key, string Text)> Keys(string lang, string pattern) =>
        All.Value[lang].Where(kv => Regex.IsMatch(kv.Key, "^(" + pattern + ")$")).Select(kv => (kv.Key, kv.Value));

    static void NoneIn(List<string> bad, string lang, string keys, string pattern, string why)
    {
        var found = Keys(lang, keys).ToList();
        if (found.Count == 0) { bad.Add($"{lang} {keys}: no such key"); return; }
        var re = new Regex(pattern, RegexOptions.CultureInvariant);
        foreach (var (key, text) in found)
            if (re.Match(text) is { Success: true } m) bad.Add($"{lang} {key}: \"{m.Value}\" ({why})");
    }

    static void AllIn(List<string> bad, string lang, string keys, string word, string why)
    {
        var found = Keys(lang, keys).ToList();
        if (found.Count == 0) { bad.Add($"{lang} {keys}: no such key"); return; }
        foreach (var (key, text) in found)
            if (!text.Contains(word, StringComparison.Ordinal)) bad.Add($"{lang} {key}: no \"{word}\" ({why})");
    }

    [Fact]
    public void The_workup_help_page_repeats_the_guides_own_lines_in_all_27()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
            foreach (var k in new[] { "Workup.Intro", "Workup.RulesIntro", "Workup.PickIntro", "RangeMode.Opened", "Workup.NotAdvice" })
                if (!s["Guide.workup.Body"].Contains(s[k], StringComparison.Ordinal)) bad.Add($"{lang}: Guide.workup.Body lacks {k}");
        Assert.Equal(27, All.Value.Count);
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_pressure_sign_words_stay_one_word_per_file()
    {
        var bad = new List<string>();
        const string Ej = @"Workup\.(Reason\.Ejector|RuleEjector|EjectorMarks|ShotEjector|ShotEjectorCaps)|RangeMode\.(EjectorCaps|EjectorTap)";
        NoneIn(bad, "pt-br", Ej, "(?i)extrator", "PTBR-1: the ejector is the ejetor");
        NoneIn(bad, "ro", Ej, "(?i)extractor", "RO-1: the ejector is the ejector");
        NoneIn(bad, "zh", Ej, "退壳", "ZH-7: 抛壳挺痕迹");
        NoneIn(bad, "ko", "Workup.RuleEjector", "전부", "KO-2: any one mark stops, not all of them");
        NoneIn(bad, "zh", @"Workup\.(Rule\.Cratered|Primer\.cratered)", "凹坑", "ZH-2: the normal dent is not a crater");
        NoneIn(bad, "sl", @"Workup\.(Rule\.Cratered|Primer\.cratered)", "krst", "SL-1: krst is baptism");
        NoneIn(bad, "ko", @"Workup\.Primer\..*|Workup\.Rule\..*", "찌그러", "KO-6: 납작해짐");
        NoneIn(bad, "sk", @"Workup\.(Reason\.Bolt|RuleBolt|ShotBolt|ShotBoltCaps)|RangeMode\.BoltCaps", "(?i)závery", "SK-2: záver");
        NoneIn(bad, "zh", @"Workup\.(Reason\.Bolt|RuleBolt|ShotBolt|ShotBoltCaps)", "抬起", "ZH-3: 开栓 as in range mode");
        AllIn(bad, "ru", "RangeMode.BoltCaps", "ХОД", "RU-3: as Workup.ShotBoltCaps");
        AllIn(bad, "uk", "RangeMode.BoltCaps", "ХІД", "UK-5: as Workup.ShotBoltCaps");
        NoneIn(bad, "pt", @"Workup\..*|RangeMode\..*", "(?i)fulminante", "PT-1: the primer is the escorva");
        NoneIn(bad, "ru", @"RangeMode\..*|Workup\.OpenRangeModeTip", "(?<![Пп]ри)[Зз]нак(и|ов|ам)", "RU-2: признаки давления");
        NoneIn(bad, "uk", @"RangeMode\..*|Workup\.OpenRangeModeTip", @"(?<![Оо])[Зз]нак(и|ів|ам)", "UK-4: ознаки тиску");
        NoneIn(bad, "sk", @"RangeMode\..*|Workup\.OpenRangeModeTip", @"\b[Zz]nak(y|ov)\b", "SK-4: známky tlaku");
        NoneIn(bad, "sv", @"Workup\..*|Guide\.workup\.Body", "tryckteckenen|trycksgräns", "SV-3, SV-4");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_lands_the_throat_and_the_charge_keep_each_files_word()
    {
        var bad = new List<string>();
        // the count keys (LandsLonger, LandsShorter, LandsSpoken) are rewritten with the colon form
        const string Lands = @"Rifles\.(Intro|NoLands|LandsOne|Kind\.lands|LandsTip|LengthNeeded|LandsCaps|LandsCaption|LandsChartEmpty)|Guide\.rifles\.Body";
        NoneIn(bad, "pt", Lands, "(?i)ao raiado|no raiado", "PT-3: cheios");
        NoneIn(bad, "pt-br", Lands, "(?i)as raias", "PTBR-2: raiamento (raias are the grooves)");
        NoneIn(bad, "ro", Lands, "(?i)ghintur", "RO-4: câmpuri");
        NoneIn(bad, "ro", @"Rifles\..*|Guide\.rifles\.Body", "(?i)camer[aei]+ de glon", "RO-3: conul de racordare");
        foreach (var lang in new[] { "sk", "sl", "zh" }) NoneIn(bad, lang, "Rifles.ThroatTip", "freebore", "English left in");
        NoneIn(bad, "nb", @"Rifles\..*|Guide\.rifles\.Body", "(?i)adning", "NB-1: a load is a ladning only as a charge");
        NoneIn(bad, "nl", @"Workup\.(ColCharge|TakePlan|PlanLinked|PickTip|PickIntro|CannotPick|ConfirmFirstPick|Checked)|RangeMode\.NoSteps",
            @"(?<!kruit)\b[Ll]ading(?!opbouw)", "NL-1: the charge is the kruitlading");
        NoneIn(bad, "pl", "RangeMode.NoSteps", "ładunk", "PL-3: naważki");
        NoneIn(bad, "ru", "RangeMode.NoSteps", "заряд", "RU-4: навески");
        NoneIn(bad, "sk", "RangeMode.NoSteps", "nálož", "SK-1: náplne");
        NoneIn(bad, "sl", "RangeMode.NoSteps", "polnitv", "SL-2: količine");
        NoneIn(bad, "nb", "RangeMode.NoSteps", "ladinger", "NB-2: ladninger");
        NoneIn(bad, "ja", @"RangeMode\.NoSteps", "チャージ", "JA-5: 装薬量");
        NoneIn(bad, "ro", "Workup.RuleModelTip", "încărcătura la încărcătura", "RO-5");
        NoneIn(bad, "pt-br", "Workup.RuleModelTip", "carga na carga", "PTBR-7");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void One_word_for_a_workup_a_string_and_the_steps()
    {
        var bad = new List<string>();
        NoneIn(bad, "ja", @"Workup\..*|RangeMode\..*|Guide\.workup\.Body", "ストリング", "JA-2: シリーズ");
        NoneIn(bad, "sl", @"RangeMode\..*|Workup\.OpenRangeModeTip", @"\b[Nn]iz(a|u|om|i)?\b", "SL-3: serija");
        NoneIn(bad, "nl", @"Workup\.(Here\.Stats|LogTip|LogConfirm|ConfirmFirstPick|Here\.Confirm)", "reeks", "NL-2: serie");
        NoneIn(bad, "sv", @"Workup\.(NewAction|NewActionDetail|ListName|New|Unnamed|Empty|OpenALoad|SaveTheLoad|Started|Deleted|NotWritten|Path|ToLoadIntro)|YourData\.Bundle\.PartWorkups0",
            @"(?<![Ll]add)(?<!ladd)\b[Uu]tveckling", "SV-6: laddutveckling");
        NoneIn(bad, "zh", @"Store\.Kind\.workups|Workup\.Barrel.*|Workup\.NoBarrel|Workup\.RangeLanded|RangeMode\.(Detail|ReadOnly|NotSaved|NotSavedMemory|Saved|AllSaved|NoSteps|SaveTip)",
            "装药测试流程(?!指南)", "ZH-4: 测试流程; the guide's title keeps 装药测试流程指南");
        foreach (var lang in new[] { "pl", "ru", "uk" })
        {
            var s = All.Value[lang];
            if (s["Workup.Step.Stats"] == s["Measure.Stats.Tab"]) bad.Add($"{lang} Workup.Step.Stats: the chip names the statistics step, as the intro's path does");
            if (s["Workup.OpenStats"] != s["Measure.Stats.Tab"]) bad.Add($"{lang} Workup.OpenStats: names the tab it opens");
        }
        foreach (var lang in new[] { "pl", "ru", "uk" })
            if (All.Value[lang]["Workup.Log"] is "Журнал" or "Zapisz") bad.Add($"{lang} Workup.Log: a verb that logs the string");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void Address_and_register_stay_the_files_own()
    {
        var bad = new List<string>();
        // ko: formal 십시오 in the (PendingMemory is a count key, rewritten)
        NoneIn(bad, "ko", @"(?!RangeMode\.PendingMemory$)(Rifles|Workup|RangeMode|Win)\..*|Guide\.(rifles|workup)\.Body", "세요", "KO-4: 십시오");
        NoneIn(bad, "pl", @"Workup\..*|Guide\.workup\.Body", @"\b(twój|twoje|twoimi|twojego|ciebie)\b|(ustawiasz|wybierasz) ty\b", "PL-2: Twój, Ciebie, Ty");
        NoneIn(bad, "zh", @"Win\.Setup\..*", "你", "ZH-8: 您");
        NoneIn(bad, "ru", @"Rifles\.(OpenLoadUses|UseTip|StopUsing)|Workup\.(Barrel.*|PickTip|PickIntro|Here\.Pick)", "(?<!от)стреля(ется|ют|ли)", "RU-6");
        NoneIn(bad, "uk", @"Rifles\.(OpenLoadUses|UseTip|StopUsing)|Workup\.(Barrel.*|PickTip|PickIntro|Here\.Pick)", "(?<!від)стріля(ється|ють|ли)", "UK-2, UK-3");
        NoneIn(bad, "pt", "Workup.ToLoadIntro", "do anular", "PT-5");
        NoneIn(bad, "sv", "Rifles.NewRifleTip", "laddningens pipans", "SV-1");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_new_words_name_no_GRT_or_CUP()
    {
        var bad = new List<string>();
        foreach (var lang in new[] { "ja", "ko", "nb", "nl", "pl", "pt", "pt-br", "ro", "ru", "sk", "sl", "sv", "uk", "zh" })
            NoneIn(bad, lang, @"(Rifles|Workup|RangeMode)\..*|Guide\.(rifles|workup)\.Body", @"\bGRT\b|\bCUP\b", "no GRT or CUP");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }
}
