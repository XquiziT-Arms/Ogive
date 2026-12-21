using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Grt.Core;
using Grt.Core.Import;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Canvas;
using Ogive.Features.Explorer;
using Ogive.Features.Learn;
using Ogive.Features.Notes;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests.Journeys;

/// <summary>The ways in, each a whole task as a person does it, through the real window and view
/// models: Downrange, Spreads, Explorer, Explain, Import, the test plan, goal seek and the trade-off. Each starts from the
/// default Curves view and the button a person would press, does the task, checks the answer against Ogive's own core,
/// and leaves the load as it found it (Import, which adds to it, gives it back with Undo).</summary>
public class WaysInJourney
{
    /// <summary>Ogive with the tour seen, one of GMP's examples open and computed, on the Curves view.</summary>
    static async Task<(Home Home, Run Run)> Open(double width = 1440, double height = 900) => await Open(width, height, null);

    static async Task<(Home Home, Run Run)> Open(double width, double height, Action<string>? fileSeen)
    {
        var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(GmpLoads.Examples.First(e => LoadBc.Of(GrtLoadFile.Open(GmpLoads.Path_(e)).Snapshot()) is { } b && (b.G1 > 0 || b.G7 > 0)));
        var run = home.Start(width: width, height: height);
        Assert.True(run.Shell.OpenPath(file));
        fileSeen?.Invoke(file);
        await run.Computed();
        Assert.Equal(Page.Canvas, run.Shell.Page);
        return (home, run);
    }

    /// <summary>A tool button in the canvas's pin row, by the name a screen reader says.</summary>
    static Button Tool(Run run, string titleKey)
    {
        var tools = run.Find<StackPanel>(p => p.Name == "Tools", "the canvas's tools");
        return tools.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == Loc.T(titleKey))
            ?? throw new Xunit.Sdk.XunitException(titleKey + " is not among the canvas's tools");
    }

    static string Snapshot(Run run) => run.Shell.Session!.Doc.Snapshot().ToString();

    /// <summary>The load's own powder as a database row, renamed and its burn rate scaled (as SynthSheetTests.Powder).</summary>
    static PowderRow Powder(LoadDocument doc, string name, double brp = 1)
    {
        var values = DbEntry.FromLoad("propellant", doc).ToDictionary(x => x.Column, x => x.Value);
        var row = new PowderRow(PowderSearch.OfLoad(doc), true, c => values.GetValueOrDefault(c, ""));
        double ba = double.Parse(values["Ba"], System.Globalization.CultureInfo.InvariantCulture) * brp;
        values["Ba"] = ba.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        values["pname"] = name;
        values["mname"] = "Maker";
        values["lotid"] = "";
        return row with { Info = row.Info with { Name = name, Maker = "Maker", LotId = "", Brp = row.Info.Brp * brp } };
    }

    [Fact]
    public void Downrange_reads_GMPs_clock_from_the_canvas_button_and_remembers_it_after_a_restart() => HeadlessUi.RunAsync(async () =>
    {
        string file = "";
        var (home, run) = await Open(1440, 900, f => file = f);
        using var _home = home;
        string before;
        using (run)
        {
            var shell = run.Shell;
            before = Snapshot(run);
            run.Click(Tool(run, "Downrange.Title"), "the Downrange button");
            var d = shell.Downrange;
            Assert.True(d.IsOpen);
            await run.Until(() => d.HasResult, "the first trajectory");
            var clock = run.Find<CheckBox>(c => AutomationProperties.GetName(c) == Loc.T("Downrange.WindClock"), "the clock tick box");
            run.Click(clock, "the clock tick box");
            Assert.True(d.WindClock);
            Assert.Equal(Loc.T("Downrange.ClockUnit"), d.Direction.Unit);
            d.Wind.Text = "5";
            d.Direction.Text = "3";
            Assert.True(d.Commit());
            await run.Until(() => d.HasResult && d.Result!.Shot.Conditions.WindDirectionDeg == 90, "the 3 o'clock wind");
            var r = d.Result!;
            var core = Ogive.Core.Downrange.Solve(r.Shot, Ogive.Core.Downrange.Ranges(r.Shot.Conditions)!)!;
            Assert.Equal(core.Solution.Rows, r.Solution.Rows);
            Assert.True(Prefs.Load().DownrangeClock);
            d.Close();
            run.Settle();
            Assert.Equal(before, Snapshot(run));
            Assert.False(shell.Session!.Changed);
            Assert.True(await run.QuitAsync());
        }

        // the next start shows the clock again, and the wind kept as 90° shows as 3 o'clock
        using var again = home.Start();
        Assert.True(again.Shell.OpenPath(file));
        await again.Computed();
        again.Shell.OpenDownrange();
        again.Settle();
        Assert.True(again.Shell.Downrange.WindClock);
        Assert.Equal("3", again.Shell.Downrange.Direction.Text);
    });

    [Fact]
    public void Spreads_runs_from_the_canvas_button_on_the_Curves_view() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        string before = Snapshot(run);
        run.Click(Tool(run, "Spreads.Title"), "the Spreads button");
        var sp = run.Shell.Spreads;
        Assert.True(sp.IsOpen);
        var charge = sp.Rows.Single(r => r.Input == McInput.Charge);
        charge.On = true;
        charge.SdText = "0.1";
        sp.SamplesText = "200";
        Assert.True(sp.Commit());
        await sp.Run();
        await run.Until(() => sp.HasResult, "the spread");
        Assert.Equal(200, sp.Result!.Samples);
        Assert.True(sp.Result.Ran > 0);
        sp.Close();
        run.Settle();
        Assert.Equal(before, Snapshot(run));
        Assert.False(run.Shell.Session!.Changed);
    });

    [Fact]
    public void Explorer_finds_powders_from_the_canvas_button_and_opens_one_as_a_new_load() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        await run.DatabaseReady;
        run.Settle();
        string before = Snapshot(run);
        int tabs = run.Shell.Tabs.Count;
        run.Click(Tool(run, "Explorer.Title"), "the Explorer button");
        var ex = run.Shell.Explorer;
        Assert.True(ex.IsOpen);
        var doc = run.Shell.Session!.Doc;
        var powders = new[] { Powder(doc, "Slow", 0.85), Powder(doc, "Own"), Powder(doc, "Quick", 1.15) };
        ex.PowderRows = () => powders;
        await ex.Run();
        Assert.True(ex.HasFinder);
        Assert.Equal(3, ex.Lines.Count);
        foreach (var line in ex.Lines)
        {
            Assert.Equal(FinderCsv.Note(line.Row, withTempData: false), line.Note);
            Assert.DoesNotContain(Loc.T("Explorer.NoTempData"), line.Note);
        }
        var opened = ex.Lines.First(l => l.HasCharge);
        ex.OpenRow(opened);
        run.Settle();
        Assert.False(ex.IsOpen);
        Assert.Equal(tabs + 1, run.Shell.Tabs.Count);
        var first = run.Shell.Tabs[0].Session;
        Assert.Equal(before, first.Doc.Snapshot().ToString());
        Assert.False(first.Changed);
    });

    [Fact]
    public void Explain_says_why_after_an_edit_and_reaches_the_glossary_and_the_safety_page() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        var s = run.Shell.Session!;
        await run.Recomputed(() => s.SetBase(Fields.Charge, LoadEdit.GetBase(s.Doc, Fields.Charge) * 1.01));
        string before = Snapshot(run);
        run.Click(Tool(run, "Learn.Title"), "the Explain button");
        var learn = run.Shell.Learn;
        Assert.True(learn.IsOpen);
        Assert.True(learn.IsWhyTab);
        await learn.Working;
        await run.Until(() => learn.HasWhy, "the why");
        Assert.Contains(learn.WhyLines, l => l.IsInput);
        learn.ChooseTab(learn.Tabs.First(t => t.Id == LearnViewModel.GlossaryTab));
        learn.GlossSearch = "pressure";
        run.Settle();
        Assert.Equal(Glossary.Find("pressure").Select(t => t.Id), learn.GlossLines.Select(l => l.Id));
        Assert.NotEmpty(learn.GlossLines);
        learn.ChooseTab(learn.Tabs.First(t => t.Id == LearnViewModel.HelpTab));
        learn.ChoosePage(learn.Pages.Single(p => p.Id == HelpPages.Safety));
        Assert.Equal(HelpPages.Safety, learn.PageId);
        learn.Close();
        run.Settle();
        Assert.Equal(before, Snapshot(run));
    });

    [Fact]
    public void Import_reads_GMPs_MagnetoSpeed_file_from_the_Measured_page_and_Undo_takes_it_back() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        var shell = run.Shell;
        string csv = Path.Combine(GmpLoads.Root, "validation", "chrono", "09-28-2023.CSV");
        Assert.True(File.Exists(csv));
        string before = Snapshot(run);
        int sheets = Measurements.Sheets(shell.Session!.Doc).Count;
        shell.Page = Page.Measured;
        run.Settle();
        run.Click(run.Find<Button>(b => AutomationProperties.GetName(b) == Loc.T("Import.Action"), "the Import button"), "the Import button");
        var im = shell.Imports;
        Assert.True(im.IsOpen);
        im.Device = im.Devices.Single(d => d.Kind.Device == ImportDevice.MagnetoSpeed);
        im.Pick = _ => Task.FromResult<IReadOnlyList<string>>([csv]);
        await im.BrowseCommand.ExecuteAsync(null);
        await im.Reading;
        await run.Until(() => im.CanAdd, "the file to be read");
        im.Add();
        run.Settle();
        Assert.False(im.IsOpen);
        var now = Measurements.Sheets(shell.Session.Doc);
        Assert.Equal(sheets + 1, now.Count);
        Assert.NotEmpty(now[^1].Charges);
        Assert.Equal(Page.Measured, shell.Page);
        shell.Session.Undo();
        run.Settle();
        Assert.Equal(sheets, Measurements.Sheets(shell.Session.Doc).Count);
        Assert.Equal(before, Snapshot(run));
    });

    [Fact]
    public void A_test_plan_is_made_from_the_Ladder_page_and_is_there_after_a_restart() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        var cu = Format.ChargeUnit(Format.Units(run.Shell.Imperial));
        double kg = LoadEdit.GetBase(run.Shell.Session!.Doc, Fields.Charge);
        string typed = string.Join("; ", new[] { 0.96, 0.98, 1.0 }.Select(f => cu.FromBase(kg * f).ToString("0.0", Loc.Culture)));
        using (run)
        {
            string before = Snapshot(run);
            run.Shell.Page = Page.Ladder;
            run.Settle();
            run.Click(run.Find<Button>(b => AutomationProperties.GetName(b) == Loc.T("Plan.LadderButton"), "the plan button"), "the plan button");
            var plan = run.Shell.Plan;
            Assert.True(plan.IsOpen);
            Assert.True(plan.CanMake);
            plan.NewPlan();
            plan.UseTyped();
            plan.Name = "Ways in";
            plan.ChargesText = typed;
            plan.ShotsText = "3";
            Assert.True(plan.Commit());
            Assert.Equal(3, plan.Selected!.Charges.Count);
            plan.Close();
            run.Settle();
            Assert.Equal(before, Snapshot(run));
            Assert.False(run.Shell.Session!.Changed);
            Assert.True(await run.QuitAsync());
        }
        var kept = RangePlans.Open(new SideStore()).Data.Plans.Single(p => p.Name == "Ways in");
        Assert.Equal(3, kept.Shots);
        Assert.Equal(3, kept.Charges.Count);
    });

    [Fact]
    public void Goal_seek_finds_the_charge_for_a_velocity_and_opens_it_as_a_new_load() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        await run.DatabaseReady;
        run.Settle();
        string before = Snapshot(run);
        int tabs = run.Shell.Tabs.Count;
        run.Click(Tool(run, "Explorer.Title"), "the Explorer button");
        var ex = run.Shell.Explorer;
        ex.ChooseTab(ex.Tabs[1]);
        Assert.True(ex.IsSeekTab);
        var gmp = Interior.Run(run.Shell.Session!.Doc.Snapshot(), new Settings());
        var vu = Format.Units(run.Shell.Imperial).Result(Quantity.Velocity);
        ex.SeekTargetText = Math.Round(vu.FromBase(gmp.MuzzleVelocity * 0.98)).ToString("0", Loc.Culture);
        await ex.FindCharge();
        var found = ex.ChargeResult!;
        Assert.Equal(SeekOutcome.Reached, found.Outcome);
        ex.OpenCharge();
        run.Settle();
        Assert.Equal(tabs + 1, run.Shell.Tabs.Count);
        Assert.Equal(found.Hit.ChargeKg, LoadEdit.GetBase(run.Shell.Session!.Doc, Fields.Charge), 12);
        var first = run.Shell.Tabs[0].Session;
        Assert.Equal(before, first.Doc.Snapshot().ToString());
        Assert.False(first.Changed);
    });

    [Fact]
    public void The_trade_off_charts_a_typed_range_with_velocity_shown_as_the_canvas_shows_it() => HeadlessUi.RunAsync(async () =>
    {
        var (home, run) = await Open();
        using var _home = home;
        using var _run = run;
        await run.DatabaseReady;
        run.Settle();
        string before = Snapshot(run);
        run.Click(Tool(run, "Explorer.Title"), "the Explorer button");
        var ex = run.Shell.Explorer;
        ex.ChooseTab(ex.Tabs[2]);
        var t = ex.Tradeoff;
        var units = Format.Units(run.Shell.Imperial);
        var cu = Format.ChargeUnit(units);
        double kg = LoadEdit.GetBase(run.Shell.Session!.Doc, Fields.Charge);
        t.UseLadder = false;
        t.FromText = cu.FromBase(kg * 0.95).ToString("0.00", Loc.Culture);
        t.ToText = cu.FromBase(kg * 1.02).ToString("0.00", Loc.Culture);
        t.StepsText = "4";
        await t.RunTradeoff();
        Assert.True(t.HasResult, t.RunNote + "|" + t.RangeNote);
        t.AxisPick = t.AxisChoices.Single(c => c.Axis == TradeAxis.Velocity);
        string title = Loc.T("Explorer.Trade.Axis." + TradeAxis.Velocity);
        for (int j = 0; j < 4; j++)
        {
            var r = t.Run!.Rows[0][j];
            string line = t.Chart.Lines[0].Points[j].Readout.Split('\n').Single(l => l.StartsWith(title + " ", StringComparison.Ordinal));
            Assert.Equal($"{title} {Format.Number(Tradeoff.Shown(r, TradeAxis.Velocity, units), 0)} {Tradeoff.Unit(TradeAxis.Velocity, units)}", line);
        }
        ex.Close();
        run.Settle();
        Assert.Equal(before, Snapshot(run));
        Assert.False(run.Shell.Session!.Changed);
    });
}
