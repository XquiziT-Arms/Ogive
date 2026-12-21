using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The window makes a sheet's view only when the sheet first opens; the
/// finder's table is a virtualizing list with one Tab stop, arrows between rows and Enter to open one; the long lists of
/// Range days, Stock, Brass and the load history make only the rows in view.</summary>
public sealed class Round20PerfUiTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    /// <summary>Layout passes, as the screen runs them: a virtualizing list learns what part of it is in view after one.</summary>
    static void Pump(Window w)
    {
        for (int i = 0; i < 4; i++)
        {
            Settle();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            w.UpdateLayout();
        }
    }

    static void Hit(Window w, PhysicalKey key)
    {
        w.KeyPressQwerty(key, RawInputModifiers.None);
        w.KeyReleaseQwerty(key, RawInputModifiers.None);
        Pump(w);
    }

    static int Realized(Control list) =>
        list.GetVisualDescendants().OfType<VirtualizingStackPanel>().Sum(p => p.Children.Count(c => c.IsVisible));

    // ── P2 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void No_sheet_view_is_made_until_its_sheet_opens_and_it_is_made_once()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var holders = window.GetVisualDescendants().OfType<LazyView>().ToList();
            Assert.True(holders.Count >= 30, $"only {holders.Count} sheets wait to be made");
            Assert.All(holders, h => Assert.Null(h.Built));   // in earlier versions: all 35 views made, styled and bound at start
            var (_, close, view) = OpenSheet("bore", window, shell);
            Settle();
            var bore = holders.Single(h => h.View == typeof(Ogive.Features.Bore.BoreView));
            Assert.NotNull(bore.Built);
            Assert.Same(bore.Built, view());
            Assert.True(Inside(window, bore.Built), "the keys are inside the sheet on its first opening");
            Assert.Single(holders, h => h.Built != null);
            close();
            Settle();
            Assert.False(bore.Built!.IsVisible);
            var first = bore.Built;
            var (_, close2, _) = OpenSheet("bore", window, shell);
            Assert.Same(first, bore.Built);                     // opened again: the same view, shown
            Assert.True(bore.Built.IsVisible);
            close2();
            window.Close();
        });
    }

    // ── P3 + A4 ──────────────────────────────────────────────────────────────────────────────────────────────────

    static PowderRow OwnPowder(LoadDocument doc)
    {
        var values = DbEntry.FromLoad("propellant", doc).ToDictionary(x => x.Column, x => x.Value);
        return new PowderRow(PowderSearch.OfLoad(doc), false, c => values.GetValueOrDefault(c, ""));
    }

    [Fact]
    public void The_finder_table_makes_only_the_rows_in_view_takes_one_Tab_stop_and_Enter_opens_a_row()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            string path = Path.Combine(TestHome.NewFolder("finder-ui"), "load.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            shell.OpenPath(path);
            Settle();
            int tabs = shell.Tabs.Count;
            // GMP's charge search on the load's own powder, then that row 231 times (the size of GMP's database), as a result
            var s = shell.Session!;
            double ceiling = LoadEdit.GetBase(s.Doc, Fields.MaxPressure);
            var one = PowderFinder.Run(s.Doc.Snapshot(), s.Settings, [OwnPowder(s.Doc)], new FinderOptions(ceiling));
            var row = Assert.Single(one.Rows);
            Assert.True(row.Hit.HasCharge);
            var big = new FinderRun(one.Own, one.OwnChargeKg, one.CeilingBar, Enumerable.Repeat(row, 231).ToList(), false);
            shell.OpenExplorer();
            shell.Explorer.PowderRows = () => [OwnPowder(s.Doc)];
            shell.Explorer.RunWork = _ => Task.FromResult(big);
            Settle();
            var run = shell.Explorer.Run();
            for (int i = 0; i < 20 && !run.IsCompleted; i++) Settle();
            Assert.True(run.IsCompleted);
            Assert.Equal(231, shell.Explorer.Lines.Count);
            Pump(window);
            var view = window.GetVisualDescendants().OfType<ExplorerView>().Single();
            var table = view.FindControl<ListBox>("Table")!;
            Assert.True(table.IsEffectivelyVisible);
            // the region's scroller shows the table's top rows: only those (and a few beyond) are made
            var region = view.FindControl<ScrollViewer>("PowdersRegion")!;
            region.Offset = new Vector(0, table.TranslatePoint(default, region.Content as Visual ?? region)!.Value.Y);
            Pump(window);
            int made = Realized(table);
            Assert.InRange(made, 3, 40);                                                   // before: 231 rows, 693 controls
            Assert.DoesNotContain(table.GetVisualDescendants().OfType<Button>(), b => b.IsTabStop && b.Focusable);   // the + buttons are for the mouse
            // one Tab stop: into the list, then out of it
            var first = (ListBoxItem)table.ContainerFromIndex(0)!;
            first.Focus(NavigationMethod.Tab);
            Pump(window);
            Assert.Equal(shell.Explorer.Lines[0].Spoken, Avalonia.Automation.AutomationProperties.GetName(first));
            Hit(window, PhysicalKey.ArrowDown);
            var focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Control;
            Assert.True(ReferenceEquals(table.ContainerFromIndex(1), focused), $"focused {(focused is ListBoxItem li ? table.IndexFromContainer(li) : focused)}");   // the arrow moves between rows
            for (int i = 0; i < 30; i++) Hit(window, PhysicalKey.ArrowDown);                 // past the rows in view: the list follows
            focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Control;
            Assert.Equal(31, table.IndexFromContainer(focused!));
            Assert.InRange(Realized(table), 3, 60);
            Press(window, Key.Tab);
            Settle();
            focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Control;
            Assert.False(focused != null && table.IsVisualAncestorOf(focused), "Tab left the list in one press");
            // Enter on a row opens it as a new load
            ((ListBoxItem)table.ContainerFromIndex(31)!).Focus(NavigationMethod.Tab);
            Settle();
            Hit(window, PhysicalKey.Enter);
            Assert.Equal(tabs + 1, shell.Tabs.Count);
            window.Close();
        });
    }

    // ── P5 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Range_days_stock_and_brass_lots_make_only_the_rows_in_view()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("p5-ui"));
            const int n = 400;
            SideStore.WriteOne(RangeDays.Kind, new RangeDayFile { Days = Enumerable.Range(0, n).Select(i => new RangeDay { Id = "d" + i, Date = new DateTime(2020, 1, 1).AddDays(i).ToString("yyyy-MM-dd"), Place = "Range " + i, AirTempC = 15 }).ToList() }, store.PathOf(RangeDays.Name));
            SideStore.WriteOne(Stock.Kind, new StockFile { Items = Enumerable.Range(0, n).Select(i => new StockItem { Id = "s" + i, Kind = StockItem.Kinds[i % 3], Name = "Item " + i, OnHand = i }).ToList() }, store.PathOf(Stock.Name));
            SideStore.WriteOne(BrassLots.Kind, new BrassFile { Lots = Enumerable.Range(0, n).Select(i => new BrassLot { Id = "b" + i, Name = "Lot " + i, Maker = "Maker", Cartridge = "6.5 Test", Count = 50 }).ToList() }, store.PathOf(BrassLots.Name));
            shell.Conditions.Store = () => store;
            shell.Stock.Store = () => store;
            shell.Brass.Store = () => store;

            shell.OpenConditions();
            Pump(window);
            var days = window.GetVisualDescendants().OfType<Ogive.Features.Conditions.ConditionsView>().Single().FindControl<ItemsControl>("List")!;
            Assert.Equal(n, days.ItemCount);
            Assert.InRange(Realized(days), 3, 60);
            shell.Conditions.Close();
            Settle();

            shell.OpenStock();
            Pump(window);
            var stockView = window.GetVisualDescendants().OfType<Ogive.Features.Stock.StockView>().Single();
            var stockLists = stockView.GetVisualDescendants().OfType<ItemsControl>().Where(c => c.Classes.Contains("rows") && c.ItemCount > 0).ToList();
            Assert.True(stockLists.Count >= 3);
            Assert.InRange(stockLists.Sum(Realized), 3, 80);                               // of 400 items in three lists
            shell.Stock.Close();
            Settle();

            shell.OpenBrass();
            Pump(window);
            var lots = window.GetVisualDescendants().OfType<Ogive.Features.Brass.BrassView>().Single().FindControl<ItemsControl>("List")!;
            Assert.Equal(n, lots.ItemCount);
            Assert.InRange(Realized(lots), 3, 60);
            shell.Brass.Close();
            window.Close();
        });
    }

    [Fact]
    public void The_long_lists_of_every_sheet_virtualize()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var views = new Control[]
            {
                Made<Ogive.Features.Conditions.ConditionsView>(window), Made<Ogive.Features.Stock.StockView>(window),
                Made<Ogive.Features.Brass.BrassView>(window), Made<Ogive.Features.YourData.YourDataView>(window),
                Made<Ogive.Features.Manual.ManualView>(window), Made<Ogive.Features.Batch.BatchView>(window),
                Made<Ogive.Features.Cases.CasesView>(window),
            };
            int rows = 0;
            foreach (var v in views)
                foreach (var list in v.GetLogicalDescendants().OfType<ItemsControl>().Where(c => c.Classes.Contains("rows")))
                {
                    rows++;
                    Assert.IsType<VirtualizingStackPanel>(list.ItemsPanel!.Build());
                }
            // range days; stock's four lists and its log; brass lots and their log; the load history; Manual check's
            // table; Batch's results; the Cases lots, cases, sets and log
            Assert.Equal(15, rows);
            window.Close();
        });
    }

    // ── The late sheets' long lists, 2,000 rows each (Find shows its first 200). With
    // OGIVE_PERF_REPORT set, the time each sheet took to open is written there  ──────────────────

    const int N = 2000;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static ItemsControl ListOf(Control view, string name) =>
        view.GetLogicalDescendants().OfType<ItemsControl>().Single(c => Avalonia.Automation.AutomationProperties.GetName(c) == Ogive.Core.Loc.T(name));

    /// <summary>Opens a sheet and lays it out (twice; the second time is timed), then says how long it took.</summary>
    static double Timed(Window w, Action open, Action close)
    {
        open();
        Pump(w);
        close();
        Pump(w);
        var watch = Stopwatch.StartNew();
        open();
        Pump(w);
        return watch.Elapsed.TotalMilliseconds;
    }

    static void Report(string line)
    {
        if (Environment.GetEnvironmentVariable("OGIVE_PERF_REPORT") is { Length: > 0 } file) File.AppendAllText(file, line + Environment.NewLine);
    }

    static string Day(int i) => new DateTime(2020, 1, 1).AddDays(i % 2000).ToString("yyyy-MM-dd", Inv);

    [Fact]
    public void Bullet_pieces_and_a_cans_log_of_2000_rows_make_only_the_rows_in_view()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r76-perf-lists"));
            var rnd = new Random(76);
            BulletLots.Open(store).Change(f =>
            {
                var lot = new BulletLot { Id = BulletLots.NewId(), Name = "Lot", Bullet = "bullet", Date = "2025-03-01" };
                for (int k = 1; k <= N; k++) lot.Pieces.Add(new BulletPiece { No = k, WeightKg = 0.0090 + rnd.NextDouble() * 0.0002, BtoM = 0.014, BearingM = 0.01, LengthM = 0.03 });
                f.Lots.Add(lot);
            }, out var p1);
            Suppressors.Open(store).Change(f =>
            {
                var can = new Can { Id = Suppressors.NewId(), Name = "Can" };
                for (int e = 0; e < N; e++) can.Events.Add(new CanEvent { Id = Suppressors.NewId(), Date = Day(e), Kind = CanEvent.Fired, Rounds = 10, Note = "" });
                f.Cans.Add(can);
            }, out var p2);
            Assert.Null(p1);
            Assert.Null(p2);
            shell.Bullets.Store = shell.Rifles.Store = () => store;
            shell.Suppressor.Store = () => store;

            double bulletsMs = Timed(window, shell.OpenBullets, shell.Bullets.Close);
            Assert.Equal(N, shell.Bullets.Pieces.Count);
            var bullets = Find<Ogive.Features.Bullets.BulletsView>(window)!;
            var pieces = ListOf(bullets, "Bullets.PiecesName");
            Assert.Equal(N, pieces.ItemCount);
            int madePieces = Realized(pieces);
            shell.Bullets.Close();
            Pump(window);

            double canMs = Timed(window, shell.OpenSuppressor, shell.Suppressor.Close);
            Assert.Equal(N, shell.Suppressor.Events.Count);
            var can = Find<Ogive.Features.Suppressor.SuppressorView>(window)!;
            var log = ListOf(can, "Suppressor.LogName");
            Assert.Equal(N, log.ItemCount);
            int madeLog = Realized(log);
            shell.Suppressor.Close();
            Pump(window);

            Report($"lists of {N} rows (open, laid out, ms): Bullets {bulletsMs:0} ({madePieces} rows made), Suppressor {canMs:0} ({madeLog} rows made), heap {GC.GetTotalMemory(false) / 1e6:0} MB");
            Assert.InRange(madePieces, 3, 60);   // in earlier versions: all 2,000 rows, about 2.6 s to open at 1,000
            Assert.InRange(madeLog, 3, 60);
            window.Close();
        });
    }

    [Fact]
    public void A_handguns_checks_and_what_Find_lists_make_only_the_rows_in_view()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r76-perf-lists2"));
            Handguns.Open(store).Change(f =>
            {
                var gun = new Handgun { Id = Handguns.NewId(), Name = "Pistol" };
                for (int i = 0; i < N; i++) gun.Checks.Add(new GunCheck { Id = Handguns.NewId(), Date = Day(i), Kind = Handguns.Plunk, Result = Handguns.Passed, Note = "check " + i });
                f.Guns.Add(gun);
            }, out var p1);
            Assert.Null(p1);
            SideStore.WriteOne(RangeDays.Kind, new RangeDayFile { Days = Enumerable.Range(0, 400).Select(i => new RangeDay { Id = "d" + i, Date = Day(i), Place = "Range " + i, AirTempC = 15 }).ToList() }, store.PathOf(RangeDays.Name));
            shell.Handguns.Store = () => store;
            shell.Find.Store = () => store;
            shell.Find.RunWork = work => Task.FromResult(work());

            double gunMs = Timed(window, shell.OpenHandguns, shell.Handguns.Close);
            Assert.Equal(N, shell.Handguns.Checks.Count);
            var guns = Find<Ogive.Features.Handguns.HandgunsView>(window)!;
            var checks = ListOf(guns, "Handguns.ChecksName");
            Assert.Equal(N, checks.ItemCount);
            // the log is below the gun's boxes: the region's scroller brings it into view
            var region = checks.FindAncestorOfType<ScrollViewer>()!;
            region.Offset = new Vector(0, checks.TranslatePoint(default, region.Content as Visual ?? region)!.Value.Y);
            Pump(window);
            int madeChecks = Realized(checks);
            shell.Handguns.Close();
            Pump(window);

            double findMs = Timed(window, shell.OpenFind, shell.Find.Close);
            Assert.Equal(Ogive.Features.Find.FindViewModel.Shown, shell.Find.Rows.Count);
            var find = Find<Ogive.Features.Find.FindView>(window)!;
            var rows = find.FindControl<ItemsControl>("List")!;
            int madeRows = Realized(rows);
            shell.Find.Close();
            Pump(window);

            Report($"Handguns: {N} checks {gunMs:0} ms ({madeChecks} rows made); Find: {Ogive.Features.Find.FindViewModel.Shown} rows {findMs:0} ms ({madeRows} rows made)");
            Assert.InRange(madeChecks, 3, 60);
            Assert.InRange(madeRows, 3, 40);
            window.Close();
        });
    }

    [Fact]
    public void The_late_long_lists_are_virtualizing_and_keep_their_names()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var lists = new (Control View, string Name)[]
            {
                (Made<Ogive.Features.Bullets.BulletsView>(window), "Bullets.PiecesName"),
                (Made<Ogive.Features.Suppressor.SuppressorView>(window), "Suppressor.LogName"),
                (Made<Ogive.Features.Handguns.HandgunsView>(window), "Handguns.ChecksName"),
                (Made<Ogive.Features.Handguns.HandgunsView>(window), "Handguns.CrimpsName"),
                (Made<Ogive.Features.Find.FindView>(window), "Find.ResultsName"),
            };
            foreach (var (view, name) in lists)
            {
                var list = ListOf(view, name);
                Assert.Contains("rows", list.Classes);
                Assert.IsType<VirtualizingStackPanel>(list.ItemsPanel!.Build());
                Assert.NotNull(list.FindLogicalAncestorOfType<ScrollViewer>());   // a list virtualizes only inside a bounded scroller
            }
            // the bullet pieces and the can's log each have a scroller of their own, bounded in height
            foreach (var (view, name) in lists.Take(2))
                Assert.True(ListOf(view, name).FindLogicalAncestorOfType<ScrollViewer>()!.MaxHeight is > 0 and < double.PositiveInfinity, name);
            window.Close();
        });
    }
}
