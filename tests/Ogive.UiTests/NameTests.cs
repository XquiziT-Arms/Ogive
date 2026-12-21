using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Ogive.SelfTest;
using Xunit;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>Every button, toggle and list row a screen reader stops at says a real name, on every
/// page and in every sheet: never a .NET type name ("Avalonia.Controls.StackPanel") or a record dump
/// ("LadderRow { Index = 0, … }"). The same check runs in the shots tool on each scene (A11).</summary>
public sealed class NameTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits for <paramref name="done"/>, and fails the test when it does not come (a
    /// quiet time-out let the check pass over a screen that never came).</summary>
    static void Wait(Func<bool> done, int ms = 20_000, string what = "the screen")
    {
        for (int waited = 0; waited < ms && !done(); waited += 20) { Thread.Sleep(20); Settle(); }
        Assert.True(done(), $"{what} did not come in {ms / 1000} s");
    }

    static void Pump(Task task, string what) => Wait(() => task.IsCompleted, 20_000, what);

    static bool AnySheet(Window w) => w.GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible);

    [Theory]
    [InlineData(null)]
    [InlineData("ja")]
    public void Every_scene_names_every_button_and_row_in_words(string? lang)
    {
        OnUi(() =>
        {
            string was = Loc.Language;
            if (lang != null) Loc.Use(lang);
            try { Walk(); }
            finally { Loc.Use(was); }
        });
    }

    static void Walk()
    {
        var bad = new List<string>();
        var shell = TestHome.Shell();
        using var _shell = shell;
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        Settle();
        // English names in a Japanese screen: a text the ja file translates, heard in English
        var english = Loc.Language == "en" ? new HashSet<string>() : Loc.Texts("en")
            .Where(kv => Loc.Texts(Loc.Language).TryGetValue(kv.Key, out var t) && t != kv.Value && kv.Value.Any(char.IsLetter))
            .Select(kv => kv.Value).ToHashSet();
        int audited = 0, cards = 0;
        void Scene(string name)
        {
            Settle();
            bad.AddRange(NameAudit.Check(window, name));
            var names = NameAudit.Names(window).ToList();
            audited += names.Count;
            cards += names.Count(n => n.StartsWith("Border = ", StringComparison.Ordinal));   // a sheet's card, heard as a window
            Assert.True(names.Count >= 3, $"{name}: only {names.Count} named controls on screen");
            bad.AddRange(names.Select(n => n[(n.IndexOf(" = ") + 3)..]).Where(english.Contains).Distinct().Select(n => $"NO NAME {name}: '{n}' (English in a {Loc.Language} screen) "));
        }

        Scene("library-first-run");
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload")));
        Wait(() => shell.Session?.Latest is { HasNumbers: true });
        Scene("canvas");
        shell.PinVariant();
        shell.Session!.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * 1.01);
        Wait(() => shell.Canvas.Pins.Count > 0);
        Scene("canvas-pinned");
        foreach (var p in shell.Canvas.Pins.ToList()) p.RemoveCommand.Execute(null);
        shell.Undo();
        foreach (var view in new[] { ResultView.Burn, ResultView.Timing, ResultView.Sense })
        {
            shell.Canvas.View = view;
            Settle();
            if (view == ResultView.Sense) { shell.Canvas.Sensing.Wait(60_000); Settle(); }
            Scene("canvas-" + view);
        }
        shell.Canvas.SenseTogether = true;
        shell.Canvas.SensingPair.Wait(60_000);
        Scene("sensitivity-pair");
        shell.Canvas.SenseTogether = false;
        shell.Canvas.View = ResultView.Curves;
        shell.Canvas.ShowAll = true;
        Scene("all-inputs");

        void Sheet(string name, Action open, Action close)
        {
            open();
            Settle();
            Wait(() => AnySheet(window) || shell.ConfirmOpen, 20_000, $"the {name} sheet");
            Scene(name);
            close();
            Settle();
        }
        Sheet("primer-jump", shell.AskPrimerJump, shell.Jump.Close);
        Sheet("bore", shell.OpenBore, shell.Bore.Close);
        Sheet("assist-pcd", () => shell.OpenAssist(Fields.BulkDensity), shell.AssistPcd.Close);
        Sheet("assist-charge", () => shell.OpenAssist(Fields.Charge), shell.AssistCharge.Close);
        Sheet("assist-start-pressure", () => shell.OpenAssist(Fields.StartPressure), shell.AssistStartPressure.Close);
        Sheet("assist-temp-coeff", () => shell.OpenAssist(Fields.Temperature), shell.AssistTempCoeff.Close);
        Sheet("assist-tail", () => shell.OpenAssist(Fields.TailType), shell.AssistTail.Close);
        Sheet("synth", shell.OpenSynth, shell.Synth.Close);
        Sheet("groups", () =>
        {
            shell.OpenGroups();
            if (shell.Group.NoSheet) shell.Group.NewSheetCommand.Execute(null);
            foreach (var (x, y) in new[] { (0.5, 0.47), (0.56, 0.43), (0.45, 0.4) }) shell.Group.Pick(x, y, remove: false);
        }, shell.Group.Close);
        Sheet("card", () => _ = shell.SaveCardAsync(), shell.CardExtra.Close);
        Sheet("entry", () => shell.KeepEntry("propellant"), () => shell.Entry.Close());
        shell.User.Add("projectile", DbEntry.Blank("projectile").With("pname", "Bullet").With("mname", "Maker"));
        shell.User.Add("propellant", DbEntry.Blank("propellant").With("pname", "Powder").With("mname", "Maker"));
        Sheet("entries", () => _ = shell.OpenEntries("propellant"), () => _ = shell.Entries.Close());
        Sheet("entries-bullet", () =>
        {
            _ = shell.OpenEntries("projectile");
            Settle();
            Wait(() => shell.Entries.Rows.Count > 0, 20_000, "the entries list");
            Pump(shell.Entries.SelectCommand.ExecuteAsync(shell.Entries.Rows[0]), "the entry chosen");
        }, () => _ = shell.Entries.Close());
        Settle();
        if (shell.ConfirmOpen) shell.Answer("cancel");
        // 0.11 sheets: a question with two answers and a red button, a problem notice, the message at the foot
        Sheet("entries-delete", () =>
        {
            _ = shell.OpenEntries("propellant");
            Settle();
            Wait(() => shell.Entries.Rows.Count > 0, 20_000, "the entries list");
            Pump(shell.Entries.SelectCommand.ExecuteAsync(shell.Entries.Rows[0]), "the entry chosen");
            Settle();
            _ = shell.Entries.Delete();
            Settle();
            Assert.True(shell.ConfirmOpen, "the delete question did not open");
        }, () => { if (shell.ConfirmOpen) shell.Answer("cancel"); Settle(); _ = shell.Entries.Close(); });
        Settle();
        if (shell.ConfirmOpen) shell.Answer("cancel");
        Sheet("notice", () => shell.SayProblem("The file could not be saved.", new UnauthorizedAccessException("Access to the path is denied.")),
            () => { Assert.True(shell.ConfirmOpen, "the notice did not open"); shell.Answer("cancel"); });
        shell.Say("Saved.");
        Scene("toast");
        shell.Bnp1 = true;
        Wait(() => shell.Session?.Latest is { HasNumbers: true });
        Sheet("burn-rate", shell.OpenBurnRate, shell.BurnRate.Close);
        Sheet("bnp1-list", () =>
        {
            shell.OpenBnp1List();
            shell.Bnp1List.Listing.Wait(TimeSpan.FromMinutes(1));
            Settle();
            if (!shell.Bnp1List.IsOpen && shell.Session is { } s) shell.Bnp1List.Open(s, []);
        }, shell.Bnp1List.Close);
        shell.Compare = true;
        Settle();
        Scene("compare-gordon");
        shell.Compare = false;
        shell.Bnp1 = false;
        Settle();

        Sheet("palette", () => { shell.ShowPalette(); shell.Palette.Query = "new"; }, shell.Palette.Close);
        Sheet("palette-language", () => shell.ShowPalette("language"), shell.Palette.Close);
        Sheet("about", () => shell.AboutOpen = true, () => shell.AboutOpen = false);
        Sheet("shortcuts", shell.ShowShortcuts, () => shell.ShortcutsOpen = false);
        Sheet("model", () => shell.ModelOpen = true, () => shell.ModelOpen = false);

        // 2.0 access (A8): the sheets that came after 1.0, each with a data folder of its own
        Func<Ogive.Core.Store.SideStore> Own(string name) { var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("names-" + name)); return () => store; }
        shell.Brass.Store = Own("brass"); shell.Plan.Store = Own("plan"); shell.Stock.Store = Own("stock"); shell.Conditions.Store = Own("days");
        shell.Spreads.Store = Own("spreads"); shell.Explorer.Store = Own("explorer"); shell.Downrange.Store = Own("downrange"); shell.YourData.Store = Own("yourdata");
        Sheet("notes", shell.OpenNotes, shell.Notes.Close);
        Sheet("brass", () => { shell.OpenBrass(); shell.Brass.NewLot(); }, shell.Brass.Close);
        Sheet("plan", () => { shell.OpenPlan(); shell.Plan.NewPlan(); }, shell.Plan.Close);
        Sheet("stock", () => { shell.OpenStock(); shell.Stock.NewPowder(); }, shell.Stock.Close);
        Sheet("range-days", () => { shell.OpenConditions(); shell.Conditions.NewDay(); }, shell.Conditions.Close);
        Sheet("spreads", shell.OpenSpreads, shell.Spreads.Close);
        Sheet("explorer", shell.OpenExplorer, shell.Explorer.Close);
        Sheet("downrange", shell.OpenDownrange, shell.Downrange.Close);
        Sheet("your-data", () => shell.OpenYourData(), shell.YourData.Close);
        Sheet("learn-glossary", () => shell.OpenGlossary(), shell.Learn.Close);
        Sheet("learn-help", () => shell.OpenHelp(), shell.Learn.Close);

        // the load with chronograph strings: measured, its ladder, calibration and Auto Fit
        shell.Activate(shell.Tabs.First(t => t.Title.StartsWith("000 30-06")));
        shell.Page = Page.Measured;
        Settle();
        Scene("measured");
        Sheet("import", () => shell.OpenImport(), shell.Imports.Close);   // 2.0 access (A8)
        shell.OpenCalibration();
        Settle();
        if (shell.ConfirmOpen) { Scene("calibration-ask"); shell.Answer("cancel"); }
        else
        {
            Wait(() => !shell.Calib.Computing);
            Scene("calibration");
            _ = shell.Calib.Close();
            Settle();
            if (shell.ConfirmOpen) shell.Answer("secondary");
        }
        shell.OpenAutoFit();
        Wait(() => !shell.AutoFit.Checking, 60_000);
        Scene("autofit");
        shell.AutoFit.Close();
        Settle();

        shell.Page = Page.Ladder;
        shell.Ladder.RefreshNow();
        Settle();
        if (shell.Ladder.Rows.Count > 2) shell.Ladder.Select(1);
        Scene("ladder");
        foreach (var axis in new[] { LadderAxis.SeatingDepth, LadderAxis.BarrelLength })
        {
            shell.Ladder.Axis = axis;
            shell.Ladder.RefreshNow();
            Scene("ladder-" + axis);
        }
        shell.Ladder.Axis = LadderAxis.Charge;
        shell.Ladder.RefreshNow();
        Settle();
        shell.Ladder.TwoInputs = true;
        Settle();
        shell.Ladder.TwoWay.RefreshNow();
        Scene("ladder-grid");
        shell.Ladder.TwoInputs = false;
        Settle();

        shell.Page = Page.Library;
        Scene("library");
        shell.Page = Page.Canvas;
        Settle();

        shell.StartTour();
        for (int step = 1; step < 20 && shell.TourOpen; step++)
        {
            Settle();
            Scene("tour-" + step);
            if (shell.TourLast) break;
            shell.TourNext();
        }
        shell.TourSkip(); shell.TourNext();
        Settle();

        _ = shell.NewLoadAsync();
        Settle();
        Scene("new-load-palette");
        shell.Palette.Close();
        Scene("canvas-empty");
        window.Close();

        // one line per control, with the scenes it was seen in
        var lines = bad.Select(l => l["NO NAME ".Length..]).Select(l => (Scene: l[..l.IndexOf(": ")], What: l[(l.IndexOf(": ") + 2)..]))
            .GroupBy(x => System.Text.RegularExpressions.Regex.Replace(x.What, @"'\w+ \{.*?' ", "'(record)' ")).Select(g => $"{g.Key} in {string.Join(", ", g.Select(x => x.Scene).Distinct().Take(4))}{(g.Count() > 4 ? ", …" : "")}").ToList();
        Assert.True(cards >= 20, $"only {cards} sheet cards heard by name");
        Assert.True(audited >= 3000, $"only {audited} named controls heard in all the scenes");
        Assert.True(lines.Count == 0, $"{lines.Count} controls say no name or a name that is not words:\n" + string.Join("\n", lines));
    }

    [Fact]
    public void The_check_catches_a_type_name_and_a_record_dump()
    {
        Assert.Equal("a type name", NameAudit.Bad("Avalonia.Controls.StackPanel"));
        Assert.Equal("a type name", NameAudit.Bad("Ogive.Controls.Icon"));
        Assert.Equal("a record dump", NameAudit.Bad("LadderRow { Index = 0, Charge = 41.3 }"));
        Assert.Equal("a text key with no text", NameAudit.Bad("Ladder.OfLimitSpoken"));
        Assert.Equal("empty", NameAudit.Bad(" "));
        Assert.Equal("unfilled", NameAudit.Bad("Step {0}"));
        Assert.Null(NameAudit.Bad("Search or jump to…"));
        Assert.Null(NameAudit.Bad("Step 3, 41.3 gr, 58,400 psi"));
        Assert.Null(NameAudit.Bad("e.g. 0.264"));
    }
}
