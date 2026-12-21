using System.Text;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Bnp1List;
using Ogive.Features.BurnRate;

namespace Ogive.Tests;

/// <summary>What the review found in the Kolbe list, the burn rate sheet and the two ways in from GMP's files.
/// (The calibration sheet's are in <see cref="CalibUndoTests"/>, its Enter key in the UI tests.)</summary>
public sealed class Review135FixTests
{
    // neither has a Kolbe default
    static readonly PowderName Plain = new("Nobody", "Ogive powder X"), Other = new("Nobody", "Ogive powder Y");
    const string CopyName = "bnp1-powders User lines.json";

    static Bnp1PowderStore NewStore()
    {
        var path = Path.Combine(TestHome.NewFolder("review135-store"), "bnp1-powders.json");
        var store = Bnp1PowderStore.Load(path);
        store.BaseTable = Bnp1BaseTable.Load(Path.Combine(Path.GetDirectoryName(path)!, Bnp1BaseTable.FileName));
        return store;
    }

    static Bnp1Entry Line(string name, double ba, int day = 1) =>
        new(Bnp1Base.Single, ba, "user", null, new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc)) { Name = name };

    static LoadSession Load(string? powder = null)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        if (powder is not null) doc.Set("propellant", "pname", powder);
        return new LoadSession(doc, live: false);
    }

    static PowderName Key(LoadSession s) => PowderModel.From(s.Doc.Snapshot()).Key;

    static Bnp1ListViewModel Sheet(LoadSession s, Bnp1PowderStore store)
    {
        var powders = new[] { Key(s), Plain, Other }.Select(p => (p, 3600.0)).ToList();
        var source = new Bnp1ListSource(powders, [], new Dictionary<string, DbItem>());
        var vm = new Bnp1ListViewModel { Post = a => a(), Store = store, Source = () => source };
        vm.Reread = _ => Bnp1Powders.Rows(source, store, null);
        vm.Open(s, Bnp1Powders.Rows(source, store, null));
        return vm;
    }

    // ── N1: the list stays on the powder ──────────────────────────────────────────────────────────

    [Fact]
    public void The_first_Ba_typed_for_a_powder_leaves_its_new_line_selected()
    {
        using var s = Load();
        var store = NewStore();
        var vm = Sheet(s, store);
        vm.Selected = vm.Rows.ToList().FindIndex(r => r.Powder.Row.Powder == Plain);
        var row = vm.Rows[vm.Selected];
        Assert.False(row.IsOwn);
        vm.Commit(row, "0.45");
        Assert.Null(vm.Error);
        var line = Assert.Single(store.Lines(Plain));
        Assert.True(vm.Selected >= 0);
        Assert.Equal(line.Id, vm.Rows[vm.Selected].Powder.Row.Own?.Id);
    }

    [Fact]
    public async Task Deleting_the_selected_line_leaves_the_same_powder_selected()
    {
        using var s = Load();
        var store = NewStore();
        store.SetLine(Plain, Line("A", 0.45));
        store.SetLine(Other, Line("B", 0.5));
        var vm = Sheet(s, store);
        vm.Ask = (_, _, _, _) => Task.FromResult(true);
        vm.Selected = vm.Rows.ToList().FindIndex(r => r.IsOwn && r.Powder.Row.Powder == Plain);
        Assert.True(vm.Selected >= 0);
        await vm.DeleteLines();
        Assert.Empty(store.Lines(Plain));
        Assert.Single(store.Lines(Other));
        Assert.True(vm.Selected >= 0);
        Assert.Equal(Plain, vm.Rows[vm.Selected].Powder.Row.Powder);
    }

    // ── The note of a User line ──────────────────────────────────────────────────────

    [Fact]
    public void A_User_lines_note_is_typed_kept_and_emptied_back_to_the_powders()
    {
        using var s = Load();
        var store = NewStore();
        var line = store.SetLine(Plain, Line("A", 0.45));
        store.SetLine(Plain, Line("B", 0.46));
        var vm = Sheet(s, store);
        Ogive.Features.Bnp1List.Bnp1ListRow Row() => vm.Rows.Single(r => r.Powder.Row.Own?.Id == line.Id);
        Bnp1Entry Saved() => store.Lines(Plain).Single(l => l.Id == line.Id);
        string powders = Row().NoteText;

        Assert.True(Row().CanEditNote);
        Row().NoteText = "  lot 7, dry ";
        Assert.Null(vm.Error);
        Assert.Equal("lot 7, dry", Saved().Note);
        Assert.Equal("lot 7, dry", Row().NoteText);
        Assert.Equal((line.Ba, line.Date, line.Source, line.Name), (Saved().Ba, Saved().Date, Saved().Source, Saved().Name));
        Assert.Null(store.Lines(Plain).Single(l => l.Name == "B").Note);

        // a new Ba, base or name leaves it
        vm.Commit(Row(), "0.5");
        Row().LineText = "A2";
        vm.CommitBase(Row(), Bnp1Base.Double);
        Assert.Equal(("lot 7, dry", "A2", Bnp1Base.Double), (Saved().Note, Saved().Name, Saved().Base));

        Row().NoteText = " ";
        Assert.Null(Saved().Note);
        Assert.Equal(powders, Row().NoteText);

        // emptied while it shows the powder's note: nothing to save
        var was = Saved();
        vm.CommitNote(Row(), "");
        Assert.Equal(was, Saved());
    }

    [Fact]
    public void Only_a_User_line_has_a_note_of_its_own()
    {
        using var s = Load();
        var store = NewStore();
        var vm = Sheet(s, store);
        var row = vm.Rows.Single(r => r.Powder.Row.Powder == Plain);
        string shown = row.NoteText;
        Assert.False(row.CanEditNote);
        Assert.True(row.ShowNoteText);
        row.NoteText = "mine";
        Assert.Equal(shown, vm.Rows.Single(r => r.Powder.Row.Powder == Plain).NoteText);
        Assert.Empty(store.Lines(Plain));
    }

    [Fact]
    public void A_copied_line_and_a_calibrated_one_keep_the_note()
    {
        var store = NewStore();
        var line = store.SetLine(Plain, Line("A", 0.45) with { Note = "lot 7" });
        var row = Bnp1Powders.Rows(new Bnp1ListSource([(Plain, 3600.0)], [], new Dictionary<string, DbItem>()), store, null)
            .Single(r => r.Row.Own?.Id == line.Id).Row;
        Assert.Null(Bnp1Powders.AddLine(store, row, line, "Copy", Bnp1Powders.Show(line.Ba), out var copy));
        Assert.Equal("lot 7", copy!.Note);
        Assert.Null(Bnp1Powders.AddLine(store, row, line, "Typed", "0.6", out var typed));
        Assert.Null(typed!.Note);

        var fit = new Bnp1Entry(Bnp1Base.Single, 0.62, "fitted", "a.grtload", new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("lot 7", Calibration.Bnp1Save(store, Plain, fit, line, "A", "A", out _).Note);
        Assert.Null(Calibration.Bnp1Save(store, Plain, fit, line, "A", "Another", out _).Note);
    }

    // ── N4: as many decimals as GMP shows ─────────────────────────────────────────────────────────

    [Fact]
    public void A_book_Ba_shows_five_decimals() => Assert.Equal("0.12346", BurnRate.Show(Bnp1Book.FromBookBa(0.123456789)));

    // ── N10: going back says when a User line takes over ──────────────────────────────────────────

    [Fact]
    public void Going_back_on_a_powder_without_a_default_names_the_line_the_load_now_runs_on()
    {
        using var s = Load("Ogive powder X");
        var store = NewStore();
        store.SetLine(Key(s), Line("Winter lot", 0.45));
        Assert.Null(store.Default(Key(s)));
        Bnp1LoadBa.Set(s.Doc, Line("Typed", 0.5, 2));
        var said = new List<string>();
        var vm = new BurnRateViewModel { Changed = said.Add };
        vm.Open(s, store);
        Assert.True(vm.CanForget);
        vm.ForgetCommand.Execute(null);
        Assert.False(BurnRate.Read(store, s.Doc).Own);
        Assert.Equal(Loc.T("BurnRate.YourBurnRateForThis") + " " + Loc.F("BurnRate.NowUsesLine", "Winter lot"), Assert.Single(said));
    }

    // ── N3: GMP's copy of the User lines goes along ───────────────────────────────────────────────

    /// <summary>A user data folder whose powder file an older GMP saved last (one entry per powder), with the copy that
    /// still holds every line.</summary>
    static string OldGmpData(string name)
    {
        string data = TestHome.NewFolder(name);
        string file = Path.Combine(data, "bnp1-powders.json");
        var store = Bnp1PowderStore.Load(file);
        store.SetLine(Plain, Line("A", 0.45));
        store.SetLine(Plain, Line("B", 0.5, 2));
        Assert.True(File.Exists(Path.Combine(data, CopyName)));
        var now = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        var old = new System.Text.Json.Nodes.JsonObject { ["Version"] = 1, ["Powders"] = now["Powders"]!.DeepClone() };
        File.WriteAllText(file, old.ToJsonString());
        Assert.Equal(2, Bnp1PowderStore.ReadLines(file).Count);
        return data;
    }

    [Fact]
    public void Move_in_brings_every_line_when_an_older_GMP_saved_the_file_last()
    {
        string gmp = TestHome.NewFolder("review135-gmp"), data = Path.Combine(gmp, UserDb.PortableFolderName);
        Directory.Move(OldGmpData("review135-old"), data);
        Directory.CreateDirectory(Path.Combine(gmp, "Loads"));
        var s = MoveIn.Scan(new MoveInPlace(gmp, MoveInKind.PortableGmp), TestHome.NewFolder("review135-scratch"), TestContext.Current.CancellationToken);
        Assert.NotNull(s);
        Assert.Equal(2, s.Powders);
        string root = Path.Combine(TestHome.NewFolder("review135-target"), "Moved in");
        var r = MoveIn.Copy(s, new MoveInChoice(), root, TestHome.NewFolder("review135-loads"));
        Assert.Equal(2, r.Powders);
        Assert.Equal(["A", "B"], Bnp1PowderStore.ReadLines(Path.Combine(r.UserFolder!, "bnp1-powders.json")).Select(x => x.Line.Name).Order());
    }

    static OpenDataPlaces Places(string name, string db)
    {
        var store = new SideStore(TestHome.NewFolder(name));
        return new(store, Path.Combine(store.Folder, "prefs.json"), TestHome.NewFolder(name + "-loads"), db);
    }

    [Fact]
    public void Open_data_takes_the_copy_along_but_never_puts_it_beside_another_powder_file()
    {
        string data = OldGmpData("review135-open");
        var made = OpenData.Export(Places("review135-from", data), TestHome.NewFolder("review135-out"), new DateTime(2026, 12, 12), "test");
        var c = OpenData.Check(made.Folder, out var problem);
        Assert.True(c != null, problem);
        Assert.Equal(1, c.UserDatabase);   // the copy belongs to the powder file: not counted on its own

        string empty = TestHome.NewFolder("review135-empty");
        Assert.Equal(1, OpenData.Import(Places("review135-to", empty), c, new DateTime(2026, 12, 12)).UserDbAdded);
        Assert.Equal(2, Bnp1PowderStore.ReadLines(Path.Combine(empty, "bnp1-powders.json")).Count);

        string mine = TestHome.NewFolder("review135-mine"), file = Path.Combine(mine, "bnp1-powders.json");
        File.WriteAllText(file, "{\"Version\":1,\"Powders\":{}}", new UTF8Encoding(false));
        var r = OpenData.Import(Places("review135-to2", mine), c, new DateTime(2026, 12, 12));
        Assert.Equal((0, 1), (r.UserDbAdded, r.UserDbKept));
        Assert.False(File.Exists(Path.Combine(mine, CopyName)));
        Assert.Empty(Bnp1PowderStore.ReadLines(file));
    }
}
