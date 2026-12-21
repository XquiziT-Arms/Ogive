using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The fixes for: each test failed before its fix.</summary>
[Collection("Language")]   // one test writes in German: it must not run beside the others
public sealed class Review080Tests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    // ── I2: a range with no steps clears the grid; a grid from before an input change is never applied ──────────

    static LadderGridViewModel Grid(LoadSession s)
    {
        var grid = new LadderGridViewModel { Post = _ => { } };
        grid.Attach(s, UnitSet.Metric);
        grid.RefreshNow();
        Assert.True(grid.HasCells);
        grid.Select(0);
        return grid;
    }

    [Fact]
    public void A_charge_range_with_no_steps_clears_the_grid_and_its_cells_cannot_be_applied()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Grid(s);
        var step = grid.Picked();
        Assert.NotNull(step);
        Assert.True(grid.AcrossTo.Commit(grid.AcrossFrom.Text));     // From = To
        Assert.Null(grid.Grid);
        Assert.False(grid.HasCells);
        Assert.Same(Ogive.Controls.HeatGridModel.Empty, grid.Chart);
        Assert.Null(grid.Picked());
        Assert.NotEqual("", grid.CountText);                          // says why there is nothing
        double charge = s.GetBase(Fields.Charge);
        Assert.False(grid.Apply(step!, overLimitConfirmed: true));
        Assert.Equal(charge, s.GetBase(Fields.Charge));
    }

    [Fact]
    public void A_down_range_with_no_steps_clears_the_grid()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Grid(s);
        Assert.True(grid.DownFrom.Commit(grid.DownTo.Text));
        Assert.True(grid.DownTo.Commit("0"));
        Assert.Null(grid.Grid);
        Assert.False(grid.HasCells);
    }

    [Fact]
    public void A_grid_from_before_an_input_change_is_never_applied()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Grid(s);
        var step = grid.Picked()!;
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 1.01);   // the powder, the model or the charge changes
        Assert.Null(grid.Picked());
        double charge = s.GetBase(Fields.Charge);
        Assert.False(grid.Apply(step, overLimitConfirmed: true));
        Assert.Equal(charge, s.GetBase(Fields.Charge));
        grid.RefreshNow();                                            // the grid ran again: its cells apply
        grid.Select(0);
        Assert.True(grid.Apply(grid.Picked()!, overLimitConfirmed: true));
    }

    [Fact]
    public void A_grid_from_before_a_model_change_is_never_applied()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = Grid(s);
        var step = grid.Picked()!;
        s.Settings = s.Settings with { HalfNodes = !s.Settings.HalfNodes };
        Assert.Null(grid.Picked());
        Assert.False(grid.Apply(step, overLimitConfirmed: true));
    }

    [Fact]
    public void The_over_limit_check_on_apply_reads_the_cells_own_pressure()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = _ => { } };
        grid.Attach(s, UnitSet.Metric);
        // a range well past the load's charge, so the top cells are over the limit
        double c = Format.ChargeUnit(UnitSet.Metric).FromBase(s.GetBase(Fields.Charge));
        Assert.True(grid.AcrossTo.Commit((c * 1.4).ToString(Loc.Culture)));
        grid.RefreshNow();
        var g = grid.Grid!;
        int index = Enumerable.Range(0, g.Across.Count * g.Downs.Count)
            .Last(i => g.Cell(i / g.Across.Count, i % g.Across.Count) is { Valid: true } p && p.Sim.Level == PressureLevel.Over);
        grid.Select(index);
        var step = grid.Picked()!;
        Assert.True(step.OverLimit);
        double charge = s.GetBase(Fields.Charge);
        // a step that claims to be under the limit is still asked about: the cell says it is over
        Assert.False(grid.Apply(step with { OverLimit = false }));
        Assert.Equal(charge, s.GetBase(Fields.Charge));
        Assert.Contains(Format.OfLimit(g.Cell(step.Row, step.Column)!.Sim.PressureRatio), grid.OverLimitQuestion(step).Text);
    }

    [Fact]
    public void A_one_input_range_with_no_steps_clears_the_ladder()
    {
        using var s = LoadSession.Open(Load(0));
        var ladder = new LadderViewModel { Post = _ => { } };
        ladder.Attach(s, UnitSet.Metric);
        ladder.RefreshNow();
        Assert.NotNull(ladder.Sweep);
        ladder.Select(0);
        var step = ladder.Picked()!;
        Assert.True(ladder.To.Commit(ladder.From.Text));
        Assert.Null(ladder.Sweep);
        Assert.Null(ladder.Picked());
        Assert.False(ladder.Apply(step, overLimitConfirmed: true));
    }

    [Fact]
    public void A_one_input_ladder_from_before_an_input_change_is_never_applied()
    {
        using var s = LoadSession.Open(Load(0));
        var ladder = new LadderViewModel { Post = _ => { } };
        ladder.Attach(s, UnitSet.Metric);
        ladder.RefreshNow();
        ladder.Select(0);
        var step = ladder.Picked()!;
        s.SetBase(Fields.SeatingDepth, s.GetBase(Fields.SeatingDepth) * 1.02);
        Assert.Null(ladder.Picked());
        double charge = s.GetBase(Fields.Charge);
        Assert.False(ladder.Apply(step, overLimitConfirmed: true));
        Assert.Equal(charge, s.GetBase(Fields.Charge));
    }

    // ── I5: the pages are disabled while a sheet holds the load ─────────────────────────────────────────────────

    [Fact]
    public void Opening_and_closing_a_sheet_that_holds_the_load_tells_the_window()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var heard = new List<string?>();
        shell.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        var fields = shell.Canvas.Groups.SelectMany(g => g.Fields).Concat(shell.Canvas.MoreGroups.SelectMany(g => g.Fields)).ToList();
        fields.Single(f => f.Def == Fields.TailType).OpenAssistCommand.Execute(null);
        Assert.True(shell.SheetHoldsLoad);
        Assert.Contains(nameof(shell.SheetHoldsLoad), heard);
        heard.Clear();
        shell.AssistTail.Close();
        Assert.False(shell.SheetHoldsLoad);
        Assert.Contains(nameof(shell.SheetHoldsLoad), heard);
    }

    [Fact]
    public void The_pages_are_disabled_while_a_sheet_holds_the_load()
    {
        string axaml = File.ReadAllText(Path.Combine(Root(), "src", "Ogive", "Features", "Shell", "MainWindow.axaml"));
        var pages = System.Text.RegularExpressions.Regex.Match(axaml, "<Panel x:Name=\"Pages\"[^>]*>");
        Assert.True(pages.Success);
        Assert.Contains("IsEnabled=\"{Binding !SheetHoldsLoad}\"", pages.Value);
        int start = pages.Index, end = axaml.IndexOf("</Panel>", start, StringComparison.Ordinal);
        foreach (var page in new[] { "LibraryView", "CanvasView", "LadderView", "MeasureView" })
            Assert.InRange(axaml.IndexOf(page, start, StringComparison.Ordinal), start, end);
    }

    // ── I6: the search box cannot reload Your entries over typed edits ──────────────────────────────────────────

    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    static ShellViewModel ShellWithAPowder()
    {
        var shell = TestHome.Shell();
        var doc = GrtLoadFile.Open(Load(0));
        var (maker, name, lot) = UserEntries.Names("propellant", doc);
        UserEntries.Save(shell.User, NoLibrary, "propellant", doc, maker, name, lot);
        return shell;
    }

    [Fact]
    public async Task The_search_box_does_not_open_over_Your_entries()
    {
        using var shell = ShellWithAPowder();
        await shell.OpenEntries("propellant");
        shell.Entries.Extras.Single(x => x.Extra.Column == "descr").Text = "typed, not saved";
        Assert.True(shell.Entries.Dirty);
        shell.ShowPalette();
        Assert.False(shell.Palette.IsOpen);
        shell.ShowPalette("caliber");
        Assert.False(shell.Palette.IsOpen);
    }

    [Fact]
    public async Task Opening_Your_entries_again_asks_before_typed_edits_go()
    {
        using var shell = ShellWithAPowder();
        await shell.OpenEntries("propellant");
        var note = shell.Entries.Extras.Single(x => x.Extra.Column == "descr");
        note.Text = "typed, not saved";
        var opening = shell.OpenEntries();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("secondary");                                       // keep editing
        await opening;
        Assert.True(shell.Entries.Dirty);
        Assert.Equal("typed, not saved", shell.Entries.Extras.Single(x => x.Extra.Column == "descr").Text);

        opening = shell.OpenEntries();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("primary");                                         // discard
        await opening;
        Assert.False(shell.Entries.Dirty);
    }

    [Fact]
    public async Task Quitting_does_not_ask_about_a_new_entry_nothing_was_typed_into()
    {
        using var shell = ShellWithAPowder();
        await shell.OpenEntries("propellant");
        await shell.Entries.New();
        Assert.True(shell.Entries.Dirty);
        Assert.False(shell.MustAskToQuit);
        shell.Entries.Name = "Half done";
        Assert.True(shell.MustAskToQuit);
    }

    // ── I7: renaming an entry to a library entry's names is refused, as for a new one (GMP's EditUniqueAsync) ──

    static ReloadingDb LibraryWith(UserEntry powder)
    {
        var folder = TestHome.NewFolder("plaindb");
        UserDb.WriteFile("propellant", [powder.With("id", "1")], Path.Combine(folder, "propellant.xml"));
        var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        return db;
    }

    [Fact]
    public void Renaming_an_entry_to_a_library_entrys_names_is_refused()
    {
        var own = PowderModel.From(GrtLoadFile.Open(Load(0)).Snapshot());
        var listed = PowderCalibrationSave.ToEntry(own, "Ogive library powder");
        var library = LibraryWith(listed);
        var user = new UserDb(TestHome.NewFolder("userdb"));
        var mine = UserEntryEdit.New("propellant");
        mine.Doc.Set("propellant", "mname", "Own maker");
        mine.Doc.Set("propellant", "pname", "Own powder");
        var stored = mine.Save(user, library);

        var edit = new UserEntryEdit("propellant", stored);
        edit.Doc.Set("propellant", "mname", listed.Get("mname"));
        edit.Doc.Set("propellant", "pname", listed.Get("pname"));
        edit.Doc.Set("propellant", "lotid", listed.Get("lotid"));
        Assert.Equal(Loc.T("Entry.InLibrary.propellant"), edit.Problem(user, library));
        Assert.Throws<ArgumentException>(() => edit.Save(user, library));

        // an entry that already has a library entry's names (stored before, or by GMP) can still be edited
        var old = new UserEntryEdit("propellant", UserEntries.Save(user, NoLibrary, "propellant", edit.Doc, listed.Get("mname"), listed.Get("pname"), listed.Get("lotid")));
        old.SetExtra("descr", "a note");
        Assert.Null(old.Problem(user, library));
    }

    // ── I8: Your entries writes GMP's bytes, against a seed GMP wrote and GMP's own editors ────────────────────

    static readonly DateTime Noon = new(2026, 12, 4, 12, 0, 0);

    /// <summary>A user database written by GMP's own file writer: the first example's cartridge, bullet and powder as
    /// GMP's load map gives them, the cartridge with two drawing columns of the Cartridge Designer and without the
    /// chamber's c_L1, so an edit adds a column the entry lacked.</summary>
    static void GmpSeed(string folder)
    {
        var doc = GrtLoadFile.Open(Load(0));
        foreach (string table in new[] { "caliber", "projectile", "propellant" })
        {
            var entry = UserEntry.FromValues(DbEntry.FromLoad(table, doc)).With("id", "1");
            if (table == "caliber") entry = entry.With("L0", "50.8").With("alpha", "17.5");
            File.WriteAllBytes(Path.Combine(folder, table + ".xml"), UserDbFile.Encode(UserDbFile.Write([(table, entry)])));
        }
    }

    [Fact]
    public void Your_entries_in_imperial_units_and_German_writes_the_bytes_of_GMPs_own_editors()
    {
        string a = TestHome.NewFolder("ogive"), b = TestHome.NewFolder("gmp");
        GmpSeed(a);
        GmpSeed(b);
        var ogive = new UserDb(a, () => Noon);
        var gmp = new UserDb(b, () => Noon);
        Assert.DoesNotContain(Assert.Single(gmp.Entries("caliber")).Names, n => n is "c_L1" or "H1" or "PK" or "status");
        Loc.Use("de");
        try
        {
            foreach (string table in UserEntries.Tables)
            {
                // Ogive: the sheet's rows, typed in inches and degrees the German way
                var edit = new UserEntryEdit(table, Assert.Single(ogive.Entries(table)));
                var rows = EntryExtras.Of(table).Select(x => new Ogive.Features.Entries.EntryExtraViewModel(x, edit, UnitSet.Imperial, () => { })).ToList();
                EntryExtra Row(string column) => rows.Single(r => r.Extra.Column == column).Extra;
                void Type(string column, string text) => rows.Single(r => r.Extra.Column == column).Text = text;
                Type("descr", "eine Notiz\nzweite Zeile");
                if (table == "caliber")
                {
                    Assert.Equal(UnitCatalog.Inch, EntryExtras.Units(Row("L0"), UnitSet.Imperial)!.Value.Shown);
                    Assert.Equal(UnitCatalog.Psi, EntryExtras.Units(Row("PK"), UnitSet.Imperial)!.Value.Shown);
                    Type("L0", "2,0250");
                    Type("alpha", "18,25");
                    // columns the entry lacks, typed in the sheet's order: GMP appends them in its table's order
                    Type("status", "geprüft");
                    Type("PK", "58000");
                    Type("H1", "0,3125");
                    Type("c_L1", "2,5");
                }
                if (table == "projectile") Type("gUBCS", "3000,0.5;2000,0.45");
                Assert.All(rows, r => Assert.False(r.Invalid));
                edit.Save(ogive);

                // GMP: the Cartridge Designer for a cartridge, the entry editor (Merge, then the notes) for the others
                var old = Assert.Single(gmp.Entries(table));
                UserEntry merged;
                if (table == "caliber")
                {
                    var design = new CaliberDesign(old);
                    double Mm(double inches) => UnitCatalog.Millimetre.FromBase(UnitCatalog.Inch.ToBase(inches));
                    design.SetNumber("L0", Mm(2.025));
                    design.SetNumber("alpha", 18.25);
                    design.Set("status", "geprüft");
                    design.SetNumber("PK", UnitCatalog.Bar.FromBase(UnitCatalog.Psi.ToBase(58000)));
                    design.SetNumber("H1", Mm(0.3125));
                    design.SetNumber("c_L1", Mm(2.5));
                    design.Set("descr", "eine Notiz\nzweite Zeile");
                    merged = design.Entry;
                }
                else
                {
                    var doc = LoadDocument.CreateEmpty();
                    DbEntry.Apply(table, old.Get, doc);
                    var before = DbEntry.FromLoad(table, doc);
                    merged = DbEntry.Merge(old, before, DbEntry.FromLoad(table, doc)).With("descr", "eine Notiz\nzweite Zeile");
                    if (table == "projectile") merged = merged.With("gUBCS", "3000,0.5;2000,0.45");
                }
                gmp.Update(table, old, merged);

                Assert.Equal(File.ReadAllText(gmp.PathOf(table)), File.ReadAllText(ogive.PathOf(table)));
                Assert.Equal(File.ReadAllBytes(gmp.PathOf(table)), File.ReadAllBytes(ogive.PathOf(table)));
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void A_drawing_number_typed_in_and_put_back_keeps_its_stored_digits()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => Noon);
        GmpSeed(user.Folder);
        var entry = Assert.Single(user.Entries("caliber"));
        var edit = new UserEntryEdit("caliber", entry.With("alpha", "17.123456").With("L0", "50.81234"));
        var rows = EntryExtras.Of("caliber").Select(x => new Ogive.Features.Entries.EntryExtraViewModel(x, edit, UnitSet.Imperial, () => { })).ToList();
        foreach (var column in new[] { "alpha", "L0" })
        {
            var row = rows.Single(r => r.Extra.Column == column);
            string shown = row.Text;
            row.Text = shown + "9";
            row.Text = shown;                                          // put back as it was shown
        }
        Assert.Equal("17.123456", edit.Extra("alpha"));
        Assert.Equal("50.81234", edit.Extra("L0"));
        Assert.False(edit.Dirty);
    }

    // ── I9: all the load's photos together keep it a load GMP and Ogive can open ─────────────────────────────────

    /// <summary>A real PNG padded with bytes after its end to about this many megabytes (a reader stops at IEND).</summary>
    static string BigPhoto(int megabytes)
    {
        using var bmp = new SkiaSharp.SKBitmap(300, 200);
        using (var canvas = new SkiaSharp.SKCanvas(bmp)) canvas.Clear(new SkiaSharp.SKColor(200, 190, 170));
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        var bytes = data.ToArray().Concat(new byte[megabytes * 1_000_000 - data.Size]).ToArray();
        string path = Path.Combine(TestHome.NewFolder("photo"), "target.png");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task A_photo_that_would_make_the_load_too_big_to_open_again_is_refused()
    {
        using var session = LoadSession.Open(Load(0));
        var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        string first = BigPhoto(27), second = BigPhoto(27), small = BigPhoto(10);
        vm.PickPhoto = () => Task.FromResult<string?>(first);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal(27_000_000, vm.Sheet!.Picture!.Data.Length);

        // the estimate is the size GMP's writer gives, a little over
        string saved = Path.Combine(TestHome.NewFolder("saved"), "big.grtload");
        GrtLoadFile.Write(session.Doc.Snapshot(), saved);
        long real = new FileInfo(saved).Length, estimate = ShotGroups.FileSize(session.Doc);
        Assert.InRange(estimate, real, real + real / 50);

        // a second 27 MB photo on another sheet: about 72 MB as a load, over GMP's 64 MiB reader
        vm.NewSheetCommand.Execute(null);
        vm.PickPhoto = () => Task.FromResult<string?>(second);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.True(vm.Sheet!.Picture!.Data.Length < 1_000_000);   // still Ogive's plain target
        Assert.Equal(Loc.T("Group.LoadTooBig"), vm.Problem);

        // a smaller one fits, and the load it makes opens again
        vm.PickPhoto = () => Task.FromResult<string?>(small);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal(10_000_000, vm.Sheet!.Picture!.Data.Length);
        GrtLoadFile.Write(session.Doc.Snapshot(), saved);
        Assert.True(new FileInfo(saved).Length <= ShotGroups.MaxLoadBytes);
        Assert.NotNull(GrtLoadFile.Open(saved));
    }

    [Fact]
    public void A_small_file_that_declares_a_huge_picture_is_refused()
    {
        // a PNG header of 20000 x 20000 pixels (400 MP) in a file of a few bytes
        using var bmp = new SkiaSharp.SKBitmap(2, 2);
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        var png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).ToArray();
        void Be(int at, int v) { png[at] = (byte)(v >> 24); png[at + 1] = (byte)(v >> 16); png[at + 2] = (byte)(v >> 8); png[at + 3] = (byte)v; }
        Be(16, 20000);
        Be(20, 20000);
        Be(29, (int)Crc(png.AsSpan(12, 17)));
        string path = Path.Combine(TestHome.NewFolder("photo"), "huge.png");
        File.WriteAllBytes(path, png);
        Assert.Equal("Group.PhotoTooBig", ShotGroups.ReadPhoto(path).Error);
    }

    // ── I10: a click does not decode the picture again ─────────────────────────────────────────────────────────

    [Fact]
    public async Task A_shot_added_keeps_the_same_picture_bytes_so_the_view_keeps_its_bitmap()
    {
        using var session = LoadSession.Open(Load(0));
        var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.PickPhoto = () => Task.FromResult<string?>(BigPhoto(3));
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        vm.ReferenceMode = false;
        var before = vm.Sheet!.Picture!.Data;
        vm.Pick(0.4, 0.4, false);
        vm.Pick(0.5, 0.5, false);
        Assert.Equal(2, vm.Sheet!.Groups[0].Points.Count);
        Assert.Same(before, vm.Sheet.Picture!.Data);
        Assert.Same(ShotGroups.Sheets(session.Doc)[0].Sheet.Picture!.Data, ShotGroups.Sheets(session.Doc)[0].Sheet.Picture!.Data);
    }

    // ── nit 26: the search box's photo action ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_photo_with_no_sheet_makes_its_sheet_only_once_picked_and_in_one_undo_step()
    {
        using var session = LoadSession.Open(Load(0));
        var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        Assert.True(vm.NoSheet);
        vm.PickPhoto = () => Task.FromResult<string?>(null);   // the picker cancelled
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.True(vm.NoSheet);
        Assert.Empty(ShotGroups.Sheets(session.Doc));

        vm.PickPhoto = () => Task.FromResult<string?>(BigPhoto(1));
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal(1_000_000, Assert.Single(ShotGroups.Sheets(session.Doc)).Sheet.Picture!.Data.Length);
        session.Doc.Undo();
        Assert.Empty(ShotGroups.Sheets(session.Doc));
    }

    // ── I11: the card's PDF ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_card_PDF_that_fails_part_way_leaves_the_old_card_whole_and_no_stray_file()
    {
        string dir = TestHome.NewFolder("card");
        string path = Path.Combine(dir, "card.pdf");
        File.WriteAllText(path, "last week's card");
        Assert.ThrowsAny<Exception>(() => Ogive.Features.Card.CardPdf.Write(null!, path, Ogive.Features.Card.CardPaper.A4));
        Assert.Equal("last week's card", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(dir));
    }

    [Fact]
    public void Each_print_gets_its_own_new_file_in_a_folder_only_this_user_can_open()
    {
        string a = Ogive.Features.Card.CardPdf.PrintPath("card.pdf"), b = Ogive.Features.Card.CardPdf.PrintPath("card.pdf");
        Assert.NotEqual(a, b);
        Assert.Equal("card.pdf", Path.GetFileName(a));
        Assert.NotEqual(Path.Combine(Path.GetTempPath(), "Ogive"), Path.GetDirectoryName(a));
        // Under the print folder TestHome sets, not the real temp folder
        Assert.Equal(Path.GetFullPath(TestHome.PrintRoot), Path.GetDirectoryName(Path.GetDirectoryName(a)));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(a)!));
        Directory.Delete(Path.GetDirectoryName(a)!, true);
        Directory.Delete(Path.GetDirectoryName(b)!, true);
    }

    static uint Crc(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }

    static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) return dir.FullName;
        throw new InvalidOperationException("no Ogive.sln above the tests");
    }
}
