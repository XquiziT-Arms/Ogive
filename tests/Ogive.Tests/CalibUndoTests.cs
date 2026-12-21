using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.AutoFit;
using Ogive.Features.Calib;
using Ogive.Features.Synth;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder Calibration's Undo of its writes as GMP's UndoWrite does it, the database file put
/// back byte for byte (its ".bak" not: Undo is another write, so the backup then holds the saved file, as in GMP); its
/// BNP1 save by GMP's rule; the start from load files alone; OBT Auto Fit kept through a language change; powder
/// synthesis's Show in browser. In the language collection, as one test changes the language.</summary>
[Collection("Language")]
public sealed class CalibUndoTests
{
    static readonly DateTime Day = new(2026, 12, 4);

    /// <summary>Every file in the folder with its bytes.</summary>
    static Dictionary<string, byte[]> Bytes(string folder) =>
        // the store's own backup copy is left out: Undo is another write, so afterwards the .bak holds the saved file and
        // the backup from before the save is gone (GMP's UserDb.Change does the same)
        Directory.GetFiles(folder).Where(p => !p.EndsWith(".bak", StringComparison.Ordinal))
            .ToDictionary(p => Path.GetFileName(p)!, File.ReadAllBytes);

    static void SameBytes(Dictionary<string, byte[]> expected, string folder)
    {
        var now = Bytes(folder);
        Assert.Equal(expected.Keys.Order(), now.Keys.Order());
        foreach (var (name, bytes) in expected) Assert.True(bytes.AsSpan().SequenceEqual(now[name]), name + " differs");
    }

    static PowderModel Example() => PowderModel.From(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot());

    /// <summary>A user database holding one unrelated powder, so its file exists before the save.</summary>
    static (UserDb User, string Folder) UserWithOther(PowderModel m)
    {
        string folder = TestHome.NewFolder("userdb");
        var user = new UserDb(folder);
        user.Add("propellant", PowderCalibrationSave.ToEntry(m.With("Ba", m.Get("Ba") * 0.7), "Someone else's powder"));
        return (user, folder);
    }

    // ---- Undo in the user database ------------------------------------------------------------------------------

    [Fact]
    public void Undo_of_an_updated_entry_puts_the_user_database_file_back()
    {
        var m = Example();
        var (user, folder) = UserWithOther(m);
        user.Add("propellant", PowderCalibrationSave.ToEntry(m, m.Key.Name));
        var own = Calibration.Own(user, m);
        Assert.NotNull(own);
        var before = Bytes(folder);

        var saved = Calibration.Save(user, m.With("Ba", m.Get("Ba") * 1.02), update: true, Day);
        Assert.NotEqual(before.Values.Single(), Bytes(folder).Values.Single());
        Assert.True(Calibration.UndoSave(user, saved, own));
        SameBytes(before, folder);
    }

    [Fact]
    public void Undo_of_a_saved_copy_takes_it_out_of_the_database_file_again()
    {
        var m = Example();
        var (user, folder) = UserWithOther(m);
        var before = Bytes(folder);
        var saved = Calibration.Save(user, m, update: false, Day);
        Assert.Equal(2, user.Entries("propellant").Count);
        Assert.True(Calibration.UndoSave(user, saved, null));
        SameBytes(before, folder);
    }

    [Fact]
    public void An_entry_changed_since_the_save_is_left_as_it_is()
    {
        var m = Example();
        var (user, _) = UserWithOther(m);
        var saved = Calibration.Save(user, m, update: false, Day);
        var changed = user.Update("propellant", saved, saved.With("Ba", "0.123"));
        Assert.False(Calibration.UndoSave(user, saved, null));
        Assert.Contains(user.Entries("propellant"), e => e.Get("pname") == changed.Get("pname") && e.Get("Ba") == "0.123");
    }

    // ---- Undo in the BNP1 store ---------------------------------------------------------------------------------

    /// <summary>A powder name GMP has no starting Ba for (the real ones get one sooner or later: IMR 4166), so a
    /// store without the user's own lines has nothing for it.</summary>
    const string NoStart = "Not in the list";

    static (Bnp1PowderStore Store, string Folder) StoreWithOther()
    {
        string folder = TestHome.NewFolder("bnp1");
        var store = Bnp1PowderStore.Load(Path.Combine(folder, "bnp1-powders.json"));
        store.Set(new PowderName("Other", "Powder X"), new Bnp1Entry(Bnp1Base.Double, 0.71, "user", null, Day));
        return (store, folder);
    }

    [Fact]
    public void Undo_of_a_BNP1_save_for_a_new_powder_takes_it_out_of_the_store_file()
    {
        var (store, folder) = StoreWithOther();
        var key = new PowderName("Maker", "Powder Y");
        var before = Bytes(folder);
        string suggested = Calibration.Bnp1Suggested(store, key, null, Path.Combine("x", "a b.grtload"));
        Assert.Equal("a b", suggested);
        var written = Calibration.Bnp1Save(store, key, new Bnp1Entry(Bnp1Base.Single, 0.62, "fitted", "a.grtload, b.grtload", Day),
            null, suggested, "My barrel", out var was);
        Assert.Null(was);
        Assert.Equal("My barrel", Assert.Single(store.Lines(key)).Name);
        Assert.True(Calibration.UndoBnp1(store, key, was, written));
        SameBytes(before, folder);
        Assert.Empty(store.Lines(key));
    }

    [Fact]
    public void Undo_of_a_BNP1_save_over_the_users_own_value_puts_it_back_in_the_store_file()
    {
        var (store, folder) = StoreWithOther();
        var key = new PowderName("Maker", "Powder Y");
        var mine = store.SetLine(key, new Bnp1Entry(Bnp1Base.Single, 0.55, "user", null, Day.AddDays(-3)) { Name = "Mine" });
        var before = Bytes(folder);
        var line = Calibration.Bnp1Line(store, key, mine);
        Assert.Equal(mine, line);
        string suggested = Calibration.Bnp1Suggested(store, key, line, "a.grtload");
        Assert.Equal("Mine", suggested);
        var fit = new Bnp1Entry(Bnp1Base.Single, 0.62, "fitted", "a.grtload", Day);
        // the line's own name kept: that line is updated, no second one
        var written = Calibration.Bnp1Save(store, key, fit, line, suggested, " mine ", out var was);
        Assert.Equal(mine, was);
        Assert.Equal((mine.Id, 0.62), (Assert.Single(store.Lines(key)).Id, written.Ba));
        Assert.True(Calibration.UndoBnp1(store, key, was, written));
        SameBytes(before, folder);
        Assert.Equal(mine, Assert.Single(store.Lines(key)));

        // another name: a line beside it, which Undo takes out again
        var second = Calibration.Bnp1Save(store, key, fit, line, suggested, "Second", out was);
        Assert.Null(was);
        Assert.Equal(2, store.Lines(key).Count);
        Assert.True(Calibration.UndoBnp1(store, key, was, second));
        Assert.Equal(mine, Assert.Single(store.Lines(key)));

        // changed since (here: saved again): left as it is
        written = Calibration.Bnp1Save(store, key, fit, line, suggested, suggested, out was);
        var later = store.SetLine(key, written with { Ba = 0.64 });
        Assert.False(Calibration.UndoBnp1(store, key, was, written));
        Assert.Equal(later, Assert.Single(store.Lines(key)));
    }

    /// <summary>The rule copied from GMP's PowderCalibrationViewModel.SaveBnp1 into <see cref="Calibration.Bnp1ToSave"/>,
    /// case by case. GMP's own method lives in its App and cannot be run here, so these are expectations written from
    /// its code (Grt.App/ViewModels/PowderCalibrationViewModel.cs, SaveBnp1: "edited", the starting-value and seed
    /// return, then the fitted / user / dated-again entry), not a run of it.</summary>
    [Fact]
    public void A_BNP1_save_follows_the_rule_copied_from_GMPs_SaveBnp1()
    {
        var then = Day.AddDays(-10);
        var book = new Bnp1Entry(Bnp1Base.Single, 0.5, Bnp1Entry.BookSource, null, then);
        var seed = new Bnp1Entry(Bnp1Base.Single, 0.5, Bnp1Entry.SeededSource, null, then);
        var mine = new Bnp1Entry(Bnp1Base.Double, 0.6, "user", null, then);
        var fitted = new Bnp1Entry(Bnp1Base.Double, 0.6, "fitted", "old.grtload", then);
        const string names = "a.grtload, b.grtload";
        Bnp1Entry? ToSave(Bnp1Entry? loaded, bool fromFit, Bnp1Base kind, double ba) =>
            Calibration.Bnp1ToSave(loaded, fromFit, kind, ba, names, Day, false, 0.5);
        // every entry keeps the covolume and heat loss it was calibrated with
        static Bnp1Entry Entry(Bnp1Base kind, double ba, string source, string? from) =>
            new(kind, ba, source, from, Day) { Covolume = false, HeatLoss = 0.5 };

        // a fit: "fitted" with the file names, whatever was there
        foreach (var loaded in new Bnp1Entry?[] { null, book, seed, mine })
            Assert.Equal(Entry(Bnp1Base.Single, 0.52, "fitted", names), ToSave(loaded, true, Bnp1Base.Single, 0.52));
        // a changed value or base, or nothing loaded: the user's own, no file names
        Assert.Equal(Entry(Bnp1Base.Single, 0.51, "user", null), ToSave(book, false, Bnp1Base.Single, 0.51));
        Assert.Equal(Entry(Bnp1Base.Double, 0.5, "user", null), ToSave(seed, false, Bnp1Base.Double, 0.5));
        Assert.Equal(Entry(Bnp1Base.Single, 0.5, "user", null), ToSave(null, false, Bnp1Base.Single, 0.5));
        // an unchanged starting value or seed: nothing written
        Assert.Null(ToSave(book, false, Bnp1Base.Single, 0.5));
        Assert.Null(ToSave(seed, false, Bnp1Base.Single, 0.5));
        Assert.Null(ToSave(book with { Source = Bnp1Entry.HodgdonSource }, false, Bnp1Base.Single, 0.5));
        // a User line unchanged: nothing written; the load's own Ba (no line) becomes one of the user's
        Assert.Null(ToSave(mine with { Id = "1" }, false, Bnp1Base.Double, 0.6));
        Assert.Null(ToSave(fitted with { Id = "2" }, false, Bnp1Base.Double, 0.6));
        Assert.Equal(Entry(Bnp1Base.Double, 0.7, "user", null), ToSave(fitted with { Id = "2" }, false, Bnp1Base.Double, 0.7));
        Assert.Equal(Entry(Bnp1Base.Double, 0.6, "user", null), ToSave(mine, false, Bnp1Base.Double, 0.6));
        Assert.Equal(Entry(Bnp1Base.Double, 0.6, "user", null), ToSave(fitted, false, Bnp1Base.Double, 0.6));
        Assert.Equal("a.grtload, b c.grtload", Calibration.Bnp1Names([Path.Combine("x", "a.grtload"), Path.Combine("y", "z", "b c.grtload")]));
    }

    // ---- the sheet ----------------------------------------------------------------------------------------------

    static readonly Lazy<IReadOnlyList<(string Name, PowderName Powder)>> Measured = new(() =>
        Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal).Select(p =>
        {
            try { var f = PowderCalibration.Read(p); return (Path.GetFileName(p), f.Powder); }
            catch (InvalidDataException) { return default; }
        }).Where(x => x.Item1 != null).ToList());

    static Task Settled(CalibViewModel vm) => CalibGate.Settled(vm);

    [Fact]
    public async Task The_sheets_Undo_takes_back_each_save_in_turn_in_the_database_file()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var m = PowderModel.From(session.Doc.Snapshot());
        var (user, folder) = UserWithOther(m);
        var said = new List<string>();
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary"), Say = said.Add, Today = () => Day }.Gated();
        Assert.True(vm.Open(session, [(name, session)], new Settings(), UnitSet.Metric, user, null));
        await Settled(vm);
        Assert.False(vm.CanUndo);
        var before = Bytes(folder);

        await vm.SaveCommand.ExecuteAsync(null);
        var once = Bytes(folder);
        await vm.SaveCommand.ExecuteAsync(null);   // the user's own now: "secondary" saves another copy
        Assert.Equal(3, user.Entries("propellant").Count);
        Assert.True(vm.CanUndo && vm.UndoCommand.CanExecute(null));

        vm.UndoCommand.Execute(null);
        SameBytes(once, folder);
        Assert.True(vm.CanUndo);
        vm.UndoCommand.Execute(null);
        SameBytes(before, folder);
        Assert.False(vm.CanUndo);
        Assert.Equal(Loc.F("Calib.UndoneCopy", PowderCalibrationSave.CopyName(m.Key, Day)), said[^1]);

        // an entry changed since is left as it is, and the line says so
        await vm.SaveCommand.ExecuteAsync(null);
        var copy = user.Entries("propellant").Single(e => e.Get("pname") == PowderCalibrationSave.CopyName(m.Key, Day));
        user.Update("propellant", copy, copy.With("Ba", "0.123"));
        vm.UndoCommand.Execute(null);
        Assert.Equal(Loc.F("Calib.UndoChanged", copy.Get("pname")), said[^1]);
        Assert.Equal(2, user.Entries("propellant").Count);

        // the writes end with the sheet
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(await vm.Close());
        Assert.False(vm.CanUndo);
    }

    [Fact]
    public async Task A_BNP1_fit_saved_from_the_sheet_records_the_file_names_and_undo_puts_the_store_back()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        session.Doc.Set("propellant", "pname", NoStart);
        var (store, folder) = StoreWithOther();
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        // the user's own value for the powder (a test store cannot seed one from Gordon's Reloading Tool)
        var mine = new Bnp1Entry(Bnp1Base.Double, Bnp1Book.FromBookBa(0.5), "user", null, Day);
        store.Set(key, mine);
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary") }.Gated();
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), store));
        vm.FitGordons = false;   // Kolbe's fit alone, as before both models were ticked
        await Settled(vm);
        Assert.NotNull(vm.Offsets);
        var was = store.Get(key);
        Assert.Equal((mine.Ba, mine.Base, mine.Source), (was!.Ba, was.Base, was.Source));
        var before = Bytes(folder);
        string? offered = null;
        vm.TextAsk.Override = (_, _, s) => Task.FromResult<string?>(offered = s);   // the suggested name kept
        var loadBefore = session.Doc.Xml.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
        bool undoBefore = session.Doc.CanUndo, changedBefore = session.Doc.Changed;

        await vm.FitCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);
        var saved = store.Get(key);
        Assert.True(saved is { Source: "fitted" }, $"{vm.Status} | {vm.Problem} | {was}");
        // GMP's SaveBnp1 writes only the store, never the load's own Ba (GMP writes that only from
        // the burn-rate box and its "Use"): the open load is untouched, no undo step
        Assert.Null(Bnp1LoadBa.Read(session.Doc.Snapshot()));
        Assert.Equal(loadBefore, session.Doc.Xml.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        Assert.Equal((undoBefore, changedBefore), (session.Doc.CanUndo, session.Doc.Changed));
        Assert.Equal("fitted", saved!.Source);
        Assert.Equal(name, saved.FittedFrom);
        Assert.Equal((was.Id, 1), (saved.Id, store.Lines(key).Count));   // the line on screen, under its own name
        Assert.Equal(Bnp1Powders.LineName(was), offered);
        Assert.True(vm.CanUndo);

        vm.UndoCommand.Execute(null);
        SameBytes(before, folder);
        Assert.Equal(was, store.Get(key));
        Assert.True(await vm.Close());
    }

    /// <summary>In Kolbe's model the sheet starts from the Ba the load keeps, as GMP's calibration
    /// window does (LoadsOwn, else store.For). Saved without a fit it is a new User line; the line the store had stays.</summary>
    [Fact]
    public async Task A_BNP1_sheet_starts_from_the_loads_own_Ba_and_saving_it_leaves_the_other_lines_alone()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var (store, _) = StoreWithOther();
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        store.Set(key, new Bnp1Entry(Bnp1Base.Double, Bnp1Book.FromBookBa(0.5), "user", null, Day));
        var mine = Assert.Single(store.Lines(key));
        var own = new Bnp1Entry(Bnp1Base.Single, Bnp1Book.FromBookBa(0.7), "user", null, Day);
        Bnp1LoadBa.Set(session.Doc, own);
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary") }.Gated();
        vm.TextAsk.Override = (_, _, _) => Task.FromResult<string?>("From the load");
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), store));
        await Settled(vm);
        Assert.Equal(Loc.F("Calib.BnpBa", Ogive.Core.BurnRate.Show(own.Ba), Ogive.Core.BurnRate.Unit, Loc.T("BurnRate.SingleBase")), vm.BnpText);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(2, store.Lines(key).Count);
        Assert.Equal(mine, store.Lines(key).Single(l => l.Id == mine.Id));
        var added = store.Lines(key).Single(l => l.Id != mine.Id);
        Assert.Equal((own.Ba, own.Base, "From the load"), (added.Ba, added.Base, added.Name));
        Assert.True(await vm.Close());
    }

    /// <summary>The chronograph's distance works the measured speeds back to the muzzle before they
    /// are compared. The sheet takes the kept distance, keeps a typed one, refuses a bad one, and says when no load has a
    /// bullet BC to work with.</summary>
    [Fact]
    public async Task The_chronograph_distance_moves_the_offsets_and_a_load_without_a_BC_says_so()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var (store, _) = StoreWithOther();
        Bnp1LoadBa.Set(session.Doc, new Bnp1Entry(Bnp1Base.Single, Bnp1Book.FromBookBa(0.7), "user", null, Day));
        session.Doc.Set("projectile", "g1bc", "0.4");
        Assert.True(PowderCalibration.HasBc(session.Doc.Snapshot()));
        double? kept = null;
        var vm = new CalibViewModel { ChronoDistance = () => kept, KeepChronoDistance = d => kept = d }.Gated();
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        var user = new UserDb(TestHome.NewFolder("userdb"));
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, user, store));
        await Settled(vm);
        Assert.Equal("", vm.DistanceText);
        var at0 = vm.Offsets!.Vmax;

        vm.DistanceText = "5";
        await Settled(vm);
        Assert.Equal(5, kept);
        var at5 = vm.Offsets!.Vmax;
        Assert.NotEqual(at0, at5);
        Assert.False(vm.NoBc);

        foreach (var bad in new[] { "x", "-1", "1001" })
        {
            vm.DistanceText = bad;
            Assert.True(vm.DistanceBad, bad);
            Assert.Equal(5, kept);
            // No fit with the distance from before the typo
            string shown = vm.BnpText;
            await vm.FitCommand.ExecuteAsync(null);
            Assert.NotEqual("", vm.Status);
            Assert.Equal((shown, false), (vm.BnpText, vm.Busy));
        }
        // typed while a fit runs: the box goes back to the distance the fit started with
        vm.DistanceText = "5";
        vm.Busy = true;
        vm.DistanceText = "7";
        Assert.Equal(("5", 5.0), (vm.DistanceText, kept));
        vm.Busy = false;
        vm.DistanceText = "0";   // off again
        await Settled(vm);
        Assert.False(vm.DistanceBad);
        Assert.Null(kept);
        Assert.Equal(at0, vm.Offsets!.Vmax);
        Assert.True(await vm.Close());

        // the kept distance is there the next time, in the units on screen
        kept = 3.048;
        session.Doc.Set("projectile", "g1bc", "0");
        session.Doc.Set("projectile", "g7bc", "0");
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Imperial, user, store));
        await Settled(vm);
        Assert.Equal("10", vm.DistanceText);
        Assert.True(vm.NoBc);
        Assert.Equal(at0, vm.Offsets!.Vmax);
        Assert.True(await vm.Close());
    }

    /// <summary>With no stored entry, GMP's seed (store.Resolve) takes the load's own Ba first, so
    /// the sheet starts from it, shown as seeded, instead of saying no burn rate is known.</summary>
    [Fact]
    public async Task With_no_stored_entry_a_BNP1_sheet_starts_from_the_loads_own_Ba_as_GMPs_seed_does()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        session.Doc.Set("propellant", "pname", NoStart);
        var (store, _) = StoreWithOther();
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        Assert.Null(store.Get(key));   // no saved or book entry for this powder
        var own = new Bnp1Entry(Bnp1Base.Single, Bnp1Book.FromBookBa(0.7), "user", null, Day);
        Bnp1LoadBa.Set(session.Doc, own);
        var vm = new CalibViewModel { Ask = (_, _, _, _) => Task.FromResult("secondary") }.Gated();
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), store));
        await Settled(vm);
        Assert.Equal("", vm.Problem);
        Assert.Contains(Ogive.Core.BurnRate.Show(own.Ba), vm.BnpText);
        Assert.True(await vm.Close());
    }

    /// <summary>A Kolbe fit starts from the powder's own Ba, never from a saved fit, so fitting twice
    /// gives the same Ba; the status says so when that is not the Ba on screen.</summary>
    [Fact]
    public async Task A_Kolbe_fit_starts_from_the_powders_own_Ba_and_says_so_and_fitting_again_gives_the_same()
    {
        Loc.Use("en");
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var (store, _) = StoreWithOther();
        var key = PowderModel.From(session.Doc.Snapshot()).Key;
        store.SetDefault(key, Bnp1Base.Single, Bnp1Book.FromBookBa(0.6));
        var start = store.Default(key)!;   // its base is the base table's
        Bnp1LoadBa.Set(session.Doc, new Bnp1Entry(start.Base, Bnp1Book.FromBookBa(0.5), "user", null, Day));
        var vm = new CalibViewModel().Gated();
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        Assert.True(vm.Open(session, [(name, session)], settings, UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), store));
        vm.FitGordons = false;   // Kolbe's fit alone, as before both models were ticked
        await Settled(vm);
        string said = Loc.F("Calib.Bnp1FitStart", Ogive.Core.BurnRate.Show(start.Ba));

        await vm.FitCommand.ExecuteAsync(null);
        // with no UI thread a late progress tick can land on the finished status: fit again then
        for (int i = 0; i < 5 && !vm.Status.Contains(said, StringComparison.Ordinal); i++) await vm.FitCommand.ExecuteAsync(null);
        Assert.Contains(said, vm.Status);
        string first = vm.BnpText;
        await vm.FitCommand.ExecuteAsync(null);
        Assert.Equal(first, vm.BnpText);

        // another base picked: the powder's own Ba was found for the other one, so the Ba on screen is the start
        Assert.Null(Calibration.OriginalBa(store, [new CalibrationFile(name, session.Doc.Snapshot(), key, [])],
            start.Base == Bnp1Base.Double ? Bnp1Base.Single : Bnp1Base.Double, TestContext.Current.CancellationToken));
        vm.ResetCommand.Execute(null);
        Assert.Equal("", vm.Status);
        await Settled(vm);
        Assert.True(await vm.Close());
    }

    // ---- the start from files -----------------------------------------------------------------------------------

    /// <summary>An example load with its measurements taken out: the open load has nothing to fit.</summary>
    static LoadSession Bare(string example)
    {
        var bare = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(example)), live: false);
        foreach (var sheet in Measurements.Sheets(bare.Doc)) Measurements.RemoveSheet(bare.Doc, sheet.Id);
        return bare;
    }

    /// <summary>Review nit 10: the user's own entry deleted while Save's question is up. Save then adds a copy, and Undo
    /// takes that copy out again (it must not "put back" the deleted entry over the copy).</summary>
    [Fact]
    public async Task An_entry_deleted_while_Save_asks_is_saved_as_a_copy_that_Undo_takes_out()
    {
        string name = Measured.Value[0].Name;
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var m = PowderModel.From(session.Doc.Snapshot());
        var (user, _) = UserWithOther(m);
        var mine = user.Add("propellant", PowderCalibrationSave.ToEntry(m, m.Key.Name));
        var vm = new CalibViewModel
        {
            Ask = (_, _, _, _) => { Assert.True(user.Delete("propellant", mine)); return Task.FromResult("primary"); },
            Today = () => Day,
        }.Gated();
        Assert.True(vm.Open(session, [(name, session)], new Settings(), UnitSet.Metric, user, null));
        await Settled(vm);

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("", vm.Problem);
        Assert.Equal(2, user.Entries("propellant").Count);   // the other powder and the new copy
        vm.UndoCommand.Execute(null);
        Assert.Single(user.Entries("propellant"));
        Assert.Equal("", vm.Problem);
        await Settled(vm);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task With_no_measured_open_load_the_sheet_starts_from_files_alone()
    {
        var first = Measured.Value[0];
        var other = Measured.Value.FirstOrDefault(x => !x.Powder.Equals(first.Powder));
        // the open load: one with another powder when there is one, so Use in this load must stay off
        using var active = Bare(other.Name ?? first.Name);
        var vm = new CalibViewModel { }.Gated();
        Assert.False(vm.CanOpen(active, [("bare", active)]));
        var said = new List<string>();
        vm.Say = said.Add;
        Assert.False(vm.Open(active, [("bare", active)], new Settings(), UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null));
        Assert.Equal(Loc.T("Calib.NoMeasuredCharge"), said.Single());

        string unreadable = Path.Combine(TestHome.NewFolder("calib-files"), "broken.grtload");
        File.WriteAllText(unreadable, "not a load");
        var paths = new List<string> { GmpLoads.Path_(first.Name), GmpLoads.Path_(first.Name), unreadable };
        if (other.Name != null) paths.Add(GmpLoads.Path_(other.Name));
        Assert.True(await vm.OpenOn(active, paths, new Settings(), UnitSet.Metric, new UserDb(TestHome.NewFolder("userdb")), null, () => true));
        Assert.True(vm.IsOpen);
        Assert.Equal(first.Powder.ToString(), vm.PowderName);
        Assert.Single(vm.Loads);
        Assert.Equal(first.Name, vm.Loads[0].Name);
        Assert.Contains(Loc.F("Calib.AlreadyListed", first.Name), vm.Status);
        Assert.Contains(Loc.F("Calib.CannotRead", "broken.grtload"), vm.Status);
        // review nit 15: the notes are said again in a new language
        try
        {
            Loc.Use("fi");
            vm.Relocalize();
            Assert.Contains(Loc.F("Calib.AlreadyListed", first.Name), vm.Status);
            Assert.Contains(Loc.F("Calib.CannotRead", "broken.grtload"), vm.Status);
        }
        finally { Loc.Use("en"); }
        vm.Relocalize();
        Assert.Contains(Loc.F("Calib.AlreadyListed", first.Name), vm.Status);
        if (other.Name != null)
        {
            Assert.Contains(Loc.F("Calib.OtherPowder", other.Name, other.Powder.ToString()), vm.Status);
            Assert.False(vm.ActiveHasPowder);
            Assert.False(vm.UseCommand.CanExecute(null));
        }
        // the start model is the first file's (GMP's StartModel)
        var start = PowderModel.From(PowderCalibration.Read(GmpLoads.Path_(first.Name)).Load);
        foreach (var n in Calibration.Lockable) Assert.Equal(start.Get(n), vm.Model!.Get(n));
        await Settled(vm);
        Assert.True(await vm.Close());
    }

    [Fact]
    public async Task Files_read_for_a_start_are_dropped_when_the_sheet_opens_meanwhile_or_the_load_changes()
    {
        var first = Measured.Value[0];
        using var active = Bare(first.Name);
        var vm = new CalibViewModel { }.Gated();
        var user = new UserDb(TestHome.NewFolder("userdb"));

        // the load shown changed while reading
        Assert.False(await vm.OpenOn(active, [GmpLoads.Path_(first.Name)], new Settings(), UnitSet.Metric, user, null, () => false));
        Assert.False(vm.IsOpen);

        // a second start asked meanwhile: the first one gets nothing, the second opens
        var late = vm.OpenOn(active, [GmpLoads.Path_(first.Name)], new Settings(), UnitSet.Metric, user, null, () => true);
        Assert.True(await vm.OpenOn(active, [GmpLoads.Path_(first.Name)], new Settings(), UnitSet.Metric, user, null, () => true));
        Assert.False(await late);
        Assert.Single(vm.Loads);

        // a sheet already open is never replaced
        Assert.False(await vm.OpenOn(active, [GmpLoads.Path_(first.Name)], new Settings(), UnitSet.Metric, user, null, () => true));
        await Settled(vm);
        Assert.True(await vm.Close());

        // from the search box or Add files: the files picked, no question; cancelled picking opens nothing
        vm.PickFiles = () => Task.FromResult<IReadOnlyList<string>>([]);
        Assert.False(await vm.OpenFromFiles(active, new Settings(), UnitSet.Metric, user, null, () => true, ask: false));
        bool asked = false;
        vm.Ask = (_, _, _, _) => { asked = true; return Task.FromResult("cancel"); };
        vm.PickFiles = () => Task.FromResult<IReadOnlyList<string>>([GmpLoads.Path_(first.Name)]);
        Assert.False(await vm.OpenFromFiles(active, new Settings(), UnitSet.Metric, user, null, () => true, ask: true));
        Assert.True(asked);
        Assert.False(vm.IsOpen);
        Assert.True(await vm.OpenFromFiles(active, new Settings(), UnitSet.Metric, user, null, () => true, ask: false));
        Assert.True(vm.IsOpen);
        await Settled(vm);
        Assert.True(await vm.Close());
    }

    // ---- OBT Auto Fit through a language change -----------------------------------------------------------------

    [Fact]
    public async Task A_language_change_keeps_Auto_Fits_ticks_and_its_step_3_result()
    {
        string name = Measured.Value[0].Name;
        var session = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(name)), live: false);
        var vm = new AutoFitViewModel { Post = a => a(), Today = () => Day };
        // a library database in GMP's plain-folder form holding the load's own powder
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var own = PowderModel.From(session.Doc.Snapshot());
        string plain = TestHome.NewFolder("plaindb");
        UserDb.WriteFile("propellant", [PowderCalibrationSave.ToEntry(own, own.Key.Name).With("id", "1")], Path.Combine(plain, "propellant.xml"));
        var db = ReloadingDb.Open(plain);
        Assert.True(db.Available, db.Reason);
        Assert.True(vm.Open(session, db, user, new Prefs { ChronoDistanceM = 0 }, new Settings(), UnitSet.Metric));
        await vm.WhenChecked();
        Assert.Equal(1, vm.Step);
        if (vm.Rows.Count(r => r.IsTicked) > ObtAutoFit.MinStrings) vm.Rows.First(r => r.IsTicked).IsTicked = false;
        var ticks = vm.Rows.Select(r => r.IsTicked).ToList();
        try
        {
            Loc.Use("de");
            vm.Relocalize();
            Assert.Equal(1, vm.Step);
            Assert.Equal(ticks, vm.Rows.Select(r => r.IsTicked));
            Assert.Equal(Format.Charge(vm.Start!.Strings[0].ChargeKg, UnitSet.Metric), vm.Rows[0].Charge);

            await vm.FitCommand.ExecuteAsync(null);
            Assert.True(vm.Step == 3, vm.Warning);
            var fitted = vm.Fitted;
            var after = vm.Rows.Select(r => r.SimAfter).ToList();
            string verdict = vm.Verdict;

            Loc.Use("fi");
            vm.Relocalize();
            Assert.Equal(3, vm.Step);
            Assert.Same(fitted, vm.Fitted);
            Assert.Equal(ticks, vm.Rows.Select(r => r.IsTicked));
            Assert.All(vm.Rows, r => Assert.False(r.CanTick));
            Assert.Equal(after.Select(a => a.Length > 0), vm.Rows.Select(r => r.SimAfter.Length > 0));
            Assert.NotEqual(verdict, vm.Verdict);   // the same result, said in Finnish
        }
        finally { Loc.Use("en"); }
        vm.Relocalize();
        Assert.Equal(3, vm.Step);
        vm.Close();
    }

    // ---- powder synthesis: Show in browser ----------------------------------------------------------------------

    /// <summary>Review nit 13: the browser copy's name fits Linux's 255 bytes whatever the script, cut on a whole
    /// character (never half a surrogate pair).</summary>
    [Fact]
    public void The_browser_copys_name_fits_in_255_bytes_on_a_whole_character()
    {
        var utf8 = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true);
        foreach (var title in new[] { new string('Ж', 200), string.Concat(Enumerable.Repeat("漢", 200)), string.Concat(Enumerable.Repeat("\U0001F52B", 100)),
                     "a" + string.Concat(Enumerable.Repeat("\U0001F52B", 100)), "Short" })
        {
            string name = SynthViewModel.BrowserName(title);
            Assert.EndsWith(".html", name);
            Assert.True(utf8.GetByteCount(name) <= 255, name);
            Assert.Equal(name, utf8.GetString(utf8.GetBytes(name)));   // no lone surrogate (it would throw)
        }
        Assert.Equal("Short.html", SynthViewModel.BrowserName("Short"));
        string odd = Format.FileName("a" + string.Concat(Enumerable.Repeat("\U0001F52B", 100)));
        Assert.False(char.IsHighSurrogate(odd[^1]));
    }

    /// <summary>Review I9: each Show writes to a folder of its own that only this user can open (never a shared
    /// "Ogive" folder in the temp folder), and such folders from earlier days are cleared at the next Show.</summary>
    [Fact]
    public async Task Show_in_browser_writes_the_HTML_list_to_a_new_temp_file_each_time_and_opens_it()
    {
        // a browser folder left from two days ago, and one from an hour ago (a browser may still be reading it)
        var old = Directory.CreateTempSubdirectory("Ogive-browser-");
        File.WriteAllText(Path.Combine(old.FullName, "old.html"), "");
        Directory.SetLastWriteTimeUtc(old.FullName, DateTime.UtcNow.AddDays(-2));
        var recent = Directory.CreateTempSubdirectory("Ogive-browser-");
        Directory.SetLastWriteTimeUtc(recent.FullName, DateTime.UtcNow.AddHours(-1));

        using var session = LoadSession.Open(SynthSheetTests.Example);
        var vm = new SynthViewModel();
        var rows = new[] { SynthSheetTests.Powder(session.Doc, "Slow", 0.9), SynthSheetTests.Powder(session.Doc, "Own") };
        vm.Open(session, new Settings(), rows, UnitSet.Metric);
        // a pressure target 3 % under the load's own, as SynthSheetTests sets it, so each powder finds a charge
        double p0 = Interior.Run(session.Doc.Snapshot(), new Settings()).MaxPressure;
        var bar = UnitSet.Metric.Result(Quantity.Pressure);
        vm.P.Enabled = true;
        vm.P.TargetText = bar.FromBase(p0 * 0.97).ToString("0", Loc.Culture);
        vm.P.MinText = bar.FromBase(p0 * 0.89).ToString("0", Loc.Culture);
        vm.P.MaxText = bar.FromBase(p0 * 1.05).ToString("0", Loc.Culture);
        foreach (var r in rows) vm.AddCommand.Execute(new SynthPowder(r, r.Info.Name, ""));
        vm.DrawCharts = (_, _, _, _) => [1, 2, 3];
        var opened = new List<string>();
        vm.OpenFile = p => { opened.Add(p); return true; };
        Assert.False(vm.ShowInBrowserCommand.CanExecute(null) && vm.HasResults);
        vm.ShowInBrowserCommand.Execute(null);
        Assert.Empty(opened);   // nothing to show yet

        await vm.StartCommand.ExecuteAsync(null);
        Assert.True(vm.HasResults);
        vm.ShowInBrowserCommand.Execute(null);
        vm.ShowInBrowserCommand.Execute(null);
        try
        {
            Assert.Equal(2, opened.Distinct().Count());
            Assert.Equal(2, opened.Select(Path.GetDirectoryName).Distinct().Count());   // a folder each
            Assert.False(Directory.Exists(old.FullName));
            Assert.True(Directory.Exists(recent.FullName));
            foreach (var p in opened)
            {
                var folder = Path.GetDirectoryName(p)!;
                Assert.Equal(Path.GetFullPath(EntryLink.TempRoot).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(folder));   // Ogive's own temp folder
                Assert.StartsWith("Ogive-browser-", Path.GetFileName(folder));
                if (!OperatingSystem.IsWindows())
                    Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
                Assert.EndsWith(".html", p);
                var bytes = File.ReadAllBytes(p);
                Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
                Assert.Equal(vm.Report().ToHtml(), File.ReadAllText(p));
            }
            Assert.Equal("", vm.Problem);

            vm.OpenFile = p => { opened.Add(p); return false; };
            vm.ShowInBrowserCommand.Execute(null);
            Assert.Equal(Loc.F("Synth.CouldNotOpen", Path.GetFileName(opened[^1])), vm.Problem);
        }
        finally
        {
            foreach (var p in opened) File.Delete(p);
            foreach (var d in opened.Select(Path.GetDirectoryName).Append(recent.FullName).Distinct())
                if (Directory.Exists(d)) Directory.Delete(d!, true);
        }
        vm.Close();
    }
}
