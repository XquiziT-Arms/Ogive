using System.Globalization;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Delta;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.DbChange;
using Xunit;
using Changes = Ogive.Core.DbChange;

namespace Ogive.Tests;

/// <summary>After a GMP database update, the entries of the user's loads that changed, each load run
/// with the old and the new data through GMP's engine (to the digit GMP's formats show), and the user's choice: keep the old
/// data or use the new, each one undo step. A load file is never written without that choice; the file before is kept in
/// the load history.</summary>
[Collection("Language")]
public class Round69DbChangeTests
{
    static readonly Grt.Engine.Settings Settings = new();

    /// <summary>A copy of a GMP example load in a folder of its own.</summary>
    static string LoadCopy(int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("dbchange-loads"), "my load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        return path;
    }

    /// <summary>A plain database folder (GMP's <c>&lt;table&gt;.xml</c> files) holding the load's own cartridge, bullet and
    /// powder, the powder as <paramref name="powder"/> makes it (null: left out).</summary>
    static string Folder(string loadPath, Func<UserEntry, UserEntry?> powder)
    {
        var doc = GrtLoadFile.Open(loadPath);
        string folder = TestHome.NewFolder("dbchange-db");
        foreach (var table in Changes.Tables)
        {
            var entry = DbEntry.EntryFromLoad(table, doc);
            var rows = table == "propellant" ? (powder(entry) is { } p ? [p] : []) : new[] { entry };
            UserDb.WriteFile(table, rows.Select(r => r.With("id", "1")), Path.Combine(folder, table + ".xml"));
        }
        if (!File.Exists(Path.Combine(folder, "propellant.xml"))) UserDb.WriteFile("propellant", [], Path.Combine(folder, "propellant.xml"));
        return folder;
    }

    static UserEntry Same(UserEntry e) => e;

    /// <summary>The powder with its heat of explosion 3 % higher: a change GMP's comparison sees and its engine feels.</summary>
    static UserEntry Hotter(UserEntry e)
    {
        double qex = double.Parse(e.Get("Qex"), CultureInfo.InvariantCulture);
        return e.With("Qex", (qex * 1.03).ToString("R", CultureInfo.InvariantCulture));
    }

    static ReloadingDb Open(string folder)
    {
        var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        return db;
    }

    sealed record Setup(string Load, string OldFolder, string NewFolder, ReloadingDb Now, SideStore Store, DbChangeViewModel Vm, List<string> Problems, List<string> Said);

    static Setup Make(Func<UserEntry, UserEntry?>? newPowder = null, SideStore? store = null, string? load = null)
    {
        Loc.Use("en");
        load ??= LoadCopy();
        string oldFolder = Folder(load, Same), newFolder = Folder(load, newPowder ?? Hotter);
        var now = Open(newFolder);
        store ??= new SideStore(TestHome.NewFolder("dbchange-store"));
        var problems = new List<string>();
        var said = new List<string>();
        var vm = new DbChangeViewModel
        {
            Database = () => now, LoadPaths = () => [load], Settings = () => Settings, Store = () => store,
            RunWork = work => Task.FromResult(work()), SayProblem = (t, _) => problems.Add(t), Say = said.Add,
            Now = () => new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
        };
        return new(load, oldFolder, newFolder, now, store, vm, problems, said);
    }

    static async Task<DbChangeRow> Checked(Setup s)
    {
        s.Vm.OpenWith(UnitSet.Metric, Changes.Picked(s.OldFolder));
        await s.Vm.Working;
        Assert.False(s.Vm.Running);
        return Assert.Single(s.Vm.Rows);
    }

    // ── which entries changed ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Only_the_changed_entry_of_a_load_is_listed_with_the_columns_that_changed()
    {
        var s = Make();
        using var old = Open(s.OldFolder);
        var scan = Changes.Scan([s.Load, s.Load, Path.Combine(Path.GetDirectoryName(s.Load)!, "not there.grtload")], s.Now, old, null, TestContext.Current.CancellationToken);
        Assert.Equal(1, scan.Checked);
        Assert.Equal(0, scan.Unreadable);
        var item = Assert.Single(scan.Items);
        var part = Assert.Single(item.Parts);
        Assert.Equal("propellant", part.Table);
        Assert.Contains("Qex", part.Columns);
        Assert.False(part.Removed);
        Assert.True(part.LoadHeldOld);
        Assert.Equal(64, part.NewHash.Length);
        Assert.Equal(LoadHistory.HashOf(File.ReadAllBytes(s.Load)), item.FileHash);

        // the same database on both sides: nothing changed
        using var same = Open(Folder(s.Load, Same));
        Assert.Empty(Changes.Scan([s.Load], same, old, null, TestContext.Current.CancellationToken).Items);
    }

    [Fact]
    public void A_removed_powder_is_listed_and_the_load_can_only_keep_its_own_data()
    {
        var s = Make(_ => null);
        using var old = Open(s.OldFolder);
        var part = Assert.Single(Assert.Single(Changes.Scan([s.Load], s.Now, old, null, TestContext.Current.CancellationToken).Items).Parts);
        Assert.True(part.Removed);
        Assert.Equal("removed", part.NewHash);
    }

    [Fact]
    public void A_file_that_is_not_a_load_is_counted_and_never_stops_the_check()
    {
        var s = Make();
        string bad = Path.Combine(Path.GetDirectoryName(s.Load)!, "broken.grtload");
        File.WriteAllText(bad, "not a load");
        using var old = Open(s.OldFolder);
        var scan = Changes.Scan([bad, s.Load], s.Now, old, null, TestContext.Current.CancellationToken);
        Assert.Equal(1, scan.Unreadable);
        Assert.Single(scan.Items);
    }

    // ── GMP's numbers, side by side ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_old_and_new_results_are_GMPs_engine_on_the_load_as_saved_and_with_the_new_row()
    {
        var s = Make();
        byte[] before = File.ReadAllBytes(s.Load);
        var row = await Checked(s);
        var saved = Simulation.Run(GrtLoadFile.Open(s.Load).Snapshot(), Settings);
        var updatedDoc = GrtLoadFile.Open(s.Load);
        using (updatedDoc.UndoStep())
        {
            s.Now.Apply("propellant", 1, updatedDoc);
            LoadEdit.Link(updatedDoc, Fields.SeatingDepth, Fields.Oal);
        }
        var updated = Simulation.Run(updatedDoc.Snapshot(), Settings);
        Assert.True(saved.HasNumbers && updated.HasNumbers);
        var v = row.Results[0];
        Assert.Equal(Format.MuzzleVelocity(saved.Result.MuzzleVelocity, UnitSet.Metric), v.Old);
        Assert.Equal(Format.MuzzleVelocity(updated.Result.MuzzleVelocity, UnitSet.Metric), v.New);
        Assert.True(v.Changed);
        Assert.Equal(Format.Pressure(saved.Result.MaxPressure, UnitSet.Metric), row.Results[1].Old);
        Assert.Equal(Format.Pressure(updated.Result.MaxPressure, UnitSet.Metric), row.Results[1].New);
        Assert.True(updated.Result.MuzzleVelocity > saved.Result.MuzzleVelocity);
        Assert.Contains(row.Inputs, i => i.Changed);
        Assert.True(row.CanAccept);
        Assert.Contains("1", s.Vm.CountsText);
        // never silent: the check wrote nothing
        Assert.Equal(before, File.ReadAllBytes(s.Load));
        Assert.False(File.Exists(s.Store.PathOf(DbChanges.Name)));

        s.Vm.SetUnits(UnitSet.Imperial);
        Assert.Equal(Format.MuzzleVelocity(updated.Result.MuzzleVelocity, UnitSet.Imperial), Assert.Single(s.Vm.Rows).Results[0].New);
    }

    // ── keep the old, use the new, undo ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Keeping_the_old_data_leaves_the_file_alone_holds_until_the_row_changes_again_and_undoes()
    {
        var s = Make();
        byte[] before = File.ReadAllBytes(s.Load);
        var row = await Checked(s);
        s.Vm.Pin(row);
        Assert.Equal(before, File.ReadAllBytes(s.Load));
        Assert.Empty(s.Vm.Rows);
        Assert.True(s.Vm.CanUndo);
        var choice = Assert.Single(DbChanges.Open(s.Store).Data.Choices);
        Assert.Equal(DbChoice.Pinned, choice.Choice);
        Assert.NotNull(choice.OldVelocityMs);
        Assert.NotNull(choice.NewVelocityMs);
        Assert.Single(s.Vm.Choices);

        // a sheet opened again does not list it; one more change of the row lists it again
        var again = Make(store: s.Store, load: s.Load);
        again.Vm.OpenWith(UnitSet.Metric, Changes.Picked(s.OldFolder));
        await again.Vm.Working;
        Assert.Empty(again.Vm.Rows);
        Assert.Contains("1", again.Vm.CountsText);
        var hotter = Make(e => Hotter(Hotter(e)), s.Store, s.Load);
        hotter.Vm.OpenWith(UnitSet.Metric, Changes.Picked(s.OldFolder));
        await hotter.Vm.Working;
        Assert.Single(hotter.Vm.Rows);

        s.Vm.Undo();
        Assert.Empty(DbChanges.Open(s.Store).Data.Choices);
        Assert.Single(s.Vm.Rows);
        Assert.False(s.Vm.CanUndo);
        Assert.Equal(before, File.ReadAllBytes(s.Load));
    }

    [Fact]
    public async Task Using_the_new_data_writes_the_load_with_GMPs_code_keeps_the_old_file_in_history_and_undoes()
    {
        var s = Make();
        byte[] before = File.ReadAllBytes(s.Load);
        var replaced = new List<string>();
        s.Vm.FileReplaced = replaced.Add;
        var row = await Checked(s);
        s.Vm.Accept(row);
        Assert.Empty(s.Problems);
        Assert.Equal([s.Load], replaced);
        var written = GrtLoadFile.Open(s.Load);
        Assert.True(DbEntry.SameValues("propellant", written, s.Now.Entry("propellant", 1)));
        Assert.Empty(s.Vm.Rows);
        var choice = Assert.Single(DbChanges.Open(s.Store).Data.Choices);
        Assert.Equal(DbChoice.Accepted, choice.Choice);
        Assert.Equal(LoadHistory.HashOf(before), choice.BeforeHash);
        Assert.Equal(LoadHistory.HashOf(File.ReadAllBytes(s.Load)), choice.AfterHash);
        Assert.Equal(before, LoadHistory.Get(s.Store, choice.BeforeHash));
        var history = LoadHistory.Find(LoadHistory.Open(s.Store).Data, Path.GetFullPath(s.Load));
        Assert.NotNull(history);
        Assert.Contains(history!.Versions, v => v.Hash == choice.BeforeHash);

        // one step back: the file as it was, the choice gone
        s.Vm.Undo();
        Assert.Equal(before, File.ReadAllBytes(s.Load));
        Assert.Empty(DbChanges.Open(s.Store).Data.Choices);
        Assert.Single(s.Vm.Rows);
        Assert.Equal(2, replaced.Count);
    }

    [Fact]
    public async Task Using_the_new_data_is_refused_when_the_file_changed_or_its_tab_has_unsaved_changes()
    {
        var s = Make();
        var row = await Checked(s);
        using (var session = LoadSession.Open(s.Load))
        {
            long id = Measurements.NewSheet(session.Doc, "Day");
            Assert.True(session.Changed);
            s.Vm.OpenLoads = () => [session];
            byte[] before = File.ReadAllBytes(s.Load);
            s.Vm.Accept(row);
            Assert.Equal(before, File.ReadAllBytes(s.Load));
            Assert.Single(s.Problems);
        }
        s.Vm.OpenLoads = () => [];
        File.AppendAllText(s.Load, "\n");
        byte[] changed = File.ReadAllBytes(s.Load);
        s.Vm.Accept(row);
        Assert.Equal(changed, File.ReadAllBytes(s.Load));
        Assert.Equal(2, s.Problems.Count);
        Assert.Empty(DbChanges.Open(s.Store).Data.Choices);
        Assert.False(s.Vm.CanUndo);
    }

    [Fact]
    public async Task Undo_of_a_use_is_refused_when_the_file_changed_since()
    {
        var s = Make();
        var row = await Checked(s);
        s.Vm.Accept(row);
        File.AppendAllText(s.Load, "\n");
        byte[] changed = File.ReadAllBytes(s.Load);
        s.Vm.Undo();
        Assert.Equal(changed, File.ReadAllBytes(s.Load));
        Assert.Single(DbChanges.Open(s.Store).Data.Choices);
        Assert.True(s.Vm.CanUndo);
    }

    [Fact]
    public async Task A_removed_entry_offers_only_keeping_the_old_data()
    {
        var s = Make(_ => null);
        var row = await Checked(s);
        Assert.False(row.CanAccept);
        Assert.Equal(Loc.T("DbChange.OnlyRemoved"), row.Note);
        Assert.Equal("—", row.Results[0].New);
        byte[] before = File.ReadAllBytes(s.Load);
        s.Vm.Accept(row);
        Assert.Equal(before, File.ReadAllBytes(s.Load));
    }

    // ── GMP's update files and the updater's copies ──────────────────────────────────────────────────────────────

    static string UpdateFile(string table, long id, int from, int to)
    {
        var set = new DeltaSet();
        var t = new TableDelta { Table = table };
        t.Upserts.Add(new Dictionary<string, object?> { ["id"] = id });
        set.Tables.Add(t);
        var manifest = new Manifest { FromVersion = from, ToVersion = to, PayloadSha256 = "", CreatedUtc = DateTimeOffset.UnixEpoch };
        string path = Path.Combine(TestHome.NewFolder("dbchange-upd"), "update.grtupd");
        File.WriteAllBytes(path, GrtUpdPackage.Write(manifest, PayloadSerializer.Serialize(set), new byte[GrtUpdPackage.SignatureBytes]));
        return path;
    }

    [Fact]
    public async Task An_update_file_lists_the_entries_it_wrote_whose_values_are_not_the_loads()
    {
        var s = Make();
        s.Vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("DbChange.NoCopies"), s.Vm.Note);
        s.Vm.CheckUpdate(UpdateFile("propellant", 1, 11, 12));
        await s.Vm.Working;
        var row = Assert.Single(s.Vm.Rows);
        Assert.True(row.CanAccept);
        Assert.Contains("12", s.Vm.ComparedText);

        s.Vm.CheckUpdate(UpdateFile("projectile", 1, 11, 12));
        await s.Vm.Working;
        Assert.Empty(s.Vm.Rows);
        Assert.Equal(Loc.T("DbChange.NoneChanged"), s.Vm.Note);

        string junk = Path.Combine(TestHome.NewFolder("dbchange-upd"), "junk.grtupd");
        File.WriteAllText(junk, "not an update");
        s.Vm.CheckUpdate(junk);
        Assert.Equal(Loc.F("DbChange.NotAnUpdate0", "junk.grtupd"), s.Vm.Note);
        Assert.Empty(s.Vm.Rows);
    }

    [Fact]
    public void The_updaters_copies_are_listed_newest_first_with_their_data_versions()
    {
        string dir = TestHome.NewFolder("dbchange-backups");
        string db = Path.Combine(dir, "grt.db");
        File.WriteAllText(db, "x");
        File.WriteAllText(db + ".bak-20261101120000000-aa11", "old");
        File.WriteAllText(db + ".bak-20261201120000000-bb22", "newer");
        new Grt.Apply.VersionState(db + ".bak-20261201120000000-bb22").Write(7);
        File.WriteAllText(Path.Combine(dir, "other.db.bak-20261201120000000-cc33"), "not ours");
        var list = Changes.Backups(db);
        Assert.Equal(2, list.Count);
        Assert.EndsWith("bb22", list[0].Path);
        Assert.Equal(7, list[0].Version);
        Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), list[0].When);
        Assert.Equal(0, list[1].Version);
        Assert.All(list, b => Assert.True(b.Backup));
        Assert.Empty(Changes.Backups(dir));
        Assert.Empty(Changes.Backups(null));
    }

    [Fact]
    public async Task A_late_check_never_lands_in_a_closed_sheet()
    {
        var s = Make();
        var gate = new TaskCompletionSource<DbCheck>();
        s.Vm.RunWork = _ => gate.Task;
        s.Vm.OpenWith(UnitSet.Metric, Changes.Picked(s.OldFolder));
        Assert.True(s.Vm.Running);
        s.Vm.Close();
        using var old = Open(s.OldFolder);
        gate.SetResult(DbChangeViewModel.Work(s.Now.Source, Changes.Picked(s.OldFolder), null, [s.Load], Settings, TestContext.Current.CancellationToken));
        await s.Vm.Working;
        Assert.False(s.Vm.Running);
        Assert.Empty(s.Vm.Rows);
    }

    // ── the shell ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_search_box_opens_the_sheet_and_Escape_closes_it()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.DbChange.RunWork = work => Task.FromResult(work());
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("DbChange.Title");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("DbChange.Title"));
        item.Run();
        Assert.True(shell.DbChange.IsOpen);
        Assert.Equal(Loc.T("DbChange.NoDatabase"), shell.DbChange.DatabaseText);
        Assert.True(shell.Escape());
        Assert.False(shell.DbChange.IsOpen);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_database_change_words_give_no_advice_in_any_language_and_say_model_estimate()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var keys = en.Keys.Where(k => (k.StartsWith("DbChange.") && k != "DbChange.CantTell") || k == "Store.Kind.db-changes").ToList();   // Store.Kind.db-changes is in another block
        Assert.True(keys.Count >= 60);
        Assert.Equal("Store.Kind.db-changes", keys[0]);
        foreach (var k in keys)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
            Assert.DoesNotContain("GRT", en[k]);
        }
        Assert.Equal("Model estimate", en["DbChange.ModelEstimate"]);
        Assert.Contains("model estimate", en["DbChange.NotAdvice"]);
        foreach (var k in new[] { "DbChange.Checked0", "DbChange.Changed0", "DbChange.Chosen0", "DbChange.Unreadable0" })
            Assert.Matches(@": \{0\}$", en[k]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            var all = t.Keys.ToList();
            int first = all.IndexOf(keys[0]);
            Assert.True(first >= 0, $"{Path.GetFileName(file)}: no {keys[0]}");
            Assert.Equal(keys, all.Skip(first).Take(keys.Count).ToList());
            foreach (var k in keys)
            {
                string v = t[k];
                Assert.False(string.IsNullOrWhiteSpace(v), $"{Path.GetFileName(file)} {k}");
                Assert.False(banned.IsMatch(v), $"{Path.GetFileName(file)} {k}");
                Assert.DoesNotContain("CUP", v);
                Assert.DoesNotContain("GRT", v);
                Assert.Equal(Regex.Matches(en[k], @"\{\d\}").Select(m => m.Value).Order(), Regex.Matches(v, @"\{\d\}").Select(m => m.Value).Order());
            }
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
