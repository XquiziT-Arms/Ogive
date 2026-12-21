using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>The Spreads sheet. Spreads typed in the user's units are kept per load in spreads.json (one
/// undo step each), a run shows a model estimate, and a result that comes after the sheet closed or the run was
/// cancelled is never written into it.</summary>
public class Round15SpreadsSheetTests
{
    static int _copies;
    static LoadSession OpenCopy(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("spreads-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    sealed class Sheet : IDisposable
    {
        public readonly SpreadsViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, UnitSet? units = null, SideStore? store = null)
        {
            Load = load;
            Store = store ?? new SideStore(TestHome.NewFolder("spreads-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.NewSeed = () => 777;
            Vm.Open(units ?? UnitSet.Metric);
        }
        public SpreadRow Row(McInput input) => Vm.Rows.Single(r => r.Input == input);
        public LoadSpreads? Stored => SideStore.ReadOne(SpreadStore.Kind, Store.PathOf(SpreadStore.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? SpreadStore.LoadOf(f, link) : null;
        public void Dispose() => Load?.Dispose();
    }

    [Fact]
    public void A_spread_typed_in_grains_is_kept_in_the_base_unit_and_shows_again_in_either_unit_system()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        var charge = sheet.Row(McInput.Charge);
        Assert.Equal("gr", charge.UnitText);
        charge.On = true;
        charge.SdText = "0.1";
        Assert.False(charge.Bad);
        Assert.True(vm.Commit());
        var kept = sheet.Stored!;
        Assert.True(kept.Charge.On);
        Assert.Equal(0.1 * Format.ChargeUnit(UnitSet.Imperial).Factor, kept.Charge.Sd, 15);
        Assert.Equal(MonteCarlo.DefaultSamples, kept.Samples);
        vm.SetUnits(UnitSet.Metric);
        Assert.Equal(Format.Label(Format.ChargeUnit(UnitSet.Metric)), sheet.Row(McInput.Charge).UnitText);
        Assert.Equal((0.1 * Format.ChargeUnit(UnitSet.Imperial).Factor / Format.ChargeUnit(UnitSet.Metric).Factor).ToString("0.####", Loc.Culture),
            sheet.Row(McInput.Charge).SdText);
        // two steps (on, then the SD): undo goes back one at a time
        vm.Undo();
        Assert.Equal("", sheet.Row(McInput.Charge).SdText);
        Assert.True(sheet.Row(McInput.Charge).On);
        vm.Redo();
        Assert.NotEqual("", sheet.Row(McInput.Charge).SdText);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void A_box_that_does_not_read_keeps_the_sheet_open_and_is_not_written()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        sheet.Row(McInput.Seating).SdText = "-1";
        Assert.True(sheet.Row(McInput.Seating).Bad);
        vm.SamplesText = "50";
        Assert.True(vm.SamplesBad);
        Assert.True(vm.HasDraft);
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Null(sheet.Stored);
        sheet.Row(McInput.Seating).SdText = "999";   // past what Ogive keeps (10 mm)
        Assert.True(sheet.Row(McInput.Seating).Bad);
        sheet.Row(McInput.Seating).SdText = "";
        vm.SamplesText = "2500";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(2500, sheet.Stored!.Samples);
    }

    /// <summary>18 was taken as the bullet's spread and 180 was not, with no word why; the user
    /// had typed the bullet's own weight. The box now says why it does not read, and a spread of 5 % or more of the load's own
    /// value is pointed out (it reads, it is kept), with the load's value beside it.</summary>
    [Fact]
    public void A_spread_that_is_the_value_itself_says_why()
    {
        Loc.Use("en");
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var bullet = sheet.Row(McInput.BulletWeight);
        Assert.Equal("gr", bullet.UnitText);
        Assert.Equal("HOW MUCH EACH VARIES (1 SD)", Loc.T("Spreads.SpreadCaps"));
        Assert.EndsWith("Type how much it varies.", bullet.OwnText);
        Assert.True(bullet.Own > 0);
        double ownGr = bullet.Own / Format.UnitOf(MonteCarlo.Field(McInput.BulletWeight), UnitSet.Imperial).Factor;

        bullet.SdText = "0.3";   // a real spread: nothing said
        Assert.False(bullet.Bad);
        Assert.False(bullet.HasBadText);
        Assert.False(bullet.HasLargeText);

        bullet.SdText = "180";   // past the 10 g kept: refused, and the line says the most it takes
        Assert.True(bullet.Bad);
        Assert.Equal("Too big for a spread: at most 154.32 gr.", bullet.BadText);
        Assert.False(bullet.HasLargeText);

        bullet.SdText = "abc";
        Assert.Equal("Type a number, 0 or more.", bullet.BadText);

        bullet.SdText = (ownGr * 0.1).ToString("0.#", Loc.Culture);   // reads, but a tenth of the bullet
        Assert.False(bullet.Bad);
        Assert.False(bullet.HasBadText);
        Assert.True(bullet.HasLargeText);
        Assert.StartsWith("That is a lot for a load with ", bullet.LargeText);
        Assert.Contains(" gr: type how much it varies, not the value.", bullet.LargeText);
        Assert.True(sheet.Vm.Commit());   // kept as typed: the line only points it out

        // the powder temperature has no own value to compare with
        var temp = sheet.Row(McInput.Temperature);
        temp.SdText = "20";
        Assert.False(temp.HasLargeText);
    }

    [Fact]
    public async Task A_run_shows_a_model_estimate_with_the_seed_and_the_counts()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        sheet.Row(McInput.Charge).On = true;
        sheet.Row(McInput.Charge).SdText = "0.005";
        vm.SamplesText = "200";
        Assert.True(vm.Commit());
        Assert.Equal(777, sheet.Stored!.Seed);
        await vm.Run();
        Assert.True(vm.HasResult && vm.HasStats);
        var r = vm.Result!;
        Assert.Equal(200, r.Samples);
        Assert.Equal(777, r.Seed);
        Assert.Equal(Loc.F("Spreads.ResultHeader", Format.Number(200, 0), "777"), vm.ResultHeader);
        Assert.Equal(Format.In(r.VelocityStats!.Mean, UnitSet.Metric.Result(Quantity.Velocity), 0), vm.VelocityMean);
        Assert.Equal(Format.In(r.PressureStats!.P95, UnitSet.Metric.Result(Quantity.Pressure), 0), vm.PressureP95);
        Assert.Equal(Loc.F("Spreads.Counts", Format.Number(r.Ran, 0), Format.Number(r.Refused, 0), Format.Number(r.OutOfRange, 0)), vm.CountsText);
        Assert.Contains(sheet.Said, s => s.StartsWith(Loc.T("Spreads.ModelEstimate"), StringComparison.Ordinal));
        // the same run again from the stored seed gives the same numbers
        string sd = vm.VelocitySd;
        await vm.Run();
        Assert.Equal(sd, vm.VelocitySd);
        // a new seed clears the result (it belongs to the old seed)
        vm.NewSeed = () => 778;
        vm.ReRoll();
        Assert.False(vm.HasResult);
        Assert.Null(vm.Result);
        Assert.Equal(778, sheet.Stored!.Seed);
        // so does a change of a spread
        await vm.Run();
        Assert.True(vm.HasResult);
        sheet.Row(McInput.Temperature).On = true;
        Assert.False(vm.HasResult);
        // the load itself is never changed
        Assert.False(sheet.Load!.Changed);
    }

    [Fact]
    public async Task A_result_that_comes_after_the_sheet_closed_is_dropped()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var gate = new TaskCompletionSource();
        vm.RunWork = async work => { await gate.Task; return work(); };
        vm.SamplesText = "100";
        var run = vm.Run();
        Assert.True(vm.Running);
        Assert.False(vm.CanEdit);
        vm.Close();
        Assert.False(vm.IsOpen);
        gate.SetResult();
        await run;
        Assert.Null(vm.Result);
        Assert.False(vm.HasResult);
        Assert.Equal("", vm.RunNote);
        Assert.Empty(sheet.Said);
        // opened again: no result from that run either
        vm.Open(UnitSet.Metric);
        Assert.False(vm.HasResult);
        Assert.False(vm.Running);
        Assert.True(vm.CanRun);
    }

    [Fact]
    public async Task Cancel_stops_the_run_and_shows_nothing_from_it()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        sheet.Row(McInput.Charge).On = true;
        sheet.Row(McInput.Charge).SdText = "0.01";
        vm.SamplesText = "10000";
        Assert.True(vm.Commit());
        var started = new TaskCompletionSource();
        vm.RunWork = work => Task.Run(() => { started.SetResult(); return work(); });
        var run = vm.Run();
        await started.Task;
        vm.Cancel();
        await run;
        Assert.False(vm.Running);
        Assert.False(vm.HasResult);
        Assert.Equal(Loc.T("Spreads.Cancelled"), vm.RunNote);
        Assert.True(vm.CanRun);
        Assert.True(vm.IsOpen);
    }

    [Fact]
    public void An_unsaved_load_keeps_its_spreads_while_the_sheet_is_open_and_writes_no_file()
    {
        using var sheet = new Sheet(LoadSession.New());
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Spreads.NotSaved"), vm.LoadNote);
        Assert.False(vm.CanUndo);
        sheet.Row(McInput.Charge).On = true;
        sheet.Row(McInput.Charge).SdText = "0.01";
        Assert.True(vm.Commit());
        Assert.True(sheet.Row(McInput.Charge).On);
        Assert.Equal("0.01", sheet.Row(McInput.Charge).SdText);
        Assert.True(vm.CurrentSpreads.Charge.Varies);
        Assert.Equal(777, vm.CurrentOptions.Seed);
        Assert.False(File.Exists(sheet.Store.PathOf(SpreadStore.Name)));
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.False(sheet.Row(McInput.Charge).On);
    }

    [Fact]
    public void With_no_load_open_the_sheet_says_so_and_cannot_run()
    {
        using var sheet = new Sheet(null);
        Assert.Equal(Loc.T("Spreads.NoLoad"), sheet.Vm.LoadNote);
        Assert.False(sheet.Vm.CanRun);
        sheet.Vm.Rows[0].On = true;
        Assert.False(File.Exists(sheet.Store.PathOf(SpreadStore.Name)));
    }

    [Fact]
    public void A_range_day_linked_to_the_load_can_centre_the_powder_temperature()
    {
        using var sheet = new Sheet(OpenCopy());
        var link = LoadLinks.For(sheet.Load!)!;
        var days = RangeDays.Open(sheet.Store);
        Assert.True(days.Change(f =>
        {
            f.Days.Add(new RangeDay { Id = "cold", Date = "2026-12-01", AmmoTemp = RangeDay.Measured, AmmoTempC = -5, Load = link });
            f.Days.Add(new RangeDay { Id = "other", Date = "2026-12-02", AmmoTemp = RangeDay.Measured, AmmoTempC = 30,
                Load = LoadLinks.Of("/elsewhere.grtload", new LoadIdentity("X", "Y", "Z", "other")) });
        }, out _));
        var vm = sheet.Vm;
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.True(vm.HasDays);
        Assert.Equal(["", "cold"], vm.DayChoices.Select(d => d.Id));
        vm.ChooseDay(vm.DayChoices[1]);
        Assert.Equal("cold", sheet.Stored!.Day);
        Assert.Equal(-5, vm.CurrentOptions.CentreTempC);
        Assert.True(vm.DayChoices[1].On);
    }

    [Fact]
    public void Step_Bs_regions_stay_hidden_until_they_draw_something()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.HasTabs);   // The Distribution tab shows
        Assert.True(vm.IsResultTab);
        Assert.Equal([SpreadsViewModel.ResultTab, SpreadsViewModel.DistributionTab, SpreadsViewModel.BudgetTab], vm.Tabs.Select(t => t.Id));
        Assert.True(vm.Tabs[1].Shown);
        vm.ChooseTab(vm.Tabs[2]);
        Assert.True(vm.IsBudgetTab);
        vm.Open(UnitSet.Metric);
        Assert.True(vm.IsResultTab);
    }
}
