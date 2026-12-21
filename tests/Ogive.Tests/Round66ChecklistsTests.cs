using System.Text;
using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Checklists;
using TestSupport;
using Xunit;
using CL = Ogive.Core.Store.Checklists;

namespace Ogive.Tests;

/// <summary>The user's own step lists for a loading session and a range day. Lists and runs live
/// in their own side file with undo; a run keeps its own copy of the steps; the powder check only reminds; nothing ever
/// blocks closing or quitting; the sheet prints as a vector PDF on A4 and Letter; starters are general steps in every
/// language with no load data.</summary>
public sealed class Round66ChecklistsTests
{
    static readonly DateOnly Day = new(2026, 12, 6);

    static string SaveLoad(string folder, string name)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    sealed class Sheets
    {
        public readonly ChecklistsViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public Sheets(LoadSession? load, string folder = "checklists-sheet", SideStore? store = null)
        {
            Store = store ?? new SideStore(TestHome.NewFolder(folder));
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.Post = a => a();
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(load, CardPaper.A4);
        }
    }

    static void Pick(ChecklistsViewModel vm, int list) => vm.SelectListCommand.Execute(vm.Lists[list]);

    // ── the store ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_file_with_nulls_repeated_ids_and_unknown_kinds_reads_tidy_and_keeps_every_good_id()
    {
        var store = new SideStore(TestHome.NewFolder("checklists-tidy"));
        string json = """
        {"schema":1,"lists":[null,
          {"id":"a","name":"A","kind":"weird","steps":[null,{"id":"s1","text":"one","kind":"heading"},{"id":"s1","text":"two","kind":"??"},{"text":"three","kind":"powder"}]},
          {"id":"a","name":"Again"}],
         "runs":[{"id":"r","list":null,"kind":"range","steps":[{"id":"x","text":"head","kind":"heading","done":true},{"id":"y","text":"tick","done":true}],"load":null},null]}
        """;
        File.WriteAllText(store.PathOf(CL.Name), json);
        var book = CL.Open(store);
        var f = book.Data;
        Assert.Equal(2, f.Lists.Count);
        Assert.Equal("a", f.Lists[0].Id);
        Assert.NotEqual("a", f.Lists[1].Id);
        Assert.Equal(Checklist.Loading, f.Lists[0].Kind);
        var steps = f.Lists[0].Steps;
        Assert.Equal(["one", "two", "three"], steps.Select(s => s.Text));
        Assert.Equal("s1", steps[0].Id);
        Assert.Equal(3, steps.Select(s => s.Id).Distinct().Count());
        Assert.Equal([ChecklistStep.Heading, ChecklistStep.Step, ChecklistStep.Powder], steps.Select(s => s.Kind));
        var run = Assert.Single(f.Runs);
        Assert.Equal(Checklist.Range, run.Kind);
        Assert.NotNull(run.Load);
        Assert.False(run.Steps[0].Done);   // a heading is never ticked
        Assert.True(run.Steps[1].Done);
        Assert.Equal(1, CL.Tickable(run));
        Assert.Equal(1, CL.Ticked(run));
        // long text is cut to its limit
        Assert.True(book.Change(x => x.Lists[0].Steps[0].Text = new string('x', 5000), out _));
        Assert.Equal(CL.MaxText, CL.Open(store).Data.Lists[0].Steps[0].Text.Length);
    }

    [Fact]
    public void Moving_a_step_keeps_it_in_the_list_and_refuses_past_either_end()
    {
        var l = new Checklist { Steps = [CL.NewStep("a"), CL.NewStep("b"), CL.NewStep("c")] };
        Assert.False(CL.Move(l, l.Steps[0].Id, -1));
        Assert.False(CL.Move(l, l.Steps[2].Id, 1));
        Assert.True(CL.Move(l, l.Steps[0].Id, 1));
        Assert.Equal(["b", "a", "c"], l.Steps.Select(s => s.Text));
        Assert.False(CL.Move(l, "nope", 1));
    }

    // ── the starters ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_starters_are_general_steps_with_one_powder_check_in_every_language_and_no_numbers()
    {
        var keys = CL.StarterKeys().ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
        string dir = SourceLang();
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var k in keys)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.False(Regex.IsMatch(v!, @"\d"), $"{Path.GetFileName(file)} {k}: a starter step carries no numbers or charges: {v}");
                Assert.DoesNotContain("GRT", v);
            }
            var loading = CL.StarterLoading("2026-12-06", k => t[k]);
            Assert.Equal(Checklist.Loading, loading.Kind);
            Assert.Single(loading.Steps, s => s.Kind == ChecklistStep.Powder);
            Assert.Equal(ChecklistStep.Heading, loading.Steps[0].Kind);
            var range = CL.StarterRange("2026-12-06", k => t[k]);
            Assert.Equal(Checklist.Range, range.Kind);
            Assert.DoesNotContain(range.Steps, s => s.Kind == ChecklistStep.Powder);
            Assert.All(loading.Steps.Concat(range.Steps), s => Assert.True(s.Text.Length <= CL.MaxText));
        }
    }

    [Fact]
    public void The_checklist_words_give_no_advice_and_every_language_has_every_key()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var mine = en.Where(e => e.Key.StartsWith("Checklists.")).ToList();
        Assert.True(mine.Count > 100);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
        }
        Assert.Contains("Reminders only", en["Checklists.RemindersOnly"]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, v) in mine)
            {
                Assert.True(t.TryGetValue(k, out var tv), $"{Path.GetFileName(file)} lacks {k}");
                Assert.DoesNotContain("GRT", tv);
                foreach (Match m in Regex.Matches(v, @"\{\d\}")) Assert.Contains(m.Value, tv);
            }
            Assert.True(t.ContainsKey("Store.Kind.checklists"), file);
        }
    }

    // ── lists and runs ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_starter_is_added_changed_with_undo_and_a_run_copies_its_steps_so_later_edits_leave_it_alone()
    {
        var sheet = new Sheets(null);
        var vm = sheet.Vm;
        Assert.False(vm.HasLists);
        vm.AddLoadingStarter();
        Assert.True(vm.HasList);
        Assert.Equal(Loc.T("Checklists.Starter.LoadingName"), vm.Name);
        int count = vm.Steps.Count;
        Assert.Equal(CL.StarterLoading("", Loc.T).Steps.Select(s => s.Text), vm.Steps.Select(s => s.Text));
        // the boxes write as one undo step when left
        vm.Name = "My bench";
        vm.Steps[1].Text = "Sort by headstamp";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        Assert.Equal("My bench", vm.SelectedList!.Name);
        vm.Undo();
        Assert.Equal(Loc.T("Checklists.Starter.LoadingName"), vm.Name);
        vm.Redo();
        Assert.Equal("Sort by headstamp", vm.Steps[1].Text);
        // add, move and remove
        vm.AddStep();
        Assert.Equal(count + 1, vm.Steps.Count);
        Assert.False(vm.Steps[^1].CanDown);
        vm.MoveUpCommand.Execute(vm.Steps[^1]);
        Assert.True(vm.Steps[^1].CanUp);
        vm.RemoveStepCommand.Execute(vm.Steps[^2]);
        Assert.Equal(count, vm.Steps.Count);
        vm.UseRangeKind();
        Assert.True(vm.IsRange);
        // a run: today, every step copied, none ticked
        vm.StartRun();
        Assert.True(vm.ShowRuns && vm.HasRun);
        var run = vm.SelectedRun!;
        Assert.Equal("2026-12-06", run.Date);
        Assert.Equal(vm.SelectedRunId, run.Id);
        Assert.Equal(Checklist.Range, run.Kind);
        Assert.Equal("My bench", run.ListName);
        Assert.Equal(CL.Tickable(run), vm.RunSteps.Count(r => r.IsTickable));
        Assert.Equal(0, CL.Ticked(run));
        // the list is changed afterwards; the run stays as it was run (the tabs tell the view which column to show)
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.ShowListsTab();
        Assert.True(vm.ListsShown && !vm.RunsShown);
        Assert.Contains(nameof(vm.ListsShown), told);
        Assert.Contains(nameof(vm.RunsShown), told);
        Pick(vm, 0);
        vm.Steps[1].Text = "Changed later";
        vm.Commit();
        vm.ShowRunsTab();
        Assert.Equal("Sort by headstamp", vm.SelectedRun!.Steps[1].Text);
        Assert.Contains(Loc.T("Checklists.RunStarted"), sheet.Said);
    }

    [Fact]
    public void Ticking_writes_at_once_with_undo_headings_have_no_box_and_the_date_and_batch_keep_what_was_typed()
    {
        var sheet = new Sheets(null);
        var vm = sheet.Vm;
        vm.AddRangeStarter();
        vm.StartRun();
        var tick = vm.RunSteps.First(r => r.IsTickable);
        Assert.Contains(vm.RunSteps, r => r.IsHeading && !r.IsTickable);
        tick.Done = true;
        Assert.Equal(1, CL.Ticked(vm.SelectedRun!));
        Assert.True(vm.CanUndo);
        Assert.Equal(Loc.F("Checklists.TickedLong", 1, CL.Tickable(vm.SelectedRun!)), vm.DoneText);
        vm.Undo();
        Assert.Equal(0, CL.Ticked(vm.SelectedRun!));
        Assert.False(vm.RunSteps.First(r => r.IsTickable).Done);
        vm.Redo();
        Assert.True(vm.RunSteps.First(r => r.IsTickable).Done);
        // the date reads in the user's culture and is stored plain; one that is not a date is kept as typed
        vm.Batch = "Lot 7";
        vm.RunDate = "next Tuesday";
        Assert.True(vm.Commit());
        Assert.Equal("next Tuesday", vm.SelectedRun!.Date);
        Assert.Equal("Lot 7", vm.SelectedRun!.Batch);
        vm.RunDate = EntryDates.Show("2026-11-30", Loc.Culture);
        vm.Commit();
        Assert.Equal("2026-11-30", vm.SelectedRun!.Date);
        vm.DeleteRun();
        Assert.False(vm.HasRuns);
        vm.Undo();
        Assert.True(vm.HasRuns);
        // what was written reads back from the file
        var back = CL.Open(sheet.Store).Data;
        Assert.Equal("Lot 7", Assert.Single(back.Runs).Batch);
    }

    [Fact]
    public void The_powder_check_takes_the_loads_powder_and_only_reminds_when_another_is_typed()
    {
        string dir = TestHome.NewFolder("checklists-powder");
        using var s = LoadSession.Open(SaveLoad(dir, "Load P"));
        var sheet = new Sheets(s);
        var vm = sheet.Vm;
        vm.AddLoadingStarter();
        Assert.Single(vm.Steps, r => r.IsPowder);
        vm.StartRun();
        var run = vm.SelectedRun!;
        Assert.Equal(LoadLinks.For(s)!.Path, run.Load.Path);
        Assert.True(run.Powder.Length > 0);
        Assert.Equal(run.Load.Powder, run.Powder);
        Assert.True(vm.HasPowderStep);
        Assert.False(vm.HasPowderNote);
        Assert.Equal(Loc.F("Checklists.PowderOnBench", run.Powder), vm.RunSteps.Single(r => r.IsPowder).PowderText);
        // another powder typed: a reminder, nothing refused, the run still closes and the powder is kept
        vm.Powder = "Some other powder";
        Assert.True(vm.Commit());
        Assert.True(vm.HasPowderNote);
        Assert.Contains(run.Load.Powder, vm.PowderNote);
        Assert.Equal("Some other powder", vm.SelectedRun!.Powder);
        // the printed run shows it beside the powder step
        var ps = vm.Sheet()!;
        Assert.Contains(ps.Rows, r => r.Kind == ChecklistStep.Powder && r.Extra == "Some other powder");
        Assert.Contains("Some other powder", ChecklistPdf.PageTexts(ps, CardPaper.A4, 0));
        // a run with no load at all is fine; Use the open load links it
        var none = new Sheets(null, "checklists-powder-none", sheet.Store);
        none.Vm.ShowListsTab();
        Pick(none.Vm, 0);
        none.Vm.StartRun();
        Assert.Equal("", none.Vm.SelectedRun!.Load.Path);
        Assert.Equal(Loc.T("Checklists.NoRunLoad"), none.Vm.RunLoadText);
        Assert.False(none.Vm.HasLoad);
        Assert.False(none.Vm.HasPowderNote);
        vm.Close();
    }

    [Fact]
    public void Nothing_blocks_closing_a_run_with_every_step_unticked_and_a_typed_box_is_written_on_close()
    {
        var sheet = new Sheets(null);
        var vm = sheet.Vm;
        vm.AddLoadingStarter();
        vm.StartRun();
        Assert.Equal(0, CL.Ticked(vm.SelectedRun!));
        vm.Notes = "Primer seated tight on a few";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.False(vm.HasDraft);
        Assert.Equal("Primer seated tight on a few", Assert.Single(CL.Open(sheet.Store).Data.Runs).Notes);
        Assert.Empty(sheet.Problems);
    }

    // ── the printed sheet ──────────────────────────────────────────────────────────────────────────────────────

    static ChecklistSheet Sheet(int rows, string title = "Loading session", int ticked = 0)
    {
        var list = new List<ChecklistSheetRow>();
        for (int i = 0; i < rows; i++)
            list.Add(i % 8 == 0 ? new($"Part {i / 8 + 1}", ChecklistStep.Heading)
                : i % 13 == 5 ? new("Only one powder on the bench", ChecklistStep.Powder, i < ticked, "Maker P 1")
                : new($"Step {i} " + string.Concat(Enumerable.Repeat("words that wrap ", i % 5)), ChecklistStep.Step, i < ticked));
        return new(title, "Loading", [("Date", "2026-12-06"), ("Batch", "Lot 7"), ("Load", "6.5 Test · B 140")], "Reminders only.", "Loading session · 2026-12-06", list);
    }

    [Fact]
    public void Long_lists_go_on_over_pages_on_both_papers_with_every_row_once_and_nothing_in_the_footer()
    {
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            foreach (int rows in new[] { 1, 5, 24, 60, CL.MaxSteps })
            {
                var sheet = Sheet(rows);
                var pages = ChecklistPdf.Pages(sheet, paper);
                int at = 0;
                foreach (var (from, count) in pages) { Assert.Equal(at, from); Assert.True(count > 0); at += count; }
                Assert.Equal(rows, at);
                foreach (var (bottom, height) in ChecklistPdf.PageFits(sheet, paper))
                    Assert.True(bottom <= height - ChecklistPdf.FooterRoom + 1e-6, $"{paper} {rows}: {bottom} of {height}");
                // a heading is never left alone at the foot of a page
                foreach (var (from, count) in pages.Take(pages.Count - 1))
                    Assert.NotEqual(ChecklistStep.Heading, sheet.Rows[from + count - 1].Kind);
                string raw = Encoding.Latin1.GetString(ChecklistPdf.ToBytes(sheet, paper));
                Assert.StartsWith("%PDF", raw);
                Assert.Equal(pages.Count, Regex.Matches(raw, @"/Type\s*/Page\b").Count);
            }
        Assert.True(ChecklistPdf.PageCount(Sheet(CL.MaxSteps), CardPaper.Letter) >= ChecklistPdf.PageCount(Sheet(CL.MaxSteps), CardPaper.A4));
    }

    [Fact]
    public void Every_page_has_its_heading_and_number_the_first_its_blanks_and_ticks_are_drawn_only_for_done_steps()
    {
        var sheet = Sheet(CL.MaxSteps, ticked: 40);
        int count = ChecklistPdf.PageCount(sheet, CardPaper.A4);
        Assert.True(count >= 2);
        var first = ChecklistPdf.PageTexts(sheet, CardPaper.A4, 0);
        Assert.Contains(sheet.Title, first);
        foreach (var label in new[] { "Date", "Batch", "Load" }) Assert.Contains(label.ToUpper(Loc.Culture), first);
        Assert.Contains("Lot 7", first);
        Assert.Contains(Loc.T("Checklists.Pdf.PowderOnBench"), first);
        Assert.Contains(Loc.F("Sturdy.PageOf", 1, count), first);
        var second = ChecklistPdf.PageTexts(sheet, CardPaper.A4, 1);
        Assert.Contains(Loc.F("CardExtra.Continued", sheet.Title), second);
        Assert.Contains(Loc.F("Sturdy.PageOf", 2, count), second);
        Assert.Contains(sheet.Footer, second);
        int ticks = Enumerable.Range(0, count).Sum(i => ChecklistPdf.PageTicks(sheet, CardPaper.A4, i));
        Assert.Equal(sheet.Rows.Count(r => r.Done && r.Kind != ChecklistStep.Heading), ticks);
        Assert.Equal(0, Enumerable.Range(0, ChecklistPdf.PageCount(Sheet(30), CardPaper.Letter)).Sum(i => ChecklistPdf.PageTicks(Sheet(30), CardPaper.Letter, i)));
        // a long title and words with no breaks wrap or cut, never run off
        var wide = Sheet(6, string.Concat(Enumerable.Repeat("Überlang ", 40)) + new string('W', 300));
        foreach (var (bottom, height) in ChecklistPdf.PageFits(wide, CardPaper.Letter)) Assert.True(bottom <= height - ChecklistPdf.FooterRoom);
    }

    [Fact]
    public async Task The_sheet_prints_a_list_blank_and_a_run_with_its_ticks_and_the_preview_pages()
    {
        var sheet = new Sheets(null);
        var vm = sheet.Vm;
        Assert.Null(vm.Sheet());
        vm.AddLoadingStarter();
        var blank = vm.Sheet()!;
        Assert.All(blank.Rows, r => Assert.False(r.Done));
        Assert.All(blank.Fields, f => Assert.Equal("", f.Value));
        Assert.Equal(vm.Steps.Count, blank.Rows.Count);
        await vm.Previewing;
        Assert.NotNull(vm.PagePicture);
        Assert.Equal(ChecklistPdf.PageCount(blank, CardPaper.A4), vm.PageCount);
        CardPaper? chosen = null;
        vm.PaperChosen = p => chosen = p;
        vm.UseLetterCommand.Execute(null);
        Assert.Equal(CardPaper.Letter, chosen);
        vm.StartRun();
        vm.RunSteps.First(r => r.IsTickable).Done = true;
        vm.Batch = "Lot 9";
        vm.Notes = "All went to plan";
        vm.Commit();
        var ran = vm.Sheet()!;
        Assert.Single(ran.Rows, r => r.Done);
        Assert.Contains(ran.Fields, f => f.Value == "Lot 9");
        Assert.Equal(ChecklistSheetRow.Notes, ran.Rows[^1].Kind);
        var png = ChecklistPdf.PagePng(ran, CardPaper.Letter, 0, 200, TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        string pdf = Path.Combine(TestHome.NewFolder("checklists-pdf"), "run.pdf");
        vm.PickSave = (_, _) => Task.FromResult<string?>(pdf);
        await vm.SavePdf();
        await vm.Writing;
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(File.ReadAllBytes(pdf))[..4]);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => ChecklistPdf.PagePng(ran, CardPaper.A4, 0, 200, cancel.Token));
    }

    // ── the shell ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Checklists_open_from_the_search_box_close_with_Escape_and_unticked_steps_never_ask_before_quitting()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-checklists"));
        shell.Checklists.Store = () => store;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Checklists.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Checklists.Title")).Run();
        Assert.True(shell.Checklists.IsOpen);
        Assert.True(shell.AnyOverlay);
        shell.Checklists.AddLoadingStarter();
        shell.Checklists.StartRun();
        Assert.False(shell.MustAskToQuit);   // every step unticked: only a reminder
        shell.Checklists.Batch = "Lot 3";
        Assert.True(shell.MustAskToQuit);   // a typed box not yet written
        Assert.True(shell.Escape());
        Assert.False(shell.Checklists.IsOpen);
        Assert.False(shell.MustAskToQuit);
        Assert.Equal("Lot 3", Assert.Single(CL.Open(store).Data.Runs).Batch);
        // the runs action opens on the runs, newest first
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Checklists.RunsAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Checklists.RunsAction")).Run();
        Assert.True(shell.Checklists.IsOpen && shell.Checklists.ShowRuns && shell.Checklists.HasRun);
        shell.CloseSheets();
        Assert.False(shell.Checklists.IsOpen);
    }

    [Fact]
    public void A_damaged_checklists_file_opens_what_could_be_read_and_is_said_once()
    {
        var store = new SideStore(TestHome.NewFolder("checklists-damaged"));
        File.WriteAllText(store.PathOf(CL.Name), "{\"schema\":1,\"lists\":[{\"id\":\"a\",\"name\":\"Kept\",\"steps\":[]},{\"id\":7,\"name\":[]}],\"runs\":\"nope\"}");
        var sheet = new Sheets(null, store: store);
        var vm = sheet.Vm;
        Assert.True(vm.HasFileNote);
        Assert.Equal([vm.FileNote], sheet.Problems);
        Assert.Equal("Kept", Assert.Single(vm.Data!.Lists).Name);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
        vm.Close();
        vm.Open(null, CardPaper.A4);
        Assert.Single(sheet.Problems);
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
