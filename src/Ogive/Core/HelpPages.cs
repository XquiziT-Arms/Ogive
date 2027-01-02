using System.Text.RegularExpressions;

namespace Ogive.Core;

/// <summary>One page of Ogive's own offline help: <c>Guide.{Id}.Title</c> and <c>Guide.{Id}.Body</c>, written
/// for Ogive in its own words in every language. The body's paragraphs are split by a blank line.
/// <paramref name="Extra"/> are language keys of paragraphs drawn after the body's, one per
/// sheet that lands on the page with nothing about it in the body (or, for the ifstops page, the crash report).</summary>
public sealed record HelpPage(string Id, string Icon, params string[] Extra)
{
    public string TitleKey => $"Guide.{Id}.Title";
    public string BodyKey => $"Guide.{Id}.Body";
    /// <summary>A page that is written once, in English, and shown as it is in every language (Charlie's tribute
    /// to Gordon, his own words): its keys are in en.json only, and the other 26 language files do not repeat it.</summary>
    public bool EnglishOnly { get; init; }
    string Text(string key) => EnglishOnly ? Loc.Texts("en")[key] : Loc.T(key);
    public string Title => Text(TitleKey);

    /// <summary>The body's paragraphs, then the extra ones, as written (the tokens of <see cref="HelpFill"/> unfilled).
    /// A line break inside a paragraph (one newline) is kept.</summary>
    public IReadOnlyList<string> Paragraphs =>
        [.. Text(BodyKey).Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            .. Extra.Select(k => Loc.T(k).Trim()).Where(t => t.Length > 0)];
}

/// <summary>The tokens a help paragraph may hold, filled when the page is drawn. In the language files
/// they are written with doubled braces, <c>{{key:pin}}</c>, so a text stays a valid format string (LanguageTests
/// formats every text); a single-braced token is filled the same way.
/// <list type="bullet">
/// <item><c>{{key:ID}}</c>: the key the user has for the KeyMap command ID now (its default when nothing is set);
/// a command with no key, or an ID that is not a command, reads <c>HelpR77.NoKey</c>. Never the token itself.</item>
/// <item><c>{{t:Lang.Key}}</c>: that text in the language in use (a sheet's own title, so the page names it as the sheet
/// does); "" when there is no such key.</item>
/// <item><c>{{crashfolder}}</c>: the folder crash reports are written to (<see cref="CrashLog"/>).</item>
/// </list></summary>
public static partial class HelpFill
{
    [GeneratedRegex(@"\{\{?(?:(key|t):([^{}\s]+)|(crashfolder))\}?\}")] private static partial Regex Token();

    /// <summary>Every token of <paramref name="text"/> as (kind, argument): ("key", "pin"), ("t", "Group.Title"),
    /// ("crashfolder", "").</summary>
    public static IEnumerable<(string Kind, string Arg)> Tokens(string text) =>
        Token().Matches(text).Select(m => m.Groups[3].Success ? ("crashfolder", "") : (m.Groups[1].Value, m.Groups[2].Value));

    /// <summary>The text with its tokens filled. <paramref name="key"/> gives a command's key text, "" when it has none
    /// (null: none known, so every key token reads as having no key).</summary>
    public static string Fill(string text, Func<string, string>? key, string? crashFolder = null) =>
        text.IndexOf('{') < 0 ? text : Token().Replace(text, m =>
        {
            if (m.Groups[3].Success) return crashFolder ?? AppPaths.DataFolder;
            string arg = m.Groups[2].Value;
            if (m.Groups[1].Value == "t") return Loc.Has(arg) ? Loc.T(arg) : "";
            string k = "";
            try { k = key?.Invoke(arg) ?? ""; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException) { k = ""; }
            return k.Length > 0 ? k : Loc.T("HelpR77.NoKey");
        });
}

/// <summary>The help's pages, in reading order; the safety page is one of them and can be opened on its own.</summary>
public static class HelpPages
{
    public const string Safety = "safety";
    public const string IfStops = "ifstops";
    public const string Database = "database";
    public const string Tribute = "tribute";

    public static readonly IReadOnlyList<HelpPage> All =
    [
        // The sheets that had no page now land on one, and a paragraph there names each
        new("start", "canvas", "HelpR77.start.Yours"),
        new("inputs", "sliders", "HelpR77.inputs.Assists", "HelpR77.inputs.BoreJump"),
        new("results", "wave"),
        new("tools", "ladder", "HelpR77.tools.Fit"),
        new("explain", "info"),
        new("files", "folder", "HelpR77.files.Card"),
        // The sheets added in 1.1 to 1.7
        new("lots", "library"),
        new("days", "clock"),
        new("yourdata", "save"),
        new("downrange", "target", "HelpR1338.downrange.Truing"),   // BC truing
        new("spreads", "sliders"),
        new("explorer", "search"),
        // The sheets added in 2.1 to 2.4 (range mode's help is the Workup guide's)
        new("rifles", "barrel"),
        new("workup", "ladder"),
        // 3.4: batch runs and the command line
        new("batch", "ladder", "HelpR1322.batch.Units"),   // (8): the unit spellings
        new("cli", "file", "HelpR1322.cli.Review"),   // (4, 7)
        new(IfStops, "folder", "HelpR77.ifstops.Crash"),   // and the crash reports
        // The database, Manual check and Cases by lot
        new(Database, "library", "HelpR77.database.Entries", "HelpR77.database.Bnp1"),
        new("manual", "file"),
        new("cases", "ruler"),
        // The sheets to 75, grouped; every one is mapped in OpenSheetHelpPage
        new("bench", "bullet", "HelpR79.bench.Cbto"),
        new("gear", "sliders"),
        new("atrange", "target", "HelpR77.atrange.Group", "HelpR1339.atrange.Ranking", "HelpR1340.atrange.ShotMarker"),   // and the load ranking
        new("model", "wave", "HelpR77.model.Synth"),
        new("yourfiles", "folder"),
        // Charlie's tribute to Gordon, English in every language; just above Safety, which stays last
        new(Tribute, "info") { EnglishOnly = true },
        new(Safety, "shield"),
    ];

    public static HelpPage ById(string id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
}
