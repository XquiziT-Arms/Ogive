using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Calib;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder Calibration fits Gordon's and Kolbe's models at the same time, as
/// OBT Auto Fit, with a tick box for each (both ticked at first); the table and warnings show one model at a time. Ported
/// from GMP's PowderCalibrationTwoModelTests. In the language collection: the status lines are compared with Loc.</summary>
[Collection("Language")]
public sealed class CalibTwoModelTests
{
    static readonly DateTime Day = new(2026, 12, 16);
    const string NoStart = "Not in the list";
    static readonly double KolbeBa = Bnp1Book.FromBookBa(0.5);

    static string FirstMeasured() =>
        Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal).Select(p =>
        {
            try { PowderCalibration.Read(p); return Path.GetFileName(p); }
            catch (InvalidDataException) { return null; }
        }).First(n => n != null)!;

    sealed record Sheet(CalibViewModel Vm, LoadSession Session, UserDb User, Bnp1PowderStore? Store, PowderName Key, List<string> Said) : IDisposable
    {
        public void Dispose() => Session.Dispose();
    }

    /// <summary>The sheet on a measured GMP load whose powder has a Kolbe Ba of 0.5 (book units) as the user's own line,
    /// and no original Ba, so a Kolbe fit starts from it.</summary>
    static async Task<Sheet> Open(InteriorModel model, bool kolbe = true)
    {
        string name = FirstMeasured();
        var session = LoadSession.Open(GmpLoads.Path_(name));
        session.Doc.Set("propellant", "pname", NoStart);
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        Bnp1PowderStore? store = null;
        if (kolbe)
        {
            store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("bnp1"), "bnp1-powders.json"));
            store.Set(key, new Bnp1Entry(Bnp1Base.Double, KolbeBa, "user", null, Day));
        }
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var said = new List<string>();
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary"), Say = said.Add, Today = () => Day }.Gated();
        vm.TextAsk.Override = (_, _, _) => Task.FromResult<string?>("My rifle");
        Assert.True(vm.Open(session, [(name, session)], new Settings { Model = model }, UnitSet.Metric, user, store));
        await CalibGate.Settled(vm);
        return new Sheet(vm, session, user, store, key, said);
    }

    static string[] Lines(CalibViewModel vm) => vm.Status.Split('\n');
    static string Named(string model) => Loc.F("Calib.ModelLog", Loc.T(model), "");
    static string FittedStart => Loc.T("Calib.FittedInRunsScore").Split("{0}")[0];
    static bool Moved(PowderModel a, PowderModel b) => Calibration.Lockable.Any(n => a.Get(n) != b.Get(n));

    [Fact]
    public async Task Both_ticked_Fit_fits_both_and_the_switch_shows_each()
    {
        using var s = await Open(InteriorModel.Bnp1);
        var vm = s.Vm;
        Assert.True(vm.FitGordons);
        Assert.True(vm.KolbeTicked);
        Assert.True(vm.CanShowBoth);
        Assert.True(vm.ShowKolbe);   // starts on the app's model
        Assert.Equal("", vm.KolbeNote);
        Assert.Equal("", vm.ModelWarning);
        var start = vm.Model!;
        string ba = vm.BnpText;

        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(Moved(start, vm.Model!));   // Gordon's fitted
        Assert.NotEqual(ba, vm.BnpText);        // Kolbe's fitted
        Assert.Contains(Lines(vm), l => l.StartsWith(Named("W79Model.Gordons") + FittedStart, StringComparison.Ordinal));
        Assert.Contains(Lines(vm), l => l.StartsWith(Named("W79Model.Kolbes") + FittedStart, StringComparison.Ordinal));
        Assert.True(vm.HasUnsavedFit);
        Assert.True(vm.CanShowBoth);
        Assert.True(vm.ShowKolbe);
        var kolbe = vm.Offsets!;
        Assert.False(vm.UseCommand.CanExecute(null));   // Use stays Gordon's only

        vm.ShowGordonsModelCommand.Execute(null);
        await CalibGate.Settled(vm);
        Assert.False(vm.ShowKolbe);
        Assert.NotNull(vm.Offsets);
        Assert.NotSame(kolbe, vm.Offsets);
        Assert.NotEqual(kolbe.Vmax?.Average, vm.Offsets!.Vmax?.Average);
        Assert.True(vm.UseCommand.CanExecute(null));
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task Kolbe_only_leaves_Gordons_alone_and_shows_Kolbe()
    {
        using var s = await Open(InteriorModel.Grt);
        var vm = s.Vm;
        Assert.False(vm.ShowKolbe);   // the app is in Gordon's model
        vm.FitGordons = false;
        Assert.True(vm.ShowKolbe);    // the one ticked is shown
        Assert.False(vm.CanShowBoth);
        await CalibGate.Settled(vm);
        var start = vm.Model!;
        string ba = vm.BnpText;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.Same(start, vm.Model);
        Assert.NotEqual(ba, vm.BnpText);
        Assert.StartsWith(FittedStart, Lines(vm)[0], StringComparison.Ordinal);   // one model: not named
        Assert.False(vm.CanShowBoth);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task Gordons_only_leaves_Kolbe_alone_and_shows_Gordons()
    {
        using var s = await Open(InteriorModel.Bnp1);
        var vm = s.Vm;
        vm.FitKolbe = false;
        Assert.False(vm.ShowKolbe);
        Assert.False(vm.CanShowBoth);
        await CalibGate.Settled(vm);
        var start = vm.Model!;
        string ba = vm.BnpText;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(Moved(start, vm.Model!));
        Assert.Equal(ba, vm.BnpText);
        Assert.StartsWith(FittedStart, Lines(vm)[0], StringComparison.Ordinal);
        Assert.NotNull(vm.Offsets);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task With_no_Kolbe_Ba_Kolbes_box_is_greyed_with_a_note_and_Fit_fits_Gordons_only()
    {
        using var s = await Open(InteriorModel.Grt, kolbe: false);
        var vm = s.Vm;
        Assert.False(vm.KolbeAvailable);
        Assert.False(vm.KolbeTicked);
        Assert.False(vm.CanTickKolbe);
        Assert.True(vm.FitKolbe);   // the user's choice comes back on a powder with a Ba
        Assert.Equal(Loc.T("AutoFit.KolbeHasNoBa"), vm.KolbeNote);
        Assert.Equal("", vm.Problem);
        Assert.Equal("", vm.ModelWarning);
        var start = vm.Model!;
        Assert.True(vm.FitCommand.CanExecute(null));
        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(Moved(start, vm.Model!));
        Assert.Equal("", vm.BnpText);
        Assert.StartsWith(FittedStart, Lines(vm)[0], StringComparison.Ordinal);

        // only Kolbe's box left, and it is greyed: nothing to fit
        vm.FitGordons = false;
        Assert.False(vm.FitCommand.CanExecute(null));
        Assert.Equal(Loc.T("AutoFit.TickAModel"), vm.ModelWarning);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task Nothing_ticked_Fit_is_off_with_a_warning()
    {
        using var s = await Open(InteriorModel.Grt);
        var vm = s.Vm;
        Assert.True(vm.FitCommand.CanExecute(null));
        vm.FitGordons = false;
        vm.FitKolbe = false;
        Assert.False(vm.FitCommand.CanExecute(null));
        Assert.Equal(Loc.T("AutoFit.TickAModel"), vm.ModelWarning);
        Assert.True(vm.HasModelWarning);
        vm.FitKolbe = true;
        Assert.True(vm.FitCommand.CanExecute(null));
        Assert.Equal("", vm.ModelWarning);

        // the next sheet starts with both ticked again
        Assert.True(await vm.Close());
        Assert.True(vm.Open(s.Session, [("again", s.Session)], new Settings(), UnitSet.Metric, s.User, s.Store));
        await CalibGate.Settled(vm);
        Assert.True(vm.FitGordons && vm.FitKolbe);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task Both_fitted_Save_saves_both_and_Undo_takes_each_back()
    {
        using var s = await Open(InteriorModel.Bnp1);
        var vm = s.Vm;
        await vm.FitCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Single(s.User.Entries("propellant"));   // Gordon's: in the user database
        var line = Assert.Single(s.Store!.Lines(s.Key), l => l.Name == "My rifle");   // Kolbe's: a User line
        Assert.Equal("fitted", line.Source);
        Assert.Equal(2, s.Said.Count);
        Assert.StartsWith(Loc.T("Calib.SavedToYourEntriesAs").Split("{0}")[0], s.Said[0], StringComparison.Ordinal);
        Assert.Equal(Loc.F("Calib.Bnp1BurnRateSavedFor", s.Key + ": My rifle"), s.Said[1]);
        Assert.False(vm.HasUnsavedFit);

        vm.UndoCommand.Execute(null);   // Kolbe's line first, whichever model is shown
        Assert.DoesNotContain(s.Store.Lines(s.Key), l => l.Name == "My rifle");
        Assert.True(vm.HasUnsavedFit);
        vm.ShowGordonsModelCommand.Execute(null);
        await CalibGate.Settled(vm);
        vm.UndoCommand.Execute(null);   // then Gordon's copy
        Assert.Empty(s.User.Entries("propellant"));
        Assert.EndsWith(Loc.T("Calib.UndoneCopy").Split("{0}")[1], s.Said[^1], StringComparison.Ordinal);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task A_fit_that_did_not_help_is_not_saved()
    {
        using var s = await Open(InteriorModel.Grt);
        var vm = s.Vm;
        foreach (var p in vm.Params) p.Locked = true;   // Gordon's fit can move nothing
        var start = vm.Model!;
        string ba = vm.BnpText;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.False(Moved(start, vm.Model!));
        Assert.Contains(Loc.T("AutoFit.GordonsNotSaved"), Lines(vm));
        Assert.NotEqual(ba, vm.BnpText);   // Kolbe's helped

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Empty(s.User.Entries("propellant"));   // Gordon's left out
        Assert.Contains(s.Store!.Lines(s.Key), l => l.Name == "My rifle");   // Kolbe's saved
        Assert.Equal(Loc.T("AutoFit.GordonsNotSaved"), vm.Status);
        Assert.False(vm.HasUnsavedFit);
        Assert.True(await vm.Close());
    }
}
