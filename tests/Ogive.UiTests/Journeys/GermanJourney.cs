using System.Globalization;
using Avalonia.Controls;
using Page = Ogive.Features.Shell.Page;
using Avalonia.Input;
using Avalonia.Threading;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Ogive.SelfTest;

namespace Ogive.Tests.Journeys;

/// <summary>Journey 4: a German user, metric, on the least window (960 × 540). The decimal comma goes in and comes out,
/// the units are theirs, and every page and sheet is usable (inside the window, reachable by keys) in German.</summary>
public class GermanJourney
{
    static Home German() => new Home().Seed(p => { p.Language = "de"; p.Imperial = false; p.TourDone = true; });

    [Fact]
    public void Metric_with_a_decimal_comma_from_the_numbers_on_the_canvas_to_the_ladder() => HeadlessUi.RunAsync(async () =>
    {
        using var home = German();
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start(width: 960, height: 540);
        var shell = run.Shell;
        Assert.Equal("de", Loc.Language);
        Assert.Equal(",", Loc.Culture.NumberFormat.NumberDecimalSeparator);
        Assert.False(shell.Imperial);
        Assert.InRange(run.Window.ClientSize.Height, 500, 560);

        Assert.True(shell.OpenPath(file));
        await run.Computed();
        var s = shell.Session!;
        var c = shell.Canvas;
        var metric = Format.Units(false);
        var gmp = Interior.Run(s.Doc.Snapshot(), new Settings());

        // the numbers: GMP's, in the user's units and with their separator
        Assert.Equal(Format.MuzzleVelocity(gmp.MuzzleVelocity, metric), c.VelocityText);
        Assert.Equal(Format.Pressure(gmp.MaxPressure, metric), c.PressureText);
        Assert.Contains(",", c.FillText);                                 // "93,5", never "93.5"
        Assert.DoesNotContain(".", c.FillText);
        Assert.Contains(",", c.BarrelTimeText);
        Assert.Equal("g", Format.Label(Format.ChargeUnit(metric)));
        var charge = FirstRunJourney.Field(shell, Fields.Charge);
        Assert.Equal("g", charge.UnitLabel);
        Assert.Matches(@"^\d+,\d+$", charge.Text);                        // grams with a comma: "2,70"

        // typing with the comma is taken, and shown back with the comma
        double kg0 = s.GetBase(Fields.Charge);
        await run.Recomputed(() => Assert.True(charge.Commit("2,75")));
        Assert.Equal(0.00275, s.GetBase(Fields.Charge), 9);
        Assert.Equal("2,750", charge.Text);
        // a point too is understood as the decimal mark when it can only be one (no thousands group of three after it)
        Assert.True(charge.Commit("2.8"));
        Assert.Equal(0.0028, s.GetBase(Fields.Charge), 9);
        Assert.Equal("2,800", charge.Text);
        // words are refused in German, with a hint, and the load is as it was
        string hint = "";
        charge.Refused = h => hint = h;
        Assert.False(charge.Commit("zwei"));
        Assert.NotEqual("", hint);
        Assert.Equal(0.0028, s.GetBase(Fields.Charge), 9);

        // units can be flipped and flipped back, the comma stays
        shell.ToggleUnits();
        run.Settle();
        Assert.True(shell.Imperial);
        Assert.Equal("gr", Format.Label(Format.ChargeUnit(Format.Units(true))));
        Assert.Matches(@"^\d+,\d+$", FirstRunJourney.Field(shell, Fields.Charge).Text);
        shell.ToggleUnits();
        run.Settle();
        Assert.Equal("2,800", FirstRunJourney.Field(shell, Fields.Charge).Text);

        // the ladder's table on screen writes every number with the comma; the CSV follows the system's formats (its list
        // separator and decimal sign), not the language chosen here, as GMP's CSV exports never follow its language: the
        // columns of every row equal, every number with the system's decimal sign
        shell.Page = Page.Ladder;
        run.Settle();
        shell.Ladder.RefreshNow();
        Assert.NotEmpty(shell.Ladder.Rows);
        Assert.Matches(@"^\d+,\d+$", shell.Ladder.Rows[0].Charge);
        string csv = shell.Ladder.Csv()!;
        char sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(2).ToList();
        Assert.True(rows.Count >= 5);
        Assert.True(rows.Select(r => r.Split(sep).Length).Distinct().Count() == 1, "the rows of the CSV have different numbers of columns");
        string mark = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == "," ? "," : ".";
        Assert.Contains(mark, string.Join(" ", rows[0].Split(sep).Take(9)));

        // everything is in German on the way: the places, the commands
        Assert.NotEqual("Saved", Loc.T("Shell.Saved"));
        Assert.NotEqual("Open a load", Loc.T("Library.OpenALoad"));

        // Esc and Command+S work as in any language
        run.Chord(PhysicalKey.S);
        await run.Until(() => !s.Changed, "the save");
        Assert.True(kg0 < LoadEdit.GetBase(GrtLoadFile.Open(file), Fields.Charge));
        Assert.True(await run.QuitAsync());
    });

    [Fact]
    public void Every_page_and_sheet_fits_the_least_window_in_German_and_closes_with_Esc() => HeadlessUi.RunAsync(async () =>
    {
        using var home = German();
        string file = home.CopyExample(GmpLoads.Examples[0]);
        using var run = home.Start(width: 960, height: 540);
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        run.Settle();
        var bad = new List<string>();
        // these tests measure text with a stand-in font: German wraps a line more or less than the real one, so a few
        // pixels of a scroller's edge belong to the shots tool's --fit (real fonts); a sheet past the window or a row
        // well out of its place shows here
        static bool Box(string l) => l.Contains("past the window")
            || System.Text.RegularExpressions.Regex.Match(l, @"runs (\d+) (below|above) ") is { Success: true } m && int.Parse(m.Groups[1].Value) > 6;

        // the pages: laid out for the window, or scrolling when it is smaller than they were laid out for
        foreach (var page in new[] { Page.Canvas, Page.Ladder, Page.Measured, Page.Library })
        {
            shell.Page = page;
            for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(5); }
            Assert.Equal(page, shell.Page);
            bad.AddRange(FitAudit.Check(run.Window, "de " + page).Where(Box));
        }
        shell.Page = Page.Canvas;
        run.Settle();

        int seen = 0;
        void Sheet(string name, Action open, Func<bool> shown)
        {
            run.Window.FindControl<Avalonia.Controls.Button>("SearchButton")!.Focus(NavigationMethod.Tab);
            run.Settle();
            open();
            run.Settle();
            Assert.True(shown(), $"the {name} sheet did not open");
            bad.AddRange(FitAudit.Sheets(run.Window, "de " + name).Where(Box));
            Assert.True(run.Focused != null, $"the {name} sheet opened with the keys nowhere");
            run.Press(PhysicalKey.Escape);                                // and Esc closes it, nothing else needed
            Assert.False(shown(), $"Esc did not close the {name} sheet");
            Assert.True(run.Focused != null, $"the keys were lost when the {name} sheet closed");
            seen++;
        }
        Sheet("synth", shell.OpenSynth, () => shell.Synth.IsOpen);
        Sheet("bore", shell.OpenBore, () => shell.Bore.IsOpen);
        Sheet("primer-jump", shell.AskPrimerJump, () => shell.Jump.IsOpen);
        Sheet("shortcuts", shell.ShowShortcuts, () => shell.ShortcutsOpen);
        Sheet("about", () => shell.AboutOpen = true, () => shell.AboutOpen);
        Sheet("model", () => shell.ModelOpen = true, () => shell.ModelOpen);
        Sheet("search", () => shell.ShowPalette(), () => shell.Palette.IsOpen);
        Sheet("card", () => _ = shell.SaveCardAsync(), () => shell.CardExtra.IsOpen);
        Assert.Equal(8, seen);
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        Assert.True(await run.QuitAsync());
    });
}
