using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Where the keyboard is when a question or a sheet opens, and where it goes when that
/// closes. These run the real main window on a headless Avalonia (see <see cref="HeadlessUi"/>).</summary>
public sealed class FocusTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    internal static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    internal static (MainWindow Window, ShellViewModel Shell, Button Anchor) Start()
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
        var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
        window.Show();
        Settle();
        var anchor = window.FindControl<Button>("SearchButton")!;
        anchor.Focus(NavigationMethod.Tab);
        Settle();
        Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
        return (window, shell, anchor);
    }

    internal static bool Inside(Window w, Control? view)
    {
        var f = w.FocusManager!.GetFocusedElement() as Visual;
        return view != null && f != null && (ReferenceEquals(f, view) || view.IsVisualAncestorOf(f));
    }

    internal static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key switch { Key.Tab => PhysicalKey.Tab, _ => PhysicalKey.None }, mods);
        w.KeyReleaseQwerty(key switch { Key.Tab => PhysicalKey.Tab, _ => PhysicalKey.None }, mods);
        Settle();
    }

    static (ShellViewModel Shell, int Over) PastTheLimit(ShellViewModel shell)
    {
        shell.Page = Ogive.Features.Shell.Page.Ladder;
        var ladder = shell.Ladder;
        ladder.RefreshNow();
        double to = double.Parse(ladder.To.Text, Loc.Culture);
        for (int i = 0; i < 12 && !ladder.Sweep!.Points.Any(p => p.Valid && p.Sim.Level == PressureLevel.Over); i++)
        {
            to *= 1.06;
            Assert.True(ladder.To.Commit(to.ToString(Loc.Culture)));
            ladder.RefreshNow();
        }
        return (shell, Enumerable.Range(0, ladder.Sweep!.Points.Count).First(i => ladder.Sweep.Points[i].Valid && ladder.Sweep.Points[i].Sim.Level == PressureLevel.Over));
    }

    [Fact]
    public void The_over_limit_question_opens_on_Cancel_keeps_Tab_inside_and_gives_the_keys_back()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, over) = PastTheLimit(shell);
            var back = window.FindControl<Button>("SearchButton")!;
            back.Focus(NavigationMethod.Tab);
            Settle();
            shell.Ladder.Select(over);
            var question = shell.ApplyLadderStepCommand.ExecuteAsync(null);
            Settle();
            Assert.True(shell.ConfirmOpen);
            var cancel = window.FindControl<Button>("ConfirmCancel")!;
            Assert.Same(cancel, window.FocusManager!.GetFocusedElement());     // Cancel, never "Set it anyway"
            for (int i = 0; i < 6; i++) { Press(window, Key.Tab); Assert.True(window.ConfirmHasFocus, "Tab " + i); }
            for (int i = 0; i < 6; i++) { Press(window, Key.Tab, RawInputModifiers.Shift); Assert.True(window.ConfirmHasFocus, "Shift+Tab " + i); }
            double charge = shell.Session!.GetBase(Fields.Charge);
            shell.Answer("cancel");
            Settle();
            Assert.True(question.IsCompleted);
            Assert.Equal(charge, shell.Session.GetBase(Fields.Charge));         // the question changed nothing
            Assert.Same(back, window.FocusManager.GetFocusedElement());         // the keys are where they were
            window.Close();
        });
    }

    /// <summary>Opens the sheet named <paramref name="which"/> (see <see cref="Sheets"/>): whether it is open, how to
    /// close it, and its view. It is shared with <see cref="SheetTests"/>.</summary>
    internal static (Func<bool> Open, Action Close, Func<Control?> View) OpenSheet(string which, MainWindow window, ShellViewModel shell)
    {
        Func<bool> open;
        Action close;
        Func<Control?> view;
        switch (which)
        {
            case "about": shell.ShowAboutCommand.Execute(null); open = () => shell.AboutOpen; close = () => shell.AboutOpen = false; view = () => Find<Ogive.Features.About.AboutView>(window); break;
            case "model": shell.ModelOpen = true; open = () => shell.ModelOpen; close = () => shell.ModelOpen = false; view = () => window.FindControl<Panel>("ModelPanel"); break;
            case "shortcuts": shell.ShowShortcuts(); open = () => shell.ShortcutsOpen; close = () => shell.ShortcutsOpen = false; view = () => Find<ShortcutsView>(window); break;
            case "palette": shell.ShowPalette(); open = () => shell.Palette.IsOpen; close = shell.Palette.Close; view = () => Find<Ogive.Features.Palette.PaletteView>(window); break;
            case "bore": shell.OpenBore(); open = () => shell.Bore.IsOpen; close = shell.Bore.Close; view = () => Find<Ogive.Features.Bore.BoreView>(window); break;
            case "synth": shell.OpenSynth(); open = () => shell.Synth.IsOpen; close = shell.Synth.Close; view = () => Find<Ogive.Features.Synth.SynthView>(window); break;
            case "groups": shell.OpenGroups(); open = () => shell.Group.IsOpen; close = shell.Group.Close; view = () => Find<Ogive.Features.Group.GroupView>(window); break;
            case "assist": shell.OpenAssist(Fields.BulkDensity); open = () => shell.AssistPcd.IsOpen; close = shell.AssistPcd.Close; view = () => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => ReferenceEquals(c.DataContext, shell.AssistPcd) && c.IsEffectivelyVisible); break;
            // the other four assistants, the primer jump question, the entry sheet and the OBT Auto Fit
            case "assist-charge": return Assist(Fields.Charge, shell.AssistCharge);
            case "assist-start": return Assist(Fields.StartPressure, shell.AssistStartPressure);
            case "assist-temp": return Assist(Fields.Temperature, shell.AssistTempCoeff);
            case "assist-tail": return Assist(Fields.TailType, shell.AssistTail);
            case "jump":
                shell.AskPrimerJump();
                if (!shell.Jump.IsOpen) shell.Jump.Open(false, "x", () => { });   // the example's jump is unlocked already: the sheet itself
                open = () => shell.Jump.IsOpen; close = shell.Jump.Close; view = () => Find<Ogive.Features.Jump.JumpView>(window); break;
            case "entry": shell.KeepEntry("powder"); open = () => shell.Entry.IsOpen; close = shell.Entry.Close; view = () => Find<Ogive.Features.Entry.EntryView>(window); break;
            case "autofit":   // on a load with measured charges, as the 30-06 example has
                Assert.True(shell.OpenPath(GmpLoads.Path_("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload")));
                Settle();
                shell.OpenAutoFit(); open = () => shell.AutoFit.IsOpen; close = shell.AutoFit.Close; view = () => Find<Ogive.Features.AutoFit.AutoFitView>(window); break;
            case "bnp1list":
                shell.Bnp1 = true;
                shell.OpenBnp1List();
                // the list is built off the UI thread (0.10) and its answer posted back: wait for it, so whether the
                // sheet is still open no longer depends on timing (with no BNP1 powders it closes and says so)
                shell.Bnp1List.Listing.Wait(TimeSpan.FromMinutes(1));
                Settle();
                if (!shell.Bnp1List.IsOpen && shell.Session is { } s) shell.Bnp1List.Open(s, []);   // then its own empty state
                open = () => shell.Bnp1List.IsOpen; close = shell.Bnp1List.Close; view = () => Find<Ogive.Features.Bnp1List.Bnp1ListView>(window);
                break;
            case "entries": _ = shell.OpenEntries(); open = () => shell.Entries.IsOpen; close = () => _ = shell.Entries.Close(); view = () => Find<Ogive.Features.Entries.EntriesView>(window); break;
            case "card": _ = shell.SaveCardAsync(); open = () => shell.CardExtra.IsOpen; close = shell.CardExtra.Close; view = () => Find<Ogive.Features.CardExtra.CardExtraView>(window); break;
            case "calib":   // the sheet when the load has measured charges, else the question that offers load files
                shell.OpenCalibration();
                Settle();
                if (shell.ConfirmOpen) { open = () => shell.ConfirmOpen; close = () => shell.Answer("cancel"); view = () => window.FindControl<Border>("ConfirmBox"); }
                else { open = () => shell.Calib.IsOpen; close = () => _ = shell.Calib.Close(); view = () => Find<Ogive.Features.Calib.CalibView>(window); }
                break;
            // 2.0 access (A8): the sheets that came after 1.0, each with a data folder of its own
            case "notes": shell.OpenNotes(); open = () => shell.Notes.IsOpen; close = shell.Notes.Close; view = () => Find<Ogive.Features.Notes.NotesView>(window); break;
            case "import": shell.OpenImport(); open = () => shell.Imports.IsOpen; close = shell.Imports.Close; view = () => Find<Ogive.Features.Import.ImportView>(window); break;
            case "brass": shell.Brass.Store = Own("brass"); shell.OpenBrass(); open = () => shell.Brass.IsOpen; close = shell.Brass.Close; view = () => Find<Ogive.Features.Brass.BrassView>(window); break;
            case "plan": shell.Plan.Store = Own("plan"); shell.OpenPlan(); open = () => shell.Plan.IsOpen; close = shell.Plan.Close; view = () => Find<Ogive.Features.Plan.PlanView>(window); break;
            case "stock": shell.Stock.Store = Own("stock"); shell.OpenStock(); open = () => shell.Stock.IsOpen; close = shell.Stock.Close; view = () => Find<Ogive.Features.Stock.StockView>(window); break;
            case "days": shell.Conditions.Store = Own("days"); shell.OpenConditions(); open = () => shell.Conditions.IsOpen; close = shell.Conditions.Close; view = () => Find<Ogive.Features.Conditions.ConditionsView>(window); break;
            case "spreads": shell.Spreads.Store = Own("spreads"); shell.OpenSpreads(); open = () => shell.Spreads.IsOpen; close = shell.Spreads.Close; view = () => Find<Ogive.Features.Spreads.SpreadsView>(window); break;
            case "explorer": shell.Explorer.Store = Own("explorer"); shell.OpenExplorer(); open = () => shell.Explorer.IsOpen; close = shell.Explorer.Close; view = () => Find<Ogive.Features.Explorer.ExplorerView>(window); break;
            case "downrange": shell.Downrange.Store = Own("downrange"); shell.OpenDownrange(); open = () => shell.Downrange.IsOpen; close = shell.Downrange.Close; view = () => Find<Ogive.Features.Downrange.DownrangeView>(window); break;
            case "yourdata": shell.YourData.Store = Own("yourdata"); shell.OpenYourData(); open = () => shell.YourData.IsOpen; close = shell.YourData.Close; view = () => Find<Ogive.Features.YourData.YourDataView>(window); break;
            case "learn": shell.OpenGlossary(); open = () => shell.Learn.IsOpen; close = shell.Learn.Close; view = () => Find<Ogive.Features.Learn.LearnView>(window); break;
            // Rifles and the Workup guide, each with a data folder of its own
            case "rifles": shell.Rifles.Store = Own("rifles"); shell.OpenRifles(); open = () => shell.Rifles.IsOpen; close = shell.Rifles.Close; view = () => Find<Ogive.Features.Rifles.RiflesView>(window); break;
            case "workup": shell.Rifles.Store = shell.Workup.Store = Own("workup"); shell.OpenWorkup(); open = () => shell.Workup.IsOpen; close = shell.Workup.Close; view = () => Find<Ogive.Features.Workup.WorkupView>(window); break;
            // 3.4: Batch, Cases and Manual check, each with a data folder of its own
            case "batch": shell.Batch.Store = Own("batch"); shell.OpenBatch(); open = () => shell.Batch.IsOpen; close = shell.Batch.Close; view = () => Find<Ogive.Features.Batch.BatchView>(window); break;
            case "cases": shell.Cases.Store = Own("cases"); shell.OpenCases(); open = () => shell.Cases.IsOpen; close = shell.Cases.Close; view = () => Find<Ogive.Features.Cases.CasesView>(window); break;
            case "yours": shell.OpenYours(); open = () => shell.Yours.IsOpen; close = shell.Yours.Close; view = () => Find<Ogive.Features.Yours.YoursView>(window); break;
            case "manual": shell.Manual.Store = Own("manual"); shell.OpenManual(); open = () => shell.Manual.IsOpen; close = shell.Manual.Close; view = () => Find<Ogive.Features.Manual.ManualView>(window); break;
            // 4.4: Bullets, Paper, the barrel length planner and Lots, each with a data folder of its own
            case "bullets": shell.Bullets.Store = shell.Rifles.Store = Own("bullets"); shell.OpenBullets(); open = () => shell.Bullets.IsOpen; close = shell.Bullets.Close; view = () => Find<Ogive.Features.Bullets.BulletsView>(window); break;
            case "paper":
                shell.PaperSheet.Store = shell.Rifles.Store = shell.Workup.Store = shell.Brass.Store = Own("paper");
                shell.PaperSheet.RunWork = work => Task.FromResult(work());
                shell.OpenPaper(Ogive.Features.Paper.PaperKind.Labels);
                open = () => shell.PaperSheet.IsOpen; close = shell.PaperSheet.Close; view = () => Find<Ogive.Features.Paper.PaperView>(window); break;
            case "barrel": shell.Barrel.RunWork = work => Task.FromResult(work()); shell.OpenBarrel(); open = () => shell.Barrel.IsOpen; close = shell.Barrel.Close; view = () => Find<Ogive.Features.BarrelPlanner.BarrelView>(window); break;
            case "lots": shell.Lots.Store = Own("lots"); shell.OpenLots(); open = () => shell.Lots.IsOpen; close = shell.Lots.Close; view = () => Find<Ogive.Features.Lots.LotsView>(window); break;
            // 5.4: Patterns in your data, the typo check, the moving-in wizard (looking nowhere: the
            // tests never set its places) and the edit history
            case "insights": shell.Insights.Store = Own("insights"); shell.OpenInsights(); open = () => shell.Insights.IsOpen; close = shell.Insights.Close; view = () => Find<Ogive.Features.Insights.InsightsView>(window); break;
            case "typo": shell.Typo.Store = Own("typo"); shell.OpenTypo(); open = () => shell.Typo.IsOpen; close = shell.Typo.Close; view = () => Find<Ogive.Features.Typo.TypoView>(window); break;
            case "movein":
                shell.OpenMoveIn();
                for (int w = 0; w < 10_000 && !shell.MoveIn.Look.IsCompleted; w += 20) { Thread.Sleep(20); Settle(); }
                open = () => shell.MoveIn.IsOpen; close = shell.MoveIn.Close; view = () => Find<Ogive.Features.MoveIn.MoveInView>(window); break;
            case "edithistory": shell.OpenEditHistory(); open = () => shell.EditHistory.IsOpen; close = shell.EditHistory.Close; view = () => Find<Ogive.Features.Editing.EditHistoryView>(window); break;
            // the side sheets to 49, each on a data folder of its own
            case "range-hands": shell.RangeHands.Store = Own(which); shell.OpenRangeHands(); open = () => shell.RangeHands.IsOpen; close = shell.RangeHands.Close; view = () => Find<Ogive.Features.RangeHands.RangeHandsView>(window); break;
            case "group-stats": shell.GroupStats.Store = Own(which); shell.OpenGroupStats(); open = () => shell.GroupStats.IsOpen; close = shell.GroupStats.Close; view = () => Find<Ogive.Features.GroupStats.GroupStatsView>(window); break;
            case "traces": shell.Traces.Store = Own(which); shell.OpenTraces(); open = () => shell.Traces.IsOpen; close = shell.Traces.Close; view = () => Find<Ogive.Features.Traces.TracesView>(window); break;
            case "equipment": shell.Equipment.Store = Own(which); shell.OpenEquipment(); open = () => shell.Equipment.IsOpen; close = shell.Equipment.Close; view = () => Find<Ogive.Features.Equipment.EquipmentView>(window); break;
            case "handguns": shell.Handguns.Store = Own(which); shell.OpenHandguns(); open = () => shell.Handguns.IsOpen; close = shell.Handguns.Close; view = () => Find<Ogive.Features.Handguns.HandgunsView>(window); break;
            case "cast": shell.Cast.Store = Own(which); shell.OpenCast(); open = () => shell.Cast.IsOpen; close = shell.Cast.Close; view = () => Find<Ogive.Features.Cast.CastView>(window); break;
            // (the side files on a data folder of their own)
            case "weather": shell.Weather.Store = Own(which); shell.OpenWeather(); open = () => shell.Weather.IsOpen; close = shell.Weather.Close; view = () => Find<Ogive.Features.Weather.WeatherView>(window); break;
            case "lessons": shell.OpenLessons(); open = () => shell.Lessons.IsOpen; close = shell.Lessons.Close; view = () => Find<Ogive.Features.Lessons.LessonsView>(window); break;
            case "access": shell.OpenAccess(); open = () => shell.Access.IsOpen; close = shell.Access.Close; view = () => Find<Ogive.Features.Access.AccessView>(window); break;
            case "optics": shell.Optics.Store = Own(which); shell.OpenOptics(); open = () => shell.Optics.IsOpen; close = shell.Optics.Close; view = () => Find<Ogive.Features.Optics.OpticsView>(window); break;
            case "second-opinion": shell.OpenSecondOpinion(); open = () => shell.SecondOpinion.IsOpen; close = shell.SecondOpinion.Close; view = () => Find<Ogive.Features.SecondOpinion.SecondOpinionView>(window); break;
            case "wildcat": shell.OpenWildcat(); open = () => shell.Wildcat.IsOpen; close = shell.Wildcat.Close; view = () => Find<Ogive.Features.Wildcat.WildcatView>(window); break;
            case "bulletdrag": shell.OpenBulletDrag(); open = () => shell.BulletDrag.IsOpen; close = shell.BulletDrag.Close; view = () => Find<Ogive.Features.BulletDrag.BulletDragView>(window); break;
            case "privacy": shell.Privacy.Store = Own(which); shell.OpenPrivacy(); open = () => shell.Privacy.IsOpen; close = shell.Privacy.Close; view = () => Find<Ogive.Features.Privacy.PrivacyView>(window); break;
            case "transfer": shell.Transfer.Store = Own(which); shell.Transfer.PrefsFile = () => System.IO.Path.Combine(TestHome.NewFolder("focus-transfer"), "prefs.json"); shell.OpenTransfer(); open = () => shell.Transfer.IsOpen; close = shell.Transfer.Close; view = () => Find<Ogive.Features.Transfer.TransferView>(window); break;
            case "profiles": shell.Profiles.Service = () => new Ogive.Core.Profiles.ProfileService(TestHome.NewFolder("focus-profiles")); shell.OpenProfiles(); open = () => shell.Profiles.IsOpen; close = shell.Profiles.Close; view = () => Find<Ogive.Features.Profiles.ProfilesView>(window); break;
            // The sheets, each on a data folder of its own
            case "checklists": shell.Checklists.Store = Own(which); shell.OpenChecklists(); open = () => shell.Checklists.IsOpen; close = shell.Checklists.Close; view = () => Find<Ogive.Features.Checklists.ChecklistsView>(window); break;
            case "brass-life": shell.Brass.Store = Own(which); shell.OpenBrassLife(); open = () => shell.Brass.IsOpen; close = shell.Brass.Close; view = () => Find<Ogive.Features.Brass.BrassView>(window); break;
            case "costs":
                shell.Stock.Store = shell.Brass.Store = Own(which);
                shell.OpenStock();
                shell.Stock.SelectId(Ogive.Features.Stock.StockViewModel.CostsId);
                open = () => shell.Stock.IsOpen; close = shell.Stock.Close; view = () => Find<Ogive.Features.Stock.StockView>(window); break;
            case "flat-spots": shell.OpenFlatSpots(); open = () => shell.FlatSpots.IsOpen; close = shell.FlatSpots.Close; view = () => Find<Ogive.Features.FlatSpots.FlatSpotsView>(window); break;
            case "suppressor": shell.Suppressor.Store = Own(which); shell.OpenSuppressor(); open = () => shell.Suppressor.IsOpen; close = shell.Suppressor.Close; view = () => Find<Ogive.Features.Suppressor.SuppressorView>(window); break;
            case "db-change": shell.DbChange.Store = Own(which); shell.OpenDbChange(); open = () => shell.DbChange.IsOpen; close = shell.DbChange.Close; view = () => Find<Ogive.Features.DbChange.DbChangeView>(window); break;
            case "match": shell.Match.Store = Own(which); shell.OpenMatches(); open = () => shell.Match.IsOpen; close = shell.Match.Close; view = () => Find<Ogive.Features.Match.MatchView>(window); break;
            // The season summary (read only, on a data folder of its own)
            case "season": shell.Season.Store = Own(which); shell.OpenSeason(); open = () => shell.Season.IsOpen; close = shell.Season.Close; view = () => Find<Ogive.Features.Season.SeasonView>(window); break;
            // The Find (on a data folder of its own) and the trust sheet (over the open load)
            case "find": shell.Find.Store = Own(which); shell.OpenFind(); open = () => shell.Find.IsOpen; close = shell.Find.Close; view = () => Find<Ogive.Features.Find.FindView>(window); break;
            case "trust": shell.OpenTrust(); open = () => shell.Trust.IsOpen; close = shell.Trust.Close; view = () => Find<Ogive.Features.Trust.TrustView>(window); break;
            default: shell.Bnp1 = true; shell.OpenBurnRate(); open = () => shell.BurnRate.IsOpen; close = shell.BurnRate.Close; view = () => Find<Ogive.Features.BurnRate.BurnRateView>(window); break;
        }
        return (open, close, view);

        Func<Ogive.Core.Store.SideStore> Own(string name)
        {
            var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("sheet-" + name));
            return () => store;
        }

        (Func<bool>, Action, Func<Control?>) Assist(FieldDef field, Ogive.Features.Assist.AssistSheet sheet)
        {
            shell.OpenAssist(field);
            return (() => sheet.IsOpen, sheet.Close, () => window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => ReferenceEquals(c.DataContext, sheet) && c.IsEffectivelyVisible));
        }
    }

    public static IEnumerable<object[]> Sheets() => new[] { "about", "shortcuts", "model", "palette", "bore", "synth", "groups", "assist", "bnp1list", "burnrate", "entries", "card", "calib", "assist-charge", "assist-start", "assist-temp", "assist-tail", "jump", "entry", "autofit",
        "notes", "import", "brass", "plan", "stock", "days", "spreads", "explorer", "downrange", "yourdata", "learn", "rifles", "workup", "batch", "cases", "manual",
        "yours", "bullets", "paper", "barrel", "lots", "insights", "typo", "movein", "edithistory",
        "range-hands", "group-stats", "traces", "equipment", "handguns", "cast",
        "weather", "lessons", "access", "optics", "second-opinion", "wildcat", "bulletdrag", "privacy", "profiles", "transfer",
        "checklists", "brass-life", "costs", "flat-spots", "suppressor", "match", "season", "db-change", "find", "trust" }.Select(n => new object[] { n });

    [Theory]
    [MemberData(nameof(Sheets))]
    public void A_sheet_opens_with_the_keys_inside_and_gives_them_back_when_it_closes(string which)
    {
        OnUi(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            var (open, close, view) = OpenSheet(which, window, shell);
            Settle();
            Assert.True(open(), which + " did not open (review of 0.11.0, N24: fails, no longer skips)");
            var v = view();
            Assert.NotNull(v);
            Assert.True(Inside(window, v), which + ": the keys are not inside the sheet; focus is on " + window.FocusManager!.GetFocusedElement());
            close();
            Settle();
            Assert.False(open());
            Assert.True(ReferenceEquals(anchor, window.FocusManager!.GetFocusedElement()), which + ": the keys did not come back; focus is on " + window.FocusManager.GetFocusedElement());
            Assert.True(anchor.Classes.Contains(":focus-visible"), which + ": the keys came back without their ring (they were reached by Tab)");
            window.Close();
        });
    }

    [Fact]
    public void The_UBCS_chart_over_Your_entries_takes_the_keys_and_gives_them_back_to_its_button()
    {
        OnUi(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            shell.User.Add("projectile", DbEntry.Blank("projectile").With("pname", "Bullet").With("mname", "Maker"));
            _ = shell.OpenEntries("projectile");
            Settle();
            Assert.True(shell.Entries.IsOpen);
            var entries = Find<Ogive.Features.Entries.EntriesView>(window)!;
            var chartButton = entries.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is Ogive.Features.Entries.EntryExtraViewModel { IsChart: true } && b.IsEffectivelyVisible);
            Assert.NotNull(chartButton);
            chartButton.Focus(NavigationMethod.Tab);
            Settle();
            chartButton.Command!.Execute(null);
            Settle();
            Assert.True(shell.Entries.ChartOpen);
            var layer = entries.FindControl<Panel>("ChartLayer")!;
            Assert.True(Inside(window, layer), "the keys are not in the chart; focus is on " + window.FocusManager!.GetFocusedElement());
            shell.Entries.CloseChartCommand.Execute(null);
            Settle();
            Assert.False(shell.Entries.ChartOpen);
            Assert.Same(chartButton, window.FocusManager!.GetFocusedElement());     // back on the button, not lost
            Assert.Contains(":focus-visible", chartButton.Classes);                   // with its ring: it was reached by Tab
            _ = shell.Entries.Close();
            Settle();
            Assert.Same(anchor, window.FocusManager.GetFocusedElement());          // and Your entries gives them back too
            window.Close();
        });
    }

    [Fact]
    public void A_sheet_left_open_in_another_window_does_not_keep_the_keys_from_coming_back()
    {
        OnUi(() =>
        {
            var (other, otherShell, _) = Start();
            using var _other = otherShell;
            otherShell.ShowAboutCommand.Execute(null);
            Settle();
            Assert.True(otherShell.AboutOpen);
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            shell.ShowShortcuts();
            Settle();
            shell.ShortcutsOpen = false;
            Settle();
            Assert.Same(anchor, window.FocusManager!.GetFocusedElement());
            window.Close();
            other.Close();
        });
    }

    /// <summary>A sheet opened by a click gives its first control the keys quietly, with no ring (the
    /// card sheet's A4 segment drew one on first open); opened from the keyboard, the ring shows where they went.</summary>
    [Fact]
    public void A_sheet_opened_by_a_click_takes_the_keys_without_the_ring()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            Control Opened()
            {
                _ = shell.SaveCardAsync();
                Settle();
                Assert.True(shell.CardExtra.IsOpen);
                var f = window.FocusManager!.GetFocusedElement() as Control;
                Assert.NotNull(f);
                Assert.True(Inside(window, f), "the keys are not in the card sheet");
                return f!;
            }
            window.MouseDown(new Point(600, 400), MouseButton.Left);
            window.MouseUp(new Point(600, 400), MouseButton.Left);
            Settle();
            var clicked = Opened();
            Assert.DoesNotContain(":focus-visible", clicked.Classes);
            shell.CardExtra.Close();
            Settle();
            window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
            Settle();
            var keyed = Opened();
            Assert.Contains(":focus-visible", keyed.Classes);
            shell.CardExtra.Close();
            Settle();

            // the question box follows the same rule
            Control Asked()
            {
                shell.SayProblem("The file could not be saved.", new UnauthorizedAccessException("Access to the path is denied."));
                Settle();
                Assert.True(shell.ConfirmOpen);
                var f = window.FocusManager!.GetFocusedElement() as Control;
                Assert.Equal("ConfirmCancel", f?.Name);
                return f!;
            }
            window.MouseDown(new Point(600, 400), MouseButton.Left);
            window.MouseUp(new Point(600, 400), MouseButton.Left);
            Settle();
            Assert.DoesNotContain(":focus-visible", Asked().Classes);
            shell.Answer("cancel");
            Settle();
            window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
            Settle();
            Assert.Contains(":focus-visible", Asked().Classes);
            shell.Answer("cancel");
            window.Close();
        });
    }

    /// <summary>The model panel is registered once, not again on every layout pass of the bar.</summary>
    [Fact]
    public void The_model_panel_is_registered_once_however_often_the_window_is_laid_out()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var panel = window.FindControl<Panel>("ModelPanel")!;
            Assert.Equal(1, Ogive.Controls.SheetFocus.Registrations(panel));
            for (int i = 0; i < 20; i++) { window.Width = 1000 + 20 * (i % 10); Settle(); }
            shell.Say("toast");
            Settle();
            Assert.Equal(1, Ogive.Controls.SheetFocus.Registrations(panel));
            Ogive.Controls.SheetFocus.GiveBack(panel);                          // a second call is ignored
            Ogive.Controls.SheetFocus.FocusFirstOnShow(panel);
            Assert.Equal(1, Ogive.Controls.SheetFocus.Registrations(panel));
            window.Close();
        });
    }

    /// <summary>The card has Kolbe's options only while Kolbe's model runs.</summary>
    [Fact]
    public void Kolbes_options_show_only_under_Kolbes_model_and_give_the_keys_to_Gordons()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var card = window.FindControl<Border>("ModelCard")!;
            var options = window.FindControl<StackPanel>("ModelOptions")!;
            Assert.False(shell.Bnp1);
            shell.ModelOpen = true;
            Settle();
            Assert.False(options.IsVisible);
            double small = card.Bounds.Height;

            shell.Bnp1 = true;
            Settle();
            Assert.True(options.IsEffectivelyVisible);
            Assert.True(options.IsEffectivelyEnabled);
            Assert.True(card.Bounds.Height > small + 100, $"{small} to {card.Bounds.Height}");

            var covolume = options.GetVisualDescendants().OfType<Button>().Last();
            covolume.Focus(NavigationMethod.Tab);
            Settle();
            Assert.Same(covolume, window.FocusManager!.GetFocusedElement());
            shell.Bnp1 = false;
            Settle();
            Assert.False(options.IsVisible);
            Assert.True(shell.ModelOpen);
            Assert.Same(window.FindControl<Button>("ModelGordon"), window.FocusManager!.GetFocusedElement());
            window.Close();
        });
    }

    /// <summary>Tab and Shift+Tab stay in the tour's card, so Enter and Space never work the
    /// controls under its scrim.</summary>
    [Fact]
    public void The_tour_keeps_Tab_inside_its_card()
    {
        OnUi(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            shell.StartTour();
            Settle();
            for (int step = 0; step < 2; step++)
            {
                var tour = Find<Ogive.Features.Tour.TourView>(window);
                Assert.NotNull(tour);
                var card = tour.FindControl<Border>("Card")!;
                Assert.True(Inside(window, card), $"step {step}: the keys are not in the tour; focus is on " + (window.FocusManager!.GetFocusedElement() as Control)?.Name + " " + window.FocusManager!.GetFocusedElement());
                for (int i = 0; i < 6; i++) { Press(window, Key.Tab); Assert.True(Inside(window, card), $"step {step}, Tab {i}: focus is on " + window.FocusManager!.GetFocusedElement()); }
                for (int i = 0; i < 6; i++) { Press(window, Key.Tab, RawInputModifiers.Shift); Assert.True(Inside(window, card), $"step {step}, Shift+Tab {i}: focus is on " + window.FocusManager!.GetFocusedElement()); }
                Assert.True(shell.TourOpen);
                Assert.False(shell.ModelOpen);
                shell.TourNext();
                Settle();
            }
            shell.TourSkip(); shell.TourNext();
            Settle();
            Assert.False(shell.TourOpen);
            Assert.Same(anchor, window.FocusManager!.GetFocusedElement());     // the keys are where they were
            window.Close();
        });
    }

    /// <summary>The integrated window (every round's controls together): on an open load the tour finds all eight of
    /// its targets, so no stop is dropped.</summary>
    [Fact]
    public void The_tour_finds_every_target_on_an_open_load()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.StartTour();
            var seen = new List<string>();
            for (int i = 0; i < 20 && shell.TourOpen; i++)
            {
                Settle();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                seen.Add(shell.TourId);
                if (shell.TourLast) break;
                shell.TourNext();
            }
            Assert.Equal(ShellViewModel.TourAll, seen);
            shell.TourSkip(); shell.TourNext();
            window.Close();
        });
    }

    internal static T? Find<T>(Window w) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible);

    /// <summary>A sheet's view, made now if its sheet has not opened yet (the window makes each on first open).</summary>
    internal static T Made<T>(Window w) where T : Control =>
        (T)w.GetVisualDescendants().OfType<Ogive.Controls.LazyView>().First(l => l.View == typeof(T)).Build()!;

    [Fact]
    public void A_field_tooltip_opens_from_the_keyboard_beside_the_field_and_closes_when_the_keys_leave()
    {
        OnUi(() =>
        {
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            var tipped = window.GetVisualDescendants().OfType<Control>().Where(c => c is Button && ToolTip.GetTip(c) != null && c.IsEffectivelyVisible && c.Focusable && c != anchor).ToList();
            Assert.NotEmpty(tipped);
            var target = tipped[0];
            Assert.False(ToolTip.GetIsOpen(target));
            target.Focus(NavigationMethod.Tab);
            Settle();
            Assert.True(ToolTip.GetIsOpen(target));                                       // a Tab shows the tip
            Assert.Equal(Ogive.Controls.KeyboardTips.Placement, ToolTip.GetPlacement(target));   // beside the control
            anchor.Focus(NavigationMethod.Tab);
            Settle();
            Assert.False(ToolTip.GetIsOpen(target));                                      // leaving takes it away
            Assert.Equal(PlacementMode.Pointer, ToolTip.GetPlacement(target)); // and hover tips are at the pointer again
            target.Focus(NavigationMethod.Pointer);
            Settle();
            Assert.False(ToolTip.GetIsOpen(target));                                      // a click does not
            window.Close();
        });
    }
}
