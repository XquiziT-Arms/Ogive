using System.Globalization;
using Grt.Core;
using Grt.Core.Import;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.AutoFit;
using Ogive.Features.Calib;
using Ogive.Features.Measure;
using Xunit;

namespace Ogive.Tests;

/// <summary>0.7: a load's measured shots kept as GMP keeps them, Chrono vs Sim, Powder Calibration and OBT Auto Fit,
/// each giving GMP's own result on GMP's example loads.</summary>
public sealed class FitTests
{
    /// <summary>GMP's example loads that carry a usable measured charge, by name.</summary>
    static readonly Lazy<IReadOnlyList<string>> Measured = new(() => Directory.GetFiles(GmpLoads.Folder, "*.grtload")
        .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
        .Where(n => ChronoSim.Usable(Measurements.Sheets(GrtLoadFile.Open(GmpLoads.Path_(n!))).SelectMany(s => s.Charges).ToList()))
        .Select(n => n!).ToList());

    static string FirstMeasured()
    {
        Assert.NotEmpty(Measured.Value);
        return Measured.Value[0];
    }

    static LoadSession Session(string name) => new(GrtLoadFile.Open(GmpLoads.Path_(name)), live: false);

    // ---- Measurements -------------------------------------------------------------------------------------------

    [Fact]
    public void Measured_shots_round_trip_through_a_grtload_as_GMP_reads_them()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        int before = Measurements.Sheets(doc).Count;
        long id = Measurements.NewSheet(doc, "Ladder day");
        int c = Measurements.AddCharge(doc, id);
        Assert.True(Measurements.SetChargeName(doc, id, c, "41.5"));
        Assert.True(Measurements.SetChargeMass(doc, id, c, 41.5 * Units.Grain));
        Assert.True(Measurements.AddShots(doc, id, c, [(820.5, 4100.0), (823.25, null), (818.0, null)]));
        Assert.True(Measurements.SetShotExcluded(doc, id, c, 2, true));

        string file = Path.Combine(TestHome.NewFolder("measure"), "round trip.grtload");
        GrtLoadFile.Save(doc, file);

        // GMP's own reader, on the file as written
        var back = GrtLoadFile.Open(file);
        var tabs = LoadAppendix.Read(back).OfType<MeasurementTab>().ToList();
        Assert.Equal(before + 1, tabs.Count);
        var tab = tabs.Single(t => t.Id == id);
        Assert.Equal("Ladder day", tab.Title);
        var charge = Assert.Single(tab.Charges);
        Assert.Equal("41.5", charge.Name);
        Assert.Equal(41.5 * Units.Grain, charge.MassKg, 9);
        Assert.Equal([820.5, 823.25, 818.0], charge.Shots.Select(s => Math.Round(s.VelocityMs, 6)));
        Assert.Equal(4100.0, charge.Shots[0].PressureBar, 6);
        Assert.Equal([false, false, true], charge.Shots.Select(s => s.Excluded));

        // and Ogive reads it the same; a second save writes the same bytes
        Assert.Equal(tab.Charges.Count, Measurements.Sheets(back).Single(s => s.Id == id).Charges.Count);
        string again = Path.Combine(TestHome.NewFolder("measure"), "again.grtload");
        GrtLoadFile.Save(back, again);
        Assert.Equal(File.ReadAllText(file), File.ReadAllText(again));
    }

    [Fact]
    public void The_load_card_reads_measurements_as_the_Measured_page_shows_them()
    {
        var s = Session(GmpLoads.Examples[0]);
        foreach (var sheet in Measurements.Sheets(s.Doc).ToList()) Measurements.RemoveSheet(s.Doc, sheet.Id);
        long id = Measurements.NewSheet(s.Doc, "Card");
        int c = Measurements.AddCharge(s.Doc, id);
        Measurements.SetChargeMass(s.Doc, id, c, 41.5 * Units.Grain);
        Measurements.AddShots(s.Doc, id, c, [(820.5, 4100.0), (823.25, null), (818.0, null)]);
        Measurements.SetShotExcluded(s.Doc, id, c, 2, true);   // left out of both
        Measurements.SetShowInReport(s.Doc, id, true);          // on the card, as in GMP's report

        var page = new MeasureViewModel();
        page.Attach(s, UnitSet.Metric);
        page.Shown = true;
        var row = Assert.Single(page.Charges);
        var card = Assert.Single(CardExtras.Measurements(s.Doc, UnitSet.Metric)!.Rows);
        Assert.Equal((row.Name, row.Charge, row.Shots, row.Sd, row.Pressure), (card.Name, card.Charge, card.Shots, card.Sd, card.Pressure));
        // the card rounds the average and ES to whole units
        static double N(string t) => double.Parse(t.Replace(Loc.Culture.NumberFormat.NumberGroupSeparator, ""), Loc.Culture);
        Assert.Equal(Math.Round(N(row.Avg)), N(card.Velocity));
        Assert.Equal(Math.Round(N(row.Es)), N(card.Es));
        Assert.Equal("2", card.Shots);
    }

    [Fact]
    public void A_LabRadar_shot_is_written_to_the_column_in_use_and_takes_no_new_shots()
    {
        var s = Session(GmpLoads.Examples[0]);
        foreach (var sheet in Measurements.Sheets(s.Doc).ToList()) Measurements.RemoveSheet(s.Doc, sheet.Id);
        var tab = MeasurementEdit.SetTitle(MeasurementEdit.NewTab(), "LabRadar");
        tab.Add(new System.Xml.Linq.XElement("charge", new System.Xml.Linq.XAttribute("name", "41.5"), new System.Xml.Linq.XAttribute("value", "0.0027"),
            new System.Xml.Linq.XAttribute("menu", "V0;V20"), new System.Xml.Linq.XAttribute("menuvalue", "V20"),
            new System.Xml.Linq.XElement("shot", new System.Xml.Linq.XAttribute("velocity", "870"), new System.Xml.Linq.XAttribute("V0", "870"), new System.Xml.Linq.XAttribute("V20", "868")),
            new System.Xml.Linq.XElement("shot", new System.Xml.Linq.XAttribute("velocity", "872"), new System.Xml.Linq.XAttribute("V0", "872"), new System.Xml.Linq.XAttribute("V20", "869"))));
        long id = s.Doc.AddAppendixTab(tab);
        var charge = Measurements.Sheets(s.Doc).Single().Charges[0];
        Assert.Equal("V20", Measurements.Column(charge));
        Assert.False(Measurements.CanAddShots(charge));

        var page = new MeasureViewModel { Post = a => a() };
        page.Attach(s, UnitSet.Metric);
        page.Shown = true;
        page.Selected = 0;
        Assert.False(page.CanAddShots);
        page.Shots[0].Velocity = Format.In(866, UnitSet.Metric.Result(Quantity.Velocity), 1);

        // GMP's SetShotColumn: the V20 value changes, the shot's own velocity (V0) stays, and the stats follow
        charge = Measurements.Sheets(s.Doc).Single().Charges[0];
        Assert.Equal(866, charge.Velocity(charge.Shots[0])!.Value, 6);
        Assert.Equal(870, charge.Shots[0].VelocityMs, 6);
        Assert.Equal((866 + 869) / 2.0, Measurements.Summary(charge).VelocityMs!.Value, 6);

        // no new shots: their columns come from the device
        Assert.False(Measurements.AddShots(s.Doc, id, 0, [(900, null)]));
        page.PasteText = "900";
        page.AddShotsCommand.Execute(null);
        Assert.Equal(2, Measurements.Sheets(s.Doc).Single().Charges[0].Shots.Count);
    }

    [Fact]
    public void A_sheet_change_is_one_undo_step()
    {
        var s = Session(GmpLoads.Examples[0]);
        int before = Measurements.Sheets(s.Doc).Count;
        long id = Measurements.NewSheet(s.Doc, "x");
        int c = Measurements.AddCharge(s.Doc, id);
        Measurements.AddShots(s.Doc, id, c, [(800, null), (801, null)]);
        Assert.Equal(2, Measurements.Sheets(s.Doc).Single(x => x.Id == id).Charges[0].Shots.Count);
        s.Undo();
        Assert.Empty(Measurements.Sheets(s.Doc).Single(x => x.Id == id).Charges[0].Shots);
        s.Undo();
        s.Undo();
        Assert.Equal(before, Measurements.Sheets(s.Doc).Count);
    }

    [Fact]
    public void Pasted_shots_are_read_in_the_users_units()
    {
        var fps = UnitSet.Imperial.Result(Quantity.Velocity);
        var psi = UnitSet.Imperial.Result(Quantity.Pressure);
        var one = Measurements.Parse("2850\n2861 2855;x\n\n2849", fps, psi, CultureInfo.InvariantCulture);
        Assert.Equal(4, one.Shots.Count);
        Assert.Equal(1, one.Skipped);
        Assert.Equal(fps.ToBase(2850), one.Shots[0].Ms, 9);
        Assert.All(one.Shots, s => Assert.Null(s.Bar));

        var pairs = Measurements.Parse("2850\t61000\n2861\t62000", fps, psi, CultureInfo.InvariantCulture);
        Assert.Equal(2, pairs.Shots.Count);
        Assert.Equal(psi.ToBase(62000), pairs.Shots[1].Bar!.Value, 6);

        // a comma is the decimal sign where the culture says so, and splits shots where it does not
        var ms = UnitSet.Metric.Result(Quantity.Velocity);
        var de = Measurements.Parse("820,5\n821,5", ms, psi, CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal([820.5, 821.5], de.Shots.Select(s => Math.Round(s.Ms, 6)));
        var en = Measurements.Parse("820,821,822", ms, psi, CultureInfo.InvariantCulture);
        Assert.Equal(3, en.Shots.Count);
    }

    // ---- Chrono vs Sim ------------------------------------------------------------------------------------------

    [Fact]
    public void Chrono_vs_sim_is_GMPs()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(FirstMeasured()));
        var charges = Measurements.Sheets(doc).SelectMany(s => s.Charges).ToList();
        var settings = new Settings();
        var ogive = ChronoSim.Compute(doc.Snapshot(), settings, charges);
        var gmp = ChronoVsSim.Compute(doc.Snapshot(), settings, LoadAppendix.Read(doc).OfType<MeasurementTab>().SelectMany(t => t.Charges), TestContext.Current.CancellationToken);
        Assert.Equal(gmp.Rows.Count, ogive.Rows.Count);
        Assert.Equal(gmp.Rows, ogive.Rows);
        Assert.Equal(gmp.MeanOffsetMs, ogive.MeanOffsetMs);
        Assert.True(ogive.Matched > 0);
    }

    // ---- Powder Calibration -------------------------------------------------------------------------------------

    [Fact]
    public async Task Powder_calibration_fit_gives_GMPs_result()
    {
        string name = FirstMeasured();
        var session = Session(name);
        var settings = new Settings();
        var vm = new CalibViewModel().Gated();
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null));
        await CalibGate.Settled(vm);   // the opening offsets have landed: none can come back during the fit
        await vm.FitCommand.ExecuteAsync(null);
        var ogive = vm.Model!;

        // GMP's Powder Calibration window: GRT's engine, weight 0.5, the opt-in values locked, anchored on the start
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var start = PowderModel.From(load);
        var file = PowderCalibration.Of(name, load);
        var options = new FitOptions(0.5, new HashSet<string>(PowderCalibrationFit.OptIn),
            Also: new HashSet<string>(PowderCalibrationFit.OptIn), Anchor: start);
        var gmp = PowderCalibrationFit.Run(start, [file], settings with { Model = InteriorModel.Grt }, options, null, CancellationToken.None);

        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {gmp.Runs} runs, {Measured.Value.Count} measured loads");
        Assert.False(gmp.Aborted);
        Assert.True(gmp.Runs > 0);
        foreach (var n in Calibration.Lockable) Assert.Equal(gmp.Model.Get(n), ogive.Get(n));
        Assert.Equal(gmp.Offsets.Vmax?.Average, vm.Offsets!.Vmax?.Average);
        Assert.True(vm.HasUnsavedFit);
        // the fit in the load is kept: Close no longer asks (GMP clears it too)
        vm.UseCommand.Execute(null);
        Assert.False(vm.HasUnsavedFit);
    }

    [Fact]
    public async Task A_calibration_fit_that_ends_after_close_and_reopen_is_dropped()
    {
        string name = FirstMeasured();
        var first = Session(name);
        var settings = new Settings();
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary") }.Gated();
        Assert.True(vm.Open(first, [(name, first)], settings, UnitSet.Metric, user, null));
        await CalibGate.Settled(vm);
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Progress) && vm.Progress > 0) ran.TrySetResult(); };
        var old = vm.FitCommand.ExecuteAsync(null);
        // let it make some runs, so a cancelled fit comes back with a model
        await Task.WhenAny(ran.Task, old).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(await vm.Close());

        var second = Session(name);
        Assert.True(vm.Open(second, [(name, second)], settings, UnitSet.Metric, user, null));
        var start = vm.Model!;
        Assert.False(vm.Busy);
        await old;
        Assert.Same(start, vm.Model);
        Assert.False(vm.Busy);
        Assert.False(vm.HasUnsavedFit);
        Assert.True(vm.FitCommand.CanExecute(null));
    }

    [Fact]
    public void A_fit_used_in_the_load_changes_only_the_fitted_values_in_one_undo_step()
    {
        var session = Session(GmpLoads.Examples[0]);
        var before = session.Doc.Snapshot().ToString();
        var m = PowderModel.From(session.Doc.Snapshot());
        var moved = m.With("Ba", m.Get("Ba") * 1.05).With("k", m.Get("k") * 0.97);
        Calibration.UseInLoad(session, moved);
        var after = PowderModel.From(session.Doc.Snapshot());
        Assert.Equal(moved.Get("Ba"), after.Get("Ba"), 9);
        Assert.Equal(moved.Get("k"), after.Get("k"), 9);
        Assert.Equal(m.Key, after.Key);
        Assert.Equal(m.Get("a0"), after.Get("a0"), 12);
        session.Undo();
        Assert.Equal(before, session.Doc.Snapshot().ToString());
    }

    [Fact]
    public void A_saved_fit_lands_in_the_user_database_as_GMP_names_it()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var m = PowderModel.From(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot());
        var day = new DateTime(2026, 12, 4);
        var saved = Calibration.Save(user, m, update: false, day);
        Assert.Equal(PowderCalibrationSave.CopyName(m.Key, day), saved.Get("pname"));
        Assert.Contains(user.Entries("propellant"), e => e.Get("pname") == saved.Get("pname"));
    }

    // ---- OBT Auto Fit -------------------------------------------------------------------------------------------

    /// <summary>A library database in GMP's plain-folder form holding these propellant entries (ids from 1).</summary>
    static ReloadingDb PlainDb(params UserEntry[] powders)
    {
        var folder = TestHome.NewFolder("plaindb");
        UserDb.WriteFile("propellant", powders.Select((e, i) => e.With("id", (i + 1).ToString(CultureInfo.InvariantCulture))),
            Path.Combine(folder, "propellant.xml"));
        var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        return db;
    }

    [Fact]
    public async Task OBT_auto_fit_starts_from_the_original_and_gives_GMPs_fit()
    {
        string name = FirstMeasured();
        var session = Session(name);
        var settings = new Settings();
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var own = PowderModel.From(load);
        // the database's powder: the load's, under its name, a little slower, so the lookup shows in every figure
        var listed = own.With("Ba", own.Get("Ba") * 0.99);
        var db = PlainDb(PowderCalibrationSave.ToEntry(listed, own.Key.Name));
        const double metres = 4.572, g1 = 0.45;   // a chronograph 15 ft out: the speeds are taken back to the muzzle
        var vm = new AutoFitViewModel { Post = a => a(), Today = () => new DateTime(2026, 12, 4) };
        Assert.True(vm.Open(session, db, user, new Prefs { ChronoDistanceM = metres }, settings, UnitSet.Metric));
        vm.G7Text = "";
        vm.G1Text = g1.ToString(Loc.Culture);
        await vm.WhenChecked();
        Assert.True(vm.Step == 1 && !vm.HasInputProblem, vm.InputProblem + vm.Warning);
        var start = vm.Start!;
        Assert.Equal(AutoFitOrigin.Database, start.Origin);

        // GMP's NewAutoFit on its own side: the strings taken back the same way, the original found in the same rows
        var strings = ObtAutoFit.Strings(load, metres, g1, 0);
        Assert.All(strings, x => Assert.NotEqual(x.ChronoMs, x.MuzzleMs));
        Assert.Equal(strings, start.Strings);
        var row = ObtAutoFit.FindOriginal(own.Key, PowderSearch.Load(db, user), own.Text("lotid"));
        Assert.NotNull(row);
        Assert.False(row!.User);
        var original = ObtAutoFit.Original(load, row.Get);
        Assert.Equal(listed.Get("Ba"), original.Get("Ba"), 9);
        Assert.NotEqual(own.Get("Ba"), start.Original.Get("Ba"));
        foreach (var n in Calibration.Lockable) Assert.Equal(original.Get(n), start.Original.Get(n));

        // the ticks GMP suggests, from GMP's own check of the original powder
        var before = ObtAutoFit.Check(original, load, strings, Enumerable.Range(0, strings.Count).ToHashSet(), settings, TestContext.Current.CancellationToken);
        var suggested = ObtAutoFit.SuggestRange(before.Points);
        Assert.Equal(suggested.OrderBy(i => i), vm.Rows.Where(r => r.IsTicked).Select(r => r.Index));
        Assert.True(suggested.Count >= ObtAutoFit.MinStrings, $"{name}: {suggested.Count} strings suggested");

        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(vm.Step == 3, vm.Warning);
        var gmp = ObtAutoFit.Fit(original, load, strings, suggested, settings, null, CancellationToken.None);
        foreach (var n in PowderCalibrationFit.Fitted) Assert.Equal(gmp.Model.Get(n), vm.Fitted!.Get(n));
        Assert.Equal(ObtAutoFit.FittedName(original.Key.Name, new DateTime(2026, 12, 4)), vm.SaveName);

        // nothing written until the user accepts
        Assert.Empty(user.Entries("propellant"));
        Assert.True(vm.CanUse, vm.Verdict);
        vm.UseCommand.Execute(null);
        Assert.False(vm.IsOpen);
        Assert.Contains(user.Entries("propellant"), e => e.Get("pname") == vm.SaveName);
        Assert.Equal(gmp.Model.Get("Ba"), PowderModel.From(session.Doc.Snapshot()).Get("Ba"), 9);
    }

    [Fact]
    public async Task OBT_auto_fit_starts_from_the_users_own_entry_when_the_database_has_none()
    {
        string name = FirstMeasured();
        var session = Session(name);
        var own = PowderModel.From(session.Doc.Snapshot());
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var mine = own.With("Ba", own.Get("Ba") * 1.01);
        user.Add("propellant", PowderCalibrationSave.ToEntry(mine, own.Key.Name));
        // an earlier fit of it in the user database is never the start
        user.Add("propellant", PowderCalibrationSave.ToEntry(own.With("Ba", own.Get("Ba") * 1.2), ObtAutoFit.FittedName(own.Key.Name, new DateTime(2026, 11, 1))));
        var vm = new AutoFitViewModel { Post = a => a() };
        Assert.True(vm.Open(session, PlainDb(), user, new Prefs { ChronoDistanceM = 0 }, new Settings(), UnitSet.Metric));
        await vm.WhenChecked();
        Assert.Equal(AutoFitOrigin.UserDb, vm.Start!.Origin);
        Assert.Equal(mine.Get("Ba"), vm.Start.Original.Get("Ba"), 9);
    }

    [Fact]
    public async Task OBT_auto_fit_refuses_and_says_why_when_the_database_cannot_be_read()
    {
        var session = Session(FirstMeasured());
        var db = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
        var vm = new AutoFitViewModel { Post = a => a() };
        Assert.True(vm.Open(session, db, new UserDb(TestHome.NewFolder("userdb")), new Prefs { ChronoDistanceM = 0 }, new Settings(), UnitSet.Metric));
        await vm.WhenChecked();
        Assert.Null(vm.Start);
        Assert.Empty(vm.Rows);
        Assert.Equal(Loc.F("AutoFit.CouldNotReadTheDatabase", db.Reason!), vm.Warning);
        Assert.False(vm.FitCommand.CanExecute(null));
        Assert.Throws<AutoFitDatabaseException>(() => Ogive.Core.AutoFit.Start(session.Doc.Snapshot(), db, new UserDb(TestHome.NewFolder("userdb")), 0, 0, 0));
    }

    [Fact]
    public async Task OBT_auto_fit_shows_every_number_in_the_new_units_and_keeps_the_distance_typed()
    {
        var session = Session(FirstMeasured());
        var vm = new AutoFitViewModel { Post = a => a() };
        Assert.True(vm.Open(session, PlainDb(), new UserDb(TestHome.NewFolder("userdb")), new Prefs { ChronoDistanceM = 0 }, new Settings(), UnitSet.Metric));
        await vm.WhenChecked();
        string metric = vm.Rows[0].Charge + " " + vm.Rows[0].Muzzle;
        vm.SetUnits(UnitSet.Imperial);   // the distance text stays "0", yet every cell changes unit
        await vm.WhenChecked();
        Assert.NotEqual(metric, vm.Rows[0].Charge + " " + vm.Rows[0].Muzzle);
        Assert.Equal(Format.Charge(vm.Start!.Strings[0].ChargeKg, UnitSet.Imperial), vm.Rows[0].Charge);

        vm.G1Text = 0.45.ToString(Loc.Culture);
        vm.DistanceText = "10";
        await vm.WhenChecked();
        vm.SetUnits(UnitSet.Metric);
        await vm.WhenChecked();
        vm.SetUnits(UnitSet.Imperial);
        await vm.WhenChecked();
        Assert.Equal("10", vm.DistanceText);
        vm.Close();
    }

    /// <summary>Auto Fit opens in Kolbe's model too; Gordon's fit runs in Gordon's
    /// model whatever the load runs in. Without a Kolbe Ba to start from Kolbe's tick is off with a note, and with no
    /// model ticked there is nothing to fit. A load without measured strings is still refused.</summary>
    [Fact]
    public async Task OBT_auto_fit_in_Kolbes_model_without_a_Kolbe_Ba_fits_Gordons_only()
    {
        var said = new List<string>();
        var vm = new AutoFitViewModel { Post = a => a(), Say = said.Add };
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var name = FirstMeasured();
        var measured = Session(name);   // no Kolbe powders list: no Kolbe Ba to start from
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        Assert.True(vm.Open(measured, PlainDb(), user, new Prefs { ChronoDistanceM = 0 }, settings, UnitSet.Metric));
        await vm.WhenChecked();
        Assert.True(vm.Step == 1, vm.Warning);
        Assert.True(vm.FitGordons);
        Assert.False(vm.KolbeAvailable);
        Assert.False(vm.FitKolbe);
        Assert.False(vm.CanTickKolbe);
        Assert.False(vm.ShowKolbe);
        Assert.False(vm.CanShowBoth);
        Assert.Equal(Loc.T("AutoFit.KolbeHasNoBa"), vm.KolbeNote);
        Assert.True(vm.FitCommand.CanExecute(null), vm.Warning);
        vm.FitGordons = false;
        Assert.False(vm.FitCommand.CanExecute(null));
        Assert.Equal(Loc.T("AutoFit.TickAModel"), vm.Warning);
        vm.FitGordons = true;
        Assert.True(vm.FitCommand.CanExecute(null));
        Assert.NotEqual(Loc.T("AutoFit.TickAModel"), vm.Warning);

        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var ticked = vm.Rows.Where(r => r.IsTicked).Select(r => r.Index).ToHashSet();
        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(vm.Step == 3, vm.Warning);
        Assert.Null(vm.FittedKolbe);
        var gmp = ObtAutoFit.Fit(vm.Start!.Original, load, vm.Start.Strings, ticked, settings, null, CancellationToken.None);
        foreach (var n in PowderCalibrationFit.Fitted) Assert.Equal(gmp.Model.Get(n), vm.Fitted!.Get(n));
        Assert.DoesNotContain(Loc.T("AutoFit.KolbesNotSaved"), vm.SaveText);
        vm.Close();

        var bare = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        foreach (var sheet in Measurements.Sheets(bare.Doc)) Measurements.RemoveSheet(bare.Doc, sheet.Id);
        Assert.False(vm.Open(bare, PlainDb(), user, new Prefs(), new Settings(), UnitSet.Metric));
        Assert.Equal(Loc.T("AutoFit.ThisLoadHasNoMeasured"), Assert.Single(said));
    }

    /// <summary>With no chronograph distance saved, the distance box starts at 0 (a
    /// radar at the muzzle), so Auto Fit can fit at once; the 0 is not saved, so Powder Calibration's box still starts
    /// empty. A saved distance still wins.</summary>
    [Fact]
    public async Task OBT_auto_fit_distance_starts_at_0_when_none_is_saved()
    {
        var prefs = new Prefs();
        Assert.Null(prefs.ChronoDistanceM);
        var vm = new AutoFitViewModel { Post = a => a() };
        Assert.True(vm.Open(Session(FirstMeasured()), PlainDb(), new UserDb(TestHome.NewFolder("userdb")), prefs, new Settings(), UnitSet.Metric));
        await vm.WhenChecked();
        Assert.Equal("0", vm.DistanceText);
        Assert.False(vm.HasInputProblem, vm.InputProblem);
        Assert.True(vm.FitCommand.CanExecute(null), vm.Warning);
        Assert.Null(prefs.ChronoDistanceM);
        vm.Close();

        var saved = new AutoFitViewModel { Post = a => a() };
        Assert.True(saved.Open(Session(FirstMeasured()), PlainDb(), new UserDb(TestHome.NewFolder("userdb")), new Prefs { ChronoDistanceM = 4.5 }, new Settings(), UnitSet.Metric));
        Assert.Equal(4.5.ToString("0.##", Loc.Culture), saved.DistanceText);
        saved.Close();
    }

    /// <summary>A session in Kolbe's model on a Kolbe powders list of its own, as the app opens it, from a database
    /// that lists the load's powder a little slower (so the original load differs from the load). Like GMP's test, its
    /// one measured sheet is shot in Kolbe's model with Ba 20 % above the original's Kolbe Ba, so the fit has something
    /// to find.</summary>
    static (LoadSession Session, EngineModel Model, Settings Settings, ReloadingDb Db, PowderModel Listed, double ShotBa) KolbeSession(string name)
    {
        var model = new EngineModel(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        var settings = model.Build(true, 1, true);
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name));
        var own = PowderModel.From(doc.Snapshot());
        var listed = own.With("Ba", own.Get("Ba") * 0.99);
        var db = PlainDb(PowderCalibrationSave.ToEntry(listed, own.Key.Name));
        double mc = GrtLoad.Parse(doc.Snapshot()).P.mc;
        double[] charges = [mc * 0.96, mc, mc * 1.03];
        foreach (var sheet in Measurements.Sheets(doc).ToList()) Measurements.RemoveSheet(doc, sheet.Id);
        long first = Shoot(doc, charges, _ => 800);   // strings for the start to find, shot again below
        var start = Ogive.Core.AutoFit.Start(doc.Snapshot(), db, new UserDb(TestHome.NewFolder("userdb")), 0, 0, 0);
        var seed = model.Store.Original(start.OriginalLoad)!;
        var shot = seed with { Ba = seed.Ba * 1.2, Seeded = false };
        var kolbe = settings with { Model = InteriorModel.Bnp1, Bnp1Powder = _ => shot };
        Measurements.RemoveSheet(doc, first);
        Shoot(doc, charges, kg => LadderDriver.RunAt(start.OriginalLoad, kolbe, kg).MuzzleVelocity);
        var session = new LoadSession(doc, settings, live: false) { Bnp1Store = model.Store };
        return (session, model, settings, db, listed, shot.Ba);
    }

    static long Shoot(LoadDocument doc, double[] charges, Func<double, double> speed)
    {
        long id = Measurements.NewSheet(doc, "Measurement");
        for (int i = 0; i < charges.Length; i++)
        {
            int c = Measurements.AddCharge(doc, id);
            Assert.True(Measurements.SetChargeName(doc, id, c, $"C{i + 1}"));
            Assert.True(Measurements.SetChargeMass(doc, id, c, charges[i]));
            Assert.True(Measurements.AddShots(doc, id, c, [(speed(charges[i]), null)]));
        }
        return id;
    }

    /// <summary>Kolbe's half fits Ba from the Kolbe powders list's original for the original powder, as
    /// GMP's FitKolbe does; Use saves it as the User line "Auto Fit date" of the original powder and as the load's own
    /// Ba (one undo step), and no Gordon's entry when Gordon's model was not fitted.</summary>
    [Fact]
    public async Task OBT_auto_fit_fits_Kolbes_Ba_as_GMP_and_saves_the_line_under_the_original()
    {
        string name = FirstMeasured();
        var (session, model, settings, db, listed, shotBa) = KolbeSession(name);
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var said = new List<string>();
        var vm = new AutoFitViewModel { Post = a => a(), Say = said.Add, Today = () => new DateTime(2026, 12, 4) };
        Assert.True(vm.Open(session, db, user, new Prefs { ChronoDistanceM = 0 }, settings, UnitSet.Metric));
        await vm.WhenChecked();
        Assert.True(vm.Step == 1, vm.Warning);
        var start = vm.Start!;
        Assert.Equal(AutoFitOrigin.Database, start.Origin);
        Assert.Equal(listed.Get("Ba"), PowderModel.From(start.OriginalLoad).Get("Ba"), 9);

        // both ticked at first, the load's model (Kolbe's) shown; the switch shows Gordon's runs
        Assert.True(vm.KolbeAvailable, vm.KolbeNote);
        Assert.True(vm.FitGordons && vm.FitKolbe && vm.CanShowBoth && vm.ShowKolbe);
        Assert.Equal("", vm.KolbeNote);
        var seed = model.Store.Original(start.OriginalLoad, TestContext.Current.CancellationToken)!;
        Assert.Equal(seed, vm.KolbeStart);
        var kolbeSims = vm.Rows.Select(r => r.Sim).ToList();
        vm.ShowGordonsModelCommand.Execute(null);
        Assert.False(vm.ShowKolbe);
        Assert.NotEqual(kolbeSims, vm.Rows.Select(r => r.Sim).ToList());
        vm.ShowKolbesModelCommand.Execute(null);
        Assert.Equal(kolbeSims, vm.Rows.Select(r => r.Sim).ToList());

        // GMP's own Kolbe check and fit of the same strings
        var all = Enumerable.Range(0, start.Strings.Count).ToHashSet();
        var before = ObtAutoFit.CheckKolbe(seed, start.OriginalLoad, start.Strings, all, settings, TestContext.Current.CancellationToken);
        Assert.Equal(ObtAutoFit.SuggestRange(before.Points).OrderBy(i => i), vm.Rows.Where(r => r.IsTicked).Select(r => r.Index));
        var ticked = vm.Rows.Where(r => r.IsTicked).Select(r => r.Index).ToHashSet();
        vm.FitGordons = false;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.True(vm.Step == 3, vm.Warning);
        Assert.Null(vm.Fitted);
        var gmp = ObtAutoFit.FitKolbe(seed, start.OriginalLoad, start.Strings, ticked, settings, null, CancellationToken.None);
        Assert.Equal(gmp.Ba, vm.FittedKolbe!.Ba);
        Assert.InRange(gmp.Ba / shotBa, 0.97, 1.03);   // GMP's test: within 3 % of the Ba the strings were shot with
        Assert.Equal(seed.Base, vm.FittedKolbe.Base);
        Assert.True(vm.ShowKolbe);
        Assert.False(vm.CanShowBoth);
        Assert.Contains("Ba", Assert.Single(vm.Changes));
        Assert.True(vm.CanUse, vm.Verdict);
        Assert.Equal(Loc.F("AutoFit.UseThisPowderSavesKolbe", "Auto Fit 2026-12-04", start.Original.Key.ToString()), vm.SaveText);

        // nothing written until the user accepts
        Assert.Empty(model.Store.Lines(start.Original.Key));
        var ownBefore = Bnp1LoadBa.Read(session.Doc.Snapshot());
        vm.UseCommand.Execute(null);
        Assert.False(vm.IsOpen);
        var line = Assert.Single(model.Store.Lines(start.Original.Key));
        Assert.Equal("Auto Fit 2026-12-04", line.Name);
        Assert.Equal("fitted", line.Source);
        Assert.Equal(gmp.Ba, line.Ba);
        Assert.Equal(settings.Bnp1Covolume, line.Covolume);
        Assert.Empty(user.Entries("propellant"));
        Assert.Equal(gmp.Ba, Bnp1LoadBa.Read(session.Doc.Snapshot())!.Ba);
        Assert.Equal(Loc.F("AutoFit.KolbeLineSaved", "Auto Fit 2026-12-04", start.Original.Key.ToString()), Assert.Single(said));

        session.Undo();   // the load's own Ba out again; the line stays, like a user database entry
        Assert.Equal(ownBefore, Bnp1LoadBa.Read(session.Doc.Snapshot()));
        Assert.Single(model.Store.Lines(start.Original.Key));
    }

    /// <summary>GMP's AcceptFitAsync with both fits: Gordon's powder in the user database and the load, Kolbe's
    /// Ba as a User line of the original powder (a free name next to an older line of the same name) and as the load's
    /// own Ba; one Undo takes both out of the load.</summary>
    [Fact]
    public void OBT_auto_fit_Use_with_both_fits_saves_both_in_one_undo_step()
    {
        var (session, model, _, _, _, _) = KolbeSession(FirstMeasured());
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var own = PowderModel.From(session.Doc.Snapshot());
        var ownBa = Bnp1LoadBa.Read(session.Doc.Snapshot());
        var day = new DateTime(2026, 12, 4);
        var lineName = ObtAutoFit.KolbeLineName(day);
        model.Store.SetLine(own.Key, new Bnp1Entry(Bnp1Base.Single, 3e-9, "fitted", "earlier", DateTime.UtcNow) { Name = lineName });
        var name = ObtAutoFit.FittedName(own.Key.Name, day);
        var kolbe = new Bnp1Entry(Bnp1Base.Single, 4e-9, "fitted", "OBT Auto Fit", DateTime.UtcNow) { Name = lineName };
        var saved = Ogive.Core.AutoFit.Accept(session, user, own.With("Ba", own.Get("Ba") * 1.05), name, kolbe, own.Key, out var error);
        Assert.Null(error);
        Assert.Equal(name, saved.GordonsName);
        Assert.NotEqual(lineName, saved.KolbeLine);
        Assert.Equal(2, model.Store.Lines(own.Key).Count);
        Assert.Contains(user.Entries("propellant"), e => e.Get("pname") == name);
        Assert.Equal(name, PowderModel.From(session.Doc.Snapshot()).Key.Name);
        Assert.Equal(4e-9, Bnp1LoadBa.Read(session.Doc.Snapshot())!.Ba);

        session.Undo();
        Assert.Equal(own.Key.Name, PowderModel.From(session.Doc.Snapshot()).Key.Name);
        Assert.Equal(ownBa, Bnp1LoadBa.Read(session.Doc.Snapshot()));
        Assert.Equal(2, model.Store.Lines(own.Key).Count);
    }
}
