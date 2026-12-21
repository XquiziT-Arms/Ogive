using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Ogive.Core;
using Grt.Core;
using Grt.Engine;
using Ogive.Features.Canvas;

namespace Ogive.Tests;

/// <summary>Tests that change the language run alone: the language is one setting for the whole program.</summary>
[CollectionDefinition("Language", DisableParallelization = true)]
public class LanguageCollection;

/// <summary>Tests that measure time run alone in this assembly, after the parallel ones.</summary>
[CollectionDefinition("Timed", DisableParallelization = true)]
public class TimedCollection;

/// <summary>Tests that seal a profile run alone: a seal clears the print and browser copies of ended runs, and
/// the profile in use's seal (or a start's) every copy this process made (TempFiles.Clear), so a print test running beside
/// one lost its folder before the file was written. Since (N2) sealing another profile keeps this run's.</summary>
[CollectionDefinition("Seal", DisableParallelization = true)]
public class SealCollection;

/// <summary>Ogive's languages: every text in every language, and numbers written and read each language's way.</summary>
[Collection("Language")]
public partial class LanguageTests
{
    static readonly IReadOnlyDictionary<string, string> English = Loc.Texts("en");
    public static TheoryData<string> Codes => new(Loc.Languages.Select(l => l.Code));

    [GeneratedRegex(@"\{\d+\}")] private static partial Regex Hole();
    static string Holes(string text) => string.Join(" ", Hole().Matches(text).Select(m => m.Value).Order());
    static int Count(string text, string word) => Regex.Matches(text, Regex.Escape(word)).Count;

    static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive"));

    [Fact]
    public void Ogive_ships_the_languages_GMP_ships_and_English()
    {
        string[] gmp = ["af", "cs", "da", "de", "el", "es", "es-419", "fi", "fr", "hr", "hu", "it", "ja", "ko", "nb", "nl", "pl", "pt", "pt-br",
            "ro", "ru", "sk", "sl", "sv", "uk", "zh"];
        Assert.Equal(gmp.Append("en").Order(StringComparer.Ordinal), Loc.Languages.Select(l => l.Code).Order(StringComparer.Ordinal));
        Assert.All(Loc.Languages, l => Assert.False(string.IsNullOrWhiteSpace(l.Name)));
        Assert.True(English.Count > 500);
    }

    [Theory, MemberData(nameof(Codes))]
    public void Every_key_is_in_every_language_with_the_same_placeholders(string code)
    {
        var texts = Loc.Texts(code);
        var problems = new List<string>();
        foreach (var (key, english) in English)
        {
            if (key.StartsWith("Guide.tribute.", StringComparison.Ordinal)) continue;   // A tester's own English page, in en.json only
            if (!texts.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text)) { problems.Add($"{key}: missing"); continue; }
            if (Holes(text) != Holes(english)) problems.Add($"{key}: placeholders differ: {text}");
            else
                try { _ = string.Format(text, "a", "b", "c", "d", "e", "f", "g", "h"); }
                catch (FormatException) { problems.Add($"{key}: not a format: {text}"); }
        }
        problems.AddRange(texts.Keys.Where(k => !English.ContainsKey(k)).Select(k => $"{k}: not a key of Ogive"));
        Assert.True(problems.Count == 0, $"{code}: {problems.Count} problems\n" + string.Join("\n", problems.Take(40)));
    }

    /// <summary>A line break written as "\\n" in a language file is a backslash and
    /// an n on screen. No text carries an escape as letters that its English does not, and a text whose English has
    /// line breaks has as many.</summary>
    /// <summary>The card's "photo could not be loaded" note is drawn on up to 4 lines in the photo box (128 points
    /// square on the card, 96 wide for a 3:4 portrait photo): in every language it fits uncut.</summary>
    [Theory, MemberData(nameof(Codes))]
    public void The_cards_photo_could_not_be_loaded_note_fits_its_box_uncut(string code)
    {
        try
        {
            Loc.Use(code);
            foreach (double width in new[] { 128.0, 96.0 })
                Assert.InRange(Ogive.Features.Card.CardPdf.PhotoNoteLines(width), 1, 4);
        }
        finally { Loc.Use("en"); }
    }

    [Theory, MemberData(nameof(Codes))]
    public void No_text_shows_an_escape_as_letters_and_line_breaks_match_the_English(string code)
    {
        var texts = Loc.Texts(code);
        var problems = new List<string>();
        foreach (var (key, english) in English)
        {
            if (!texts.TryGetValue(key, out var text)) continue;
            foreach (var escape in new[] { "\\n", "\\r", "\\t" })
                if (text.Contains(escape, StringComparison.Ordinal) && !english.Contains(escape, StringComparison.Ordinal))
                    problems.Add($"{key}: \"{escape}\" as letters");
            int want = english.Count(c => c == '\n'), have = text.Count(c => c == '\n');
            if (want > 0 && have != want) problems.Add($"{key}: {have} line breaks, the English has {want}");
        }
        Assert.True(problems.Count == 0, $"{code}:\n" + string.Join("\n", problems));
    }

    [Theory, MemberData(nameof(Codes))]
    public void Names_stay_as_written_and_the_note_stays(string code)
    {
        var texts = Loc.Texts(code);
        foreach (var (key, english) in English)
        {
            if (key.StartsWith("Guide.tribute.", StringComparison.Ordinal)) continue;   // Charlie's words, "GRT" and all
            if (!texts.TryGetValue(key, out var text)) continue;
            Assert.True(Count(text, "Gordon's Reloading Tool") == Count(english, "Gordon's Reloading Tool"), $"{code} {key}: Gordon's Reloading Tool stays as written");
            Assert.True(Count(text, "Gordon's") >= Math.Min(1, Count(english, "Gordon's")), $"{code} {key}: Gordon's stays as written");
            Assert.True(Count(text, "Ogive") >= Count(english, "Ogive"), $"{code} {key}: Ogive stays as written");
            // The model is Kolbe's in every language, written in Latin letters; never BNP1
            Assert.False(text.Contains("BNP1", StringComparison.Ordinal), $"{code} {key}: Kolbe, never BNP1");
            // the name, inflected where the language does (Kolbéval) and the book's author in Cyrillic (Колбе)
            if (english.Contains("Kolbe", StringComparison.OrdinalIgnoreCase))
                Assert.True(Regex.IsMatch(text, "Kolb|Колб", RegexOptions.IgnoreCase), $"{code} {key}: Kolbe stays as written");
            Assert.False(Regex.IsMatch(text, @"\bGRT\b"), $"{code} {key}: never GRT");
        }
        // the "simulation, not load data" note of every screen
        foreach (string key in new[] { "Canvas.SimulationNotLoadDataStart", "Ladder.EachStepIsASimulation", "About.ASimulationIsNotLoad",
            "BurnRate.ASimulationNotLoadData", "Entries.TheseValuesFeedASimulation", "Ladder.CsvHeader", "Shell.EitherWayThisIsA" })
        {
            Assert.True(texts.TryGetValue(key, out var note) && note.Length >= 8, $"{code}: {key}");
            if (code != "en") Assert.True(note != English[key], $"{code}: {key} is not translated");
        }
    }

    [Fact]
    public void Every_key_the_program_uses_exists()
    {
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(SourceFolder(), "*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".axaml")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(text, @"\{l:T ([^}\s.]+\.[^}\s]+)\}")) used.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, "Loc\\.(?:T|F|Observe)\\(\\s*\"([^\"]+\\.[^\"]+)\"\\s*[,)]")) used.Add(m.Groups[1].Value);
        }
        Assert.True(used.Count > 400);
        Assert.DoesNotContain(used, k => !Loc.Has(k));
        // the inputs' labels, hints and choices are keys too
        foreach (var f in Fields.All.Concat(UserEntryEdit.FieldsOf("projectile")))
        {
            Assert.True(Loc.Has(f.LabelKey), f.LabelKey);
            if (f.HintKey != null) Assert.True(Loc.Has(f.HintKey), f.HintKey);
            foreach (var c in f.ChoiceKeys ?? []) Assert.True(Loc.Has(c), c);
        }
        foreach (var g in Fields.Groups) Assert.True(Loc.Has(g.TitleKey), g.TitleKey);
        foreach (var g in Fields.More)
        {
            Assert.True(Loc.Has(g.TitleKey), g.TitleKey);
            foreach (var t in g.Texts) Assert.True(Loc.Has(t.LabelKey) && Loc.Has(t.PlaceholderKey), t.LabelKey);
        }
    }

    [Theory]
    [InlineData("de-DE", "de"), InlineData("de-CH", "de"), InlineData("es-ES", "es"), InlineData("es-MX", "es-419"), InlineData("es-419", "es-419")]
    [InlineData("pt-BR", "pt-br"), InlineData("pt-PT", "pt"), InlineData("nb-NO", "nb"), InlineData("nn-NO", "nb"), InlineData("zh-CN", "zh")]
    [InlineData("en-GB", "en"), InlineData("tr-TR", "en"), InlineData("fi-FI", "fi"), InlineData("uk-UA", "uk")]
    public void The_system_language_picks_the_closest_shipped_one(string system, string code) =>
        Assert.Equal(code, Loc.Match(CultureInfo.GetCultureInfo(system)));

    [Fact]
    public void Until_a_language_is_used_Ogive_speaks_English()
    {
        Assert.Equal("en", Loc.Language);
        Assert.Equal("Cartridge", Loc.T("Kinds.One.caliber"));
        Assert.Equal("62,000.5", Format.Number(62000.5, 1));
    }

    [Fact]
    public void Numbers_follow_the_language_and_what_is_shown_reads_back()
    {
        try
        {
            Loc.Use("de");
            Assert.Equal("de", Loc.Language);
            Assert.Equal(",", Loc.Culture.NumberFormat.NumberDecimalSeparator);
            Assert.Equal("62.000,5", Format.Number(62000.5, 1));
            Assert.Equal("62000,5", Format.Editable(Format.Number(62000.5, 1)));
            Assert.True(Format.TryParse(Format.Editable(Format.Number(62000.5, 1)), out double back) && back == 62000.5);
            Assert.True(Format.TryParse("41,5", out double v) && v == 41.5);
            Assert.True(Format.TryParse("41.5", out v) && v == 41.5);
            Assert.True(Format.TryParse("62,000", out v) && v == 62);   // a decimal comma here, as in GMP
            Assert.Equal("41,5", Format.Charge(Grt.Core.UnitCatalog.Grain.ToBase(41.5), Grt.Core.UnitSet.Imperial));
            Assert.Equal("1,2340", Format.Milliseconds(1.234));   // GMP's "0.0000"

            // the node table's "how far off" is GMP's number and format with the language's decimal mark
            var load = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples.First())).Snapshot();
            var timing = BarrelTiming.Of(Simulation.Run(load, new Settings()), false);
            Assert.NotEmpty(timing.Nodes);
            Assert.All(timing.Nodes, n => Assert.Equal(ObtTool.DeviationText(n.Node.Deviation).Replace('.', ','), n.Deviation));

            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                foreach (double n in new[] { 0.592, 41.5, 2850, 62000.5, 1234567.25 })
                    Assert.True(Format.TryParse(Format.Editable(Format.Number(n, 3)), out back) && Math.Abs(back - n) < 1e-9, $"{code}: {Format.Number(n, 3)}");
            }
        }
        finally { Loc.Use("en"); }
        Assert.False(Format.TryParse("62,000", out _));   // English again: refused as ambiguous
    }

    [Fact]
    public void A_field_typed_with_a_decimal_comma_lands_and_shows_one()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        try
        {
            Loc.Use("de");
            var charge = shell.Canvas.Groups.SelectMany(g => g.Fields).Single(f => f.Def == Fields.Charge);
            Assert.True(charge.Commit("41,5"));
            Assert.Equal("41,50", charge.Text);
            Assert.True(charge.Commit(Format.Editable(charge.Text)));
            Assert.Equal(41.5, Grt.Core.UnitCatalog.Grain.FromBase(shell.Session!.GetBase(Fields.Charge)), 6);
            var limit = shell.Canvas.Groups.SelectMany(g => g.Fields).Single(f => f.Def == Fields.MaxPressure);
            Assert.Contains(".", limit.Text);                      // 62.000 psi: a point between the thousands
            double before = shell.Session.GetBase(Fields.MaxPressure);
            Assert.True(limit.Commit(Format.Editable(limit.Text)));
            Assert.Equal(before, shell.Session.GetBase(Fields.MaxPressure));
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void Changing_the_language_changes_what_is_on_screen_at_once()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        string english = shell.Canvas.Groups[0].Title, englishLabel = shell.Canvas.Groups[0].Fields[0].Label, englishTip = shell.ModelTip;
        var told = new List<string?>();
        shell.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        try
        {
            shell.UseLanguage("de");
            Assert.Equal("de", shell.Prefs.Language);
            Assert.Equal(Loc.Texts("de")["Kinds.One.caliber"], shell.Canvas.Groups[0].Title);
            Assert.NotEqual(english, shell.Canvas.Groups[0].Title);
            Assert.NotEqual(englishLabel, shell.Canvas.Groups[0].Fields[0].Label);
            Assert.NotEqual(englishTip, shell.ModelTip);
            Assert.Contains(told, p => string.IsNullOrEmpty(p));   // the views read everything again
            Assert.Equal("Deutsch", shell.LanguageName);
            Assert.NotNull(shell.Session!.Latest);
            Assert.NotEqual("–", shell.Canvas.VelocityText);       // the result is still shown

            shell.UseLanguage("");                                 // back to the system's language
            Assert.Equal("", shell.Prefs.Language);
            Assert.Equal(Loc.Match(CultureInfo.CurrentUICulture), Loc.Language);
        }
        finally { Loc.Use("en"); }
        Assert.Equal(english, shell.Canvas.Groups[0].Title);
    }

    [Fact]
    public void The_language_picker_lists_every_language_and_marks_the_one_in_use()
    {
        using var shell = TestHome.Shell();
        shell.ShowPalette("language");
        Assert.True(shell.Palette.IsOpen);
        Assert.Equal(Loc.Languages.Count + 1, shell.Palette.Items.Count);   // and "System language"
        foreach (var (_, name) in Loc.Languages) Assert.Contains(shell.Palette.Items, i => i.Title == name);
        Assert.Single(shell.Palette.Items, i => i.Hint.Length > 0);
        shell.Palette.Query = "suomi";
        Assert.Equal("Suomi", Assert.Single(shell.Palette.Items).Title);
    }

    /// <summary>The search box's actions read differently from each other in every language (a load open, both models),
    /// so typing one never leaves two lines that look the same.</summary>
    [Fact]
    public void The_search_box_actions_are_unique_in_every_language()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var actions = typeof(Ogive.Features.Shell.ShellViewModel).GetMethod("Actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var twice = new List<string>();
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                foreach (bool bnp1 in new[] { false, true })
                {
                    shell.Bnp1 = bnp1;
                    var titles = ((IEnumerable<Ogive.Features.Palette.PaletteItem>)actions.Invoke(shell, null)!).Select(a => a.Title).ToList();
                    Assert.True(titles.Count > 20);
                    twice.AddRange(titles.GroupBy(t => t, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => $"{code}: {g.Key}"));
                }
            }
        }
        finally { Loc.Use("en"); shell.Bnp1 = false; }
        Assert.Empty(twice.Distinct());
    }
}
