using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Features.Shell;
using Ogive.SelfTest;
using Xunit;

namespace Ogive.Tests;

/// <summary>On a Windows PC at 250 % display scale the Import sheet drew its scroll bar over the shot counts and
/// the close button, scrolled its Add and Cancel buttons out of the window, and cut the letters of its Garmin choices,
/// which showed no sign of being choices. Every pop-up (each sheet, the question box, the model card) is
/// opened here at 250 % in the least window (960×540) and in a 1080p screen's work area at 250 % (768×412, drawn
/// smaller so it is still laid out in 960×540) and checked by <see cref="FitAudit.Popups"/> (scroll bars, the buttons
/// that end a sheet, choices with none on, texts over texts) and the box checks of <see cref="FitAudit.Sheets"/>.
/// The shots tool's <c>--fit</c> runs the same checks at 150, 200 and 250 % on its filled-in scenes, with real fonts.</summary>
public sealed class PopupScaleTests
{
    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The shell's sheets that open with no argument. Left out: the pop-out windows (tiles, the wall), file
    /// pickers and the help opened from a sheet, which open nothing of their own here; Auto fit (it waits for the library),
    /// the burn rate (BNP1 only) and the profile unlock (a locked profile), which the shots tool opens filled in.</summary>
    static readonly string[] Plain =
    [
        "OpenBarrel", "OpenBatch", "OpenBrass", "OpenAccess", "OpenBullets", "OpenBrassLife", "OpenChecklists", "OpenConditions",
        "OpenCast", "OpenDbChange", "OpenDownrange", "OpenExplorer", "OpenEditHistory", "OpenFlatSpots", "OpenGroupStats",
        "OpenCalibration", "OpenFind", "OpenInsights", "OpenHandguns", "OpenLots", "OpenManual", "OpenExplain",
        "ShowHelp", "OpenMoveIn", "OpenOptics", "OpenMatches", "OpenPrivacy", "OpenProfiles", "OpenPaperSheet",
        "OpenRifles", "OpenRangeHands", "OpenSecondOpinion", "OpenSpreads", "OpenSeason", "OpenSuppressor", "OpenTraces",
        "OpenStock", "OpenTypo", "OpenWeather", "OpenTrust", "OpenTransfer", "OpenWorkup", "OpenWildcat", "OpenBulletDrag", "OpenYours",
        "ShowShortcuts", "AskPrimerJump", "OpenBore", "OpenSynth", "OpenGroups", "OpenNotes",
    ];

    /// <summary>A made-up Garmin Xero C1 export (GMP's fixture's shape): ten shots, labelled FPS, no session note.</summary>
    static string MadeUpXero(int fps) =>
        "#,SPEED (FPS),Δ AVG (FPS),KE (FT-LB),POWER FACTOR (KGR⋅FT/S),TIME,CLEAN BORE,COLD BORE,SHOT NOTES\n"
        + string.Concat(Enumerable.Range(1, 10).Select(i => $"{i}, {fps + i % 4}.0, 0.0, 1339.0, 212.7, 6:01:{i:00} PM, , , \"\"\n"))
        + "-,,,,,,\nAVERAGE,2833.0,,,,,,,\nSTD DEV,2.9,,,,,,,\nSPREAD,5.7,,,,,,,\nSession Note,,,,,,,,\n-,,,,,,\nAll shots included in the calculations,,,,,,,,\n";

    /// <summary>The size drawn goes under 100 % only in a window smaller than the least one, never under half.</summary>
    [Fact]
    public void A_window_under_the_least_size_is_drawn_smaller()
    {
        Assert.Equal(1, Ogive.Core.TextScale.Effective(1, 960, 540, 1280, 672, 960, 540), 9);
        Assert.Equal(412 / 540.0, Ogive.Core.TextScale.Effective(1, 768, 412, 1280, 672, 960, 540), 9);
        Assert.Equal(412 / 540.0, Ogive.Core.TextScale.Effective(1.5, 768, 412, 1280, 672, 960, 540), 9);
        Assert.Equal(0.5, Ogive.Core.TextScale.Effective(1, 300, 200, 1280, 672, 960, 540), 9);
        Assert.Equal(1, Ogive.Core.TextScale.Effective(1, 768, 412, 1280, 672), 9);   // without a least size: as before
    }

    /// <param name="width">960×540: the least window; 768×412: the work area of a 1080p screen at 250 % (1920 × 1032 pixels
    /// above the taskbar), where the window is let go below its least size (<see cref="MainWindow.DpiMove"/>).</param>
    [Theory]
    [InlineData(960, 540)]
    [InlineData(768, 412)]
    public void Every_popup_works_at_250_percent(double width, double height)
    {
        HeadlessUi.Run(() =>
        {
            var shell = TestHome.Shell();
            using var _shell = shell;
            var window = new MainWindow { DataContext = shell };
            (window.MinWidth, window.MinHeight, window.Width, window.Height) = (width, height, width, height);
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            for (int waited = 0; waited < 20_000 && shell.Session?.Latest is not { HasNumbers: true }; waited += 20) { Thread.Sleep(20); Settle(); }
            Assert.True(shell.Session?.Latest is { HasNumbers: true }, "the example load has numbers within 20 s");   // A wait that fails
            window.SetRenderScaling(2.5);
            Settle();
            Assert.Equal(2.5, window.RenderScaling);
            // the headless screen has room for the least window, so the move to 250 % grows a smaller window back to it
            // (MainWindow.DpiMove); on the 1080p screen it stays as it opened: set again, as Opening would
            (window.MinWidth, window.MinHeight, window.Width, window.Height) = (width, height, width, height);
            Settle();
            // under the least size the whole window is drawn smaller, so what is laid out still has 960 × 540
            if (width < MainWindow.Least.Width) Assert.Equal(Math.Min(width / 960, height / 540), window.DrawnScale, 3);

            var bad = new List<string>();
            int seen = 0;
            var none = new List<string>();
            void Popup(string name, Action open)
            {
                open();
                Settle(6);
                window.UpdateLayout();
                var cards = window.GetVisualDescendants().OfType<Border>()
                    .Where(b => b.Classes.Contains("overlay") && b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0).ToList();
                if (cards.Count == 0) { none.Add(name); return; }
                bad.AddRange(FitAudit.Popups(window, name));
                // (nit): the texts are measured too. The headless stand-in font has letters of one width
                // (wider than the real fonts'), so a line can be "wider" here that fits in the app: only what the
                // stand-in measures the same as a real font is checked, the height of a line (letters cut at the bottom,
                // as the Garmin choices were). The widths are the shots tool's --fit, with real fonts.
                bad.AddRange(FitAudit.CheckPopups(window, name).Where(l => l.Contains("letters cut")).Distinct());
                bad.AddRange(FitAudit.Sheets(window, name).Where(l => l.Contains("past the window") || l.Contains(" below ") || l.Contains(" above ")));
                seen++;
                for (int i = 0; i < 4 && shell.AnyOverlay; i++) { shell.Escape(); Settle(); }
                shell.AboutOpen = shell.ModelOpen = shell.ShortcutsOpen = false;
                Settle();
            }
            foreach (string opener in Plain)
                Popup(opener, () => typeof(ShellViewModel).GetMethod(opener, Type.EmptyTypes)!.Invoke(shell, null));
            Popup("import", () => shell.OpenImport());
            // as the user had it: a Garmin Xero import of many sessions, its FPS question unanswered, one file unreadable
            Popup("import-garmin", () =>
            {
                string dir = TestHome.NewFolder("popup-garmin");
                var files = Enumerable.Range(1, 9).Select(i =>
                {
                    string f = Path.Combine(dir, $"Made-up rifle, a long session name for its preview row {i}.csv");
                    File.WriteAllText(f, MadeUpXero(2800 + i * 7));
                    return f;
                }).Append(Path.Combine(dir, "Made-up file that is not an export.csv")).ToList();
                File.WriteAllText(files[^1], "not a chronograph file");
                shell.OpenImport(Grt.Core.Import.ImportDevice.GarminXero, files);
                for (int w = 0; w < 20_000 && !shell.Imports.Reading.IsCompleted; w += 20) { Thread.Sleep(20); Settle(); }
                Assert.True(shell.Imports.Reading.IsCompleted, "the files are read within 20 s");
                Assert.True(shell.Imports.AsksGarmin, "the Garmin question shows");
            });
            Popup("glossary", () => shell.OpenGlossary());
            Popup("your-data", () => shell.OpenYourData());
            Popup("equipment", () => shell.OpenEquipment());
            Popup("cases", () => shell.OpenCases());
            Popup("lessons", () => shell.OpenLessons());
            Popup("entries", () => _ = shell.OpenEntries("propellant"));
            Popup("assist", () => shell.OpenAssist(Ogive.Core.Fields.Charge));
            Popup("about", () => shell.AboutOpen = true);
            Popup("model", () => shell.ModelOpen = true);
            // The update pop-up with a long What's new (made up; no test goes online)
            shell.FetchUpdate = _ => Task.FromResult(new Ogive.Core.UpdateInfo("99.0.0", null,
                string.Join("\n", Enumerable.Range(1, 60).Select(i => $"- Change {i}: a line of what is new in this made-up version, long enough to wrap"))));
            Popup("update", () => _ = shell.CheckForUpdatesAsync());
            Popup("question", () => _ = shell.ConfirmAsync("A question with a long title that has to wrap on the card",
                string.Join("\n", Enumerable.Range(1, 60).Select(i => $"Line {i} of a long list of changes, each one shown"))
                , "Keep these", "Something else", "Cancel"));
            Assert.True(none.Count == 0, "no card: " + string.Join(", ", none));
            Assert.Equal(Plain.Length + 13, seen);
            Assert.True(bad.Count == 0, string.Join("\n", bad));
            window.Close();
        });
    }
}
