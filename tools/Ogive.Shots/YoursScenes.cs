using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Shots;

/// <summary>Make it yours: the sheet, the shortcut editor with a key moved, favourites first in
/// the pickers, a canvas laid out another way, and (with <c>--scale=150,200</c>) the app at a larger text size.</summary>
static partial class Program
{
    static void YoursScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        using var shell = Shell(dark, _loads);
        foreach (string load in loads) shell.OpenPath(load);
        var win = Window(shell);
        Settle(400);

        // the load's powder and bullet starred from the search box's actions, a layout kept
        shell.ToggleLoadFavourite("propellant");
        shell.ToggleLoadFavourite("projectile");
        shell.ToastOpen = false;
        shell.Prefs.Layouts.Clear();
        shell.Prefs.Layouts.Add(new ScreenLayout(Loc.T("Yours.SampleLayout"), [ResultTiles.Velocity, ResultTiles.Pressure], [.. CanvasPanels.Order], [CanvasPanels.Charge], false, null));
        shell.SavePrefs();

        shell.OpenYours();
        Settle(300);
        Save(win, $"yours-{tag}");
        var view = win.GetVisualDescendants().OfType<Ogive.Features.Yours.YoursView>().First();
        var body = view.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "Body");
        var keys = view.GetVisualDescendants().OfType<ItemsControl>().First(v => v.Name == "KeyList");
        body.Offset = new Vector(0, Math.Max(0, (keys.TranslatePoint(default, (Visual)body.Content!)?.Y ?? 0) - 120));
        Settle(200);
        // pin's key given to the card: it moves, and the sheet says from where
        var card = shell.Yours.KeyRows.First(r => r.Command.Id == "card");
        card.ChangeCommand.Execute(null);
        shell.Yours.CaptureKey(Key.D, true, false, false);   // pin's key
        Settle(200);
        Save(win, $"yours-keys-{tag}");
        body.Offset = new Vector(0, 100000);
        Settle(200);
        Save(win, $"yours-favourites-{tag}");
        // Reset all keys asks first
        shell.Yours.ResetAllKeysCommand.Execute(null);
        Settle(200);
        Save(win, $"yours-reset-ask-{tag}");
        shell.Answer("cancel");
        Settle(100);
        shell.ResetKeys();
        shell.Yours.Close();

        // favourites first in the pickers
        shell.ShowPalette("propellant");
        Settle(200);
        Save(win, $"palette-favourites-{tag}");
        shell.Palette.Close();

        // the canvas laid out another way: pressure first, the stats beside it, the charge above the charts, the
        // inspector on the right; then without the inspector and the tiles
        shell.Page = Page.Canvas;
        shell.SetCanvasLayout(CanvasLayout.From([ResultTiles.Pressure, ResultTiles.Velocity, ResultTiles.Burnt, ResultTiles.Fill],
            [CanvasPanels.Views, CanvasPanels.Charge, CanvasPanels.Charts, CanvasPanels.Tiles], [], true));
        Settle(400);
        Save(win, $"canvas-yours-layout-{tag}");
        shell.SetCanvasLayout(CanvasLayout.From([ResultTiles.Fill, ResultTiles.Velocity, ResultTiles.Time, ResultTiles.Burnt],
            null, [CanvasPanels.Inspector, CanvasPanels.Charge], false));
        Settle(400);
        Save(win, $"canvas-yours-wide-{tag}");
        // Every result tile GMP lists, the five optional ones included
        shell.SetCanvasLayout(CanvasLayout.From([.. ResultTiles.Offered], null, [], false));
        Settle(400);
        Save(win, $"canvas-yours-tiles-{tag}");
        shell.SetCanvasLayout(CanvasLayout.Today);
        shell.Prefs.FavPowders.Clear();
        shell.Prefs.FavBullets.Clear();
        shell.Prefs.Layouts.Clear();
        shell.SavePrefs();
        win.Close();
    }

    /// <summary><c>--scale=150,200</c>: the pages, the canvas's views and a few sheets at a larger text size, in a window
    /// that gives them the least room they are laid out for (1280 × 720 at that size).</summary>
    static void ScaledScenes(bool dark, string tag, IReadOnlyList<string> loads, IEnumerable<int> percents)
    {
        int width = _width, height = _height;
        foreach (int percent in percents)
        {
            double s = percent / 100.0;
            (_width, _height) = ((int)Math.Round(1280 * s), (int)Math.Round(720 * s));
            using var shell = Shell(dark, _loads);
            shell.SetTextScale(s);
            foreach (string load in loads) shell.OpenPath(load);
            var win = Window(shell);
            Settle(400);
            string at = $"{percent}-{tag}";
            if (Math.Abs(win.DrawnScale - s) > 1e-6) Console.WriteLine($"FIT scale-{at}: drawn at {win.DrawnScale * 100:0} %, not {percent} %");
            Save(win, $"scale-canvas-{at}");
            shell.SetCanvasLayout(CanvasLayout.From([.. ResultTiles.Offered], null, [], false));   // All ten tiles
            Settle(300);
            Save(win, $"scale-canvas-tiles-{at}");
            shell.SetCanvasLayout(CanvasLayout.Today);
            Settle(200);
            foreach (var v in new[] { ResultView.Burn, ResultView.Timing })
            {
                shell.Canvas.View = v;
                Settle(400);
                Save(win, $"scale-{v.ToString().ToLowerInvariant()}-{at}");
            }
            shell.Canvas.View = ResultView.Sense;
            Until(shell.Canvas.Sensing, "the sensitivity");
            Settle(300);
            Save(win, $"scale-sensitivity-{at}");
            shell.Canvas.View = ResultView.Curves;
            foreach (var page in new[] { Page.Ladder, Page.Measured, Page.Library })
            {
                shell.Page = page;
                Settle(500);
                Save(win, $"scale-{page.ToString().ToLowerInvariant()}-{at}");
            }
            shell.Page = Page.Canvas;
            Settle(200);
            shell.OpenYours();
            Settle(300);
            Save(win, $"scale-yours-{at}");
            shell.Yours.Close();
            shell.ShowShortcuts();
            Settle(200);
            Save(win, $"scale-shortcuts-{at}");
            shell.ShortcutsOpen = false;
            shell.ShowPalette("propellant");
            Settle(200);
            Save(win, $"scale-palette-{at}");
            shell.Palette.Close();
            ScaledSheets(shell, win, at);
            shell.AboutOpen = true;
            Settle(150);
            Save(win, $"scale-about-{at}");
            shell.AboutOpen = false;
            shell.SetTextScale(1);
            win.Close();
        }
        (_width, _height) = (width, height);
    }

    /// <summary>The sheets to 28 at the larger size, each with a little made-up data
    /// (MADE-UP TEST VALUES, not from any manual or from the user): Rifles with a barrel, the Workup guide on a plan with
    /// shots logged, range mode, the Explorer, Learn, Batch with a run in the barrel, Cases sorted and Manual check.</summary>
    static void ScaledSheets(ShellViewModel shell, Ogive.Features.Shell.MainWindow win, string at)
    {
        var session = shell.Session!;
        double kg = session.GetBase(Fields.Charge);
        var rifles = Ogive.Core.Store.Rifles.Open(new Ogive.Core.Store.SideStore());
        if (!rifles.Data.Rifles.Any(r => r.Id == "scale-rifle")) rifles.Change(f => f.Rifles.Add(new Ogive.Core.Store.Rifle
        {
            Id = "scale-rifle", Name = "Match rifle",
            Barrels = [new() { Id = "scale-b1", Name = "Bartlein 5R", Fitted = "2026-06-01", LengthM = 0.660, TwistM = 8 * 0.0254,
                Events = [new() { Id = Ogive.Core.Store.Rifles.NewId(), Kind = Ogive.Core.Store.BarrelEvent.Fired, Date = "2026-06-14", Rounds = 60, Note = "Break-in" }] }],
        }));
        Ogive.Core.Store.SideStore.Replaced(rifles.File);   // the shell's own book may be open already: it reads the file again
        shell.OpenRifles();
        shell.Rifles.UseForOpenLoad();
        Settle(300);
        Save(win, $"scale-rifles-{at}");
        shell.Rifles.Close();

        shell.OpenPlan();
        shell.Plan.NewPlan();
        if (shell.Plan.HasSelected)
        {
            shell.Plan.UseTyped();
            shell.Plan.Name = "Ladder";
            shell.Plan.ChargesText = string.Join("  ", Enumerable.Range(0, 4).Select(i => Format.Charge(kg * (0.97 + 0.01 * i), shell.Units)));
            shell.Plan.ShotsText = "3";
            shell.Plan.Commit();
        }
        shell.Plan.Close();
        var wu = shell.Workup;
        wu.RunWork = work => Task.FromResult(work());
        shell.OpenWorkup();
        if (wu.Workups.Count == 0) { wu.NewWorkup(); wu.NameText = "New barrel ladder"; wu.Commit(); }
        if (wu.Rows.Count > 0)
        {
            wu.LogShots(wu.Rows[0]);
            for (int n = 0; n < 3; n++) wu.AddShot();
            for (int n = 0; n < 3; n++) wu.Shots[n].VelocityText = (2850 + 4 * n).ToString(Loc.Culture);
            wu.Commit();
        }
        Settle(300);
        Save(win, $"scale-workup-{at}");
        wu.OpenRangeMode();
        if (shell.RangeMode.IsOpen)
        {
            foreach (char c in "2861") shell.RangeMode.Key(c.ToString());
            Settle(300);
            Save(win, $"scale-rangemode-{at}");
            shell.RangeMode.ClearEntry();
            shell.RangeMode.Close();
        }
        wu.Close();

        shell.OpenExplorer();
        var all = shell.Explorer.PowderRows;
        shell.Explorer.PowderRows = () => all().Take(8).ToList();
        shell.Explorer.RunWork = work => Task.FromResult(work());
        _ = shell.Explorer.Run();
        Settle(300);
        Save(win, $"scale-explorer-{at}");
        shell.Explorer.Close();

        shell.Learn.WhyWork = work => Task.FromResult(work());
        shell.Learn.CurveWork = work => Task.FromResult(work());
        shell.OpenExplain();
        Settle(300);
        Save(win, $"scale-learn-{at}");
        shell.Learn.Close();

        var b = shell.Batch;
        b.RunWork = work => Task.FromResult(work());
        shell.OpenBatch();
        double gr = Grt.Core.UnitCatalog.Find("gr")!.Factor;
        b.VariationsText = $"name,charge [gr]\nlow,{(kg * 0.98 / gr).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}\nown,\n";
        b.FormulasText = "per_grain = velocity / charge";
        if (b.BarrelChoices.Count > 1) b.BarrelChoice = b.BarrelChoices[1];
        _ = b.Run();
        Settle(300);
        Save(win, $"scale-batch-{at}");
        b.VariationsText = b.FormulasText = "";
        b.Close();

        const double grain = 6.479891e-5;
        Ogive.Core.Store.BrassLots.Open(new Ogive.Core.Store.SideStore()).Change(f => f.Lots.Add(new Ogive.Core.Store.BrassLot
            { Id = "scale-a", Name = "Lot 1", Maker = "MADE-UP", Cartridge = session.Text("caliber", "CaliberName").Trim(), Count = 50, Bought = "2026-03-14" }));
        shell.Cases.Book().Change(f => Ogive.Core.Store.BrassCases.Keep(f, "scale-a", new Ogive.Core.Store.WeighSet
        {
            Id = "scale-set", Date = "2026-06-20",
            Cases = Enumerable.Range(1, 10).Select(n => new Ogive.Core.Store.CaseWeight
                { Number = n, EmptyKg = (179.2 + (n * 37 % 23) * 0.13) * grain, WaterKg = (231.2 + (n * 37 % 23) * 0.13) * grain }).ToList(),
        }));
        shell.OpenCases("scale-a");
        Settle(300);
        Save(win, $"scale-cases-{at}");
        shell.Cases.ChoosePart(shell.Cases.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Sorting));
        Settle(300);
        Save(win, $"scale-cases-sorting-{at}");
        shell.Cases.Close();

        if (Ogive.Core.Store.LoadLinks.For(session) is { } link)
        {
            double v = Simulation.Run(session.Doc.Snapshot(), session.Settings).Result.MuzzleVelocity;
            Ogive.Core.Store.ManualLoads.Open(new Ogive.Core.Store.SideStore()).Change(f =>
            {
                for (int i = 0; i < 3; i++)
                    Ogive.Core.Store.ManualLoads.Put(f, link, new Ogive.Core.Store.PublishedLoad
                        { Id = $"scale-m{i}", Source = $"Made-up test data, p. {10 + i}", ChargeKg = kg * (0.96 + 0.02 * i), VelocityMs = v * (0.97 + 0.02 * i) });
            }, out _);
        }
        shell.Manual.RunWork = work => Task.FromResult(work());
        shell.OpenManual();
        Settle(300);
        Save(win, $"scale-manual-{at}");
        shell.Manual.SourceText = "Made-up test data, p. 20";   // The question on Close
        _ = shell.Manual.TryClose();
        Settle(200);
        Save(win, $"scale-manual-ask-{at}");
        shell.Answer("secondary");
        Settle(100);
        shell.Manual.Close();

        // Bullets with a sorted lot, Lots with a powder lot, the barrel length planner run on the open
        // load, and the labels preview (MADE-UP TEST VALUES)
        double grains = session.GetBase(Fields.BulletWeight) / grain;
        Ogive.Core.Store.BulletLots.Open(new Ogive.Core.Store.SideStore()).Change(f =>
        {
            f.Lots.RemoveAll(l => l.Id == "scale-bullets");
            var lot = new Ogive.Core.Store.BulletLot { Id = "scale-bullets", Name = "Box of 100", Bullet = $"{grains:0} gr match", Date = "2026-11-30" };
            for (int n = 1; n <= 20; n++)
                lot.Pieces.Add(new Ogive.Core.Store.BulletPiece { No = n, WeightKg = (grains + (((n * 37) % 29) / 28.0 - 0.5) * 0.5) * grain });
            f.Lots.Add(lot);
        });
        shell.OpenBullets();
        shell.Bullets.RunPlanNow();
        Settle(300);
        Save(win, $"scale-bullets-{at}");
        shell.Bullets.Close();

        Ogive.Core.Store.LotsData.Open(new Ogive.Core.Store.SideStore()).Change(f =>
        {
            f.Lots.RemoveAll(l => l.Id == "scale-lot");
            f.Lots.Add(new Ogive.Core.Store.Lot
                { Id = "scale-lot", Kind = Ogive.Core.Store.Lot.Powder, Product = "MADE-UP powder", Number = "24-0815", Bought = "2026-03-02", Amount = 3.6287 });
        });
        shell.OpenLots();
        Settle(300);
        Save(win, $"scale-lots-{at}");
        shell.Lots.Close();

        var barrel = shell.Barrel;
        barrel.RunWork = work => Task.FromResult(work());
        shell.OpenBarrel();
        _ = barrel.RunPlan();
        Settle(300);
        Save(win, $"scale-barrel-{at}");
        barrel.Close();

        var paper = shell.PaperSheet;
        paper.RunWork = work => Task.FromResult(work());
        shell.OpenPaper(Ogive.Features.Paper.PaperKind.Labels);
        if (paper.IsOpen)
        {
            Until(paper.Previewing, "the labels preview");
            Settle(300);
            Save(win, $"scale-paper-{at}");
            paper.Close();
        }

        // Patterns in your data (read only), the typo check with the case length one decimal place off
        // (taken back after), the edit history with those steps, and the moving-in wizard looking nowhere (never this
        // computer's own folders)
        shell.OpenInsights();
        Until(() => !shell.Insights.Running, 120_000);
        Settle(300);
        Save(win, $"scale-insights-{at}");
        shell.Insights.Close();

        double len = session.GetBase(Fields.CaseLength);
        session.SetBase(Fields.CaseLength, len / 10);
        Settle(400);
        shell.OpenTypo();
        Settle(300);
        Save(win, $"scale-typo-{at}");
        shell.Typo.Close();
        shell.OpenEditHistory();
        Settle(300);
        Save(win, $"scale-edit-history-{at}");
        shell.EditHistory.Close();
        for (int u = 0; u < 3 && session.CanUndo && session.GetBase(Fields.CaseLength) != len; u++) shell.Undo();

        var places = shell.MoveInPlaces;
        shell.MoveInPlaces = () => [];
        shell.OpenMoveIn();
        Until(shell.MoveIn.Look, "the setups");
        Settle(300);
        Save(win, $"scale-movein-{at}");
        shell.MoveIn.Close();
        shell.MoveInPlaces = places;
    }
}
