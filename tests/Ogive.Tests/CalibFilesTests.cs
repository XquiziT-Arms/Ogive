using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Calib;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder Calibration's Add files (a load file that is not open, read by GMP's reader) and the
/// per-row untick, each changing the fit exactly as GMP's own code does.</summary>
public sealed class CalibFilesTests
{
    /// <summary>GMP's example loads with measured charges: name, powder and charge count as GMP's reader sees them.</summary>
    static readonly Lazy<IReadOnlyList<(string Name, PowderName Powder, int Charges)>> Measured = new(() =>
        Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal).Select(p =>
        {
            try { var f = PowderCalibration.Read(p); return (Path.GetFileName(p), f.Powder, f.Charges.Count); }
            catch (InvalidDataException) { return default; }
        }).Where(x => x.Item1 != null).ToList());

    static string WithCharges(int atLeast)
    {
        var m = Measured.Value.FirstOrDefault(x => x.Charges >= atLeast);
        Assert.NotNull(m.Name);
        return m.Name;
    }

    static async Task Settled(CalibViewModel vm)
    {
        await CalibGate.Settled(vm);
        Assert.NotNull(vm.Offsets);
    }

    static CalibViewModel Sheet(LoadSession session, string name, out Settings settings)
    {
        settings = new Settings();
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary") }.Gated();
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null));
        return vm;
    }

    /// <summary>GMP's fit on these files: GRT's engine, weight 0.5, the opt-in values locked, anchored on the start.</summary>
    static FitResult GmpFit(XDocument load, IReadOnlyList<CalibrationFile> files, Settings settings)
    {
        var start = PowderModel.From(load);
        var options = new FitOptions(0.5, new HashSet<string>(PowderCalibrationFit.OptIn),
            Also: new HashSet<string>(PowderCalibrationFit.OptIn), Anchor: start);
        return PowderCalibrationFit.Run(start, files, settings with { Model = InteriorModel.Grt }, options, null, CancellationToken.None);
    }

    [Fact]
    public async Task An_unticked_charge_changes_the_fit_exactly_as_removing_it_would()
    {
        string name = WithCharges(3);
        string path = GmpLoads.Path_(name);
        using var session = LoadSession.Open(path);
        var vm = Sheet(session, name, out var settings);
        await Settled(vm);
        int n = vm.Rows.Count;
        Assert.All(vm.Rows, r => Assert.True(r.Ticked && r.CanToggle));
        var before = vm.Offsets!;

        // untick the second charge: still shown and run, left out of the averages
        vm.Rows[1].Ticked = false;
        Assert.Equal(n, vm.Rows.Count);
        Assert.False(vm.Rows[1].Ticked);
        Assert.Equal(0.45, vm.Rows[1].Shade);
        Assert.Equal(before.Rows[1].PredictedMs, vm.Offsets!.Rows[1].PredictedMs);
        Assert.True(vm.Offsets.Rows[1].Off);
        Assert.Equal(before.Vmax!.Count - 1, vm.Offsets.Vmax!.Count);
        Assert.Equal(Loc.F("Calib.LoadsInTheFit", 1, 1, n - 1, n), vm.LoadsText);

        // the stats are those of the other charges alone
        var load = GrtLoadFile.Open(path).Xml;
        var file = PowderCalibration.Read(path);
        var removed = file with { Charges = file.Charges.Where((_, i) => i != 1).ToList() };
        var alone = Calibration.Offsets(PowderModel.From(load), [removed], settings, TestContext.Current.CancellationToken);
        Assert.Equal(alone.Vmax, vm.Offsets.Vmax);
        Assert.Equal(alone.Pmax, vm.Offsets.Pmax);

        // and the fit: the same model and score as GMP's fit with the charge removed, and as GMP's own Off flag
        await vm.FitCommand.ExecuteAsync(null);
        var gmpRemoved = GmpFit(load, [removed], settings);
        var gmpOff = GmpFit(load, [file with { Charges = file.Charges.Select((c, i) => i == 1 ? c with { Off = true } : c).ToList() }], settings);
        Assert.Equal(gmpRemoved.Score, gmpOff.Score);
        foreach (var p in Calibration.Lockable)
        {
            Assert.Equal(gmpRemoved.Model.Get(p), vm.Model!.Get(p));
            Assert.Equal(gmpOff.Model.Get(p), vm.Model.Get(p));
        }
        Assert.Equal(gmpRemoved.Offsets.Vmax, vm.Offsets!.Vmax);
        Assert.True(vm.Offsets.Rows[1].Off);
        Assert.False(vm.Rows[1].Ticked);

        // ticked again: back in the averages
        vm.Rows[1].Ticked = true;
        Assert.False(vm.Offsets.Rows[1].Off);
        Assert.Equal(before.Vmax.Count, vm.Offsets.Vmax!.Count);
    }

    [Fact]
    public async Task A_charge_unticked_while_the_offsets_are_worked_out_stays_unticked_when_they_land()
    {
        string name = WithCharges(3);
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var vm = Sheet(session, name, out _);
        await Settled(vm);
        int n = vm.Rows.Count;
        var posted = new Posted();
        vm.Post = posted.Add;
        vm.ResetCommand.Execute(null);             // the offsets are worked out again, off the UI thread
        Assert.True(vm.Computing);
        vm.Rows[1].Ticked = false;                 // and a charge is unticked meanwhile
        Assert.False(vm.Rows[1].Ticked);
        while (vm.Computing) await posted.RunNext();   // the results come back here, as the app's come back on the UI thread
        Assert.False(vm.Computing);
        // the rows, the stats and the loads line agree: the charge is out
        Assert.False(vm.Rows[1].Ticked);
        Assert.True(vm.Offsets!.Rows[1].Off);
        Assert.Equal(n - 1, vm.Offsets.Vmax!.Count);
        Assert.Equal(Loc.F("Calib.LoadsInTheFit", 1, 1, n - 1, n), vm.LoadsText);
    }

    [Fact]
    public async Task Unticking_every_charge_refuses_the_fit()
    {
        string name = WithCharges(1);
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var vm = Sheet(session, name, out _);
        await Settled(vm);
        // each untick works the offsets out again off the thread. Their results come back on this thread, as the app's
        // come back on the UI thread: run straight on the pool (Post = a => a()), an older run could pass its "am I
        // the newest" check, then a newer untick start, and the older one clear Computing while the newer still runs;
        // the newer one's status then landed after the fit's
        var posted = new Posted();
        vm.Post = posted.Add;
        for (int i = 0; i < vm.Rows.Count; i++) vm.Rows[i].Ticked = false;
        Assert.All(vm.Rows, r => Assert.False(r.Ticked));
        while (vm.Computing) await posted.RunNext();
        Assert.False(vm.Computing);
        var model = vm.Model;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.Equal(Loc.T("Calib.NoChargeTicked"), vm.Status);
        Assert.Same(model, vm.Model);
        Assert.False(vm.HasUnsavedFit);
    }

    [Fact]
    public async Task Add_files_reads_a_load_that_is_not_open_with_GMPs_reader_and_skips_what_it_cannot_use()
    {
        string name = WithCharges(2);
        string path = GmpLoads.Path_(name);
        using var session = LoadSession.Open(path);
        var vm = Sheet(session, name, out var settings);
        await Settled(vm);
        var first = PowderCalibration.Read(path);
        Assert.Single(vm.Loads);
        Assert.False(vm.Loads[0].Added);

        string folder = TestHome.NewFolder("calib-add");
        string copy = Path.Combine(folder, "Second day.grtload");
        File.Copy(path, copy);
        string bad = Path.Combine(folder, "bad.grtload");
        File.WriteAllText(bad, "not a load");
        var other = Measured.Value.FirstOrDefault(x => !x.Powder.Equals(first.Powder));
        var unmeasured = Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal)
            .First(p => Measured.Value.All(m => m.Name != Path.GetFileName(p)) && !p.Contains("shotshell", StringComparison.OrdinalIgnoreCase));
        var paths = new List<string> { copy, path, bad, unmeasured };
        if (other.Name != null) paths.Add(GmpLoads.Path_(other.Name));

        await vm.Add(paths);
        await Settled(vm);
        var added = Assert.Single(vm.Loads, l => l.Added);
        Assert.Equal("Second day.grtload", added.Name);
        Assert.Equal(Loc.F("Calib.FileCharges", first.Charges.Count), added.Detail);
        var notes = vm.Status.Split('\n');
        Assert.Contains(Loc.F("Calib.AlreadyListed", name), notes);
        Assert.Contains(Loc.F("Calib.CannotRead", "bad.grtload"), notes);
        Assert.Contains(Loc.F("Calib.NothingToFit", Path.GetFileName(unmeasured)), notes);
        if (other.Name != null) Assert.Contains(Loc.F("Calib.OtherPowder", other.Name, other.Powder.ToString()), notes);

        // both loads are in the offsets, in file and charge order, as GMP runs them
        int n = first.Charges.Count;
        var files = new[] { first, PowderCalibration.Read(copy) };
        var gmp = Calibration.Offsets(PowderModel.From(GrtLoadFile.Open(path).Xml), files, settings, TestContext.Current.CancellationToken);
        Assert.Equal(2 * n, vm.Rows.Count);
        Assert.Equal(gmp.Vmax, vm.Offsets!.Vmax);
        Assert.Equal(Loc.F("Calib.LoadsInTheFit", 2, 2, 2 * n, 2 * n), vm.LoadsText);

        // adding it again does nothing
        await vm.Add([copy]);
        Assert.Equal(2, vm.Loads.Count);
        Assert.Equal(Loc.F("Calib.AlreadyListed", "Second day.grtload"), vm.Status);

        // a load unticked is left out as if it were not there; its rows go with it
        added.Included = false;
        await Settled(vm);
        Assert.Equal(n, vm.Rows.Count);
        Assert.Equal(Calibration.Offsets(PowderModel.From(GrtLoadFile.Open(path).Xml), [first], settings, TestContext.Current.CancellationToken).Vmax, vm.Offsets!.Vmax);
        Assert.Equal(Loc.F("Calib.LoadsInTheFit", 1, 2, n, 2 * n), vm.LoadsText);
    }

    /// <summary>The "counted once" note goes when its file is unticked and comes back with it; the other notes stay.</summary>
    [Fact]
    public async Task The_counted_once_note_goes_with_its_file_and_comes_back()
    {
        string name = WithCharges(1), path = GmpLoads.Path_(name), folder = TestHome.NewFolder("calib-twice");
        using var session = LoadSession.Open(path);
        // the same measured tab once more: GMP's reader counts its charges once
        var doc = GrtLoadFile.Open(path);
        foreach (var m in doc.Xml.Descendants().Where(e => e.Name.LocalName.Equals("measurement", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var again = new XElement(m);
            again.SetAttributeValue("title", m.Attribute("title")?.Value + " again");
            m.Parent!.Add(again);
        }
        string twice = Path.Combine(folder, "twice.grtload"), bad = Path.Combine(folder, "bad.grtload");
        GrtLoadFile.Save(doc, twice);
        File.WriteAllText(bad, "not a load");
        int left = PowderCalibration.Read(twice).Duplicates;
        Assert.True(left > 0);

        var vm = Sheet(session, name, out _);
        await Settled(vm);
        await vm.Add([bad, twice]);
        string note = Loc.F("Calib.Duplicates", "twice.grtload", left);
        Assert.Contains(note, vm.Status);
        Assert.Contains("bad.grtload", vm.Status);
        var load = vm.Loads.Single(l => l.Name == "twice.grtload");
        load.Included = false;
        Assert.DoesNotContain("twice.grtload", vm.Status);
        Assert.Contains("bad.grtload", vm.Status);
        Assert.DoesNotContain("\n", vm.Status);   // no empty line where the note was
        load.Included = true;
        Assert.Contains(note, vm.Status);
        await Settled(vm);
    }

    [Fact]
    public async Task Files_still_being_read_when_the_sheet_closes_are_dropped()
    {
        string name = WithCharges(1);
        string path = GmpLoads.Path_(name);
        using var session = LoadSession.Open(path);
        var vm = Sheet(session, name, out var settings);
        string copy = Path.Combine(TestHome.NewFolder("calib-late"), "copy.grtload");
        File.Copy(path, copy);

        var adding = vm.Add([copy]);
        Assert.True(await vm.Close());
        await adding;
        Assert.Single(vm.Loads);

        // and a picked list that comes back after the sheet was opened again is not added to it
        var pick = new TaskCompletionSource<IReadOnlyList<string>>();
        vm.PickFiles = () => pick.Task;
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null));
        var add = vm.AddFilesCommand.ExecuteAsync(null);
        Assert.True(await vm.Close());
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null));
        pick.SetResult([copy]);
        await add;
        Assert.Single(vm.Loads);
    }
}

/// <summary>The calibration sheet's results, brought back as the app's UI thread brings them: one at a time, and never
/// seen half done. Run straight on the pool (Post = a => a), a result clears Computing, then sets the offsets, then the
/// rows; a test that waited for "not computing, offsets there" could read the rows before they were set (Rows[1] out of
/// range in about one run in eight). Settled reads the state under the same lock the result holds.</summary>
static class CalibGate
{
    public static CalibViewModel Gated(this CalibViewModel vm)
    {
        vm.Post = a => { lock (vm) a(); };
        return vm;
    }

    /// <summary>Waits for the newest offsets run to land: the sheet's own completion, not a poll.</summary>
    public static async Task Settled(CalibViewModel vm)
    {
        Task done;
        lock (vm) done = vm.Computed;
        await done.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        lock (vm) Assert.False(vm.Computing);
    }
}

/// <summary>A stand-in UI thread for a view model's Post: results queue up and the test runs them one at a time on its
/// own thread, waiting for each without polling.</summary>
sealed class Posted
{
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
    readonly SemaphoreSlim _ready = new(0);

    public void Add(Action a) { _queue.Enqueue(a); _ready.Release(); }

    /// <summary>Waits for the next posted result (a minute at most) and runs it here.</summary>
    public async Task RunNext()
    {
        Assert.True(await _ready.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken), "nothing was posted back");
        Assert.True(_queue.TryDequeue(out var a));
        a!();
    }
}
