using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Group;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder synthesis gives GMP's result, and a shot group made in Ogive is stored the way GMP
/// stores it, so the load round-trips through a file and GMP's reader.</summary>
public sealed class SynthGroupTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>The load's own powder as a database row: GMP's columns, read from the load.</summary>
    static PowderRow OwnPowder(LoadDocument doc)
    {
        var values = DbEntry.FromLoad("propellant", doc).ToDictionary(x => x.Column, x => x.Value);
        return new PowderRow(PowderSearch.OfLoad(doc), true, c => values.GetValueOrDefault(c, ""));
    }

    [Fact]
    public async Task Synthesis_finds_the_charge_GMPs_PowderSynthesis_finds()
    {
        var doc = GrtLoadFile.Open(Example);
        var xml = doc.Snapshot();
        var settings = new Settings();
        double p0 = Interior.Run(xml, settings).MaxPressure;
        // a pressure 3 % under the load's own, ±8 %: the search moves the charge
        var targets = new SynthTargets(P: new(p0 * 0.97, p0 * 0.89, p0 * 1.05));
        var row = OwnPowder(doc);

        var run = await PowderSynth.RunAsync(xml, settings, targets.Normalized(), new SynthFilters(), [row], ct: TestContext.Current.CancellationToken);
        var gmp = PowderSynthesis.Compute(PowderSynthesis.WithPropellant(xml, row.Get), settings, targets, TestContext.Current.CancellationToken);

        Assert.False(run.Cancelled);
        Assert.Null(gmp.Error);
        var hit = Assert.Single(run.Hits);
        Assert.Equal(0, run.Discarded);
        Assert.Equal(gmp.ChargeKg, hit.ChargeKg, 12);
        Assert.Equal(gmp.Result!.MaxPressure, hit.Result.MaxPressure, 6);
        Assert.Equal(gmp.Result.MuzzleVelocity, hit.Result.MuzzleVelocity, 6);
        Assert.Equal(gmp.Result.MuzzleTime, hit.Result.MuzzleTime, 9);
        Assert.True(hit.ChargeKg < GrtLoad.Parse(xml).P.mc);   // less pressure: less powder
        Assert.False(hit.Marks.P.Out);

        // as a new load: the found charge in a copy, the original untouched
        var opened = PowderSynth.LoadWith(xml, hit);
        Assert.Equal(hit.ChargeKg, LoadEdit.GetBase(opened, Fields.Charge), 12);
        Assert.Equal(GrtLoad.Parse(xml).P.mc, LoadEdit.GetBase(doc, Fields.Charge), 12);
    }

    [Fact]
    public void Synthesis_finds_powders_near_the_loads_own_factor()
    {
        var doc = GrtLoadFile.Open(Example);
        var own = OwnPowder(doc);
        var far = own with { Info = own.Info with { Brp = own.Info.Brp * 1.5, Name = "far" } };
        var found = PowderSynth.Find(doc, [own, far], PowderFactor.Combined, 50, PowderRange.Both, PowderSource.All);
        Assert.Contains(own, found);
        Assert.DoesNotContain(far, found);
    }

    static ShotGroupSheet Shot(ShotGroupSheet sheet, params (double Right, double Up)[] mm)
    {
        var g = sheet.Groups[0];
        foreach (var (r, u) in mm) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
        return sheet with { Groups = [g, .. sheet.Groups.Skip(1)] };
    }

    [Fact]
    public void A_shot_group_round_trips_through_the_file_and_GMPs_reader()
    {
        var doc = GrtLoadFile.Open(Example);
        int before = LoadAppendix.Read(doc).Count;
        var sheet = Shot(ShotGroups.NewSheet("Sheet 1", "Group 1", 91.44), (0, 0), (10, 5), (-6, 12), (3, -8));
        long id = ShotGroups.Add(doc, sheet);
        // then changed in place: a flyer, the point of aim, a second group left off the card
        var g = sheet.Groups[0];
        g = g with { Points = [.. g.Points.Select((p, i) => i == 3 ? p with { Flyer = true } : p), new ShotPoint(0.5, 0.45) { PointOfAim = true }] };
        sheet = sheet with { Groups = [g, new ShotGroup("Group 2") { ShowInReport = false, Points = [new ShotPoint(0.3, 0.3)] }] };
        Assert.True(ShotGroups.Write(doc, id, sheet));

        string path = Path.Combine(TestHome.NewFolder("groups"), "group.grtload");
        GrtLoadFile.Save(doc, path);
        var back = GrtLoadFile.Open(path);

        Assert.Equal(before + 1, LoadAppendix.Read(back).Count);
        var read = Assert.Single(ShotGroups.Sheets(back));
        // GMP's own reader on the stored tab gives the same sheet
        var tab = LoadAppendix.Read(back).OfType<ShotGroupTab>().Single();
        var gmp = ShotGroupFile.Sheet(LoadAppendix.Element(back, tab.Position)!);
        foreach (var s in new[] { read.Sheet, gmp })
        {
            Assert.Equal("Sheet 1", s.Title);
            Assert.Equal(91.44, s.ShootDistanceM, 9);
            Assert.Equal(sheet.RefDistanceMm, s.RefDistanceMm, 9);
            Assert.Equal(sheet.Picture!.Data, s.Picture!.Data);
            Assert.Equal(2, s.Groups.Count);
            Assert.Equal(sheet.Groups[0].Points.Count, s.Groups[0].Points.Count);
            for (int i = 0; i < s.Groups[0].Points.Count; i++)
            {
                Assert.Equal(sheet.Groups[0].Points[i].X, s.Groups[0].Points[i].X, 9);
                Assert.Equal(sheet.Groups[0].Points[i].Y, s.Groups[0].Points[i].Y, 9);
                Assert.Equal(sheet.Groups[0].Points[i].Flyer, s.Groups[0].Points[i].Flyer);
                Assert.Equal(sheet.Groups[0].Points[i].PointOfAim, s.Groups[0].Points[i].PointOfAim);
            }
            Assert.False(s.Groups[1].ShowInReport);
        }
        // the figures: 4 shots less the flyer, ES across (10, 5) and (-6, 12)
        var f = ShotGroups.Figures(read.Sheet, read.Sheet.Groups[0])!;
        Assert.Equal(3, f.Count);
        Assert.True(f.HasScale);
        Assert.Equal(Math.Sqrt(16 * 16 + 7 * 7), f.EsMm, 6);
        Assert.Equal(ShotGroups.TargetMm / ShotGroups.TargetPx, read.Sheet.MmPerPixelOf(read.Sheet.Groups[0]), 9);

        // and a second save of the reopened load changes nothing in the tab
        string again = Path.Combine(TestHome.NewFolder("groups2"), "group.grtload");
        GrtLoadFile.Save(back, again);
        Assert.Equal(LoadAppendix.Element(back, tab.Position)!.ToString(), LoadAppendix.Element(GrtLoadFile.Open(again), tab.Position)!.ToString());

        // on the card only once the tab is ticked "Show in report", as in GMP's report (a new tab is not); the
        // per-group flag is GMP's to keep, and GMP's report never reads it
        Assert.False(read.ShowInReport);
        Assert.Null(CardExtras.ShotGroup(back, imperial: false));
        Assert.True(ShotGroups.SetShowInReport(back, read.Id, true));
        Assert.True(Assert.Single(ShotGroups.Sheets(back)).ShowInReport);
        Assert.True(LoadAppendix.Read(back).OfType<ShotGroupTab>().Single().ShowInReport);
        var card = CardExtras.ShotGroup(back, imperial: false)!;
        Assert.Equal("Sheet 1", card.Title);
        Assert.Equal(2, card.Lines.Count);
        Assert.Equal(Loc.F("CardExtra.ShotsLine", 3), card.Lines[0].Shots);
        back.Undo();
        Assert.Null(CardExtras.ShotGroup(back, imperial: false));
    }

    [Fact]
    public void The_shot_group_screen_writes_each_click_as_one_undo_step()
    {
        using var session = LoadSession.Open(Example);
        var vm = new GroupViewModel();
        vm.Open(session, imperial: false);
        Assert.True(vm.NoSheet);
        vm.NewSheetCommand.Execute(null);
        Assert.True(vm.HasSheet && vm.HasPicture && vm.HasScale);

        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.55, 0.47, remove: false);
        vm.RightText = "-4";
        vm.UpText = "6";
        vm.AddTypedCommand.Execute(null);
        Assert.Equal("", vm.Problem);
        Assert.Equal(3, vm.Shots.Count);
        Assert.True(vm.HasFigures);
        var typed = ShotGroups.ToMm(vm.Sheet!, vm.Group, vm.Group!.Points[2]);
        Assert.Equal(-4, typed.RightMm, 6);
        Assert.Equal(6, typed.UpMm, 6);

        vm.UsePoaCommand.Execute(null);
        vm.Pick(0.5, 0.52, remove: false);
        Assert.NotNull(vm.Group!.Poa);
        Assert.Equal(3, vm.Shots.Count);

        vm.ToggleFlyerCommand.Execute(vm.Shots[1]);
        Assert.True(vm.Group!.Points[1].Flyer);
        vm.Pick(0.5, 0.5, remove: true);
        Assert.Equal(2, vm.Shots.Count);

        // the load holds it as GMP does
        Assert.Single(ShotGroups.Sheets(session.Doc));

        // an undo while the sheet is open shows at once, and the next click builds on the load as it is now
        session.Undo();
        Assert.Equal(3, vm.Shots.Count);
        vm.UseShotsCommand.Execute(null);
        vm.Pick(0.6, 0.6, remove: false);
        Assert.Equal(4, vm.Shots.Count);
        Assert.Equal(4, ShotGroups.Sheets(session.Doc)[0].Sheet.Groups[0].Points.Count(p => !p.PointOfAim));
    }

    [Fact]
    public void The_shot_group_distance_is_written_once_and_never_rewritten_while_typed()
    {
        using var session = LoadSession.Open(Example);
        var vm = new GroupViewModel();
        vm.Open(session, imperial: false);
        vm.NewSheetCommand.Execute(null);
        double Stored() => ShotGroups.Sheets(session.Doc)[0].Sheet.ShootDistanceM;
        Assert.Equal("100", vm.DistanceText);

        // the view hands the text over once, on Enter or lost focus: one undo step
        vm.DistanceText = "300";
        Assert.Equal(300, Stored(), 9);
        session.Undo();
        Assert.Equal(100, Stored(), 9);
        Assert.Equal("100", vm.DistanceText);

        // a bad value puts back the old text and writes nothing
        vm.DistanceText = "abc";
        Assert.Equal("100", vm.DistanceText);
        Assert.Equal(100, Stored(), 9);

        // GMP's "0.##": 100 m reads 109.36 yd, and what is typed stays as typed
        vm.Open(session, imperial: true);
        Assert.Equal((100 / 0.9144).ToString("0.##", Loc.Culture), vm.DistanceText);
        vm.DistanceText = "100.5";
        Assert.Equal(100.5 * 0.9144, Stored(), 9);
        Assert.Equal("100.5", vm.DistanceText);
        vm.Pick(0.5, 0.5, remove: false);
        Assert.Equal("100.5", vm.DistanceText);
        vm.Open(session, imperial: false);
        Assert.Equal("91.9", vm.DistanceText);
    }

    [Fact]
    public void The_shot_group_tick_sets_the_tabs_show_in_report_as_GMP_does()
    {
        using var session = LoadSession.Open(Example);
        var vm = new GroupViewModel();
        vm.Open(session, imperial: false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.52, 0.5, remove: false);
        Assert.False(vm.ShowOnCard);
        Assert.Null(CardExtras.ShotGroup(session.Doc, false));

        vm.ShowOnCard = true;
        Assert.True(LoadAppendix.Read(session.Doc).OfType<ShotGroupTab>().Single().ShowInReport);
        Assert.NotNull(CardExtras.ShotGroup(session.Doc, false));
        session.Undo();   // one undo step, and the open sheet follows it
        Assert.False(vm.ShowOnCard);
        Assert.Null(CardExtras.ShotGroup(session.Doc, false));
    }

    [Fact]
    public void A_GMP_sheet_with_no_group_opens_on_Group_1()
    {
        using var session = LoadSession.Open(Example);
        var empty = ShotGroups.NewSheet("Empty", "x") with { Groups = [] };
        ShotGroups.Add(session.Doc, empty);
        var vm = new GroupViewModel();
        vm.Open(session, imperial: false);
        Assert.NotNull(vm.Group);
        Assert.Equal(Loc.F("Group.GroupName", 1), vm.Group!.Name);
        vm.Pick(0.5, 0.5, remove: false);
        Assert.Single(ShotGroups.Sheets(session.Doc)[0].Sheet.Groups[0].Points);
    }

    [Fact]
    public async Task Open_as_load_builds_on_the_load_the_results_were_found_for()
    {
        using var session = LoadSession.Open(Example);
        var vm = new Ogive.Features.Synth.SynthViewModel();
        (XDocument Load, SynthHit Hit)? opened = null;
        vm.OpenLoad = (load, hit) => opened = (load, hit);
        var row = OwnPowder(session.Doc);
        vm.Open(session, new Settings(), [row], UnitSet.Metric);
        string original = session.Doc.Snapshot().ToString();
        double p0 = Interior.Run(session.Doc.Snapshot(), new Settings()).MaxPressure;
        vm.P.Enabled = true;
        var bar = UnitSet.Metric.Result(Quantity.Pressure);
        vm.P.TargetText = bar.FromBase(p0 * 0.97).ToString("0", Loc.Culture);
        vm.P.MinText = bar.FromBase(p0 * 0.89).ToString("0", Loc.Culture);
        vm.P.MaxText = bar.FromBase(p0 * 1.05).ToString("0", Loc.Culture);
        vm.AddCommand.Execute(new Ogive.Features.Synth.SynthPowder(row, "own", ""));
        await vm.StartCommand.ExecuteAsync(null);
        var line = Assert.Single(vm.Results);

        // the load is edited behind the results: Open as load still builds on the load they were found for
        LoadEdit.SetBase(session.Doc, Fields.Oal, LoadEdit.GetBase(session.Doc, Fields.Oal) - 0.001);
        vm.OpenResultCommand.Execute(line);
        Assert.Equal(original, opened!.Value.Load.ToString());
        var doc = PowderSynth.LoadWith(opened.Value.Load, opened.Value.Hit);
        Assert.Equal(LoadEdit.GetBase(GrtLoadFile.Open(Example), Fields.Oal), LoadEdit.GetBase(doc, Fields.Oal), 12);

        // reopened on the changed load, the old results are gone; reopened unchanged, they stay
        vm.Close();
        vm.Open(session, new Settings(), [row], UnitSet.Metric);
        Assert.Empty(vm.Results);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Single(vm.Results);
        vm.Close();
        vm.Open(session, new Settings(), [row], UnitSet.Metric);
        Assert.Single(vm.Results);
    }

    [Fact]
    public void Open_as_load_leaves_out_the_originals_measurements_and_shot_groups()
    {
        var doc = GrtLoadFile.Open(Example);
        doc.AddAppendixTab(MeasurementEdit.AddCharge(MeasurementEdit.NewTab(), 0.0026));
        ShotGroups.Add(doc, ShotGroups.NewSheet("S", "G"));
        int notes = LoadAppendix.Read(doc).Count(t => t is not (MeasurementTab or ShotGroupTab));
        var hit = new SynthHit("own", OwnPowder(doc), 0.0025, Interior.Run(doc.Snapshot(), new Settings()), default, PressureLevel.Ok);
        var made = PowderSynth.LoadWith(doc.Snapshot(), hit);
        Assert.Empty(LoadAppendix.Read(made).OfType<MeasurementTab>());
        Assert.Empty(LoadAppendix.Read(made).OfType<ShotGroupTab>());
        Assert.Equal(notes, LoadAppendix.Read(made).Count);
    }

    [Fact]
    public void The_card_offers_each_extra_only_when_the_load_has_it()
    {
        var doc = GrtLoadFile.Open(Example);
        Assert.Empty(LoadAppendix.Read(doc).OfType<MeasurementTab>());
        Assert.Null(CardExtras.Measurements(doc, UnitSet.Metric));
        Assert.Null(CardExtras.ShotGroup(doc, false));

        // a made-up series: 8 charges of 3 shots, one charge left out of the report, one with no shots
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < 9; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            if (c == 8) continue;
            for (int k = 0; k < 3; k++)
            {
                tab = MeasurementEdit.AddShot(tab, c);
                tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k);
            }
        }
        tab.Elements().Where(e => e.Name.LocalName.Equals("charge", StringComparison.OrdinalIgnoreCase)).ElementAt(2).SetAttributeValue("showinreport", "false");
        long id = doc.AddAppendixTab(tab);

        // GMP's new tab is not ticked "Show in report", and its report (and so the card) leaves it out until it is
        Assert.Null(CardExtras.Measurements(doc, UnitSet.Metric));
        Assert.True(Measurements.SetShowInReport(doc, id, true));
        var m = CardExtras.Measurements(doc, UnitSet.Metric)!;
        Assert.Equal(6, m.Rows.Count);        // 7 charges count; 6 fit
        Assert.Equal(1, m.More);
        Assert.All(m.Rows, r => Assert.Equal("3", r.Shots));
        Assert.Equal("–", m.Rows[0].Pressure);   // velocities only: no pressure column
        Assert.False(m.HasPressure);
        Assert.Null(CardExtras.ShotGroup(doc, false));
    }

    [Fact]
    public void A_charge_with_pressures_and_no_velocities_is_on_the_card()
    {
        var doc = GrtLoadFile.Open(Example);
        var tab = MeasurementEdit.AddCharge(MeasurementEdit.NewTab(), 0.0026);
        for (int k = 0; k < 2; k++)
        {
            tab = MeasurementEdit.AddShot(tab, 0);
            tab = MeasurementEdit.SetShotPressure(tab, 0, k, 3500 + 50 * k);
        }
        long id = doc.AddAppendixTab(tab);
        Measurements.SetShowInReport(doc, id, true);

        var m = CardExtras.Measurements(doc, UnitSet.Metric)!;
        var row = Assert.Single(m.Rows);
        Assert.Equal("2", row.Shots);
        Assert.Equal("–", row.Velocity);
        Assert.Equal("–", row.Sd);
        Assert.Equal("–", row.Es);
        Assert.NotEqual("–", row.Pressure);
        Assert.True(m.HasPressure);
    }
}
