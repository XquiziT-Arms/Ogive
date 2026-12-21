using System.Text.RegularExpressions;
using Grt.Core;

namespace Ogive.Core;

/// <summary>One of the user's notes in a load: GMP's note tab (its title and text, the tab's hidden ID kept through edits
/// and undo). <see cref="Place"/> is the note's place in the load's whole tab row (index order), which GMP's
/// <see cref="LoadDocument.MoveAppendixTab"/> counts in. The text has "\n" line breaks (the file has CRLF).</summary>
public sealed record NoteItem(long Id, int Place, string Title, string Text)
{
    static readonly Regex DatePart = new(@"(?<!\d)(\d{4})-(\d{2})-(\d{2})(?!\d)", RegexOptions.CultureInvariant);

    /// <summary>The date written in the title (GMP's note has no date field of its own; Ogive puts today's date in the
    /// title of a note it adds), or null when the title has none.</summary>
    public DateOnly? Date =>
        DatePart.Match(Title) is { Success: true } m
        && DateOnly.TryParseExact(m.Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d : null;
}

/// <summary>A load's notebook, kept where GMP keeps notes: note tabs in the load's &lt;appendix&gt;, read with GMP's
/// <see cref="LoadAppendix"/> and changed with GMP's <see cref="NoteEdit"/> and <see cref="LoadDocument"/> calls, each one
/// undo step. Nothing is written that GMP does not write. Not listed, and never touched: GMP's own generated "GMP fields"
/// note (GMP takes it out when it opens a file and writes it again when it saves, so it is never in the document), and a
/// report template (a custom report, not a note).</summary>
public static class Notes
{
    /// <summary>The notes in tab order, as GMP's tab row shows them.</summary>
    public static IReadOnlyList<NoteItem> List(LoadDocument doc)
    {
        var tabs = LoadAppendix.Read(doc);
        var list = new List<NoteItem>();
        for (int i = 0; i < tabs.Count; i++)
            if (tabs[i] is NoteTab { ReportTemplate: false } n)
                list.Add(new(n.Id, i, TitleOf(n), NoteText(n.Text)));
        return list;
    }

    // GMP's reader gives a note with an empty title its element's name, "note"; that is shown as
    // no title (a note the user titled "note" in lower case reads the same way, so it shows as untitled too)
    static string TitleOf(NoteTab n) => n.Title == "note" ? "" : n.Title;

    static string NoteText(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>The title of a note added today: GMP's "Note" (in the user's language) and the date, ISO.</summary>
    public static string NewTitle(DateOnly today) =>
        Loc.T("Notes.NewTitle") + " " + today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Adds a note at the end, as one undo step, with <paramref name="title"/> (today's date when null); returns
    /// its ID, or -1 when the document is locked.</summary>
    public static long Add(LoadDocument doc, string? title = null, DateOnly? today = null)
    {
        if (doc.Locked) return -1;
        return doc.AddAppendixTab(NoteEdit.SetTitle(NoteEdit.NewTab(), title ?? NewTitle(today ?? DateOnly.FromDateTime(DateTime.Now))));
    }

    static bool Edit(LoadDocument doc, long id, Action<int, System.Xml.Linq.XElement> write)
    {
        if (doc.Locked || LoadAppendix.Find(doc, id) is not { } live || LoadAppendix.Parse(live.Tab) is not NoteTab { ReportTemplate: false }) return false;
        write(live.Position, live.Tab);
        return true;
    }

    /// <summary>The note's title, one undo step (the same title writes nothing). False when the note is gone.</summary>
    public static bool SetTitle(LoadDocument doc, long id, string title) =>
        Edit(doc, id, (p, tab) => doc.SetAppendixTab(p, NoteEdit.SetTitle(tab, title)));   // Find's copy (N14: no second snapshot)

    /// <summary>The note's text, one undo step, with the line breaks GMP saves (CRLF).</summary>
    public static bool SetText(LoadDocument doc, long id, string text) =>
        Edit(doc, id, (p, _) => doc.SetNoteText(p, NoteEdit.FileText(text)));

    /// <summary>Takes the note out, one undo step (Undo puts it back in its place).</summary>
    public static bool Delete(LoadDocument doc, long id) => Edit(doc, id, (p, _) => doc.RemoveAppendixTab(p));

    /// <summary>Moves the note one place earlier (<paramref name="down"/> false) or later among the notes, one undo step.
    /// GMP renumbers every tab's index when a tab moves, and so does this; the other tabs keep their order. False when
    /// the note is gone or already at that end.</summary>
    public static bool Move(LoadDocument doc, long id, bool down)
    {
        if (doc.Locked) return false;
        var list = List(doc);
        int at = list.ToList().FindIndex(n => n.Id == id), to = at + (down ? 1 : -1);
        if (at < 0 || to < 0 || to >= list.Count) return false;
        doc.MoveAppendixTab(list[at].Place, list[to].Place);
        return true;
    }
}
