using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Batch;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>Manual check's All loads reads the other loads' files inside the work run off
/// the UI thread, and Manual check and Batch let their results go as they close. Every published figure here is a
/// MADE-UP TEST NUMBER, not from any manual.</summary>
[Collection("Language")]
public class Round30PerfTests
{
    static int _copies;

    static (string Path, LoadSession Session) OpenCopy(string folder)
    {
        string path = Path.Combine(folder, $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return (path, LoadSession.Open(path));
    }

    static double Kg(LoadSession s) => LoadEdit.GetBase(s.Doc, Fields.Charge);

    static PublishedLoad Row(double kg) => new() { Id = ManualLoads.NewId(), Source = "Test source (made up)", ChargeKg = kg, VelocityMs = 800 };

    [Fact]
    public async Task All_loads_reads_the_other_loads_files_inside_the_work_off_the_UI_thread()
    {
        string folder = TestHome.NewFolder("r30-manual-p4");
        var (pathA, a) = OpenCopy(folder);
        var (pathB, b) = OpenCopy(folder);
        var (_, c) = OpenCopy(folder);
        using var _a = a;
        using var _b = b;
        using var _c = c;
        var store = new SideStore(TestHome.NewFolder("r30-manual-p4-side"));
        var book = ManualLoads.Open(store);
        // a and b have published loads; c is the open one and has one too (MADE-UP TEST NUMBERS)
        Assert.True(book.Change(f =>
        {
            ManualLoads.Put(f, LoadLinks.For(a)!, Row(Kg(a)));
            ManualLoads.Put(f, LoadLinks.For(b)!, Row(Kg(b)));
            ManualLoads.Put(f, LoadLinks.For(c)!, Row(Kg(c)));
        }, out _));
        var vm = new ManualViewModel { Store = () => store, CurrentLoad = () => c };
        vm.RunWork = work => Task.FromResult(work());
        vm.Open(UnitSet.Metric);
        Assert.Single(vm.Results);
        // the work is held: nothing of a or b may have been looked at on this (the UI) thread
        Func<IReadOnlyList<ManualResult>>? held = null;
        var done = new TaskCompletionSource<IReadOnlyList<ManualResult>>();
        vm.RunWork = work => { held = work; return done.Task; };
        vm.UseAllLoadsCommand.Execute(null);
        Assert.NotNull(held);
        Assert.True(vm.Running);
        // a moves away and b is changed after the UI thread let go: the work sees the files as they are now
        File.Move(pathA, pathA + ".moved");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[1]), pathB, overwrite: true);
        var results = await Task.Run(held!, TestContext.Current.CancellationToken);
        done.SetResult(results);
        Assert.False(vm.Running);
        var byLoad = vm.Results.ToDictionary(r => Path.GetFileName(r.Link.Path), r => r.Outcome);
        Assert.Equal(ManualOutcome.LoadMoved, byLoad[Path.GetFileName(pathA)]);   // read on the UI thread it would have run
        Assert.Equal(ManualOutcome.LoadChanged, byLoad[Path.GetFileName(pathB)]);
        Assert.Equal(ManualOutcome.Ran, byLoad[Path.GetFileName(c.Path!)]);        // the open load: its document as it is now
        Assert.Equal(3, vm.Lines.Count);
    }

    [Fact]
    public async Task Two_All_loads_runs_at_once_share_the_link_checks_safely()
    {
        string folder = TestHome.NewFolder("r30-manual-p4-two");
        var sessions = Enumerable.Range(0, 6).Select(_ => OpenCopy(folder).Session).ToList();
        try
        {
            var store = new SideStore(TestHome.NewFolder("r30-manual-p4-two-side"));
            var book = ManualLoads.Open(store);
            Assert.True(book.Change(f => { foreach (var s in sessions) ManualLoads.Put(f, LoadLinks.For(s)!, Row(Kg(s))); }, out _));
            var vm = new ManualViewModel { Store = () => store, CurrentLoad = () => sessions[0] };
            var works = new List<Func<IReadOnlyList<ManualResult>>>();
            var dones = new List<TaskCompletionSource<IReadOnlyList<ManualResult>>>();
            vm.RunWork = work => { works.Add(work); var t = new TaskCompletionSource<IReadOnlyList<ManualResult>>(); dones.Add(t); return t.Task; };
            vm.Open(UnitSet.Metric);
            vm.UseAllLoadsCommand.Execute(null);
            vm.UseThisLoadCommand.Execute(null);
            vm.UseAllLoadsCommand.Execute(null);
            var all = works.Where((_, i) => i == 1 || i == 3).ToList();
            var outs = await Task.WhenAll(all.Select(w => Task.Run(w, TestContext.Current.CancellationToken)));
            Assert.All(outs, o => Assert.Equal(6, o.Count(r => r.Outcome == ManualOutcome.Ran)));
            for (int i = 0; i < dones.Count; i++) dones[i].SetResult(i == 3 ? outs[1] : []);
            Assert.Equal(6, vm.Results.Count);
        }
        finally { foreach (var s in sessions) s.Dispose(); }
    }

    [Fact]
    public void Closing_Manual_check_lets_its_results_go_and_opening_runs_the_check_again()
    {
        string folder = TestHome.NewFolder("r30-manual-close");
        var (_, a) = OpenCopy(folder);
        using var _a = a;
        var store = new SideStore(TestHome.NewFolder("r30-manual-close-side"));
        var book = ManualLoads.Open(store);
        Assert.True(book.Change(f => ManualLoads.Put(f, LoadLinks.For(a)!, Row(Kg(a))), out _));
        var vm = new ManualViewModel { Store = () => store, CurrentLoad = () => a };
        int runs = 0;
        vm.RunWork = work => { runs++; return Task.FromResult(work()); };
        vm.Open(UnitSet.Metric);
        Assert.Single(vm.Lines);
        Assert.NotEqual("", vm.Summary);
        Assert.NotEmpty(vm.VelocityChart.Points);
        vm.Close();
        Assert.Empty(vm.Results);
        Assert.Empty(vm.Lines);
        Assert.Empty(vm.PowderGroupLines);
        Assert.Empty(vm.CartridgeGroupLines);
        Assert.Equal("", vm.Summary);
        Assert.Equal("", vm.ResultNote);
        Assert.Empty(vm.VelocityChart.Points);
        Assert.Empty(vm.PressureChart.Points);
        vm.Open(UnitSet.Metric);
        Assert.Equal(2, runs);
        Assert.Single(vm.Lines);
        Assert.Single(vm.Results);
    }

    [Fact]
    public async Task Closing_Batch_lets_its_table_go()
    {
        string folder = TestHome.NewFolder("r30-batch-close");
        var (_, a) = OpenCopy(folder);
        using var _a = a;
        var vm = new BatchViewModel { Store = () => new SideStore(TestHome.NewFolder("r30-batch-close-side")), CurrentLoad = () => a };
        var loads = Enumerable.Range(0, 50).Select(i => new BatchLoad("Load " + i, null, "not read")).ToList();
        vm.RunWork = _ => Task.FromResult(BatchTable.Run(loads, BatchVariations.None, [], new Settings(), UnitSet.Metric));
        vm.Open(UnitSet.Metric);
        await vm.Run();
        Assert.NotNull(vm.Table);
        Assert.Equal(50, vm.Lines.Count);
        Assert.NotEmpty(vm.Headings);
        vm.Close();
        Assert.Null(vm.Table);
        Assert.Empty(vm.Lines);
        Assert.Empty(vm.Headings);
        Assert.Equal("", vm.CountsText);
        Assert.False(vm.HasTable);
    }
}
