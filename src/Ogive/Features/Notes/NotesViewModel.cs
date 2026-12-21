using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Notes;

/// <summary>A note in the list: its title, the date written in the title when there is one, and the first line of its
/// text. A row is kept and updated in place while the note is there, so picking a note (or a write
/// as a box is left) does not swap the row's button for a new one under the keyboard focus or the pointer.</summary>
public sealed partial class NoteRow(long id) : ObservableObject
{
    public long Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken), nameof(HasDate))] string _dateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken), nameof(HasPreview))] string _preview = "";
    [ObservableProperty] bool _on;

    /// <summary>What a screen reader says for the row: the title (or "Untitled note"), then the date and first line.</summary>
    public string Spoken => string.Join(", ", new[] { Title, DateText, Preview }.Where(x => x.Length > 0));
    public bool HasDate => DateText.Length > 0;
    public bool HasPreview => Preview.Length > 0;
    public override string ToString() => Spoken;
}

/// <summary>The load's notebook sheet: the user's notes as GMP keeps them (note tabs, <see cref="Core.Notes"/>), listed in
/// tab order with the date in each title, added with today's date, edited, deleted and moved. A title or text is written
/// when its box is left, the note is changed, the sheet closes or the load is saved (one undo step each; GRT writes on
/// every key, which would make an undo step of each). GMP's own generated notes are not here.</summary>
public sealed partial class NotesViewModel : ObservableObject
{
    LoadSession? _session;
    long _selected;
    bool _showing;
    string _storedTitle = "", _storedText = "";

    /// <summary>Today, for the date of a note added (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }

    public ObservableCollection<NoteRow> Rows { get; } = [];
    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _hasNotes;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _canMoveUp;
    [ObservableProperty] bool _canMoveDown;
    /// <summary>The boxes' drafts: what is typed, not yet written.</summary>
    [ObservableProperty] string _titleText = "";
    [ObservableProperty] string _bodyText = "";

    public bool NoNotes => !HasNotes;
    partial void OnTitleTextChanged(string value) { if (!_showing) { OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo)); } }
    partial void OnBodyTextChanged(string value) { if (!_showing) { OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(CanRedo)); } }
    partial void OnHasNotesChanged(bool value) => OnPropertyChanged(nameof(NoNotes));

    public long SelectedId => _selected;

    public void Open(LoadSession session)
    {
        if (!ReferenceEquals(session, _session))
        {
            if (_session != null) _session.InputsChanged -= OnInputsChanged;
            _session = session;
            _session.InputsChanged += OnInputsChanged;
            _selected = 0;
        }
        Reload();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        Commit();
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _session = null;
        IsOpen = false;
        Rows.Clear();
        (TitleText, BodyText) = ("", "");
    }

    // an undo or redo (or any change from elsewhere) while the sheet is open: show the notes as they are now
    void OnInputsChanged(string section, string name)
    {
        if (IsOpen && !_showing && section is "" or "appendix") Reload();
    }

    /// <summary>A title or text is typed and not yet written (the quit check asks about it). A
    /// Return typed on Windows (CRLF) counts as the line break the note has.</summary>
    public bool HasDraft => _session != null && _selected != 0 && HasSelected
        && (TitleText != _storedTitle || Lines(BodyText) != _storedText);

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes a title or text typed and not yet written, as one undo step (both together when both changed); the
    /// sheet calls it as a box is left.</summary>
    public void Commit()
    {
        if (!HasDraft || _session is not { } s) return;
        bool title = TitleText != _storedTitle, text = Lines(BodyText) != _storedText;
        string t = TitleText, b = Lines(BodyText);
        WriteAs(() =>
        {
            using var step = s.UndoStep();   // One edit, one step
            return (!title || Core.Notes.SetTitle(s.Doc, _selected, t)) & (!text || Core.Notes.SetText(s.Doc, _selected, b));
        }, keepDraft: true);
    }

    /// <summary>Raised after the list was read again, so the view can put the keyboard focus back on the chosen note when
    /// the control that had it went away (a row taken out, Move up at the top).</summary>
    public event Action? Reloaded;

    // our own write comes back through InputsChanged, which is ignored: the list is read again once, after it
    void WriteAs(Func<bool> write, bool keepDraft = false)
    {
        bool done = false;
        _showing = true;
        try { done = write(); }
        catch (InvalidOperationException) { }   // the document is locked
        finally { _showing = false; }
        // A write that was refused keeps what was typed in the boxes
        string title = TitleText, body = BodyText;
        Reload();
        if (!done)
        {
            if (keepDraft && HasSelected) (TitleText, BodyText) = (title, body);
            Say?.Invoke(Loc.T("Notes.NotWritten"));
        }
    }

    /// <summary>Reads the notes again and shows the one chosen (or the first, or none). Rows still there are updated in
    /// place, in the new order; only notes added or taken out add or remove a row.</summary>
    void Reload()
    {
        if (_session is not { } s) return;
        var list = Core.Notes.List(s.Doc);
        if (list.All(n => n.Id != _selected)) _selected = list.Count > 0 ? list[0].Id : 0;
        _showing = true;
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (list.All(n => n.Id != Rows[i].Id)) Rows.RemoveAt(i);
        for (int i = 0; i < list.Count; i++)
        {
            var n = list[i];
            int at = IndexOfRow(n.Id);
            NoteRow row;
            if (at < 0) Rows.Insert(i, row = new NoteRow(n.Id));
            else { row = Rows[at]; if (at != i) Rows.Move(at, i); }
            row.Title = n.Title.Trim().Length > 0 ? n.Title : Loc.T("Notes.Untitled");
            row.DateText = n.Date is { } d ? d.ToString("d", Loc.Culture) : "";
            row.Preview = FirstLine(n.Text);
            row.On = n.Id == _selected;
        }
        HasNotes = list.Count > 0;
        int sel = list.ToList().FindIndex(n => n.Id == _selected);
        HasSelected = sel >= 0;
        CanMoveUp = sel > 0;
        CanMoveDown = sel >= 0 && sel < list.Count - 1;
        (_storedTitle, _storedText) = sel >= 0 ? (list[sel].Title, list[sel].Text) : ("", "");
        (TitleText, BodyText) = (_storedTitle, _storedText);
        _showing = false;
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        Reloaded?.Invoke();
    }

    int IndexOfRow(long id)
    {
        for (int i = 0; i < Rows.Count; i++) if (Rows[i].Id == id) return i;
        return -1;
    }

    static string FirstLine(string text) =>
        text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) is { } line ? (line.Length > 80 ? line[..80] + "…" : line) : "";

    [RelayCommand]
    void Select(NoteRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    [RelayCommand]
    void Add()
    {
        if (_session is not { } s) return;
        Commit();
        long id = -1;
        _showing = true;
        try { id = Core.Notes.Add(s.Doc, null, Today()); }
        catch (InvalidOperationException) { }
        finally { _showing = false; }
        if (id < 0) { Say?.Invoke(Loc.T("Notes.NotWritten")); return; }
        _selected = id;
        Reload();
    }

    [RelayCommand]
    void Delete()
    {
        if (_session is not { } s || !HasSelected) return;
        WriteAs(() => Core.Notes.Delete(s.Doc, _selected));
    }

    /// <summary>The load's undo, from inside the sheet (the window's Undo is shut while a sheet holds the load,
    /// so Delete's "Undo brings it back" is kept here). A typed draft is written first, so Undo takes it back as one step.</summary>
    public bool CanUndo => _session?.CanUndo == true || HasDraft;
    public bool CanRedo => _session?.CanRedo == true && !HasDraft;

    [RelayCommand] public void Undo() => Step(redo: false);
    [RelayCommand] public void Redo() => Step(redo: true);

    void Step(bool redo)
    {
        if (_session is not { } s) return;
        Commit();
        var before = Core.Notes.List(s.Doc).Select(n => n.Id).ToHashSet();
        _showing = true;
        try { if (redo) s.Redo(); else s.Undo(); }
        catch (InvalidOperationException) { }   // the document is locked
        finally { _showing = false; }
        // a note the step brought back (a delete undone) is the one shown
        if (Core.Notes.List(s.Doc).FirstOrDefault(n => !before.Contains(n.Id)) is { } back) _selected = back.Id;
        Reload();
    }

    [RelayCommand] void MoveUp() => Move(false);
    [RelayCommand] void MoveDown() => Move(true);

    void Move(bool down)
    {
        if (_session is not { } s || !HasSelected) return;
        Commit();
        WriteAs(() => Core.Notes.Move(s.Doc, _selected, down));
    }
}
