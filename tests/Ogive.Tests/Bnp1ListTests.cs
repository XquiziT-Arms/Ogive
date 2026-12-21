using System.Globalization;
using System.Reflection;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Bnp1List;

namespace Ogive.Tests;

/// <summary>The Kolbe powders list is GMP's list window. Every
/// powder Kolbe's model knows is listed with GMP's own numbers (its Ba, the starting value beside the user's own, the base
/// and where it comes from, the note, the source), and every change goes through GMP's store, base table and check file.
/// Values are compared, never written out.</summary>
public sealed class Bnp1ListTests
{
    static string StoreFile() => Path.Combine(TestHome.NewFolder("kolbe-store"), "bnp1-powders.json");

    /// <summary>A store whose base table is a user copy in its own folder (the shipped table until something is saved).</summary>
    static Bnp1PowderStore NewStore(string? json = null)
    {
        var path = StoreFile();
        if (json is not null) File.WriteAllText(path, json);
        var store = Bnp1PowderStore.Load(path);
        store.BaseTable = Bnp1BaseTable.Load(Path.Combine(Path.GetDirectoryName(path)!, Bnp1BaseTable.FileName));
        return store;
    }

    /// <summary>Every powder GMP ships a value or a base for: its book and load-data table (internal to GMP: read here by
    /// reflection, test only), a tester's base table, and a few it knows nothing about, at Qex values on both sides of
    /// the rule that guesses a base.</summary>
    static IReadOnlyList<(PowderName Powder, double Qex)> EveryShippedPowder()
    {
        var all = (IReadOnlyDictionary<string, Bnp1Entry>)typeof(Bnp1Book)
            .GetProperty("All", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var book = all.Keys.Select(k => new PowderName(k[..k.IndexOf('|')], k[(k.IndexOf('|') + 1)..]));
        var table = Bnp1BaseTable.Shipped().Rows.Select(r => r.Powder);
        var seen = new HashSet<PowderName>();
        var list = new List<(PowderName, double)>();
        int i = 0;
        foreach (var p in book.Concat(table))
            if (seen.Add(p)) list.Add((p, i++ % 2 == 0 ? 3600.0 : 4300.0));
        foreach (var (p, q) in new[] { (new PowderName("Nobody", "Ogive powder X"), 3500.0), (new PowderName("Nobody", "Ogive powder Y"), 4500.0) })
            list.Add((p, q));
        return list;
    }

    static Bnp1ListViewModel Open(Bnp1ListSource source, Bnp1PowderStore store, UserDb? user = null)
    {
        var vm = new Bnp1ListViewModel { Post = a => a(), Store = store, User = user, Source = () => source };
        vm.Reread = _ => Bnp1Powders.Rows(source, store, user);
        vm.Open(null!, Bnp1Powders.Rows(source, store, user));
        return vm;
    }

    /// <summary>The powder's newest User line (theirs or fitted), never its Kolbe default.</summary>
    static Bnp1Entry? Own(Bnp1PowderStore store, PowderName p) => store.Lines(p).LastOrDefault();

    static string GmpShow(double ba) => Bnp1Book.ToBookBa(ba).ToString("0.#####", CultureInfo.InvariantCulture);

    [Fact]
    public void Every_shipped_powder_shows_GMPs_numbers_with_or_without_an_own_entry()
    {
        var powders = EveryShippedPowder();
        Assert.True(powders.Count > 100);
        var store = NewStore();
        // an own entry on every seventh powder (the user's, or fitted), so the starting value beside it is checked too
        for (int k = 0; k < powders.Count; k += 7)
            store.Set(powders[k].Powder, new Bnp1Entry(k % 2 == 0 ? Bnp1Base.Single : Bnp1Base.Double, 0.3 + k * 1e-4,
                k % 14 == 0 ? "user" : "fitted", k % 14 == 0 ? null : "x.grtload", new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)));
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var vm = Open(source, store);

        var gmp = Bnp1PowderList.Rows(powders, store, source.InDb);
        Assert.Equal(gmp.Count, vm.Rows.Count);
        var mine = vm.Rows.ToDictionary(r => r.Powder.Row.RowKey);
        int own = 0, starting = 0;
        foreach (var g in gmp)
        {
            var r = mine[g.RowKey];
            string what = g.Powder.ToString();
            Assert.True(r.BaText == (g.Shown is { } e ? GmpShow(e.Ba) : ""), what);
            Assert.True(r.StartingText == (g.Own is not null && g.Starting is { } s ? GmpShow(s.Ba) : ""), what);
            Assert.True(r.BaseText == Bnp1Powders.BaseName(g.Base), what);
            Assert.True(r.NoteText == (g.BaseChoice?.Row?.Note is { Length: > 0 } n && n != Bnp1BaseTable.UnverifiedNote ? n : ""), what);
            Assert.True(r.IsLocked == g.IsDefault, what);
            Assert.True(r.IsOwn == (g.Own is not null), what);
            Assert.True(r.CanEditBase == (g.Own is not null), what);
            Assert.False(string.IsNullOrWhiteSpace(r.SourceText), what);
            Assert.False(string.IsNullOrWhiteSpace(r.BaseFromText), what);
            // the default's row shows what Kolbe's model uses for a load without its own Ba, a User line its own value
            Assert.True(g.Shown == (g.Own is null ? store.Default(g.Powder) : Assert.Single(store.Lines(g.Powder))), what);
            if (g.Own is not null) own++;
            if (r.StartingText.Length > 0) starting++;
        }
        Assert.True(own > 10 && starting > 0);
        // every book powder without an own entry shows its starting value
        Assert.All(gmp.Where(g => g.Own is null && Bnp1Book.IsStarting(g.Starting)), g => Assert.True(mine[g.RowKey].BaText.Length > 0, g.Powder.ToString()));

        // the check file is GMP's, number for number
        var check = Bnp1Powders.CheckRows(source, store);
        var gmpCheck = Bnp1BaseCheck.RowsOf(Bnp1PowderList.Rows(powders, store, source.InDb));
        Assert.True(Bnp1BaseCheck.Export(gmpCheck) == Bnp1BaseCheck.Export(check), "the check file differs from GMP's");
    }

    [Fact]
    public async Task A_typed_Ba_is_saved_as_yours_in_GMPs_unit_and_an_empty_box_puts_it_back()
    {
        var p = new PowderName("Nobody", "Ogive typed powder");
        var store = NewStore();
        var source = new Bnp1ListSource([(p, 3600)], [], new Dictionary<string, DbItem>());
        var vm = Open(source, store);
        string? said = null;
        vm.Changed = s => said = s;
        var row = Assert.Single(vm.Rows);
        Assert.False(row.IsLocked);   // in no database and in no table: the user's to set

        row.BaText = "0.61";
        var e = Own(store, p);
        Assert.NotNull(e);
        Assert.Equal("user", e.Source);
        Assert.Equal(Bnp1Book.FromBookBa(0.61), e.Ba, 12);
        Assert.NotNull(said);
        row = Assert.Single(vm.Rows);
        Assert.True(row.IsOwn);
        Assert.Equal("0.61", row.BaText);

        said = null;
        row.BaText = "0.61";   // the shown value typed back changes nothing
        Assert.Null(said);

        row.BaText = "-1";
        Assert.True(row.HasProblem);
        Assert.Equal(Bnp1Book.FromBookBa(0.61), store.Get(p)!.Ba, 12);
        row.BaText = "abc";
        Assert.True(row.HasProblem);

        row.BaText = "";   // an empty box deletes nothing: the value is put back
        Assert.Equal("0.61", row.BaText);
        Assert.NotNull(Own(store, p));

        string? asked = null;
        vm.Ask = (_, text, _, _) => { asked = text; return Task.FromResult(true); };
        vm.Selected = 0;
        Assert.True(vm.CanDeleteLines);
        await vm.DeleteLines();
        Assert.Contains(p.Name, asked);
        Assert.Null(Own(store, p));
        Assert.False(Assert.Single(vm.Rows).IsOwn);
    }

    [Fact]
    public void A_Kolbe_default_stays_read_only_and_its_number_is_put_back()
    {
        var powders = EveryShippedPowder();
        var store = NewStore();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var vm = Open(source, store);
        var row = vm.Rows.First(r => r.IsLocked && r.BaText.Length > 0);
        string before = row.BaText;
        row.BaText = "0.12345";
        Assert.True(before == row.BaText, "the shipped number was not put back");
        Assert.True(Own(store, row.Powder.Row.Powder) is null);
        Assert.False(row.CanEditBa);
        Assert.False(row.CanEditBase);
        Assert.Equal(Loc.T("KolbeList.Locked"), row.BaTip);
    }

    [Fact]
    public void A_new_base_for_your_own_entry_keeps_its_Ba()
    {
        var p = new PowderName("Nobody", "Ogive base powder");
        var store = NewStore();
        store.Set(p, new Bnp1Entry(Bnp1Base.Single, 0.4, "fitted", "a.grtload", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        var vm = Open(new Bnp1ListSource([(p, 3600)], [], new Dictionary<string, DbItem>()), store);
        var row = Assert.Single(vm.Rows);
        Assert.True(row.CanEditBase);
        row.BaseIndex = 1;   // Double base
        var e = store.Get(p)!;
        Assert.Equal(Bnp1Base.Double, e.Base);
        Assert.Equal(0.4, e.Ba, 12);
        Assert.Equal("user", e.Source);
        Assert.Equal(Loc.T("BurnRate.DoubleBase"), Assert.Single(vm.Rows).BaseText);
    }

    [Fact]
    public async Task Back_to_starting_value_asks_then_restores_the_Kolbe_default_and_leaves_your_lines_and_the_load_alone()
    {
        var folder = TestHome.NewFolder("kolbe-load");
        var path = Path.Combine(folder, "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var s = LoadSession.Open(path);
        var p = PowderModel.From(s.Doc.Snapshot()).Key;
        var store = NewStore();
        var shipped = EveryShippedPowder().First(x => store.Default(x.Powder) is not null).Powder;
        var start = store.Default(shipped)!;
        store.SetDefault(shipped, start.Base, start.Ba * 1.1);
        Assert.True(store.IsDefaultEdited(shipped));
        store.Set(shipped, new Bnp1Entry(Bnp1Base.Single, 0.44, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        store.Set(p, new Bnp1Entry(Bnp1Base.Single, 0.45, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        Bnp1LoadBa.Set(s.Doc, new Bnp1Entry(Bnp1Base.Single, 0.45, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        string withBa = s.Doc.Snapshot().ToString();
        Assert.NotNull(Bnp1LoadBa.Read(s.Doc.Snapshot()));

        var source = new Bnp1ListSource([(p, 3600), (shipped, 3600)], [(p, 3600), (shipped, 3600)], new Dictionary<string, DbItem>());
        var vm = Open(source, store);
        vm.Open(s, Bnp1Powders.Rows(source, store, null));
        string? asked = null;
        vm.Ask = (_, text, _, _) => { asked = text; return Task.FromResult(false); };
        vm.Selected = vm.Rows.ToList().FindIndex(r => r.IsOwn && r.Name == shipped.Name);
        Assert.False(vm.CanBackToStarting);   // a User line has no starting value to go back to: it is deleted
        vm.Selected = vm.Rows.ToList().FindIndex(r => r.Powder.IsEditedDefault);
        Assert.True(vm.CanBackToStarting);
        await vm.BackToStarting();
        Assert.Contains(shipped.Name, asked);
        Assert.True(store.IsDefaultEdited(shipped));   // said no

        vm.Ask = (_, _, _, _) => Task.FromResult(true);
        await vm.BackToStarting();
        Assert.False(store.IsDefaultEdited(shipped));
        Assert.True(start == store.Default(shipped), "the starting value did not come back");
        Assert.NotNull(Own(store, shipped));
        Assert.NotNull(Own(store, p));
        Assert.True(withBa == s.Doc.Snapshot().ToString(), "the load was changed");
        Assert.False(vm.CanBackToStarting);
    }

    [Fact]
    public async Task Delete_propellant_names_them_and_deletes_only_your_own_propellants()
    {
        var user = new UserDb(TestHome.NewFolder("kolbe-user"));
        var mine = new PowderName("Ogive Maker", "Ogive own powder");
        user.Add("propellant", UserEntry.FromValues([("mname", mine.Maker), ("pname", mine.Name), ("Qex", "3700")]));
        var db = new PowderName("Nobody", "Ogive database powder");
        var store = NewStore();
        store.Set(mine, new Bnp1Entry(Bnp1Base.Single, 0.5, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        var source = new Bnp1ListSource([(db, 3600), (mine, 3700)], [(db, 3600)], new Dictionary<string, DbItem>());
        var vm = Open(source, store, user);
        vm.Reread = _ => Bnp1Powders.Rows(new Bnp1ListSource(
            [(db, 3600), .. Bnp1PowderList.UserPropellants(user).Select(x => (x, 3700.0))], [(db, 3600)], new Dictionary<string, DbItem>()), store, user);
        var own = vm.Rows.Single(r => r.Name == mine.Name);
        Assert.True(own.IsUserPropellant);
        Assert.False(vm.Rows.Single(r => r.Name == db.Name).IsUserPropellant);

        vm.Picked = vm.Rows.ToList();   // both picked: only the own propellant is deleted
        Assert.True(vm.CanDeletePropellant);
        string? asked = null;
        bool danger = false;
        vm.Ask = (_, text, _, d) => { (asked, danger) = (text, d); return Task.FromResult(true); };
        await vm.DeletePropellant();
        Assert.Contains("Ogive Maker Ogive own powder", asked);
        Assert.DoesNotContain(db.Name, asked);
        Assert.True(danger);
        Assert.Empty(user.Entries("propellant"));
        Assert.True(Own(store, mine) is null);
        Assert.Equal(db.Name, Assert.Single(vm.Rows).Name);
    }

    [Fact]
    public void A_user_propellant_is_left_out_of_the_list_until_the_Kolbe_file_has_a_line_for_it()
    {
        // The Kolbe list holds only Kolbe powders and Kolbe-fitted ones
        var user = new UserDb(TestHome.NewFolder("kolbe-user-propellant"));
        foreach (var name in new[] { "Ogive plain", "Ogive plain (fitted 2026-12-16)", "Ogive Mixed Case" })
            user.Add("propellant", UserEntry.FromValues([("mname", "Ogive Maker"), ("pname", name), ("Qex", "3700")]));
        using var db = ReloadingDb.Open("");
        var powders = Bnp1PowderList.Powders(db);
        Assert.DoesNotContain(powders, x => x.Powder.Maker == "Ogive Maker");

        var store = NewStore();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        Assert.DoesNotContain(Bnp1Powders.Rows(source, store, user), r => r.Name.StartsWith("Ogive", StringComparison.OrdinalIgnoreCase));

        var mine = new PowderName("Ogive Maker", "Ogive Mixed Case");
        store.Set(mine, new Bnp1Entry(Bnp1Base.Single, 0.5, "user", null, new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc)));
        var rows = Bnp1Powders.Rows(source, store, user);
        var row = Assert.Single(rows, r => r.Name.StartsWith("Ogive", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Ogive Mixed Case", row.Name);   // the user's own spelling, not the store's lower-case key
        Assert.True(row.Row.IsUserPropellant);
    }

    [Fact]
    public void Remove_old_seeded_entries_removes_only_them()
    {
        var store = NewStore("""
            { "Version": 1, "Powders": {
              "nobody|ogive kept": { "Base": "Single", "Ba": 0.5, "Source": "user", "FittedFrom": null, "Date": "2026-12-09T10:00:00Z" },
              "nobody|old seed": { "Base": "Double", "Ba": 0.3, "Source": "seeded from GRT", "FittedFrom": null, "Date": "2026-11-01T10:00:00Z" }
            } }
            """);
        var vm = Open(new Bnp1ListSource([], [], new Dictionary<string, DbItem>()), store);
        Assert.Equal(1, vm.OldSeeded);
        Assert.True(vm.HasOldSeeded);
        Assert.Equal("ogive kept", Assert.Single(vm.Rows).Name);   // the old seed is not listed
        vm.RemoveOldSeeded();
        Assert.Equal(0, vm.OldSeeded);
        Assert.True(Own(store, new PowderName("Nobody", "Ogive kept")) is not null);
        Assert.Equal(0, store.OldSeededCount());
    }

    [Fact]
    public async Task Export_then_import_a_checked_file_changes_the_base_table_and_the_default_as_GMP_does()
    {
        var powders = EveryShippedPowder();
        var store = NewStore();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var vm = Open(source, store);
        var file = Path.Combine(TestHome.NewFolder("kolbe-check"), Bnp1Powders.ExportName(new DateTime(2026, 12, 10)));
        vm.PickSave = _ => Task.FromResult<string?>(file);
        await vm.Export();
        Assert.False(vm.HasError);
        var bytes = File.ReadAllBytes(file);
        Assert.Equal(Bnp1BaseCheck.Encoding.GetPreamble(), bytes[..3]);
        var check = Bnp1Powders.CheckRows(source, store);
        Assert.True(Bnp1BaseCheck.Export(check) == Bnp1BaseCheck.Encoding.GetString(bytes[3..]), "the written file is not GMP's check file");

        // the file as it came back: nothing changed, so nothing to do
        vm.PickOpen = () => Task.FromResult<string?>(file);
        string? said = null;
        vm.Say = s => said = s;
        await vm.Import();
        Assert.Equal(Loc.T("KolbeList.ImportNone"), said);

        // A tester's base filled on one row and a new Ba on another
        var a = check.First(r => r.Ba is not null);
        var b = check.First(r => r.Ba is not null && !r.Powder.Equals(a.Powder));
        var flip = a.Base == Bnp1Base.Single ? "Double" : "Single";
        var lines = File.ReadAllText(file).TrimStart('﻿').Split("\r\n").ToList();
        var header = CsvText.Records(lines[0]).First();
        int charlieCol = header.ToList().FindIndex(h => h.Contains("Charlie", StringComparison.OrdinalIgnoreCase) && h.Contains("base", StringComparison.OrdinalIgnoreCase));
        Assert.True(charlieCol >= 0);
        string Line(Bnp1CheckRow r, string charlieBase, double? ba) => string.Join(',', CsvText.Quote(r.Powder.Maker), CsvText.Quote(r.Powder.Name),
            r.Base == Bnp1Base.Double ? "Double" : "Single", ba is { } v ? Bnp1BaseCheck.ShowBa(v) : "", "", "", charlieBase, "");
        Assert.Equal(8, header.Count);
        File.WriteAllText(file, lines[0] + "\r\n" + Line(a, flip, a.Ba) + "\r\n" + Line(b, "", b.Ba!.Value * 1.1) + "\r\n", Bnp1BaseCheck.Encoding);

        var expected = Bnp1BaseCheck.Changes(File.ReadAllText(file), check);
        Assert.Equal(2, expected.Count);
        string? asked = null;
        vm.Ask = (_, text, _, _) => { asked = text; return Task.FromResult(true); };
        string? changed = null;
        vm.Changed = s => changed = s;
        await vm.Import();
        Assert.Contains(Loc.T("KolbeList.ImportOverwrite"), asked);
        Assert.Contains(Bnp1Powders.Describe(expected[0]), asked);
        Assert.NotNull(changed);
        var row = store.BaseTable.Find(a.Powder);
        Assert.NotNull(row);
        Assert.Equal(Bnp1BaseTable.CharlieSource, row.Source);
        Assert.Equal(flip == "Double" ? Bnp1Base.Double : Bnp1Base.Single, row.Base);
        Assert.True(File.Exists(store.BaseTable.UserFile));   // the user's copy, never the shipped table
        Assert.True(store.IsDefaultEdited(b.Powder));
        var e = store.Default(b.Powder);
        Assert.NotNull(e);
        Assert.Equal(Bnp1Entry.EditedSource, e.Source);
        Assert.True(Math.Abs(expected[1].NewBa!.Value - e.Ba) < 1e-12);   // compared, never shown
        Assert.Empty(store.OwnEntries());   // no User line made
        var shown = vm.Rows.Single(r => r.Powder.Row.Powder.Equals(b.Powder));
        Assert.False(shown.IsOwn);
        Assert.True(shown.Powder.IsEditedDefault);
    }

    [Fact]
    public async Task A_file_that_is_not_a_check_file_says_so_and_changes_nothing()
    {
        var powders = EveryShippedPowder();
        var store = NewStore();
        var vm = Open(new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>()), store);
        var file = Path.Combine(TestHome.NewFolder("kolbe-bad"), "not a check file.csv");
        File.WriteAllText(file, "a,b,c\r\n1,2,3\r\n");
        vm.PickOpen = () => Task.FromResult<string?>(file);
        bool asked = false;
        vm.Ask = (_, _, _, _) => { asked = true; return Task.FromResult(true); };
        await vm.Import();
        Assert.True(vm.HasError);
        Assert.Contains("not a check file.csv", vm.Error);
        Assert.False(asked);
        Assert.Null(store.BaseTable.UserFile is { } f && File.Exists(f) ? f : null);
    }

    [Fact]
    public void Only_mine_and_Kolbe_defaults_exclude_each_other()
    {
        var powders = EveryShippedPowder();
        var store = NewStore();
        store.Set(powders[0].Powder, new Bnp1Entry(Bnp1Base.Single, 0.5, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        var vm = Open(new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>()), store);
        int all = vm.Rows.Count;
        vm.OnlyMine = true;
        Assert.True(Assert.Single(vm.Rows).IsOwn);
        vm.KolbeDefaults = true;
        Assert.False(vm.OnlyMine);
        Assert.Equal(all - 1, vm.Rows.Count);
        Assert.All(vm.Rows, r => Assert.True(r.IsLocked));
        vm.OnlyMine = true;
        Assert.False(vm.KolbeDefaults);
        vm.OnlyMine = false;
        Assert.Equal(all, vm.Rows.Count);
        Assert.Contains(all.ToString(CultureInfo.CurrentCulture), vm.CountText);
    }

    [Fact]
    public void A_long_list_in_a_question_lists_every_line_as_GMP_does()
    {
        // GMP's list question shows every change; Ogive's question scrolls
        var lines = Enumerable.Range(1, 20).Select(i => "line " + i).ToList();
        Assert.Equal(lines, Bnp1ListViewModel.Listed(lines).Split('\n'));
        Assert.Equal("a\nb", Bnp1ListViewModel.Listed(["a", "b"]));
    }

    /// <summary>A check file with a base flipped on one row and a new Ba on another (two changes).</summary>
    static (string File, Bnp1CheckRow A, Bnp1CheckRow B) TwoChanges(Bnp1ListSource source, Bnp1PowderStore store)
    {
        var check = Bnp1Powders.CheckRows(source, store);
        var a = check.First(r => r.Ba is not null);
        var b = check.First(r => r.Ba is not null && !r.Powder.Equals(a.Powder));
        var file = Path.Combine(TestHome.NewFolder("kolbe-check"), "two changes.csv");
        Bnp1BaseCheck.Write(file, check);
        var lines = File.ReadAllText(file).TrimStart('\uFEFF').Split("\r\n").ToList();
        string Line(Bnp1CheckRow r, string charlieBase, double? ba) => string.Join(',', CsvText.Quote(r.Powder.Maker), CsvText.Quote(r.Powder.Name),
            r.Base == Bnp1Base.Double ? "Double" : "Single", ba is { } v ? Bnp1BaseCheck.ShowBa(v) : "", "", "", charlieBase, "");
        File.WriteAllText(file, lines[0] + "\r\n" + Line(a, a.Base == Bnp1Base.Single ? "Double" : "Single", a.Ba) + "\r\n"
            + Line(b, "", b.Ba!.Value * 1.1) + "\r\n", Bnp1BaseCheck.Encoding);
        Assert.Equal(2, Bnp1BaseCheck.Changes(File.ReadAllText(file), check).Count);
        return (file, a, b);
    }

    /// <summary>The base table is saved but the store can't be: the failure is shown, "Imported" is not,
    /// and the base table's file and rows are as they were (nothing half-written).</summary>
    [Fact]
    public async Task An_import_whose_Ba_values_cannot_be_saved_says_so_and_leaves_the_base_table_as_it_was()
    {
        var powders = EveryShippedPowder();
        var storeFile = StoreFile();
        var store = Bnp1PowderStore.Load(storeFile);
        var tableFile = Path.Combine(Path.GetDirectoryName(storeFile)!, Bnp1BaseTable.FileName);
        store.BaseTable = Bnp1BaseTable.Load(tableFile);
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var vm = Open(source, store);
        var (file, a, b) = TwoChanges(source, store);
        var rowBefore = store.BaseTable.Find(a.Powder);
        Directory.CreateDirectory(storeFile);   // the store's file can't be written: a folder holds its name
        File.WriteAllText(Path.Combine(storeFile, "keep"), "");
        vm.PickOpen = () => Task.FromResult<string?>(file);
        vm.Ask = (_, _, _, _) => Task.FromResult(true);
        string? changed = null;
        vm.Changed = s => changed = s;
        await vm.Import();
        Assert.True(vm.HasError);
        Assert.Null(changed);
        Assert.False(File.Exists(tableFile));   // the table had no file before: none now
        Assert.Equal(rowBefore, store.BaseTable.Find(a.Powder));
        Assert.False(store.IsDefaultEdited(b.Powder));
        Assert.Null(Own(store, b.Powder));
    }

    /// <summary>Same with a base table that had a file: it is put back byte for byte.</summary>
    [Fact]
    public void A_failed_import_puts_back_the_base_tables_own_file()
    {
        var powders = EveryShippedPowder();
        var storeFile = StoreFile();
        var store = Bnp1PowderStore.Load(storeFile);
        var tableFile = Path.Combine(Path.GetDirectoryName(storeFile)!, Bnp1BaseTable.FileName);
        store.BaseTable = Bnp1BaseTable.Load(tableFile);
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var p = powders.First(x => store.BaseTable.Find(x.Powder) is not null).Powder;
        var row = store.BaseTable.Find(p)!;
        store.BaseTable.Save([row with { Note = "Ogive test note" }]);
        var bytes = File.ReadAllBytes(tableFile);
        var (file, a, _) = TwoChanges(source, store);
        var changes = Bnp1Powders.ReadImport(file, source, store);
        var rowBefore = store.BaseTable.Find(a.Powder);
        Directory.CreateDirectory(storeFile);
        File.WriteAllText(Path.Combine(storeFile, "keep"), "");
        Assert.ThrowsAny<IOException>(() => Bnp1Powders.Apply(store, changes));
        Assert.Equal(bytes, File.ReadAllBytes(tableFile));
        Assert.Equal(rowBefore, store.BaseTable.Find(a.Powder));
        Assert.Equal("Ogive test note", store.BaseTable.Find(p)!.Note);
    }

    /// <summary>The user database can't be written: the failure is shown, "Deleted" is not, the propellant
    /// is still there and so is its Ba in the store.</summary>
    [Fact]
    public async Task A_delete_that_cannot_be_written_says_so_and_keeps_the_propellant_and_its_Ba()
    {
        if (OperatingSystem.IsWindows()) return;   // a read-only folder is the Unix way to make the write fail
        var userFolder = TestHome.NewFolder("kolbe-user-ro");
        var user = new UserDb(userFolder);
        var mine = new PowderName("Ogive Maker", "Ogive own powder");
        user.Add("propellant", UserEntry.FromValues([("mname", mine.Maker), ("pname", mine.Name), ("Qex", "3700")]));
        var store = NewStore();
        store.Set(mine, new Bnp1Entry(Bnp1Base.Single, 0.5, "user", null, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)));
        var source = new Bnp1ListSource([(mine, 3700)], [], new Dictionary<string, DbItem>());
        var vm = Open(source, store, user);
        vm.Reread = _ => Bnp1Powders.Rows(new Bnp1ListSource(
            [.. Bnp1PowderList.UserPropellants(user).Select(x => (x, 3700.0))], [], new Dictionary<string, DbItem>()), store, user);
        vm.Picked = vm.Rows.ToList();
        vm.Ask = (_, _, _, _) => Task.FromResult(true);
        string? changed = null;
        vm.Changed = s => changed = s;
        var mode = File.GetUnixFileMode(userFolder);
        File.SetUnixFileMode(userFolder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try { await vm.DeletePropellant(); }
        finally { File.SetUnixFileMode(userFolder, mode); }
        Assert.True(vm.HasError);
        Assert.Null(changed);
        Assert.Single(user.Entries("propellant"));
        Assert.True(Own(store, mine) is not null);
        Assert.Equal(0.5, Own(store, mine)!.Ba, 12);
    }
}
