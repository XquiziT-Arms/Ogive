using System.Collections.Specialized;
using System.Diagnostics;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>A side file that is not there answers at once; the finder's rows are filled
/// in one change; a kept version is compressed and written off the screen's thread, in order, and waited for on closing.</summary>
public class Round20PerfTests
{
    static string SaveLoad(string folder, string name, double chargeKg = 0.0028)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        s.SetBase(Fields.Charge, chargeKg);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    static double Fastest(Action read)
    {
        double best = double.MaxValue;
        for (int i = 0; i < 5; i++)
        {
            var w = Stopwatch.StartNew();
            read();
            best = Math.Min(best, w.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    // ── P1 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_side_file_that_is_not_there_answers_at_once_without_the_retry_wait()
    {
        string folder = TestHome.NewFolder("p1");
        // in earlier versions each of these waited two 80 ms retries (about 160 ms) on the screen's thread
        Assert.True(Fastest(() => Assert.Null(SideStore.ReadOne(Stock.Kind, Path.Combine(folder, "stock.json")))) < 40);
        Assert.True(Fastest(() => Assert.Null(SideStore.ReadOne(BrassLots.Kind, Path.Combine(folder, "gone", "brass.json")))) < 40);
        Assert.True(Fastest(() => Assert.Null(SideStore.ReadOne(RangeDays.Kind, Path.Combine(folder, "rangedays.json")))) < 40);
    }

    [Fact]
    public void A_side_file_that_is_there_still_reads()
    {
        string path = Path.Combine(TestHome.NewFolder("p1-there"), "stock.json");
        SideStore.WriteOne(Stock.Kind, new StockFile { Items = { new StockItem { Id = "a", Kind = StockItem.Kinds[0], Name = "One", OnHand = 3 } } }, path);
        var read = SideStore.ReadOne(Stock.Kind, path);
        Assert.NotNull(read);
        Assert.Equal("One", Assert.Single(read.Items).Name);
    }

    // ── P3 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Filling_the_rows_anew_is_one_change_for_the_list()
    {
        var rows = new RowList<int> { 1, 2, 3 };
        var told = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, e) => told.Add(e.Action);
        rows.ReplaceAll(Enumerable.Range(0, 231));
        Assert.Equal([NotifyCollectionChangedAction.Reset], told);
        Assert.Equal(Enumerable.Range(0, 231), rows);
        Assert.IsType<RowList<Ogive.Features.Explorer.FinderLine>>(new Ogive.Features.Explorer.ExplorerViewModel().Lines);
    }

    // ── P4 ───────────────────────────────────────────────────────────────────────────────────────────────────────

    static YourDataViewModel Sheet(SideStore store, List<string> problems) => new()
    {
        Store = () => store,
        SayProblem = (t, _) => problems.Add(t),
        FileWork = work => Task.FromResult(work()),
    };

    [Fact]
    public void A_kept_version_is_compressed_and_written_off_the_callers_thread()
    {
        var store = new SideStore(TestHome.NewFolder("p4-off"));
        var problems = new List<string>();
        var vm = Sheet(store, problems);
        Action? work = null;
        var done = new TaskCompletionSource();
        vm.KeepWork = w => { work = w; return done.Task; };   // held: the caller goes on without it
        string path = SaveLoad(TestHome.NewFolder("loads"), "Off");
        using (var s = LoadSession.Open(path)) vm.KeepLater(s, LoadHistory.HowOpened);
        Assert.NotNull(work);
        Assert.Empty(vm.History.Data.Loads);                                     // nothing written on the caller's thread
        Assert.False(Directory.Exists(LoadHistory.BlobFolder(store)));           // nor compressed
        Assert.False(vm.Keeping.IsCompleted);
        work!();
        done.SetResult();
        Assert.True(vm.Keeping.IsCompleted);
        var v = Assert.Single(Assert.Single(vm.History.Data.Loads).Versions);
        Assert.Equal(File.ReadAllBytes(path), LoadHistory.Get(store, v.Hash));
        Assert.Empty(problems);
    }

    [Fact]
    public async Task Versions_are_kept_in_the_order_asked_and_closing_waits_for_them()
    {
        var store = new SideStore(TestHome.NewFolder("p4-order"));
        var problems = new List<string>();
        var vm = Sheet(store, problems);
        int slow = 120;
        vm.KeepWork = w => Task.Run(() => { Thread.Sleep(Interlocked.Exchange(ref slow, 0)); w(); });   // the first one is slow
        string path = SaveLoad(TestHome.NewFolder("loads"), "Order");
        var expected = new List<byte[]>();
        foreach (double charge in new[] { 0.0028, 0.0029, 0.0030 })
        {
            using var s = LoadSession.Open(path);
            s.SetBase(Fields.Charge, charge);
            s.Save(path);
            expected.Add(File.ReadAllBytes(path));
            vm.KeepLater(s, LoadHistory.HowSaved);
        }
        vm.Flush();                                                               // as the shell does on closing
        Assert.True(vm.Keeping.IsCompleted);
        var versions = Assert.Single(vm.History.Data.Loads).Versions;
        Assert.Equal(3, versions.Count);
        for (int i = 0; i < 3; i++) Assert.Equal(expected[i], LoadHistory.Get(store, versions[i].Hash));   // each is the file as it was saved
        await vm.Keeping;
        Assert.Empty(problems);
    }

    [Fact]
    public void The_shell_waits_for_a_version_being_kept_before_it_goes()
    {
        var store = new SideStore(TestHome.NewFolder("p4-shell"));
        string path = SaveLoad(TestHome.NewFolder("loads"), "Shell");
        var shell = TestHome.Shell();
        shell.YourData.Store = () => store;
        shell.YourData.KeepWork = w => Task.Run(() => { Thread.Sleep(150); w(); });
        shell.OpenPath(path);
        shell.Dispose();
        Assert.Single(Assert.Single(LoadHistory.Open(store).Data.Loads).Versions);
    }
}
