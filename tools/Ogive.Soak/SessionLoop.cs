using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Soak;

/// <summary>One long-lived shell, driven through the session a handloader has over and over: open
/// loads, single shots and a ladder, a test plan and a range day, Monte Carlo (Spreads), the Explorer, Downrange, rifle
/// and barrel edits with the barrel log, a workup with pressure-sign logs, a range-mode session with shots entered, a
/// crash mid-string and its recovery, chronograph imports, a bundle out and in, a backup made and restored and a History
/// restore. Every loop ends with the tabs closed and the data and Loads folders put back as they were when the loop
/// began (as a restore does: the side files are marked replaced, so open books read them again), so the files stay the
/// same size and anything that still grows is the process's own. How the app copes with a year of data is the
/// year-of-use tests' business (tests/Ogive.Tests/YearOfUseTests.cs).
/// The loop also runs Batch, Cases, Manual check and Make it yours, and keeps loop 1's results as
/// text (the single shot, the ladder, the seeded Monte Carlo, the Batch CSV, Manual check's rows): every later loop must
/// give them to the byte, or the soak stops.
/// The Batch step answers Delete recipe's question, and the loop also opens the late sheets
/// (Bullets, Suppressor, Checklists, Insights, Season, Find, Traces and Profiles) on seeded data of their own, each held to
/// loop 1's text (SessionLoop.Late.cs).</summary>
public sealed partial class SessionLoop : IDisposable
{
    readonly string _scratch, _data, _loads, _baseline, _drop;
    readonly ShellViewModel _shell;
    readonly SoakHost _host;
    readonly string[] _paths;
    readonly Dictionary<string, double> _steps = [];
    /// <summary>Loop 1's results as text, by name; later loops must match them to the byte.</summary>
    readonly Dictionary<string, string> _first = [];
    int _loop;

    public IReadOnlyDictionary<string, double> LastSteps => _steps;
    public string DataFolder => _data;

    public SessionLoop(string scratch, string gmpRoot)
    {
        _scratch = scratch;
        _data = Path.Combine(scratch, "data");
        _loads = Path.Combine(scratch, "Loads");
        _baseline = Path.Combine(scratch, "baseline");
        _drop = Path.Combine(scratch, "files");
        foreach (var d in new[] { _data, _loads, _drop }) Directory.CreateDirectory(d);
        var examples = new (string File, string Name)[]
        {
            ("003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload", "284 Shehane 180 RL16"),
            ("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload", "30-06 168 IMR 4166"),
            ("000 6.5 CM 144 H4350.grtload", "6.5 CM 144 H4350"),
        };
        _paths = examples.Select(e =>
        {
            string to = Path.Combine(_loads, e.Name + ".grtload");
            ScratchFiles.CopyFile(Path.Combine(gmpRoot, "validation", "loads", e.File), to);
            return to;
        }).ToArray();
        File.WriteAllText(Path.Combine(_drop, "Caldwell 1.csv"), Caldwell);
        File.WriteAllText(Path.Combine(_drop, "MagnetoSpeed 1.csv"), MagnetoSpeed);

        var prefs = Prefs.Load();
        prefs.VerifyNotice = false;   // An unattended loop has nobody to answer the note
        _shell = new ShellViewModel(prefs, Database.Open(Environment.GetEnvironmentVariable("OGIVE_DB"), AppContext.BaseDirectory), _loads);
        _host = new SoakHost(_drop, _loads);
        _shell.Host = _host;
        _watched = _shell;
        LibraryFound = _shell.Db.Available;
        SeedLate(gmpRoot);
        Settle(2000);
    }

    public bool LibraryFound { get; }

    /// <summary>Runs one loop; the first call also takes the folders' starting copy that every loop goes back to.</summary>
    public void Run()
    {
        _loop++;
        _steps.Clear();
        if (_loop == 1) Snapshot();
        var shell = _shell;

        Step("open loads", () =>
        {
            var opened = new List<string>();
            foreach (var p in _paths)
            {
                bool ok = shell.OpenPath(p);
                opened.Add($"  {Path.GetFileName(p)}: OpenPath {(ok ? "true" : "false")}{(OpenError(shell) is { } e ? $", {e.GetType().Name}: {e.Message}" : "")}");
            }
            Settle(1000);
            if (shell.Tabs.Count != _paths.Length)   // Say why, not only how many
                throw new SoakFailure($"check failed: {_paths.Length} tabs open, {shell.Tabs.Count} seen\n" + OpenReport(shell, opened));
            shell.Activate(shell.Tabs[0]);
            Settle(500);
        });
        var session = shell.Session!;

        Step("single shots", () =>
        {
            double kg = session.GetBase(Fields.Charge);
            for (int i = 1; i <= 4; i++)
            {
                using (session.UndoStep()) session.SetBase(Fields.Charge, kg * (1 + 0.004 * i));
                Settle(400);
            }
            using (session.UndoStep()) session.SetBase(Fields.SeatingDepth, session.GetBase(Fields.SeatingDepth) * 1.02);
            Settle(400);
            var sim = session.RunNow();
            Check(sim.HasNumbers, "the single shot has numbers");
            Same("the single shot", Digest(sim.Result));
            for (int i = 0; i < 5; i++) session.Undo();
            Settle(400);
            Check(Math.Abs(session.GetBase(Fields.Charge) - kg) < 1e-12, "undo puts the charge back");
        });

        Step("ladder", () =>
        {
            shell.Page = Page.Ladder;
            Settle(200);
            Until(() => shell.Ladder.Running.IsCompleted && !Busy(), 60_000);
            shell.Ladder.Axis = LadderAxis.SeatingDepth;
            Settle(200);
            Until(() => shell.Ladder.Running.IsCompleted && !Busy(), 60_000);
            shell.Ladder.Axis = LadderAxis.Charge;
            Settle(200);
            Until(() => shell.Ladder.Running.IsCompleted && !Busy(), 60_000);
            Check(shell.Ladder.HasRows, "the ladder has steps");
            Same("the ladder", string.Join("\n", shell.Ladder.Rows.Select(r => $"{r.Spoken}|{r.GordonVelocity}|{r.GordonPressure}|{r.GordonPercent}")));
            shell.Page = Page.Canvas;
            Settle(300);
        });

        var link = LoadLinks.For(session) ?? throw new SoakFailure("the open load has no link");

        Step("test plan", () =>
        {
            shell.OpenPlan();
            shell.Plan.NewPlan();
            Check(shell.Plan.HasSelected, "a new plan");
            double kg = session.GetBase(Fields.Charge);
            shell.Plan.UseTyped();
            shell.Plan.Name = $"Soak ladder {_loop}";
            shell.Plan.ChargesText = string.Join("  ", Enumerable.Range(0, 5).Select(i => Format.Charge(kg * (0.97 + 0.01 * i), shell.Units)));
            shell.Plan.ShotsText = "3";
            shell.Plan.SeedText = "4242";
            shell.Plan.Commit();
            shell.Plan.Randomise();
            Until(shell.Plan.Previewing, "the plan preview");
            Settle(200);
            shell.Plan.Close();
        });

        string dayId = "soak-day-" + _loop.ToString(CultureInfo.InvariantCulture);
        Step("range day", () =>
        {
            RangeDays.Open(new SideStore()).Change(f => f.Days.Add(new RangeDay
            {
                Id = dayId, Date = "2026-12-06", Place = "Club range, 300 m", AirTempC = 4.5, PressurePa = 84200, HumidityPct = 62,
                WindSpeedMs = 3.1, WindFromDeg = 270, AmmoTemp = RangeDay.Measured, AmmoTempC = 6, Notes = "Soak day.", Load = link,
                Plan = shell.Plan.SelectedId,
            }));
            shell.Conditions.RunWork = work => Task.FromResult(work());
            shell.OpenConditions();
            Until(shell.Conditions.Run(), "the range day run");
            Settle(200);
            shell.Conditions.Close();
        });

        Step("monte carlo", () =>
        {
            Spreads.Open(new SideStore()).Change(f =>
            {
                var l = Spreads.For(f, link, () => 4242);
                l.Charge = new() { On = true, Sd = 0.1 * 64.79891e-6 };
                l.CaseVolume = new() { On = true, Sd = 0.015e-6 };
                l.Seating = new() { On = true, Sd = 0.05e-3 };
                l.Temperature = new() { On = true, Sd = 3 };
                l.Samples = 500;
                l.Seed = 4242;
                l.Day = dayId;
            });
            shell.Spreads.RunWork = work => Task.FromResult(work());
            shell.OpenSpreads();
            Until(shell.Spreads.Run(), "the Monte Carlo run");
            Check(shell.Spreads.Result is not null, "the Monte Carlo run has a result");
            Same("the seeded Monte Carlo", Digest(shell.Spreads.Result!));
            shell.Spreads.ChooseTab(shell.Spreads.Tabs[1]);
            Settle(200);
            shell.Spreads.Budget.RunWork = work => Task.FromResult(work());
            Until(shell.Spreads.Budget.Run(), "the tolerance budget");
            shell.Spreads.ChooseTab(shell.Spreads.Tabs[2]);
            Settle(200);
            shell.Spreads.ChooseTab(shell.Spreads.Tabs[0]);
            shell.Spreads.Close();
        });

        Step("explorer", () =>
        {
            shell.OpenExplorer();
            var all = shell.Explorer.PowderRows;
            shell.Explorer.PowderRows = () => all().Take(8).ToList();
            shell.Explorer.RunWork = work => Task.FromResult(work());
            Until(shell.Explorer.Run(), "the powder finder");
            shell.Explorer.SeekWork = work => Task.FromResult(work());
            shell.Explorer.ChooseTab(shell.Explorer.Tabs[1]);
            double ownV = Simulation.Run(session.Doc.Snapshot(), session.Settings).Result.MuzzleVelocity;
            shell.Explorer.SeekVelocity();
            shell.Explorer.SeekTargetText = Math.Round(shell.Units.Result(Grt.Core.Quantity.Velocity).FromBase(ownV * 0.98)).ToString(Loc.Culture);
            Until(shell.Explorer.FindCharge(), "the charge seek");
            Until(shell.Explorer.FindSeating(), "the seating seek");
            var trade = shell.Explorer.Tradeoff;
            shell.Explorer.ChooseTab(shell.Explorer.Tabs[2]);
            foreach (var pick in trade.FinderPicks.Take(2).ToList()) trade.AddLine(TradeLine.Of(pick.Powder), quiet: true);
            trade.UseLadder = false;
            trade.RunWork = work => Task.FromResult(work());
            Until(trade.RunTradeoff(), "the trade-off");
            Settle(200);
            shell.Explorer.ChooseTab(shell.Explorer.Tabs[0]);
            shell.Explorer.PowderRows = all;
            shell.Explorer.Close();
        });

        Step("downrange", () =>
        {
            shell.Downrange.RunWork = work => Task.FromResult(work());
            shell.OpenDownrange();
            if (shell.Downrange.DayChoices.FirstOrDefault(c => c.Id == dayId) is { } day) shell.Downrange.ChooseDay(day);
            Settle(300);
            Until(shell.Downrange.RunSpread(), "the downrange spread");
            Settle(200);
            shell.Downrange.Close();
        });

        Step("batch", () =>
        {
            shell.Activate(shell.Tabs.First(t => t.Session == session));
            var b = shell.Batch;
            shell.OpenBatch();
            Check(b.IsOpen, "Batch opens");
            double grains = session.GetBase(Fields.Charge) / Grain;
            string rows = "charge [gr]\n" + string.Join("\n", Enumerable.Range(0, 50).Select(i => (grains * (0.95 + 0.002 * i)).ToString("0.00", CultureInfo.InvariantCulture)));
            b.VariationsText = rows;
            Check(!b.VariationsBad, "the 50 variations read");
            Until(b.Run(), "the Batch run");
            Check(b.Table?.Rows.Count == 50, $"Batch ran 50 rows ({b.Table?.Rows.Count} seen)");
            string table = b.Csv() ?? "";
            Same("the Batch CSV", table);
            b.RecipeName = "Soak recipe";
            b.SaveRecipe();
            Check(b.RecipeNames.Contains("Soak recipe"), "the recipe was saved");
            b.VariationsText = "";
            b.RecipePick = null;   // saving picked it: picked again, it is read back
            b.RecipePick = "Soak recipe";
            Check(b.VariationsText == rows, "the recipe was used");
            Answering(b.DeleteRecipe(), "primary", "the recipe delete");   // Since 4.0 it asks first
            Check(!b.RecipeNames.Contains("Soak recipe"), "the recipe was deleted");
            // the recipe's rows, typed again, left the table out of date: it is run again before it is written
            Until(b.Run(), "the Batch run after the recipe");
            Check(b.CanExport, "the Batch table is up to date");
            Check(b.Csv() == table, "the Batch run again gave the same table");
            _host.SaveAs = Path.Combine(_drop, "soak batch.csv");
            if (File.Exists(_host.SaveAs)) File.Delete(_host.SaveAs);
            Until(b.ExportCsv(), "the Batch CSV export");
            Until(b.Writing, "the Batch CSV write");
            Check(File.Exists(_host.SaveAs), "the Batch CSV was written");
            _host.SaveAs = "";
            b.Close();
        });

        Step("cases", () =>
        {
            var store = new SideStore();
            Check(BrassLots.Open(store).Change(f =>
            {
                if (!f.Lots.Any(l => l.Id == "soak-lot")) f.Lots.Add(new BrassLot { Id = "soak-lot", Name = "Soak brass", Cartridge = "Soak" });
            }), "the brass lot was written");
            SideStore.Replaced(store.PathOf(BrassLots.Name));   // the shell's own book reads it again
            // weigh a set of ten in the Pcd assistant and keep it in the lot (MADE-UP WEIGHTS, never a load's)
            var pcd = shell.AssistPcd;
            pcd.Open(session, shell.Units);
            pcd.Lot = pcd.Lots.FirstOrDefault(l => l.Id == "soak-lot");
            Check(pcd.Lot != null, "the Pcd assistant lists the lot");
            var mass = Format.ChargeUnit(shell.Units);
            string Box(double gr) => mass.FromBase(gr * Grain).ToString("0.000", Loc.Culture);
            for (int i = 0; i < 10; i++)
                (pcd.Cases[i].EmptyText, pcd.Cases[i].PowderFilledText, pcd.Cases[i].WaterFilledText) = (Box(180 + 0.07 * i), Box(225 + 0.05 * i), Box(232 + 0.11 * i));
            Check(pcd.KeepInLot(), "the weights were kept in the lot");
            foreach (var row in pcd.Cases) (row.EmptyText, row.PowderFilledText, row.WaterFilledText) = ("", "", "");
            Check(pcd.CanFill, "a kept set can fill the boxes");
            pcd.FillFromLot();
            Check(pcd.Result != null, "the filled boxes give a Pcd");
            pcd.Close();
            // sort them, add a log entry and undo it
            shell.OpenCases("soak-lot");
            var c = shell.Cases;
            Check(c.IsOpen && c.Cases.Count == 10, $"Cases shows the ten cases ({c.Cases.Count} seen)");
            c.ChoosePart(c.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Sorting));
            Check(c.HasSorted && c.Bins.Count > 0, "the cases sort into bins");
            c.ChoosePart(c.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Logs));
            int logs = c.Measures.Count;
            c.NewCase = "3";
            c.NewValues = (0.04 * (c.LengthUnit == "mm" ? 1 : 1 / 25.4)).ToString("0.0000", Loc.Culture);
            c.AddMeasure();
            Check(c.Measures.Count == logs + 1, "the log entry was added");
            c.Undo();
            Check(c.Measures.Count == logs, "undo took the log entry away");
            c.Close();
        });

        Step("manual check", () =>
        {
            shell.Activate(shell.Tabs.First(t => t.Session == session));
            var m = shell.Manual;
            shell.OpenManual();
            Until(() => m.IsOpen, 60_000);
            Check(m.IsOpen, "Manual check opens");
            Until(m.Checking, "the first check");
            double kg = session.GetBase(Fields.Charge);
            var velocity = shell.Units.Result(Grt.Core.Quantity.Velocity);
            m.SourceText = "Soak manual, p. 1";
            m.ChargeText = Format.Editable(Format.Charge(kg * 0.98, shell.Units));
            m.VelocityText = Math.Round(velocity.FromBase(800)).ToString(Loc.Culture);
            m.SaveRow();
            Until(m.Checking, "the check after adding");
            Check(m.Lines.Count == 1, $"the row was added ({m.Lines.Count} seen, {m.FormNote})");
            m.EditRow(m.Lines[0]);
            m.VelocityText = Math.Round(velocity.FromBase(810)).ToString(Loc.Culture);
            m.SaveRow();
            Until(m.Checking, "the check after editing");
            Check(m.Lines.Count == 1, "the row was saved");
            Same("Manual check's rows", string.Join("\n", m.Lines.Select(l => string.Join("|", l.Cells))));
            m.UseAllLoadsCommand.Execute(null);
            Until(m.Checking, "All loads");
            Check(m.AllLoads && m.Lines.Count >= 1, "All loads shows the row");
            m.UseThisLoadCommand.Execute(null);
            Until(m.Checking, "back to this load");
            m.DeleteRow(m.Lines[0]);
            Until(m.Checking, "the check after deleting");
            Check(m.Lines.Count == 0, "the row was deleted");
            Answering(m.TryClose(), "secondary", "closing Manual check");
            Check(!m.IsOpen, "Manual check closed");
        });

        Step("make it yours", () =>
        {
            shell.OpenYours();
            var y = shell.Yours;
            Check(y.IsOpen, "Make it yours opens");
            double scale = shell.TextScale;
            y.BiggerCommand.Execute(null);
            Check(shell.TextScale > scale, "the text got bigger");
            double bigger = shell.TextScale;
            y.LayoutName = "Soak layout";
            y.KeepTextSize = true;
            y.SaveLayout();
            var layout = y.Layouts.FirstOrDefault(l => l.Name == "Soak layout");
            Check(layout != null, "the layout was saved");
            y.ResetScaleCommand.Execute(null);
            layout!.UseCommand.Execute(null);
            Check(Math.Abs(shell.TextScale - bigger) < 1e-9, "using the layout put its text size back");
            layout.DeleteCommand.Execute(null);
            Check(y.Layouts.All(l => l.Name != "Soak layout"), "the layout was deleted");
            shell.SetTextScale(scale);
            int stars = shell.Prefs.FavPowders.Count;
            shell.ToggleLoadFavourite("propellant");
            Check(shell.Prefs.FavPowders.Count == stars + 1, "the powder was starred");
            shell.ToggleLoadFavourite("propellant");
            Check(shell.Prefs.FavPowders.Count == stars, "the star was taken away");
            // move the search box's key to the load card, then every key back
            var chord = shell.Keys.Keys("palette")[0];
            var card = y.KeyRows.First(r => r.Command.Id == "card");
            card.ChangeCommand.Execute(null);
            Check(y.CaptureKey(chord.Key, true, chord.Shift, chord.Alt), "the key was taken");
            Check(shell.Keys.Keys("card").Contains(chord) && !shell.Keys.Keys("palette").Contains(chord), "the key moved");
            Answering(y.ResetAllKeysCommand.ExecuteAsync(null), "primary", "all keys back");
            Check(shell.Prefs.KeyOverrides.Count == 0 && shell.Keys.Keys("palette").Contains(chord), "every key is back");
            y.Close();
        });

        Step("rifles", () =>
        {
            shell.OpenRifles();
            var r = shell.Rifles;
            r.NewRifle();
            r.NotesText = "Soak rifle. " + new string('x', 400);
            r.Commit();
            r.NewBarrel();
            string today = EntryDates.Show("2026-12-06", Loc.Culture);
            foreach (var (kind, amount) in new[] { (BarrelEvent.Fired, "40"), (BarrelEvent.Cleaned, ""), (BarrelEvent.Fired, "60"), (BarrelEvent.Cleaned, "") })
            {
                r.PickKind(kind);
                r.NewDate = today;
                r.NewAmount = amount;
                r.NewNote = "soak";
                r.AddEvent();
            }
            r.UseForOpenLoad();
            r.AirFromRangeDay();
            Settle(300);
            r.Undo();
            r.Redo();
            r.Close();
            Check(Rifles.Open(new SideStore()).Data.Rifles.Count > 0, "the rifle was written");
        });

        string workupId = "";
        Step("workup", () =>
        {
            var wu = shell.Workup;
            wu.RunWork = work => Task.FromResult(work());
            shell.OpenWorkup();
            wu.NewWorkup();
            Check(wu.HasWorkup && wu.Rows.Count >= 3, "a workup with steps from the plan");
            wu.NameText = $"Soak workup {_loop}";
            wu.Commit();
            var velUnit = shell.Units.Result(Grt.Core.Quantity.Velocity);
            for (int i = 0; i < 3; i++)
            {
                wu.LogShots(wu.Rows[i]);
                for (int n = 0; n < 3; n++) wu.AddShot();
                double shown = Math.Round(velUnit.FromBase(820 + 10 * i));
                for (int n = 0; n < 3; n++) wu.Shots[n].VelocityText = (shown + n * 4 - 4).ToString(Loc.Culture);
                wu.Commit();
                if (i == 1) wu.Shots[2].PrimerIndex = Signs.PrimerLevel(Signs.Flattened);
                if (i == 2) { wu.Shots[1].Ejector = true; wu.Shots[2].BoltIndex = Signs.BoltLevel(Signs.Sticky); }
                wu.Commit();
            }
            wu.Pick(wu.Rows[1]);
            Settle(300);
            workupId = Workups.Open(new SideStore()).Data.Workups.Last().Id;
        });

        Step("range mode", () =>
        {
            shell.Workup.OpenRangeMode();
            var rm = shell.RangeMode;
            Check(rm.IsOpen, "range mode opens on the workup");
            if (rm.Strings.Count > 3) rm.Pick(rm.Strings[3]);
            foreach (int v in new[] { 2712, 2719, 2708 })
            {
                foreach (char c in v.ToString(CultureInfo.InvariantCulture)) rm.Key(c.ToString());
                rm.Enter();
            }
            rm.TapBolt(Signs.Sticky);
            rm.UndoShot();
            foreach (char c in "2715") rm.Key(c.ToString());
            rm.Enter();
            rm.Save();
            rm.ToggleSunlight();
            rm.ToggleSunlight();
            rm.Close();
            Settle(200);
            shell.Workup.Close();
        });

        Step("crash and recovery", () =>
        {
            int before = StoredShots(workupId);
            // a second range mode on the same workup, as a run that the power cut ends mid-string: its shots are only in
            // the journal, and it is dropped without closing (nothing lands)
            var lost = new Ogive.Features.RangeMode.RangeModeViewModel
            {
                Book = shell.Workup.Book, Store = () => shell.Workup.Store(),
            };
            Check(lost.Open(workupId, shell.Units), "range mode opens for the crash");
            foreach (int v in new[] { 2701, 2704 })
            {
                foreach (char c in v.ToString(CultureInfo.InvariantCulture)) lost.Key(c.ToString());
                lost.Enter();
            }
            Check(lost.PendingCount == 2, "two shots pending in the journal");
            Check(StoredShots(workupId) == before, "nothing landed before the crash");
            if (_loop % 2 == 1)
            {
                // recovered by the Workup sheet: it lands every journal as it opens
                shell.OpenWorkup();
                Settle(200);
                shell.Workup.Close();
            }
            else
            {
                // recovered by range mode itself: it takes the shots up again, still not saved, and lands them on close
                Check(shell.OpenRangeMode(workupId), "range mode opens after the crash");
                Check(shell.RangeMode.PendingCount == 2, "range mode took up the two shots");
                shell.RangeMode.Close();
                Settle(200);
                shell.Workup.Close();
            }
            Check(StoredShots(workupId) == before + 2, $"the two shots landed once ({StoredShots(workupId) - before} seen)");
            Check(!File.Exists(RangeJournal.PathOf(new SideStore(), workupId)), "the journal is gone");
        });

        Step("chrono import", () =>
        {
            foreach (var (device, file) in new[] { (Grt.Core.Import.ImportDevice.Caldwell, "Caldwell 1.csv"), (Grt.Core.Import.ImportDevice.MagnetoSpeed, "MagnetoSpeed 1.csv") })
            {
                int sheets = Measurements.Sheets(session.Doc).Count;
                shell.Imports.Open(session, shell.Units, shell.Measure.CurrentSheetId, device, [Path.Combine(_drop, file)]);
                Until(shell.Imports.Reading, "the import read");
                Settle(100);
                Check(shell.Imports.CanAdd, $"the {device} file can be added");
                shell.Imports.Add();
                Settle(200);
                Check(Measurements.Sheets(session.Doc).Count >= sheets, "the import is in the load");
            }
            shell.Page = Page.Measured;
            Settle(300);
            shell.Spreads.Measured.RunWork = work => Task.FromResult(work());
            shell.OpenSpreads();
            Until(shell.Spreads.Measured.Compare(), "predicted and measured");
            shell.Spreads.Close();
            shell.Page = Page.Canvas;
            Settle(200);
        });

        Step("save and history", () =>
        {
            double kg = session.GetBase(Fields.Charge);
            session.SetBase(Fields.Charge, kg * 1.01);
            shell.SaveCommand.Execute(null);
            Settle(200);
            session.SetBase(Fields.Charge, kg);
            shell.SaveCommand.Execute(null);
            Settle(200);
            Check(!session.Changed, "the load is saved");
            var yd = shell.YourData;
            shell.OpenYourData(Ogive.Features.YourData.YourDataViewModel.HistoryTab);
            Until(() => yd.Versions.Count >= 2, 10_000);
            Check(yd.Versions.Count >= 2, "the load has versions");
            yd.DiffFrom = yd.Versions[1];
            Settle(200);
            Check(yd.DiffLines.Count > 0, "the diff shows the charge");
            yd.RunCompare = work => Task.FromResult(work());
            yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.CompareTab));
            while (yd.Slots.Count < 3) yd.AddSlotCommand.Execute(null);
            for (int i = 0; i < yd.Slots.Count && i < yd.CompareSources.Count; i++) yd.Slots[i].Source = yd.CompareSources[i];
            Until(yd.Compare(), "the compare");
            // History restore: the version before the last save, after its question
            yd.ChooseTab(yd.Tabs.First(t => t.Id == Ogive.Features.YourData.YourDataViewModel.HistoryTab));
            Settle(100);
            int versions = yd.Versions.Count;
            Answering(yd.Restore(yd.Versions[1]), "primary", "the History restore");
            // the restore waits for the saves' versions, written off the screen's thread: on a busy machine
            // that takes longer than a fixed wait (a soak stopped here at a load average of 20)
            Until(() => yd.Versions.Count == versions + 1, 10_000);
            Check(yd.Versions.Count == versions + 1, "the restore is kept as a version");
            yd.Close();
        });

        Step("bundle out and in", () =>
        {
            var yd = shell.YourData;
            shell.Activate(shell.Tabs.First(t => t.Session == session));
            shell.OpenYourData(Ogive.Features.YourData.YourDataViewModel.BundlesTab);
            _host.SaveAs = Path.Combine(_drop, "soak" + Bundles.Extension);
            if (File.Exists(_host.SaveAs)) File.Delete(_host.SaveAs);
            Answering(yd.ExportBundle(), "primary", "the bundle export");
            Check(File.Exists(_host.SaveAs), "the bundle was written");
            _host.OpenFile = _host.SaveAs;
            int tabs = shell.Tabs.Count;
            // keep both on odd loops (a new file beside it), replace on even ones (the open tab reads the file again)
            Answering(yd.ImportBundle(), _loop % 2 == 1 ? "primary" : "secondary", "the bundle import");
            Settle(300);
            Check(_loop % 2 == 1 ? shell.Tabs.Count == tabs + 1 : shell.Tabs.Count == tabs, "the imported load is open");
            yd.Close();
        });

        Step("backups", () =>
        {
            var yd = shell.YourData;
            shell.OpenYourData(Ogive.Features.YourData.YourDataViewModel.BackupsTab);
            Settle(100);
            int count = Backups.List(new SideStore()).Count;
            Until(yd.BackUpNow(), "the backup");
            Settle(100);
            Check(Backups.List(new SideStore()).Count >= Math.Min(count + 1, Backups.DefaultKeep), "a backup was made");
            Check(yd.BackupRows.Count > 0, "the backups are listed");
            Answering(yd.RestoreBackup(yd.BackupRows[0]), "primary", "the backup restore");
            Settle(200);
            yd.Close();
        });

        LateSteps();

        Step("close and reset", () =>
        {
            foreach (var tab in shell.Tabs.ToList()) Answering(shell.CloseTabAsync(tab), "secondary", "closing a tab");
            Settle(300);
            Check(shell.Tabs.Count == 0 && !shell.AnyOverlay, "every tab and sheet closed");
            Restore();
            Settle(200);
        });
    }

    // ── steps, waits and questions ───────────────────────────────────────────────────────────────────────────────

    void Step(string name, Action body)
    {
        var watch = Stopwatch.StartNew();
        try { body(); }
        catch (Exception e) when (e is not SoakFailure) { throw new SoakFailure($"loop {_loop}, {name}: {e.GetType().Name}: {e.Message}", e); }
        _steps[name] = watch.Elapsed.TotalMilliseconds;
    }

    static void Check(bool ok, string what)
    {
        if (!ok) throw new SoakFailure("check failed: " + what);
    }

    const double Grain = 6.479891e-5;

    /// <summary>Loop 1 keeps <paramref name="text"/>; every later loop must give the same text to the byte.</summary>
    void Same(string what, string text)
    {
        if (_loop == 1) { _first[what] = text; return; }
        if (!_first.TryGetValue(what, out var was)) throw new SoakFailure($"{what}: loop 1 kept nothing to compare with");
        if (string.Equals(was, text, StringComparison.Ordinal)) return;
        int at = 0;
        while (at < was.Length && at < text.Length && was[at] == text[at]) at++;
        throw new SoakFailure($"check failed: {what} differs from loop 1 at character {at} (loop 1 {was.Length} characters, now {text.Length})");
    }

    static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>A single shot's numbers as text, every digit kept.</summary>
    static string Digest(Grt.Engine.Result r) => string.Join("|",
        R(r.MaxPressure), R(r.MuzzleVelocity), R(r.MuzzlePressure), R(r.MuzzleEnergy), R(r.MuzzleTime), R(r.MaxVelocity),
        R(r.Efficiency), R(r.LoadRatio), r.Points.Count.ToString(CultureInfo.InvariantCulture), r.PointIdxPmax.ToString(CultureInfo.InvariantCulture));

    /// <summary>A Monte Carlo run as text: its seed and every sample's velocity, pressure and outcome.</summary>
    static string Digest(McResult r) =>
        $"{r.Seed}|{r.Samples}|{R(r.OwnVelocity)}|{R(r.OwnPressure)}|{r.Ran}|{r.Refused}|{r.OutOfRange}\n"
        + string.Join("\n", Enumerable.Range(0, r.Samples).Select(i => $"{R(r.Velocity[i])}|{R(r.Pressure[i])}|{r.Outcome[i]}"));

    /// <summary>Waits for a task a view model hands out, answering its question (when it asks one) with
    /// <paramref name="answer"/>.</summary>
    void Answering(Task task, string answer, string what)
    {
        Until(() => task.IsCompleted || _shell.ConfirmOpen, 60_000);
        if (!task.IsCompleted && _shell.ConfirmOpen) _shell.Answer(answer);
        // a second question (replace a load with changes not saved) goes the same way
        Until(() => task.IsCompleted || _shell.ConfirmOpen, 60_000);
        if (!task.IsCompleted && _shell.ConfirmOpen) _shell.Answer(answer);
        Until(task, what);
    }

    static readonly FieldInfo? _openErrorField = typeof(ShellViewModel).GetField("_openError", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The error the shell kept from its last open (null when it opened, or the file was not a load).</summary>
    static Exception? OpenError(ShellViewModel shell) => _openErrorField?.GetValue(shell) as Exception;

    /// <summary>What the open loads step saw when its loads did not open: what each OpenPath gave, the
    /// files (the loop's and its starting copy), the notice the shell showed, and whether a second try opens them.</summary>
    string OpenReport(ShellViewModel shell, List<string> opened)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine("what OpenPath gave:");
        foreach (var line in opened) text.AppendLine(line);
        text.AppendLine("the loads:");
        text.Append(ScratchFiles.Describe(_paths));
        text.AppendLine("their starting copy:");
        text.Append(ScratchFiles.Describe(_paths.Select(p => Path.Combine(_baseline, "Loads", Path.GetFileName(p)))));
        text.AppendLine($"in the Loads folder: {string.Join(", ", Directory.Exists(_loads) ? Directory.GetFiles(_loads).Select(Path.GetFileName) : ["(no folder)"])}");
        text.AppendLine($"the shell: notice open {shell.ConfirmOpen}, \"{shell.ConfirmTitle}\" \"{shell.ConfirmText}\"; toast \"{shell.Toast}\"; a sheet holds the load {shell.HoldsLoadOrEntry}");
        if (shell.ConfirmOpen) shell.Answer("secondary");
        Settle(2000);
        int before = shell.Tabs.Count;
        foreach (var p in _paths) shell.OpenPath(p, quiet: true);
        text.Append($"a second try, 2 s later: {shell.Tabs.Count - before} of {_paths.Length} opened");
        return text.ToString();
    }

    /// <summary>The soak's --sweep-old-at: removes the scratch files macOS's nightly temp clean would (older than 3 days).</summary>
    public int SweepOld() => ScratchFiles.SweepOlderThan(_scratch, ScratchFiles.TempCleanAge, DateTime.Now);

    static int StoredShots(string workupId) =>
        Workups.Find(Workups.Open(new SideStore()).Data, workupId)?.Strings.Sum(s => s.Shots.Count) ?? -1;

    // ── the folders as the loop began ────────────────────────────────────────────────────────────────────────────

    void Snapshot()
    {
        if (Directory.Exists(_baseline)) Directory.Delete(_baseline, true);
        ScratchFiles.CopyTree(_data, Path.Combine(_baseline, "data"));
        ScratchFiles.CopyTree(_loads, Path.Combine(_baseline, "Loads"));
    }

    void Restore()
    {
        // A side file the loop made is deleted by the mirror; its open book must read it again (as missing)
        var made = Directory.GetFiles(_data, "*.json");
        ScratchFiles.Mirror(Path.Combine(_baseline, "data"), _data);
        foreach (var f in made) SideStore.Replaced(f);
        ScratchFiles.Mirror(Path.Combine(_baseline, "Loads"), _loads);
        foreach (var f in Directory.GetFiles(_data, "*.json")) SideStore.Replaced(f);
        foreach (var f in Directory.GetFiles(Path.Combine(_baseline, "data"), "*.json")) SideStore.Replaced(Path.Combine(_data, Path.GetFileName(f)));
        // The starting copy is only written on loop 1; dated now every loop, a run of more than three days
        // keeps it from the temp folder's clean too (the copies made from it are dated now as they are made)
        ScratchFiles.Touch(_baseline);
    }

    // ── pumping the dispatcher (as tools/Ogive.Shots does) ───────────────────────────────────────────────────────

    static ShellViewModel? _watched;
    static readonly FieldInfo? _zoneTimer = typeof(CanvasViewModel).GetField("_zoneTimer", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? _ladderTimer = typeof(ShellViewModel).GetField("_ladderTimer", BindingFlags.Instance | BindingFlags.NonPublic);

    static bool Busy()
    {
        ThreadPool.GetMaxThreads(out int maxWorkers, out _);
        ThreadPool.GetAvailableThreads(out int freeWorkers, out _);
        if (ThreadPool.PendingWorkItemCount > 0 || freeWorkers < maxWorkers) return true;
        if (_watched is not { } s) return false;
        if (!s.Canvas.Sensing.IsCompleted || !s.Canvas.SensingPair.IsCompleted || !s.Canvas.Explaining.IsCompleted
            || !s.CardExtra.Previewing.IsCompleted || !s.Bnp1List.Listing.IsCompleted || !s.Ladder.Running.IsCompleted || s.Calib.Computing) return true;
        return (_zoneTimer?.GetValue(s.Canvas) as DispatcherTimer)?.IsEnabled == true
            || (_ladderTimer?.GetValue(s) as DispatcherTimer)?.IsEnabled == true;
    }

    /// <summary>Pumps the dispatcher for at most <paramref name="ms"/>, stopping once nothing is pending and it has been
    /// quiet for 150 ms.</summary>
    static void Settle(int ms)
    {
        Dispatcher.UIThread.RunJobs();
        for (int waited = 0, quiet = 0; waited < ms && quiet < 150; waited += 25)
        {
            Thread.Sleep(25);
            Dispatcher.UIThread.RunJobs();
            quiet = Busy() ? 0 : quiet + 25;
        }
    }

    static void Until(Func<bool> done, int ms)
    {
        var watch = Stopwatch.StartNew();
        Dispatcher.UIThread.RunJobs();
        while (!done() && watch.ElapsedMilliseconds < ms)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void Until(Task task, string what, int ms = 120_000)
    {
        Until(() => task.IsCompleted, ms);
        if (!task.IsCompleted) throw new SoakFailure($"{what} did not finish within {ms / 1000} s");
        task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        DisposeLate();
        _shell.Dispose();
        _watched = null;
    }

    // ── made-up chronograph exports (the formats GMP reads) ─────────────────────────

    const string Caldwell = """
        "Caldwell Ballistic Precision Chronograph","Session 1",""
        "#","FPS","Time"
        "1","2750.3","10:01:02"
        "2","2761.0","10:01:40"
        "3","2744.8","10:02:10"
        "4","2757.1","10:02:51"
        "5","2749.6","10:03:30"
        "AVG","2752.6",""
        """;

    const string MagnetoSpeed = """
        Series,Shot,Speed,Units
        1,1,2731.4,ft/s
        1,2,2738.0,ft/s
        1,3,2729.9,ft/s
        1,4,2741.2,ft/s
        1,5,2735.5,ft/s
        """;
}

/// <summary>A check in the loop did not hold, or a step threw: the soak stops there (a soak that goes on past a broken
/// step measures nothing useful).</summary>
public sealed class SoakFailure(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The host the shell asks for files and folders: the soak's own scratch paths, never a dialog.</summary>
sealed class SoakHost(string drop, string loads) : IShellHost
{
    public string SaveAs { get; set; } = "";
    public string OpenFile { get; set; } = "";
    public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(Path.Combine(drop, suggestedName));
    public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(Path.Combine(drop, suggestedName));
    public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
    public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) { }
    public Task CopyTextAsync(string text) => Task.CompletedTask;
    public void ApplyTheme(bool dark) { }
    public void ApplyMotion(bool on) { }
    public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(loads);
    public Task<string?> PickOpenFileAsync(string title, string kind, params string[] extensions) => Task.FromResult<string?>(OpenFile.Length > 0 ? OpenFile : null);
    public Task<string?> PickSaveFileAsync(string title, string suggestedName, params (string Kind, string Extension)[] kinds) =>
        Task.FromResult<string?>(SaveAs.Length > 0 ? SaveAs : Path.Combine(drop, suggestedName));
}
