using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Features.Canvas;
using Ogive.Features.Card;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Shots;

static partial class Program
{
    static string _out = "", _data = "", _loads = "";
    static bool _fit;
    static double _popupsAt;   // --popups-at=250 also saves each open pop-up at that display scale in 768×412
    static bool _access;   // --access, every scene with the Accessibility page's options on

    static int _width = 1440, _height = 900;
    public static int Main(string[] args)
    {
        string root = FindRoot();
        // The shots never go online; a scene that shows the update pop-up gives its own made-up file
        ShellViewModel.DefaultFetchUpdate = _ => Task.FromException<Ogive.Core.UpdateInfo>(new Ogive.Core.UpdateCheckException("the shots never go online"));
        ShellViewModel.StartTimerOn = false;
        // usage: [outdir] [--lang=de,fi,ru] [--themes=dark] [--card] [--canvas] [--verify] [--frames] [--scale=150,200]; the languages' shots are named <scene>-<code>-<theme>
        string? folder = args.FirstOrDefault(a => !a.StartsWith("--"));
        string[] langs = Option(args, "--lang")?.Split(',') ?? ["en"];
        if (Option(args, "--size")?.Split('x') is [var w, var h]) (_width, _height) = (int.Parse(w), int.Parse(h));   // e.g. --size=1280x800
        _fit = args.Contains("--fit") || args.Contains("--fit-words");   // no pictures: print every text that does not fit where it is put
        if (Option(args, "--popups-at") is { } popupsAt) _popupsAt = int.Parse(popupsAt) / 100.0;   // e.g. --popups-at=250
        // --fit-words also checks headings broken inside a word and cut placeholders on every sheet, not only the 3.4 sheets
        Ogive.SelfTest.FitAudit.WordsEverywhere = args.Contains("--fit-words");
        _access = args.Contains("--access");   // easy-read type, wider spacing, bigger click targets, every chart as a table
        MainWindow.Chrome = Option(args, "--chrome");   // --chrome=windows: Windows' title bar on any system
        string[] themes = Option(args, "--themes")?.Split(',') ?? ["dark", "light"];
        _out = folder != null ? Path.GetFullPath(folder) : Path.Combine(root, "docs", "screenshots");
        Directory.CreateDirectory(_out);
        string scratch = Path.Combine(Path.GetTempPath(), "ogive-shots-" + Guid.NewGuid().ToString("N")[..8]);
        _data = Path.Combine(scratch, "data");
        _loads = Path.Combine(scratch, "Loads");
        Directory.CreateDirectory(_data);
        Directory.CreateDirectory(_loads);
        Environment.SetEnvironmentVariable("OGIVE_DATA", _data);   // never the user's own preferences
        Environment.SetEnvironmentVariable("OGIVE_USERDB", Path.Combine(scratch, "userdb"));   // nor the user's own database

        // example loads: GMP's own, copied to the scratch folder under plain names
        string gmp = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GmpRoot").Value!;
        var examples = new (string File, string Name)[]
        {
            ("003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload", "284 Shehane 180 RL16"),
            ("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload", "30-06 168 IMR 4166"),
            ("000 6.5 CM 144 H4350.grtload", "6.5 CM 144 H4350"),
        };
        foreach (var (file, name) in examples)
        {
            string staged = Path.Combine(_loads, name + ".grtload");
            File.Copy(Path.Combine(gmp, "validation", "loads", file), staged, true);
            Stage(staged, 0.84);
        }

        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont().With(Fonts.Options((Option(args, "--lang") ?? "").Split(',')[0])).SetupWithoutStarting();
        Tokens.Motion = Tokens.MotionAllowed = false;

        if (Option(args, "--lang") == null) Icon(root);
        if (args.Contains("--icon-only")) return 0;   // just the app icon (src/Ogive/Assets, packaging/Ogive.icns)
        foreach (string lang in langs)
        foreach (bool dark in new[] { true, false }.Where(d => themes.Contains(d ? "dark" : "light")))
        {
            Fonts.Use(lang);   // the language's own font fallback list, as Ogive sets it on a switch
            Ogive.Core.Loc.Use(lang);
            string tag = (lang == "en" ? "" : lang + "-") + (dark ? "dark" : "light");
            Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            foreach (var f in Directory.GetFiles(_data)) File.Delete(f);
            if (Directory.Exists(Path.Combine(scratch, "userdb"))) Directory.Delete(Path.Combine(scratch, "userdb"), true);
            // --verify shoots (or fit-checks) only the "User verified" marks
            if (args.Contains("--verify"))
            {
                VerifyScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
                continue;
            }
            // --frames shoots only the pop-ups' frames (a tip, a menu, a sheet, a drop-down list)
            if (args.Contains("--frames"))
            {
                FrameScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
                continue;
            }
            // --kolbe shoots (or fit-checks) only the sheets of Kolbe defaults and User lines
            if (args.Contains("--kolbe"))
            {
                KolbeScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
                continue;
            }
            // --scale=150,200 shoots (or fit-checks) only the app at those text sizes
            if (Option(args, "--scale") is { } scales)
            {
                ScaledScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList(), scales.Split(',').Select(int.Parse));
                continue;
            }

            // first run: nothing opened yet, no Loads folder
            using (var shell = Shell(dark, Path.Combine(scratch, "none")))
                Shot(shell, $"library-first-run-{tag}");
            // the fit check also lays out the other system's title bar: Windows' caption buttons take room the Mac's
            // traffic lights do not (the search box's words were cut on Windows only)
            if (_fit)
                foreach (string chrome in new[] { "windows", "mac" }.Where(x => x != (MainWindow.Chrome ?? (OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : ""))))
                {
                    var was = MainWindow.Chrome;
                    MainWindow.Chrome = chrome;
                    using (var shell = Shell(dark, _loads))
                    {
                        shell.OpenPath(Path.Combine(_loads, examples[0].Name + ".grtload"));
                        Shot(shell, $"bar-{chrome}-{tag}");
                    }
                    MainWindow.Chrome = was;
                }

            using (var shell = Shell(dark, _loads))
            {
                foreach (var (_, name) in examples) shell.OpenPath(Path.Combine(_loads, name + ".grtload"));
                var win = Window(shell);
                Settle(400);
                if (args.Contains("--card"))   // only the printable card: a quick look at it in every language
                {
                    win.SaveCard(shell.LoadCard()!, Path.Combine(_out, $"load-card{(lang == "en" ? "" : "-" + lang)}.png"), CardPaper.A4);
                    win.Close();
                    continue;
                }
                Save(win, $"canvas-{tag}");
                Names(win, "canvas");
                if (args.Contains("--drag"))   // Only the bullet drag sheet
                {
                    // The bullet drag sheet with a nose and meplat typed
                    shell.OpenBulletDrag();
                    shell.BulletDrag.NoseText = Ogive.Core.Format.Number(shell.Imperial ? 0.62 : 15.8, shell.Imperial ? 2 : 1);
                    shell.BulletDrag.MeplatText = Ogive.Core.Format.Number(shell.Imperial ? 0.06 : 1.5, shell.Imperial ? 2 : 1);
                    Settle(250);
                    Save(win, $"bulletdrag-{tag}");
                    Names(win, "bulletdrag");
                    shell.BulletDrag.Close();
                    win.Close();
                    continue;
                }
                if (args.Contains("--canvas"))   // only the Canvas and its card: a quick look at the pressure chart and the slider
                {
                    win.SaveCard(shell.LoadCard()!, Path.Combine(_out, $"load-card-{tag}.png"), CardPaper.A4);
                    win.Close();
                    continue;
                }
                // (9): the fit check also lays out the Canvas over the limit, where the charge card says a
                // three-figure percent ("Pressure 101 % of the limit"); only checked, never a picture
                if (_fit)
                {
                    double was = shell.Session!.GetBase(Fields.Charge);
                    for (int i = 0; i < 40 && shell.Canvas.PressureRatio < 1.005; i++)
                    {
                        shell.Session.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * 1.01);
                        Settle(200);
                    }
                    Save(win, $"canvas-over-limit-{tag}");
                    shell.Session.SetBase(Fields.Charge, was);
                    Settle(300);
                }

                shell.PinVariant();
                var charge = shell.Session!.GetBase(Fields.Charge);
                shell.Session.SetBase(Fields.Charge, charge * 1.012);
                Settle(500);
                Save(win, $"canvas-compare-{tag}");
                // what changed since the pin: a second input moved as well, each run alone on the pinned load
                var seat = shell.Session.GetBase(Fields.SeatingDepth);
                shell.Session.SetBase(Fields.SeatingDepth, seat + 0.0005);
                Settle(300);
                shell.Canvas.ToggleExplain(shell.Canvas.Pins[0]);
                Until(shell.Canvas.Explaining, "what changed");
                Settle(300);
                Save(win, $"what-changed-{tag}");
                shell.Canvas.Explained = null;
                shell.Undo();
                shell.Undo();
                foreach (var p in shell.Canvas.Pins.ToList()) p.RemoveCommand.Execute(null);
                Settle(300);

                // the ghost of a drag: the curve the drag started from stays behind until it ends
                Tokens.Motion = true;
                shell.Canvas.SliderDragStarted();
                Tokens.Motion = false;
                shell.Session.SetBase(Fields.Charge, charge * 0.955);
                Settle(400);
                Save(win, $"ghost-{tag}");
                shell.Canvas.SliderDragEnded();
                shell.Undo();
                Settle(300);

                // the other views of the result
                shell.Canvas.View = ResultView.Burn;
                Settle(500);
                Save(win, $"burn-{tag}");
                shell.Canvas.View = ResultView.Timing;
                Settle(500);
                Save(win, $"barrel-time-{tag}");
                // the printable card: light paper from either theme, so one picture and one PDF
                if (!_fit && dark == themes.Contains("dark"))
                {
                    var card = shell.LoadCard()!;
                    win.SaveCard(card, Path.Combine(_out, $"load-card{(lang == "en" ? "" : "-" + lang)}.png"), CardPaper.A4);
                    string pdf = Path.Combine(scratch, "card.pdf");
                    win.SaveCard(card, pdf, CardPaper.A4);
                    win.SaveCard(card, Path.Combine(_out, $"load-card{(lang == "en" ? "" : "-" + lang)}-a4.pdf"), CardPaper.A4);
                    win.SaveCard(card, Path.Combine(_out, $"load-card{(lang == "en" ? "" : "-" + lang)}-letter.pdf"), CardPaper.Letter);
                    var head = new byte[5];
                    using (var f = File.OpenRead(pdf)) f.ReadExactly(head);
                    Console.WriteLine($"load-card: pdf {new FileInfo(pdf).Length / 1024} KB, {System.Text.Encoding.ASCII.GetString(head)}");
                }
                shell.Canvas.View = ResultView.Sense;
                Until(shell.Canvas.Sensing, "the sensitivity");
                Settle(400);
                Save(win, $"sensitivity-{tag}");
                Names(win, "sensitivity");
                shell.Canvas.SenseOf = Ogive.Core.SenseQuantity.BarrelTime;
                Settle(300);
                Save(win, $"sensitivity-barrel-{tag}");
                shell.Canvas.SenseOf = Ogive.Core.SenseQuantity.Pressure;
                shell.Canvas.SenseTogether = true;
                Until(shell.Canvas.SensingPair, "the sensitivity pair");
                Settle(400);
                Save(win, $"sensitivity-pair-{tag}");
                Names(win, "sensitivity-pair");
                shell.Canvas.SenseTogether = false;
                Settle(200);
                shell.Canvas.View = ResultView.Curves;
                Settle(300);

                // the rest of the inputs, opened and scrolled into view
                shell.Canvas.ShowAll = true;
                Settle(150);
                var inspector = win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Inspector");
                inspector.Offset = new Vector(0, 560);
                Settle(150);
                Save(win, $"all-inputs-{tag}");
                // the warning in front of the primer jump
                inspector.Offset = new Vector(0, 5000);
                shell.AskPrimerJump();
                Settle(200);
                Save(win, $"primer-jump-{tag}");
                Names(win, "primer-jump");
                shell.Jump.Close();
                // the bore cross-section calculator
                inspector.Offset = new Vector(0, 420);
                shell.OpenBore();
                Settle(200);
                Save(win, $"bore-{tag}");
                Names(win, "bore");
                shell.Bore.Close();
                // The load's cartridge improved, drawn over its parent
                shell.OpenWildcat();
                shell.Wildcat.AngleText = "80";
                shell.Wildcat.NameText = "Improved 80°";
                Settle(250);
                Save(win, $"wildcat-{tag}");
                Names(win, "wildcat");
                shell.Wildcat.Close();
                // The bullet drag sheet with a nose and meplat typed
                shell.OpenBulletDrag();
                shell.BulletDrag.NoseText = Ogive.Core.Format.Number(shell.Imperial ? 0.62 : 15.8, shell.Imperial ? 2 : 1);
                shell.BulletDrag.MeplatText = Ogive.Core.Format.Number(shell.Imperial ? 0.06 : 1.5, shell.Imperial ? 2 : 1);
                Settle(250);
                Save(win, $"bulletdrag-{tag}");
                Names(win, "bulletdrag");
                shell.BulletDrag.Close();
                // A chart popped out into its own window, and the wall view of chosen tiles
                if (win.PopOuts is { } pop)
                {
                    pop.PopOut("canvas.pressure");
                    Settle(300);
                    if (pop.Find("canvas.pressure") is { } popped) Save(popped, $"popout-{tag}");
                    pop.PopOut("ladder.table");
                    shell.Ladder.RefreshNow();
                    Settle(300);
                    if (pop.Find("ladder.table") is { } table) Save(table, $"popout-ladder-{tag}");
                    pop.ShowWall();
                    if (pop.Find(Ogive.Features.Screens.ScreenTiles.WallId) is { } wall)
                    {
                        wall.Width = 1600;
                        wall.Height = 1000;
                        Settle(400);
                        Save(wall, $"wall-{tag}");
                    }
                    pop.CloseAll();
                    Settle(100);
                }
                // the five ★ assistants, each with something typed in
                inspector.Offset = default;
                // (the assistant reads the brass lots as it opens; not here, so the block below still
                // reads the lots it writes)
                var brassData = shell.AssistPcd.BrassData;
                shell.AssistPcd.BrassData = () => null;
                shell.OpenAssist(Fields.BulkDensity);
                var pcd = shell.AssistPcd;
                (pcd.Cases[0].EmptyText, pcd.Cases[0].PowderFilledText, pcd.Cases[0].WaterFilledText) = Weighed(shell.Imperial, 180, 225, 232);
                (pcd.Cases[1].EmptyText, pcd.Cases[1].PowderFilledText, pcd.Cases[1].WaterFilledText) = Weighed(shell.Imperial, 181.5, 226.5, 231.5);
                Settle(200);
                Save(win, $"assist-pcd-{tag}");
                Names(win, "assist-pcd");
                pcd.Close();
                pcd.BrassData = brassData;
                shell.OpenAssist(Fields.Charge);
                shell.AssistCharge.Rows.Single(r => r.Limit == Grt.Core.ChargeLimit.MaxPressure).TakeCurrentCommand.Execute(null);
                shell.AssistCharge.Rows.Single(r => r.Limit == Grt.Core.ChargeLimit.LoadRatio).RequestSliderCommand.Execute(92.0);   // the slider's drag
                _ = shell.AssistCharge.CalculateAsync();
                Settle(2500);
                Save(win, $"assist-charge-{tag}");
                Names(win, "assist-charge");
                shell.AssistCharge.Close();
                shell.OpenAssist(Fields.StartPressure);
                shell.AssistStartPressure.PickCaliber(1);
                shell.AssistStartPressure.PickProjectile(0);
                shell.AssistStartPressure.PickPrimer(0);
                Settle(200);
                Save(win, $"assist-start-pressure-{tag}");
                Names(win, "assist-start-pressure");
                shell.AssistStartPressure.Close();
                shell.OpenAssist(Fields.Temperature);
                var pt = shell.AssistTempCoeff;
                if (shell.Session!.Latest is { HasNumbers: true } latest)
                {
                    var vel = shell.Units.Result(Grt.Core.Quantity.Velocity);
                    string V(double ms) => vel.FromBase(ms).ToString("0", Ogive.Core.Loc.Culture);
                    double v = latest.Result.MuzzleVelocity;
                    (pt.ColdVText, pt.NormalVText, pt.HotVText) = (V(v - 25), V(v), V(v + 20));
                    _ = pt.CalculateAsync();
                }
                Settle(2500);
                Save(win, $"assist-temp-coeff-{tag}");
                Names(win, "assist-temp-coeff");
                pt.Close();
                shell.OpenAssist(Fields.TailType);
                Settle(200);
                var tail = shell.AssistTail;
                tail.Card = Grt.Core.TailCard.Boattail;
                (tail.LText, tail.AText, tail.BText) = ("0.18", "0.264", "0.21");
                Settle(200);
                Save(win, $"assist-tail-{tag}");
                Names(win, "assist-tail");
                tail.Card = Grt.Core.TailCard.Hollowbase;
                (tail.LText, tail.AText, tail.BText) = ("0.14", "0.17", "0.09");
                Settle(200);
                Save(win, $"assist-tail-hollow-{tag}");
                shell.AssistTail.Close();
                // a field's full tooltip, opened from the keyboard
                shell.Canvas.ShowAll = false;
                Settle(100);
                var scrub = win.GetVisualDescendants().OfType<Ogive.Controls.ScrubField>().First(f => (f.Field as FieldViewModel)?.Def == Fields.StartPressure);
                scrub.Focus(Avalonia.Input.NavigationMethod.Tab);
                Settle(400);
                Save(win, $"field-tooltip-{tag}");
                Avalonia.Controls.ToolTip.SetIsOpen(scrub, false);
                shell.Canvas.ShowAll = true;
                Settle(100);
                inspector.Offset = default;

                // powder synthesis: the load's pressure as the target, the nearest powders found and run (first 4)
                shell.OpenSynth();
                var synth = shell.Synth;
                synth.P.Enabled = true;
                double pShown = shell.Units.Result(Grt.Core.Quantity.Pressure).FromBase(shell.Session!.Latest?.Result.MaxPressure ?? 0);
                string Whole(double v) => Math.Round(v).ToString(System.Globalization.CultureInfo.InvariantCulture);
                (synth.P.TargetText, synth.P.MinText, synth.P.MaxText) = (Whole(pShown), Whole(pShown * 0.96), Whole(pShown * 1.03));
                synth.FindCommand.Execute(null);
                foreach (var p in synth.Found.Take(4).ToList()) synth.AddCommand.Execute(p);
                // 0.8: the pressure row's discard boxes ticked, the results sorted fastest first
                (synth.Filters[0].Min, synth.Filters[0].Max) = (true, true);
                synth.SortBy = Ogive.Features.Synth.SynthSort.VDown;
                var started = synth.StartCommand.ExecuteAsync(null);
                for (int i = 0; i < 120 && !started.IsCompleted; i++) Settle(250);
                Settle(200);
                Save(win, $"synth-{tag}");
                Names(win, "synth");
                // 0.9: the export menu with Show in browser
                if (win.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Avalonia.Automation.AutomationProperties.GetName(b) == Ogive.Core.Loc.T("Synth.Export")) is { Flyout: { } exportMenu } exportButton)
                {
                    exportMenu.ShowAt(exportButton);
                    Settle(300);
                    Save(win, $"synth-export-{tag}");
                    exportMenu.Hide();
                    Settle(100);
                }
                // a result's diagram
                synth.ShowCommand.Execute(synth.Results.FirstOrDefault());
                Settle(600, full: true);   // a focused field's caret blinks on the clock: this shot stays at the old time
                Save(win, $"synth-diagram-{tag}");
                Names(win, "synth-diagram");
                synth.UseListCommand.Execute(null);
                (synth.Filters[0].Min, synth.Filters[0].Max) = (false, false);
                synth.SortBy = Ogive.Features.Synth.SynthSort.None;
                synth.Close();
                // shot groups: a new sheet on the plain target, five shots, a flyer and the point of aim
                // (in the scratch copy only)
                shell.OpenGroups();
                var group = shell.Group;
                if (group.NoSheet) group.NewSheetCommand.Execute(null);
                foreach (var (x, y) in new[] { (0.50, 0.47), (0.56, 0.43), (0.45, 0.40), (0.54, 0.52), (0.48, 0.45), (0.66, 0.30) })
                    group.Pick(x, y, remove: false);
                group.ToggleFlyerCommand.Execute(group.Shots[^1]);
                group.UsePoaCommand.Execute(null);
                group.Pick(0.5, 0.5, remove: false);
                group.ShowOnCard = true;   // the tab's "Show in report", so the card offers it
                Settle(300);
                Save(win, $"group-{tag}");
                Names(win, "group");
                // a photo of a target as the background, its scale from two clicks, rings and a note
                string photo = Path.Combine(Path.GetTempPath(), "ogive-shots-target.png");
                File.WriteAllBytes(photo, ShotGroups.TargetPng());
                group.PickPhoto = () => Task.FromResult<string?>(photo);
                var loaded = group.LoadPhotoCommand.ExecuteAsync(null);
                for (int i = 0; i < 40 && !loaded.IsCompleted; i++) Settle(50);
                group.Pick(0.2, 0.5, remove: false);
                group.Pick(0.8, 0.5, remove: false);
                group.RefDistanceText = "120";
                group.SetScaleCommand.Execute(null);
                group.RingsOn = true;
                group.AddNoteCommand.Execute(null);
                group.UseReferenceCommand.Execute(null);
                Settle(300);
                Save(win, $"group-photo-{tag}");
                Names(win, "group-photo");
                group.Close();
                // the load's notes (scratch copy only): three notes, the second chosen, and the card's page of them
                {
                    var nd = shell.Session!.Doc;
                    foreach (var (t, x) in new[] { ("Range day 2026-11-14", "Cold, wind 4 mph from 9 o'clock.\nBarrel clean, first shot a cold bore."), ("Primer test", "CCI BR-4 against Federal 205M: same seating depth."), ("Next time", "Try 0.5 grain less.") })
                    {
                        Notes.Add(nd, t, new DateOnly(2026, 12, 5));
                        Notes.SetText(nd, Notes.List(nd)[^1].Id, x);
                    }
                    shell.OpenNotes();
                    shell.Notes.SelectCommand.Execute(shell.Notes.Rows[^3]);
                    Settle(300);
                    Save(win, $"notes-{tag}");
                    Names(win, "notes");
                    shell.Notes.Close();
                    shell.CardExtra.HasNotes = true;
                    shell.CardExtra.Open(CardExtras.ChargeChoices(nd, shell.Units), CardExtras.GroupChoices(nd), CardPaper.A4, (_, _, _, _, _) => { },
                        (m, g, pick, _) => shell.LoadCard(m, g, pick));
                    shell.CardExtra.ShowNotes = true;
                    Until(shell.CardExtra.Previewing, "the card preview");
                    while (shell.CardExtra.CanGoOn) { shell.CardExtra.NextPageCommand.Execute(null); Until(shell.CardExtra.Previewing, "the card preview"); }
                    Settle(150);
                    Save(win, $"card-notes-{tag}");
                    Names(win, "card-notes");
                    shell.CardExtra.Close();
                    shell.CardExtra.HasNotes = false;
                }
                // Brass, the user's lots of cases (side file in the scratch data folder): two lots, the first with a log,
                // used by the open load; then the same sheet with the calm notice a damaged file gives
                {
                    var book = Ogive.Core.Store.BrassLots.Open(new Ogive.Core.Store.SideStore());
                    book.Change(f =>
                    {
                        var lot = new Ogive.Core.Store.BrassLot { Id = "shots-a", Name = "Lapua 2026 #1", Maker = "LAPUA", Cartridge = shell.Session!.Text("caliber", "CaliberName").Trim(), Count = 100, Bought = "2026-03-14", Notes = "Weight-sorted, necks turned." };
                        foreach (var (kind, date, cases, len, note) in new (string, string, int?, double?, string)[]
                        {
                            (Ogive.Core.Store.BrassEvent.Fired, "2026-04-11", null, null, "Ladder"), (Ogive.Core.Store.BrassEvent.Trimmed, "2026-04-20", null, 0.04864, ""),
                            (Ogive.Core.Store.BrassEvent.Annealed, "2026-04-21", null, null, ""), (Ogive.Core.Store.BrassEvent.Fired, "2026-05-09", null, null, ""),
                            (Ogive.Core.Store.BrassEvent.Lost, "2026-05-09", 2, null, "Split necks"), (Ogive.Core.Store.BrassEvent.Fired, "2026-06-13", null, null, "Match"),
                        })
                            lot.Events.Add(new Ogive.Core.Store.BrassEvent { Id = Ogive.Core.Store.BrassLots.NewId(), Kind = kind, Date = date, Cases = cases, LengthM = len, Note = note });
                        f.Lots.Add(lot);
                        f.Lots.Add(new Ogive.Core.Store.BrassLot { Id = "shots-b", Name = "Peterson 2025", Maker = "PETERSON", Cartridge = "30-06 Springfield", Count = 50, Bought = "2025-11-02" });
                    });
                    shell.OpenBrass();
                    shell.Brass.UseForOpenLoad();
                    shell.Brass.PickKind(Ogive.Core.Store.BrassEvent.Trimmed);
                    Settle(300);
                    Save(win, $"brass-{tag}");
                    Names(win, "brass");
                    shell.Brass.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.BrassFile>.NoticeFor(Ogive.Core.Store.BrassLots.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "brass-lots.json.damaged-20261205-101500")!;
                    Settle(200);
                    Save(win, $"brass-damaged-{tag}");
                    shell.Brass.FileNote = "";
                    shell.Brass.Close();
                }
                // The Pcd assistant keeping its weights in the open load's lot (the "shots-a"), then Cases by
                // lot: a second set weighed, sorted into bins by weight, and a few runout readings
                {
                    shell.OpenAssist(Fields.BulkDensity);
                    var pl = shell.AssistPcd;
                    (pl.Cases[0].EmptyText, pl.Cases[0].PowderFilledText, pl.Cases[0].WaterFilledText) = Weighed(shell.Imperial, 180, 225, 232);
                    (pl.Cases[1].EmptyText, pl.Cases[1].PowderFilledText, pl.Cases[1].WaterFilledText) = Weighed(shell.Imperial, 181.5, 226.5, 231.5);
                    pl.KeepInLot();
                    Settle(200);
                    Save(win, $"assist-pcd-lot-{tag}");
                    Names(win, "assist-pcd-lot");
                    // Fill over typed weights offers Put back beside its note
                    (pl.Cases[0].EmptyText, pl.Cases[0].PowderFilledText, pl.Cases[0].WaterFilledText) = Weighed(shell.Imperial, 190, 235, 242);
                    pl.FillFromLot();
                    Settle(200);
                    Save(win, $"assist-pcd-putback-{tag}");
                    Names(win, "assist-pcd-putback");
                    pl.PutBack();
                    pl.Close();
                    const double grain = 6.479891e-5;
                    var weighed = new Ogive.Core.Store.WeighSet
                    {
                        Id = "shots-set", Date = "2026-06-20",
                        Cases = Enumerable.Range(3, 10).Select(n => new Ogive.Core.Store.CaseWeight
                        {
                            Number = n,
                            EmptyKg = (179.2 + (n * 37 % 23) * 0.13) * grain,
                            WaterKg = (231.2 + (n * 37 % 23) * 0.13 + (n * 11 % 7) * 0.05) * grain,
                        }).ToList(),
                    };
                    shell.Cases.Book().Change(f =>
                    {
                        Ogive.Core.Store.BrassCases.Keep(f, "shots-a", weighed);
                        Ogive.Core.Store.BrassCases.AddMeasures(f, "shots-a", new[] { 0.0010, 0.0015, 0.0008, 0.0021, 0.0012 }.Select((inch, i) =>
                            new Ogive.Core.Store.CaseMeasure { Id = Ogive.Core.Store.BrassCases.NewId(), Kind = Ogive.Core.Store.CaseMeasure.Runout, Date = "2026-06-21", Case = 3 + i, ValueM = inch * 0.0254, Note = i == 3 ? "Re-seated" : "" }).ToList());
                    });
                    shell.OpenCases("shots-a");
                    Settle(300);
                    Save(win, $"cases-weights-{tag}");
                    Names(win, "cases-weights");
                    shell.Cases.ChoosePart(shell.Cases.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Sorting));
                    Settle(300);
                    Save(win, $"cases-sorting-{tag}");
                    Names(win, "cases-sorting");
                    shell.Cases.ChoosePart(shell.Cases.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Logs));
                    Settle(300);
                    Save(win, $"cases-logs-{tag}");
                    Names(win, "cases-logs");
                    shell.Cases.Close();
                }
                // Test plan, a printable range test plan for the open load (side file in the scratch data folder):
                // charges typed around the load's own, randomised by a fixed seed, its first page previewed
                {
                    shell.OpenPlan();
                    shell.Plan.NewPlan();
                    if (shell.Plan.HasSelected)
                    {
                        double kg = shell.Session!.GetBase(Fields.Charge);
                        shell.Plan.UseTyped();
                        shell.Plan.Name = "Ladder, cold barrel";
                        shell.Plan.ChargesText = string.Join("  ", Enumerable.Range(0, 5).Select(i => Format.Charge(kg * (0.97 + 0.01 * i), shell.Units)));
                        shell.Plan.ShotsText = "3";
                        shell.Plan.SeedText = "4242";
                        shell.Plan.Commit();
                        shell.Plan.Randomise();
                        Until(shell.Plan.Previewing, "the plan preview");
                    }
                    Settle(300);
                    Save(win, $"plan-{tag}");
                    Names(win, "plan");
                    // the printed page itself, once (it has no theme): page 1 at a size to read
                    if (!_fit && tag.EndsWith("light") && shell.Plan.Sheet() is { Rows.Count: > 0 } planSheet)
                        File.WriteAllBytes(Path.Combine(_out, $"plan-page-{tag}.png"), Ogive.Features.Plan.PlanPdf.PagePng(planSheet, CardPaper.A4, 0, 1100));
                    shell.Plan.Close();
                }
                // Checklists, the user's own step lists (side file in the scratch data folder): the loading starter
                // as a list, then a run of it for the open load with a batch typed and its first steps ticked
                {
                    shell.OpenChecklists();
                    if (!shell.Checklists.HasLists) { shell.Checklists.AddLoadingStarter(); shell.Checklists.AddRangeStarter(); }
                    shell.Checklists.SelectListCommand.Execute(shell.Checklists.Lists[0]);
                    Until(shell.Checklists.Previewing, "the checklist preview");
                    Settle(300);
                    Save(win, $"checklists-{tag}");
                    Names(win, "checklists");
                    if (!shell.Checklists.HasRuns) shell.Checklists.StartRun(); else shell.Checklists.ShowRunsTab();
                    if (shell.Checklists.HasRun)
                    {
                        shell.Checklists.Batch = "Lot 7, box 2";
                        shell.Checklists.Commit();
                        foreach (var row in shell.Checklists.RunSteps.Where(r => r.IsTickable).Take(4)) row.Done = true;
                    }
                    Until(shell.Checklists.Previewing, "the run preview");
                    Settle(300);
                    Save(win, $"checklists-run-{tag}");
                    Names(win, "checklists-run");
                    if (!_fit && tag.EndsWith("light") && shell.Checklists.Sheet() is { Rows.Count: > 0 } runSheet)
                        File.WriteAllBytes(Path.Combine(_out, $"checklists-page-{tag}.png"), Ogive.Features.Checklists.ChecklistPdf.PagePng(runSheet, CardPaper.A4, 0, 1100));
                    shell.Checklists.Close();
                }
                // Stock, the components on hand and the cost of a round of the open load (side file in the scratch
                // data folder): its powder, primers and bullets picked and priced, the lot above priced, one use logged; then a
                // component with its low-stock mark reached
                {
                    var stockBook = Ogive.Core.Store.Stock.Open(new Ogive.Core.Store.SideStore());
                    var link = Ogive.Core.Store.LoadLinks.For(shell.Session!);
                    var who = Ogive.Core.Store.LoadLinks.IdentityOf(shell.Session!);
                    if (link != null && stockBook.Data.Items.Count == 0)
                        stockBook.Change(f =>
                        {
                            double charge = shell.Session!.GetBase(Fields.Charge);
                            f.Items.Add(new Ogive.Core.Store.StockItem { Id = "shots-p", Kind = Ogive.Core.Store.StockItem.Powder, Name = who.Powder.Length > 0 ? who.Powder : "Powder",
                                OnHand = 0.45359237 * 3.4, PackPrice = 52.99m, PackSize = 0.45359237, Low = 0.45359237 });
                            f.Items.Add(new Ogive.Core.Store.StockItem { Id = "shots-p2", Kind = Ogive.Core.Store.StockItem.Powder, Name = "Spare powder", OnHand = 0.3, PackPrice = 48.50m, PackSize = 0.45359237, Low = 0.45359237 });
                            f.Items.Add(new Ogive.Core.Store.StockItem { Id = "shots-r", Kind = Ogive.Core.Store.StockItem.Primer, Name = "Large rifle primers", OnHand = 1460, PackPrice = 109.99m, PackSize = 1000 });
                            f.Items.Add(new Ogive.Core.Store.StockItem { Id = "shots-b", Kind = Ogive.Core.Store.StockItem.Bullet, Name = who.Bullet.Length > 0 ? who.Bullet : "Bullet", OnHand = 212, PackPrice = 54.99m, PackSize = 100, Low = 100 });
                            f.Brass.Add(new Ogive.Core.Store.StockBrass { Lot = "shots-a", PackPrice = 129.99m, PackSize = 100, Firings = 6 });
                            f.Loads.Add(new Ogive.Core.Store.StockLoad { Load = link, Powder = "shots-p", Primer = "shots-r", Bullet = "shots-b" });
                            f.Log.Add(new Ogive.Core.Store.StockUse { Id = "shots-u", Date = "2026-11-28", Rounds = 40, Load = link.FileName, Taken =
                            [
                                new() { Item = "shots-p", Kind = Ogive.Core.Store.StockItem.Powder, Name = who.Powder, Amount = charge * 40 },
                                new() { Item = "shots-r", Kind = Ogive.Core.Store.StockItem.Primer, Name = "Large rifle primers", Amount = 40 },
                                new() { Item = "shots-b", Kind = Ogive.Core.Store.StockItem.Bullet, Name = who.Bullet, Amount = 40 },
                            ] });
                        });
                    // The primers' buys (two packs, each with its day and shop) and the lot's day and shop; written before
                    // the sheet first opens, as it reads the side file only then
                    if (stockBook.Data.Items.FirstOrDefault(i => i.Id == "shots-r") is { Buys: null })
                        stockBook.Change(f =>
                        {
                            Ogive.Core.Cost.AddBuy(f, "shots-r", new Ogive.Core.Store.StockBuy { Date = "2026-03-14", Price = 99.99m, Size = 1000, Shop = "Gun show" }, false);
                            Ogive.Core.Cost.AddBuy(f, "shots-r", new Ogive.Core.Store.StockBuy { Date = "2026-10-02", Price = 109.99m, Size = 1000, Shop = "Local shop, sale" }, false);
                            var lot = Ogive.Core.Store.Stock.BrassFor(f, "shots-a");
                            (lot.Bought, lot.Shop) = ("2026-02-20", "Maker's own store");
                        });
                    shell.OpenStock();
                    Settle(300);
                    Save(win, $"stock-{tag}");
                    Names(win, "stock");
                    shell.Stock.SelectId("shots-p2");
                    Settle(200);
                    Save(win, $"stock-item-{tag}");
                    Names(win, "stock-item");
                    // The buys, the lot's day, shop and spread, and the Costs page (what if with the spare powder)
                    shell.Stock.SelectId("shots-r");
                    Settle(200);
                    Save(win, $"stock-buys-{tag}");
                    Names(win, "stock-buys");
                    shell.Stock.SelectId(Ogive.Features.Stock.StockViewModel.LotId("shots-a"));
                    Settle(200);
                    Save(win, $"stock-lot-{tag}");
                    Names(win, "stock-lot");
                    shell.Stock.SelectId(Ogive.Features.Stock.StockViewModel.CostsId);
                    if (shell.Stock.WhatIfPowders.FirstOrDefault(c => c.Id == "shots-p2") is { } spare) shell.Stock.WhatIfPowder = spare;
                    Settle(300);
                    Save(win, $"stock-costs-{tag}");
                    Names(win, "stock-costs");
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "StockDetail").Offset = new Vector(0, 5000);
                    Settle(200);
                    Save(win, $"stock-costs-end-{tag}");
                    Names(win, "stock-costs-end");
                    shell.Stock.Close();
                }
                // Range days (side file in the scratch data folder): two days, the first linked to the open load and run
                // at its measured ammunition temperature; then the same sheet with the calm notice a damaged file gives
                {
                    var book = Ogive.Core.Store.RangeDays.Open(new Ogive.Core.Store.SideStore());
                    if (book.Data.Days.All(d => d.Id != "shots-r1"))
                        book.Change(f =>
                        {
                            f.Days.Add(new Ogive.Core.Store.RangeDay { Id = "shots-r2", Date = "2026-08-16", Place = "Club range, 300 m", AirTempC = 31, PressurePa = 101300,
                                PressureKind = Ogive.Core.Store.RangeDay.SeaLevel, HumidityPct = 35 });
                            f.Days.Add(new Ogive.Core.Store.RangeDay { Id = "shots-r1", Date = "2026-11-28", Place = "Krieger range", AirTempC = 4.5, PressurePa = 84200,
                                HumidityPct = 62, WindSpeedMs = 3.1, WindFromDeg = 270, AmmoTemp = Ogive.Core.Store.RangeDay.Measured, AmmoTempC = 6,
                                Notes = "Ammunition kept in the truck. Light wind from the left.", Load = Ogive.Core.Store.LoadLinks.For(shell.Session!),
                                Plan = shell.Plan.SelectedId });   // shot to the plan the scene above made
                        });
                    shell.Conditions.RunWork = work => Task.FromResult(work());
                    shell.OpenConditions();
                    _ = shell.Conditions.Run();
                    Settle(300);
                    Save(win, $"range-{tag}");
                    Names(win, "range");
                    // 2.0 access (A7): a message while the sheet is open keeps off its card (look at it with --size=960x540)
                    shell.Say("Saved.");
                    Settle(300);
                    Save(win, $"range-toast-{tag}", keepToast: true);
                    shell.ToastOpen = false;
                    shell.Conditions.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.RangeDayFile>.NoticeFor(Ogive.Core.Store.RangeDays.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "range-days.json.damaged-20261205-101500")!;
                    Settle(200);
                    Save(win, $"range-damaged-{tag}");
                    shell.Conditions.FileNote = "";
                    shell.Conditions.Close();
                }
                // Brass ▸ Life for the open load's lot (the "shots-a"): case lengths measured between the
                // firings, the user's own rules (two of them reached, shown as reminders), a pocket note, and the range
                // day linked to the open load waiting to be added as a firing
                {
                    shell.OpenBrassLife();
                    var life = shell.Brass;
                    if (!life.Current().Lots.Any(l => l.Id == life.SelectedId && l.Events.Any(e => e.Kind == Ogive.Core.Store.BrassEvent.Measured)))
                    {
                        string L(double mm) => (shell.Imperial ? mm / 25.4 : mm).ToString(shell.Imperial ? "0.0000" : "0.00", Ogive.Core.Loc.Culture);
                        foreach (var (date, mm) in new[] { ("2026-04-01", 48.56), ("2026-04-19", 48.72), ("2026-06-12", 48.68), ("2026-06-30", 48.75) })
                        {
                            life.LifeDate = Ogive.Core.EntryDates.Show(date, Ogive.Core.Loc.Culture);
                            life.MeasuredText = L(mm);
                            life.AddLength();
                        }
                        life.ChooseFeel(life.Feels.First(f => f.Key == Ogive.Core.BrassLife.Firm));
                        life.PocketNote = "Primers seat firmly.";
                        life.AddPocket();
                        (life.RuleFiringsText, life.RuleAnnealText, life.RuleTrimText) = ("10", "2", L(48.70));
                        life.RuleLoose = true;
                        life.Commit();
                        life.LifeDate = Ogive.Core.EntryDates.Show("2026-12-06", Ogive.Core.Loc.Culture);
                    }
                    Settle(300);
                    Save(win, $"brass-life-{tag}");
                    Names(win, "brass-life");
                    life.ChoosePart(life.Parts.First(p => p.Key == Ogive.Features.Brass.BrassViewModel.LotPart));
                    life.Close();
                }
                // Match log (side file in the scratch data folder): three matches and two ammo lots, the newest match
                // with its stages and misses by cause; the first lot's results across its matches; then the calm notice a damaged
                // file gives
                {
                    var book = Ogive.Core.Store.MatchLog.Open(new Ogive.Core.Store.SideStore());
                    if (book.Data.Matches.All(m => m.Id != "shots-m1"))
                        book.Change(f =>
                        {
                            f.Lots.Add(new Ogive.Core.Store.AmmoLot { Id = "shots-l2", Name = "Spring lot", Loaded = "2026-03-02", Rounds = 150 });
                            f.Lots.Add(new Ogive.Core.Store.AmmoLot { Id = "shots-l1", Name = "Fall lot #2", Loaded = "2026-09-20", Rounds = 200, BrassLot = "shots-a",
                                Notes = "Weighed to 0.1 gr, seated 0.020 in off.", Load = Ogive.Core.Store.LoadLinks.For(shell.Session!) });
                            f.Matches.Add(new Ogive.Core.Store.MatchEntry { Id = "shots-m3", Date = "2026-05-17", Place = "Club range", Discipline = "F-Class",
                                Rifle = "F-Class rifle, barrel 2", AmmoLot = "shots-l2", RoundsFired = 66, Score = "588-31X" });
                            f.Matches.Add(new Ogive.Core.Store.MatchEntry { Id = "shots-m2", Date = "2026-10-11", Place = "Club range", Discipline = "F-Class",
                                Rifle = "F-Class rifle, barrel 2", AmmoLot = "shots-l1", RoundsFired = 66, Score = "592-38X" });
                            f.Matches.Add(new Ogive.Core.Store.MatchEntry
                            {
                                Id = "shots-m1", Date = "2026-11-22", Place = "Regional range", Discipline = "F-Class", Rifle = "F-Class rifle, barrel 2",
                                AmmoLot = "shots-l1", RoundsFired = 72, AirTempC = 7, HumidityPct = 58, WindSpeedMs = 4.2, WindFromDeg = 300,
                                ConditionsNote = "Gusty from the left, mirage after noon.", Score = "593-35X", Notes = "Held off one MOA left on the last string.",
                                Stages =
                                [
                                    new() { Id = "shots-s1", Name = "300 yd", Score = "200-14X", Notes = "Calm" },
                                    new() { Id = "shots-s2", Name = "600 yd", Score = "197-11X", Notes = "Two 9s in a gust", MissWind = 2 },
                                    new() { Id = "shots-s3", Name = "1000 yd", Score = "196-10X", Notes = "Let-off pulled one", MissWind = 1, MissMe = 1, MissAmmo = 1 },
                                ],
                            });
                        });
                    shell.OpenMatches();
                    shell.Match.ShowMatchList();
                    Settle(300);
                    Save(win, $"match-{tag}");
                    Names(win, "match");
                    shell.Match.ShowLotList();
                    Settle(300);
                    Save(win, $"match-lot-{tag}");
                    Names(win, "match-lot");
                    shell.Match.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.MatchFile>.NoticeFor(Ogive.Core.Store.MatchLog.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "matches.json.damaged-20261205-101500")!;
                    shell.Match.ShowMatchList();
                    Settle(200);
                    Save(win, $"match-damaged-{tag}");
                    shell.Match.FileNote = "";
                    shell.Match.Close();
                }
                // Spreads (side file in the scratch data folder): the open load's own variation in charge, case volume,
                // seating depth and powder temperature, a fixed seed, run through the engine; a model estimate
                {
                    var link = Ogive.Core.Store.LoadLinks.For(shell.Session!);
                    var book = Ogive.Core.Store.Spreads.Open(new Ogive.Core.Store.SideStore());
                    if (link != null)
                        book.Change(f =>
                        {
                            var l = Ogive.Core.Store.Spreads.For(f, link, () => 4242);
                            l.Charge = new() { On = true, Sd = 0.1 * 64.79891e-6 };
                            l.CaseVolume = new() { On = true, Sd = 0.015e-6 };
                            l.BulletWeight = new() { On = false, Sd = 0 };
                            l.Seating = new() { On = true, Sd = 0.05e-3 };
                            l.Temperature = new() { On = true, Sd = 3 };
                            l.Samples = 1000;
                            l.Seed = 4242;
                            l.Day = "";
                        });
                    shell.Spreads.RunWork = work => Task.FromResult(work());
                    shell.OpenSpreads();
                    _ = shell.Spreads.Run();
                    Settle(300);
                    Save(win, $"spreads-{tag}");
                    Names(win, "spreads");
                    // The Distribution tab (histograms, the cartridge's ceiling and the share past it)
                    shell.Spreads.ChooseTab(shell.Spreads.Tabs[1]);
                    Settle(300);
                    Save(win, $"spreads-dist-{tag}");
                    Names(win, "spreads-dist");
                    // The tolerance budget of that result, biggest share first
                    shell.Spreads.Budget.RunWork = work => Task.FromResult(work());
                    _ = shell.Spreads.Budget.Run();
                    shell.Spreads.ChooseTab(shell.Spreads.Tabs[2]);
                    Settle(300);
                    Save(win, $"spreads-budget-{tag}");
                    Names(win, "spreads-budget");
                    // its foot: the shares' sum, how a share is worked out, in pressure
                    shell.Spreads.Budget.Quantity = Ogive.Core.BudgetQuantity.Pressure;
                    Settle(100);
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "BudgetRegion").Offset = new Vector(0, 5000);
                    Settle(150);
                    Save(win, $"spreads-budget-foot-{tag}");
                    shell.Spreads.Close();
                }
                // The Explorer's powder finder (side file in the scratch data folder): the charge at which each of the
                // first powders reaches the cartridge's ceiling, one plain engine run each; a model estimate, not load data
                {
                    shell.OpenExplorer();
                    var all = shell.Explorer.PowderRows;
                    shell.Explorer.PowderRows = () => all().Take(14).ToList();
                    shell.Explorer.RunWork = work => Task.FromResult(work());
                    _ = shell.Explorer.Run();
                    Settle(300);
                    Save(win, $"explorer-{tag}");
                    Names(win, "explorer");
                    // Goal seek, the charge for a muzzle velocity a little under the load's own (under the
                    // cartridge's ceiling) and the seating for the load's nearest barrel-time node; model estimates
                    shell.Explorer.SeekWork = work => Task.FromResult(work());
                    shell.Explorer.ChooseTab(shell.Explorer.Tabs[1]);
                    double ownV = Simulation.Run(shell.Session!.Doc.Snapshot(), shell.Session.Settings).Result.MuzzleVelocity;
                    shell.Explorer.SeekVelocity();
                    shell.Explorer.SeekTargetText = Math.Round(shell.Units.Result(Grt.Core.Quantity.Velocity).FromBase(ownV * 0.98)).ToString(Loc.Culture);
                    _ = shell.Explorer.FindCharge();
                    _ = shell.Explorer.FindSeating();
                    Settle(300);
                    Save(win, $"explorer-seek-{tag}");
                    Names(win, "explorer-seek");
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "SeekRegion").Offset = new Vector(0, 5000);
                    Settle(150);
                    Save(win, $"explorer-seek-foot-{tag}");
                    // Three of those powders and the load's own over the ladder page's default range, velocity
                    // with peak pressure on the second axis and the ceiling drawn on it; a point's readout as if hovered
                    {
                        var trade = shell.Explorer.Tradeoff;
                        shell.Explorer.ChooseTab(shell.Explorer.Tabs[2]);
                        foreach (var pick in trade.FinderPicks.Take(3).ToList()) trade.AddLine(Ogive.Core.TradeLine.Of(pick.Powder), quiet: true);
                        trade.UseLadder = false;
                        trade.Axis2Pick = trade.Axis2Choices.First(c => c.Axis == Ogive.Core.TradeAxis.Pressure);
                        trade.RunWork = work => Task.FromResult(work());
                        _ = trade.RunTradeoff();
                        Settle(300);
                        var chart = win.GetVisualDescendants().OfType<Ogive.Controls.TradeoffChart>().First();
                        chart.BringIntoView();
                        chart.Probe(1, 6);
                        Settle(200);
                        Save(win, $"explorer-tradeoff-{tag}");
                        Names(win, "explorer-tradeoff");
                        shell.Explorer.ChooseTab(shell.Explorer.Tabs[0]);
                    }
                    shell.Explorer.PowderRows = all;
                    shell.Explorer.Close();
                }
                // Downrange, the open load's trajectory from GMP's exterior ballistics at the linked range day's powder
                // temperature, then the vertical spread from the Spreads scene's variation (fixed seed); model estimates
                {
                    shell.Downrange.RunWork = work => Task.FromResult(work());
                    shell.OpenDownrange();
                    if (shell.Downrange.DayChoices.FirstOrDefault(c => c.Id == "shots-r1") is { } day) shell.Downrange.ChooseDay(day);
                    Settle(300);
                    Save(win, $"downrange-{tag}");
                    Names(win, "downrange");
                    _ = shell.Downrange.RunSpread();
                    Settle(300);
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SpreadSection").BringIntoView();
                    Settle(200);
                    Save(win, $"downrange-spread-{tag}");
                    Names(win, "downrange-spread");
                    // GMP's aerodynamic jump on, in a crosswind from the right: its switch, the note on
                    // what it comes from, the jump's own column and the Sg in the summary; both steps undone after
                    {
                        var dr = shell.Downrange;
                        dr.Wind.Text = Format.Number(shell.Imperial ? 10 : 4, 0);
                        dr.Direction.Text = "90";
                        dr.Commit();
                        dr.AeroJump = true;
                        Settle(300);
                        win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "AeroJumpRow").BringIntoView();
                        Settle(200);
                        Save(win, $"downrange-aero-{tag}");
                        Names(win, "downrange-aero");
                        win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "TrajectoryTable").BringIntoView();
                        Settle(200);
                        Save(win, $"downrange-aero-table-{tag}");
                        dr.Undo();
                        dr.Undo();
                    }
                    shell.Downrange.Close();
                }
                // Pressure traces. Two MADE-UP strain-gauge exports (written here, no real trace data) brought in for
                // the open load: the mapping step with its preview, then the overlay on GMP's curve at the trace's charge and the
                // trend between the two charges; the trace is read relative only, the model peak is a model estimate
                {
                    var tr = shell.Traces;
                    tr.RunWork = work => Task.FromResult(work());
                    tr.ReadWork = work => Task.FromResult(work());
                    shell.OpenTraces();
                    while (tr.Items.Count > 0) tr.Items[0].DeleteCommand.Execute(null);   // a run before this one left its traces
                    string dir = Path.Combine(Path.GetTempPath(), "ogive-shots-traces"); Directory.CreateDirectory(dir);
                    double kgT = shell.Session!.GetBase(Fields.Charge);
                    string MadeUpTrace(string name, double height, double peakUs, int seed)
                    {
                        var rnd = new Random(seed);
                        var sb = new System.Text.StringBuilder("# MADE-UP trace for the screenshots, not a measurement\nTime (us),CH1 (mV)\n");
                        for (int i = 0; i < 2600; i++)
                        {
                            double x = (i - 300) / peakUs;
                            double v = 12 + height * (x <= 0 ? 0 : Math.Pow(x, 3) * Math.Exp(3 * (1 - x))) + (rnd.NextDouble() - 0.5) * 3;
                            sb.Append(i).Append(',').Append(v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                        }
                        string path = Path.Combine(dir, name);
                        File.WriteAllText(path, sb.ToString());
                        return path;
                    }
                    _ = tr.ImportFrom(MadeUpTrace("Made-up shot A.csv", 880, 420, 44));
                    tr.ImportCharge = Format.Editable(Format.Charge(kgT * 0.97, shell.Units));
                    tr.AddTrace();
                    _ = tr.ImportFrom(MadeUpTrace("Made-up shot B.csv", 940, 400, 45));
                    tr.ImportCharge = Format.Editable(Format.Charge(kgT, shell.Units));
                    Settle(300);
                    Save(win, $"traces-import-{tag}");
                    Names(win, "traces-import");
                    tr.AddTrace();
                    Settle(300);
                    Save(win, $"traces-{tag}");
                    Names(win, "traces");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "TrendSection").BringIntoView();
                    Settle(200);
                    Save(win, $"traces-trend-{tag}");
                    Names(win, "traces-trend");
                    tr.Close();
                }
                // Handguns (side file in the scratch data folder): the open load's power factor from a typed velocity
                // against a typed threshold, its model estimate at the coldest temperature, two crimps; a revolver with its
                // cylinder gap (a note only) and a plunk test and a feed note
                {
                    var book = Ogive.Core.Store.Handguns.Open(new Ogive.Core.Store.SideStore());
                    var hlink = Ogive.Core.Store.LoadLinks.For(shell.Session!);
                    if (book.Data.Guns.All(g => g.Id != "shots-g1") && hlink != null)
                        book.Change(f =>
                        {
                            f.Guns.Add(new Ogive.Core.Store.Handgun { Id = "shots-g1", Name = "Range revolver", Kind = Ogive.Core.Store.Handguns.Revolver,
                                BarrelM = 0.1524, GapM = 0.000152, Notes = "Six-shot. Cylinder 4 is a little tight on the plunk test.",
                                Checks =
                                [
                                    new() { Id = "shots-c1", Date = "2026-11-28", Kind = Ogive.Core.Store.Handguns.Plunk, Result = Ogive.Core.Store.Handguns.Passed, Load = hlink.FileName, Note = "All six chambers" },
                                    new() { Id = "shots-c2", Date = "2026-11-30", Kind = Ogive.Core.Store.Handguns.Feed, Result = "", Load = hlink.FileName, Note = "Speed loader drops clean" },
                                ] });
                            f.Guns.Add(new Ogive.Core.Store.Handgun { Id = "shots-g2", Name = "Competition pistol", Kind = Ogive.Core.Store.Handguns.Pistol, BarrelM = 0.127 });
                            var r = Ogive.Core.Store.Handguns.For(f, hlink);
                            (r.VelocityMs, r.Threshold, r.ColdC) = (820, 300, -10);
                            r.Crimps.Add(new() { Id = "shots-k1", Date = "2026-11-27", Type = Ogive.Core.Store.Handguns.Roll, DiameterM = 0.00955, Note = "Into the cannelure" });
                            r.Crimps.Add(new() { Id = "shots-k2", Date = "2026-11-12", Type = Ogive.Core.Store.Handguns.Taper, DiameterM = 0.0096 });
                        });
                    shell.OpenHandguns();
                    Settle(300);
                    Save(win, $"handguns-{tag}");
                    Names(win, "handguns");
                    shell.Handguns.Close();
                }
                // Find (side file in the scratch data folder): one search across every side file written above and the
                // loads; the revolver tagged and coloured, a crimp archived, a saved filter; then the same results by month
                {
                    var book = Ogive.Core.Store.FindMarks.Open(new Ogive.Core.Store.SideStore());
                    if (book.Data.Marks.All(m => m.Id != "shots-g1"))
                        book.Change(f =>
                        {
                            f.Marks.Add(new Ogive.Core.Store.FindMark { Sheet = "handguns", Id = "shots-g1", Tags = ["club match", "revolver"], Colour = Ogive.Core.Store.FindMarks.Blue });
                            f.Marks.Add(new Ogive.Core.Store.FindMark { Sheet = "handguns", Id = "shots-g2", Colour = Ogive.Core.Store.FindMarks.Green });
                            f.Marks.Add(new Ogive.Core.Store.FindMark { Sheet = "handguns", Id = "shots-k2", Archived = true, ArchivedOn = "2026-12-01" });
                            f.Filters.Add(new Ogive.Core.Store.SavedFilter { Id = "shots-f1", Name = "Revolver work", Query = "revolver" });
                            f.Filters.Add(new Ogive.Core.Store.SavedFilter { Id = "shots-f2", Name = "Blue labels", Colour = Ogive.Core.Store.FindMarks.Blue });
                        });
                    shell.Find.RunWork = work => Task.FromResult(work());
                    shell.OpenFind();
                    Settle(300);
                    shell.Find.Query = "revolvr";   // a typo, forgiven
                    if (shell.Find.Rows.FirstOrDefault(r => r.Hit.Id == "shots-g1") is { } row) shell.Find.Select(row);
                    Settle(300);
                    Save(win, $"find-{tag}");
                    Names(win, "find");
                    shell.Find.Query = "";
                    if (shell.Find.Rows.FirstOrDefault(r => r.Hit.Id == "shots-g1") is { } again) shell.Find.Select(again);
                    shell.Find.ShowTimeline();
                    Settle(300);
                    Save(win, $"find-timeline-{tag}");
                    Names(win, "find-timeline");
                    shell.Find.ShowList();
                    shell.Find.Close();
                }
                // Optics & zero (side file in the scratch data folder): two scopes; the first with a tall-target test
                // whose factor it uses, and three zeros, the last after a change of ammunition lot (the shift log); the helper
                // measuring at the objective; then the Downrange sheet with that scope's clicks
                {
                    var book = Ogive.Core.Store.OpticsStore.Open(new Ogive.Core.Store.SideStore());
                    if (book.Data.Scopes.All(s => s.Id != "shots-s1"))
                        book.Change(f =>
                        {
                            double d = shell.Imperial ? 91.44 : 100;   // 100 yd or 100 m
                            double? factor = Ogive.Core.OpticsMath.Factor(100, 0.1, Ogive.Core.OpticsMath.Mil, d, 0.00988 * d);
                            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s1", Name = "5-25×56 FFP", Rifle = "6.5 Creedmoor bench", SightHeightM = 0.0485,
                                ClickValue = 0.1, ClickUnit = Ogive.Core.OpticsMath.Mil, Factor = factor });
                            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s2", Name = "3-15×44", Rifle = "Hunting rifle", SightHeightM = 0.040,
                                ClickValue = 0.25, ClickUnit = Ogive.Core.OpticsMath.Moa });
                            f.Tests.Add(new Ogive.Core.Store.TallTargetTest { Id = "shots-t1", Scope = "shots-s1", Date = "2026-10-02", DistanceM = d, Clicks = 100, MeasuredM = 0.00988 * d });
                            var link = Ogive.Core.Store.LoadLinks.For(shell.Session!);
                            f.Zeros.Add(new Ogive.Core.Store.ZeroRecord { Id = "shots-z1", Scope = "shots-s1", Date = "2026-09-14", RangeM = d, AmmoLot = "2291",
                                Load = link, ElevationClicks = 0, WindageClicks = 0, AirTempC = 18, HumidityPct = 45 });
                            f.Zeros.Add(new Ogive.Core.Store.ZeroRecord { Id = "shots-z2", Scope = "shots-s1", Date = "2026-10-30", RangeM = d, AmmoLot = "2291",
                                Load = link, ElevationClicks = 0, WindageClicks = 1, AirTempC = 9, HumidityPct = 60 });
                            f.Zeros.Add(new Ogive.Core.Store.ZeroRecord { Id = "shots-z3", Scope = "shots-s1", Date = "2026-11-28", RangeM = d, AmmoLot = "2407",
                                Load = link, ElevationClicks = 3, WindageClicks = 1, AirTempC = 4.5, PressurePa = 84200, HumidityPct = 62, Notes = "New lot of primers." });
                        });
                    shell.OpenOptics();
                    var op = shell.Optics;
                    op.HelperA = shell.Imperial ? "2.165" : "55";
                    op.HelperB = shell.Imperial ? "0.150" : "3.8";
                    op.HelperC = shell.Imperial ? "0.750" : "19";
                    Settle(300);
                    Save(win, $"optics-{tag}");
                    Names(win, "optics");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SightHelper").BringIntoView();
                    Settle(200);
                    Save(win, $"optics-zero-{tag}");
                    Names(win, "optics-zero");
                    (op.HelperA, op.HelperB, op.HelperC) = ("", "", "");
                    op.Close();
                    shell.Downrange.RunWork = work => Task.FromResult(work());
                    shell.OpenDownrange();
                    if (shell.Downrange.ScopeChoices.FirstOrDefault(c => c.Id == "shots-s1") is { } scope) shell.Downrange.ChooseScope(scope);
                    Settle(300);
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ScopeSection").BringIntoView();
                    Settle(200);
                    Save(win, $"downrange-scope-{tag}");
                    Names(win, "downrange-scope");
                    shell.Downrange.ChooseScope(shell.Downrange.ScopeChoices[0]);
                    shell.Downrange.Close();
                }
                // Batch, the open load run once per row of a variation CSV (charge and seating), with a formula
                // column; GMP's engine on each copy, model estimates; the load itself is not changed
                {
                    var b = shell.Batch;
                    b.RunWork = work => Task.FromResult(work());
                    shell.OpenBatch();
                    double kgB = shell.Session!.GetBase(Fields.Charge), gr = Grt.Core.UnitCatalog.Find("gr")!.Factor;
                    string G(double f) => (kgB * f / gr).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    b.VariationsText = $"name,charge [gr],seating [in]\nlow,{G(0.97)},\nown,,\nhigh,{G(1.01)},\ndeeper,,0.35\n";
                    b.FormulasText = "per_grain = velocity / charge\nmargin = maxpressure - pressure";
                    b.RecipeName = "Ladder and seating";
                    _ = b.Run();
                    Settle(300);
                    Save(win, $"batch-{tag}");
                    Names(win, "batch");
                    b.VariationsText = "wind\n3\n";
                    b.FormulasText = "x = velocity / wind";
                    Settle(200);
                    Save(win, $"batch-wrong-{tag}");
                    Names(win, "batch-wrong");
                    b.VariationsText = b.FormulasText = b.RecipeName = "";
                    b.Close();
                }
                // Manual check. MADE-UP TEST ROWS, not from any manual: five "published" loads near the open load's
                // own charge (two with a pressure), written to the scratch data folder; each run through GMP's engine
                if (Ogive.Core.Store.LoadLinks.For(shell.Session!) is { } manualLink)
                {
                    var book = Ogive.Core.Store.ManualLoads.Open(new Ogive.Core.Store.SideStore());
                    double kgManual = shell.Session!.GetBase(Fields.Charge);
                    double vManual = Simulation.Run(shell.Session.Doc.Snapshot(), shell.Session.Settings).Result.MuzzleVelocity;
                    double[] steps = [0.94, 0.96, 0.98, 1.00, 1.02];
                    book.Change(f =>
                    {
                        for (int i = 0; i < steps.Length; i++)
                            Ogive.Core.Store.ManualLoads.Put(f, manualLink, new Ogive.Core.Store.PublishedLoad
                            {
                                Id = $"shots-m{i}", Source = $"Made-up test data {(i < 3 ? "A" : "B")}, p. {10 + i}",
                                ChargeKg = kgManual * steps[i], VelocityMs = vManual * (steps[i] + (i % 2 == 0 ? 0.012 : -0.006)),
                                PressureBar = i is 1 or 3 ? 3200 + 180 * i : 0,
                            });
                    }, out _);
                    shell.Manual.RunWork = work => Task.FromResult(work());
                    shell.OpenManual();
                    Settle(300);
                    Save(win, $"manual-{tag}");
                    Names(win, "manual");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ChartArea").BringIntoView();
                    Settle(200);
                    Save(win, $"manual-charts-{tag}");
                    Names(win, "manual-charts");
                    // A published load typed in, then Close: the question
                    shell.Manual.SourceText = "Made-up test data C, p. 20";
                    _ = shell.Manual.TryClose();
                    Settle(200);
                    Save(win, $"manual-ask-{tag}");
                    Names(win, "manual-ask");
                    shell.Answer("secondary");
                    Settle(100);
                    shell.Manual.Close();
                }
                // The barrel length planner, the open load and two of the finder's powders, each charge
                // typed as a user would (the sheet leaves another powder's box empty), over the sheet's opening range; peak
                // pressure on the second axis with Pmax drawn; then the table
                {
                    var barrel = shell.Barrel;
                    barrel.RunWork = work => Task.FromResult(work());
                    shell.OpenBarrel();
                    foreach (var pick in shell.Explorer.Tradeoff.FinderPicks.Take(2).ToList()) barrel.AddLine(Ogive.Core.TradeLine.Of(pick.Powder), quiet: true);
                    foreach (var line in barrel.Lines.Where(l => !l.Own)) line.ChargeText = barrel.Lines[0].ChargeText;
                    barrel.Axis2Pick = barrel.Axis2Choices.First(c => c.Axis == Ogive.Features.BarrelPlanner.BarrelAxis.Pressure);
                    _ = barrel.RunPlan();
                    Settle(300);
                    var chart = win.GetVisualDescendants().OfType<Ogive.Controls.TradeoffChart>().First(c => c.Name == "Chart" && c.IsEffectivelyVisible);
                    chart.BringIntoView();
                    chart.Probe(0, 3);
                    Settle(200);
                    Save(win, $"barrel-plan-{tag}");
                    Names(win, "barrel-plan");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "BarrelTable").BringIntoView();
                    Settle(200);
                    Save(win, $"barrel-plan-table-{tag}");
                    Names(win, "barrel-plan-table");
                    barrel.Close();
                }
                // Your data (side files in the scratch data folder). History: the open load saved with a little more
                // powder, then put back, so it has versions to list and the diff shows the charge; Compare: the first three
                // open loads run through the engine side by side (model estimates); Bundles: what a bundle of the open load
                // holds; Backups: two dated backups and the keep-count
                {
                    var yd = shell.YourData;
                    double kgOwn = shell.Session!.GetBase(Fields.Charge);
                    shell.Session.SetBase(Fields.Charge, kgOwn * 1.015);
                    shell.SaveCommand.Execute(null);
                    shell.Session.SetBase(Fields.Charge, kgOwn);
                    shell.SaveCommand.Execute(null);
                    shell.OpenYourData(Ogive.Features.YourData.YourDataViewModel.HistoryTab);
                    if (yd.Versions.Count > 1) yd.DiffFrom = yd.Versions[1];
                    Settle(300);
                    Save(win, $"yourdata-history-{tag}");
                    Names(win, "yourdata-history");
                    yd.RunCompare = work => Task.FromResult(work());
                    yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.CompareTab));
                    if (yd.Slots.Count < 3) yd.AddSlotCommand.Execute(null);
                    for (int i = 0; i < yd.Slots.Count && i < yd.CompareSources.Count; i++) yd.Slots[i].Source = yd.CompareSources[i];
                    _ = yd.Compare();
                    Settle(300);
                    Save(win, $"yourdata-compare-{tag}");
                    Names(win, "yourdata-compare");
                    yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.BundlesTab));
                    Settle(200);
                    Save(win, $"yourdata-bundles-{tag}");
                    Names(win, "yourdata-bundles");
                    // The bundle made for sharing and locked, the second password not typed yet (its note shows)
                    yd.ForSharing = true;
                    yd.LockBundle = true;
                    yd.BundlePassword = "shots-password";
                    Settle(200);
                    Save(win, $"yourdata-bundles-privacy-{tag}");
                    Names(win, "yourdata-bundles-privacy");
                    (yd.ForSharing, yd.LockBundle, yd.BundlePassword) = (false, false, "");
                    var store = new Ogive.Core.Store.SideStore();
                    if (Ogive.Core.Store.Backups.List(store).Count == 0)
                    {
                        Ogive.Core.Store.Backups.Make(store, new DateTime(2026, 12, 4, 7, 30, 0));
                        Ogive.Core.Store.Backups.Make(store, new DateTime(2026, 12, 5, 7, 30, 0), "shots-password");   // One locked
                    }
                    yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.BackupsTab));
                    yd.LockBackup = true;   // The password boxes and the lost-password line
                    Settle(200);
                    Save(win, $"yourdata-backups-{tag}");
                    Names(win, "yourdata-backups");
                    yd.LockBackup = false;
                    // Open data, after a real export of the scratch data to a temporary folder (removed again)
                    yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.OpenTab));
                    string openParent = Path.Combine(Path.GetTempPath(), "ogive-shots-open-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        Directory.CreateDirectory(openParent);
                        yd.PickFolder = _ => Task.FromResult<string?>(openParent);
                        yd.FileWork = work => Task.FromResult(work());
                        yd.ExportEverythingCommand.Execute(null);
                    }
                    finally { try { Directory.Delete(openParent, true); } catch (IOException) { } }
                    Settle(200);
                    Save(win, $"yourdata-open-{tag}");
                    Names(win, "yourdata-open");
                    yd.Close();
                }
                // The privacy page, what Ogive keeps (with the scratch data folder's places), what
                // comes in and what goes out
                {
                    shell.Privacy.Store = () => new Ogive.Core.Store.SideStore();
                    shell.OpenPrivacy();
                    Settle(300);
                    Save(win, $"privacy-{tag}");
                    Names(win, "privacy");
                    shell.Privacy.Close();
                }
                // The Profiles sheet over a scratch registry: the main profile, Ann (a rifle and a
                // load to copy) and Bob with a password; then Bob chosen, his password box and lock card
                {
                    var profiles = _profiles ??= ShotsProfiles();
                    shell.Profiles.Service = () => profiles;
                    shell.OpenProfiles();
                    Settle(300);
                    Save(win, $"profiles-{tag}");
                    Names(win, "profiles");
                    shell.Profiles.Select(shell.Profiles.Rows.Last());
                    Settle(200);
                    Save(win, $"profiles-locked-{tag}");
                    Names(win, "profiles-locked");
                    shell.Profiles.Close();
                    ProfilesBinScenes(shell, win, tag);   // Deleted profiles and Bring back
                }
                // Group statistics. Two sheets added to the scratch copy (three groups of five, and a
                // five-step ladder named by charge around the load's own, each step with its point of aim); the figures with
                // their intervals and the size ranges for a typed count (model estimates), three groups together, and the
                // ladder's points of impact; the sheets are taken off again after
                {
                    var load = shell.Session!;
                    double gr = load.GetBase(Fields.Charge) / 64.79891e-6;
                    Grt.Core.ShotGroupSheet Sheet(string title, IEnumerable<(string Name, (double R, double U)[] Hits)> groups, bool poa)
                    {
                        var sheet = ShotGroups.NewSheet(title, "x", 100);
                        var list = new List<Grt.Core.ShotGroup>();
                        foreach (var (name, hits) in groups)
                        {
                            var g = new Grt.Core.ShotGroup(name);
                            foreach (var (r, u) in hits) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
                            if (poa) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, 0, 0)! with { PointOfAim = true }] };
                            list.Add(g);
                        }
                        return sheet with { Groups = list };
                    }
                    (double, double)[] Five(double r0, double u0, double s) =>
                        [(r0, u0), (r0 + 6 * s, u0 + 3 * s), (r0 - 4 * s, u0 + 7 * s), (r0 + 3 * s, u0 - 5 * s), (r0 - 2 * s, u0 - 2 * s)];
                    ShotGroups.Add(load.Doc, Sheet("Groups", [("Group A", Five(2, 1, 1.6)), ("Group B", Five(-3, 4, 2.1)), ("Group C", Five(1, -2, 1.3))], poa: false));
                    double[] ups = [9, 14, 16, 16.5, 22];
                    string inv(double v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                    ShotGroups.Add(load.Doc, Sheet("Ladder",
                        Enumerable.Range(0, 5).Select(i => ($"{inv(gr - 1.0 + 0.5 * i)} gr", Five(3 + 1.5 * i - 0.4 * i * i, 30 + ups[i] * 2, 1.2))), poa: true));
                    var gs = shell.GroupStats;
                    shell.OpenGroupStats();
                    if (gs.Groups.FirstOrDefault(g => g.Sheet == "Groups") is { } first) gs.Selected = first;
                    gs.ShotsText = "7";
                    gs.Commit();
                    Settle(300);
                    Save(win, $"group-stats-{tag}");
                    Names(win, "group-stats");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SizesSection").BringIntoView();
                    Settle(200);
                    Save(win, $"group-stats-sizes-{tag}");
                    gs.ShowTogetherCommand.Execute(null);
                    foreach (var g in gs.Groups.Where(g => g.Sheet == "Groups").ToList()) g.On = true;
                    Settle(200);
                    // back to the top, the groups to tick, as after a click on one of them
                    win.GetVisualDescendants().OfType<CheckBox>().First(c => c.IsEffectivelyVisible && c.DataContext is Ogive.Features.GroupStats.GroupItem).Focus();
                    Settle(100);
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(c => c.Name == "GroupStatsRegion").ScrollToHome();
                    Settle(300);
                    Save(win, $"group-stats-combine-{tag}");
                    Names(win, "group-stats-combine");
                    gs.ShowLadderCommand.Execute(null);
                    if (gs.Sheets.FirstOrDefault(c => c.Sheet == "Ladder") is { } ladder) gs.LadderSheet = ladder;
                    Settle(300);
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "LadderSection").BringIntoView();
                    Settle(200);
                    Save(win, $"group-stats-ladder-{tag}");
                    Names(win, "group-stats-ladder");
                    gs.Close();
                    load.Undo();
                    load.Undo();
                }
                // Flat spots. A made-up measured sheet (six charges 0.4 gr apart around the load's own,
                // eight shots each, the middle three barely moving) added to the scratch copy in one undo step; the read with
                // its stretch, the chart over GMP's velocity curve, then the steps; the sheet is taken off again after
                {
                    var load = shell.Session!;
                    double kg = load.GetBase(Fields.Charge);
                    double[] means = [800, 815, 830, 831, 832, 847], spread = [-4, -2, -1, 0, 0, 1, 2, 4];
                    using (load.Doc.UndoStep())
                    {
                        long id = Measurements.NewSheet(load.Doc, "Ladder velocities");
                        for (int i = 0; i < means.Length; i++)
                        {
                            int c = Measurements.AddCharge(load.Doc, id);
                            Measurements.SetChargeMass(load.Doc, id, c, kg + (i - 2) * 0.4 * 64.79891e-6);
                            Measurements.AddShots(load.Doc, id, c, spread.Select(o => (means[i] + o + 0.5 * (i % 3), (double?)null)).ToList());
                        }
                    }
                    var fs = shell.FlatSpots;
                    shell.OpenFlatSpots();
                    Until(fs.Computing, "the flat-spot model");
                    Settle(300);
                    Save(win, $"flat-spots-{tag}");
                    Names(win, "flat-spots");
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(c => c.Name == "FlatSpotsRegion").ScrollToEnd();
                    Settle(300);
                    Save(win, $"flat-spots-steps-{tag}");
                    fs.Close();
                    load.Undo();
                }
                // "Why it changed" after an edit of charge and seating (each share run alone through the
                // engine, what they make together, the whole move; model estimates), the input cards' curves, the glossary
                // opened at an input's entry, and Ogive's own safety page; the edit is undone after
                {
                    var load = shell.Session!;
                    var watch = Ogive.Core.EditWatch.For(load);
                    int edits = watch.Edits;
                    using (load.UndoStep())
                    {
                        load.SetBase(Fields.Charge, load.GetBase(Fields.Charge) * 0.97);
                        load.SetBase(Fields.SeatingDepth, load.GetBase(Fields.SeatingDepth) * 1.08);
                    }
                    Until(() => watch.Edits > edits, 20_000);
                    shell.Learn.WhyWork = work => Task.FromResult(work());
                    shell.Learn.CurveWork = work => Task.FromResult(work());
                    shell.OpenExplain();
                    Until(shell.Learn.Working, "the why split");
                    Settle(300);
                    Save(win, $"learn-why-{tag}");
                    Names(win, "learn-why");
                    shell.Learn.ChooseTab(shell.Learn.Tabs[1]);
                    Until(shell.Learn.Working, "the input cards");
                    Settle(300);
                    Save(win, $"learn-inputs-{tag}");
                    Names(win, "learn-inputs");
                    shell.Learn.Close();
                    shell.OpenGlossary("seatingdepth");
                    Settle(300);
                    Save(win, $"learn-glossary-{tag}");
                    Names(win, "learn-glossary");
                    shell.Learn.Close();
                    shell.OpenHelp(Ogive.Core.HelpPages.Safety);
                    Settle(300);
                    Save(win, $"learn-safety-{tag}");
                    Names(win, "learn-safety");
                    // The help's search (CBTO reads the same in every language), its hits, then a hit opened
                    shell.SearchHelp();
                    shell.Learn.HelpQuery = "CBTO";
                    Settle(300);
                    Save(win, $"learn-search-{tag}");
                    Names(win, "learn-search");
                    shell.Learn.OpenFirstHit();
                    Settle(300);
                    Save(win, $"learn-search-hit-{tag}");
                    shell.Learn.HelpQuery = "";
                    shell.Learn.Close();
                    load.Undo();
                    Settle(300);
                }
                // The moving-in wizard on a made-up portable GMP in the scratch folder (two guns, a bullet, a BNP1
                // powder, its session, two of the example loads and a damaged one); then the report of a copy. The copy is not
                // used, so the scenes after keep their database and settings
                {
                    string setup = MadeUpGmp(scratch, _loads);
                    shell.MoveInPlaces = () => [new Ogive.Core.MoveInPlace(setup, Ogive.Core.MoveInKind.PortableGmp)];
                    shell.OpenMoveIn();
                    Until(shell.MoveIn.Look, "the setups");
                    Settle(300);
                    Save(win, $"movein-{tag}");
                    Names(win, "movein");
                    shell.MoveIn.Use = (s, inPlace, what, copy) =>
                    {
                        var done = new List<string>();
                        if (copy?.UserFolder is { } f) done.Add(Ogive.Core.Loc.F("MoveIn.Done.Copied", copy.Entries, copy.Powders, f));
                        if (copy is { Loads: > 0 }) done.Add(Ogive.Core.Loc.F("MoveIn.Done.LoadsCopied", copy.Loads, _loads));
                        return done;
                    };
                    Until(shell.MoveIn.GoAsync(), "the copy");
                    Settle(300);
                    Save(win, $"movein-report-{tag}");
                    Names(win, "movein-report");
                    shell.MoveIn.Close();
                    shell.MoveInPlaces = null;
                    Settle(200);
                }
                // hands-free range (side files in a scratch folder of their own): the bench with a five-shot string
                // logged a minute apart (made-up speeds, a typed barrel temperature on two), its cool-down running; the voice
                // tab with a test voice (no Windows voice here, so a fake that speaks nothing); the keys tab with the test press
                // on; then the bench with the calm notice a damaged file gives
                {
                    var hands = shell.RangeHands;
                    var handsStore = new Ogive.Core.Store.SideStore(Path.Combine(_data, "hands-" + tag));
                    var clock = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
                    hands.Store = () => handsStore;
                    hands.MakeVoice = () => new Ogive.Core.FakeVoice();
                    hands.Now = () => clock;
                    shell.OpenRangeHands();
                    hands.Speaking = true;
                    hands.CoolShotText = "1:30";
                    hands.CommitCool();
                    double[] speeds = [2861.4, 2868.0, 2855.9, 2872.6, 2864.3];
                    for (int i = 0; i < speeds.Length; i++)
                    {
                        hands.VelocityText = Ogive.Core.Format.In(speeds[i] * 0.3048, shell.Units.Result(Grt.Core.Quantity.Velocity), 1);
                        hands.BarrelText = i == 0 ? Ogive.Core.Format.In(12, Ogive.Core.Store.RangeDays.TemperatureUnit(shell.Units), 0) : i == 4 ? Ogive.Core.Format.In(31, Ogive.Core.Store.RangeDays.TemperatureUnit(shell.Units), 0) : "";
                        hands.LogShot();
                        clock = clock.AddSeconds(i == 3 ? 95 : 62);
                    }
                    clock = clock.AddSeconds(-40);
                    hands.Tick();
                    Settle(300);
                    Save(win, $"hands-bench-{tag}");
                    Names(win, "hands-bench");
                    hands.ChooseTab(hands.Tabs[0]);
                    Settle(200);
                    Save(win, $"hands-voice-{tag}");
                    Names(win, "hands-voice");
                    hands.ChooseTab(hands.Tabs[1]);
                    hands.ToggleTest();
                    hands.Press("Add", Ogive.Core.HandsMods.None);
                    Settle(200);
                    Save(win, $"hands-keys-{tag}");
                    Names(win, "hands-keys");
                    hands.ToggleTest();
                    hands.ChooseTab(hands.Tabs[2]);
                    hands.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.RangeWaitsFile>.NoticeFor(Ogive.Core.Store.RangeWaitsStore.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "range-waits.json.damaged-20261206-101500")!;
                    Settle(200);
                    Save(win, $"hands-damaged-{tag}");
                    hands.FileNote = "";
                    hands.Close();
                }
                // Equipment (side file in the scratch data folder). A scale with five checks of a 50 g
                // weight, the last off its tolerance (the "check your scale" reminder); a thrower test of ten throws around the
                // open load's charge with its velocity cost (the model, a model estimate); two chronographs on the same
                // ten shots, one missed; the open load's die settings; upkeep by round count, one task due; then the calm notice
                // a damaged file gives
                {
                    var eq = shell.Equipment;
                    var book = Ogive.Core.Store.Equipment.Open(new Ogive.Core.Store.SideStore());
                    double kgCharge = shell.Session!.GetBase(Fields.Charge);
                    string caliber = Ogive.Core.Store.LoadLinks.IdentityOf(shell.Session!).Caliber;
                    if (book.Data.Scales.All(x => x.Id != "shots-s1"))
                        book.Change(f =>
                        {
                            double[] read = [50.000, 50.002, 49.998, 50.004, 50.014];
                            string[] dates = ["2026-07-02", "2026-08-01", "2026-09-03", "2026-10-02", "2026-11-30"];
                            f.Scales.Add(new Ogive.Core.Store.ScaleRecord { Id = "shots-s1", Name = "Bench scale", CheckKg = 0.050, EveryDays = 30, ToleranceKg = 0.00001,
                                Checks = read.Select((g, i) => new Ogive.Core.Store.ScaleCheck { Id = "shots-c" + i, Date = dates[i], ReadKg = g / 1000 }).ToList() });
                            f.Scales.Add(new Ogive.Core.Store.ScaleRecord { Id = "shots-s2", Name = "Range scale", CheckKg = 0.020, EveryDays = 90 });
                            double[] steps = [0.4, -0.6, 0.1, 0.9, -0.3, 0.0, -0.8, 0.5, 0.2, -0.4];
                            f.Throws.Add(new Ogive.Core.Store.ThrowTest { Id = "shots-t1", Date = "2026-11-29", Thrower = "Drum measure", Setting = "Drum 12.5",
                                Powder = Ogive.Core.Store.LoadLinks.IdentityOf(shell.Session!).Powder, ThrowsKg = steps.Select(d => kgCharge + d * 0.1 * Grt.Core.UnitCatalog.Grain.Factor).ToList() });
                            double[] a = [805.2, 811.0, 808.4, 803.9, 809.7, 812.3, 806.1, 807.5, 810.2, 804.8];
                            double[] dab = [2.1, 2.6, 1.8, 2.4, 2.9, 2.2, 1.7, 2.5, 2.3, 2.0];
                            f.Chronos.Add(new Ogive.Core.Store.ChronoPair { Id = "shots-ch1", Date = "2026-11-28", NameA = "Radar", NameB = "Optical",
                                Shots = a.Select((v, i) => new Ogive.Core.Store.ChronoShot { A = v, B = i == 6 ? null : v + dab[i] }).ToList(), Note = "Optical screens 1 m ahead of the muzzle." });
                            f.Dies.Add(new Ogive.Core.Store.DieSet { Id = "shots-d1", Cartridge = caliber, Press = "Single stage", ShellHolder = "#2", SizerDie = "Full-length bushing die",
                                SizerRing = "Mark at 2 o'clock, 0.002 in shoulder bump", SeaterDie = "Micrometer seater", SeaterRing = "Mark at 12 o'clock", SeaterSetting = "0.312 in on the micrometer" });
                            f.Upkeep.Add(new Ogive.Core.Store.UpkeepTask { Id = "shots-u1", What = "Barrel", Task = "Clean the bore", Every = 150, Rounds = 1240, DoneAt = 1080, DoneDate = "2026-10-20" });
                            f.Upkeep.Add(new Ogive.Core.Store.UpkeepTask { Id = "shots-u2", What = "Press", Task = "Grease the linkage", Every = 2000, Rounds = 1240, DoneAt = 0 });
                            f.Upkeep.Add(new Ogive.Core.Store.UpkeepTask { Id = "shots-u3", What = "Thrower", Task = "Clean the drum", Every = 500, Rounds = 1240, DoneAt = 900, DoneDate = "2026-09-14" });
                        }, out _);
                    eq.Today = () => new DateOnly(2026, 12, 6);
                    eq.RunWork = work => Task.FromResult(work());
                    foreach (var (tab, id, name) in new[] { (Ogive.Features.Equipment.EquipmentViewModel.ScaleTab, "shots-s1", "scale"),
                                 (Ogive.Features.Equipment.EquipmentViewModel.ThrowerTab, "shots-t1", "thrower"), (Ogive.Features.Equipment.EquipmentViewModel.ChronoTab, "shots-ch1", "chrono"),
                                 (Ogive.Features.Equipment.EquipmentViewModel.DiesTab, "shots-d1", "dies"), (Ogive.Features.Equipment.EquipmentViewModel.UpkeepTab, "shots-u1", "upkeep") })
                    {
                        shell.OpenEquipment(tab);
                        eq.SelectId(id);
                        if (tab == Ogive.Features.Equipment.EquipmentViewModel.ThrowerTab && eq.CanRun)
                        {
                            eq.RunCommand.Execute(null);
                            Until(() => eq.HasCost, 60_000);
                        }
                        Settle(200);
                        if (tab == Ogive.Features.Equipment.EquipmentViewModel.ThrowerTab)   // down to the cost
                            win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "EquipDetail").Offset = new Vector(0, 5000);
                        Settle(300);
                        Save(win, $"equipment-{name}-{tag}");
                        Names(win, $"equipment-{name}");
                        eq.Close();
                    }
                    shell.OpenEquipment(Ogive.Features.Equipment.EquipmentViewModel.ScaleTab);
                    eq.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.EquipmentFile>.NoticeFor(Ogive.Core.Store.Equipment.Name,
                        Ogive.Core.Store.SideProblem.Salvaged, "equipment.json.damaged-20261206-091500")!;
                    Settle(200);
                    Save(win, $"equipment-damaged-{tag}");
                    eq.FileNote = "";
                    eq.Close();
                }
                // The lessons on their made-up sample (never the open load): the charge lesson at its last
                // step, the sample's curve dotted behind, and the burnout lesson in its shortest barrel
                {
                    shell.Lessons.Work = work => Task.FromResult(work());
                    shell.OpenLessons("charge");
                    shell.Lessons.ChooseStep(shell.Lessons.Steps[^1]);
                    Settle(300);
                    Save(win, $"lessons-charge-{tag}");
                    Names(win, "lessons-charge");
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "LessonScroll").ScrollToEnd();
                    Settle(200);
                    Save(win, $"lessons-estimates-{tag}");
                    shell.Lessons.ChooseLesson(shell.Lessons.Lines.First(l => l.Id == "burnout"));
                    shell.Lessons.ChooseStep(shell.Lessons.Steps[0]);
                    Settle(300);
                    Save(win, $"lessons-burnout-{tag}");
                    Names(win, "lessons-burnout");
                    shell.Lessons.Close();
                    Settle(100);
                }
                // The Accessibility page, its colours previewed as a deuteranope sees them; then the open
                // load's charts as tables (the switch flipped back after, unless --access keeps it on throughout)
                {
                    shell.OpenAccess();
                    shell.Access.ChoosePreviewCommand.Execute(shell.Access.Visions.First(v => v.Vision == Ogive.Core.Vision.Deuteranopia));
                    Settle(200);
                    Save(win, $"access-{tag}");
                    Names(win, "access");
                    win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "AccessScroll").ScrollToEnd();
                    Settle(200);
                    Save(win, $"access-colours-{tag}");
                    shell.Access.Close();
                    bool was = shell.Access.ChartTables;
                    shell.Access.ChartTables = true;
                    Settle(300);
                    Save(win, $"charts-table-{tag}");
                    Names(win, "charts-table");
                    shell.Access.ChartTables = was;
                    Settle(100);
                }
                // a made-up chronograph series (scratch copy only), then the card's tick boxes and the card with both extras
                var series = Grt.Core.MeasurementEdit.NewTab();
                double kg0 = shell.Session!.GetBase(Fields.Charge);
                for (int c = 0; c < 8; c++)
                {
                    series = Grt.Core.MeasurementEdit.AddCharge(series, kg0 * (0.90 + 0.015 * c));
                    for (int k = 0; k < 5; k++)
                    {
                        series = Grt.Core.MeasurementEdit.AddShot(series, c);
                        series = Grt.Core.MeasurementEdit.SetShotVelocity(series, c, k, 780 + 9 * c + (k * 7 % 5) - 2);
                    }
                }
                series.SetAttributeValue("showinreport", "true");   // ticked "Show in report", so the card offers it
                shell.Session.Doc.AddAppendixTab(series);
                // The Spreads sheet's "Predicted and measured" section on those eight strings, compared
                {
                    shell.Spreads.Measured.RunWork = work => Task.FromResult(work());
                    shell.OpenSpreads();
                    shell.Spreads.SamplesText = "500";
                    shell.Spreads.Commit();
                    _ = shell.Spreads.Measured.Compare();
                    Settle(300);
                    var region = win.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "ResultRegion");
                    var section = win.GetVisualDescendants().OfType<StackPanel>().First(v => v.Name == "MeasuredSection");
                    region.Offset = new Vector(0, Math.Max(0, (section.TranslatePoint(default, (Visual)region.Content!)?.Y ?? 0) - 12));
                    Settle(200);
                    Save(win, $"spreads-measured-{tag}");
                    Names(win, "spreads-measured");
                    region.Offset = default;
                    shell.Spreads.SamplesText = "1000";
                    shell.Spreads.Commit();
                    shell.Spreads.Close();
                }
                // Lots (side file in the scratch data folder): two lots of the open load's powder and one primer lot,
                // the made-up strings above tagged half to each powder lot, the first lot's offset against the model (GMP's
                // Chrono vs Sim) and the new-lot check against the other lot; then the lot history chart (model estimates)
                {
                    var lotsBook = Ogive.Core.Store.LotsData.Open(new Ogive.Core.Store.SideStore());
                    var who = Ogive.Core.Store.LoadLinks.IdentityOf(shell.Session!);
                    string powder = who.Powder.Length > 0 ? who.Powder : "Powder";
                    if (lotsBook.Data.Lots.All(l => l.Id != "shots-l1"))
                        lotsBook.Change(f =>
                        {
                            Ogive.Core.Store.LotCheck C(string id, string date, double ms, double dev) =>
                                new() { Id = id, Date = date, Load = "shots", Strings = 4, Shots = 20, OffsetMs = ms, DevPercent = dev };
                            f.Lots.Add(new Ogive.Core.Store.Lot { Id = "shots-l1", Kind = Ogive.Core.Store.Lot.Powder, Product = powder, Number = "24-0815",
                                Bought = "2026-03-02", Opened = "2026-03-14", Amount = 3.6287, Stock = "shots-p",
                                Checks = [C("shots-c1", "2026-03-21", 6.2, -0.71), C("shots-c2", "2026-05-09", 4.8, -0.55), C("shots-c3", "2026-08-30", 7.5, -0.86)] });
                            f.Lots.Add(new Ogive.Core.Store.Lot { Id = "shots-l2", Kind = Ogive.Core.Store.Lot.Powder, Product = powder, Number = "25-1142",
                                Bought = "2026-10-11", Amount = 3.6287,
                                Checks = [C("shots-c4", "2026-10-25", -3.1, 0.36)] });
                            f.Lots.Add(new Ogive.Core.Store.Lot { Id = "shots-l3", Kind = Ogive.Core.Store.Lot.Primer, Product = "Large rifle primers", Number = "L-3307",
                                Bought = "2026-02-20", Amount = 1000, Stock = "shots-r" });
                        });
                    shell.OpenLots();
                    for (int i = 0; i < shell.Lots.Strings.Count; i++)
                    {
                        shell.Lots.Tag(i, Ogive.Core.Store.Lot.Powder, i < shell.Lots.Strings.Count / 2 ? "shots-l1" : "shots-l2");
                        shell.Lots.Tag(i, Ogive.Core.Store.Lot.Primer, "shots-l3");
                    }
                    if (shell.Lots.Lots.FirstOrDefault(r => r.Id == "shots-l1") is { } first) shell.Lots.SelectCommand.Execute(first);
                    shell.Lots.AgainstPick = shell.Lots.AgainstChoices.FirstOrDefault(c => c.Id == "shots-l2") ?? shell.Lots.AgainstPick;
                    shell.Lots.RunCheck();
                    Settle(300);
                    Save(win, $"lots-{tag}");
                    Names(win, "lots");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "CheckSection").BringIntoView();
                    Settle(200);
                    Save(win, $"lots-check-{tag}");
                    Names(win, "lots-check");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "HistorySection").BringIntoView();
                    Settle(200);
                    Save(win, $"lots-history-{tag}");
                    Names(win, "lots-history");
                    shell.Lots.Close();
                }
                // The typo check: the open load's case length with its decimal point one place off and its pressure
                // limit above the cartridge's maximum; the limit is marked "checked, it's right" (side file in the scratch data
                // folder); the sheet, then the canvas with its chip. The edits and the mark are taken out after.
                {
                    var len = shell.Session!.GetBase(Fields.CaseLength);
                    var pmax = shell.Session.GetBase(Fields.MaxPressure);
                    shell.Session.SetBase(Fields.CaseLength, len / 10);
                    shell.Session.SetBase(Fields.MaxPressure, pmax * 1.15);
                    Settle(600);
                    shell.OpenTypo();
                    var limit = shell.Typo.Open.FirstOrDefault(i => i.Flag.Field == Fields.MaxPressure);
                    if (limit != null) shell.Typo.Mark(limit, true);
                    Settle(300);
                    Save(win, $"typo-{tag}");
                    Names(win, "typo");
                    shell.Typo.Close();
                    Settle(200);
                    Save(win, $"typo-chip-{tag}");
                    if (shell.Typo.Checked.FirstOrDefault() is { } done) shell.Typo.Mark(done, false);
                    for (int u = 0; u < 4 && shell.Session.CanUndo && (shell.Session.GetBase(Fields.CaseLength) != len || shell.Session.GetBase(Fields.MaxPressure) != pmax); u++)
                        shell.Undo();
                    Settle(300);
                }
                // The trust badge of the open load's result, with a made-up measured sheet of three charges
                // around the load's own, the model's speeds 1 % up; the sheet, then the canvas with its chip. The sheet
                // is taken out after.
                {
                    shell.Trust.Work = work => Task.FromResult(work());
                    var doc = shell.Session!.Doc;
                    double kg = shell.Session.GetBase(Fields.Charge);
                    long sheet = Ogive.Core.Measurements.NewSheet(doc, "Trust");
                    foreach (double f in new[] { 0.99, 1.0, 1.01 })
                    {
                        double v = Ogive.Core.Simulation.RunAt(doc.Snapshot(), shell.Session.Settings, kg * f).Result.MuzzleVelocity * 1.01;
                        int c = Ogive.Core.Measurements.AddCharge(doc, sheet);
                        Ogive.Core.Measurements.SetChargeMass(doc, sheet, c, kg * f);
                        Ogive.Core.Measurements.AddShots(doc, sheet, c, new[] { -2.0, 0, 2 }.Select(o => (v + o, (double?)null)).ToList());
                    }
                    Settle(600);
                    shell.OpenTrust();
                    Settle(300);
                    Save(win, $"trust-{tag}");
                    Names(win, "trust");
                    shell.Trust.Close();
                    Settle(200);
                    Save(win, $"trust-chip-{tag}");
                    Ogive.Core.Measurements.RemoveSheet(doc, sheet);
                    Settle(300);
                }
                // Rifles (side file in the scratch data folder): a rifle with its old and its new barrel, the new one's
                // log, the open load shot in it, made-up chrono strings of the load's own charge dated by range days, the
                // velocity and lands charts on the round count, and Miller's stability factor (a model estimate); then the
                // same sheet with the calm notice a damaged file gives. The strings, days and picks are taken out after.
                {
                    var doc = shell.Session!.Doc;
                    var link = Ogive.Core.Store.LoadLinks.For(shell.Session)!;
                    double own = shell.Session.GetBase(Fields.Charge);
                    var dates = new[] { ("shots-r3", "2026-06-14", 22.0, 86100.0), ("shots-r4", "2026-07-10", 29.0, 85600.0), ("shots-r5", "2026-08-22", 27.0, 85900.0), ("shots-r6", "2026-10-05", 14.0, 86400.0) };
                    var days = Ogive.Core.Store.RangeDays.Open(new Ogive.Core.Store.SideStore());
                    days.Change(f =>
                    {
                        foreach (var (id, date, t, pa) in dates)
                            f.Days.Add(new Ogive.Core.Store.RangeDay { Id = id, Date = date, Place = "Club range, 300 m", AirTempC = t, PressurePa = pa, HumidityPct = 30, Load = link });
                    });
                    long sheet = Measurements.NewSheet(doc, "Barrel log strings");
                    var made = new List<(int Charge, double Kg, string Day)>();
                    double[] drift = [0, 2.1, 3.4, 2.6, 0.8];
                    string[] on = ["shots-r3", "shots-r4", "shots-r5", "shots-r6", "shots-r1"];
                    for (int k = 0; k < 5; k++)
                        foreach (var (kg, v0) in new[] { (own, 846.0), (own * 0.98, 829.0) })
                        {
                            if (kg != own && k % 2 == 1) continue;
                            int c = Measurements.AddCharge(doc, sheet);
                            Measurements.SetChargeMass(doc, sheet, c, kg);
                            Measurements.AddShots(doc, sheet, c, Enumerable.Range(0, 5).Select(i => (v0 + drift[k] + (i * 7 % 5) - 2.0, (double?)null)).ToList());
                            made.Add((c, kg, on[k]));
                        }
                    var picks = Ogive.Core.Store.StringDays.Open(new Ogive.Core.Store.SideStore());
                    var strings = MeasuredSpread.Strings(doc).Where(x => x.Sheet == "Barrel log strings").ToList();
                    picks.Change(f =>
                    {
                        foreach (var x in strings)
                            Ogive.Core.Store.StringDays.Pick(f, link, x.Sheet, x.TitleIndex, x.Charge, x.MassKg, made.First(m => m.Charge == x.Charge).Day);
                    });
                    var rifles = Ogive.Core.Store.Rifles.Open(new Ogive.Core.Store.SideStore());
                    rifles.Change(f =>
                    {
                        static Ogive.Core.Store.BarrelEvent E(string kind, string date, int? rounds = null, double? lands = null, string note = "") =>
                            new() { Id = Ogive.Core.Store.Rifles.NewId(), Kind = kind, Date = date, Rounds = rounds, LengthM = lands, Note = note };
                        const string F = Ogive.Core.Store.BarrelEvent.Fired, C = Ogive.Core.Store.BarrelEvent.Cleaned, L = Ogive.Core.Store.BarrelEvent.Lands;
                        var old = new Ogive.Core.Store.Barrel { Id = "shots-b1", Name = "Factory barrel", Fitted = "2023-04-01", LengthM = 0.610, TwistM = 8 * 0.0254,
                            Events = [E(F, "2025-09-30", 2150, note: "Rounds before the log")] };
                        var now = new Ogive.Core.Store.Barrel { Id = "shots-b2", Name = "Bartlein 5R", Fitted = "2026-06-01", LengthM = 0.660, TwistM = 8 * 0.0254, ThroatM = 0.0035,
                            Notes = "Chambered with a 0.170 in freebore reamer.",
                            Events =
                            [
                                E(L, "2026-06-01", lands: 0.07112, note: "New"), E(F, "2026-06-14", 60, note: "Break-in"), E(C, "2026-06-14"),
                                E(F, "2026-07-10", 40), E(F, "2026-08-22", 80), E(C, "2026-08-22"), E(L, "2026-08-23", lands: 0.07127),
                                E(F, "2026-10-05", 120, note: "Club match"), E(F, "2026-11-28", 60), E(L, "2026-11-29", lands: 0.07145),
                            ] };
                        f.Rifles.Add(new Ogive.Core.Store.Rifle { Id = "shots-rifle1", Name = "Match rifle", Notes = "Custom action, 26 in barrel.", Barrels = [old, now] });
                        f.Rifles.Add(new Ogive.Core.Store.Rifle { Id = "shots-rifle2", Name = "Hunting rifle",
                            Barrels = [new() { Id = "shots-b3", Name = "", Fitted = "2019-10-12", LengthM = 0.560, TwistM = 10 * 0.0254, Events = [E(F, "2026-11-02", 40)] }] });
                    });
                    // written beside the shell's own book, which Batch and Manual check opened above for their barrel lists:
                    // tell it, as an import does, so it reads the file again
                    Ogive.Core.Store.SideStore.Replaced(rifles.File);
                    shell.OpenRifles();
                    shell.Rifles.UseForOpenLoad();
                    shell.Rifles.AirFromRangeDay();
                    Settle(300);
                    Save(win, $"rifles-{tag}");
                    Names(win, "rifles");
                    var view = win.GetVisualDescendants().OfType<Ogive.Features.Rifles.RiflesView>().First();
                    var rr = view.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Region");
                    var charts = view.GetVisualDescendants().OfType<Grid>().First(v => v.Name == "Charts");
                    rr.Offset = new Vector(0, Math.Max(0, (charts.TranslatePoint(default, (Visual)rr.Content!)?.Y ?? 0) - 12));
                    Settle(200);
                    Save(win, $"rifles-charts-{tag}");
                    rr.Offset = new Vector(0, 100000);
                    Settle(200);
                    Save(win, $"rifles-stability-{tag}");
                    rr.Offset = default;
                    shell.Rifles.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.RifleFile>.NoticeFor(Ogive.Core.Store.Rifles.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "rifles.json.damaged-20261205-101500")!;
                    Settle(200);
                    Save(win, $"rifles-damaged-{tag}");
                    shell.Rifles.FileNote = "";
                    shell.Rifles.Close();
                    // Patterns in your data, read from the same made-up strings, range days, rifle and lots: measured
                    // against the model per powder, rifle and lot, the temperature shift and the wear drift, each with how many
                    // strings and shots back it (thin ones say too few to tell) and the loads behind it. Nothing is written.
                    shell.OpenInsights();
                    Until(() => !shell.Insights.Running, 120_000);
                    Settle(300);
                    Save(win, $"insights-{tag}");
                    Names(win, "insights");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "TemperatureSection").BringIntoView();
                    Settle(200);
                    Save(win, $"insights-temperature-{tag}");
                    Names(win, "insights-temperature");
                    win.GetVisualDescendants().OfType<Control>().First(c => c.Name == "WearSection").BringIntoView();
                    Settle(200);
                    Save(win, $"insights-wear-{tag}");
                    Names(win, "insights-wear");
                    shell.Insights.Close();
                    // The season summary over the same made-up records (this year to 6 December 2026): the barrels'
                    // rounds, the strings with the lowest SD and ES with their shots, the model against measured by month, then
                    // the end of the sheet. Nothing is written.
                    shell.Season.Today = () => new DateTime(2026, 12, 6);
                    shell.OpenSeason();
                    Until(() => !shell.Season.Running, 120_000);
                    Settle(300);
                    Save(win, $"season-{tag}");
                    Names(win, "season");
                    if (win.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(c => c.Name == "SeasonRegion") is { } sr)
                    {
                        sr.Offset = new Vector(0, 100000);
                        Settle(200);
                        Save(win, $"season-end-{tag}");
                        Names(win, "season-end");
                    }
                    shell.Season.Close();
                    // Conditions, for the same made-up strings: one string's typed date, time and ammunition
                    // temperature over a made-up meter log (air, pressure, humidity and wind from the log, density altitude
                    // from GMP), then a meter's CSV file in the column mapping, then the calm notice a damaged file gives.
                    // Nothing is fetched; the conditions and the log are taken out after.
                    {
                        var wx = strings[0];
                        var conds = Ogive.Core.Store.StringConditions.Open(new Ogive.Core.Store.SideStore());
                        conds.Change(f => Ogive.Core.Store.StringConditions.Set(f, link, wx.Sheet, wx.TitleIndex, wx.Charge, wx.MassKg, c =>
                            (c.Date, c.From, c.To, c.AmmoTempC) = ("2026-06-14", "10:00", "10:20", 24.5)));
                        var logs = Ogive.Core.Store.WeatherLogs.Open(new Ogive.Core.Store.SideStore());
                        logs.Change(f => Ogive.Core.Store.WeatherLogs.Add(f, "Range meter, June", Enumerable.Range(0, 12).Select(i => new Ogive.Core.Store.WeatherReading
                        {
                            At = Ogive.Core.Store.WeatherLogs.Stored(new DateTime(2026, 6, 14, 9, 30, 0).AddMinutes(i * 5)),
                            AirTempC = 21.5 + i * 0.2, PressurePa = 86150 - i * 5, HumidityPct = 31 - i * 0.3, WindSpeedMs = 2.2 + i % 3 * 0.4,
                        }).ToList(), new DateTime(2026, 6, 14)));
                        shell.OpenWeather();
                        if (shell.Weather.Strings.FirstOrDefault(r => r.Title.Contains("Barrel log", StringComparison.Ordinal)) is { } row) shell.Weather.ChooseString(row);
                        Settle(300);
                        Save(win, $"weather-{tag}");
                        string csv = Path.Combine(Path.GetTempPath(), $"ogive-shots-{Environment.ProcessId}", "Range meter.csv");
                        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
                        File.WriteAllText(csv, "FORMATTED DATE_TIME,Temperature,Relative Humidity,Station Pressure,Wind Speed,Compass\n"
                            + "yyyy-MM-dd hh:mm:ss a,°F,%,inHg,mph,Deg\n"
                            + string.Concat(Enumerable.Range(0, 24).Select(i => $"2026-07-10 {9 + i / 12}:{i % 12 * 5:00}:00 AM,{84 + i * 0.1:0.0},{28 - i * 0.2:0.0},25.28,{4 + i % 4}.2,{250 + i * 3}\n")));
                        shell.Weather.PickOpen = _ => Task.FromResult<string?>(csv);
                        var import = shell.Weather.ImportCsv();
                        Until(() => import.IsCompleted, 10_000);
                        Settle(300);
                        Save(win, $"weather-import-{tag}");
                        shell.Weather.CancelImport();
                        shell.Weather.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.WeatherLogFile>.NoticeFor(Ogive.Core.Store.WeatherLogs.Name,
                            Ogive.Core.Store.SideProblem.Salvaged, "weather-logs.json.damaged-20261206-101500")!;
                        Settle(200);
                        Save(win, $"weather-damaged-{tag}");
                        shell.Weather.FileNote = "";
                        shell.Weather.Close();
                        logs.Undo();
                        conds.Undo();
                    }
                    Measurements.RemoveSheet(doc, sheet);
                    picks.Undo();
                    days.Undo();
                }
                // Bullets (side file in the scratch data folder): a lot of thirty made-up bullets with their weights,
                // base to ogive, bearing surfaces and lengths, the sort's histogram and groups, the open load's COAL and CBTO with a
                // comparator offset, the magazine check, the jump to the lands from the rifles scene's barrel log, the bullet drawn
                // to scale and the jump planner's seating ladder (model estimates, no step picked); then the calm notice a damaged
                // file gives. The lot is taken out after.
                {
                    var seating = Ogive.Core.Seating.Read(shell.Session!.Doc.Snapshot());
                    double grains = shell.Session.GetBase(Fields.BulletWeight) / 0.00006479891;
                    // a lands check a little past the load's length, in the barrel the load is shot in: put into the Rifles
                    // sheet's book in memory only (it is what the Bullets sheet reads) and taken out after
                    var landsBarrel = shell.Rifles.Current().Rifles.SelectMany(r => r.Barrels).First(b => b.Id == "shots-b2");
                    var landsCheck = new Ogive.Core.Store.BarrelEvent { Id = "shots-lands-31", Kind = Ogive.Core.Store.BarrelEvent.Lands, Date = "2026-12-01", LengthM = seating.OalM + 0.0010 };
                    landsBarrel.Events.Add(landsCheck);
                    var bullets = Ogive.Core.Store.BulletLots.Open(new Ogive.Core.Store.SideStore());
                    bullets.Change(f =>
                    {
                        var lot = new Ogive.Core.Store.BulletLot { Id = "shots-bullets1", Name = "Box of 100, lot 2361", Bullet = $"{grains:0} gr match",
                            Date = "2026-11-30", Notes = "Weighed on the lab scale, measured with the comparator insert." };
                        for (int n = 1; n <= 30; n++)
                        {
                            double u = ((n * 37) % 29) / 28.0 - 0.5, v = ((n * 53) % 31) / 30.0 - 0.5;
                            lot.Pieces.Add(new Ogive.Core.Store.BulletPiece { No = n, WeightKg = (grains + 0.5 * u + 0.15 * v) * 0.00006479891,
                                BtoM = seating.BulletLenM * 0.57 + 0.00005 * v, BearingM = seating.BulletLenM * 0.21 + 0.00003 * u, LengthM = seating.BulletLenM + 0.00006 * (u + v) });
                        }
                        f.Lots.Add(lot);
                        f.Tools = new Ogive.Core.Store.SeatingTools { ComparatorOffsetM = -0.02223, MagazineM = seating.OalM + 0.0004, LandsAs = Ogive.Core.Store.SeatingTools.Overall };
                    });
                    shell.OpenBullets();
                    shell.Bullets.RunPlanNow();
                    Settle(300);
                    Save(win, $"bullets-{tag}");
                    Names(win, "bullets");
                    var view = win.GetVisualDescendants().OfType<Ogive.Features.Bullets.BulletsView>().First();
                    var br = view.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Region");
                    foreach (var part in new[] { "Sort", "Drawing", "Planner" })
                    {
                        var at = view.GetVisualDescendants().OfType<Control>().First(v => v.Name == part);
                        br.Offset = new Vector(0, Math.Max(0, (at.TranslatePoint(default, (Visual)br.Content!)?.Y ?? 0) - 12));
                        Settle(200);
                        Save(win, $"bullets-{part.ToLowerInvariant()}-{tag}");
                    }
                    br.Offset = default;
                    shell.Bullets.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.BulletFile>.NoticeFor(Ogive.Core.Store.BulletLots.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "bullets.json.damaged-20261206-101500")!;
                    Settle(200);
                    Save(win, $"bullets-damaged-{tag}");
                    shell.Bullets.FileNote = "";
                    shell.Bullets.Close();
                    bullets.Change(f => { f.Lots.Clear(); f.Tools = new(); });
                    landsBarrel.Events.Remove(landsCheck);
                }
                // Cast bullets (side files in the scratch data folder): two castings of a made-up alloy (one water-dropped,
                // gas checked and lubed, one air-cooled and powder coated), a barrel slug the first is sized against, twelve
                // weighed bullets in a bullet lot (through the Bullets sheet's book), the hardness rule of thumb beside the
                // open load's model peak, and two leading notes for the open load; then the calm notice a damaged file gives.
                // Everything is taken out after.
                {
                    double grains = shell.Session!.GetBase(Fields.BulletWeight) / 0.00006479891;
                    double dia = shell.Session.GetBase(Fields.BulletDiameter);
                    var castStore = new Ogive.Core.Store.SideStore();
                    var cast = Ogive.Core.Store.CastLog.Open(castStore);
                    var castBullets = shell.Bullets.Book;
                    castBullets.Change(f =>
                    {
                        var lot = new Ogive.Core.Store.BulletLot { Id = "shots-cast-lot", Name = "WW + 2 % tin, cast 2026-11-28", Bullet = "WW + 2 % tin", Date = "2026-11-28" };
                        for (int n = 1; n <= 12; n++)
                            lot.Pieces.Add(new Ogive.Core.Store.BulletPiece { No = n, WeightKg = (grains + 0.6 * ((((n * 37) % 11) / 10.0) - 0.5)) * 0.00006479891 });
                        f.Lots.Add(lot);
                    });
                    var link = Ogive.Core.Store.LoadLinks.For(shell.Session);
                    cast.Change(f =>
                    {
                        f.Slugs.Add(new Ogive.Core.Store.CastSlug { Id = "shots-slug", Name = "Hunting rifle, slugged", ThroatM = dia + 0.000040, GrooveM = dia - 0.000005, Date = "2026-11-20" });
                        f.Casts.Add(new Ogive.Core.Store.CastEntry { Id = "shots-cast2", Mix = "Range scrap, 50/50 with pure", Bhn = 11, Cooling = Ogive.Core.Store.CastEntry.Air,
                            Date = "2026-10-12", Coat = Ogive.Core.Store.CastEntry.PowderCoat, CoatName = "Red", SizedM = dia + 0.000050 });
                        f.Casts.Add(new Ogive.Core.Store.CastEntry { Id = "shots-cast1", Mix = "WW + 2 % tin", Bhn = 18, Cooling = Ogive.Core.Store.CastEntry.Water,
                            Date = "2026-11-28", SizedM = dia + 0.000020, Slug = "shots-slug", GasCheck = true, Coat = Ogive.Core.Store.CastEntry.Lube,
                            CoatName = "45-45-10", BulletLot = "shots-cast-lot", Notes = "Mould 2 cavities, dropped into a bucket." });
                        if (link != null)
                        {
                            Ogive.Core.Store.CastLog.AddNote(f, link, new Ogive.Core.Store.LeadingNote { Id = "shots-lead1", Date = "2026-12-01", Level = Ogive.Core.Store.LeadingNote.Light,
                                Cast = "shots-cast1", Mix = "WW + 2 % tin", Text = "A little in the first inch past the throat" });
                            Ogive.Core.Store.CastLog.AddNote(f, link, new Ogive.Core.Store.LeadingNote { Id = "shots-lead2", Date = "2026-10-20", Level = Ogive.Core.Store.LeadingNote.Heavy,
                                Cast = "shots-cast2", Mix = "Range scrap, 50/50 with pure", Text = "Streaks the length of the bore" });
                        }
                    });
                    shell.Cast.Store = () => castStore;
                    shell.OpenCast();
                    Settle(300);
                    Save(win, $"cast-{tag}");
                    Names(win, "cast");
                    var view = win.GetVisualDescendants().OfType<Ogive.Features.Cast.CastView>().First();
                    var cr = view.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Region");
                    foreach (var part in new[] { "Sizing", "WeightsPart", "Hardness", "Leading" })
                    {
                        var at = view.GetVisualDescendants().OfType<Control>().First(v => v.Name == part);
                        cr.Offset = new Vector(0, Math.Max(0, (at.TranslatePoint(default, (Visual)cr.Content!)?.Y ?? 0) - 12));
                        Settle(200);
                        Save(win, $"cast-{part.ToLowerInvariant()}-{tag}");
                    }
                    cr.Offset = default;
                    shell.Cast.FileNote = Ogive.Core.Store.SideBook<Ogive.Core.Store.CastFile>.NoticeFor(Ogive.Core.Store.CastLog.Name,
                        Ogive.Core.Store.SideProblem.FromBak, "cast.json.damaged-20261206-101500")!;
                    Settle(200);
                    Save(win, $"cast-damaged-{tag}");
                    shell.Cast.FileNote = "";
                    shell.Cast.Close();
                    cast.Change(f => { f.Casts.Clear(); f.Slugs.Clear(); f.Loads.Clear(); });
                    castBullets.Change(f => f.Lots.RemoveAll(l => l.Id == "shots-cast-lot"));
                }
                // The Workup guide on the open load, its steps from the plan the scenes above made, shot in the
                // rifle barrel the Rifles scene made: three steps
                // logged with their pressure signs, the third with an ejector mark (STOP AND CHECK), the second picked by
                // hand; then the same sheet scrolled to the shot log and the pick
                {
                    var wu = shell.Workup;
                    wu.RunWork = work => Task.FromResult(work());
                    shell.OpenWorkup();
                    if (wu.Workups.Count == 0)
                    {
                        wu.NewWorkup();
                        wu.NameText = "New barrel, H4350 ladder";
                        wu.Commit();
                        int steps = Math.Min(3, wu.Rows.Count);
                        for (int i = 0; i < steps; i++)
                        {
                            wu.LogShots(wu.Rows[i]);
                            for (int n = 0; n < 3; n++) wu.AddShot();
                            var velUnit = shell.Units.Result(Grt.Core.Quantity.Velocity);
                            double shown = Math.Round(velUnit.FromBase(wu.Read[i].Model?.Result.MuzzleVelocity ?? 820 + 10 * i));
                            for (int n = 0; n < 3; n++) wu.Shots[n].VelocityText = (shown + n * 4 - 4).ToString(Ogive.Core.Loc.Culture);
                            wu.Commit();
                            if (i == 1) wu.Shots[2].PrimerIndex = Ogive.Core.Store.Signs.PrimerLevel(Ogive.Core.Store.Signs.Normal);
                            if (i == 2) { wu.Shots[1].Ejector = true; wu.Shots[2].BoltIndex = Ogive.Core.Store.Signs.BoltLevel(Ogive.Core.Store.Signs.Sticky); }
                        }
                        if (wu.Rows.Count > 1) wu.Pick(wu.Rows[1]);
                    }
                    Settle(300);
                    Save(win, $"workup-{tag}");
                    Names(win, "workup");
                    win.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "PickSection")?.BringIntoView();
                    Settle(200);
                    Save(win, $"workup-pick-{tag}");
                    Names(win, "workup-pick");
                    // Range mode on the same workup, full screen: two new shots typed on the keypad at the third
                    // step (where the ejector mark was), a sticky bolt tapped; first in the sunlight theme, then in the
                    // app's own theme
                    wu.OpenRangeMode();
                    var rm = shell.RangeMode;
                    if (rm.IsOpen)
                    {
                        if (!rm.Sunlight) rm.ToggleSunlight();
                        if (rm.Strings.Count > 2) rm.Pick(rm.Strings[2]);
                        var velUnit = shell.Units.Result(Grt.Core.Quantity.Velocity);
                        foreach (int add in new[] { 2, 7 })
                        {
                            string text = Math.Round(velUnit.FromBase(830) + add).ToString(System.Globalization.CultureInfo.InvariantCulture);
                            foreach (char c in text) rm.Key(c.ToString());
                            rm.Enter();
                        }
                        rm.TapBolt(Ogive.Core.Store.Signs.Sticky);
                        foreach (char c in "84") rm.Key(c.ToString());
                        Settle(300);
                        Save(win, $"rangemode-{tag}");
                        rm.ToggleSunlight();
                        Settle(200);
                        Save(win, $"rangemode-theme-{tag}");
                        rm.ToggleSunlight();
                        rm.ClearEntry();
                        rm.Close();
                    }
                    wu.Close();
                }
                // Paper on the same load. Ammo box labels (lot, rifle, 50 copies on a 21-label A4 sheet, a QR code
                // of the load as plain text), the workup report of the workup above (model estimate beside the logged
                // strings), and the binder pages of the open loads; each preview is drawn off the UI thread
                {
                    var paper = shell.PaperSheet;
                    paper.RunWork = work => Task.FromResult(work());
                    shell.OpenPaper(Ogive.Features.Paper.PaperKind.Labels);
                    if (paper.IsOpen)
                    {
                        paper.NoteText = "Ladder pick, new barrel";
                        paper.CopiesText = "25";
                        paper.StartText = "4";
                        paper.Commit();
                        Until(paper.Previewing, "the labels preview");
                        Settle(300);
                        Save(win, $"paper-labels-{tag}");
                        paper.ShowReportCommand.Execute(null);
                        Until(paper.Building, "the workup report");
                        Settle(100);   // the result is posted back, then the preview starts
                        Until(paper.Previewing, "the report preview");
                        Settle(300);
                        Save(win, $"paper-report-{tag}");
                        paper.ShowBinderCommand.Execute(null);
                        Until(paper.Building, "the binder pages");
                        Settle(100);   // the result is posted back, then the preview starts
                        Until(paper.Previewing, "the binder preview");
                        Settle(300);
                        Save(win, $"paper-binder-{tag}");
                        paper.Close();
                    }
                }
                // The open load through Gordon's model and BNP1 at each heat loss, side by side (model estimates),
                // then its foot: which model's velocities are closest to the made-up series above, through GMP's Chrono vs Sim
                {
                    shell.SecondOpinion.RunWork = work => Task.FromResult(work());
                    shell.OpenSecondOpinion();
                    Until(shell.SecondOpinion.Working, "the second opinion");
                    Settle(300);
                    Save(win, $"second-{tag}");
                    Names(win, "second");
                    var view = win.GetVisualDescendants().OfType<Ogive.Features.SecondOpinion.SecondOpinionView>().First();
                    var region = view.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "SecondRegion");
                    var section = view.GetVisualDescendants().OfType<StackPanel>().First(v => v.Name == "MeasuredSection");
                    region.Offset = new Vector(0, Math.Max(0, (section.TranslatePoint(default, (Visual)region.Content!)?.Y ?? 0) - 12));
                    Settle(200);
                    Save(win, $"second-foot-{tag}");
                    Names(win, "second-foot");
                    region.Offset = default;
                    shell.SecondOpinion.Close();
                }
                shell.CardExtra.Open(CardExtras.ChargeChoices(shell.Session!.Doc, shell.Units), CardExtras.GroupChoices(shell.Session.Doc), CardPaper.A4, (_, _, _, _, _) => { },
                    (m, g, pick, _) => shell.LoadCard(m, g, pick));
                foreach (var pick in shell.CardExtra.Charges) pick.IsOn = true;   // all eight: the card flows onto a second page
                Until(shell.CardExtra.Previewing, "the card preview");   // the preview page is drawn off the UI thread
                Settle(150);
                Save(win, $"card-extras-{tag}");
                Names(win, "card-extras");
                shell.CardExtra.NextPageCommand.Execute(null);   // The preview pages through the PDF
                Until(shell.CardExtra.Previewing, "the card preview");
                Settle(150);
                Save(win, $"card-preview-{tag}");
                Names(win, "card-preview");
                shell.CardExtra.Close();
                shell.CardExtra.Open(false, false, CardPaper.Letter, (_, _, _, _) => { });
                Settle(150);
                Save(win, $"card-paper-{tag}");
                Names(win, "card-paper");
                shell.CardExtra.Close();
                if (!_fit && dark == themes.Contains("dark") && shell.LoadCard(true, true, new CardPick(CardExtras.ChargeChoices(shell.Session!.Doc, shell.Units).Select(x => x.Key).ToHashSet(), null)) is { } flow)
                    win.SaveCard(flow, Path.Combine(_out, $"load-card-flow{(lang == "en" ? "" : "-" + lang)}-a4.pdf"), CardPaper.A4);
                if (!_fit && dark == themes.Contains("dark") && shell.LoadCard(true, true) is { } extras)
                    {
                    win.SaveCard(extras, Path.Combine(_out, $"load-card-extras{(lang == "en" ? "" : "-" + lang)}.png"), CardPaper.A4);
                    win.SaveCard(extras, Path.Combine(_out, $"load-card-extras{(lang == "en" ? "" : "-" + lang)}-letter.pdf"), CardPaper.Letter);
                    win.SaveCard(extras, Path.Combine(_out, $"load-card-extras{(lang == "en" ? "" : "-" + lang)}-a4.pdf"), CardPaper.A4);
                }
                shell.Canvas.ShowAll = false;
                Settle(100);

                // GMP's other model: the first model pinned, then the switch
                // (at a charge that sits well inside the limit under BNP1 too: found here, in the scratch copy only)
                double ownCharge = shell.Session!.GetBase(Fields.Charge);
                shell.Bnp1 = true;
                Settle(1500);
                for (int i = 0; i < 8 && shell.Session.Latest is { HasNumbers: true, PressureRatio: > 0 } now && Math.Abs(now.PressureRatio - 0.85) > 0.008; i++)
                {
                    shell.Session.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * Math.Pow(0.85 / now.PressureRatio, 0.35));
                    Settle(900);
                }
                shell.Session.SetBase(Fields.Charge, Math.Floor(shell.Session.GetBase(Fields.Charge) / 6.479891e-6) * 6.479891e-6);
                shell.Bnp1 = false;
                Settle(900);
                shell.PinVariant();
                shell.Bnp1 = true;
                Settle(1500);
                shell.ModelOpen = true;
                Settle(200);
                Save(win, $"bnp1-{tag}");
                // Model applies to This tab only, the tab in front on Gordon's while the app keeps Kolbe's
                shell.ModelPerTab = true;
                shell.Bnp1 = false;
                Settle(1500);
                Save(win, $"model-this-tab-{tag}");
                Names(win, "model-this-tab");
                shell.ModelPerTab = false;
                shell.Bnp1 = true;
                Settle(1500);
                shell.ModelOpen = false;
                foreach (var p in shell.Canvas.Pins.ToList()) p.RemoveCommand.Execute(null);
                shell.Compare = true;
                Settle(1500);
                Save(win, $"compare-gordon-{tag}");
                Names(win, "compare-gordon");
                // The BNP1 ladder compares every step with Gordon's model
                shell.Page = Page.Ladder;
                Settle(2500);
                shell.Ladder.Select(1);
                Settle(200);
                Save(win, $"ladder-compare-{tag}");
                Names(win, "ladder-compare");
                shell.Page = Page.Canvas;
                Settle(500);
                shell.Compare = false;
                shell.OpenBurnRate();
                Settle(200);
                Save(win, $"burn-rate-{tag}");
                Names(win, "burn-rate");
                shell.BurnRate.Close();
                shell.OpenBnp1List();
                Until(shell.Bnp1List.Listing, "the BNP1 list");   // built off the UI thread; its rows come back on the next Settle
                shell.Bnp1List.Query = "Hodgdon";   // Rows with a Ba (book and fitted), not only seeded Accurate ones
                Settle(300);
                Save(win, $"bnp1-list-{tag}");
                Names(win, "bnp1-list");
                shell.Bnp1List.Close();
                shell.Bnp1 = false;
                foreach (var p in shell.Canvas.Pins.ToList()) p.RemoveCommand.Execute(null);
                shell.Session.SetBase(Fields.Charge, ownCharge);
                Settle(700);

                // the user's own database: the sheet, then the powder marked "Yours" and listed first
                shell.KeepEntry("propellant");
                shell.Entry.Name = "H4350 fitted";
                shell.Entry.Lot = "My lot 2";
                Settle(200);
                Save(win, $"entry-{tag}");
                shell.Entry.ConfirmCommand.Execute(null);
                shell.ShowPalette("propellant");
                Settle(200);
                Save(win, $"palette-yours-{tag}");
                shell.Palette.Close();

                // Your entries: a few of the load's own parts kept under the user's names, then the editor
                foreach (var (table, suffix) in new[] { ("caliber", " tight neck"), ("projectile", " sorted"), ("propellant", " 2019 jug") })
                {
                    var own = Grt.Core.DbEntry.EntryFromLoad(table, shell.Session!.Doc);
                    string column = Grt.Core.DbEntry.NameColumn(table);
                    if (!shell.User.Entries(table).Any(e => e.Get(column) == own.Get(column) + suffix))
                        shell.User.Add(table, own.With(column, own.Get(column) + suffix));
                }
                shell.OpenEntries("propellant");
                Settle(300);
                Save(win, $"entries-{tag}");
                Names(win, "entries");
                shell.Entries.ShowKindCommand.Execute(shell.Entries.Kinds[1]);
                Settle(300);
                Save(win, $"entries-bullet-{tag}");
                // 0.8: a cartridge with its drawing dimensions and notes, then a new entry being filled in
                var tight = shell.User.Entries("caliber").First(e => e.Get("cipname").EndsWith("tight neck"));
                shell.User.Update("caliber", tight, tight.With("L0", "49.5").With("L1", "43.2").With("H1", "8.9").With("alpha", "17.5")
                    .With("descr", "Neck turned for the tight chamber.").With("cippdf", "https://example.org/drawings/tight-neck.pdf").With("cipdate", "2019-11-03"));
                shell.OpenEntries("caliber");
                Settle(300);
                Save(win, $"entries-cartridge-{tag}");
                Names(win, "entries-cartridge");
                // 13.7: the list narrowed to one standard, and one drawing link for all of it
                var others = new List<Grt.Core.UserEntry>();
                foreach (var (name, org) in new[] { ("22 Example (SAAMI)", "SAAMI"), ("25 Example (SAAMI)", "SAAMI"), ("30 Example (SAAMI)", "SAAMI"), ("33 Example", "WildCat") })
                    others.Add(shell.User.Add("caliber", Grt.Core.DbEntry.Blank("caliber").With("cipname", name).With("standard", org).With("ciporigin", "US")));
                shell.OpenEntries("caliber");
                Settle(300);
                Save(win, $"entries-filters-{tag}");
                foreach (var c in shell.Entries.Filters[0].Choices) c.IsOn = c.Name == "SAAMI";
                shell.Entries.LinkListedCommand.Execute(null);
                shell.Entries.LinkText = "example.org/drawings";
                shell.Entries.UseLinkCommand.Execute(null);
                Settle(300);
                Save(win, $"entries-link-{tag}");
                Names(win, "entries-link");
                shell.Entries.CloseLinkCommand.Execute(null);
                shell.Entries.Filters[0].All = true;
                foreach (var e in others) shell.User.Delete("caliber", e);
                shell.OpenEntries("caliber");
                Settle(200);
                // 0.11: a question that can lose something has two answers and a red button; a problem waits in a
                // notice with only Close (the save error here is made up for the picture, nothing failed)
                {
                    var deleting = shell.Entries.Delete();
                    Settle(200);
                    Save(win, $"entries-delete-{tag}");
                    Names(win, "entries-delete");
                    shell.Answer("cancel");
                    Until(() => deleting.IsCompleted, 5_000);
                    shell.SayProblem(Ogive.Core.Loc.F("Shell.CouldntSaveToYourDatabase", Ogive.Core.Trouble.Reason(new UnauthorizedAccessException("x"))),
                        new UnauthorizedAccessException("Access to the path is denied."));
                    Settle(200);
                    Save(win, $"notice-{tag}");
                    Names(win, "notice");
                    shell.Answer("cancel");
                    Settle(100);
                    // 0.12: the new notices. A load that is not there goes through the real open; the crash notice through
                    // a real (made-up) report in a scratch folder; the damaged settings and the ladder export use the same
                    // words their code uses (nothing was damaged and nothing failed)
                    shell.SayProblem(Ogive.Core.Loc.F("Shell.PrefsDamaged0", "prefs.json.bad"));
                    Settle(200);
                    Save(win, $"notice-prefs-{tag}");
                    Names(win, "notice-prefs");
                    shell.Answer("cancel");
                    Settle(100);
                    shell.OpenPath("/Volumes/Unplugged drive/Loads/6.5 Creedmoor 140 gr.grtload");
                    Settle(200);
                    Save(win, $"notice-open-{tag}");
                    Names(win, "notice-open");
                    shell.Answer("cancel");
                    Settle(100);
                    var unplugged = new DirectoryNotFoundException("Could not find a part of the path '/Volumes/Unplugged drive/ladder.csv'.");
                    shell.SayProblem(Ogive.Core.Loc.F("Shell.CouldntSave0", Ogive.Core.Trouble.Reason(unplugged)), unplugged);
                    Settle(200);
                    Save(win, $"notice-ladder-{tag}");
                    Names(win, "notice-ladder");
                    shell.Answer("cancel");
                    Settle(100);
                    string crashes = Directory.CreateTempSubdirectory("ogive-shots-crash-").FullName;
                    try
                    {
                        Ogive.Core.CrashLog.Write(new InvalidOperationException("Made up for the picture."), crashes);
                        shell.SayCrashFromLastTime(crashes);
                        Settle(200);
                        Save(win, $"notice-crash-{tag}");
                        Names(win, "notice-crash");
                        shell.Answer("cancel");
                        Settle(100);
                    }
                    finally { Directory.Delete(crashes, true); }
                }
                // 0.9: a powder with its two pictures, choosing one from the library, then a bullet's UBCS chart
                {
                    var powder = shell.User.Entries("propellant").First(e => e.Get("pname").EndsWith("2019 jug"));
                    var now = new DateTime(2026, 12, 4, 12, 0, 0);
                    powder = Grt.Core.PropellantPhoto.Set(powder, Grt.Core.PropellantPhoto.Picture, "jug.jpg", ShotPicture(false), now, Grt.Core.UserDb.UserName);
                    powder = Grt.Core.PropellantPhoto.Set(powder, Grt.Core.PropellantPhoto.Detail, "grains.jpg", ShotPicture(true), now, Grt.Core.UserDb.UserName);
                    shell.User.Update("propellant", shell.User.Entries("propellant").First(e => e.Get("pname").EndsWith("2019 jug")), powder);
                    shell.OpenEntries("propellant");
                    Settle(200);
                    Until(shell.Entries.SelectCommand.ExecuteAsync(shell.Entries.Rows.First(r => r.Title.EndsWith("2019 jug"))), "choosing an entry");
                    Settle(300);
                    Save(win, $"entries-pictures-{tag}");
                    shell.Entries.Pictures[1].ChooseCommand.Execute(null);
                    Settle(300);
                    Save(win, $"entries-picture-library-{tag}");
                    shell.Entries.ClosePickerCommand.Execute(null);
                    shell.Entries.ShowKindCommand.Execute(shell.Entries.Kinds[1]);
                    Settle(200);
                    shell.Entries.Extras.First(x => x.IsChart).PressCommand.Execute(null);
                    shell.Entries.Chart!.Pick(1, Grt.Core.Ubcs.Attributes[0].Choices[1].Code);
                    shell.Entries.Chart.Pick(4, Grt.Core.Ubcs.Attributes[3].Choices[0].Code);
                    Settle(300);
                    Save(win, $"entries-ubcs-{tag}");
                    shell.Entries.CloseChartCommand.Execute(null);
                }
                shell.Entries.ShowKindCommand.Execute(shell.Entries.Kinds[2]);
                Until(shell.Entries.NewCommand.ExecuteAsync(null), "a new entry");
                shell.Entries.Maker = "Your maker";
                shell.Entries.Name = "Your new powder";
                Settle(300);
                Save(win, $"entries-new-{tag}");
                shell.Entries.CloseCommand.Execute(null);
                shell.Answer("primary");

                // 0.7, measured data and fitting, on the example that carries chrono strings
                var home = shell.ActiveTab!;
                shell.Activate(shell.Tabs.First(t => t.Title.StartsWith("30-06")));
                shell.Page = Page.Measured;
                Settle(900);
                Save(win, $"measured-{tag}");
                Names(win, "measured");
                // the shot chart (all charges, then one), and why two charges of different mass can't merge
                {
                    var m = shell.Measure;
                    var list = win.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.Name == "ChargeList" && l.IsEffectivelyVisible);
                    if (list != null && m.Charges.Count > 1) { list.Selection.Select(0); list.Selection.Select(1); }
                    m.ShowShots = true;
                    Settle(600);
                    Save(win, $"measured-shots-all-{tag}");
                    m.OneCharge = true;
                    Settle(600);
                    Save(win, $"measured-shots-one-{tag}");
                    m.OneCharge = false;
                    m.ShowShots = false;
                    list?.Selection.Clear();
                    if (list != null && m.Charges.Count > 0) list.Selection.Select(0);
                    Settle(300);
                }
                // The import sheet, with GMP's own Caldwell sample read and shown before anything is written
                {
                    string imp = Path.Combine(Path.GetTempPath(), "ogive-shots-import"); Directory.CreateDirectory(imp);
                    string impFile = Path.Combine(imp, "Caldwell 1.csv"); File.WriteAllText(impFile, TestSupport.ImportFixtures.Caldwell);
                    shell.Imports.Open(shell.Session!, shell.Units, shell.Measure.CurrentSheetId, Grt.Core.Import.ImportDevice.Caldwell, [impFile]);
                    Until(shell.Imports.Reading, "the import");
                    Settle(300);
                    Save(win, $"import-{tag}");
                    Names(win, "import");
                    // 2.0 access (A1): the Device box reached by Tab shows the focus ring, not Fluent's pale fill
                    if (win.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => c.Name == "First" && c.IsEffectivelyVisible) is { } device)
                    {
                        device.FindAncestorOfType<Ogive.Features.Import.ImportView>()?.GetVisualDescendants().OfType<Button>()
                            .FirstOrDefault(b => b.IsEffectivelyVisible && b.Focusable)?.Focus(Avalonia.Input.NavigationMethod.Tab);
                        Settle(100);
                        device.Focus(Avalonia.Input.NavigationMethod.Tab);
                        Settle(200);
                        Save(win, $"import-focus-{tag}");
                    }
                    shell.Imports.Close();
                    Settle(100);
                    // A Garmin Xero import as the user had it (250 %, Windows): nine made-up sessions with long names,
                    // its FPS question not yet answered, a file that cannot be read, and more sessions than the load has masses
                    var garmin = new List<string>();
                    for (int i = 1; i <= 9; i++)
                    {
                        string g = Path.Combine(imp, $"Made-up rifle, long session name for the preview row {i}.csv");
                        File.WriteAllText(g, TestSupport.ImportFixtures.GarminXero.Replace("2835.8", (2800 + i * 7.3).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
                        garmin.Add(g);
                    }
                    string broken = Path.Combine(imp, "Made-up file that is not a Garmin export.csv"); File.WriteAllText(broken, "not a chronograph file");
                    garmin.Add(broken);
                    shell.Imports.Open(shell.Session!, shell.Units, shell.Measure.CurrentSheetId, Grt.Core.Import.ImportDevice.GarminXero, garmin);
                    Until(shell.Imports.Reading, "the Garmin import");
                    Settle(300);
                    Save(win, $"import-garmin-{tag}");
                    shell.Imports.Close();
                    Settle(100);
                    // A question with a long title, a text longer than its box and three answers
                    _ = shell.ConfirmAsync(Ogive.Core.Loc.F("WhatIf.LeaveTitle", "Made-up rifle, long load name for the question's title"),
                        string.Join("\n\n", Enumerable.Repeat(Ogive.Core.Loc.T("WhatIf.LeaveText"), 8)),
                        Ogive.Core.Loc.T("WhatIf.Keep"), Ogive.Core.Loc.T("WhatIf.ThrowAway"), Ogive.Core.Loc.T("CardExtra.Cancel"));
                    Settle(300);
                    Save(win, $"question-{tag}");
                    shell.Escape();
                    Settle(100);
                }

                // 1.1: the same sheet's spread and trend
                shell.Measure.ShowStats = true;
                Settle(600);
                Save(win, $"measured-stats-{tag}");
                Names(win, "measured-stats");
                shell.Measure.ShowStats = false;
                shell.Page = Page.Ladder;
                Settle(900);
                Save(win, $"ladder-measured-{tag}");
                Names(win, "ladder-measured");
                shell.OpenCalibration();
                Settle(900);
                // 0.8: a second day's file of the same load added (a copy that is not open), one charge unticked
                if (shell.Session?.Path is { Length: > 0 } calibPath)
                {
                    var second = Path.Combine(Path.GetTempPath(), "ogive-shots-calib", "Second range day.grtload");
                    Directory.CreateDirectory(Path.GetDirectoryName(second)!);
                    File.Copy(calibPath, second, overwrite: true);
                    var adding = shell.Calib.Add([second]);
                    Until(() => adding.IsCompleted, 20_000);
                    Until(() => !shell.Calib.Computing && shell.Calib.Rows.Count > 1, 30_000);
                    if (shell.Calib.Rows.Count > 1) shell.Calib.Rows[1].Ticked = false;
                }
                Settle(600);
                Save(win, $"calibration-{tag}");
                Names(win, "calibration");
                _ = shell.Calib.FitCommand.ExecuteAsync(null);
                Until(() => !shell.Calib.Busy, 60_000);
                Settle(600);
                Save(win, $"calibration-fitted-{tag}");
                // 0.9: the fit saved (a dated copy in the scratch user database), then taken back with Undo
                var saving = shell.Calib.SaveCommand.ExecuteAsync(null);
                Settle(300);
                if (!saving.IsCompleted) shell.Answer("secondary");   // the user has an entry: save a copy
                Until(() => saving.IsCompleted, 5_000);
                Settle(300);
                Save(win, $"calibration-saved-{tag}");
                shell.Calib.UndoCommand.Execute(null);
                Settle(300);
                Save(win, $"calibration-undone-{tag}");
                _ = shell.Calib.Close();   // the fit is not saved: asked first
                Settle(200);
                Save(win, $"calibration-unsaved-{tag}");
                shell.Answer("secondary");
                Settle(100);
                shell.OpenAutoFit();
                Until(() => !shell.AutoFit.Checking, 60_000);
                Settle(300);
                Save(win, $"autofit-{tag}");
                Names(win, "autofit");
                _ = shell.AutoFit.FitCommand.ExecuteAsync(null);
                Settle(150);
                if (shell.AutoFit.IsFitting) Save(win, $"autofit-fitting-{tag}");
                Until(() => !shell.AutoFit.IsFitting, 60_000);
                Settle(300);
                Save(win, $"autofit-result-{tag}");
                Names(win, "autofit-result");
                shell.AutoFit.Close();
                shell.Activate(home);
                Settle(500);

                shell.Page = Page.Ladder;
                Settle(700);
                Save(win, $"ladder-{tag}");   // as it opens: on the load's own step

                // the one picture of the over-limit state: a step past the limit asks before it is set
                string ladderTo = shell.Ladder.To.Text;
                shell.Ladder.To.Commit((double.Parse(ladderTo, Ogive.Core.Loc.Culture) * 1.07).ToString("0.0", Ogive.Core.Loc.Culture));
                Settle(700);
                int over = Enumerable.Range(0, shell.Ladder.Rows.Count).Select(i => (int?)i).FirstOrDefault(i => shell.Ladder.Sweep!.Points[i!.Value].Sim.Level == PressureLevel.Over) ?? -1;
                if (over >= 0)
                {
                    shell.Ladder.Select(over);
                    _ = shell.ApplyLadderStepCommand.ExecuteAsync(null);
                    Settle(200);
                    Save(win, $"ladder-over-limit-{tag}");
                    Names(win, "ladder-over-limit");
                    shell.Answer("cancel");
                }
                shell.Ladder.To.Commit(ladderTo);
                Settle(700);

                shell.Ladder.Axis = LadderAxis.SeatingDepth;
                Settle(900);
                shell.Ladder.Select(shell.Ladder.Rows.Count / 3);
                Settle(200);
                Save(win, $"ladder-seating-{tag}");
                shell.Ladder.Axis = LadderAxis.BarrelLength;
                Settle(900);
                shell.Ladder.Select(shell.Ladder.Rows.Count - 2);
                Settle(200);
                Save(win, $"ladder-barrel-{tag}");
                Names(win, "ladder");
                shell.Ladder.Axis = LadderAxis.Charge;
                Settle(500);

                // barrel-time nodes on a wide charge ladder, then the two-input grid
                string nodesFrom = shell.Ladder.From.Text, nodesTo = shell.Ladder.To.Text;
                double fromV = double.Parse(nodesFrom, Ogive.Core.Loc.Culture), toV = double.Parse(nodesTo, Ogive.Core.Loc.Culture);
                shell.Ladder.From.Commit((fromV * 0.85).ToString("0.0", Ogive.Core.Loc.Culture));
                Settle(900);
                if (shell.Ladder.HasNodes) shell.Ladder.Select(shell.Ladder.Rows.Count / 2);
                Settle(200);
                Save(win, $"ladder-nodes-{tag}");
                Names(win, "ladder-nodes");
                shell.Ladder.From.Commit(nodesFrom);
                shell.Ladder.To.Commit(nodesTo);
                Settle(500);
                shell.Ladder.TwoInputs = true;
                shell.Ladder.TwoWay.RefreshNow();
                Settle(300);
                var gridLoad = shell.Ladder.TwoWay.Chart.LoadCell;
                shell.Ladder.TwoWay.Select(gridLoad >= 0 ? Math.Max(0, gridLoad - 2) : 0);
                Settle(200);
                Save(win, $"ladder-grid-{tag}");
                Names(win, "ladder-grid");
                shell.Ladder.TwoWay.Show = Ogive.Core.GridShow.Velocity;
                Settle(200);
                Save(win, $"ladder-grid-velocity-{tag}");
                shell.Ladder.TwoWay.Show = Ogive.Core.GridShow.Pressure;
                // Charge × powder temperature, chosen with the keyboard (the focus ring), then depth × barrel
                shell.Ladder.TwoWay.SetPair(Ogive.Core.GridAcross.Charge, Ogive.Core.GridDown.Temperature);
                shell.Ladder.TwoWay.RefreshNow();
                Settle(300);
                var heat = win.GetVisualDescendants().OfType<Ogive.Controls.HeatGrid>().First(h => h.Pickable && h.IsEffectivelyVisible);
                shell.Ladder.TwoWay.Select(Math.Max(0, shell.Ladder.TwoWay.Chart.LoadCell));
                win.Activate();
                heat.Focus(Avalonia.Input.NavigationMethod.Tab);
                Settle(200);
                if (!heat.IsFocused) Console.Error.WriteLine("ladder-grid-temperature: the grid did not take the focus");
                Save(win, $"ladder-grid-temperature-{tag}");
                Names(win, "ladder-grid-temperature");
                shell.Ladder.TwoWay.SetPair(Ogive.Core.GridAcross.SeatingDepth, Ogive.Core.GridDown.BarrelLength);
                shell.Ladder.TwoWay.RefreshNow();
                Settle(300);
                shell.Ladder.TwoWay.Select(Math.Max(0, shell.Ladder.TwoWay.Chart.LoadCell));
                Settle(200);
                Save(win, $"ladder-grid-depth-barrel-{tag}");
                Names(win, "ladder-grid-depth-barrel");
                shell.Ladder.TwoWay.SetPair(Ogive.Core.GridAcross.Charge, Ogive.Core.GridDown.SeatingDepth);
                shell.Ladder.TwoInputs = false;
                Settle(500);

                shell.Page = Page.Canvas;
                shell.ShowPalette();
                shell.Palette.Query = "h43";
                Settle(200);
                Save(win, $"palette-{tag}");
                shell.Palette.Close();
                shell.ShowPalette("projectile");
                Settle(200);
                Save(win, $"palette-bullets-{tag}");
                shell.Palette.Close();
                // The command box. Two recent commands come first, each line shows
                // its keys; then a typo still finds the theme command, and an English alias works in any language. (The two
                // are put in the recent list rather than run: running them would open a save dialog and change the page.)
                shell.Prefs.RecentCommands.InsertRange(0, ["card", "ladder"]);
                shell.ShowPalette();
                Settle(200);
                Save(win, $"palette-commands-{tag}");
                shell.Palette.Query = "drak thme";
                Settle(200);
                if (shell.Palette.Items.FirstOrDefault()?.Id != "theme") Console.Error.WriteLine("palette-typo: the theme command is not first");
                Save(win, $"palette-typo-{tag}");
                shell.Palette.Query = "new ladder";
                Settle(200);
                Save(win, $"palette-alias-{tag}");
                shell.Palette.Close();

                shell.AboutOpen = true;
                Settle(100);
                Save(win, $"about-{tag}");
                shell.AboutOpen = false;
                shell.ShowShortcuts();
                Settle(100);
                Save(win, $"shortcuts-{tag}");
                // The filter, and the sheet at 150 and 200 per cent (every key whole)
                shell.ShortcutFilter = "tab";
                Settle(100);
                Save(win, $"shortcuts-filter-{tag}");
                shell.ShortcutFilter = "";
                double keysScale = shell.TextScale;
                foreach (var (pct, size) in new[] { (150, 1.5), (200, 2.0) })
                {
                    shell.SetTextScale(size);
                    Settle(150);
                    Save(win, $"shortcuts-{pct}-{tag}");
                }
                shell.SetTextScale(keysScale);
                Settle(100);
                shell.ShortcutsOpen = false;
                shell.ShowPalette("language");
                Settle(150);
                Save(win, $"language-{tag}");
                shell.Palette.Close();

                shell.Page = Page.Library;
                Settle(200);
                Save(win, $"library-{tag}");
                win.Close();
            }

            // a new load before anything is chosen
            using (var shell = Shell(dark, _loads))
            {
                _ = shell.NewLoadAsync();
                shell.Palette.Close();
                Shot(shell, $"canvas-empty-{tag}");

                // the tour, on the empty canvas (what is not there is left out) and then on an open load (every step)
                var win = Window(shell);
                shell.StartTour();
                for (int step = 1; shell.TourOpen; step++)
                {
                    Settle(200);
                    Save(win, $"tour-empty-{step}-{tag}");
                    if (shell.TourLast) break;
                    shell.TourNext();
                }
                shell.TourSkip(); shell.TourNext();

                // 0.9: Powder Calibration from load files alone: the new load has no measured charge, so it asks first
                string calibFile = Path.Combine(Path.GetTempPath(), "ogive-shots-calib", "Second range day.grtload");
                if (File.Exists(calibFile))
                {
                    shell.Calib.PickFiles = () => Task.FromResult<IReadOnlyList<string>>([calibFile]);
                    shell.OpenCalibration();
                    Settle(300);
                    Save(win, $"calibration-ask-files-{tag}");
                    shell.Answer("primary");
                    Until(() => shell.Calib.IsOpen, 20_000);
                    Until(() => !shell.Calib.Computing && shell.Calib.Rows.Count > 0, 30_000);
                    Settle(600);
                    Save(win, $"calibration-files-{tag}");
                    Names(win, "calibration-files");
                    _ = shell.Calib.Close();
                }
                win.Close();
            }
            // The system's accent and high contrast, and a load in Explorer
            WindowsScenes(dark, tag, lang, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
            // Make it yours
            YoursScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
            // The edit history, a what-if copy, the drafts offer and the outside-change question
            EditingScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
            // The "User verified" marks in all three states
            VerifyScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
            // Move to another computer, a merge with a clash, the portable note, the what-if banner at 1366
            TransferScenes(dark, tag, examples.Select(e => Path.Combine(_loads, e.Name + ".grtload")).ToList());
            using (var shell = Shell(dark, _loads))
            {
                shell.OpenPath(Path.Combine(_loads, examples[2].Item2 + ".grtload"));
                var win = Window(shell);
                shell.StartTour();
                for (int step = 1; shell.TourOpen; step++)
                {
                    Settle(300);
                    Save(win, $"tour-{step}-{tag}");
                    if (shell.TourLast) break;
                    shell.TourNext();
                }
                shell.TourSkip(); shell.TourNext();
                win.Close();
            }
            // Suppressor (side file in the scratch data folder): two cans on one rifle, the first with its rounds,
            // a cleaning and logged first rounds; the open load (scratch copy, not saved) gets strings at one charge tagged
            // can on and off and two groups, so the measured change shows with its error bars and "too few shots"
            using (var shell = Shell(dark, _loads))
            {
                shell.OpenPath(Path.Combine(_loads, examples[0].Item2 + ".grtload"));
                var win = Window(shell);
                const double gr = 0.00006479891;
                var doc = shell.Session!.Doc;
                long day = Ogive.Core.Measurements.NewSheet(doc, "Can on and off");
                double[][] strings = [[812, 815, 809, 811, 814], [826, 829, 824, 827, 825], [813, 810, 816, 812], [827, 830, 826]];
                foreach (var v in strings)
                {
                    int c = Ogive.Core.Measurements.AddCharge(doc, day);
                    Ogive.Core.Measurements.SetChargeMass(doc, day, c, 41.5 * gr);
                    Ogive.Core.Measurements.AddShots(doc, day, c, v.Select(x => (x, (double?)null)).ToList());
                }
                foreach (var (title, up) in new[] { ("Can on", 18.0), ("Can off", 0.0) })
                {
                    var sheet = Ogive.Core.ShotGroups.NewSheet(title, "Group", 100);
                    var g = sheet.Groups[0];
                    foreach (var (r, u) in new[] { (2.0, 6.0), (-6.0, 1.0), (5.0, -4.0), (-1.0, 9.0), (0.0, -7.0) })
                        g = g with { Points = [.. g.Points, Ogive.Core.ShotGroups.FromMm(sheet, g, r + up / 3, u + up)!] };
                    Ogive.Core.ShotGroups.Add(doc, sheet with { Groups = [g] });
                }
                var supBook = Ogive.Core.Store.Suppressors.Open(new Ogive.Core.Store.SideStore());
                var link = Ogive.Core.Store.LoadLinks.For(shell.Session!);
                if (supBook.Data.Cans.All(x => x.Id != "shots-can1"))
                    supBook.Change(f =>
                    {
                        f.Cans.Add(new Ogive.Core.Store.Can { Id = "shots-can1", Name = "Titanium can", Rifle = "Krieger .284", Mount = "Direct thread",
                            LengthM = 0.178, WeightKg = 0.41, RemindRounds = 400, Events =
                            [
                                new() { Id = "e1", Kind = Ogive.Core.Store.CanEvent.Fired, Date = "2026-11-02", Rounds = 260 },
                                new() { Id = "e2", Kind = Ogive.Core.Store.CanEvent.Cleaned, Date = "2026-11-03" },
                                new() { Id = "e3", Kind = Ogive.Core.Store.CanEvent.Fired, Date = "2026-11-20", Rounds = 340 },
                                new() { Id = "e4", Kind = Ogive.Core.Store.CanEvent.First, Date = "2026-11-20", State = Ogive.Core.Store.CanEvent.Cold, VelocityMs = 4.2, UpMil = 0.15 },
                                new() { Id = "e5", Kind = Ogive.Core.Store.CanEvent.First, Date = "2026-11-24", State = Ogive.Core.Store.CanEvent.Cold, VelocityMs = 2.8, UpMil = 0.1 },
                                new() { Id = "e6", Kind = Ogive.Core.Store.CanEvent.First, Date = "2026-11-28", State = Ogive.Core.Store.CanEvent.Clean, VelocityMs = 6.1, UpMil = 0.3 },
                            ] });
                        f.Cans.Add(new Ogive.Core.Store.Can { Id = "shots-can2", Name = "Steel can", Rifle = "Krieger .284", Mount = "Quick detach" });
                    });
                if (link != null)
                    supBook.Change(f =>
                    {
                        string[] tags = ["shots-can1", Ogive.Core.Store.Suppressors.Off, "shots-can1", Ogive.Core.Store.Suppressors.Off];
                        for (int c = 0; c < tags.Length; c++)
                            Ogive.Core.Store.Suppressors.Tag(f, link, "Can on and off", 0, c, 41.5 * gr, tags[c], 0, "2026-12-06");
                        Ogive.Core.Store.Suppressors.TagGroup(f, link, "Can on", 0, 0, "shots-can1");
                        Ogive.Core.Store.Suppressors.TagGroup(f, link, "Can off", 0, 0, Ogive.Core.Store.Suppressors.Off);
                    });
                shell.OpenSuppressor();
                if (shell.Suppressor.Cans.FirstOrDefault(r => r.Id == "shots-can1") is { } titanium) shell.Suppressor.SelectCommand.Execute(titanium);
                Settle(300);
                Save(win, $"suppressor-{tag}");
                Names(win, "suppressor");
                if (win.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "MeasuredSection") is { } measured
                    && measured.FindAncestorOfType<ScrollViewer>() is { } supScroll)
                    supScroll.Offset = new Vector(0, Math.Max(0, (measured.TranslatePoint(default, (Visual)supScroll.Content!)?.Y ?? 0) - 12));
                Settle(200);
                Save(win, $"suppressor-measured-{tag}");
                Names(win, "suppressor-measured");
                shell.Suppressor.Close();
                win.Close();
            }
            // Database changes. An older database is made up in scratch from the first example's own cartridge,
            // bullet and powder, the powder's heat of explosion 2 % lower: against the database in use, that load lists its
            // powder as changed, with GMP's results for the old and the new data side by side
            using (var shell = Shell(dark, _loads))
            {
                var win = Window(shell);
                var exampleDoc = Grt.Core.GrtLoadFile.Open(Path.Combine(_loads, examples[0].Item2 + ".grtload"));
                string older = Path.Combine(scratch, "older database " + tag);
                Directory.CreateDirectory(older);
                foreach (var table in Ogive.Core.DbChange.Tables)
                {
                    var entry = Grt.Core.DbEntry.EntryFromLoad(table, exampleDoc);
                    if (table == "propellant" && double.TryParse(entry.Get("Qex"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double qex))
                        entry = entry.With("Qex", (qex * 0.98).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    Grt.Core.UserDb.WriteFile(table, [entry.With("id", "1")], Path.Combine(older, table + ".xml"));
                }
                shell.DbChange.RunWork = work => Task.FromResult(work());
                shell.OpenDbChange();
                shell.DbChange.OpenWith(shell.Units, Ogive.Core.DbChange.Picked(older));
                Settle(300);
                Save(win, $"dbchange-{tag}");
                Names(win, "dbchange");
                shell.DbChange.Close();
                win.Close();
            }
        }
        try { Directory.Delete(scratch, true); } catch (IOException) { }
        Console.WriteLine($"Screenshots in {_out}");
        return 0;
    }

    /// <summary>The pictures show loads well inside the limit: each example's charge is set, in the scratch copy
    /// only, to where the simulation puts peak pressure at a share of the cartridge's limit.</summary>
    static void Stage(string path, double share)
    {
        using var session = LoadSession.Open(path);
        var sim = session.RunNow();
        if (!sim.HasNumbers || sim.MaxAllowedBar <= 0) return;
        double lo = sim.ChargeKg * 0.5, hi = sim.ChargeKg * 1.2;
        for (int i = 0; i < 30; i++)
        {
            double mid = (lo + hi) / 2;
            session.SetBase(Fields.Charge, mid);
            var at = session.RunNow();
            if (at.HasNumbers && at.PressureRatio < share) lo = mid; else hi = mid;
        }
        // a charge as a handloader writes it: tenths of a grain
        session.SetBase(Fields.Charge, Math.Floor(lo / 6.479891e-6) * 6.479891e-6);
        session.Save(path);
    }

    static Ogive.Core.Profiles.ProfileService? _profiles;

    /// <summary>A scratch registry of profiles under the scratch data folder (never the user's).</summary>
    static Ogive.Core.Profiles.ProfileService ShotsProfiles()
    {
        var svc = new Ogive.Core.Profiles.ProfileService(Path.Combine(_data, "shots-profiles"));
        var day = new DateTime(2026, 12, 7);
        var ann = svc.Create("Ann", new Prefs(), day);
        Ogive.Core.Store.Rifles.Open(new Ogive.Core.Store.SideStore(svc.FolderOf(ann.Id))).Change(f => f.Rifles.Add(new Ogive.Core.Store.Rifle { Id = "r", Name = "Tikka T3x 6.5 Creedmoor" }), out _);
        var bob = svc.Create("Bob", new Prefs(), day);
        svc.SetPassword(bob.Id, "", null, "shots password 1", out _);
        svc.Rename("", "Dad");
        Directory.CreateDirectory(Path.Combine(_data, "shots-profiles", "Loads"));
        foreach (var f in Directory.GetFiles(_loads, "*.grtload").Take(2)) File.Copy(f, Path.Combine(_data, "shots-profiles", "Loads", Path.GetFileName(f)), true);
        return svc;
    }

    static string? Option(string[] args, string name) =>
        args.FirstOrDefault(a => a.StartsWith(name + "="))?[(name.Length + 1)..];

    static ShellViewModel Shell(bool dark, string loads)
    {
        var prefs = Prefs.Load();
        prefs.Theme = dark ? "dark" : "light";
        prefs.EasyRead = prefs.WideSpacing = prefs.BigTargets = prefs.ChartTables = _access;
        prefs.VerifyNotice = false;   // The note would cover every scene that opens a load; VerifyScenes asks for it
        return new ShellViewModel(prefs, Database.Open(Environment.GetEnvironmentVariable("OGIVE_DB"), AppContext.BaseDirectory), loads);
    }

    /// <summary>The "Move to another computer" sheet; a move file from "the other computer"
    /// (a scratch store) opened over this one's, with a scope changed on both sides asking keep mine / take theirs / keep
    /// both and two records new there; the note shown while Ogive runs from a removable drive; and the what-if banner whole
    /// at 1366 × 768 (WN6).</summary>
    static void TransferScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        using var shell = Shell(dark, _loads);
        shell.OpenPath(loads[0]);
        var win = Window(shell);
        Settle(400);
        var mine = new Ogive.Core.Store.SideStore();
        string there = Path.Combine(Path.GetDirectoryName(_data)!, "transfer-there-" + tag);
        if (Directory.Exists(there)) Directory.Delete(there, true);
        var theirs = new Ogive.Core.Store.SideStore(there);
        Ogive.Core.Store.OpticsStore.Open(mine).Change(f =>
        {
            f.Scopes.RemoveAll(x => x.Id is "shots-s1" or "shots-s2");
            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s1", Name = "Bench scope", Rifle = "Krieger .284" });
            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s2", Name = "Hunting scope", Rifle = "30-06" });
        });
        Ogive.Core.Store.OpticsStore.Open(theirs).Change(f =>
        {
            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s1", Name = "Bench scope", Rifle = "Krieger .284, new rings" });
            f.Scopes.Add(new Ogive.Core.Store.ScopeRecord { Id = "shots-s3", Name = "Range scope", Rifle = "6.5 CM" });
        });
        Ogive.Core.Store.Handguns.Open(theirs).Change(f => f.Guns.Add(new Ogive.Core.Store.Handgun { Id = "shots-h1", Name = "Range pistol" }));
        string move = Path.Combine(there, "From the desk" + Ogive.Core.Portable.MoveFile.Extension);

        shell.Transfer.Store = () => mine;
        shell.OpenTransfer();
        shell.Transfer.IsPortable = true;
        Settle(300);
        Save(win, $"transfer-{tag}");
        Names(win, "transfer");

        Ogive.Core.Portable.MoveFile.Write(theirs, Path.Combine(there, "prefs.json"), "", move, false, null, new DateTime(2026, 12, 8, 9, 0, 0));
        shell.Transfer.OpenMoveFile(move);
        Settle(300);
        Save(win, $"transfer-merge-{tag}");
        Names(win, "transfer-merge");
        shell.Transfer.Close();
        shell.Transfer.IsPortable = false;
        Settle(200);

        shell.PortableNote = Loc.T("Portable.Note");
        shell.ShowPortableNote = true;
        Settle(300);
        Save(win, $"portable-note-{tag}");
        Names(win, "portable-note");
        shell.ShowPortableNote = false;

        // WN6: a laptop's 1366 × 768, the banner in two lines at most and the three buttons inside the strip
        win.Width = 1366;
        win.Height = 768;
        shell.StartWhatIf();
        shell.ToastOpen = false;
        Settle(400);
        Save(win, $"whatif-1366-{tag}");
        shell.ThrowAwayWhatIf();
        Settle(200);
        win.Close();
    }

    static MainWindow Window(ShellViewModel shell)
    {
        var win = new MainWindow { DataContext = shell, Width = _width, Height = _height };
        win.Show();
        _watched = shell;
        return win;
    }

    static void Shot(ShellViewModel shell, string name)
    {
        var win = Window(shell);
        Settle(300);
        Save(win, name);
        win.Close();
    }

    /// <summary>Lets background runs (the session, the ladder, the slider's zones) finish and post back.</summary>
    /// <summary>Screen-reader check (<see cref="Ogive.SelfTest.NameAudit"/>, the same check the UI tests run): every
    /// button, toggle, list row and drawn control on screen says a real name, never a type name or a record dump.
    /// Runs on every scene from <see cref="Save"/>; a control is printed once, at the first scene it is seen in.</summary>
    static void Names(Avalonia.Controls.Window win, string scene)
    {
        foreach (var line in Ogive.SelfTest.NameAudit.Check(win, scene))
            if (_named.Add(line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..])) Console.WriteLine(line);
        // Every control a click can work is reached by Tab (the same check the UI tests and the self-test run)
        foreach (var line in Ogive.SelfTest.KeyAudit.Check(win, scene))
            if (_named.Add(line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..])) Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("OGIVE_SHOTS_NAMES") == "1")
            foreach (var line in Ogive.SelfTest.NameAudit.Names(win)) Console.WriteLine($"name ({scene}): {line}");
    }
    static readonly HashSet<string> _named = [];

    /// <summary>Fit check for the languages (<see cref="Ogive.SelfTest.FitAudit"/>, the same check the self-test runs).</summary>
    static void Fit(Avalonia.Controls.Window win, string scene)
    {
        // a finding once per scene: the same words with other numbers (a few pixels more at another scale) are the same finding
        var seen = new HashSet<string>();
        static string Key(string line) => System.Text.RegularExpressions.Regex.Replace(line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..], @"\d+", "#");
        foreach (var line in Ogive.SelfTest.FitAudit.Check(win, scene)) { seen.Add(Key(line)); Console.WriteLine(line); }
        if (!Ogive.SelfTest.FitAudit.HasPopup(win)) return;
        // An open pop-up again at 150, 200 and 250 % display scale, in this window, the least one (960×540) and a 1080p
        // screen's work area at 250 % (768×412, where the window is drawn smaller), as a Windows PC at 250 % showed the
        // Import sheet cut off; each line once, at the first pass that finds it
        var (width, height) = (win.Width, win.Height);
        var least = (Width: win.MinWidth, Height: win.MinHeight);
        try
        {
            // the window may be smaller than its least size there, as MainWindow.Opening allows on such a screen
            (win.MinWidth, win.MinHeight) = (768, 412);
            foreach (var (w, h) in new[] { (width, height), (960.0, 540.0), (768.0, 412.0) }.Distinct())
                foreach (double scale in new[] { 1.0, 1.5, 2.0, 2.5 })
                {
                    if (w == width && h == height && scale == 1.0) continue;
                    if (win.Width != w || win.Height != h) (win.Width, win.Height) = (w, h);
                    win.SetRenderScaling(scale);
                    Dispatcher.UIThread.RunJobs();
                    win.UpdateLayout();
                    string at = $"{scene} at {scale * 100:0} %" + (w == width && h == height ? "" : $" {w:0}×{h:0}");
                    foreach (var line in Ogive.SelfTest.FitAudit.CheckPopups(win, at))
                        if (seen.Add(Key(line))) Console.WriteLine(line);
                }
        }
        finally
        {
            (win.MinWidth, win.MinHeight) = (least.Width, least.Height);
            win.SetRenderScaling(1.0);
            (win.Width, win.Height) = (width, height);
            Dispatcher.UIThread.RunJobs();
            win.UpdateLayout();
        }
    }

    /// <summary>A made-up portable GMP in the scratch folder, made once: GMP's own writers for two guns, a bullet, a BNP1
    /// powder and the session; two of the example loads and a damaged one. Never a real setup.</summary>
    static string MadeUpGmp(string scratch, string loads)
    {
        string gmp = Path.Combine(scratch, "made-up", "GRTMultiPlatform"), data = Path.Combine(gmp, Grt.Core.UserDb.PortableFolderName), own = Path.Combine(gmp, "Loads");
        if (Directory.Exists(gmp)) return gmp;
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(own);
        Grt.Core.UserEntry Gun(string name) => Grt.Core.DbEntry.Blank("gun").With("name", name).With("cdate", "2026-11-01").With("mode", "userfile");
        Grt.Core.UserDb.WriteFile("gun", [Gun("Range rifle"), Gun("Hunter")], Path.Combine(data, "gun.xml"));
        Grt.Core.UserDb.WriteFile("projectile", [Grt.Core.DbEntry.Blank("projectile").With("mname", "Maker").With("pname", "B 140")
            .With("cdate", "2026-11-01").With("mode", "userfile")], Path.Combine(data, "projectile.xml"));
        Grt.Core.Bnp1PowderStore.Load(Path.Combine(data, "bnp1-powders.json")).Set(new Grt.Core.PowderName("Maker", "P 1"),
            new Grt.Core.Bnp1Entry(Grt.Engine.Bnp1Base.Double, Grt.Core.Bnp1Book.FromBookBa(0.5), "user", null, new DateTime(2026, 11, 1)));
        Grt.Core.LastOpen.Write(Path.Combine(data, Grt.Core.PortableStart.SessionFile),
            new Grt.Core.LastOpen([], 0, Imperial: true, Bnp1Model: true, Bnp1HeatLoss: 0.5, ObtChronoDistance: 4.5));
        foreach (var file in Directory.GetFiles(loads, "*.grtload").Order(StringComparer.Ordinal).Take(2)) File.Copy(file, Path.Combine(own, "Old " + Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(own, "Old ladder.grtload"), "not a load");
        return gmp;
    }

    /// <summary>A case weighed in grains, as text in the charge unit shown (grains or grams).</summary>
    static (string, string, string) Weighed(bool imperial, double empty, double powder, double water)
    {
        string W(double gr) => (imperial ? gr : gr * 0.06479891).ToString("0.##", Ogive.Core.Loc.Culture);
        return (W(empty), W(powder), W(water));
    }

    /// <summary>Settles until <paramref name="done"/> holds (a fit or a check ended), for at most <paramref name="ms"/>.</summary>
    static void Until(Func<bool> done, int ms)
    {
        for (int waited = 0; waited < ms && !done(); waited += 100) Settle(100);
    }

    /// <summary>Waits for a task a view model hands out, pumping the dispatcher meanwhile, and stops the run with a
    /// message when it does not end. A plain <c>Wait</c> here blocked the one UI thread, so a task whose end is posted
    /// back to it could not end: the import's <c>Reading</c> (an async method started on this thread) sat out its whole
    /// 60 s limit in every language and theme, idle in <c>Monitor.Wait</c> ("Not verified"); a wait
    /// with no limit would have stayed there for good.</summary>
    static void Until(Task task, string what, int ms = 120_000)
    {
        Until(() => task.IsCompleted, ms);
        if (!task.IsCompleted) throw new TimeoutException($"Shots: {what} did not finish within {ms / 1000} s.");
        task.GetAwaiter().GetResult();   // a fault stops the run, as Wait did
    }

    /// <summary>A small stand-in picture for the powder scenes: a jug on a bench, or its grains close up.</summary>
    static byte[] ShotPicture(bool closeUp)
    {
        using var bitmap = new SkiaSharp.SKBitmap(480, 320);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(new SkiaSharp.SKColor(214, 206, 190));
        using var paint = new SkiaSharp.SKPaint { IsAntialias = true, Color = new SkiaSharp.SKColor(70, 78, 66) };
        if (closeUp) { var rng = new Random(7); for (int i = 0; i < 260; i++) canvas.DrawOval(rng.Next(480), rng.Next(320), 5 + rng.Next(6), 3 + rng.Next(4), paint); }
        else { canvas.DrawRoundRect(170, 70, 140, 200, 18, 18, paint); canvas.DrawRect(215, 40, 50, 40, paint); }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        return image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85).ToArray();
    }

    /// <summary>The window being shot: its view models tell whether a background run is still out.</summary>
    static ShellViewModel? _watched;
    static readonly System.Reflection.FieldInfo? _zoneTimer = typeof(Ogive.Features.Canvas.CanvasViewModel).GetField("_zoneTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static readonly System.Reflection.FieldInfo? _ladderTimer = typeof(ShellViewModel).GetField("_ladderTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    /// <summary>True while anything a scene waits for is still going: pool work, a task a view model exposes, or one of
    /// the debounce timers (zones 140 ms, ladder 160 ms) that is armed.</summary>
    static bool Busy()
    {
        ThreadPool.GetMaxThreads(out int maxWorkers, out _);
        ThreadPool.GetAvailableThreads(out int freeWorkers, out _);
        if (ThreadPool.PendingWorkItemCount > 0 || freeWorkers < maxWorkers) return true;
        if (_watched is not { } s) return false;
        if (!s.Canvas.Sensing.IsCompleted || !s.Canvas.SensingPair.IsCompleted || !s.Canvas.Explaining.IsCompleted
            || !s.CardExtra.Previewing.IsCompleted || !s.Bnp1List.Listing.IsCompleted || !s.Ladder.Running.IsCompleted || s.Calib.Computing) return true;
        return (_zoneTimer?.GetValue(s.Canvas) as Avalonia.Threading.DispatcherTimer)?.IsEnabled == true
            || (_ladderTimer?.GetValue(s) as Avalonia.Threading.DispatcherTimer)?.IsEnabled == true;
    }

    /// <summary>Pumps the dispatcher for at most <paramref name="ms"/>, and stops early once nothing is pending and it
    /// has been quiet for 300 ms (longer than the style transitions, 200 ms, and the debounce timers).</summary>
    static void Settle(int ms, bool full = false)
    {
        Dispatcher.UIThread.RunJobs();
        for (int waited = 0, quiet = 0; waited < ms && (full || quiet < 300); waited += 50)   // 50 ms steps, as the fixed wait always took
        {
            Thread.Sleep(50);
            Dispatcher.UIThread.RunJobs();
            quiet = Busy() ? 0 : quiet + 50;
        }
    }

    static void Save(Window win, string name, bool keepToast = false)
    {
        if (!keepToast && win.DataContext is ShellViewModel shell) shell.ToastOpen = false;
        Dispatcher.UIThread.RunJobs();
        Names(win, name);
        if (_fit) { Fit(win, name); return; }
        using var frame = win.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
        frame.Save(Path.Combine(_out, name + ".png"));
        Console.WriteLine(name);
        if (_popupsAt > 0 && Ogive.SelfTest.FitAudit.HasPopup(win)) SavePopupAt(win, name);
    }

    /// <summary>The open pop-up as a 1080p screen at a high display scale shows it: the window in that screen's work
    /// area (768×412 at 250 %, drawn smaller), at that scale; saved as <c>{name}-at-{scale}.png</c>.</summary>
    static void SavePopupAt(Window win, string name)
    {
        var (width, height, minW, minH) = (win.Width, win.Height, win.MinWidth, win.MinHeight);
        try
        {
            (win.MinWidth, win.MinHeight) = (768, 412);
            (win.Width, win.Height) = (768, 412);
            win.SetRenderScaling(_popupsAt);
            Settle(200);
            win.UpdateLayout();
            using var frame = win.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
            frame.Save(Path.Combine(_out, $"{name}-at-{_popupsAt * 100:0}.png"));
        }
        finally
        {
            win.SetRenderScaling(1.0);
            (win.Width, win.Height, win.MinWidth, win.MinHeight) = (width, height, minW, minH);
            Settle(100);
            win.UpdateLayout();
        }
    }

    /// <summary>The app icon, drawn from the same paths as the in-app mark: PNGs for every size, a Windows .ico
    /// (PNG entries), and on a Mac an .icns via iconutil.</summary>
    static void Icon(string root)
    {
        string assets = Path.Combine(root, "src", "Ogive", "Assets"), packaging = Path.Combine(root, "packaging");
        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(packaging);
        byte[] Png(int size)
        {
            var art = new AppIconArt { Width = size, Height = size };
            art.Measure(new Size(size, size));
            art.Arrange(new Rect(0, 0, size, size));
            using var bmp = new RenderTargetBitmap(new PixelSize(size, size));
            bmp.Render(art);
            using var ms = new MemoryStream();
            bmp.Save(ms);
            return ms.ToArray();
        }
        File.WriteAllBytes(Path.Combine(assets, "Ogive.png"), Png(256));
        File.WriteAllBytes(Path.Combine(_out, "app-icon.png"), Png(512));

        // .ico with PNG entries
        int[] sizes = [16, 24, 32, 48, 64, 128, 256];
        var pngs = sizes.Select(Png).ToArray();
        using (var ico = new BinaryWriter(File.Create(Path.Combine(assets, "Ogive.ico"))))
        {
            ico.Write((ushort)0); ico.Write((ushort)1); ico.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); ico.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                ico.Write((byte)0); ico.Write((byte)0); ico.Write((ushort)1); ico.Write((ushort)32);
                ico.Write(pngs[i].Length); ico.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) ico.Write(p);
        }

        if (!OperatingSystem.IsMacOS()) return;
        string set = Path.Combine(Path.GetTempPath(), "Ogive-" + Guid.NewGuid().ToString("N")[..8] + ".iconset");
        Directory.CreateDirectory(set);
        foreach (int s in new[] { 16, 32, 128, 256, 512 })
        {
            File.WriteAllBytes(Path.Combine(set, $"icon_{s}x{s}.png"), Png(s));
            File.WriteAllBytes(Path.Combine(set, $"icon_{s}x{s}@2x.png"), Png(s * 2));
        }
        try
        {
            using var p = System.Diagnostics.Process.Start("iconutil", ["-c", "icns", set, "-o", Path.Combine(packaging, "Ogive.icns")]);
            p.WaitForExit();
        }
        catch (System.ComponentModel.Win32Exception) { }
        Directory.Delete(set, true);
    }

    static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) return dir.FullName;
        return Directory.GetCurrentDirectory();
    }
}

/// <summary>Ogive's app icon: an ogive-profile bullet in brass on a dark rounded tile. The tile's light
/// edge keeps the shape readable on dark and on light taskbars; at 32 px and below the bullet is drawn larger and
/// plainer (no groove, no highlight) so it holds at 16 px.</summary>
sealed class AppIconArt : Control
{
    /// <summary>The bullet in a 100 x 100 box, nose up: a tangent ogive (the curve meets the body at a vertical
    /// tangent) on a straight body with a flat base. Small: wider and taller.</summary>
    static Geometry Bullet(bool small) => Geometry.Parse(small
        ? "M50,4 C59,19 73,37 73,57 L73,94 L27,94 L27,57 C27,37 41,19 50,4 Z"
        : "M50,6 C57,20 69,37 69,57 L69,90 L31,90 L31,57 C31,37 43,20 50,6 Z");

    public override void Render(DrawingContext ctx)
    {
        double s = Bounds.Width;
        bool small = s <= 32;
        var p = Palette.Dark;
        double inset = small ? s * 0.04 : s * 0.085, side = s - 2 * inset, r = side * 0.225;
        var tile = new Rect(inset, inset, side, side);
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#232831"), 0), new GradientStop(Color.Parse("#0B0D10"), 1) },
        };
        ctx.DrawRectangle(fill, new Pen(Palette.Brush(Color.Parse(small ? "#5A6270" : "#3A414D")), Math.Max(1, s / 256)), tile, r, r);
        double k = side / 100 * (small ? 0.86 : 0.76), ox = inset + (side - 100 * k) / 2, oy = inset + (side - 100 * k) / 2;
        using (ctx.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(ox, oy)))
        {
            var bullet = Bullet(small);
            ctx.DrawGeometry(Palette.Brush(p.Accent), null, bullet);
            if (small) return;
            // a light edge down the left side, a groove (cannelure) near the base, a darker base band
            ctx.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#FFD08A")), 2.4, lineCap: PenLineCap.Round), Geometry.Parse("M39,58 L39,80"));
            ctx.DrawGeometry(null, new Pen(Palette.Brush(Color.Parse("#7A4A08")), 2.2, lineCap: PenLineCap.Round), Geometry.Parse("M31,70 L69,70"));
            ctx.DrawGeometry(Palette.Brush(Color.Parse("#B97A1C")), null, Geometry.Parse("M31,85 L69,85 L69,90 L31,90 Z"));
        }
    }
}
