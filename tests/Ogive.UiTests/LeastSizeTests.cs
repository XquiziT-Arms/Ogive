using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.SelfTest;
using Xunit;

namespace Ogive.Tests;

/// <summary>At the least window (960×540) every sheet lies inside the window and nothing on it is
/// laid out past the place it sits in. The group sheet was wider than the window, with its target drawn over the tabs;
/// the synthesis sheet drew its powder list over the Find button. The texts in them all "fit", so the text check never
/// saw it: <see cref="FitAudit"/> now also checks each sheet's boxes (the shots tool's <c>--fit</c> runs it too).</summary>
public sealed class LeastSizeTests
{
    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Every_sheet_fits_the_least_window()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 540 };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            for (int waited = 0; waited < 20_000 && shell.Session?.Latest is not { HasNumbers: true }; waited += 20) { Thread.Sleep(20); Settle(); }
            Settle();
            Assert.InRange(window.ClientSize.Height, 500, 560);

            var bad = new List<string>();
            int seen = 0;
            void Sheet(string name, Action open, Func<bool> shown, Action close)
            {
                open();
                Settle(6);
                Assert.True(shown(), $"the {name} sheet did not open");
                // Its card is on screen, so the audit below has something to measure
                var cards = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Border>()
                    .Where(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0).ToList();
                Assert.True(cards.Count > 0, $"the {name} sheet has no card on screen");
                // these tests draw nothing and measure text with a stand-in font, so how wide a text is belongs to the shots
                // tool's --fit (real fonts); a sheet past the window, or a row past the bottom of its place, shows here
                var found = FitAudit.Sheets(window, name).Where(l => l.Contains("past the window") || l.Contains(" below ") || l.Contains(" above ")).ToList();
                bad.AddRange(found);
                seen++;
                close();
                Settle();
            }
            Sheet("groups", () =>
            {
                shell.OpenGroups();
                if (shell.Group.NoSheet) shell.Group.NewSheetCommand.Execute(null);
                foreach (var (x, y) in new[] { (0.5, 0.47), (0.56, 0.43), (0.45, 0.4) }) shell.Group.Pick(x, y, remove: false);
            }, () => shell.Group.IsOpen, shell.Group.Close);
            Sheet("synth", shell.OpenSynth, () => shell.Synth.IsOpen, shell.Synth.Close);
            Sheet("primer-jump", shell.AskPrimerJump, () => shell.Jump.IsOpen, shell.Jump.Close);
            Sheet("bore", shell.OpenBore, () => shell.Bore.IsOpen, shell.Bore.Close);
            Sheet("shortcuts", shell.ShowShortcuts, () => shell.ShortcutsOpen, () => shell.ShortcutsOpen = false);
            Sheet("about", () => shell.AboutOpen = true, () => shell.AboutOpen, () => shell.AboutOpen = false);
            Sheet("model", () => shell.ModelOpen = true, () => shell.ModelOpen, () => shell.ModelOpen = false);
            // 2.0 access (A8): the sheets that came after 1.0, each with a data folder of its own
            Ogive.Core.Store.SideStore Own(string name) => new(TestHome.NewFolder("least-" + name));
            Sheet("notes", shell.OpenNotes, () => shell.Notes.IsOpen, shell.Notes.Close);
            Sheet("import", () => shell.OpenImport(), () => shell.Imports.IsOpen, shell.Imports.Close);
            var brass = Own("brass"); shell.Brass.Store = () => brass;
            Sheet("brass", shell.OpenBrass, () => shell.Brass.IsOpen, shell.Brass.Close);
            var plan = Own("plan"); shell.Plan.Store = () => plan;
            Sheet("plan", shell.OpenPlan, () => shell.Plan.IsOpen, shell.Plan.Close);
            var stock = Own("stock"); shell.Stock.Store = () => stock;
            Sheet("stock", shell.OpenStock, () => shell.Stock.IsOpen, shell.Stock.Close);
            var days = Own("days"); shell.Conditions.Store = () => days;
            Sheet("range-days", shell.OpenConditions, () => shell.Conditions.IsOpen, shell.Conditions.Close);
            var spreads = Own("spreads"); shell.Spreads.Store = () => spreads;
            Sheet("spreads", shell.OpenSpreads, () => shell.Spreads.IsOpen, shell.Spreads.Close);
            var explorer = Own("explorer"); shell.Explorer.Store = () => explorer;
            Sheet("explorer", shell.OpenExplorer, () => shell.Explorer.IsOpen, shell.Explorer.Close);
            var downrange = Own("downrange"); shell.Downrange.Store = () => downrange;
            Sheet("downrange", shell.OpenDownrange, () => shell.Downrange.IsOpen, shell.Downrange.Close);
            var yours = Own("yourdata"); shell.YourData.Store = () => yours;
            Sheet("your-data", () => shell.OpenYourData(), () => shell.YourData.IsOpen, shell.YourData.Close);
            Sheet("learn", () => shell.OpenGlossary(), () => shell.Learn.IsOpen, shell.Learn.Close);
            // Rifles with a rifle, and the Workup guide with a workup, so their cards are full
            var rifles = Own("rifles"); shell.Rifles.Store = () => rifles;
            Sheet("rifles", () => { shell.OpenRifles(); shell.Rifles.NewRifle(); }, () => shell.Rifles.IsOpen, shell.Rifles.Close);
            var workup = Own("workup"); shell.Workup.Store = () => workup;
            Sheet("workup", () => { shell.OpenWorkup(); shell.Workup.NewWorkup(); }, () => shell.Workup.IsOpen, shell.Workup.Close);
            // 4.4: the four new sheets were 980 to 1040 wide and ran past a 960-wide window; Paper's
            // page preview ran below its place
            var bullets = Own("bullets"); shell.Bullets.Store = shell.Rifles.Store = () => bullets;
            Sheet("bullets", shell.OpenBullets, () => shell.Bullets.IsOpen, shell.Bullets.Close);
            shell.Barrel.RunWork = work => Task.FromResult(work());
            Sheet("barrel", shell.OpenBarrel, () => shell.Barrel.IsOpen, shell.Barrel.Close);
            var lots = Own("lots"); shell.Lots.Store = () => lots;
            Sheet("lots", shell.OpenLots, () => shell.Lots.IsOpen, shell.Lots.Close);
            var paper = Own("paper"); shell.PaperSheet.Store = shell.Rifles.Store = shell.Workup.Store = shell.Brass.Store = () => paper;
            shell.PaperSheet.RunWork = work => Task.FromResult(work());
            Sheet("paper", () => shell.OpenPaper(Ogive.Features.Paper.PaperKind.Labels), () => shell.PaperSheet.IsOpen, shell.PaperSheet.Close);
            // 5.4: Patterns in your data, the typo check, the moving-in wizard (looking nowhere) and
            // the edit history
            var insights = Own("insights"); shell.Insights.Store = () => insights;
            Sheet("insights", shell.OpenInsights, () => shell.Insights.IsOpen, shell.Insights.Close);
            var typo = Own("typo"); shell.Typo.Store = () => typo;
            Sheet("typo", shell.OpenTypo, () => shell.Typo.IsOpen, shell.Typo.Close);
            Sheet("movein", () => { shell.OpenMoveIn(); for (int w = 0; w < 10_000 && !shell.MoveIn.Look.IsCompleted; w += 20) { Thread.Sleep(20); Settle(); } },
                () => shell.MoveIn.IsOpen, shell.MoveIn.Close);
            Sheet("edit-history", shell.OpenEditHistory, () => shell.EditHistory.IsOpen, shell.EditHistory.Close);
            Assert.Equal(28, seen);
            Assert.True(bad.Count == 0, string.Join("\n", bad));
            window.Close();
        });
    }

    /// <summary>2.0 access (A7): at the least window a message ("Saved") over an open sheet keeps off the sheet's card, so
    /// the card's last line stays readable while it shows; with no sheet open it is at its usual place by the foot.</summary>
    [Fact]
    public void The_message_keeps_off_the_sheet_at_the_least_window()
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 540 };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            Settle();
            var toast = window.FindControl<Avalonia.Controls.Border>("ToastBox")!;
            Avalonia.Rect At(Avalonia.Controls.Control c) => new(c.TranslatePoint(default, window)!.Value, c.Bounds.Size);

            shell.Say("Saved.");
            Settle(6);
            var free = At(toast);
            Assert.True(free.Bottom > window.ClientSize.Height - 40, $"with no sheet the message is by the foot ({free})");

            var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("toast-days"));
            shell.Conditions.Store = () => store;
            shell.OpenConditions();
            Settle(6);
            shell.Say("Saved.");
            Settle(6);
            var cards = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.Border>()
                .Where(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible).Select(At).ToList();
            Assert.NotEmpty(cards);
            var shown = At(toast);
            Assert.True(shown.Height > 0 && shown.Top >= 0 && shown.Bottom <= window.ClientSize.Height, $"the message is in the window ({shown})");
            foreach (var card in cards) Assert.False(card.Intersects(shown), $"the message ({shown}) covers the sheet ({card})");
            shell.Conditions.Close();
            window.Close();
        });
    }
}
