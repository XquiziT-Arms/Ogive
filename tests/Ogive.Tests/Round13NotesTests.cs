using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.CardExtra;
using Ogive.Features.Notes;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The load's notes are GMP's note tabs, read, written, moved and removed with GMP's own
/// document code, each edit one undo step, and GMP's reader gives back what Ogive wrote.</summary>
public sealed class Round13NotesTests : IDisposable
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);
    readonly string _dir = Directory.CreateTempSubdirectory("ogive-notes").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static readonly DateOnly Day = new(2026, 12, 5);

    string Saved(LoadSession s, string name) { var p = Path.Combine(_dir, name); s.Save(p); return p; }

    static NotesViewModel Sheet(LoadSession s)
    {
        var vm = new NotesViewModel { Today = () => Day };
        vm.Open(s);
        return vm;
    }

    [Fact]
    public void A_new_note_has_todays_date_in_its_title_and_is_one_undo_step()
    {
        using var s = LoadSession.Open(Example);
        int before = Notes.List(s.Doc).Count;
        long place = Notes.Add(s.Doc, today: Day);
        Assert.True(place >= 0);
        var all = Notes.List(s.Doc);
        Assert.Equal(before + 1, all.Count);
        Assert.Equal(Day, all[^1].Date);
        s.Undo();
        Assert.Equal(before, Notes.List(s.Doc).Count);
        s.Redo();
        Assert.Equal(before + 1, Notes.List(s.Doc).Count);
    }

    [Fact]
    public void Edits_are_one_undo_step_each_and_the_text_keeps_its_line_breaks()
    {
        using var s = LoadSession.Open(Example);
        Notes.Add(s.Doc, today: Day);
        long id = Notes.List(s.Doc)[^1].Id;
        Assert.True(Notes.SetTitle(s.Doc, id, "Windy day"));
        Assert.True(Notes.SetText(s.Doc, id, "first\nsecond"));
        var n = Notes.List(s.Doc).Single(x => x.Id == id);
        Assert.Equal("Windy day", n.Title);
        Assert.Equal("first\nsecond", n.Text);
        s.Undo();
        Assert.Equal("", Notes.List(s.Doc).Single(x => x.Id == id).Text);
        s.Undo();
        Assert.StartsWith(Loc.T("Notes.NewTitle"), Notes.List(s.Doc).Single(x => x.Id == id).Title);
        // the same title or text writes nothing: no step is added (one step, the Add, is left to undo)
        Assert.True(Notes.SetTitle(s.Doc, id, Notes.List(s.Doc).Single(x => x.Id == id).Title));
        Assert.True(Notes.SetText(s.Doc, id, ""));
        Assert.True(s.CanUndo);
        s.Undo();
        Assert.False(s.CanUndo);
        Assert.DoesNotContain(Notes.List(s.Doc), x => x.Id == id);
    }

    [Fact]
    public void The_sheet_writes_a_title_and_text_changed_together_as_one_undo_step_and_a_typed_CRLF_is_no_change()
    {
        using var s = LoadSession.Open(Example);
        var vm = Sheet(s);
        vm.AddCommand.Execute(null);
        long id = vm.SelectedId;
        vm.TitleText = "Both";
        vm.BodyText = "one\r\ntwo";
        vm.Commit();
        var n = Notes.List(s.Doc).Single(x => x.Id == id);
        Assert.Equal(("Both", "one\ntwo"), (n.Title, n.Text));
        Assert.Equal("one\ntwo", vm.BodyText);
        s.Undo();   // one step takes both back
        n = Notes.List(s.Doc).Single(x => x.Id == id);
        Assert.Equal((Notes.NewTitle(Day), ""), (n.Title, n.Text));
        s.Redo();
        // the box holding Windows line breaks for the same text is not a draft and writes nothing
        vm.BodyText = "one\r\ntwo";
        Assert.False(vm.HasDraft);
        vm.Close();
    }

    [Fact]
    public void A_note_with_an_empty_title_shows_as_untitled_not_as_GMPs_element_name()
    {
        using var s = LoadSession.Open(Example);
        long id = Notes.Add(s.Doc, "x", Day);
        Assert.True(Notes.SetTitle(s.Doc, id, ""));
        Assert.Equal("", Notes.List(s.Doc).Single(x => x.Id == id).Title);
        var vm = Sheet(s);
        vm.SelectCommand.Execute(vm.Rows.Single(r => r.Id == id));
        Assert.Equal("", vm.TitleText);
        Assert.Equal(Loc.T("Notes.Untitled"), vm.Rows.Single(r => r.Id == id).Title);
        Assert.False(vm.HasDraft);
        vm.Close();
    }

    [Fact]
    public void Delete_and_move_are_one_step_and_keep_the_others_in_order()
    {
        using var s = LoadSession.Open(Example);
        foreach (var t in new[] { "A", "B", "C" }) Notes.Add(s.Doc, t, Day);
        string Order() => string.Concat(Notes.List(s.Doc).Select(x => x.Title).Where(t => t.Length == 1));
        Assert.Equal("ABC", Order());
        long b = Notes.List(s.Doc).Single(x => x.Title == "B").Id;
        Assert.True(Notes.Move(s.Doc, b, down: true));
        Assert.Equal("ACB", Order());
        Assert.False(Notes.Move(s.Doc, b, down: true));
        s.Undo();
        Assert.Equal("ABC", Order());
        Assert.True(Notes.Delete(s.Doc, b));
        Assert.Equal("AC", Order());
        s.Undo();
        Assert.Equal("ABC", Order());
        Assert.Equal(b, Notes.List(s.Doc).Single(x => x.Title == "B").Id);   // the same note, not a copy
    }

    [Fact]
    public void Notes_listed_are_the_files_own_note_elements_in_index_order_without_report_templates()
    {
        using var s = LoadSession.Open(Example);
        Notes.Add(s.Doc, "Mine", Day);
        s.Doc.AddAppendixTab(NoteEdit.NewReportTab("a report"));
        string path = Saved(s, "listed.grtload");
        // read from the file itself, not through GMP's reader: the note elements, by index, report templates out
        var file = System.Xml.Linq.XDocument.Load(path).Root!.Element("InnerBallistikInput")!.Element("appendix")!.Elements()
            .Select((e, i) => (e, i))
            .OrderBy(p => int.TryParse((string?)p.e.Attribute("index"), out var k) ? k : int.MaxValue).ThenBy(p => p.i)
            .Select(p => p.e)
            .Where(e => e.Name.LocalName.Equals("note", StringComparison.OrdinalIgnoreCase)
                && !string.Equals((string?)e.Attribute("reporttemplate"), "true", StringComparison.OrdinalIgnoreCase))
            .Select(e => Uri.UnescapeDataString((string?)e.Attribute("title") ?? ""))
            .Where(t => t != "GMP fields")   // GMP's generated note: GMP's open takes it out (the next test)
            .ToList();
        using var back = LoadSession.Open(path);
        Assert.Equal(file, Notes.List(back.Doc).Select(n => n.Title));
        Assert.Contains("Mine", file);
        Assert.DoesNotContain(Notes.List(back.Doc), n => n.Title.StartsWith("Custom-Report", StringComparison.Ordinal));
    }

    [Fact]
    public void GMPs_generated_note_is_never_listed_and_comes_back_as_GMP_writes_it_after_the_notes_are_edited()
    {
        string withField;
        using (var a = LoadSession.Open(Example))
        {
            a.Doc.Set("propellant", "primer", "Test primer 200");   // a GMP field: GMP's save writes its note
            withField = Saved(a, "field.grtload");
        }
        static string? Generated(string path) =>
            System.Xml.Linq.XDocument.Load(path).Root!.Element("InnerBallistikInput")!.Element("appendix")!.Elements()
                .Where(e => Uri.UnescapeDataString((string?)e.Attribute("title") ?? "") == "GMP fields")
                .Select(e => Uri.UnescapeDataString((string?)e.Attribute("text") ?? "")).SingleOrDefault();
        string? note = Generated(withField);
        Assert.NotNull(note);
        Assert.Contains("Primer: Test primer 200", note);

        using var s = LoadSession.Open(withField);
        Assert.DoesNotContain(Notes.List(s.Doc), n => n.Title == "GMP fields");   // in the file, not in the list
        long id = Notes.Add(s.Doc, "Range day", Day);
        Notes.SetText(s.Doc, id, "edited");
        foreach (var n in Notes.List(s.Doc).ToList()) { Notes.Move(s.Doc, n.Id, down: true); Notes.Move(s.Doc, n.Id, down: false); }
        string edited = Saved(s, "edited-field.grtload");
        Assert.Equal(note, Generated(edited));   // one generated note, as GMP wrote it
        using var back = LoadSession.Open(edited);
        Assert.DoesNotContain(Notes.List(back.Doc), n => n.Title == "GMP fields");
        Assert.Contains(Notes.List(back.Doc), n => n.Title == "Range day" && n.Text == "edited");
    }

    [Fact]
    public void Moving_a_note_past_a_measurement_or_report_template_tab_keeps_those_tabs_where_they_were()
    {
        using var s = LoadSession.Open(Example);
        long a = Notes.Add(s.Doc, "A", Day);
        s.Doc.AddAppendixTab(NoteEdit.NewReportTab("a report"));
        s.Doc.AddAppendixTab(new System.Xml.Linq.XElement("measurement", new System.Xml.Linq.XAttribute("title", "Sheet")));
        long b = Notes.Add(s.Doc, "B", Day);
        // the tabs that are not the user's notes, in tab order, and the user's notes A and B in order
        static string Others(LoadSession s) => string.Join("|", LoadAppendix.Read(s.Doc)
            .Where(t => t is not NoteTab { ReportTemplate: false }).Select(t => t is NoteTab ? "report" : t.Title));
        static string Mine(LoadSession s) => string.Concat(Notes.List(s.Doc).Select(n => n.Title).Where(t => t is "A" or "B"));
        string others = Others(s), full = string.Join("|", LoadAppendix.Read(s.Doc).Select(t => t.Id));
        Assert.EndsWith("report|Sheet", others);
        Assert.Equal("AB", Mine(s));
        Assert.True(Notes.Move(s.Doc, b, down: false));   // B goes before A, past the two tabs that are not notes
        Assert.Equal("BA", Mine(s));
        Assert.Equal(others, Others(s));
        // every tab's index is renumbered and the row sorts as GMP's reader sorts it: the same set of tabs, each once
        Assert.Equal(full.Split('|').Order(), LoadAppendix.Read(s.Doc).Select(t => t.Id.ToString()).Order());
        s.Undo();
        Assert.Equal(full, string.Join("|", LoadAppendix.Read(s.Doc).Select(t => t.Id)));
        Assert.True(Notes.Move(s.Doc, a, down: true));
        Assert.Equal("BA", Mine(s));
        Assert.Equal(others, Others(s));
    }

    [Fact]
    public void Round_trip_GMPs_reader_gives_the_edited_note_and_the_rest_of_the_file_is_the_same()
    {
        string plain;
        using (var a = LoadSession.Open(Example)) plain = File.ReadAllText(Saved(a, "plain.grtload"));
        using var s = LoadSession.Open(Example);
        Notes.Add(s.Doc, "Range day", Day);
        long id = Notes.List(s.Doc)[^1].Id;
        Notes.SetText(s.Doc, id, "wind 5 mph\nSD 8 & ES 20 <ok> \"fine\"");
        string path = Saved(s, "edited.grtload");
        using var back = LoadSession.Open(path);
        var got = Notes.List(back.Doc)[^1];
        Assert.Equal("Range day", got.Title);
        Assert.Equal("wind 5 mph\nSD 8 & ES 20 <ok> \"fine\"", got.Text);
        // take the added note out of the file and it is the file saved without it
        string edited = File.ReadAllText(path);
        string stripped = Regex.Replace(edited, @"[ \t]*<note [^>]*title=""Range%20day""[^>]*/>\r?\n?", "");
        Assert.NotEqual(edited, stripped);
        Assert.Equal(plain, stripped);
    }

    [Fact]
    public void A_file_saved_without_edits_is_the_file_saved_after_opening_the_notes()
    {
        string a, b;
        using (var s = LoadSession.Open(Example)) a = File.ReadAllText(Saved(s, "a.grtload"));
        using (var s = LoadSession.Open(Example)) { var vm = Sheet(s); vm.Close(); b = File.ReadAllText(Saved(s, "b.grtload")); }
        Assert.Equal(a, b);
    }

    [Fact]
    public void The_sheet_adds_edits_moves_and_deletes_and_saving_commits_a_note_being_typed()
    {
        using var s = LoadSession.Open(Example);
        var vm = Sheet(s);
        int before = vm.Rows.Count;
        vm.AddCommand.Execute(null);
        Assert.Equal(before + 1, vm.Rows.Count);
        Assert.True(vm.HasSelected);
        Assert.Equal(Notes.NewTitle(Day), vm.TitleText);
        vm.TitleText = "Chrono";
        vm.BodyText = "typed, not yet left";
        vm.Commit();
        var n = Notes.List(s.Doc)[^1];
        Assert.Equal(("Chrono", "typed, not yet left"), (n.Title, n.Text));
        vm.DeleteCommand.Execute(null);
        Assert.Equal(before, vm.Rows.Count);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void The_card_carries_the_notes_on_following_pages_only_when_ticked_and_they_fit_the_paper()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var doc = shell.Session!.Doc;
        for (int i = 0; i < 6; i++)
        {
            Notes.Add(doc, "Note " + i, Day);
            Notes.SetText(doc, Notes.List(doc)[^1].Id, string.Join("\n", Enumerable.Repeat("a long line of text that goes on and on and wraps", 6)));
        }
        var off = shell.LoadCard(false, false, new CardPick())!;
        Assert.Null(off.Notes);
        Assert.Equal(1, CardPdf.PageCount(off));
        var on = shell.LoadCard(false, false, new CardPick { Notes = true })!;
        Assert.Equal(Notes.List(doc).Count, on.Notes!.Count);
        // each of these notes fits a page whole: they are laid out by height, whole and in order, a few to a page
        var more = CardPdf.MorePages(on);
        Assert.Equal(on.Notes, more.SelectMany(p => p.Notes));
        Assert.All(more, p => Assert.NotEmpty(p.Notes));
        Assert.True(more.Count >= 2 && more.Count < on.Notes.Count);
        Assert.Equal(1 + more.Count, CardPdf.PageCount(on));
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            foreach (var (needed, height) in CardPdf.PageFits(on, paper))
                Assert.True(needed <= height + 0.01, $"{paper}: a page needs {needed:0} of {height:0}");
        // the sheet offers the tick box only when there are notes, and starts it off
        var vm = new CardExtraViewModel { HasNotes = true };
        vm.Open([], [], CardPaper.A4, (_, _, _, _, _) => { });
        Assert.False(vm.ShowNotes);
        vm.ShowNotes = true;
        vm.Close();
        vm.Open([], [], CardPaper.A4, (_, _, _, _, _) => { });
        Assert.False(vm.ShowNotes);
        vm.Close();
    }

    /// <summary>The card with one note of <paramref name="text"/> after a short one: its following pages, and each page's
    /// fit on both papers.</summary>
    static void LongNoteFits(string text, Func<string, string> words)
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var doc = shell.Session!.Doc;
        Notes.Add(doc, "Short", Day);
        Notes.SetText(doc, Notes.List(doc)[^1].Id, "one line");
        Notes.Add(doc, "Diary", Day);
        Notes.SetText(doc, Notes.List(doc)[^1].Id, text);
        var card = shell.LoadCard(false, false, new CardPick { Notes = true })!;
        var more = CardPdf.MorePages(card);
        var pieces = more.SelectMany(p => p.Notes).ToList();
        string cont = Loc.F("CardExtra.Continued", "Diary");
        Assert.Equal(card.Notes!.Where(n => n.Title != "Diary"), pieces.Where(p => p.Title is not "Diary" && p.Title != cont));   // the others whole
        var diary = pieces.SkipWhile(p => p.Title != "Diary").TakeWhile(p => p.Title == "Diary" || p.Title == cont).ToList();
        Assert.Equal(diary.Count, pieces.Count(p => p.Title == "Diary" || p.Title == cont));   // its pieces one after another
        Assert.True(diary.Count >= 3, $"{diary.Count} pieces");
        Assert.Equal("Diary", diary[0].Title);
        Assert.All(diary.Skip(1), d => Assert.Equal(cont, d.Title));
        Assert.Equal(words(card.Notes!.Single(n => n.Title == "Diary").Text), string.Concat(diary.Select(d => words(d.Text))));   // nothing lost, nothing twice
        Assert.Equal(1 + more.Count, CardPdf.PageCount(card));
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var fits = CardPdf.PageFits(card, paper);
            var (w, h) = CardPapers.Points(paper);
            for (int i = 0; i < fits.Count; i++)
            {
                Assert.True(fits[i].Needed <= fits[i].Height + 0.01, $"{paper} page {i + 1}: needs {fits[i].Needed:0} of {fits[i].Height:0}");
                Assert.True(800 * h / w / fits[i].Height >= CardPdf.MinScale - 1e-9, $"{paper} page {i + 1} is drawn smaller than the smallest scale");
                // the notes' pages are drawn at the first page's size: never shrunk to make a note fit
                if (i > 0) Assert.Equal(fits[0].Height, fits[i].Height, 3);
            }
        }
    }

    [Fact]
    public void A_diary_length_note_carries_on_over_pages_at_full_size_on_both_papers()
    {
        var lines = Enumerable.Range(1, 400).Select(i => $"Day {i}: range at dawn, 10 shots over the chronograph, wind from the left, notes on seating depth and primer.");
        LongNoteFits(string.Join("\n", lines), t => string.Join(" ", t.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries)) + " ");
    }

    [Fact]
    public void A_long_unbroken_word_is_cut_between_characters_and_carries_on_on_both_papers()
    {
        string word = string.Concat(Enumerable.Range(0, 20000).Select(i => (char)('a' + i % 26)));
        LongNoteFits(word, t => t.Replace("\n", "").Replace(" ", ""));
    }

    [Fact]
    public async Task Print_on_a_load_with_notes_but_nothing_else_extra_asks_about_the_notes_first()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        shell.Canvas.Show(shell.Session!.RunNow());
        Notes.Add(shell.Session.Doc, "Range day", Day);
        Assert.Empty(CardExtras.ChargeChoices(shell.Session.Doc, shell.Units));
        Assert.Empty(CardExtras.GroupChoices(shell.Session.Doc));
        shell.Host = new NoHost();
        var work = shell.CardWork;
        await shell.PrintCardAsync();
        Assert.True(shell.CardExtra.IsOpen);   // the notes box is offered, as GMP's print dialog offers its notes
        Assert.True(shell.CardExtra.HasNotes);
        Assert.False(shell.CardExtra.ShowNotes);
        Assert.Same(work, shell.CardWork);   // nothing printed yet
        Assert.Equal(TestHome.PrintRoot, Ogive.Features.Card.CardPdf.TempRoot());   // A print would go to the tests' folder
        shell.CardExtra.Close();
    }

    sealed class NoHost : IShellHost
    {
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(LoadCardModel card, string path, CardPaper paper) => throw new InvalidOperationException("not in this test");
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }
}
