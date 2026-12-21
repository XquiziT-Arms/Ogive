using System.Text;
using System.Text.Json.Nodes;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>Ogive's own side files. One JSON file per kind with a schema, written atomically with the
/// last good copy kept as .bak, unknown fields kept, a damaged file never written over (set aside, the .bak used, and a
/// calm notice), and every change one undo step.</summary>
public sealed class Round14StoreTests
{
    static SideStore NewStore(string name = "store") => new(TestHome.NewFolder(name));

    static BrassFile Sample()
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        f.Lots.Add(new BrassLot
        {
            Id = "lot-a", Name = "Match lot", Maker = "Maker A", Cartridge = "6.5 Test", Count = 100, Bought = "2026-03-14", Notes = "line one\nline two",
            Events =
            [
                new BrassEvent { Id = "e1", Kind = BrassEvent.Fired, Date = "2026-04-01" },
                new BrassEvent { Id = "e2", Kind = BrassEvent.Trimmed, Date = "2026-04-02", LengthM = 0.0486 },
                new BrassEvent { Id = "e3", Kind = BrassEvent.Annealed, Date = "2026-04-03" },
                new BrassEvent { Id = "e4", Kind = BrassEvent.Lost, Date = "2026-04-04", Cases = 3, Note = "split necks" },
                new BrassEvent { Id = "e5", Kind = BrassEvent.Fired, Date = "2026-05-01" },
            ],
        });
        f.Lots.Add(new BrassLot { Id = "lot-b", Name = "Second", Count = 50 });
        f.Uses.Add(new BrassUse { Lot = "lot-a", Load = LoadLinks.Of("/loads/x.grtload", new LoadIdentity("6.5 Test", "B 140", "P 1", "x")) });
        return f;
    }

    [Fact]
    public void A_file_round_trips_and_writing_it_again_gives_the_same_bytes()
    {
        var store = NewStore();
        store.Write(BrassLots.Kind, Sample());
        var read = store.Read(BrassLots.Kind);
        Assert.Equal(SideProblem.None, read.Problem);
        var f = read.Data;
        Assert.Equal(BrassLots.Schema, f.Schema);
        Assert.Equal(2, f.Lots.Count);
        var a = f.Lots[0];
        Assert.Equal(("Match lot", "Maker A", "6.5 Test", 100, "2026-03-14", "line one\nline two"), (a.Name, a.Maker, a.Cartridge, a.Count, a.Bought, a.Notes));
        Assert.Equal(5, a.Events.Count);
        Assert.Equal(0.0486, a.Events[1].LengthM);
        Assert.Equal(3, a.Events[3].Cases);
        Assert.Single(f.Uses);
        Assert.Equal(new LoadIdentity("6.5 Test", "B 140", "P 1", "x").Fingerprint, f.Uses[0].Load.Fingerprint);
        byte[] first = File.ReadAllBytes(store.PathOf(BrassLots.Name));
        store.Write(BrassLots.Kind, f);
        Assert.Equal(first, File.ReadAllBytes(store.PathOf(BrassLots.Name)));
        // the file is the one named for its kind, in the data folder, with a schema
        Assert.Equal("brass-lots.json", Path.GetFileName(store.PathOf(BrassLots.Name)));
        Assert.Equal(BrassLots.Schema, (int)JsonNode.Parse(first)!["schema"]!);
    }

    [Fact]
    public void The_store_lives_in_the_data_folder_next_to_prefs()
    {
        Assert.Equal(AppPaths.DataFolder, new SideStore().Folder);
        Assert.Equal(Path.GetDirectoryName(Prefs.DefaultFile), new SideStore().Folder);
    }

    [Fact]
    public void Counts_firings_and_cases_left_from_the_log()
    {
        var a = Sample().Lots[0];
        Assert.Equal(2, BrassLots.Firings(a));
        Assert.Equal(1, BrassLots.Trims(a));
        Assert.Equal(1, BrassLots.Anneals(a));
        Assert.Equal(3, BrassLots.CasesLost(a));
        Assert.Equal(97, BrassLots.CasesLeft(a));
        a.Events.Add(new BrassEvent { Kind = BrassEvent.Lost, Cases = 500 });
        Assert.Equal(0, BrassLots.CasesLeft(a));
        // newest first
        Assert.Equal(["e5", "e4", "e3", "e2", "e1"], BrassLots.Log(Sample().Lots[0]).Select(e => e.Id));
    }

    [Fact]
    public void Unknown_fields_at_every_level_are_kept_on_save()
    {
        var store = NewStore();
        store.Write(BrassLots.Kind, Sample());
        string file = store.PathOf(BrassLots.Name);
        var root = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        root["fromLater"] = new JsonObject { ["x"] = new JsonArray(1, "a") };
        root["lots"]![0]!["colour"] = "green";
        root["lots"]![0]!["events"]![0]!["temperatureC"] = 21.5;
        root["uses"]![0]!["why"] = "match";
        root["uses"]![0]!["load"]!["volume"] = "D:";
        File.WriteAllText(file, root.ToJsonString());

        var book = BrassLots.Open(store);
        Assert.Equal(SideProblem.None, book.Problem);
        Assert.True(book.Change(f => f.Lots[0].Name = "Renamed"));
        Assert.True(book.Change(f => BrassLots.Relink(f, f.Uses[0].Load.Path, "/loads/moved/x.grtload", new LoadIdentity("6.5 Test", "B 140", "P 1", "x"))));

        var back = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("Renamed", (string)back["lots"]![0]!["name"]!);
        Assert.Equal(1, (int)back["fromLater"]!["x"]![0]!);
        Assert.Equal("green", (string)back["lots"]![0]!["colour"]!);
        Assert.Equal(21.5, (double)back["lots"]![0]!["events"]![0]!["temperatureC"]!);
        Assert.Equal("match", (string)back["uses"]![0]!["why"]!);
        Assert.Equal("D:", (string)back["uses"]![0]!["load"]!["volume"]!);
        Assert.EndsWith("x.grtload", (string)back["uses"]![0]!["load"]!["path"]!);
    }

    [Fact]
    public void A_file_from_a_newer_Ogive_keeps_its_schema()
    {
        var store = NewStore();
        File.WriteAllText(store.PathOf(BrassLots.Name), "{\"schema\":7,\"lots\":[{\"id\":\"a\",\"name\":\"N\"}],\"newThing\":true}");
        var book = BrassLots.Open(store);
        Assert.Equal(SideProblem.None, book.Problem);
        book.Change(f => f.Lots[0].Count = 5);
        var back = JsonNode.Parse(File.ReadAllText(store.PathOf(BrassLots.Name)))!;
        Assert.Equal(7, (int)back["schema"]!);
        Assert.True((bool)back["newThing"]!);
    }

    [Fact]
    public void Each_write_keeps_the_copy_before_it_as_bak()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "one", Name = "First" }));
        Assert.False(File.Exists(SideStore.BakOf(file)));   // nothing was there before
        byte[] was = File.ReadAllBytes(file);
        book.Change(f => f.Lots[0].Name = "Second");
        Assert.Equal(was, File.ReadAllBytes(SideStore.BakOf(file)));
    }

    [Fact]
    public void A_damaged_file_is_set_aside_the_bak_is_used_and_Ogive_says_so()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "one", Name = "First" }));
        book.Change(f => f.Lots[0].Name = "Second");   // the .bak now holds "First"
        byte[] damaged = Encoding.UTF8.GetBytes("{\"schema\":1,\"lots\":[{\"id\":\"one\",\"na");
        File.WriteAllBytes(file, damaged);

        var again = BrassLots.Open(store);
        Assert.Equal(SideProblem.FromBak, again.Problem);
        Assert.Equal("First", again.Data.Lots.Single().Name);
        Assert.False(again.ReadOnly);
        // the damaged file is kept beside it, byte for byte, and named in the notice
        Assert.True(File.Exists(again.DamagedCopy));
        Assert.Equal(Path.GetDirectoryName(file), Path.GetDirectoryName(again.DamagedCopy));
        Assert.StartsWith("brass-lots.json.damaged-", Path.GetFileName(again.DamagedCopy));
        Assert.Equal(damaged, File.ReadAllBytes(again.DamagedCopy));
        Assert.NotNull(again.Notice);
        Assert.Contains(Path.GetFileName(again.DamagedCopy), again.Notice);
        // the main file is good again
        Assert.Equal(SideProblem.None, store.Read(BrassLots.Kind).Problem);
    }

    [Fact]
    public void A_damaged_file_with_no_bak_keeps_the_lots_that_read()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        File.WriteAllText(file, "{\"schema\":1,\"lots\":[{\"id\":\"a\",\"name\":\"Good\",\"count\":5,\"events\":[{\"kind\":\"fired\",\"date\":\"2026-01-01\"},{\"kind\":3}]},{\"id\":\"b\",\"count\":\"many\",\"name\":\"Half\"},7],\"uses\":[{\"lot\":\"a\",\"load\":{\"path\":\"/x.grtload\"}},{\"lot\":5}]}");
        var book = BrassLots.Open(store);
        Assert.Equal(SideProblem.Salvaged, book.Problem);
        Assert.Equal(["Good", "Half"], book.Data.Lots.Select(l => l.Name));
        Assert.Equal(5, book.Data.Lots[0].Count);
        Assert.Single(book.Data.Lots[0].Events);
        Assert.Single(book.Data.Uses);
        Assert.True(File.Exists(book.DamagedCopy));
        Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice);
    }

    [Fact]
    public void A_damaged_file_and_a_damaged_bak_start_empty_and_both_are_kept()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        File.WriteAllText(file, "not json");
        File.WriteAllText(SideStore.BakOf(file), "{also not");
        var book = BrassLots.Open(store);
        Assert.Equal(SideProblem.Empty, book.Problem);
        Assert.Empty(book.Data.Lots);
        var kept = Directory.GetFiles(store.Folder, "*.damaged-*").Select(Path.GetFileName).ToList();
        Assert.Equal(2, kept.Count);
        Assert.Contains(kept, k => k!.StartsWith("brass-lots.json.bak.damaged-"));
        Assert.Contains(kept, k => k!.StartsWith("brass-lots.json.damaged-"));
        // writing now makes a fresh good file and never touches the kept ones
        Assert.True(book.Change(f => f.Lots.Add(new BrassLot { Name = "New" })));
        Assert.Equal(SideProblem.None, store.Read(BrassLots.Kind).Problem);
        Assert.Equal(2, Directory.GetFiles(store.Folder, "*.damaged-*").Length);
    }

    [Fact]
    public void A_file_damaged_while_Ogive_runs_is_set_aside_before_the_next_write()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A" }));
        File.WriteAllText(file, "{\"broken\":");
        Assert.True(book.Change(f => f.Lots[0].Name = "B"));
        Assert.Equal("{\"broken\":", File.ReadAllText(book.DamagedCopy));
        Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice);
        Assert.Equal("B", store.Read(BrassLots.Kind).Data.Lots[0].Name);
    }

    [Fact]
    public void Setting_aside_twice_in_one_second_never_overwrites_the_first_damaged_copy()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        File.WriteAllText(file, "first damage");
        var one = BrassLots.Open(store);
        File.WriteAllText(file, "second damage");
        var two = BrassLots.Open(store);
        Assert.NotEqual(one.DamagedCopy, two.DamagedCopy);
        Assert.Equal("first damage", File.ReadAllText(one.DamagedCopy));
        Assert.Equal("second damage", File.ReadAllText(two.DamagedCopy));
    }

    [Fact]
    public void A_crash_in_the_middle_of_a_write_leaves_the_old_file_and_its_bak_whole()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "Before" }));
        book.Change(f => f.Lots[0].Count = 10);
        byte[] main = File.ReadAllBytes(file);
        // the write dies halfway through the body
        store.BodyWriter = (s, body) => { s.Write(body, 0, body.Length / 2); throw new IOException("power cut"); };
        Assert.False(book.Change(f => f.Lots[0].Name = "After", out var problem));
        Assert.IsType<IOException>(problem);
        Assert.Equal(main, File.ReadAllBytes(file));
        Assert.Equal(main, File.ReadAllBytes(SideStore.BakOf(file)));   // the .bak is the copy before, whole
        Assert.Empty(Directory.GetFiles(store.Folder, "*.tmp"));        // no half-written temp left behind
        // nothing changed in memory and no undo step was made
        Assert.Equal("Before", book.Data.Lots[0].Name);
        Assert.Equal(SideProblem.None, store.Read(BrassLots.Kind).Problem);
        store.BodyWriter = null;
        Assert.True(book.Undo());
        Assert.Equal(0, book.Data.Lots[0].Count);
    }

    [Fact]
    public void A_deleted_file_comes_back_from_the_bak_with_a_notice()
    {
        // A write never removes the main file (AtomicFile renames over it), so a missing main file with a
        // good .bak was deleted by someone; it is put back, and said, never silently
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A" }));
        book.Change(f => f.Lots[0].Name = "B");
        File.Delete(file);   // only the .bak is left
        var read = store.Read(BrassLots.Kind);
        Assert.Equal(SideProblem.Restored, read.Problem);
        Assert.False(read.ReadOnly);
        Assert.Equal("A", read.Data.Lots[0].Name);
        Assert.True(File.Exists(file));
        Assert.Empty(Directory.GetFiles(store.Folder, "*.damaged-*"));
        // the sheet's book says it once, naming the copy it came from
        File.Delete(file);
        var again = BrassLots.Open(store);
        Assert.Equal(SideProblem.Restored, again.Problem);
        Assert.Equal(Loc.F("Store.RestoredFromBak", Loc.T("Store.Kind." + BrassLots.Name), "brass-lots.json.bak"), again.Notice);
        Assert.True(again.Change(f => f.Lots[0].Name = "C"));   // and it is written as usual
        Assert.Equal(SideProblem.None, store.Read(BrassLots.Kind).Problem);
        // with no .bak either, a missing file is simply a first run: empty and nothing said
        var fresh = NewStore("store-fresh");
        var first = BrassLots.Open(fresh);
        Assert.Equal(SideProblem.None, first.Problem);
        Assert.Null(first.Notice);
    }

    [Fact]
    public void A_file_that_is_json_but_does_not_read_is_set_aside_at_the_next_write_and_the_good_bak_kept()
    {
        // The write checks the old file as a read does, so a wrong-typed field is damage, not a good copy
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A", Count = 5 }));
        book.Change(f => f.Lots[0].Name = "B");
        byte[] goodBak = File.ReadAllBytes(SideStore.BakOf(file));
        string damaged = "{\"schema\":1,\"lots\":[{\"id\":\"a\",\"name\":\"B\",\"count\":\"x\"}]}";
        File.WriteAllText(file, damaged);
        Assert.True(book.Change(f => f.Lots[0].Name = "C"));
        Assert.Equal(goodBak, File.ReadAllBytes(SideStore.BakOf(file)));   // the last good copy is not written over
        Assert.True(File.Exists(book.DamagedCopy));
        Assert.StartsWith("brass-lots.json.damaged-", Path.GetFileName(book.DamagedCopy));
        Assert.Equal(damaged, File.ReadAllText(book.DamagedCopy));
        Assert.Equal(Loc.F("Store.DamagedReplaced", Loc.T("Store.Kind." + BrassLots.Name), Path.GetFileName(book.DamagedCopy)), book.Notice);
        Assert.Equal("C", store.Read(BrassLots.Kind).Data.Lots[0].Name);
        // a file grown past the limit is set aside at a write too (as at a read), not a write that fails; as too big, not damaged
        File.WriteAllBytes(file, new byte[SideStore.MaxBytes + 1]);
        Assert.True(book.Change(f => f.Lots[0].Name = "D"));
        Assert.Single(Directory.GetFiles(store.Folder, "brass-lots.json.damaged-*"));
        string big = Assert.Single(Directory.GetFiles(store.Folder, "brass-lots.json.too-big-*"));
        Assert.Equal(Loc.F("Store.TooBigReplaced", Loc.T("Store.Kind." + BrassLots.Name), Path.GetFileName(big), Format.Number(SideStore.MaxBytes >> 20, 0)), book.Notice);
        Assert.Equal("D", store.Read(BrassLots.Kind).Data.Lots[0].Name);
    }

    [Fact]
    public void A_stray_temp_file_from_a_crash_is_ignored()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        store.Write(BrassLots.Kind, Sample());
        File.WriteAllText(Path.Combine(store.Folder, ".brass-lots.json." + Guid.NewGuid().ToString("N") + ".tmp"), "{\"half");
        var read = store.Read(BrassLots.Kind);
        Assert.Equal(SideProblem.None, read.Problem);
        Assert.Equal(2, read.Data.Lots.Count);
    }

    [Fact]
    public void A_file_another_program_holds_is_shown_read_only_and_never_written()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows locks a file against reading");
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        store.Write(BrassLots.Kind, Sample());
        byte[] was = File.ReadAllBytes(file);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var book = BrassLots.Open(store);
            Assert.True(book.ReadOnly);
            Assert.NotNull(book.Notice);
            Assert.False(book.Change(f => f.Lots.Clear()));
        }
        Assert.Equal(was, File.ReadAllBytes(file));
        Assert.Empty(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    [Fact]
    public void A_file_over_the_limit_is_set_aside_without_being_read_whole()
    {
        var store = NewStore();
        string file = store.PathOf(BrassLots.Name);
        using (var s = File.Create(file)) s.SetLength(SideStore.MaxBytes + 1);
        var book = BrassLots.Open(store);
        Assert.Equal(SideProblem.Empty, book.Problem);
        Assert.Equal(SideStore.MaxBytes + 1, new FileInfo(book.DamagedCopy).Length);
        // It says too big, not damaged
        Assert.Contains(".too-big-", Path.GetFileName(book.DamagedCopy), StringComparison.Ordinal);
        Assert.Equal(Loc.F("Store.TooBigEmpty", Loc.T("Store.Kind." + BrassLots.Name), Path.GetFileName(book.DamagedCopy), Format.Number(SideStore.MaxBytes >> 20, 0)), book.Notice);
    }

    // ── undo ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_change_is_one_undo_step_and_undo_writes_the_file()
    {
        var store = NewStore();
        var book = BrassLots.Open(store);
        Assert.False(book.CanUndo);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A" }));
        book.Change(f => f.Lots[0].Count = 20);
        book.Change(f => f.Lots[0].Events.Add(new BrassEvent { Kind = BrassEvent.Fired, Date = "2026-01-01" }));
        Assert.True(book.CanUndo);
        Assert.True(book.Undo());
        Assert.Empty(store.Read(BrassLots.Kind).Data.Lots[0].Events);
        Assert.True(book.Undo());
        Assert.Equal(0, store.Read(BrassLots.Kind).Data.Lots[0].Count);
        Assert.True(book.Redo());
        Assert.Equal(20, store.Read(BrassLots.Kind).Data.Lots[0].Count);
        Assert.True(book.CanRedo);
        // a new change drops the redo
        book.Change(f => f.Lots[0].Name = "Z");
        Assert.False(book.CanRedo);
        Assert.True(book.Undo()); Assert.True(book.Undo()); Assert.True(book.Undo());
        Assert.Empty(book.Data.Lots);
        Assert.False(book.Undo());
    }

    [Fact]
    public void A_change_that_changes_nothing_is_no_step()
    {
        var book = BrassLots.Open(NewStore());
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A" }));
        book.Change(f => f.Lots[0].Name = "A");
        book.Undo();
        Assert.Empty(book.Data.Lots);
    }

    [Fact]
    public void The_undo_list_is_held_to_its_length()
    {
        var book = BrassLots.Open(NewStore());
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a" }));
        for (int i = 1; i <= SideBook<BrassFile>.MaxSteps + 20; i++) { int n = i; book.Change(f => f.Lots[0].Count = n); }
        int steps = 0;
        while (book.Undo()) steps++;
        Assert.Equal(SideBook<BrassFile>.MaxSteps, steps);
    }

    [Fact]
    public void An_undo_that_cannot_be_written_changes_nothing()
    {
        var store = NewStore();
        var book = BrassLots.Open(store);
        book.Change(f => f.Lots.Add(new BrassLot { Id = "a", Name = "A" }));
        store.BodyWriter = (_, _) => throw new IOException("disk full");
        Assert.False(book.Undo(out var problem));
        Assert.NotNull(problem);
        Assert.Single(book.Data.Lots);
        Assert.True(book.CanUndo);
        store.BodyWriter = null;
        Assert.True(book.Undo());
        Assert.Empty(book.Data.Lots);
    }

    [Fact]
    public void Tidy_holds_bad_values_in_range()
    {
        var store = NewStore();
        File.WriteAllText(store.PathOf(BrassLots.Name),
            "{\"schema\":1,\"lots\":[{\"id\":\"a\",\"count\":-4,\"name\":null,\"events\":[{\"kind\":\"trimmed\",\"lengthM\":-1},{\"kind\":\"lost\",\"cases\":-2},null]},{\"id\":\"a\",\"count\":2000000000}],"
            + "\"uses\":[{\"lot\":\"gone\",\"load\":{\"path\":\"/x.grtload\"}},{\"lot\":\"a\",\"load\":{\"path\":\"\"}},{\"lot\":\"a\",\"load\":{\"path\":\"/y.grtload\"}},{\"lot\":\"a\",\"load\":{\"path\":\"/y.grtload\"}}]}");
        var f = store.Read(BrassLots.Kind).Data;
        Assert.Equal(0, f.Lots[0].Count);
        Assert.Equal("", f.Lots[0].Name);
        Assert.Null(f.Lots[0].Events[0].LengthM);
        Assert.Equal(0, f.Lots[0].Events[1].Cases);
        Assert.Equal(2, f.Lots[0].Events.Count);
        Assert.NotEqual(f.Lots[0].Id, f.Lots[1].Id);
        Assert.Equal(BrassLots.MaxCount, f.Lots[1].Count);
        Assert.Single(f.Uses);
    }

    // ── one lot as a file ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_lot_exports_alone_in_the_same_shape_and_imports_as_a_new_lot()
    {
        var f = Sample();
        string path = Path.Combine(TestHome.NewFolder("export"), "Match lot" + BrassLots.Extension);
        SideStore.WriteOne(BrassLots.Kind, BrassLots.Export(f, "lot-a"), path);
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(BrassLots.Schema, (int)node["schema"]!);
        Assert.Single(node["lots"]!.AsArray());
        Assert.Empty(node["uses"]!.AsArray());   // a load's path means nothing on another computer
        // the export is a brass-lots file: the store reads it as one
        var asStore = new SideStore(TestHome.NewFolder("as-store"));
        File.Copy(path, asStore.PathOf(BrassLots.Name));
        Assert.Equal(SideProblem.None, asStore.Read(BrassLots.Kind).Problem);

        var lot = BrassLots.ImportOne(path)!;
        Assert.NotEqual("lot-a", lot.Id);
        Assert.Equal("Match lot", lot.Name);
        Assert.Equal(5, lot.Events.Count);
        Assert.NotEqual(BrassLots.ImportOne(path)!.Id, lot.Id);
        // the lot in memory was not changed by the export
        Assert.Single(f.Uses);
        Assert.Equal(2, f.Lots.Count);
    }

    [Fact]
    public void Import_refuses_a_file_that_is_not_one_lot()
    {
        string dir = TestHome.NewFolder("import-bad");
        string two = Path.Combine(dir, "two.ogivebrass");
        SideStore.WriteOne(BrassLots.Kind, Sample(), two);
        Assert.Null(BrassLots.ImportOne(two));
        string bad = Path.Combine(dir, "bad.ogivebrass");
        File.WriteAllText(bad, "{\"lots\":[{\"id\":");
        Assert.Null(BrassLots.ImportOne(bad));
        Assert.Null(BrassLots.ImportOne(Path.Combine(dir, "missing.ogivebrass")));
        Assert.Equal(["bad.ogivebrass", "two.ogivebrass"], Directory.GetFiles(dir).Select(Path.GetFileName).Order());   // nothing renamed
    }
}
