using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using CL = Ogive.Core.Store.Checklists;

namespace Ogive.Features.Checklists;

/// <summary>A list or a run in the sheet's left column, kept and updated in place while it is there.</summary>
public sealed partial class ChecklistRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A line of the chosen list, its text a draft in its box until the box is left.</summary>
public sealed partial class StepRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    /// <summary>The text as written in the side file (the draft is <see cref="Text"/>).</summary>
    public string Stored { get; set; } = "";
    [ObservableProperty] string _text = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsHeading), nameof(IsPowder), nameof(IsStep))] string _kind = ChecklistStep.Step;
    [ObservableProperty] string _spoken = "";
    [ObservableProperty] bool _canUp;
    [ObservableProperty] bool _canDown;
    public bool IsHeading => Kind == ChecklistStep.Heading;
    public bool IsPowder => Kind == ChecklistStep.Powder;
    public bool IsStep => Kind != ChecklistStep.Heading;
    public override string ToString() => Spoken;
}

/// <summary>A line of the chosen run: a heading, or a step to tick. Ticking it writes at once (one undo step).</summary>
public sealed partial class RunStepRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    internal bool Filling;
    internal Action<RunStepRow>? Toggled;
    [ObservableProperty] string _text = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsHeading), nameof(IsTickable), nameof(IsPowder))] string _kind = ChecklistStep.Step;
    [ObservableProperty] bool _done;
    [ObservableProperty] string _powderText = "";
    public bool IsHeading => Kind == ChecklistStep.Heading;
    public bool IsTickable => Kind != ChecklistStep.Heading;
    public bool IsPowder => Kind == ChecklistStep.Powder;
    partial void OnDoneChanged(bool value) { if (!Filling) Toggled?.Invoke(this); }
    public override string ToString() => Text;
}

/// <summary>The Checklists sheet. The user's own step lists for a loading session (case prep, priming, charging,
/// seating, final check) and for a range day (packing, chronograph set-up), with a powder-on-bench check step; two
/// starter lists in Ogive's own words to change as the user likes. A list is run for a batch: the run keeps the date, the
/// batch, the load and its own copy of the steps, ticked on screen or printed blank to tick by hand (a vector PDF, A4 or
/// Letter, as the test plan). Everything lives in checklists.json through the side-file store (<see cref="Checklists"/>);
/// every change is one step of the sheet's own undo and is written at once. Reminders only: an unticked step never stops,
/// warns or asks anything, and closing or quitting never waits on a tick.</summary>
public sealed partial class ChecklistsViewModel : ObservableObject
{
    SideBook<ChecklistFile>? _book;
    string _list = "", _run = "";
    LoadSession? _session;
    (string Name, string Date, string Batch, string Powder, string Notes) _stored = ("", "", "", "", "");
    long _drawn;
    CancellationTokenSource? _cancel;
    bool _filling;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new list's and run's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks where to save the PDF: the dialog's title and the suggested file name.</summary>
    public Func<string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The paper was chosen (the shell keeps it with the card's).</summary>
    public Action<CardPaper>? PaperChosen { get; set; }
    /// <summary>Where a preview page drawn off the UI thread comes back (tests: run in place).</summary>
    public Action<Action> Post { get; set; } = UiJobs.Post;
    /// <summary>The newest preview page being drawn (tests wait on it).</summary>
    public Task Previewing { get; private set; } = Task.CompletedTask;
    /// <summary>The PDF save or print last started (quitting and the tests wait on it).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;
    /// <summary>The preview's width in pixels: twice the width it is shown at.</summary>
    public const int PreviewPixels = 2 * 220;

    public ObservableCollection<ChecklistRow> Lists { get; } = [];
    public ObservableCollection<ChecklistRow> Runs { get; } = [];
    public ObservableCollection<StepRow> Steps { get; } = [];
    public ObservableCollection<RunStepRow> RunSteps { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLists), nameof(ListsShown), nameof(RunsShown), nameof(ListShown), nameof(RunShown), nameof(NoListsShown), nameof(NoRunsShown))] bool _showRuns;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoListsShown), nameof(ListsShown))] bool _hasLists;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoRunsShown), nameof(RunsShown))] bool _hasRuns;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ListShown))] bool _hasList;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RunShown))] bool _hasRun;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the chosen list
    [ObservableProperty] string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRange))] bool _isLoading = true;
    [ObservableProperty] string _stepCountText = "";

    // the chosen run (its boxes are drafts until left)
    [ObservableProperty] string _runTitle = "";
    [ObservableProperty] string _runDate = "";
    [ObservableProperty] string _batch = "";
    [ObservableProperty] string _powder = "";
    [ObservableProperty] string _notes = "";
    [ObservableProperty] string _runLoadText = "";
    [ObservableProperty] string _doneText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPowderNote))] string _powderNote = "";
    [ObservableProperty] bool _hasPowderStep;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4), nameof(PreviewHeight))] bool _isLetter;
    [ObservableProperty] byte[]? _pagePicture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoOn))] int _page;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanPage), nameof(CanGoBack), nameof(CanGoOn), nameof(HasPreview))] int _pageCount;

    public bool ShowLists => !ShowRuns;
    public bool ListsShown => ShowLists && HasLists;
    public bool RunsShown => ShowRuns && HasRuns;
    public bool NoListsShown => ShowLists && !HasLists;
    public bool NoRunsShown => ShowRuns && !HasRuns;
    public bool ListShown => ShowLists && HasList;
    public bool RunShown => ShowRuns && HasRun;
    public bool CanEdit => !ReadOnly;
    public bool IsRange => !IsLoading;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasPowderNote => PowderNote.Length > 0;
    public bool IsA4 => !IsLetter;
    public bool HasPreview => PageCount > 0;
    public bool CanPage => PageCount > 1;
    public bool CanGoBack => Page > 0;
    public bool CanGoOn => Page < PageCount - 1;
    public string PageText => PageCount > 0 ? Loc.F("Sturdy.PageOf", Page + 1, PageCount) : "";
    public double PreviewHeight { get { var (w, h) = CardPapers.Points(Paper); return Math.Round(220 * h / w) + 2; } }
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public string DateHint => Loc.F("Brass.DateHint", EntryDates.Example(Loc.Culture));
    public string SelectedListId => _list;
    public string SelectedRunId => _run;
    public string File => _book?.File ?? "";

    /// <summary>The data as it is now (tests).</summary>
    public ChecklistFile? Data => _book?.Data;
    public Checklist? SelectedList => _book is { } b ? CL.FindList(b.Data, _list) : null;
    public ChecklistRun? SelectedRun => _book is { } b ? CL.FindRun(b.Data, _run) : null;

    /// <summary>Opens on the lists (the first chosen). <paramref name="session"/>: the open load, which a new run is
    /// linked to when it is saved; a run can be made with no load at all.</summary>
    public void Open(LoadSession? session, CardPaper paper)
    {
        _session = session;
        IsLetter = paper == CardPaper.Letter;
        _book ??= OpenBook();
        SayNotice();
        IsOpen = true;
        Page = 0;
        ShowRuns = false;
        Reload();
    }

    /// <summary>Opens on the runs, the newest chosen.</summary>
    public void OpenRuns(LoadSession? session, CardPaper paper)
    {
        Open(session, paper);
        ShowRunsTab();
    }

    /// <summary>Writes what was typed and closes. Nothing here can keep the sheet open: no box is refused, and a step left
    /// unticked is only a reminder. A write that was refused was already said.</summary>
    [RelayCommand]
    public void Close()
    {
        Commit();
        IsOpen = false;
        ++_drawn;   // a page still being drawn is dropped
        _cancel?.Cancel();
        (PagePicture, PageCount, Page) = (null, 0, 0);
        _session = null;
    }

    /// <summary>The language changed: texts made here are made again (the user's own words are left as they are).</summary>
    public void Relocalize()
    {
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(DateHint));
        if (IsOpen) Reload();
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it, as for every side sheet).</summary>
    public bool HasDraft => IsOpen && (ListShown && (Name != _stored.Name || Steps.Any(s => s.Text != s.Stored))
        || RunShown && (RunDate, Batch, Powder, Notes) != (_stored.Date, _stored.Batch, _stored.Powder, _stored.Notes));

    /// <summary>Writes what was typed in the boxes as one undo step; the sheet calls it as a box is left. Every box reads:
    /// a date that is not one is kept as typed. True when written or nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        if (ListShown)
        {
            string id = _list, name = Name;
            var texts = Steps.Where(s => s.Text != s.Stored).ToDictionary(s => s.Id, s => s.Text);
            return Change(f =>
            {
                if (CL.FindList(f, id) is not { } l) return;
                l.Name = name;
                foreach (var s in l.Steps) if (texts.TryGetValue(s.Id, out var t)) s.Text = t;
            });
        }
        else
        {
            string id = _run, batch = Batch.Trim(), powder = Powder.Trim(), notes = Notes;
            string date = RunDate.Trim();
            date = EntryDates.Store(date, Loc.Culture) ?? date;
            return Change(f =>
            {
                if (CL.FindRun(f, id) is not { } r) return;
                (r.Date, r.Batch, r.Powder, r.Notes) = (date, batch, powder, notes);
            });
        }
    }

    bool Change(Action<ChecklistFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Checklists.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    static void Sync<TRow>(ObservableCollection<TRow> rows, IReadOnlyList<string> ids, Func<string, TRow> make, Func<TRow, string> idOf)
    {
        for (int i = rows.Count - 1; i >= 0; i--)
            if (!ids.Contains(idOf(rows[i]))) rows.RemoveAt(i);
        for (int i = 0; i < ids.Count; i++)
        {
            int at = -1;
            for (int j = 0; j < rows.Count; j++) if (idOf(rows[j]) == ids[i]) { at = j; break; }
            if (at < 0) rows.Insert(i, make(ids[i]));
            else if (at != i) rows.Move(at, i);
        }
    }

    void Reload()
    {
        if (_book is not { } book) return;
        _filling = true;
        try
        {
            HasLoad = _session != null && LoadLinks.For(_session) != null;
            var f = book.Data;

            // the lists, in the order made
            if (f.Lists.All(l => l.Id != _list)) _list = f.Lists.Count > 0 ? f.Lists[0].Id : "";
            Sync(Lists, f.Lists.Select(l => l.Id).ToList(), id => new ChecklistRow(id), r => r.Id);
            foreach (var row in Lists)
            {
                var l = f.Lists.First(x => x.Id == row.Id);
                row.Title = TitleOf(l);
                row.Detail = string.Join(" · ", KindName(l.Kind), Loc.F("Checklists.StepCount", l.Steps.Count(s => s.Kind != ChecklistStep.Heading)));
                row.On = l.Id == _list;
            }
            HasLists = f.Lists.Count > 0;

            // the runs, newest first
            var runs = RunsNewestFirst(f);
            if (runs.All(r => r.Id != _run)) _run = runs.Count > 0 ? runs[0].Id : "";
            Sync(Runs, runs.Select(r => r.Id).ToList(), id => new ChecklistRow(id), r => r.Id);
            foreach (var row in Runs)
            {
                var r = runs.First(x => x.Id == row.Id);
                row.Title = RunName(r);
                row.Detail = string.Join(" · ", new[] { EntryDates.Show(r.Date, Loc.Culture), r.Batch, Loc.F("Checklists.Ticked", CL.Ticked(r), CL.Tickable(r)) }
                    .Where(x => x.Trim().Length > 0));
                row.On = r.Id == _run;
            }
            HasRuns = runs.Count > 0;

            FillList(CL.FindList(f, _list));
            FillRun(CL.FindRun(f, _run));
            CanUndo = book.CanUndo;
            CanRedo = book.CanRedo;
        }
        finally { _filling = false; }
        OnPropertyChanged(nameof(HasDraft));
        Preview();
        Reloaded?.Invoke();
    }

    static List<ChecklistRun> RunsNewestFirst(ChecklistFile f) =>
        f.Runs.Select((r, i) => (r, i)).OrderByDescending(x => EntryDates.Parse(x.r.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.r).ToList();

    void FillList(Checklist? l)
    {
        HasList = l != null;
        _stored.Name = l?.Name ?? "";
        Name = _stored.Name;
        IsLoading = l?.Kind != Checklist.Range;
        var steps = l?.Steps ?? [];
        Sync(Steps, steps.Select(s => s.Id).ToList(), id => new StepRow(id), r => r.Id);
        int n = 0;
        for (int i = 0; i < Steps.Count; i++)
        {
            var s = steps[i];
            var row = Steps[i];
            row.Kind = s.Kind;
            row.Stored = s.Text;
            row.Text = s.Text;
            row.Spoken = s.Kind == ChecklistStep.Heading ? Loc.T("Checklists.HeadingName") : Loc.F("Checklists.StepName", ++n);
            row.CanUp = i > 0;
            row.CanDown = i < Steps.Count - 1;
        }
        StepCountText = l == null ? "" : Loc.F("Checklists.StepCount", n);
    }

    void FillRun(ChecklistRun? r)
    {
        HasRun = r != null;
        _stored.Date = r != null ? EntryDates.Show(r.Date, Loc.Culture) : "";
        _stored.Batch = r?.Batch ?? "";
        _stored.Powder = r?.Powder ?? "";
        _stored.Notes = r?.Notes ?? "";
        (RunDate, Batch, Powder, Notes) = (_stored.Date, _stored.Batch, _stored.Powder, _stored.Notes);
        RunTitle = r != null ? RunName(r) + " · " + KindName(r.Kind) : "";
        RunLoadText = r == null ? "" : r.Load.Path.Length == 0 ? Loc.T("Checklists.NoRunLoad") : Loc.F("Checklists.RunLoad", LoadName(r.Load));
        DoneText = r == null ? "" : Loc.F("Checklists.TickedLong", CL.Ticked(r), CL.Tickable(r));
        HasPowderStep = r?.Steps.Any(s => s.Kind == ChecklistStep.Powder) == true;
        // a reminder only: the load's powder is not the one typed as on the bench
        PowderNote = r != null && HasPowderStep && r.Load.Powder.Trim().Length > 0 && r.Powder.Trim().Length > 0
                     && !string.Equals(r.Load.Powder.Trim(), r.Powder.Trim(), StringComparison.CurrentCultureIgnoreCase)
            ? Loc.F("Checklists.PowderDiffers", r.Load.Powder.Trim()) : "";
        var steps = r?.Steps ?? [];
        Sync(RunSteps, steps.Select(s => s.Id).ToList(), id => new RunStepRow(id) { Toggled = Toggle }, x => x.Id);
        for (int i = 0; i < RunSteps.Count; i++)
        {
            var s = steps[i];
            var row = RunSteps[i];
            row.Filling = true;
            row.Kind = s.Kind;
            row.Text = s.Text.Trim().Length > 0 ? s.Text : Loc.T("Checklists.EmptyStep");
            row.Done = s.Done;
            row.PowderText = s.Kind == ChecklistStep.Powder
                ? Loc.F("Checklists.PowderOnBench", r!.Powder.Trim().Length > 0 ? r.Powder.Trim() : Loc.T("Checklists.PowderNotTyped")) : "";
            row.Filling = false;
        }
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;
    /// <summary>A step was added: the view puts the keys in its box.</summary>
    public event Action<string>? StepAdded;

    static string TitleOf(Checklist l) => l.Name.Trim().Length > 0 ? l.Name : Loc.T("Checklists.Unnamed");
    static string RunName(ChecklistRun r) => r.ListName.Trim().Length > 0 ? r.ListName : Loc.T("Checklists.Unnamed");
    static string KindName(string kind) => Loc.T(kind == Checklist.Range ? "Checklists.KindRange" : "Checklists.KindLoading");
    static string LoadName(LoadLink l) =>
        string.Join(" · ", new[] { l.FileName, l.Caliber }.Where(x => x.Trim().Length > 0)) is { Length: > 0 } s ? s : System.IO.Path.GetFileNameWithoutExtension(l.Path);

    string TodayStored() => EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));

    // ── the printed sheet ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What prints: the chosen run with its ticks when Runs is shown, else the chosen list blank to tick by
    /// hand; null when nothing is chosen.</summary>
    public ChecklistSheet? Sheet()
    {
        string date = Loc.T("Checklists.Pdf.Date"), batch = Loc.T("Checklists.Pdf.Batch"), load = Loc.T("Checklists.Pdf.Load");
        string note = Loc.T("Checklists.Pdf.Note");
        if (ShowRuns)
        {
            if (SelectedRun is not { } r) return null;
            var rows = r.Steps.Select(s => new ChecklistSheetRow(s.Text, s.Kind, s.Done, s.Kind == ChecklistStep.Powder ? r.Powder.Trim() : "")).ToList();
            if (r.Notes.Trim().Length > 0) rows.Add(new(r.Notes.Trim(), ChecklistSheetRow.Notes));
            string shownDate = EntryDates.Show(r.Date, Loc.Culture);
            return new(RunName(r), KindName(r.Kind) + " · " + Loc.F("Checklists.TickedLong", CL.Ticked(r), CL.Tickable(r)),
                [(date, shownDate), (batch, r.Batch), (load, r.Load.Path.Length > 0 ? LoadName(r.Load) : "")], note,
                string.Join(" · ", new[] { RunName(r), shownDate, r.Batch }.Where(x => x.Trim().Length > 0)), rows);
        }
        if (SelectedList is not { } l) return null;
        return new(TitleOf(l), KindName(l.Kind), [(date, ""), (batch, ""), (load, "")], note,
            string.Join(" · ", TitleOf(l), KindName(l.Kind)), l.Steps.Select(s => new ChecklistSheetRow(s.Text, s.Kind)).ToList());
    }

    /// <summary>Draws the page shown, as the PDF will have it, off the UI thread; a page that comes back after the sheet
    /// closed or changed is dropped.</summary>
    void Preview()
    {
        if (!IsOpen) return;
        long mine = ++_drawn;
        _cancel?.Cancel();
        if (Sheet() is not { Rows.Count: > 0 } sheet) { (PagePicture, PageCount, Page) = (null, 0, 0); return; }
        var paper = Paper;
        int count = ChecklistPdf.PageCount(sheet, paper);
        PageCount = count;
        if (Page > count - 1) Page = count - 1;
        int page = Page;
        var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        Previewing = Task.Run(() =>
        {
            byte[]? png;
            try { png = ChecklistPdf.PagePng(sheet, paper, page, PreviewPixels, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError($"Ogive checklist preview failed: {e}");
                png = null;
            }
            Post(() => { if (mine == _drawn && IsOpen) PagePicture = png; });
        });
    }

    partial void OnIsLetterChanged(bool value) { if (IsOpen) Preview(); }

    [RelayCommand] void PreviousPage() { if (Page > 0) { Page--; Preview(); } }
    [RelayCommand] void NextPage() { if (Page < PageCount - 1) { Page++; Preview(); } }

    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    // ── lists ────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ShowListsTab()
    {
        if (!ShowRuns) return;
        Commit();
        ShowRuns = false;
        Page = 0;
        Reload();
    }

    [RelayCommand]
    public void ShowRunsTab()
    {
        if (ShowRuns) return;
        Commit();
        ShowRuns = true;
        Page = 0;
        Reload();
    }

    [RelayCommand]
    void SelectList(ChecklistRow row)
    {
        if (row.Id == _list) return;
        Commit();
        _list = row.Id;
        Page = 0;
        Reload();
    }

    [RelayCommand]
    void SelectRun(ChecklistRow row)
    {
        if (row.Id == _run) return;
        Commit();
        _run = row.Id;
        Page = 0;
        Reload();
    }

    bool AddList(Checklist l, string said)
    {
        if (ReadOnly || _book == null) return false;
        Commit();
        if (_book.Data.Lists.Count >= CL.MaxLists) { Say?.Invoke(Loc.T("Checklists.TooMany")); return false; }
        if (!Change(f => f.Lists.Add(l))) return false;
        _list = l.Id;
        ShowRuns = false;
        Page = 0;
        Reload();
        Say?.Invoke(said);
        return true;
    }

    /// <summary>A new list of the user's own: one empty step to type.</summary>
    [RelayCommand]
    public void NewList()
    {
        var l = new Checklist { Id = CL.NewId(), Name = Loc.T("Checklists.NewName"), Created = TodayStored(), Steps = [CL.NewStep("")] };
        if (AddList(l, Loc.T("Checklists.Added"))) StepAdded?.Invoke(l.Steps[0].Id);
    }

    /// <summary>A copy of the loading-session starter, in the language's words, for the user to change.</summary>
    [RelayCommand]
    public void AddLoadingStarter() => AddList(CL.StarterLoading(TodayStored(), Loc.T), Loc.T("Checklists.StarterAdded"));

    /// <summary>A copy of the range-day starter.</summary>
    [RelayCommand]
    public void AddRangeStarter() => AddList(CL.StarterRange(TodayStored(), Loc.T), Loc.T("Checklists.StarterAdded"));

    [RelayCommand]
    public void DeleteList()
    {
        if (!HasList) return;
        string id = _list;
        if (Change(f => f.Lists.RemoveAll(l => l.Id == id))) Say?.Invoke(Loc.T("Checklists.ListDeleted"));
    }

    [RelayCommand] public void UseLoadingKind() => SetKind(Checklist.Loading);
    [RelayCommand] public void UseRangeKind() => SetKind(Checklist.Range);

    void SetKind(string kind)
    {
        if (!HasList || SelectedList?.Kind == kind) return;
        Commit();
        string id = _list;
        Change(f => { if (CL.FindList(f, id) is { } l) l.Kind = kind; });
    }

    [RelayCommand] public void AddStep() => Add(ChecklistStep.Step, "");
    [RelayCommand] public void AddHeading() => Add(ChecklistStep.Heading, "");
    /// <summary>The powder-on-bench check: a step that also shows (and prints) the run's powder, so only one is out.</summary>
    [RelayCommand] public void AddPowderCheck() => Add(ChecklistStep.Powder, Loc.T("Checklists.Starter.Charge1"));

    void Add(string kind, string text)
    {
        if (!HasList) return;
        Commit();
        string id = _list;
        if (SelectedList is { } now && now.Steps.Count >= CL.MaxSteps) { Say?.Invoke(Loc.T("Checklists.TooManySteps")); return; }
        var step = CL.NewStep(text, kind);
        if (Change(f => { if (CL.FindList(f, id) is { } l) l.Steps.Add(step); })) StepAdded?.Invoke(step.Id);
    }

    [RelayCommand] void MoveUp(StepRow row) => Move(row, -1);
    [RelayCommand] void MoveDown(StepRow row) => Move(row, 1);

    void Move(StepRow row, int by)
    {
        if (!HasList) return;
        Commit();
        string id = _list, step = row.Id;
        Change(f => { if (CL.FindList(f, id) is { } l) CL.Move(l, step, by); });
    }

    [RelayCommand]
    void RemoveStep(StepRow row)
    {
        if (!HasList) return;
        Commit();
        string id = _list, step = row.Id;
        Change(f => { if (CL.FindList(f, id) is { } l) l.Steps.RemoveAll(s => s.Id == step); });
    }

    // ── runs ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Starts a run of the chosen list for today, linked to the open load when it is saved; the run keeps its own
    /// copy of the steps, none ticked. The batch is typed next.</summary>
    [RelayCommand]
    public void StartRun()
    {
        if (SelectedList is not { } l || ReadOnly || _book == null) return;
        Commit();
        l = SelectedList!;
        if (_book.Data.Runs.Count >= CL.MaxRuns) { Say?.Invoke(Loc.T("Checklists.TooMany")); return; }
        var run = CL.StartRun(l, TodayStored(), _session != null ? LoadLinks.For(_session) : null);
        if (!Change(f => f.Runs.Add(run))) return;
        _run = run.Id;
        ShowRuns = true;
        Page = 0;
        Reload();
        Say?.Invoke(Loc.T("Checklists.RunStarted"));
    }

    /// <summary>A step ticked or unticked on screen: written at once, one undo step.</summary>
    void Toggle(RunStepRow row)
    {
        if (_filling || !HasRun || ReadOnly) return;
        string id = _run, step = row.Id;
        bool done = row.Done;
        Commit();
        Change(f =>
        {
            if (CL.FindRun(f, id)?.Steps.FirstOrDefault(s => s.Id == step) is { Kind: not ChecklistStep.Heading } s) s.Done = done;
        });
    }

    /// <summary>Links the chosen run to the open load (its powder filled in when none was typed).</summary>
    [RelayCommand]
    public void UseOpenLoad()
    {
        if (!HasRun || _session == null || LoadLinks.For(_session) is not { } link) return;
        Commit();
        string id = _run;
        Change(f =>
        {
            if (CL.FindRun(f, id) is not { } r) return;
            r.Load = link;
            if (r.Powder.Trim().Length == 0) r.Powder = link.Powder;
        });
    }

    [RelayCommand]
    public void DeleteRun()
    {
        if (!HasRun) return;
        string id = _run;
        if (Change(f => f.Runs.RemoveAll(r => r.Id == id))) Say?.Invoke(Loc.T("Checklists.RunDeleted"));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Checklists.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Checklists.NotWritten"), problem);
        Reload();
    }

    // ── the PDF ──────────────────────────────────────────────────────────────────────────────────────────────

    static string FileNameOf(ChecklistSheet sheet) => Format.FileName(Loc.F("Checklists.FileName", sheet.Title), "Checklist") + ".pdf";

    /// <summary>Saves the PDF where the user picks (written off the screen's thread, whole or not at all).</summary>
    [RelayCommand]
    public async Task SavePdf()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Card.StillWriting")); return; }
        if (Sheet() is not { Rows.Count: > 0 } sheet) { Say?.Invoke(Loc.T("Checklists.NothingToPrint")); return; }
        if (PickSave == null || await PickSave(Loc.T("Checklists.SaveTitle"), FileNameOf(sheet)) is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => ChecklistPdf.Write(sheet, path, paper));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", System.IO.Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    /// <summary>Prints as the card prints: the PDF in a temp folder of its own, handed to the system.</summary>
    [RelayCommand]
    public async Task Print()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Card.StillWriting")); return; }
        if (Sheet() is not { Rows.Count: > 0 } sheet) { Say?.Invoke(Loc.T("Checklists.NothingToPrint")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(FileNameOf(sheet));
            Writing = Task.Run(() => ChecklistPdf.Write(sheet, path, paper));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: Say?.Invoke(Loc.T("Card.SentToPrinter")); break;
                case PrintResult.Opened: Say?.Invoke(Loc.T("Card.OpenedToPrint")); break;
                default: SayProblem?.Invoke(Loc.T("Card.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Card.CouldNotPrint0", Trouble.Reason(e)), e); }
    }

    // the side file's notice (a damaged file repaired, a file that only reads) not yet said
    string? _unsaid;

    /// <summary>Reads the side file. Its notice is said once, at once when the sheet can say it.</summary>
    SideBook<ChecklistFile> OpenBook()
    {
        var book = CL.Open(Store());
        ReadOnly = book.ReadOnly;
        FileNote = book.Notice ?? "";
        _unsaid = book.Notice;
        SayNotice();
        return book;
    }

    void SayNotice()
    {
        if (_unsaid is not { } notice || SayProblem is not { } say) return;
        _unsaid = null;
        say(notice, null);
    }
}
