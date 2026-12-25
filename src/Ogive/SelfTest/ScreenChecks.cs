using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;
using Ogive.Design;
using Ogive.Features.Canvas;
using Ogive.Features.Card;
using Ogive.Features.Shell;
using SkiaSharp;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.SelfTest;

/// <summary>What needs Avalonia, run headless (no window on screen, nothing to click): the fonts, every language
/// measured on Ogive's screens with this computer's fonts, the screens and sheets drawn to pictures, and the card
/// and CSV writers. The app is built with no library database and an empty user database in the scratch folder, so
/// nothing of the user's is drawn, measured or written.</summary>
static class ScreenChecks
{
    const int Width = 1440, Height = 900;
    /// <summary>The languages drawn to pictures (in both themes); every language is measured.</summary>
    static readonly string[] Drawn = ["en", "ja", "de"];

    public static void Run(Context c)
    {
        string first = c.Languages?.FirstOrDefault() ?? Program.StartLanguage();
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().With(Fonts.Options(first)).SetupWithoutStarting();
        Tokens.Motion = Tokens.MotionAllowed = false;

        Report.Section("Fonts");
        FontChecks(c, first);
        Report.Section("Languages");
        LanguageFiles(c);
        Report.Section("Screens");
        Screens(c);
        Report.Section("Writers");
        Writers(c);
    }

    // ── fonts ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Each script is measured with its own language's fallback list (Core/Fonts.cs), set on the font
    /// manager for that language as the fit check sets it per language.</summary>
    static readonly (string Script, string Language, string Culture, string Sample)[] Scripts =
    [
        ("Japanese", "ja", "ja", "日本語のテキスト"),
        ("Chinese", "zh", "zh-CN", "简体中文"),
        ("Korean", "ko", "ko", "한국어"),
    ];

    static void FontChecks(Context c, string first)
    {
        // Latin, Cyrillic and Greek come from Inter, which Ogive carries
        var inter = new Typeface("fonts:Inter#Inter");
        if (!FontManager.Current.TryGetGlyphTypeface(inter, out var face))
            c.Add(Outcome.Fail, "font: Inter", "Inter, which Ogive carries, did not load");
        else
            foreach (var (script, sample) in new[] { ("Latin", "AaÉéßŁłŐő"), ("Cyrillic", "ЖжЯяЇїЁё"), ("Greek", "ΩωΛλΣσ") })
            {
                var missing = Codepoints(sample).Where(cp => !face.CharacterToGlyphMap.ContainsGlyph(cp)).ToList();
                c.Add(missing.Count == 0 ? Outcome.Pass : Outcome.Fail, $"font: {script}", missing.Count == 0
                    ? $"{face.FamilyName} has every sample letter ({sample})"
                    : $"{face.FamilyName} lacks {missing.Count} of the sample letters");
            }

        // Japanese, Chinese and Korean from the system fonts Ogive names (Core/Fonts.cs), each with its language's
        // own list on the font manager: one of the language's own families must be here and be the one drawn
        var fm = SKFontManager.Default;
        foreach (var (script, language, culture, sample) in Scripts)
        {
            if (!Fonts.Use(language) || !Fonts.InUse().SequenceEqual(Fonts.Fallbacks(language)))
            {
                c.Add(Outcome.Fail, $"font: {script}", $"the {language} fallback list could not be set on the font manager");
                continue;
            }
            var families = Fonts.Own(language);
            var have = new List<string>();
            var lacking = new List<string>();
            foreach (var family in families)
            {
                using var tf = fm.MatchFamily(family);
                if (tf == null || !string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase)) continue;
                if (Codepoints(sample).All(cp => tf.ContainsGlyph(cp))) have.Add(family); else lacking.Add(family);
            }
            string drawnWith = FontManager.Current.TryMatchCharacter(Codepoints(sample)[0], FontStyle.Normal, FontWeight.Normal, FontStretch.Normal,
                null, CultureInfo.GetCultureInfo(culture), out var picked) ? picked.FontFamily.Name : "nothing";
            bool own = have.Contains(drawnWith, StringComparer.OrdinalIgnoreCase);
            c.Add(have.Count > 0 && own ? Outcome.Pass : Outcome.Fail, $"font: {script}", (have.Count > 0
                ? $"{string.Join(", ", have)} installed with the sample characters ({sample})"
                : $"none of {string.Join(", ", families)} is installed with the sample characters ({sample})")
                + (lacking.Count > 0 ? $"; installed but lacking them: {string.Join(", ", lacking)}" : "")
                + $"; with the {language} list Avalonia draws them with {drawnWith}"
                + (have.Count > 0 && !own ? $", not {have[0]}" : ""));
        }
        Fonts.Use(first);
        if (OperatingSystem.IsWindows())
            foreach (var family in new[] { "Segoe UI", "Segoe UI Symbol" })
            {
                using var tf = fm.MatchFamily(family);
                bool here = tf != null && string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase);
                c.Add(here ? Outcome.Pass : Outcome.Fail, $"font: {family}", here ? "installed" : "not installed");
            }
        else c.Add(Outcome.Skip, "font: Segoe UI", "Windows only");
    }

    static int[] Codepoints(string s)
    {
        var list = new List<int>();
        for (int i = 0; i < s.Length; i += char.IsSurrogatePair(s, i) ? 2 : 1) list.Add(char.ConvertToUtf32(s, i));
        return [.. list];
    }

    // ── languages ─────────────────────────────────────────────────────────────────────────────────────────────────

    static void LanguageFiles(Context c)
    {
        var english = Loc.Texts("en");
        // Charlie's tribute is written once, in en.json, and shown in English in every language
        var own = english.Keys.Where(k => !k.StartsWith("Guide.tribute.", StringComparison.Ordinal)).ToList();
        var bad = new List<string>();
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            int missing = own.Count(k => !texts.ContainsKey(k));
            if (texts.Count == 0) bad.Add($"{code}: did not load");
            else if (missing > 0) bad.Add($"{code}: {missing} texts missing");
        }
        c.Add(bad.Count == 0 ? Outcome.Pass : Outcome.Fail, "language files", bad.Count == 0
            ? $"all {Loc.Languages.Count} load, each with all {own.Count} texts (and the English tribute page)"
            : string.Join("\n", bad));
    }

    // ── screens ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Each language in the dark theme with every text measured (the shots tool's <c>--fit</c> check, here
    /// with this computer's fonts); English, Japanese and German also in the light theme, and drawn to pictures.
    /// Each language gets its own walk, so every sheet is opened after the language is chosen, as the shots do.</summary>
    static void Screens(Context c)
    {
        var languages = c.Languages is { } some ? Loc.Languages.Where(l => some.Contains(l.Code)).ToList() : [.. Loc.Languages];
        int scenes = 0, pictures = 0;
        var keys = new List<string>();   // Tab reaches every control, checked once (it is the same in every language)
        var clock = Stopwatch.StartNew();
        if (c.DrawPictures) Directory.CreateDirectory(c.Pictures);
        foreach (var (code, name) in languages)
        {
            var problems = new List<string>();
            bool draw = c.DrawPictures && (c.Languages ?? Drawn).Contains(code);
            foreach (bool dark in draw ? new[] { true, false } : [true])
            {
                // each language measured with its own fallback list, as Ogive draws it after a switch
                if (!Fonts.Use(code)) problems.Add($"the {code} font fallback list could not be set; measured with another language's");
                Loc.Use(code);
                Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                string tag = $"{code}-{(dark ? "dark" : "light")}";
                try
                {
                    Walk(c, dark, (win, scene) =>
                    {
                        scenes++;
                        if (dark) problems.AddRange(FitAudit.Check(win, scene));
                        if (dark && code == languages[0].Code) keys.AddRange(KeyAudit.Check(win, scene));
                        if (!draw) return;
                        using var frame = win.CaptureRenderedFrame();
                        if (frame == null) { problems.Add($"{scene}: nothing was drawn"); return; }
                        frame.Save(Path.Combine(c.Pictures, $"{scene}-{tag}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                        pictures++;
                    });
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    problems.Add($"stopped at {tag}: {SelfTest.Short(e)}");
                }
            }
            var list = problems.Distinct().ToList();
            c.Add(list.Count == 0 ? Outcome.Pass : Outcome.Fail, $"fit: {code}", list.Count == 0
                ? $"{name}: every text fits on the screens and sheets"
                : $"{name}: {list.Count} text(s) do not fit\n" + string.Join("\n", list.Take(25)));
        }
        Fonts.Use(c.Languages?.FirstOrDefault() ?? Program.StartLanguage());
        Loc.Use("en");
        var unreached = keys.Distinct().ToList();
        c.Add(unreached.Count == 0 ? Outcome.Pass : Outcome.Fail, "keys", unreached.Count == 0
            ? "Tab reaches every control on the screens and sheets"
            : $"{unreached.Count} control(s) Tab never reaches\n" + string.Join("\n", unreached.Take(25)));
        if (c.Examples.Count == 0) c.Add(Outcome.Skip, "screens over a load", Examples_.Missing);
        c.Add(scenes > 0 ? Outcome.Pass : Outcome.Fail, "screens", $"{scenes} screens and sheets laid out in {clock.Elapsed.TotalSeconds:0} s"
            + (c.DrawPictures ? $"; {pictures} pictures in {c.Pictures}" : "; no pictures (--no-pictures)"));
    }

    static ShellViewModel Shell(Context c, bool dark, string loads)
    {
        var prefs = new Prefs { Theme = dark ? "dark" : "light", TourDone = true, VerifyNotice = false };
        string none = Path.Combine(c.Scratch, "no-database.db");
        return new ShellViewModel(prefs, ReloadingDb.Open(none), loads, new UserDb(UserEntries.Folder));
    }

    static MainWindow Show(ShellViewModel shell, double width = Width, double height = Height)
    {
        var win = new MainWindow { DataContext = shell, Width = width, Height = height };
        win.Show();
        Settle(12);
        return win;
    }

    /// <summary>Ogive's screens and sheets one after the other, each handed to <paramref name="at"/> once it has
    /// settled; every sheet is closed again before the next one opens.</summary>
    static void Walk(Context c, bool dark, Action<MainWindow, string> at)
    {
        void At(MainWindow win, string scene)
        {
            if (win.DataContext is ShellViewModel s) s.ToastOpen = false;
            Settle(3);
            at(win, scene);
        }

        // first run: nothing opened, no Loads folder
        using (var shell = Shell(c, dark, Path.Combine(c.Scratch, "no-loads")))
        {
            var win = Show(shell);
            At(win, "library-first-run");
            win.Close();
        }
        // the other system's title bar, so a Mac also checks Windows' (its caption buttons take 150 of the bar: the
        // search box's words were cut on Windows only) and a Windows PC the Mac's
        string own = OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "";
        foreach (string chrome in new[] { "windows", "mac" }.Where(x => x != own))
        {
            var was = MainWindow.Chrome;
            MainWindow.Chrome = chrome;
            try
            {
                using var shell = Shell(c, dark, Path.Combine(c.Scratch, "Loads"));
                if (c.Examples.Count > 0) shell.OpenPath(c.Examples[0]);
                // and smaller windows (A5): the size the pages are laid out for at least (a 1080p screen at 150 %) and
                // the least window (200 %), where the pages scroll and the places show their icons only
                foreach (var (name, w, h) in new[] { ("bar", (double)Width, (double)Height), ("floor", MainWindow.PageFloor.Width, MainWindow.PageFloor.Height), ("least", MainWindow.Least.Width, MainWindow.Least.Height) })
                {
                    var win = Show(shell, w, h);
                    At(win, $"{name}-{chrome}");
                    win.Close();
                }
            }
            finally { MainWindow.Chrome = was; }
        }
        // a new load before anything is chosen
        using (var shell = Shell(c, dark, Path.Combine(c.Scratch, "Loads")))
        {
            var win = Show(shell);
            _ = shell.NewLoadAsync();
            Settle(12);
            shell.Palette.Close();
            At(win, "canvas-empty");
            win.Close();
        }
        // the rest of the checks are over the example loads, which a release does not carry
        if (c.Examples.Count == 0) return;

        using (var shell = Shell(c, dark, Path.Combine(c.Scratch, "Loads")))
        {
            foreach (var path in c.Examples) shell.OpenPath(path);
            var win = Show(shell);
            var home = shell.Tabs.First(t => t.Title.StartsWith("6.5", StringComparison.Ordinal));
            shell.Activate(home);
            Until(() => shell.Session?.Latest != null, 10_000);
            At(win, "canvas");
            shell.Canvas.View = ResultView.Burn;
            At(win, "burn");
            shell.Canvas.View = ResultView.Timing;
            At(win, "barrel-time");
            shell.Canvas.View = ResultView.Sense;
            Until(() => shell.Canvas.Sensing.IsCompleted, 20_000);
            At(win, "sensitivity");
            shell.Canvas.View = ResultView.Curves;
            shell.Canvas.ShowAll = true;
            At(win, "all-inputs");
            shell.AskPrimerJump();
            At(win, "primer-jump");
            shell.Jump.Close();
            shell.OpenBore();
            At(win, "bore");
            shell.Bore.Close();
            foreach (var (field, scene, close) in new (FieldDef, string, Action)[]
            {
                (Fields.BulkDensity, "assist-pcd", () => shell.AssistPcd.Close()),
                (Fields.Charge, "assist-charge", () => shell.AssistCharge.Close()),
                (Fields.StartPressure, "assist-start-pressure", () => shell.AssistStartPressure.Close()),
                (Fields.Temperature, "assist-temp-coeff", () => shell.AssistTempCoeff.Close()),
                (Fields.TailType, "assist-tail", () => shell.AssistTail.Close()),
            })
            {
                shell.OpenAssist(field);
                At(win, scene);
                close();
            }
            shell.Canvas.ShowAll = false;
            shell.OpenSynth();
            At(win, "synth");
            shell.Synth.Close();
            shell.OpenGroups();
            At(win, "group");
            shell.Group.Close();
            shell.CardExtra.Open(false, false, CardPaper.A4, (_, _, _, _) => { });
            At(win, "card-extras");
            shell.CardExtra.Close();
            shell.Bnp1 = true;
            Settle(45);
            shell.ModelOpen = true;
            At(win, "bnp1-model");
            shell.ModelOpen = false;
            shell.OpenBurnRate();
            At(win, "burn-rate");
            shell.BurnRate.Close();
            shell.Bnp1 = false;
            Settle(18);
            shell.KeepEntry("propellant");
            At(win, "entry");
            shell.Entry.Close();
            // the bullets, whose filter row (13.15: maker, caliber, weight) is the fullest; the words are measured with no entries
            _ = shell.OpenEntries("projectile");
            Until(() => shell.Entries.IsOpen, 2_000);
            At(win, "entries");
            _ = shell.Entries.Close();
            Settle(9);

            // 3.4's sheets on the open load (side files in the self-test's own data folder): Batch with a variation
            // CSV read but not run, Cases on its sorting part, Manual check with its empty form
            shell.OpenBatch();
            shell.Batch.VariationsText = "name,charge,seating\nlow,,\nhigh,,\n";
            At(win, "batch");
            shell.Batch.VariationsText = "";
            shell.Batch.Close();
            shell.OpenCases();
            At(win, "cases");
            if (shell.Cases.IsOpen && shell.Cases.Parts.FirstOrDefault(p => p.Key == Features.Cases.CasesViewModel.Sorting) is { } sorting)
            {
                shell.Cases.ChoosePart(sorting);
                At(win, "cases-sorting");
            }
            shell.Cases.Close();
            shell.Manual.RunWork = work => Task.FromResult(work());
            shell.OpenManual();
            At(win, "manual-check");
            shell.Manual.Close();
            Settle(3);

            // 4.4's sheets on the open load: Bullets with no lot, Lots with no lot, the barrel length planner not run, and
            // the labels preview drawn on this thread
            shell.OpenBullets();
            At(win, "bullets");
            shell.Bullets.Close();
            shell.OpenLots();
            At(win, "lots");
            shell.Lots.Close();
            shell.OpenBarrel();
            At(win, "barrel-plan");
            shell.Barrel.Close();
            shell.PaperSheet.RunWork = work => Task.FromResult(work());
            shell.OpenPaper(Features.Paper.PaperKind.Labels);
            At(win, "paper");
            shell.PaperSheet.Close();
            Settle(3);

            // 5.4's sheets on the open load: Patterns in your data (read only), the typo check, the edit history, and the
            // moving-in wizard looking nowhere (the self-test never reads this computer's other folders)
            shell.OpenInsights();
            Until(() => !shell.Insights.Running, 20_000);
            At(win, "insights");
            shell.Insights.Close();
            shell.OpenTypo();
            At(win, "typo");
            shell.Typo.Close();
            shell.OpenEditHistory();
            At(win, "edit-history");
            shell.EditHistory.Close();
            var places = shell.MoveInPlaces;
            shell.MoveInPlaces = () => [];
            shell.OpenMoveIn();
            Until(() => shell.MoveIn.Look.IsCompleted, 10_000);
            At(win, "move-in");
            shell.MoveIn.Close();
            shell.MoveInPlaces = places;
            Settle(3);
            // the side sheets to 49 over the open load, each on a side store in the scratch folder so
            // the walk never reads or writes the user's own data folder
            var side = new SideStore(Path.Combine(c.Scratch, "side"));
            shell.RangeHands.Store = shell.GroupStats.Store = shell.Traces.Store = shell.Equipment.Store
                = shell.Handguns.Store = shell.Cast.Store = () => side;
            foreach (var (scene, open, close) in new (string, Action, Action)[]
            {
                ("range-hands", shell.OpenRangeHands, () => shell.RangeHands.Close()),
                ("group-stats", shell.OpenGroupStats, () => shell.GroupStats.Close()),
                ("traces", shell.OpenTraces, () => shell.Traces.Close()),
                ("equipment", () => shell.OpenEquipment(), () => shell.Equipment.Close()),
                ("handguns", shell.OpenHandguns, () => shell.Handguns.Close()),
                ("cast", shell.OpenCast, () => shell.Cast.Close()),
            })
            {
                open();
                At(win, scene);
                close();
                Settle(6);
            }
            // The sheets to 63 over the open load, their side files on the same scratch store
            shell.Weather.Store = shell.Optics.Store = () => side;
            foreach (var (scene, open, close) in new (string, Action, Action)[]
            {
                ("weather", shell.OpenWeather, () => shell.Weather.Close()),
                ("lessons", () => shell.OpenLessons(), () => shell.Lessons.Close()),
                ("access", shell.OpenAccess, () => shell.Access.Close()),
                ("optics", shell.OpenOptics, () => shell.Optics.Close()),
                ("second-opinion", () => { shell.OpenSecondOpinion(); Until(() => shell.SecondOpinion.Working.IsCompleted, 20_000); }, () => shell.SecondOpinion.Close()),
                ("wildcat", shell.OpenWildcat, () => shell.Wildcat.Close()),
                ("bulletdrag", shell.OpenBulletDrag, () => shell.BulletDrag.Close()),
                ("privacy", () => { shell.Privacy.Store = () => side; shell.OpenPrivacy(); }, () => shell.Privacy.Close()),
                ("profiles", shell.OpenProfiles, () => shell.Profiles.Close()),
                ("transfer", () => { shell.Transfer.Store = () => side; shell.OpenTransfer(); }, () => shell.Transfer.Close()),
            })
            {
                open();
                At(win, scene);
                close();
                Settle(6);
            }

            // The sheets, on the same scratch side store (Batch, Cases and
            // Manual check are shown above, as 3.4 shows them)
            shell.Checklists.Store = shell.Cases.Store = shell.Batch.Store = shell.Manual.Store = shell.Match.Store
                = shell.Suppressor.Store = shell.Stock.Store = shell.Brass.Store = shell.Season.Store = shell.DbChange.Store = () => side;
            foreach (var (scene, open, close) in new (string, Action, Action)[]
            {
                ("checklists", shell.OpenChecklists, () => shell.Checklists.Close()),
                ("brass-life", shell.OpenBrassLife, () => shell.Brass.Close()),
                ("costs", () => { shell.OpenStock(); if (shell.Stock.IsOpen) shell.Stock.SelectId(Ogive.Features.Stock.StockViewModel.CostsId); }, () => shell.Stock.Close()),
                ("flat-spots", shell.OpenFlatSpots, () => shell.FlatSpots.Close()),
                ("suppressor", shell.OpenSuppressor, () => shell.Suppressor.Close()),
                ("match", shell.OpenMatches, () => shell.Match.Close()),
                ("season", shell.OpenSeason, () => shell.Season.Close()),
                ("db-change", shell.OpenDbChange, () => shell.DbChange.Close()),
                // The Find on the scratch side store, the trust sheet over the open load
                ("find", () => { shell.Find.Store = () => side; shell.OpenFind(); }, () => shell.Find.Close()),
                ("trust", shell.OpenTrust, () => shell.Trust.Close()),
            })
            {
                open();
                At(win, scene);
                close();
                Settle(6);
            }

            // measured data and calibration on the example that carries chronograph series
            shell.Activate(shell.Tabs.First(t => t.Title.StartsWith("30-06", StringComparison.Ordinal)));
            shell.Page = Page.Measured;
            Until(() => shell.Session?.Latest != null, 10_000);
            At(win, "measured");
            shell.OpenCalibration();
            Until(() => shell.Calib.IsOpen && !shell.Calib.Computing && shell.Calib.Rows.Count > 0, 20_000);
            At(win, "calibration");
            var closing = shell.Calib.Close();
            Settle(9);
            if (!closing.IsCompleted) shell.Answer("secondary");

            shell.Activate(home);
            shell.Page = Page.Ladder;
            Until(() => shell.Ladder.Sweep != null && shell.Ladder.Rows.Count > 0, 20_000);
            At(win, "ladder");
            shell.Ladder.TwoInputs = true;
            shell.Ladder.TwoWay.RefreshNow();
            Settle(18);
            At(win, "ladder-grid");
            shell.Ladder.TwoInputs = false;

            shell.Page = Page.Canvas;
            shell.ShowPalette();
            At(win, "palette");
            shell.Palette.Close();
            shell.ShowPalette("language");
            At(win, "language");
            shell.Palette.Close();
            shell.AboutOpen = true;
            At(win, "about");
            shell.AboutOpen = false;
            shell.ShowShortcuts();
            At(win, "shortcuts");
            shell.ShortcutsOpen = false;
            shell.StartTour();
            for (int step = 1; shell.TourOpen && step < 30; step++)
            {
                At(win, $"tour-{step}");
                if (shell.TourLast) break;
                shell.TourNext();
            }
            shell.TourSkip();
            shell.Page = Page.Library;
            At(win, "library");
            win.Close();
        }
        Settle(6);
    }

    /// <summary>Runs what the UI thread has queued, then keeps doing so for about <paramref name="ms"/> (whole 10 ms
    /// steps). The waits for work (a run, a ladder, a fit) are <see cref="Until"/>; these only let the layout catch up.</summary>
    static void Settle(int ms)
    {
        Dispatcher.UIThread.RunJobs();
        for (int waited = 0; waited < ms; waited += 10)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Settles until <paramref name="done"/> holds, for at most <paramref name="ms"/>.</summary>
    static void Until(Func<bool> done, int ms)
    {
        var clock = Stopwatch.StartNew();
        Dispatcher.UIThread.RunJobs();
        while (!done() && clock.ElapsedMilliseconds < ms) Settle(3);
        Settle(6);
    }

    // ── writers ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The card as PDF (both papers) and as a picture, and the ladder as CSV, written to the scratch folder
    /// and checked: a whole PDF with its pages and fonts, a picture that decodes, a table whose rows all have the
    /// header's columns.</summary>
    static void Writers(Context c)
    {
        if (c.Examples.Count == 0) { c.Add(Outcome.Skip, "writers", Examples_.Missing); return; }
        Loc.Use("en");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        string folder = Path.Combine(c.Scratch, "writers");
        Directory.CreateDirectory(folder);
        using var shell = Shell(c, true, Path.Combine(c.Scratch, "Loads"));
        shell.OpenPath(c.Examples[0]);
        var win = Show(shell);
        Until(() => shell.Session?.Latest != null, 10_000);
        try
        {
            var card = shell.LoadCard();
            if (card == null) c.Add(Outcome.Fail, "card", "no card for the example load");
            else
            {
                foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
                {
                    string pdf = Path.Combine(folder, $"card-{paper}.pdf");
                    try
                    {
                        CardPdf.Write(card, pdf, paper);
                        c.Add(Pdf(pdf, out string why) ? Outcome.Pass : Outcome.Fail, $"card PDF ({paper})", why);
                    }
                    catch (Exception e) when (e is not OutOfMemoryException) { c.Add(Outcome.Fail, $"card PDF ({paper})", SelfTest.Short(e)); }
                }
                string png = Path.Combine(folder, "card.png");
                try
                {
                    win.SaveCard(card, png, CardPaper.A4);
                    using var bitmap = SKBitmap.Decode(png);
                    bool ok = bitmap is { Width: > 100, Height: > 100 };
                    c.Add(ok ? Outcome.Pass : Outcome.Fail, "card picture", ok ? $"{bitmap!.Width} × {bitmap.Height} PNG, {new FileInfo(png).Length / 1024} KB" : "the picture does not decode");
                }
                catch (Exception e) when (e is not OutOfMemoryException) { c.Add(Outcome.Fail, "card picture", SelfTest.Short(e)); }
            }

            try
            {
                var xml = GrtLoadFile.Open(c.Examples[0]).Snapshot();
                var (_, p) = GrtLoad.Parse(xml);
                var sweep = LadderSweep.Run(xml, new Settings(), p.mc * 0.9, p.mc * 1.05, 7, CancellationToken.None);
                foreach (var culture in new[] { CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("de-DE"), CultureInfo.CurrentCulture }.DistinctBy(x => x.Name))
                {
                    string csv = Path.Combine(folder, $"ladder-{(culture.Name.Length > 0 ? culture.Name : "invariant")}.csv");
                    File.WriteAllText(csv, LadderExport.Csv(sweep, shell.Units, "Example", culture), new UTF8Encoding(true));
                    c.Add(Csv(csv, culture, 7, out string why) ? Outcome.Pass : Outcome.Fail, $"ladder CSV ({(culture.Name.Length > 0 ? culture.Name : "invariant")})", why);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { c.Add(Outcome.Fail, "ladder CSV", SelfTest.Short(e)); }
        }
        finally { win.Close(); }
    }

    /// <summary>A PDF that is whole: the header, the end marker, at least one page and the fonts inside.</summary>
    static bool Pdf(string path, out string why)
    {
        var bytes = File.ReadAllBytes(path);
        string text = Encoding.Latin1.GetString(bytes);
        int pages = 0;
        for (int i = text.IndexOf("/Type /Page", StringComparison.Ordinal); i >= 0; i = text.IndexOf("/Type /Page", i + 1, StringComparison.Ordinal))
            if (i + 11 >= text.Length || text[i + 11] != 's') pages++;
        bool head = text.StartsWith("%PDF-", StringComparison.Ordinal), end = text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal);
        bool fonts = text.Contains("/FontFile", StringComparison.Ordinal);
        why = $"{bytes.Length / 1024} KB, {pages} page(s), {(head ? "header" : "NO header")}, {(end ? "end marker" : "NO end marker")}, {(fonts ? "fonts inside" : "NO fonts inside")}";
        return head && end && pages > 0 && fonts && bytes.Length > 1024;
    }

    /// <summary>The ladder's table: a BOM, a title line, a header and one row per step, every row with the header's
    /// number of columns (quoted cells counted as one).</summary>
    static bool Csv(string path, CultureInfo culture, int steps, out string why)
    {
        var bytes = File.ReadAllBytes(path);
        bool bom = bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        char sep = culture.TextInfo.ListSeparator == ";" ? ';' : ',';
        var lines = File.ReadAllText(path, Encoding.UTF8).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int columns = lines.Length > 1 ? Cells(lines[1], sep) : 0;
        int rows = lines.Skip(2).Count();
        bool even = lines.Skip(2).All(l => Cells(l, sep) == columns);
        why = $"{(bom ? "UTF-8 with BOM" : "NO BOM")}, '{sep}' between cells, {rows} rows of {columns} columns{(even ? "" : ", rows with other column counts")}";
        return bom && columns > 3 && rows == steps && even;
    }

    static int Cells(string line, char sep)
    {
        int n = 1;
        bool quoted = false;
        foreach (char ch in line)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == sep && !quoted) n++;
        }
        return n;
    }
}
