using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Grt.Core;
using Ogive.Core.Store;
using FindSearch = Ogive.Core.Find;

namespace Ogive.Features.Find;

/// <summary>One choice in a list (a file to look in, a tag, a colour): its id ("" = any) and the words shown.</summary>
public sealed record FindChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>One record found: what it is, which file it is in, its date, tags, colour (always with its word) and whether
/// it is archived.</summary>
public sealed partial class FindRow : ObservableObject
{
    public required FindHit Hit { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public required string Where { get; init; }
    public required string DateText { get; init; }
    public required string TagsText { get; init; }
    public required string Colour { get; init; }
    public required string ColourText { get; init; }
    public required bool Archived { get; init; }
    public bool HasDetail => Detail.Length > 0;
    public bool HasTags => TagsText.Length > 0;
    public bool HasColour => Colour.Length > 0;
    public bool IsRed => Colour == FindMarks.Red;
    public bool IsOrange => Colour == FindMarks.Orange;
    public bool IsYellow => Colour == FindMarks.Yellow;
    public bool IsGreen => Colour == FindMarks.Green;
    public bool IsBlue => Colour == FindMarks.Blue;
    public bool IsPurple => Colour == FindMarks.Purple;
    public string Spoken => string.Join(", ", new[] { Title, Where, DateText, ColourText, TagsText, Archived ? Loc.T("Find.ArchivedWord") : "" }.Where(s => s.Length > 0));
    [ObservableProperty] bool _on;
}

/// <summary>A month of the timeline and what is in it.</summary>
public sealed record FindMonth(string Title, IReadOnlyList<FindRow> Rows);

/// <summary>A saved filter in the list.</summary>
public sealed record FindSavedRow(string Id, string Name, string Spoken);

/// <summary>A tag on the chosen record (with its remove button).</summary>
public sealed record FindTagRow(string Tag, string RemoveSpoken);

/// <summary>Find. One search box over everything the user wrote (every side file and their GMP
/// loads, <see cref="FindSearch"/>), typo-tolerant in every language; the hits as a list or a timeline by month; tags and a
/// colour label on any record; archive in place of delete (a record is hidden, never removed, and comes back with Show
/// archived or Take out of the archive); and saved filters. Tags, colours, archive and saved filters are kept in find.json
/// (<see cref="FindMarks"/>), each change one undo step. The index is built away from the window when the sheet opens;
/// no other file is ever written, and no load advice is given.</summary>
public sealed partial class FindViewModel : ObservableObject
{
    /// <summary>The most hits listed (the count says how many there are).</summary>
    public const int Shown = 200;

    readonly RunGate _gate = new();
    SideBook<FindFile>? _book;
    FindIndex? _index;
    IReadOnlyList<FindHit> _hits = [];
    bool _quiet;

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load files the user keeps (the loads folder and recent loads); called away from the window.</summary>
    public Func<IReadOnlyList<string>> LoadPaths { get; set; } = () => [];
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>Opens a hit where it lives (the shell: the load and then its sheet).</summary>
    public Action<FindHit>? OpenHit { get; set; }
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Where the index is built (a test runs it in place).</summary>
    public Func<Func<FindIndex>, Task<FindIndex>> RunWork { get; set; } = work => Task.Run(work);

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _running;
    [ObservableProperty] string _query = "";
    [ObservableProperty] FindChoice? _sheet;
    [ObservableProperty] FindChoice? _tag;
    [ObservableProperty] FindChoice? _colour;
    [ObservableProperty] bool _withArchived;
    [ObservableProperty] string _from = "";
    [ObservableProperty] string _to = "";
    [ObservableProperty] bool _fromBad;
    [ObservableProperty] bool _toBad;
    [ObservableProperty] bool _timeline;
    [ObservableProperty] string _countText = "";
    [ObservableProperty] string _note = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelected), nameof(SelectedArchived), nameof(ArchiveText))] FindRow? _selected;
    [ObservableProperty] string _newTag = "";
    [ObservableProperty] string _filterName = "";
    [ObservableProperty] bool _hasRows;
    [ObservableProperty] bool _noRows;
    [ObservableProperty] bool _hasSaved;

    public ObservableCollection<FindChoice> Sheets { get; } = [];
    public ObservableCollection<FindChoice> Tags { get; } = [];
    public ObservableCollection<FindChoice> Colours { get; } = [];
    public ObservableCollection<FindRow> Rows { get; } = [];
    public ObservableCollection<FindMonth> Months { get; } = [];
    public ObservableCollection<FindSavedRow> Saved { get; } = [];
    public ObservableCollection<FindTagRow> SelectedTags { get; } = [];

    public bool HasFileNote => FileNote.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool CanEdit => !ReadOnly;
    public bool HasSelected => Selected != null;
    public bool SelectedArchived => Selected?.Archived == true;
    public string ArchiveText => Loc.T(SelectedArchived ? "Find.Unarchive" : "Find.Archive");
    public bool IsList => !Timeline;
    public string DatePlaceholder => EntryDates.Example(Loc.Culture);
    /// <summary>The index built (tests read it).</summary>
    public FindIndex? Index => _index;
    /// <summary>All the hits of the search, not only those listed (tests read them).</summary>
    public IReadOnlyList<FindHit> Hits => _hits;
    public FindFile? Data => _book?.Data;
    public string File => _book?.File ?? "";
    public bool HasDraft => false;   // every change is written at once

    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(HasNote));
    partial void OnTimelineChanged(bool value) => OnPropertyChanged(nameof(IsList));
    partial void OnQueryChanged(string value) => Refresh();
    partial void OnSheetChanged(FindChoice? value) => Refresh();
    partial void OnTagChanged(FindChoice? value) => Refresh();
    partial void OnColourChanged(FindChoice? value) => Refresh();
    partial void OnWithArchivedChanged(bool value) => Refresh();
    partial void OnFromChanged(string value) => Refresh();
    partial void OnToChanged(string value) => Refresh();
    partial void OnSelectedChanged(FindRow? oldValue, FindRow? newValue)
    {
        if (oldValue != null) oldValue.On = false;
        if (newValue != null) newValue.On = true;
        ShowSelectedTags();
    }

    // ── the files' names ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The sheet each side file belongs to (its title key); a file not listed shows its store name.</summary>
    public static readonly IReadOnlyDictionary<string, string> TitleKeys = new Dictionary<string, string>
    {
        ["ammo-labels"] = "Paper.Title", ["batch-recipes"] = "Batch.Title", ["brass-cases"] = "Cases.Title", ["brass-lots"] = "Brass.Title",
        ["bullets"] = "Bullets.Title", ["cast"] = "Cast.Title", ["checklists"] = "Checklists.Title", ["db-changes"] = "DbChange.Title", ["downrange"] = "Downrange.Title",
        ["equipment"] = "Equip.Title", ["explorer"] = "Explorer.Title", ["group-stats"] = "GroupStats.Title", ["handguns"] = "Handguns.Title",
        ["load-history"] = "YourData.Title", ["lots"] = "Lots.Title", ["manual-loads"] = "Manual.Title", ["matches"] = "Match.Title",
        ["optics"] = "Optics.Title", ["pressure-traces"] = "Traces.Title", ["range-days"] = "RangeDay.Title", ["range-hands"] = "RangeHands.Title",
        ["range-plans"] = "Plan.Title", ["range-waits"] = "RangeHands.Title", ["rifles"] = "Rifles.Title", ["spreads"] = "Spreads.Title",
        ["stock"] = "Stock.Title", ["string-conditions"] = "Weather.Title", ["string-days"] = "Spreads.Title", ["suppressors"] = "Suppressor.Title",
        ["typo-checks"] = "Typo.Title", ["weather-logs"] = "Weather.Title", ["workups"] = "Workup.Title", ["your-data"] = "YourData.Title",
        [FindSearch.LoadSheet] = "Find.Loads",
    };

    public static string SheetTitle(string sheet) =>
        TitleKeys.TryGetValue(sheet, out var key) ? Loc.T(key) : Loc.Has("Store.Kind." + sheet) ? Loc.T("Store.Kind." + sheet) : sheet;

    static string ColourTitle(string colour) => colour.Length == 0 ? "" : Loc.T("Find.Colour." + colour);

    // ── opening and closing ────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        if (_book == null)
        {
            _book = FindMarks.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        IsOpen = true;
        Relabel();
        _ = Build();
    }

    [RelayCommand]
    public void Close()
    {
        _gate.Stop();
        IsOpen = false;
        Running = false;
    }

    public void Relocalize()
    {
        if (!IsOpen) return;
        Relabel();
        Refresh();
    }

    public void SetUnits(UnitSet units) { }

    /// <summary>Reads everything again (a sheet may have changed a file since).</summary>
    [RelayCommand]
    public Task Reread() => Build();

    /// <summary>Builds the index away from the window; a late result after the sheet closed is dropped.</summary>
    public async Task Build()
    {
        if (!IsOpen) return;
        var store = Store();
        var paths = LoadPaths;
        var ticket = _gate.Start(null, "");
        var token = ticket.Token;
        Running = true;
        Note = Loc.T("Find.Reading");
        FindIndex? index = null;
        try { index = await RunWork(() => FindIndex.Build(store, paths(), token)); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("building the Find index", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, IsOpen, null, () => "");
        _gate.Done(ticket);
        if (owned) Running = false;
        if (!current) return;
        if (index == null) { Note = Loc.T("Find.Failed"); Say?.Invoke(Note); return; }
        _index = index;
        Note = index.Unread.Count == 0 ? "" : Loc.F("Find.Unread", string.Join(", ", index.Unread.Select(SheetTitle).Distinct()));
        Relabel();
        Refresh();
    }

    void Relabel()
    {
        _quiet = true;
        try
        {
            string sheet = Sheet?.Id ?? "", tag = Tag?.Id ?? "", colour = Colour?.Id ?? "";
            var present = _index?.Records.Select(r => r.Sheet).Distinct().ToList() ?? [];
            if (sheet.Length > 0 && !present.Contains(sheet)) present.Add(sheet);
            Fill(Sheets, [new("", Loc.T("Find.AllFiles")), .. present.Select(s => new FindChoice(s, SheetTitle(s))).OrderBy(c => c.Title, StringComparer.Create(Loc.Culture, true))]);
            var tags = (_book?.Data.Marks ?? []).SelectMany(m => m.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.Create(Loc.Culture, true)).ToList();
            if (tag.Length > 0 && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) tags.Insert(0, tag);
            Fill(Tags, [new("", Loc.T("Find.AnyTag")), .. tags.Select(t => new FindChoice(t, t))]);
            Fill(Colours, [new("", Loc.T("Find.AnyColour")), .. FindMarks.Colours.Select(c => new FindChoice(c, ColourTitle(c)))]);
            Sheet = Sheets.FirstOrDefault(c => c.Id == sheet) ?? Sheets[0];
            Tag = Tags.FirstOrDefault(c => string.Equals(c.Id, tag, StringComparison.OrdinalIgnoreCase)) ?? Tags[0];
            Colour = Colours.FirstOrDefault(c => c.Id == colour) ?? Colours[0];
            Fill(Saved, (_book?.Data.Filters ?? []).Select(f => new FindSavedRow(f.Id, f.Name, Loc.F("Find.ApplySpoken", f.Name))));
            HasSaved = Saved.Count > 0;
            OnPropertyChanged(nameof(ArchiveText));
            OnPropertyChanged(nameof(DatePlaceholder));
        }
        finally { _quiet = false; }
    }

    static void Fill<T>(ObservableCollection<T> list, IEnumerable<T> items)
    {
        list.Clear();
        foreach (var i in items) list.Add(i);
    }

    // ── the search ─────────────────────────────────────────────────────────────────────────────────────────────

    string? StoredDate(string typed, out bool bad)
    {
        bad = false;
        if (typed.Trim().Length == 0) return "";
        var s = EntryDates.Store(typed, Loc.Culture);
        bad = s == null;
        return s;
    }

    /// <summary>The filter as it is set now.</summary>
    public FindFilter CurrentFilter()
    {
        string from = StoredDate(From, out bool fromBad) ?? "", to = StoredDate(To, out bool toBad) ?? "";
        FromBad = fromBad;
        ToBad = toBad;
        return new FindFilter(Sheet is { Id.Length: > 0 } s ? [s.Id] : null, Tag?.Id, Colour?.Id, WithArchived, from, to);
    }

    /// <summary>Runs the search on the index and shows it (in place: the index is in memory).</summary>
    public void Refresh()
    {
        if (_quiet || !IsOpen) return;
        string? keep = Selected is { } sel ? sel.Hit.Sheet + "\n" + sel.Hit.Id : null;
        _hits = _index == null ? [] : FindSearch.Search(_index, Query, CurrentFilter(), _book?.Data, int.MaxValue);
        var marks = new Dictionary<(string, string), FindMark>();
        foreach (var m in _book?.Data.Marks ?? []) marks[(m.Sheet, m.Id)] = m;
        var rows = _hits.Take(Shown).Select(h => RowOf(h, marks.GetValueOrDefault((h.Sheet, h.Id)))).ToList();
        Fill(Rows, rows);
        Fill(Months, FindSearch.Timeline(rows.Select(r => r.Hit)).Select(g => new FindMonth(MonthTitle(g.Month),
            g.Hits.Select(h => rows.First(r => ReferenceEquals(r.Hit, h))).ToList())));
        HasRows = Rows.Count > 0;
        NoRows = !HasRows && _index != null;
        CountText = _hits.Count > Shown ? Loc.F("Find.CountShown", Format.Number(Shown, 0), Format.Number(_hits.Count, 0))
            : Loc.F("Find.Count", Format.Number(_hits.Count, 0));
        Selected = keep == null ? null : Rows.FirstOrDefault(r => r.Hit.Sheet + "\n" + r.Hit.Id == keep);
        CanUndo = _book?.CanUndo == true;
        CanRedo = _book?.CanRedo == true;
    }

    FindRow RowOf(FindHit h, FindMark? m) => new()
    {
        Hit = h,
        Title = h.Title.Length > 0 ? h.Title : Loc.T("Find.Untitled"),
        Detail = h.Detail,
        Where = SheetTitle(h.Sheet),
        DateText = h.Date.Length > 0 ? EntryDates.Show(h.Date, Loc.Culture) : "",
        TagsText = m == null ? "" : string.Join(", ", m.Tags),
        Colour = m?.Colour ?? "",
        ColourText = ColourTitle(m?.Colour ?? ""),
        Archived = m?.Archived == true,
    };

    static string MonthTitle(string month)
    {
        if (month.Length == 0) return Loc.T("Find.NoDate");
        if (EntryDates.Parse(month + "-01") is not { } d) return month;
        var f = Loc.Culture.DateTimeFormat;
        if (f.Calendar is not GregorianCalendar) return month;
        try { return d.ToString(f.YearMonthPattern, Loc.Culture); }
        catch (FormatException) { return month; }
    }

    [RelayCommand]
    public void Select(FindRow? row) => Selected = row;

    [RelayCommand]
    public void ShowList() => Timeline = false;

    [RelayCommand]
    public void ShowTimeline() => Timeline = true;

    [RelayCommand]
    public void ClearFilters()
    {
        _quiet = true;
        try
        {
            Query = ""; From = ""; To = ""; WithArchived = false;
            Sheet = Sheets.FirstOrDefault(); Tag = Tags.FirstOrDefault(); Colour = Colours.FirstOrDefault();
        }
        finally { _quiet = false; }
        Refresh();
    }

    /// <summary>Opens the chosen record where it lives.</summary>
    [RelayCommand]
    public void OpenSelected(FindRow? row = null)
    {
        if ((row ?? Selected ?? Rows.FirstOrDefault()) is not { } r) return;
        Close();
        OpenHit?.Invoke(r.Hit);
    }

    // ── tags, colours, archive ─────────────────────────────────────────────────────────────────────────────────

    bool Change(Action<FindFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Find.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Relabel();
        Refresh();
        return done;
    }

    static FindMark MarkFor(FindFile f, FindHit h)
    {
        if (FindMarks.MarkOf(f, h.Sheet, h.Id) is { } m) return m;
        m = new FindMark { Sheet = h.Sheet, Id = h.Id };
        f.Marks.Add(m);
        return m;
    }

    /// <summary>Archives the chosen record, or takes it out of the archive. Nothing is deleted: the record stays in its own
    /// file; archived, it is only hidden here until Show archived is on.</summary>
    [RelayCommand]
    public void ToggleArchive()
    {
        if (Selected is not { } r) return;
        bool archive = !r.Archived;
        string today = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        if (Change(f => { var m = MarkFor(f, r.Hit); m.Archived = archive; m.ArchivedOn = archive ? today : ""; }))
            Say?.Invoke(Loc.F(archive ? "Find.ArchivedSaid" : "Find.UnarchivedSaid", r.Title));
    }

    /// <summary>Puts a colour label on the chosen record ("" takes it off).</summary>
    [RelayCommand]
    public void SetColour(string? colour)
    {
        if (Selected is not { } r) return;
        string c = FindMarks.Colours.Contains(colour ?? "") ? colour! : "";
        if (Change(f => MarkFor(f, r.Hit).Colour = c))
            Say?.Invoke(c.Length > 0 ? Loc.F("Find.ColourSaid", ColourTitle(c), r.Title) : Loc.F("Find.NoColourSaid", r.Title));
    }

    [RelayCommand]
    public void AddTag()
    {
        string tag = FindMarks.CleanTag(NewTag);
        if (Selected is not { } r || tag.Length == 0) return;
        if (Change(f =>
        {
            var m = MarkFor(f, r.Hit);
            if (!m.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase) && m.Tags.Count < FindMarks.MaxTags) m.Tags.Add(tag);
        }))
        {
            NewTag = "";
            Say?.Invoke(Loc.F("Find.TagSaid", tag, r.Title));
        }
    }

    [RelayCommand]
    public void RemoveTag(FindTagRow? row)
    {
        if (Selected is not { } r || row == null) return;
        if (Change(f => MarkFor(f, r.Hit).Tags.RemoveAll(t => string.Equals(t, row.Tag, StringComparison.OrdinalIgnoreCase))))
            Say?.Invoke(Loc.F("Find.UntagSaid", row.Tag, r.Title));
    }

    void ShowSelectedTags()
    {
        var m = Selected == null || _book == null ? null : FindMarks.MarkOf(_book.Data, Selected.Hit.Sheet, Selected.Hit.Id);
        Fill(SelectedTags, (m?.Tags ?? []).Select(t => new FindTagRow(t, Loc.F("Find.RemoveTagSpoken", t))));
    }

    // ── saved filters ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Keeps the search as it is set now under a name (a name already kept is written over).</summary>
    [RelayCommand]
    public void SaveFilter()
    {
        string name = FilterName.Trim();
        if (name.Length == 0) return;
        var filter = CurrentFilter();
        if (FromBad || ToBad) return;
        if (Change(f =>
        {
            var s = f.Filters.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (s == null) { s = new SavedFilter { Id = FindMarks.NewId() }; f.Filters.Add(s); }
            s.Name = name; s.Query = Query; s.Sheets = filter.Sheets?.ToList() ?? []; s.Tag = filter.Tag ?? ""; s.Colour = filter.Colour ?? "";
            s.WithArchived = WithArchived; s.From = filter.From; s.To = filter.To;
        }))
        {
            FilterName = "";
            Say?.Invoke(Loc.F("Find.SavedSaid", name));
        }
    }

    [RelayCommand]
    public void ApplyFilter(FindSavedRow? row)
    {
        if (row == null || _book?.Data.Filters.FirstOrDefault(f => f.Id == row.Id) is not { } s) return;
        _quiet = true;
        try
        {
            Query = s.Query;
            WithArchived = s.WithArchived;
            From = s.From.Length > 0 ? EntryDates.Show(s.From, Loc.Culture) : "";
            To = s.To.Length > 0 ? EntryDates.Show(s.To, Loc.Culture) : "";
            string sheet = s.Sheets.FirstOrDefault() ?? "";
            if (sheet.Length > 0 && Sheets.All(c => c.Id != sheet)) Sheets.Add(new(sheet, SheetTitle(sheet)));
            Sheet = Sheets.FirstOrDefault(c => c.Id == sheet) ?? Sheets.FirstOrDefault();
            if (s.Tag.Length > 0 && Tags.All(c => !string.Equals(c.Id, s.Tag, StringComparison.OrdinalIgnoreCase))) Tags.Add(new(s.Tag, s.Tag));
            Tag = Tags.FirstOrDefault(c => string.Equals(c.Id, s.Tag, StringComparison.OrdinalIgnoreCase)) ?? Tags.FirstOrDefault();
            Colour = Colours.FirstOrDefault(c => c.Id == s.Colour) ?? Colours.FirstOrDefault();
        }
        finally { _quiet = false; }
        Refresh();
        Say?.Invoke(Loc.F("Find.AppliedSaid", s.Name, Format.Number(_hits.Count, 0)));
    }

    /// <summary>Takes a saved filter off the list (one undo step; no record is touched).</summary>
    [RelayCommand]
    public void RemoveFilter(FindSavedRow? row)
    {
        if (row == null) return;
        if (Change(f => f.Filters.RemoveAll(x => x.Id == row.Id)))
            Say?.Invoke(Loc.F("Find.RemovedSaid", row.Name));
    }

    // ── undo ───────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Find.NotWritten"), problem);
        Relabel();
        Refresh();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Find.NotWritten"), problem);
        Relabel();
        Refresh();
    }
}
