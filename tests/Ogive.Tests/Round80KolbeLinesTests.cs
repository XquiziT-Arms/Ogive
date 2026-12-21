using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Bnp1List;
using Ogive.Features.TextAsk;

namespace Ogive.Tests;

/// <summary>A powder has its Kolbe default and any number of named User lines. A load
/// picks one and keeps its Ba and name; nothing done in the list afterwards changes a load. The User lines leave and come
/// back in a file of their own, line by line, and neither file touches the other's values.</summary>
public sealed class Round80KolbeLinesTests
{
    static readonly PowderName Plain = new("Nobody", "Ogive powder X"), Other = new("Nobody", "Ogive powder Y");

    static Bnp1PowderStore NewStore()
    {
        var path = Path.Combine(TestHome.NewFolder("lines-store"), "bnp1-powders.json");
        var store = Bnp1PowderStore.Load(path);
        store.BaseTable = Bnp1BaseTable.Load(Path.Combine(Path.GetDirectoryName(path)!, Bnp1BaseTable.FileName));
        return store;
    }

    static Bnp1Entry Line(string name, double ba, int day = 1, Bnp1Base kind = Bnp1Base.Single) =>
        new(kind, ba, "user", null, new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc)) { Name = name };

    /// <summary>A copy of GMP's first example load, with another powder's name when one is given.</summary>
    static LoadSession Load(string? powder = null)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        if (powder is not null) doc.Set("propellant", "pname", powder);
        return new LoadSession(doc, live: false);
    }

    static PowderName Key(LoadSession s) => PowderModel.From(s.Doc.Snapshot()).Key;
    static Bnp1Entry? Kept(LoadSession s) => Bnp1LoadBa.Read(s.Doc.Snapshot());

    static (Bnp1ListViewModel Vm, Bnp1ListSource Source) Sheet(LoadSession s, Bnp1PowderStore store, params PowderName[] more)
    {
        var powders = more.Prepend(Key(s)).Select(p => (p, 3600.0)).ToList();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var vm = new Bnp1ListViewModel { Post = a => a(), Store = store, Source = () => source };
        vm.Reread = _ => Bnp1Powders.Rows(source, store, null);
        vm.Open(s, Bnp1Powders.Rows(source, store, null));
        return (vm, source);
    }

    static void Select(Bnp1ListViewModel vm, Func<Ogive.Features.Bnp1List.Bnp1ListRow, bool> which) => vm.Selected = vm.Rows.ToList().FindIndex(r => which(r));

    // ── the lines ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Add_asks_a_name_then_a_Ba_and_the_new_line_is_selected_with_the_load_left_alone()
    {
        using var s = Load();
        var store = NewStore();
        var key = Key(s);
        var start = store.Default(key);
        Assert.NotNull(start);   // the example's powder has a Kolbe default
        string before = s.Doc.Snapshot().ToString();
        var (vm, _) = Sheet(s, store);
        Assert.True(vm.CanAddLine);
        Assert.False(vm.CanDeleteLines);   // the default is never deleted

        var asked = new List<string>();
        var answers = new Queue<string?>(["My rifle", "0.5"]);
        vm.TextAsk.Override = (_, label, _) => { asked.Add(label); return Task.FromResult(answers.Dequeue()); };
        await vm.AddLine();
        Assert.Equal([Loc.T("KolbeList.AskLineName"), Loc.T("KolbeList.AskLineBa")], asked);
        var line = Assert.Single(store.Lines(key));
        Assert.Equal("My rifle", line.Name);
        Assert.Equal("user", line.Source);
        Assert.Equal("0.5", Bnp1Powders.Show(line.Ba));
        Assert.Equal("My rifle", vm.Rows[vm.Selected].LineText);
        Assert.True(vm.CanDeleteLines);

        // the shown Ba kept is the line's exact value, and the same name is made free
        answers = new(["My rifle", Bnp1Powders.Show(line.Ba)]);
        await vm.AddLine();
        Assert.Equal(2, store.Lines(key).Count);
        Assert.True(store.Lines(key)[0].Ba == store.Lines(key)[1].Ba);
        Assert.NotEqual(store.Lines(key)[0].Name, store.Lines(key)[1].Name);

        // no name, or going back at the Ba, adds nothing
        answers = new([null]);
        await vm.AddLine();
        answers = new(["Third", null]);
        await vm.AddLine();
        answers = new(["Third", "-1"]);
        await vm.AddLine();
        Assert.True(vm.HasError);
        Assert.Equal(2, store.Lines(key).Count);
        Assert.True(start == store.Default(key), "the Kolbe default moved");
        Assert.True(before == s.Doc.Snapshot().ToString(), "the load was changed");
    }

    [Fact]
    public async Task Renaming_editing_and_deleting_a_line_never_changes_the_load_that_uses_it()
    {
        using var s = Load();
        var store = NewStore();
        var key = Key(s);
        var start = store.Default(key)!;
        var line = store.SetLine(key, Line("A", 0.45));
        Bnp1LoadBa.Set(s.Doc, line);
        string before = s.Doc.Snapshot().ToString();
        var (vm, _) = Sheet(s, store);
        var row = vm.Rows[vm.Selected];
        Assert.True(row.IsOwn);

        row.LineText = "B";
        Assert.Equal("B", Assert.Single(store.Lines(key)).Name);
        row.LineText = " ";
        Assert.Equal("B", row.LineText);   // an empty name is put back
        row.BaText = "0.6";
        Assert.Equal("0.6", Bnp1Powders.Show(Assert.Single(store.Lines(key)).Ba));
        row.BaseIndex = (int)Bnp1Base.Double;
        var now = Assert.Single(store.Lines(key));
        Assert.Equal(Bnp1Base.Double, now.Base);
        Assert.Equal(("B", line.Id), (now.Name, now.Id));
        Assert.True(before == s.Doc.Snapshot().ToString(), "an edit changed the load");

        vm.Ask = (_, text, _, danger) => { Assert.Contains("B", text); Assert.True(danger); return Task.FromResult(false); };
        await vm.DeleteLines();
        Assert.Single(store.Lines(key));
        vm.Ask = (_, _, _, _) => Task.FromResult(true);
        await vm.DeleteLines();
        Assert.Empty(store.Lines(key));
        Assert.True(start == store.Default(key), "the Kolbe default moved");
        Assert.True(before == s.Doc.Snapshot().ToString(), "deleting the line changed the load");
    }

    [Fact]
    public void A_locked_default_takes_no_name_Ba_or_base()
    {
        using var s = Load();
        var store = NewStore();
        var (vm, _) = Sheet(s, store);
        var row = vm.Rows[vm.Selected];
        Assert.True(row.IsLocked);
        Assert.False(row.CanEditBa || row.CanEditBase || row.CanEditName);
        string ba = row.BaText, name = row.LineText;
        row.BaText = "0.9";
        row.LineText = "Mine";
        row.BaseIndex = 1 - row.BaseIndex;
        Assert.Equal((ba, name), (row.BaText, row.LineText));
        Assert.Empty(store.AllLines());
        Assert.False(store.IsDefaultEdited(Key(s)));
    }

    // ── use in load ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Use_in_load_keeps_the_lines_Ba_and_name_and_the_default_takes_them_out_one_undo_step_each()
    {
        using var s = Load();
        var store = NewStore();
        var key = Key(s);
        store.SetLine(key, Line("A", 0.45));
        var b = store.SetLine(key, Line("B", 0.55, 2));
        string before = s.Doc.Snapshot().ToString();
        var said = new List<string?>();

        var (vm, source) = Sheet(s, store);
        vm.Changed = said.Add;
        Assert.Equal(3, vm.Rows.Count);          // the default and two lines
        Assert.False(vm.Rows[vm.Selected].IsOwn);   // the load runs on the default
        Select(vm, r => r.LineText == "B");
        vm.Choose();
        Assert.False(vm.IsOpen);
        Assert.Contains("B", Assert.Single(said));
        Assert.Equal((b.Ba, b.Base, "B"), (Kept(s)!.Ba, Kept(s)!.Base, Kept(s)!.Name));
        Assert.Equal("B", BurnRate.Used(BurnRate.Read(store, s.Doc)));

        // the list opens on the line the load uses
        vm.Open(s, Bnp1Powders.Rows(source, store, null));
        Assert.Equal("B", vm.Rows[vm.Selected].LineText);
        string withB = s.Doc.Snapshot().ToString();
        Select(vm, r => !r.IsOwn);
        vm.Choose();
        Assert.Null(Kept(s));
        s.Undo();
        Assert.Equal(withB, s.Doc.Snapshot().ToString());
        s.Undo();
        Assert.Equal(before, s.Doc.Snapshot().ToString());
    }

    [Fact]
    public void Another_powder_without_a_database_entry_and_a_locked_load_say_why()
    {
        using var s = Load();
        var store = NewStore();
        store.SetLine(Plain, Line("A", 0.45));
        string before = s.Doc.Snapshot().ToString();
        var (vm, _) = Sheet(s, store, Plain);
        Select(vm, r => r.IsOwn);
        Assert.False(vm.CanChoose);
        vm.Choose();
        Assert.True(vm.IsOpen);
        Assert.True(vm.HasError);
        Assert.Equal(before, s.Doc.Snapshot().ToString());
    }

    // ── the burn rate sheet's note ────────────────────────────────────────────────────────────────

    [Fact]
    public void The_burn_rate_note_offers_the_one_line_lets_choose_of_several_and_tells_a_changed_line()
    {
        using var s = Load();
        var store = NewStore();
        var key = Key(s);
        Assert.Equal(("", ""), BurnRate.Note(BurnRate.Read(store, s.Doc)));
        var a = store.SetLine(key, Line("A", 0.45));
        var one = BurnRate.Read(store, s.Doc);
        Assert.False(one.Own);
        Assert.True(store.Default(key)!.Ba == one.Entry!.Ba);   // a line alone never changes what the load runs on
        Assert.Equal(a.Id, one.Offer?.Id);
        Assert.Contains("A", BurnRate.Note(one).Note);

        Assert.Null(BurnRate.UseYours(store, s.Doc, out bool changed));
        Assert.True(changed);
        Assert.Equal("A", Kept(s)!.Name);
        Assert.Equal(("", ""), BurnRate.Note(BurnRate.Read(store, s.Doc)));

        store.SetLine(key, a with { Ba = 0.5 });
        var moved = BurnRate.Read(store, s.Doc);
        Assert.True(moved.Entry!.Ba == 0.45);   // the load keeps the value it was given
        Assert.False(moved.LineSame);
        Assert.Contains(Bnp1Powders.Show(0.5), BurnRate.Note(moved).Note);

        store.SetLine(key, Line("B", 0.6, 3));
        Assert.Null(BurnRate.Forget(s.Doc, out changed));
        Assert.True(changed);
        var several = BurnRate.Read(store, s.Doc);
        Assert.True(several.Choose);
        Assert.Null(several.Offer);
        Assert.Contains("2", BurnRate.Note(several).Note);
        Assert.Equal(Loc.T("KolbeList.ChooseLine"), BurnRate.Note(several).Use);
    }

    [Fact]
    public void A_load_whose_named_line_is_gone_keeps_its_value_without_a_note()
    {
        using var s = Load();
        var store = NewStore();
        Bnp1LoadBa.Set(s.Doc, Line("Someone else's", 0.47));
        store.SetLine(Key(s), Line("Mine", 0.52));
        var state = BurnRate.Read(store, s.Doc);
        Assert.Null(state.Offer);
        Assert.Equal("Someone else's", BurnRate.Used(state));
        Assert.Equal(("", ""), BurnRate.Note(state));
    }

    // ── the two files ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Your_lines_go_out_alone_and_come_back_line_by_line_with_the_defaults_untouched()
    {
        using var s = Load();
        var mine = NewStore();
        var key = Key(s);
        mine.SetLine(key, Line("A", 0.45));
        mine.SetLine(key, Line("B", 0.55, 2));
        mine.SetLine(Plain, Line("C", 0.65, 3, Bnp1Base.Double));
        string file = Path.Combine(TestHome.NewFolder("lines-file"), "User powder bases 2026-12-12.csv");
        var (vm, _) = Sheet(s, mine, Plain);
        Assert.True(vm.CanExportUser);
        vm.OnlyMine = true;
        vm.Query = "nothing like it";   // whatever the list shows, all the lines go out
        vm.PickSave = _ => Task.FromResult<string?>(file);
        await vm.ExportUser();
        Assert.Equal(3, Bnp1UserLinesFile.Read(File.ReadAllText(file)).Count);

        // another copy of Ogive: a newer A of its own, B and C not there, an edited default
        var theirs = NewStore();
        var newer = theirs.SetLine(key, Line("A", 0.7, 9));
        var start = theirs.Default(key)!;
        theirs.SetDefault(key, start.Base, start.Ba * 1.1);
        var edited = theirs.Default(key);
        string before = s.Doc.Snapshot().ToString();
        (vm, _) = Sheet(s, theirs, Plain);
        vm.PickOpen = () => Task.FromResult<string?>(file);
        vm.Ask = (_, _, _, _) => throw new InvalidOperationException("only the tick list asks");

        var import = vm.Import();
        Assert.True(vm.ImportLines.IsOpen && vm.AskOpen);
        Assert.Equal(3, vm.ImportLines.Rows.Count);
        Assert.False(vm.ImportLines.Rows.Single(r => r.Name == "A").Bring);   // theirs is newer
        Assert.True(vm.ImportLines.Rows.Where(r => r.Name != "A").All(r => r.Bring));
        vm.ImportLines.None();
        Assert.False(vm.ImportLines.CanImport);
        Assert.True(vm.BackFromAsk());
        await import;
        Assert.Equal(newer, Assert.Single(theirs.AllLines().SelectMany(x => x.Value)));   // going back brings nothing

        import = vm.Import();
        vm.ImportLines.Rows.Single(r => r.Name == "B").Bring = false;
        vm.ImportLines.Import();
        await import;
        Assert.Equal(newer, Assert.Single(theirs.Lines(key)));
        var c = Assert.Single(theirs.Lines(Plain));
        Assert.Equal(("C", 0.65, Bnp1Base.Double), (c.Name, Math.Round(c.Ba, 5), c.Base));

        import = vm.Import();
        Assert.Equal(["A", "B"], vm.ImportLines.Rows.Select(r => r.Name).Order());   // C is there already
        vm.ImportLines.All();
        vm.ImportLines.Import();
        await import;
        Assert.Equal(2, theirs.Lines(key).Count);
        Assert.Equal("0.45", Math.Round(theirs.Lines(key).Single(l => l.Name == "A").Ba, 5).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(edited == theirs.Default(key), "the default changed");
        Assert.True(before == s.Doc.Snapshot().ToString(), "the load was changed");
    }

    [Fact]
    public async Task A_checked_file_changes_the_defaults_only()
    {
        using var s = Load();
        var key = Key(s);
        var store = NewStore();
        var start = store.Default(key)!;
        store.SetDefault(key, start.Base, start.Ba * 1.1);
        string file = Path.Combine(TestHome.NewFolder("check-file"), "check.csv");
        var (_, source) = Sheet(s, store);
        Bnp1Powders.Export(file, source, store);
        Assert.False(Bnp1UserLinesFile.Is(File.ReadAllText(file)));

        var other = NewStore();
        var line = other.SetLine(key, Line("A", 0.45));
        string before = s.Doc.Snapshot().ToString();
        var (vm, _) = Sheet(s, other);
        vm.PickOpen = () => Task.FromResult<string?>(file);
        int asked = 0;
        vm.Ask = (_, _, _, _) => { asked++; return Task.FromResult(true); };
        await vm.Import();
        Assert.Equal(1, asked);
        Assert.False(vm.HasError);
        Assert.True(other.IsDefaultEdited(key));
        Assert.Equal(line, Assert.Single(other.Lines(key)));
        Assert.True(before == s.Doc.Snapshot().ToString(), "the load was changed");
    }

    // ── the questions over the sheet ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_question_answers_its_trimmed_text_and_null_when_you_go_back_or_the_sheet_closes()
    {
        var ask = new TextAskModel();
        var answer = ask.Ask("Title", "Label", "Suggested", "Save");
        Assert.True(ask.IsOpen);
        Assert.Equal("Suggested", ask.Text);
        ask.Text = "  ";
        ask.Done();
        Assert.True(ask.IsOpen);   // an empty answer is none
        ask.Text = " Mine ";
        ask.Done();
        Assert.Equal("Mine", await answer);
        Assert.False(ask.IsOpen);
        answer = ask.Ask("Title", "Label", "", "Save");
        ask.Back();
        Assert.Null(await answer);

        using var s = Load();
        var store = NewStore();
        var (vm, _) = Sheet(s, store, Other);
        var adding = vm.AddLine();
        Assert.True(vm.AskOpen);
        vm.Close();
        await adding;
        Assert.False(vm.AskOpen);
        Assert.Empty(store.AllLines());
    }
}
