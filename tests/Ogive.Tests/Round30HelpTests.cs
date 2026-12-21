using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The newcomer walk's help findings (WN1–WN4, WN6–WN11) and the keyboard walk's K8.</summary>
[Collection("Language")]   // sets the language: it must not run beside the others
public class Round30HelpTests
{
    static string Copy()
    {
        string to = Path.Combine(TestHome.NewFolder("r30help"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), to);
        return to;
    }

    static readonly string[] NewPages = ["database", "manual", "cases"];
    static readonly string[] NewTerms = ["pressuresigns", "primer", "ejectormark", "boltlift", "blt"];
    static readonly Regex Banned = new(@"\b(safe|safer|safely|best|recommend\w*|optimal|optimum|CUP|GRT)\b", RegexOptions.IgnoreCase);

    static IEnumerable<string> TextKeys() =>
        NewTerms.SelectMany(i => new[] { $"Gloss.{i}.Term", $"Gloss.{i}.Text" })
            .Concat(NewPages.SelectMany(i => new[] { $"Guide.{i}.Title", $"Guide.{i}.Body" }))
            .Concat(["Help.ButtonTip", "Tour.FindHelp", "Library.HelpTitle", "Library.HelpText", "Library.DatabaseHelp"]);

    [Fact]
    public void The_new_pages_and_terms_are_in_all_27_languages_and_not_left_in_English()
    {
        var english = Loc.Texts("en");
        Assert.Equal(27, Loc.Languages.Count);
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var key in TextKeys())
            {
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
                if (code != "en" && (key.EndsWith(".Body") || key.EndsWith(".Text"))) Assert.NotEqual(english[key], v);
                Assert.DoesNotContain("GRT", v);
            }
            foreach (var id in NewPages.Concat(["start", "tools", "workup", "batch", "lots"]))
                Assert.True(english[$"Guide.{id}.Body"].Split("\n\n").Length == texts[$"Guide.{id}.Body"].Split("\n\n").Length, $"{code}: {id}'s paragraphs");
        }
        foreach (var id in NewPages) Assert.Contains(HelpPages.All, p => p.Id == id);
        foreach (var id in NewTerms) Assert.NotNull(Glossary.ById(id));
        Assert.Equal(HelpPages.Safety, HelpPages.All[^1].Id);
    }

    [Fact]
    public void The_new_english_words_give_no_advice()
    {
        var en = Loc.Texts("en");
        foreach (var key in TextKeys().Concat(["Ladder.BarrelNodesTip", "Guide.start.Body", "Guide.tools.Body", "Guide.workup.Body", "Yours.TextReset"]))
            Assert.False(Banned.IsMatch(en[key]), $"{key}: {Banned.Match(en[key]).Value}");
    }

    /// <summary>WN10: the Ladder's nodes tip says "optimal" no more, in any language's English source, and carries the
    /// model caveat; the glossary has bullet lead time.</summary>
    [Fact]
    public void The_barrel_nodes_tip_carries_the_model_caveat_and_BLT_has_an_entry()
    {
        var en = Loc.Texts("en");
        Assert.DoesNotContain("optimal", en["Ladder.BarrelNodesTip"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("a model idea, not a measure of how a rifle groups", en["Ladder.BarrelNodesTip"]);
        Assert.Contains("BLT", en["Gloss.blt.Term"]);
        Assert.Contains(Glossary.Find("BLT"), t => t.Id == "blt");
    }

    /// <summary>WN3: each sign the stop rules and range mode name is described in the glossary, and searching it finds them.</summary>
    [Fact]
    public void The_pressure_signs_are_explained_and_found_in_the_glossary()
    {
        Loc.Use("en");
        string primer = Loc.T("Gloss.primer.Text"), bolt = Loc.T("Gloss.boltlift.Text");
        foreach (var sign in new[] { "flattened", "cratered", "pierced" })
            Assert.Contains(Loc.T($"Workup.Primer.{sign}"), primer, StringComparison.OrdinalIgnoreCase);
        foreach (var sign in new[] { "sticky", "hard" })
            Assert.Contains(Loc.T($"Workup.Bolt.{sign}"), bolt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not measure pressure", Loc.T("Gloss.pressuresigns.Text"));
        Assert.Contains(Glossary.Find("ejector"), t => t.Id == "ejectormark");
        Assert.Contains(Glossary.Find("cratered"), t => t.Id == "primer");
        Assert.Contains("Pressure signs", Loc.T("Guide.workup.Body"));
        // every language's primer entry is named as its stop rule row is
        foreach (var (code, _) in Loc.Languages)
            Assert.Equal(Loc.Texts(code)["Workup.RulePrimer"], Loc.Texts(code)["Gloss.primer.Term"]);
    }

    /// <summary>WN6, K8 and WN4: F1 inside Batch runs, Cases by lot and Manual check opens their pages.</summary>
    [Theory]
    [InlineData("Batch", "batch")]
    [InlineData("Cases", "cases")]
    [InlineData("Manual", "manual")]
    public void F1_inside_the_3_3_sheets_opens_their_help_page(string sheet, string page)
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy()));
        string folder = TestHome.NewFolder("r30help-store");
        shell.Cases.Store = () => new Ogive.Core.Store.SideStore(folder);
        shell.Manual.Store = () => new Ogive.Core.Store.SideStore(folder);
        switch (sheet)
        {
            case "Batch": shell.OpenBatch(); Assert.True(shell.Batch.IsOpen); break;
            case "Cases": shell.OpenCases(); Assert.True(shell.Cases.IsOpen); break;
            case "Manual": shell.OpenManual(); Assert.True(shell.Manual.IsOpen); break;
        }
        Assert.Equal(page, shell.OpenSheetHelpPage);
        Assert.True(shell.OpenHelpFromSheet());
        Assert.True(shell.Learn.IsOpen && shell.Learn.IsHelpTab);
        Assert.Equal(page, shell.Learn.PageId);
    }

    /// <summary>F1 in Manual check with a line typed asks first, as Esc does, and the help waits behind the question.</summary>
    [Fact]
    public async Task F1_in_Manual_check_with_a_typed_line_asks_first()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy()));
        string folder = TestHome.NewFolder("r30help-manual");
        shell.Manual.Store = () => new Ogive.Core.Store.SideStore(folder);
        shell.Manual.RunWork = work => Task.FromResult(work());
        shell.OpenManual();
        shell.Manual.ChargeText = "40";
        shell.Manual.VelocityText = "800";   // MADE-UP TEST NUMBER
        Assert.True(shell.OpenHelpFromSheet());
        await Task.Yield();
        Assert.False(shell.Learn.IsOpen);
        Assert.True(shell.ConfirmOpen);
        Assert.True(shell.Manual.IsOpen);
    }

    /// <summary>WN1: the Help button (top bar, About, the Library's first page) opens the help; inside a sheet, its page.</summary>
    [Fact]
    public async Task The_Help_button_opens_the_help_and_inside_a_sheet_its_page()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.ShowAboutCommand.Execute(null);
        shell.ShowHelpCommand.Execute(null);
        Assert.False(shell.AboutOpen);
        Assert.True(shell.Learn.IsOpen && shell.Learn.IsHelpTab);
        Assert.Equal(HelpPages.All[0].Id, shell.Learn.PageId);
        shell.Escape();
        Assert.True(shell.OpenPath(Copy()));
        shell.Batch.Store = () => new Ogive.Core.Store.SideStore(TestHome.NewFolder("r30help-batch"));
        shell.Batch.RunWork = work => Task.FromResult(work());
        shell.OpenBatch();
        shell.Batch.VariationsText = "seating [mm]\n3\n5\n";
        await shell.Batch.Run();
        Assert.True(shell.Batch.HasTable);
        shell.ShowHelpCommand.Execute(null);
        // The sheet makes way for its page, but its table is kept for the way back
        Assert.False(shell.Batch.IsOpen);
        Assert.True(shell.Batch.IsParked);
        Assert.Equal("batch", shell.Learn.PageId);
        shell.Escape();
        shell.OpenBatch();
        Assert.True(shell.Batch.HasTable);
        Assert.Equal(2, shell.Batch.Lines.Count);
        shell.Escape();
        shell.ShowDatabaseHelpCommand.Execute(null);
        Assert.Equal(HelpPages.Database, shell.Learn.PageId);
    }

    /// <summary>WN1: the tour's last step and Getting started name the ? button and F1.</summary>
    [Fact]
    public void The_tour_and_Getting_started_say_where_the_help_is()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.StartTour();
        for (int i = 0; i < 20 && shell.TourId != "find"; i++) shell.TourNext();
        Assert.Equal("find", shell.TourId);
        Assert.Contains(Loc.T("Tour.FindHelp"), shell.TourText);
        var start = Loc.T("Guide.start.Body");
        Assert.Contains("? button", start);
        Assert.Contains("F1 opens that sheet's page", start);
    }

    /// <summary>WN2 and WN9: Getting started says what GMP is and that the database comes with Ogive; the database page
    /// says what works without one.</summary>
    [Fact]
    public void Getting_started_explains_GMP_and_the_database()
    {
        var en = Loc.Texts("en");
        var start = en["Guide.start.Body"].Split("\n\n");
        Assert.Contains("GMP, the XquiziT Arms rewrite of Gordon's Reloading Tool", start[0]);
        // The database now comes with Ogive (it said "not included" before)
        Assert.Contains("comes with Ogive", start[1]);
        Assert.DoesNotContain("not included", start[1]);
        Assert.Contains(en["Guide.database.Title"], start[1]);
        var db = en["Guide.database.Body"];
        Assert.Contains("GordonsReloadingTool.db", db);
        Assert.Contains("Without a database", db);
        Assert.Contains(en["Library.Choose"].TrimEnd('…'), db);
    }

    /// <summary>WN11: the Ladder and Workup pages say how to start.</summary>
    [Fact]
    public void The_Ladder_and_Workup_pages_say_how_to_start()
    {
        var en = Loc.Texts("en");
        foreach (var label in new[] { en["Ladder.From"], en["Ladder.To"], en["Ladder.Step"], en["Ladder.ApplyToTheLoad"], en["Plan.LadderButton"] })
            Assert.Contains(label, en["Guide.tools.Body"]);
        var workup = en["Guide.workup.Body"];
        Assert.Contains("save the load", workup);
        Assert.Contains("test plan", workup);
        Assert.Contains("Confirm", workup);
    }

    /// <summary>WN4: Manual check opens without a load (the Library row) and says to open one; the pages name the ways in.</summary>
    [Fact]
    public void Manual_check_opens_from_the_Library_without_a_load()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.Manual.Store = () => new Ogive.Core.Store.SideStore(TestHome.NewFolder("r30help-noload"));
        shell.OpenManualCommand.Execute(null);
        Assert.True(shell.Manual.IsOpen);
        Assert.Equal(Loc.T("Manual.NoLoad"), shell.Manual.LoadNote);
        Assert.Equal("manual", shell.OpenSheetHelpPage);
        Assert.True(shell.Escape());
        Assert.False(shell.Manual.IsOpen);
        shell.Cases.Store = () => new Ogive.Core.Store.SideStore(TestHome.NewFolder("r30help-cases"));
        shell.OpenCasesFromLibraryCommand.Execute(null);
        Assert.True(shell.Cases.IsOpen);
        Assert.Contains("Cases by lot", Loc.T("Guide.lots.Body"));
        Assert.Contains("Library", Loc.T("Guide.manual.Body"));
    }

    /// <summary>WN7: "text size" finds Make it yours in the search box, in every language (its own words for text size).</summary>
    [Fact]
    public void The_search_box_finds_text_size_in_every_language()
    {
        try
        {
            foreach (var (code, _) in Loc.Languages)
            {
                Loc.Use(code);
                using var shell = TestHome.Shell();
                shell.ShowPalette();
                shell.Palette.Query = Loc.T("Yours.TextSizeTitle").ToLowerInvariant();
                Assert.True(shell.Palette.Items.Any(i => i.Title == Loc.T("Yours.Title")), $"{code}: \"{shell.Palette.Query}\" does not find {Loc.T("Yours.Title")}");
                shell.Escape();
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void A_detail_match_ranks_below_every_title_match_and_ignores_accents()
    {
        Assert.Equal(PaletteViewModel.Score("Save as", "s"), PaletteViewModel.Score("Save as", "detail", "s"));
        Assert.True(PaletteViewModel.Score("Make it yours", "Layout, text size and keys", "text size") >= 1000);
        Assert.True(PaletteViewModel.Score("A su manera", "Diseño, tamaño del texto", "tamano texto") >= 1000);
        Assert.Equal(-1, PaletteViewModel.Score("Make it yours", "Layout, text size", "colour"));
        Assert.Equal(-1, PaletteViewModel.Score("Make it yours", "Layout", "zz"));   // too short for the detail
    }

    /// <summary>WN8: the reset button says what it does.</summary>
    [Fact]
    public void The_text_size_reset_reads_as_a_way_back()
    {
        Assert.Equal("Back to 100 %", Loc.Texts("en")["Yours.TextReset"]);
        foreach (var (code, _) in Loc.Languages)
            Assert.NotEqual(Loc.Texts(code)["Yours.TextSizeTitle"] + " 100 %", Loc.Texts(code)["Yours.TextReset"]);
    }

    /// <summary>WN12: the view switch's words give way before the tools' words.</summary>
    [Fact]
    public void The_view_switch_gives_up_its_words_before_the_tools()
    {
        Assert.Equal((true, true), Ogive.Features.Canvas.CanvasView.Stage(1000, 200, 300, 300));
        Assert.Equal((false, true), Ogive.Features.Canvas.CanvasView.Stage(600, 200, 300, 300));
        Assert.Equal((true, false), Ogive.Features.Canvas.CanvasView.Stage(550, 200, 300, 400));
        Assert.Equal((false, false), Ogive.Features.Canvas.CanvasView.Stage(300, 200, 300, 300));
    }
}
