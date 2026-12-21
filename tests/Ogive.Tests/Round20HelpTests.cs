using Ogive.Core;
using Ogive.Features.Learn;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>(audit W4 / U4): help pages for the sheets of 1.1 to 1.7, glossary entries for the terms they use,
/// and F1 inside a sheet opening its page.</summary>
public class Round20HelpTests
{
    static string Copy()
    {
        string to = Path.Combine(TestHome.NewFolder("r20help"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), to);
        return to;
    }

    static readonly string[] NewTerms =
    [
        "bc", "g1g7", "zero", "sightheight", "mach", "dope", "stationpressure", "montecarlo", "samples", "seed", "percentile",
        "budget", "sdinterval", "trend", "goalseek", "tradeoff", "loadratio", "bundle", "history", "backup", "lot", "rangeday",
    ];

    [Fact]
    public void The_terms_of_the_new_sheets_are_in_the_glossary()
    {
        foreach (var id in NewTerms) Assert.NotNull(Glossary.ById(id));
    }

    [Fact]
    public void Every_new_term_and_page_is_written_in_all_27_languages_and_not_left_in_English()
    {
        var english = Loc.Texts("en");
        Assert.Equal(27, Loc.Languages.Count);
        var keys = NewTerms.SelectMany(i => new[] { $"Gloss.{i}.Term", $"Gloss.{i}.Text" })
            .Concat(new[] { "lots", "days", "yourdata", "downrange", "spreads", "explorer" }.SelectMany(i => new[] { $"Guide.{i}.Title", $"Guide.{i}.Body" })).ToList();
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var key in keys)
            {
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
                if (code != "en" && key.EndsWith(".Body")) Assert.NotEqual(english[key], v);
                if (code != "en" && key.EndsWith(".Text")) Assert.NotEqual(english[key], v);
                Assert.DoesNotContain("GRT", v);
            }
        }
    }

    [Fact]
    public void The_Downrange_page_names_the_wind_clock_in_every_language()
    {
        // integration with (U6): the wind direction is typed in degrees or, with the clock box
        // ticked, as GMP's clock (12 = head wind, 3 = from the right); the page's setup paragraph says both
        foreach (var (code, _) in Loc.Languages)
        {
            var setup = Loc.Texts(code)["Guide.downrange.Body"].Split("\n\n")[1];
            Assert.True(setup.Contains("12") && setup.Contains('3'), $"{code}: the Downrange page does not give the wind clock");
        }
    }

    [Fact]
    public void The_new_pages_keep_their_paragraph_breaks_in_every_language()
    {
        var english = Loc.Texts("en");
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var id in new[] { "lots", "days", "yourdata", "downrange", "spreads", "explorer", "rifles", "workup" })
                Assert.Equal(english[$"Guide.{id}.Body"].Split("\n\n").Length, texts[$"Guide.{id}.Body"].Split("\n\n").Length);
        }
    }

    /// <summary>Opens a sheet with a load open; the help page its F1 should go to.</summary>
    public static IEnumerable<object[]> Sheets() =>
    [
        ["Brass", "lots"], ["Stock", "lots"], ["Plan", "lots"], ["Conditions", "days"], ["Notes", "days"],
        ["YourData", "yourdata"], ["Downrange", "downrange"], ["Spreads", "spreads"], ["Explorer", "explorer"],
        ["Rifles", "rifles"], ["Workup", "workup"],
    ];

    [Theory, MemberData(nameof(Sheets))]
    public void F1_inside_a_sheet_opens_that_sheets_help_page(string sheet, string page)
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy()));
        Assert.Null(shell.OpenSheetHelpPage);
        Assert.False(shell.OpenHelpFromSheet());
        switch (sheet)
        {
            case "Brass": shell.OpenBrass(); break;
            case "Stock": shell.OpenStock(); break;
            case "Plan": shell.OpenPlan(); break;
            case "Conditions": shell.OpenConditions(); break;
            case "Notes": shell.OpenNotes(); break;
            case "YourData": shell.OpenYourData(); break;
            case "Downrange": shell.OpenDownrange(); break;
            case "Spreads": shell.OpenSpreads(); break;
            case "Explorer": shell.OpenExplorer(); break;
            case "Rifles": shell.OpenRifles(); break;
            case "Workup": shell.OpenWorkup(); break;
        }
        Assert.Equal(page, shell.OpenSheetHelpPage);
        Assert.True(shell.OpenHelpFromSheet());
        Assert.True(shell.Learn.IsOpen);
        Assert.True(shell.Learn.IsHelpTab);
        Assert.Equal(page, shell.Learn.PageId);
        Assert.Contains(HelpPages.All, p => p.Id == page);
    }

    [Fact]
    public void Every_new_page_is_in_the_help_list()
    {
        using var shell = TestHome.Shell();
        var ids = shell.Learn.Pages.Select(p => p.Id).ToList();
        foreach (var id in new[] { "lots", "days", "yourdata", "downrange", "spreads", "explorer", "rifles", "workup" }) Assert.Contains(id, ids);
    }


    [Fact]
    public void The_new_english_help_names_every_new_sheet_and_gives_no_advice()
    {
        var en = Loc.Texts("en");
        string all = string.Join('\n', new[] { "lots", "days", "yourdata", "downrange", "spreads", "explorer" }.Select(i => en[$"Guide.{i}.Body"]));
        foreach (var name in new[] { "Brass", "Stock", "Test plan", "Range days", "Notes", "Import", "History", "Backup", "bundle", "Downrange",
                     "Spreads", "Explorer", "Goal seek", "Trade-off", "Statistics".Replace("Statistics", "Spread and trend"), "Compare" })
            Assert.Contains(name, all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("model estimate", all);
    }
}
