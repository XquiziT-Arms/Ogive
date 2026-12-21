using System.Text.Json;
using System.Text.RegularExpressions;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>Words (S3 to S6, N10 to N13): the new help and glossary use the audit's words, the backup and
/// bundle pages say what they hold, and the small slips stay fixed. The colon form in all 27 (S2) is checked by
/// <see cref="Review170WordsTests"/>; the clock box (N12) by <see cref="Round20WaysTests"/>.</summary>
public sealed class Review200WordsTests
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

    static IEnumerable<(string Key, string Text)> Help(Dictionary<string, string> s) =>
        s.Where(kv => kv.Key.StartsWith("Gloss.", StringComparison.Ordinal) || kv.Key.StartsWith("Guide.", StringComparison.Ordinal))
         .Select(kv => (kv.Key, kv.Value));

    static void NoneIn(List<string> bad, string lang, IEnumerable<(string Key, string Text)> texts, string pattern, string why)
    {
        var re = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var (key, text) in texts)
            if (re.Match(text) is { Success: true } m) bad.Add($"{lang} {key}: \"{m.Value}\" ({why})");
    }

    // ── S3: the audit's words in the new help and glossary ─────────────────────────────────────────────────────

    [Fact]
    public void The_help_uses_each_files_own_words_not_English_or_GMPs()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            if (lang == "en") continue;
            var help = Help(s).ToList();
            if (!Regex.IsMatch(s["Spreads.Seed"], "seed", RegexOptions.IgnoreCase))
                NoneIn(bad, lang, help, @"\bseed", "the sheet says " + s["Spreads.Seed"]);
            if (!s["Downrange.ColMach"].Contains("Mach", StringComparison.Ordinal))
                NoneIn(bad, lang, help, @"\bMach\b", "the sheet says " + s["Downrange.ColMach"]);
            NoneIn(bad, lang, help, @"\bengine\b", "English left in");
        }
        var ru = All.Value["ru"];
        NoneIn(bad, "ru", ru.Select(kv => (kv.Key, kv.Value)), @"движ(ок|ка|ку|ком|ке)(?!\w)", "RU-8: расчётное ядро");
        NoneIn(bad, "ru", ru.Select(kv => (kv.Key, kv.Value)), "«Вклад»", "the tab is «" + ru["Spreads.Tab.Budget"] + "»");
        NoneIn(bad, "ru", ru.Where(kv => kv.Key.StartsWith("YourData.", StringComparison.Ordinal) && kv.Key is not ("YourData.LoadFiles" or "YourData.Compare.NotAdvice"))
            .Select(kv => (kv.Key, kv.Value)), "навеск", "RU-1: a load is снаряжение (NotAdvice's навеска is the charge)");
        var uk = All.Value["uk"];
        NoneIn(bad, "uk", uk.Select(kv => (kv.Key, kv.Value)), "руші", "GMP's engine has the audit's word");
        NoneIn(bad, "uk", uk.Select(kv => (kv.Key, kv.Value)), "«Внесок»", "the tab is «" + uk["Spreads.Tab.Budget"] + "»");
        NoneIn(bad, "hr", Help(All.Value["hr"]), @"\bnizov", "strings are " + All.Value["hr"]["YourData.Bundle.PartStrings0"]);
        NoneIn(bad, "sl", Help(All.Value["sl"]), @"\bniz(i|ov)\b", "strings are " + All.Value["sl"]["YourData.Bundle.PartStrings0"]);
        NoneIn(bad, "ko", All.Value["ko"].Select(kv => (kv.Key, kv.Value)), "스트링", "strings are 시리즈");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>S4: 시리즈 ends in a vowel, so its particles are 를, 는, 와, 로 (and 가), never 을, 은, 과, 으로, 이.</summary>
    [Fact]
    public void Korean_series_takes_the_particles_for_a_vowel()
    {
        var bad = All.Value["ko"].Where(kv => Regex.IsMatch(kv.Value, @"시리즈(을|은|과|으로|이(?=[\s,.]|$))"))
            .Select(kv => $"{kv.Key}: {kv.Value}").ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        foreach (var key in new[] { "Import.PlanByString", "Import.PlanExtra", "Import.PlanTip", "Import.PlanFailed", "Guide.tools.Body" })
            Assert.Contains("시리즈", All.Value["ko"][key]);
    }

    /// <summary>S3: the trade-off's list in the help and glossary names the burnout axis by its label.</summary>
    [Fact]
    public void The_trade_off_lists_name_the_burnout_axis_by_its_label()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in All.Value)
        {
            string label = s["Explorer.Trade.Axis.Burnout"];
            foreach (var key in new[] { "Guide.explorer.Body", "Gloss.tradeoff.Text" })
                if (!Review170WordsTests.Names(s[key].ToLower(), label.ToLower())) bad.Add($"{lang} {key} does not name \"{label}\"");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── N11: one word for load data ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("cs", "laborac", "údaje o nabíjení")]
    [InlineData("es", "datos de recarga", "datos de carga")]
    [InlineData("es-419", "datos de recarga", "datos de carga")]
    [InlineData("nl", "laadgegevens", "ladinggegevens")]
    [InlineData("pl", "elaboracji", "dane ładowania")]
    public void The_help_says_load_data_as_the_not_a_load_line_does(string lang, string word, string old)
    {
        var s = All.Value[lang];
        Assert.Contains(word, s["Canvas.SimulationNotLoadDataStart"]);
        foreach (var key in new[] { "Guide.spreads.Body", "Guide.explorer.Body" })
        {
            Assert.Contains(word, s[key]);
            Assert.DoesNotContain(old, s[key]);
        }
    }

    // ── N13 ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_small_slips_stay_fixed()
    {
        var sl = All.Value["sl"];
        Assert.Equal("Razmerje polnitve", sl["Explorer.Col.Fill"]);   // GMP's load-ratio term
        Assert.StartsWith("Motor", sl["About.Engine0"]);
        var fi = All.Value["fi"];
        Assert.StartsWith("{0}: ", fi["Store.Unreadable"]);
        Assert.Equal("Palamisen päättyminen", fi["Explorer.Trade.Axis.Burnout"]);
        Assert.Equal("Palamisen päättyminen", fi["Gloss.burnout.Term"]);
        Assert.True(All.Value["el"]["Gloss.casecapacity.Text"].Length <= 215, All.Value["el"]["Gloss.casecapacity.Text"].Length.ToString());
    }

    // ── S5, S6, N10: what the help says is true ────────────────────────────────────────────────────────────────

    /// <summary>S5: a backup holds every side file except this sheet's settings and prefs.json, so History's list
    /// (load-history.json) is in it but the versions (load-history/*.gz, in a folder) are not; the help says so.</summary>
    [Fact]
    public void The_backup_help_says_what_a_backup_holds()
    {
        foreach (var name in new[] { "brass-lots", "stock", "range-plans", "range-days", "string-days", "spreads", "explorer", "downrange", "load-history", "rifles", "workups" })
            Assert.True(Backups.IsSideName(name + ".json"), name);
        Assert.True(Backups.IsJournalName(RangeJournal.Folder + "/0123456789abcdef0123456789abcdef" + RangeJournal.Extension));   // Range mode's shots
        Assert.False(Backups.IsJournalName(RangeJournal.Folder + "/../prefs" + RangeJournal.Extension));
        Assert.False(Backups.IsSideName("prefs.json"));
        Assert.False(Backups.IsSideName(Backups.Name + ".json"));
        Assert.False(Backups.IsSideName("load-history/0a1b.gz"));
        var en = All.Value["en"];
        string backup = en["Guide.yourdata.Body"].Split("\n\n")[4];
        foreach (var part in new[] { "every record Ogive keeps beside your loads (the profile in use)", "lots", "stock", "range days",
                     "strings", "rifles and barrels", "History's list of versions", "saved versions themselves are not in it", "settings",
                     "load files", "database" })
            Assert.Contains(part, backup);
        Assert.Contains("not the saved versions themselves", en["Gloss.backup.Text"]);
        Assert.Contains("load files", en["Gloss.backup.Text"]);
    }

    [Fact]
    public void The_help_states_its_facts_as_the_app_does()
    {
        var en = All.Value["en"];
        // A bundle carries every side record (Bundles.SideNames), the load's rifle and workups (Bundles.Gather);
        // The help no longer gives a closed list, so it says "every record" and names a few
        Assert.Contains("every record Ogive keeps beside it (the profile in use)", en["Guide.yourdata.Body"].Split("\n\n")[3]);
        Assert.Contains("workups, rifle", en["Guide.yourdata.Body"].Split("\n\n")[3]);
        // N10: Use stock takes no brass (Stock.UseIntro); F1 works in three of the lots sheets; notes reach the disk on save;
        // a result opens only from its button; the trade-off's time axis is bullet lead time
        Assert.Contains("brass is not taken off", en["Guide.lots.Body"]);
        Assert.Contains("Inside Brass, Stock or Test plan, F1 opens this page", en["Guide.lots.Body"]);
        Assert.Contains("onto the disk when you save the load", en["Guide.days.Body"]);
        Assert.Contains("can be opened as a new unsaved load", en["Guide.explorer.Body"]);
        Assert.Contains("can be opened as a new unsaved load", en["Gloss.goalseek.Text"]);
        foreach (var text in new[] { en["Guide.explorer.Body"].Split("\n\n")[3], en["Gloss.tradeoff.Text"] })
        {
            Assert.StartsWith("Trade-off", en["Guide.explorer.Body"].Split("\n\n")[3]);
            Assert.Contains("bullet lead time", text);
            Assert.DoesNotContain("barrel time", text);
        }
    }
}
