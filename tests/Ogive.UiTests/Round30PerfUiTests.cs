using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>Manual check's table, Batch's results and the Cases lists make only the rows
/// in view, and Manual check and Batch let their rows go as they close. Every published figure here is a MADE-UP TEST
/// NUMBER, not from any manual.</summary>
public sealed class Round30PerfUiTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    static void Pump(Window w)
    {
        for (int i = 0; i < 4; i++)
        {
            Settle();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            w.UpdateLayout();
        }
    }

    static int Realized(Control list) =>
        list.GetVisualDescendants().OfType<VirtualizingStackPanel>().Sum(p => p.Children.Count(c => c.IsVisible));

    /// <summary>Scrolls the sheet's region down to the list's top and counts the rows made: below the fold, a virtualizing
    /// list makes one row (or none) until it is scrolled to.</summary>
    static int InView(Window w, ScrollViewer region, ItemsControl list)
    {
        region.Offset = new Vector(0, list.TranslatePoint(default, region.Content as Visual ?? region)!.Value.Y);
        Pump(w);
        return Realized(list);
    }

    static ItemsControl Rows<TView>(Window w, Func<ItemsControl, bool> which) where TView : Control =>
        w.GetVisualDescendants().OfType<TView>().Single().GetVisualDescendants().OfType<ItemsControl>()
            .Single(c => c.Classes.Contains("rows") && which(c));

    // ── P2 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The 3,000 results, made where nothing else holds them, so only the sheet does.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Results, Func<Func<IReadOnlyList<ManualResult>>, Task<IReadOnlyList<ManualResult>>> Work) ThreeThousand(ManualResult one)
    {
        var big = Enumerable.Repeat(one, 3000).ToList();
        var weak = new WeakReference(big);
        var box = new[] { big };
        return (weak, _ => { var b = box[0]; box[0] = null!; return Task.FromResult<IReadOnlyList<ManualResult>>(b); });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference LinesOf(ShellViewModel shell) => new(shell.Manual.Lines);

    /// <summary>Opens Manual check on 3,000 rows and closes it; a method of its own so no hidden local of the test holds the
    /// rows when it asks whether they were let go.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (long Open, long Close, WeakReference Results, WeakReference Lines) OneRound(Window window, ShellViewModel shell, ManualResult one)
    {
        var (weak, work) = ThreeThousand(one);
        shell.Manual.RunWork = work;
        var clock = Stopwatch.StartNew();
        shell.OpenManual();
        Pump(window);
        long open = clock.ElapsedMilliseconds;
        Assert.Equal(3000, shell.Manual.Lines.Count);
        var table = Rows<Ogive.Features.Manual.ManualView>(window, c => c.ItemsSource == shell.Manual.Lines);
        Assert.Equal(3000, table.ItemCount);
        var region = window.GetVisualDescendants().OfType<Ogive.Features.Manual.ManualView>().Single().FindControl<ScrollViewer>("ManualRegion")!;
        Assert.InRange(InView(window, region, table), 3, 80);   // before: 3,000 rows made, each a dozen controls
        var lines = LinesOf(shell);
        clock.Restart();
        shell.Manual.Close();
        Pump(window);
        long close = clock.ElapsedMilliseconds;
        Assert.Equal(0, table.ItemCount);
        Assert.Equal(0, Realized(table));
        region.Offset = default;
        return (open, close, weak, lines);
    }

    [Fact]
    public void Manual_check_shows_3000_rows_without_a_freeze_and_lets_them_go_on_Close()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var s = shell.Session!;
            var link = LoadLinks.For(s)!;
            var store = new SideStore(TestHome.NewFolder("r30-manual-ui"));
            var book = ManualLoads.Open(store);
            double kg = LoadEdit.GetBase(s.Doc, Fields.Charge);
            // one published load at the load's own charge (a MADE-UP TEST velocity)
            Assert.True(book.Change(f => ManualLoads.Put(f, link, new PublishedLoad { Id = ManualLoads.NewId(), Source = "Test (made up)", ChargeKg = kg, VelocityMs = 800 }), out _));
            shell.Manual.Store = () => store;
            ManualResult? one = null;
            shell.Manual.RunWork = work => { var r = work(); one = r[0]; return Task.FromResult(r); };
            shell.OpenManual();
            for (int i = 0; i < 40 && !shell.Manual.IsOpen; i++) Settle();
            Assert.True(shell.Manual.IsOpen);
            Pump(window);
            Assert.NotNull(one);
            Assert.Equal(ManualOutcome.Ran, one!.Outcome);
            shell.Manual.Close();
            Pump(window);

            // the best of three: a freeze is the sheet's own doing, not a busy test machine
            long open = long.MaxValue, close = long.MaxValue;
            WeakReference? results = null, lines = null;
            for (int round = 0; round < 3; round++)
            {
                var r = OneRound(window, shell, one);
                (open, close, results, lines) = (Math.Min(open, r.Open), Math.Min(close, r.Close), r.Results, r.Lines);
            }
            Assert.True(open < 500, $"opening 3,000 rows took {open} ms");
            Assert.True(close < 500, $"closing 3,000 rows took {close} ms");
            // closed, the sheet holds none of it
            Assert.Empty(shell.Manual.Lines);
            Assert.Empty(shell.Manual.Results);
            Assert.Empty(shell.Manual.PowderGroupLines);
            Assert.Empty(shell.Manual.VelocityChart.Points);
            Assert.Equal("", shell.Manual.Summary);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Assert.False(results!.IsAlive, "the 3,000 results are still held after Close");
            Assert.False(lines!.IsAlive, "the 3,000 rows are still held after Close");
            window.Close();
        });
    }

    // ── P3 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Batch_results_make_only_the_rows_in_view_and_go_on_Close()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenBatch();
            Pump(window);
            Assert.True(shell.Batch.IsOpen);
            // 600 loads that do not read: rows at once, no engine run (the sheet shows its first 500)
            var loads = Enumerable.Range(0, 600).Select(i => new BatchLoad("Load " + i, null, "not read")).ToList();
            shell.Batch.RunWork = _ => Task.FromResult(BatchTable.Run(loads, BatchVariations.None, [], new Settings(), UnitSet.Metric));
            var run = shell.Batch.Run();
            for (int i = 0; i < 40 && !run.IsCompleted; i++) Settle();
            Assert.True(run.IsCompleted);
            Pump(window);
            Assert.Equal(Ogive.Features.Batch.BatchViewModel.MaxShown, shell.Batch.Lines.Count);
            var table = Rows<Ogive.Features.Batch.BatchView>(window, c => c.ItemsSource == shell.Batch.Lines);
            var body = window.GetVisualDescendants().OfType<Ogive.Features.Batch.BatchView>().Single().FindControl<ScrollViewer>("Body")!;
            Assert.InRange(InView(window, body, table), 3, 80);  // before: 500 rows, each a row of cells
            shell.Batch.Close();
            Pump(window);
            Assert.Null(shell.Batch.Table);
            Assert.Empty(shell.Batch.Lines);
            Assert.Empty(shell.Batch.Headings);
            Assert.Equal(0, Realized(table));
            window.Close();
        });
    }

    // ── P5 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Cases_lots_cases_and_log_make_only_the_rows_in_view()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var store = new SideStore(TestHome.NewFolder("r30-cases-ui"));
            const int lots = 300, sets = 150, logs = 2000;
            SideStore.WriteOne(BrassLots.Kind, new BrassFile { Lots = Enumerable.Range(0, lots).Select(i => new BrassLot { Id = "b" + i, Name = "Lot " + i, Maker = "Maker", Cartridge = "6.5 Test", Count = 50 }).ToList() }, store.PathOf(BrassLots.Name));
            // the first lot: 1,500 cases weighed (150 sets of ten) and 2,000 log entries (MADE-UP TEST NUMBERS)
            var kept = new LotCases
            {
                Lot = "b0",
                Sets = Enumerable.Range(0, sets).Select(s => new WeighSet
                {
                    Id = "s" + s, Date = "2026-01-01",
                    Cases = Enumerable.Range(1, 10).Select(n => new CaseWeight { Number = s * 10 + n, EmptyKg = 0.0108 + n * 1e-6, WaterKg = 0.0112 + s * 1e-7 + n * 1e-6 }).ToList(),
                }).ToList(),
                Logs = Enumerable.Range(0, logs).Select(i => new CaseMeasure { Id = "m" + i, Kind = CaseMeasure.Runout, Date = "2026-01-02", Case = 1 + i % 1500, ValueM = 2e-5 + i % 7 * 1e-6 }).ToList(),
            };
            SideStore.WriteOne(BrassCases.Kind, new CasesFile { Lots = [kept] }, store.PathOf(BrassCases.Name));
            shell.Brass.Store = () => store;
            shell.Cases.Store = () => store;

            shell.OpenCases("b0");
            Pump(window);
            Assert.True(shell.Cases.IsOpen);
            var lotList = window.GetVisualDescendants().OfType<Ogive.Features.Cases.CasesView>().Single().FindControl<ItemsControl>("List")!;
            Assert.Equal(lots, lotList.ItemCount);
            Assert.InRange(Realized(lotList), 3, 60);
            Assert.Equal(sets * 10, shell.Cases.Cases.Count);
            var cases = Rows<Ogive.Features.Cases.CasesView>(window, c => c.ItemsSource == shell.Cases.Cases);
            Assert.InRange(Realized(cases), 3, 80);
            Assert.Equal(sets, shell.Cases.Sets.Count);
            var setList = Rows<Ogive.Features.Cases.CasesView>(window, c => c.ItemsSource == shell.Cases.Sets);
            Assert.InRange(Realized(setList), 0, 80);            // below the cases: few or none in view

            shell.Cases.ChoosePart(shell.Cases.Parts.First(p => p.Key == Ogive.Features.Cases.CasesViewModel.Logs));
            Pump(window);
            Assert.Equal(logs, shell.Cases.Measures.Count);
            var log = Rows<Ogive.Features.Cases.CasesView>(window, c => c.ItemsSource == shell.Cases.Measures);
            Assert.InRange(Realized(log), 3, 80);
            shell.Cases.Close();
            window.Close();
        });
    }
}
