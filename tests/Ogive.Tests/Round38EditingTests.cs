using System.Reflection;
using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Core.Store;
using Ogive.Features.BarrelPlanner;
using Ogive.Features.Shell;
using Ogive.Features.Batch;

namespace Ogive.Tests;

/// <summary>Undo and redo for every edit with a history list, the "what if" scratch copy, drafts
/// kept for a crash, and never a silent write over a file another program changed.</summary>
[Collection("Language")]   // Loc.Use: never beside the tests that read the words (fixes)
public class Round38EditingTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    static ShellViewModel Shell(string? drafts = null)
    {
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("w36-prefs"), "prefs.json"));
        var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("w36-loads"), new UserDb(TestHome.NewFolder("w36-userdb")));
        shell.DraftsFolder = drafts ?? TestHome.NewFolder("w36-drafts");
        return shell;
    }

    static int _copies;
    static string CopyOfLoad(string? folder = null)
    {
        string path = Path.Combine(folder ?? TestHome.NewFolder("w36-load"), $"edit load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);   // a question left open fails the test, never hangs the run

    static double Charge(LoadSession s) => s.GetBase(Fields.Charge);

    static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    // ── the load's steps ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void GMPs_undo_can_still_be_counted()
    {
        // the step counts are read from LoadDocument's private fields: a GMP that renames them fails here first
        Assert.True(LoadSession.CanCountSteps);
    }

    [Fact]
    public void Each_load_edit_is_a_step_with_words_and_the_history_goes_back_and_forth()
    {
        using var shell = Shell();
        Assert.True(shell.OpenPath(CopyOfLoad()));
        var s = shell.Session!;
        double c0 = Charge(s);
        Assert.Empty(s.DoneSteps);
        s.SetBase(Fields.Charge, c0 * 0.98);
        s.SetBase(Fields.Charge, c0 * 0.96);
        Assert.Equal(2, s.DoneSteps.Count);
        Assert.All(s.DoneSteps, step => Assert.False(string.IsNullOrWhiteSpace(step.What)));
        Assert.Empty(s.UndoneSteps);

        var owner = shell.EditOwners()[0];   // the active load comes first
        Assert.Equal(s.Title, owner.Name);
        owner.GoTo(0);
        Assert.Equal(c0, Charge(s), 12);
        Assert.Empty(s.DoneSteps);
        Assert.Equal(2, s.UndoneSteps.Count);
        owner.GoTo(1);
        Assert.Equal(c0 * 0.98, Charge(s), 12);
        Assert.Single(s.UndoneSteps);
        // a new edit clears what could be redone
        s.SetBase(Fields.Charge, c0 * 0.9);
        Assert.Equal(2, s.DoneSteps.Count);
        Assert.Empty(s.UndoneSteps);
    }

    [Fact]
    public void GoTo_stops_when_a_step_does_not_move()
    {
        int done = 3, calls = 0;
        var owner = new EditOwner("k", "n", () => Enumerable.Repeat(new EditStep("x", DateTime.Now), done).ToList(), () => [],
            () => calls++, () => calls++);   // an undo that never moves (a write that failed)
        owner.GoTo(0);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void A_side_file_names_what_changed_and_the_history_lists_it_with_its_sheet()
    {
        using var shell = Shell();
        var store = new SideStore(TestHome.NewFolder("w36-side"));
        var book = RangePlans.Open(store);
        Assert.True(book.Change(f => f.Plans.Add(new RangePlan { Id = "p1", Name = "Ladder one", Load = LoadLinks.Of("/l.grtload", new LoadIdentity("c", "b", "p", "l")) })));
        var step = Assert.Single(book.DoneSteps);
        Assert.Contains("Ladder one", step.What, StringComparison.Ordinal);
        Assert.True(book.Undo());
        Assert.Empty(book.DoneSteps);
        Assert.Single(book.UndoneSteps);
        Assert.True(book.Redo());
        Assert.Single(book.Data.Plans);

        // the side words: added, changed and removed records
        byte[] J(string s) => Encoding.UTF8.GetBytes(s);
        Assert.NotEqual(StepWords.OfSide(J("{\"A\":[]}"), J("{\"A\":[{\"Id\":\"1\",\"Name\":\"Rec\"}]}")),
            StepWords.OfSide(J("{\"A\":[{\"Id\":\"1\",\"Name\":\"Rec\"}]}"), J("{\"A\":[]}")));
        Assert.Equal(Loc.T("Editing.Changed"), StepWords.OfSide(J("not json"), J("{}")));
    }

    [Fact]
    public void Batch_recipes_undo_and_redo_from_the_sheet()
    {
        var store = new SideStore(TestHome.NewFolder("w36-batch"));
        using var load = LoadSession.Open(CopyOfLoad());
        var said = new List<string>();
        var vm = new BatchViewModel { Store = () => store, CurrentLoad = () => load, Say = said.Add, SayProblem = (_, _) => { }, RunWork = w => Task.FromResult(w()) };
        vm.Open(UnitSet.Metric);
        Assert.False(vm.CanUndo);
        vm.VariationsText = "charge [gr]\n40\n41\n";
        vm.RecipeName = "Ladder";
        vm.SaveRecipe();
        Assert.True(vm.CanUndo);
        Assert.Single(vm.EditSteps!.DoneSteps);
        vm.Undo();
        Assert.Empty(vm.RecipeNames);
        Assert.True(vm.CanRedo);
        Assert.Contains(Loc.T("Editing.Undone"), said);
        vm.Redo();
        Assert.Equal(["Ladder"], vm.RecipeNames);
        vm.Close();
    }

    [Fact]
    public void Barrel_planner_lines_undo_and_redo()
    {
        Loc.Use("en");
        using var load = LoadSession.Open(CopyOfLoad());
        PowderRow[] powders = [SynthSheetTests.Powder(load.Doc, "Slow", 0.85, maker: "Beta"), SynthSheetTests.Powder(load.Doc, "Quick", 1.15, maker: "Alpha")];
        var vm = new BarrelViewModel { CurrentLoad = () => load, Say = _ => { }, PowderRows = () => powders };
        vm.Open(UnitSet.Metric);
        int start = vm.Lines.Count;
        Assert.True(vm.AddLine(TradeLine.Of(powders[0])));
        Assert.Equal(start + 1, vm.Lines.Count);
        Assert.True(vm.CanUndo);
        Assert.Single(vm.DoneSteps);
        vm.Undo();
        Assert.Equal(start, vm.Lines.Count);
        Assert.True(vm.CanRedo);
        vm.Redo();
        Assert.Equal(start + 1, vm.Lines.Count);
        Assert.EndsWith("Slow", vm.Lines[^1].Name, StringComparison.Ordinal);
    }

    [Fact]
    public void Make_it_yours_changes_are_steps_that_undo_and_redo()
    {
        using var shell = Shell();
        double was = shell.Prefs.TextScale;
        shell.Prefs.TextScale = 1.5;
        shell.Prefs.Save();
        var owner = Assert.Single(shell.EditOwners(), o => o.Key == "yours");
        Assert.Equal(Loc.T("Editing.YoursText"), Assert.Single(owner.Done).What);
        Assert.True(shell.Yours.CanUndo);
        shell.Yours.Undo();
        Assert.Equal(was, shell.Prefs.TextScale);
        Assert.Equal(was, shell.TextScale);
        Assert.True(shell.Yours.CanRedo);
        shell.Yours.Redo();
        Assert.Equal(1.5, shell.Prefs.TextScale);
        Assert.Single(owner.Done);   // the restore's own save is no new step
    }

    // ── what if ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_what_if_copy_is_kept_into_its_load_as_one_step()
    {
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var load = shell.Session!;
        double c0 = Charge(load);
        shell.StartWhatIf();
        Assert.Equal(2, shell.Tabs.Count);
        var scratch = shell.Session!;
        Assert.Same(load, scratch.WhatIfOf);
        Assert.True(shell.IsWhatIf);
        Assert.Contains(load.Title, shell.WhatIfBanner, StringComparison.Ordinal);
        Assert.Contains(load.Title, scratch.Title, StringComparison.Ordinal);
        shell.StartWhatIf();   // one at a time
        Assert.Equal(2, shell.Tabs.Count);

        scratch.SetBase(Fields.Charge, c0 * 0.97);
        scratch.SetBase(Fields.Charge, c0 * 0.95);
        Assert.Equal(c0, Charge(load), 12);   // nothing reaches the load before Keep
        shell.KeepWhatIf();
        await Until(() => shell.Tabs.Count == 1);
        Assert.Same(load, shell.Session);
        Assert.False(shell.IsWhatIf);
        Assert.Equal(c0 * 0.95, Charge(load), 12);
        Assert.True(load.Changed);
        Assert.Single(load.DoneSteps);   // the copy's two edits are one step in the load
        load.Undo();
        Assert.Equal(c0, Charge(load), 12);
    }

    [Fact]
    public async Task A_what_if_copy_thrown_away_leaves_the_load_as_it_was()
    {
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var load = shell.Session!;
        double c0 = Charge(load);
        shell.StartWhatIf();
        shell.Session!.SetBase(Fields.Charge, c0 * 0.9);
        shell.ThrowAwayWhatIf();
        await Until(() => shell.Tabs.Count == 1);
        Assert.False(shell.ConfirmOpen);   // no question
        Assert.Equal(c0, Charge(load), 12);
        Assert.False(load.Changed);
    }

    [Fact]
    public async Task Closing_or_saving_a_what_if_asks_keep_or_throw_away()
    {
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var load = shell.Session!;
        double c0 = Charge(load);
        shell.StartWhatIf();
        var tab = shell.ActiveTab!;
        tab.Session.SetBase(Fields.Charge, c0 * 0.9);

        var closing = shell.CloseTabAsync(tab);
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.F("WhatIf.LeaveTitle", load.Title), shell.ConfirmTitle);
        shell.Answer("cancel");
        Assert.False(await closing.WaitAsync(Wait, TestContext.Current.CancellationToken));
        closing = shell.CloseTabAsync(tab);
        shell.Answer("primary");   // keep
        Assert.True(await closing.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal(c0 * 0.9, Charge(load), 12);

        // Save on a copy never writes the load's file: Keep, or a load of its own
        string before = File.ReadAllText(load.Path!);
        shell.StartWhatIf();
        shell.Session!.SetBase(Fields.Charge, c0 * 0.8);
        var saving = shell.SaveAsync();
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.F("WhatIf.SaveTitle", load.Title), shell.ConfirmTitle);
        shell.Answer("primary");
        await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        await Until(() => shell.Tabs.Count == 1);
        Assert.Equal(c0 * 0.8, Charge(load), 12);
        Assert.Equal(before, File.ReadAllText(load.Path!));

        // the load closed first: the copy is an ordinary new load
        shell.StartWhatIf();
        var copy = shell.Session!;
        closing = shell.CloseTabAsync(shell.Tabs.First(t => t.Session == load));
        Assert.True(shell.ConfirmOpen);   // the load has the kept edits: asked as any load
        shell.Answer("secondary");
        Assert.True(await closing.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Single(shell.Tabs);
        Assert.Null(copy.WhatIfOf);
    }

    // ── a file changed outside Ogive ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Saving_over_a_load_changed_outside_asks_first()
    {
        using var shell = Shell();
        string path = CopyOfLoad();
        shell.OpenPath(path);
        var s = shell.Session!;
        s.SetBase(Fields.Charge, Charge(s) * 0.98);
        await shell.SaveAsync().WaitAsync(Wait, TestContext.Current.CancellationToken);   // unchanged on disk: no question
        Assert.False(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Shell.Saved"), shell.Toast);

        File.AppendAllText(path, "\n");   // another program
        string outside = File.ReadAllText(path);
        s.SetBase(Fields.Charge, Charge(s) * 0.98);
        var saving = shell.SaveAsync();
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.F("Editing.OutsideLoadTitle", Path.GetFileName(path)), shell.ConfirmTitle);
        shell.Answer("cancel");
        await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Equal(outside, File.ReadAllText(path));
        Assert.True(s.Changed);

        saving = shell.SaveAsync();
        shell.Answer("secondary");   // keep both
        await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        string both = ShellViewModel.FreeName(path).Replace(" (3)", " (2)");
        Assert.Equal(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + " (2).grtload"), both);
        Assert.True(File.Exists(both));
        Assert.Equal(both, s.Path);
        Assert.Equal(outside, File.ReadAllText(path));
        Assert.False(s.Changed);

        File.AppendAllText(both, "\n");
        s.SetBase(Fields.Charge, Charge(s) * 0.98);
        saving = shell.SaveAsync();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("primary");   // replace: the outside version is kept first, then written
        await saving.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.False(s.Changed);
        Assert.False(File.ReadAllText(both).EndsWith("\n\n", StringComparison.Ordinal) && File.ReadAllText(both) == outside);
    }

    [Fact]
    public async Task A_load_Ogive_saved_itself_is_never_asked_about()
    {
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var s = shell.Session!;
        s.SetBase(Fields.Charge, Charge(s) * 0.95);
        s.Save(s.Path!);   // a save past the shell (a sheet that writes the load) notes the file too
        s.SetBase(Fields.Charge, Charge(s) * 0.95);
        await shell.SaveAsync().WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.False(shell.ConfirmOpen);
        Assert.False(s.Changed);
    }

    [Fact]
    public void Free_names_count_up_beside_the_file()
    {
        string dir = TestHome.NewFolder("w36-free");
        string path = Path.Combine(dir, "My load.grtload");
        Assert.Equal(Path.Combine(dir, "My load (2).grtload"), ShellViewModel.FreeName(path));
        File.WriteAllText(Path.Combine(dir, "My load (2).grtload"), "");
        Assert.Equal(Path.Combine(dir, "My load (3).grtload"), ShellViewModel.FreeName(path));
    }

    [Fact]
    public void A_side_file_changed_outside_is_kept_beside_before_a_write()
    {
        var store = new SideStore(TestHome.NewFolder("w36-outside"));
        var book = RangePlans.Open(store);
        Assert.True(book.Change(f => f.Plans.Add(new RangePlan { Id = "p1", Name = "First", Load = LoadLinks.Of("/l.grtload", new LoadIdentity("c", "b", "p", "l")) })));
        Assert.Equal("", book.OutsideCopy);
        string outside = File.ReadAllText(book.File).Replace("First", "Typed elsewhere");
        File.WriteAllText(book.File, outside);
        var told = new List<string>();
        void Heard(string t) => told.Add(t);
        OutsideCopies.Kept += Heard;
        try
        {
            Assert.True(book.Change(f => f.Plans.Add(new RangePlan { Id = "p2", Name = "Second", Load = LoadLinks.Of("/m.grtload", new LoadIdentity("c", "b", "p", "m")) })));
        }
        finally { OutsideCopies.Kept -= Heard; }
        Assert.NotEqual("", book.OutsideCopy);
        Assert.Equal(outside, File.ReadAllText(book.File + book.OutsideCopy[book.File.Length..]));
        Assert.Contains(told, t => t.Contains(Path.GetFileName(book.OutsideCopy), StringComparison.Ordinal));
        // the next write finds the file as this book wrote it: no second copy
        string first = book.OutsideCopy;
        Assert.True(book.Undo());
        Assert.Equal(first, book.OutsideCopy);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(book.File)!, "*.outside-*"));
    }

    [Fact]
    public void The_BNP1_powder_file_changed_outside_is_kept_before_Ogive_writes_it()
    {
        string dir = TestHome.NewFolder("w36-bnp1");
        string file = Path.Combine(dir, "bnp1.json");
        File.WriteAllText(file, "{}");
        var store = Bnp1PowderStore.Load(file);
        OutsideCopies.WatchBnp1(store, file);
        OutsideCopies.BeforeBnp1Write(store);   // unchanged: nothing kept
        Assert.Empty(Directory.GetFiles(dir, "*.outside-*"));
        File.WriteAllText(file, "{ }");
        var told = new List<string>();
        void Heard(string t) => told.Add(t);
        OutsideCopies.Kept += Heard;
        try { OutsideCopies.BeforeBnp1Write(store); }
        finally { OutsideCopies.Kept -= Heard; }
        var copy = Assert.Single(Directory.GetFiles(dir, "*.outside-*"));
        Assert.Equal("{ }", File.ReadAllText(copy));
        Assert.Contains(told, t => t == Loc.F("Editing.Bnp1OutsideKept", Path.GetFileName(copy)));
        OutsideCopies.BeforeBnp1Write(store);   // noted now: no second copy
        Assert.Single(Directory.GetFiles(dir, "*.outside-*"));
    }

    // ── drafts ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Unsaved_loads_leave_drafts_that_the_next_start_recovers()
    {
        string drafts = TestHome.NewFolder("w36-crash");
        string path = CopyOfLoad();
        double c0;
        var first = Shell(drafts);
        try
        {
            first.ReadLastRun();
            first.OpenPath(path);
            var s = first.Session!;
            c0 = Charge(s);
            s.SetBase(Fields.Charge, c0 * 0.97);
            first.WriteDraftsNow();
            var info = Assert.Single(Drafts.List(drafts));
            Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(info.Path));
            Assert.Equal(s.Title, info.Title);
            Assert.False(info.WhatIf);
            first.WriteDraftsNow();   // unchanged: the same draft
            Assert.Single(Drafts.List(drafts));

            // the crash: the next start finds the draft and puts it back over the file, as one step
            using var next = Shell(drafts);
            next.ReadLastRun();
            next.RecoverDrafts(Drafts.List(drafts), []);
            var back = Assert.Single(next.Tabs).Session;
            Assert.Equal(Path.GetFullPath(path), Path.GetFullPath(back.Path!));
            Assert.True(back.Changed);
            Assert.Equal(c0 * 0.97, Charge(back), 12);
            Assert.Single(back.DoneSteps);
            back.Undo();
            Assert.Equal(c0, Charge(back), 12);
            Assert.Empty(Drafts.List(drafts));
            Assert.Equal(Loc.F("Drafts.Recovered", Format.Number(1, 0)), next.Toast);
        }
        finally { first.Dispose(); }
        Assert.Empty(Drafts.List(drafts));   // a clean quit leaves none
    }

    [Fact]
    public void A_saved_or_closed_load_takes_its_draft_away()
    {
        string drafts = TestHome.NewFolder("w36-saved");
        using var shell = Shell(drafts);
        shell.ReadLastRun();
        shell.OpenPath(CopyOfLoad());
        var s = shell.Session!;
        s.SetBase(Fields.Charge, Charge(s) * 0.97);
        shell.WriteDraftsNow();
        Assert.Single(Drafts.List(drafts));
        s.Undo();
        shell.WriteDraftsNow();
        Assert.Empty(Drafts.List(drafts));
    }

    [Fact]
    public async Task The_offer_asks_recover_throw_away_or_not_now()
    {
        string drafts = TestHome.NewFolder("w36-offer");
        var info = new DraftInfo(Drafts.NewId(), "", "Lost load", "", DateTime.UtcNow, false);
        using (var src = LoadSession.Open(CopyOfLoad())) Drafts.Write(info, src.Doc.Snapshot(), drafts);
        Drafts.WriteSheets([new SheetDraft("plan", "", new() { ["Name"] = "Half typed" })], drafts);

        using var shell = Shell(drafts);
        shell.ReadLastRun();
        var offer = shell.OfferDraftsAsync();
        await Until(() => shell.ConfirmOpen);
        Assert.Equal(Loc.T("Drafts.Title"), shell.ConfirmTitle);
        Assert.Contains("Lost load", shell.ConfirmText, StringComparison.Ordinal);
        Assert.Contains(Loc.T("Plan.Title"), shell.ConfirmText, StringComparison.Ordinal);
        shell.WriteDraftsNow();   // the boxes from last time are not written over while unanswered
        Assert.Single(Drafts.ReadSheets(drafts));
        shell.Answer("cancel");   // not now: asked again next time
        await offer.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Single(Drafts.List(drafts));

        using var again = Shell(drafts);
        again.ReadLastRun();
        offer = again.OfferDraftsAsync();
        await Until(() => again.ConfirmOpen);
        again.Answer("secondary");   // throw away
        await offer.WaitAsync(Wait, TestContext.Current.CancellationToken);
        Assert.Empty(Drafts.List(drafts));
        Assert.Empty(Drafts.ReadSheets(drafts));
        Assert.Empty(again.Tabs);
    }

    [Fact]
    public void Every_draft_box_is_a_text_the_sheet_can_be_given_back()
    {
        using var shell = Shell();
        var keys = new HashSet<string>();
        foreach (var (key, titleKey, sheet, boxes) in shell.DraftSheets())
        {
            Assert.True(keys.Add(key), key);
            Assert.True(Loc.Has(titleKey), titleKey);
            Assert.NotNull(sheet.GetType().GetProperty("HasDraft"));
            Assert.NotNull(sheet.GetType().GetProperty("IsOpen"));
            foreach (var box in boxes)
            {
                var p = sheet.GetType().GetProperty(box, BindingFlags.Public | BindingFlags.Instance);
                Assert.True(p is { CanWrite: true } && p.PropertyType == typeof(string) && p.SetMethod!.IsPublic, $"{key}.{box}");
            }
            Assert.InRange(boxes.Length, 1, Drafts.MaxValues);
        }
        Assert.InRange(keys.Count, 1, Drafts.MaxSheets);
        Assert.Empty(shell.SheetDraftsNow());   // nothing open, nothing typed
    }

    [Fact]
    public void Drafts_read_back_as_written_and_ids_are_checked()
    {
        string dir = TestHome.NewFolder("w36-drafts-files");
        Assert.True(Drafts.IsId(Drafts.NewId()));
        Assert.False(Drafts.IsId("../evil"));
        Assert.False(Drafts.IsId(null));
        var info = new DraftInfo(Drafts.NewId(), "/x/y.grtload", "Ünïcode load", "abc", new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), true);
        using var src = LoadSession.Open(CopyOfLoad());
        Drafts.Write(info, src.Doc.Snapshot(), dir);
        var back = Assert.Single(Drafts.List(dir));
        Assert.Equal(info with { Saved = back.Saved }, back);
        Assert.Equal(src.Doc.Snapshot().ToString(), Drafts.OpenLoad(back, dir).Snapshot().ToString());
        Drafts.Remove("../x", dir);   // not an id: nothing is touched
        Assert.Single(Drafts.List(dir));
        Drafts.Remove(info.Id, dir);
        Assert.Empty(Drafts.List(dir));

        var sheets = new List<SheetDraft> { new("lots", "id1", new() { ["Product"] = "H4350", ["NotesText"] = "line\nline" }) };
        Drafts.WriteSheets(sheets, dir);
        var read = Assert.Single(Drafts.ReadSheets(dir));
        Assert.Equal(("lots", "id1"), (read.Sheet, read.Selection));
        Assert.Equal(sheets[0].Values, read.Values);
        Drafts.WriteSheets([], dir);
        Assert.Empty(Drafts.ReadSheets(dir));
        Assert.Empty(Directory.GetFiles(dir));
    }

    // ── the history sheet ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_history_sheet_lists_each_owner_and_goes_to_a_step()
    {
        using var shell = Shell();
        shell.OpenPath(CopyOfLoad());
        var s = shell.Session!;
        double c0 = Charge(s);
        s.SetBase(Fields.Charge, c0 * 0.98);
        s.SetBase(Fields.Charge, c0 * 0.96);
        shell.OpenEditHistory();
        Assert.True(shell.EditHistory.IsOpen);
        var group = Assert.Single(shell.EditHistory.Groups);
        Assert.Equal(s.Title, group.Name);
        Assert.Equal(3, group.Rows.Count);   // the start, and two steps
        shell.EditHistory.Go(group.Rows[0]);
        Assert.Equal(c0, Charge(s), 12);
        Assert.Equal(c0, Charge(shell.Session!), 12);
        shell.EditHistory.Close();
        Assert.False(shell.EditHistory.IsOpen);
    }
}
