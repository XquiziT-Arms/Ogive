using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;

namespace Ogive.Features.Paper;

public enum PaperKind { Labels, Report, Binder }

/// <summary>A choice in one of the sheet's lists (a label size, a workup, a load for the binder).</summary>
public sealed partial class PaperChoice(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A load the binder can print: an open tab (its snapshot) or a recent load's file.</summary>
public sealed record BinderSource(string Id, string Path, string Title, System.Xml.Linq.XDocument? Snapshot);

/// <summary>The Paper sheet: ammo box labels, the workup report and binder pages, each with a
/// preview drawn by the PDF's own painter, saved as a vector PDF or printed. The labels' size, the QR choice and each
/// load's date, lot, rifle, note and copies live in ammo-labels.json, a side file linked to the load
/// (<see cref="AmmoLabels"/>); every change is one step of the sheet's own undo. Model figures are GMP's engine of the
/// load, labelled "model estimate", and every page says it is a simulation, not load data.</summary>
public sealed partial class PaperViewModel : ObservableObject
{
    SideBook<AmmoLabelFile>? _book;
    LoadSession? _session;
    UnitSet _units = UnitSet.Metric;
    (string Date, string Lot, string Rifle, string Note, string Copies) _stored = ("", "", "", "", "");
    long _drawn, _built;
    CancellationTokenSource? _cancel, _buildCancel;
    WorkupReportModel? _report;
    IReadOnlyList<BinderPage> _pages = [];
    IReadOnlyList<BinderSource> _sources = [];
    readonly HashSet<string> _binderOff = new(StringComparer.Ordinal);

    // ── what the shell gives ─────────────────────────────────────────────────────────────────────────────────

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Func<Settings> Settings { get; set; } = () => new Settings();
    /// <summary>The workups (the Workup guide's own file); null when it cannot be read.</summary>
    public Func<WorkupFile?> WorkupData { get; set; } = () => null;
    /// <summary>the rifles and the brass lots, read through their sheets' books.</summary>
    public Func<RifleFile?> RifleData { get; set; } = () => null;
    public Func<BrassFile?> BrassData { get; set; } = () => null;
    public Func<string, string?> PlanTitle { get; set; } = _ => null;
    /// <summary>The loads the binder can print: the open tabs, then recent loads that are not open.</summary>
    public Func<IReadOnlyList<BinderSource>> BinderLoads { get; set; } = () => [];
    public string MadeLine { get; set; } = "";
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    public Func<string, string, Task<string?>>? PickSave { get; set; }
    public Action<CardPaper>? PaperChosen { get; set; }
    public Action<Action> Post { get; set; } = UiJobs.Post;
    /// <summary>Where the model estimates and pages are made (tests: in place).</summary>
    public Func<Func<object?>, Task<object?>> RunWork { get; set; } = work => Task.Run(work);
    public Task Previewing { get; private set; } = Task.CompletedTask;
    public Task Building { get; private set; } = Task.CompletedTask;
    public Task Writing { get; private set; } = Task.CompletedTask;
    public const int PreviewPixels = 2 * 220;

    public ObservableCollection<PaperChoice> Formats { get; } = [];
    public ObservableCollection<PaperChoice> WorkupChoices { get; } = [];
    public ObservableCollection<PaperChoice> BinderChoices { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLabels), nameof(IsReport), nameof(IsBinder), nameof(UsesPaper), nameof(PreviewHeight))] PaperKind _kind;
    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _canKeep;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadText = "";

    // labels
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PreviewHeight))] string _formatId = "";
    [ObservableProperty] string _formatText = "";
    [ObservableProperty] bool _withQr;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateBad))] string _dateText = "";
    [ObservableProperty] string _lotText = "";
    [ObservableProperty] string _rifleText = "";
    [ObservableProperty] string _noteText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CopiesBad))] string _copiesText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartBad))] string _startText = "1";
    [ObservableProperty] string _labelCountText = "";

    // report
    [ObservableProperty] bool _hasWorkups;
    [ObservableProperty] bool _withPhotos = true;
    [ObservableProperty] string _reportText = "";

    // binder
    [ObservableProperty] string _binderText = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4), nameof(PreviewHeight))] bool _isLetter;
    [ObservableProperty] byte[]? _pagePicture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoOn))] int _page;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanPage), nameof(CanGoBack), nameof(CanGoOn), nameof(HasPreview))] int _pageCount;

    public bool IsLabels => Kind == PaperKind.Labels;
    public bool IsReport => Kind == PaperKind.Report;
    public bool IsBinder => Kind == PaperKind.Binder;
    public bool UsesPaper => !IsLabels;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool IsA4 => !IsLetter;
    public bool HasPreview => PageCount > 0;
    public bool CanPage => PageCount > 1;
    public bool CanGoBack => Page > 0;
    public bool CanGoOn => Page < PageCount - 1;
    public string PageText => PageCount > 0 ? Loc.F("Sturdy.PageOf", Page + 1, PageCount) : "";
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public LabelFormat Format_ => LabelFormats.Or(FormatId, IsLetter);
    public double PreviewHeight
    {
        get
        {
            if (IsLabels) { var f = Format_; return Math.Round(220 * f.PageHMm / f.PageWMm) + 2; }
            var (w, h) = CardPapers.Points(Paper);
            return Math.Round(220 * h / w) + 2;
        }
    }
    public bool DateBad => DateText.Trim().Length > 0 && ParseDate(DateText) == null;
    public bool CopiesBad => ParseCount(CopiesText, AmmoLabels.MaxCopies) == null;
    public bool StartBad => ParseCount(StartText, Format_.PerPage) == null;
    public string File => _book?.File ?? "";
    public AmmoLabelFile? Data => _book?.Data;
    /// <summary>What was last drawn (tests).</summary>
    public LabelSheet? LabelsShown => IsLabels ? LabelSheetNow() : null;
    public WorkupReportModel? ReportShown => _report;
    public IReadOnlyList<BinderPage> BinderShown => _pages;
    public string SelectedWorkup { get; private set; } = "";

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens on <paramref name="kind"/> for the open load (labels and report) and the loads at hand (binder).</summary>
    public void Open(PaperKind kind, UnitSet units, CardPaper paper)
    {
        _session = CurrentLoad();
        _units = units;
        IsLetter = paper == CardPaper.Letter;
        _book ??= OpenBook();
        SayNotice();
        Kind = kind;
        IsOpen = true;
        Page = 0;
        SelectedWorkup = "";
        _report = null;
        _pages = [];
        _sources = BinderLoads();
        Reload();
    }

    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
        ++_drawn; ++_built;   // a page or a model estimate still being made is dropped
        _cancel?.Cancel();
        _buildCancel?.Cancel();
        (PagePicture, PageCount, Page) = (null, 0, 0);
        _report = null;
        _pages = [];
        _session = null;
    }

    public void Relocalize()
    {
        OnPropertyChanged(nameof(PageText));
        if (IsOpen) { _report = null; _pages = []; Reload(); }
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        if (IsOpen) { _report = null; _pages = []; Reload(); }
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && CanKeep && (DateText, LotText, RifleText, NoteText, CopiesText) != _stored;

    [RelayCommand] void ShowLabels() => Show(PaperKind.Labels);
    [RelayCommand] void ShowReport() => Show(PaperKind.Report);
    [RelayCommand] void ShowBinder() => Show(PaperKind.Binder);

    void Show(PaperKind kind)
    {
        if (Kind == kind) return;
        Commit();
        Kind = kind;
        Page = 0;
        Reload();
    }

    // ── reading boxes ────────────────────────────────────────────────────────────────────────────────────────

    static int? ParseCount(string text, int max) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 1 && v <= max && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    static string? ParseDate(string text) =>
        EntryDates.Store(text.Trim(), Loc.Culture);

    // ── the labels' file ─────────────────────────────────────────────────────────────────────────────────────

    bool _writeFailed;

    /// <summary>Writes what was typed in the label boxes as one undo step (as a box is left). A date or copy count that
    /// does not read is not written and stays marked.</summary>
    public bool Commit()
    {
        if (IsOpen && IsLabels && !CanKeep) { Show(); return true; }   // a load not saved (or a file that only reads): drawn, not kept
        if (_book == null || !HasDraft || ReadOnly || _session is not { } s || LoadLinks.For(s) is not { } link) return true;
        string? date = DateText.Trim().Length == 0 ? "" : ParseDate(DateText);
        int? copies = ParseCount(CopiesText, AmmoLabels.MaxCopies);
        string lot = LotText, rifle = RifleText, note = NoteText;
        var keep = (DateText, LotText, RifleText, NoteText, CopiesText);
        bool done = Change(f =>
        {
            var l = AmmoLabels.For(f, link);
            if (date != null) l.Date = date;
            l.Lot = AmmoLabels.Text(lot);
            l.Rifle = AmmoLabels.Text(rifle);
            l.Note = AmmoLabels.Text(note);
            if (copies is { } n) l.Copies = n;
        });
        if (done && date != null && copies != null) return true;
        (DateText, LotText, RifleText, NoteText, CopiesText) = keep;
        return false;
    }

    bool Change(Action<AmmoLabelFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Paper.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    [RelayCommand]
    void ChooseFormat(PaperChoice choice)
    {
        if (choice.Id == FormatId) return;
        Commit();
        string id = choice.Id;
        if (CanEdit && _book != null) Change(f => f.Format = id);
        else { FormatId = id; Reload(); }
    }

    partial void OnWithQrChanged(bool value)
    {
        if (!IsOpen || _reloading || _book == null || _book.Data.Qr == value) return;
        Commit();
        if (CanEdit) Change(f => f.Qr = value); else Preview();
    }

    partial void OnStartTextChanged(string value) { if (IsOpen && !_reloading && IsLabels) Show(); }
    partial void OnWithPhotosChanged(bool value) { if (IsOpen && !_reloading && IsReport) { _report = null; Reload(); } }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Paper.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Paper.NotWritten"), problem);
        Reload();
    }

    // ── filling the sheet ────────────────────────────────────────────────────────────────────────────────────

    bool _reloading;

    void Reload()
    {
        if (_book is not { } book) return;
        _reloading = true;
        try
        {
            var s = _session;
            var link = s != null ? LoadLinks.For(s) : null;
            HasLoad = s != null;
            CanKeep = link != null && !ReadOnly;
            LoadText = s == null ? Loc.T("Paper.NoLoad") : link == null ? Loc.T("Paper.LoadNotSaved") : Loc.F("Paper.ForLoad", s.Title);

            // labels: the size, the QR choice and the load's own record (or what is known of the load)
            FormatId = LabelFormats.Find(book.Data.Format)?.Id ?? LabelFormats.Or(null, IsLetter).Id;
            var format = LabelFormats.Or(FormatId, IsLetter);
            FormatText = Loc.F("Paper.Labels.FormatNote", format.Code, LabelFormats.SizeText(format), format.PerPage);
            if (Formats.Count == 0)
                foreach (var f in LabelFormats.All) Formats.Add(new PaperChoice(f.Id));
            foreach (var row in Formats)
            {
                var f = LabelFormats.Find(row.Id)!;
                row.Title = f.Code + "  ·  " + LabelFormats.SizeText(f);
                row.Detail = f.Media == LabelMedia.Roll ? Loc.T("Paper.Labels.Roll") : Loc.F("Paper.Labels.PerSheet", f.PerPage);
                row.On = f.Id == FormatId;
            }
            WithQr = book.Data.Qr;
            var record = link != null ? AmmoLabels.LoadOf(book.Data, link) : null;
            string today = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
            _stored = record != null
                ? (AmmoLabelText.Date(record.Date, Loc.Culture), record.Lot, record.Rifle, record.Note, record.Copies.ToString(Loc.Culture))
                : (AmmoLabelText.Date(today, Loc.Culture), LotOf(link), RifleOf(link), "", "1");
            (DateText, LotText, RifleText, NoteText, CopiesText) = _stored;
            if (StartBad) StartText = "1";
            CanUndo = book.CanUndo;
            CanRedo = book.CanRedo;

            // report: the load's workups, the newest chosen
            var workups = link != null && WorkupData() is { } wf ? Workups.For(wf, link) : [];
            if (workups.All(w => w.Id != SelectedWorkup)) { SelectedWorkup = workups.Count > 0 ? workups[^1].Id : ""; _report = null; }
            WorkupChoices.Clear();
            foreach (var w in workups)
                WorkupChoices.Add(new PaperChoice(w.Id)
                {
                    Title = w.Name.Trim().Length > 0 ? w.Name : Loc.T("Workup.Unnamed"),
                    Detail = Loc.F("Paper.Report.Strings", w.Strings.Count),
                    On = w.Id == SelectedWorkup,
                });
            HasWorkups = workups.Count > 0;
            ReportText = s == null ? Loc.T("Paper.NoLoad") : link == null ? Loc.T("Paper.LoadNotSaved") : HasWorkups ? "" : Loc.T("Paper.Report.None");

            // binder: the loads at hand, all on unless taken off
            BinderChoices.Clear();
            foreach (var src in _sources)
                BinderChoices.Add(new PaperChoice(src.Id) { Title = src.Title, Detail = src.Snapshot != null ? Loc.T("Paper.Binder.Open") : Loc.T("Paper.Binder.Recent"), On = !_binderOff.Contains(src.Id) });
            int on = BinderChoices.Count(c => c.On);
            BinderText = _sources.Count == 0 ? Loc.T("Paper.Binder.NoLoads") : Loc.F("Paper.Binder.Count", on);
        }
        finally { _reloading = false; }
        OnPropertyChanged(nameof(DateBad));
        OnPropertyChanged(nameof(CopiesBad));
        OnPropertyChanged(nameof(StartBad));
        OnPropertyChanged(nameof(PreviewHeight));
        Show();
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    /// <summary>Paper's lot is the brass lot the load uses (the brass-lots.json, the lots Ogive weighs and sorts by
    /// case); never a bullet, powder or primer lot.</summary>
    string LotOf(LoadLink? link)
    {
        if (link == null || BrassData() is not { } f || BrassLots.UseOf(f, link) is not { } use) return "";
        return AmmoLabels.Text(BrassLots.Find(f, use.Lot)?.Name ?? "");
    }

    string RifleOf(LoadLink? link) => link != null && RifleData() is { } f ? AmmoLabels.Text(PaperFacts.Rifle(f, link)) : "";

    // ── what each page holds ─────────────────────────────────────────────────────────────────────────────────

    LabelSheet? LabelSheetNow()
    {
        if (_session is not { } s) return null;
        int copies = ParseCount(CopiesText, AmmoLabels.MaxCopies) ?? 1, start = (ParseCount(StartText, Format_.PerPage) ?? 1) - 1;
        string date = ParseDate(DateText) is { } d ? AmmoLabelText.Date(d, Loc.Culture) : "";
        var content = PaperFacts.Label(PaperLoad.Of(s, _units), s.Title, date, LotText, RifleText, NoteText, WithQr);
        return new LabelSheet(s.Title, Format_, content, copies, start);
    }

    /// <summary>Shows the chosen kind: labels are drawn at once; the report and the binder first run GMP's engine off the
    /// screen's thread (a result that comes back after the sheet closed, or after another change, is dropped).</summary>
    void Show()
    {
        if (!IsOpen) return;
        switch (Kind)
        {
            case PaperKind.Labels:
                {
                    var sheet = LabelSheetNow();
                    LabelCountText = sheet == null ? "" : Loc.F("Paper.Labels.Count", sheet.Count, LabelsPdf.PageCount(sheet));
                    Preview();
                    break;
                }
            case PaperKind.Report:
                if (_report == null) BuildReport(); else Preview();
                break;
            case PaperKind.Binder:
                if (_pages.Count == 0 && BinderChoices.Any(c => c.On)) BuildBinder(); else Preview();
                break;
        }
    }

    void BuildReport()
    {
        long mine = ++_built;
        _buildCancel?.Cancel();
        if (_session is not { } s || WorkupData() is not { } wf || Workups.Find(wf, SelectedWorkup) is not { } found) { Preview(); return; }
        var w = SideStore.Copy(new WorkupFile { Workups = [found] }).Workups[0];
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        var masses = WorkupReport.Masses(w);
        string barrel = RifleData() is { } rf && w.Barrel.Length > 0 ? PaperFacts.Barrel(rf, w.Barrel) : "";
        string plan = w.Plan.Length > 0 ? PlanTitle(w.Plan) ?? "" : "";
        string brassLot = LotOf(w.Load);   // the brass lot the load uses (the lots, the ones Ogive weighs)
        bool photos = WithPhotos;
        var units = _units;
        var cancel = _buildCancel = new CancellationTokenSource();
        var token = cancel.Token;
        ReportText = Loc.T("Paper.Working");
        Building = Run();

        async Task Run()
        {
            Dictionary<double, Simulation?> models;
            try { models = (Dictionary<double, Simulation?>)(await RunWork(() => WorkupReport.Models(snapshot, settings, masses, token)))!; }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("workup report", e); models = []; }
            Post(() =>
            {
                if (mine != _built || !IsOpen || _session != s) return;   // late: the sheet closed or moved on
                try { _report = WorkupReport.Build(s, w, models, units, barrel, plan, photos, MadeLine, brassLot); ReportText = ""; }
                catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("workup report", e); _report = null; ReportText = Loc.T("Paper.Report.Failed"); }
                Preview();
            });
        }
    }

    void BuildBinder()
    {
        long mine = ++_built;
        _buildCancel?.Cancel();
        var chosen = _sources.Where(src => !_binderOff.Contains(src.Id)).ToList();
        if (chosen.Count == 0) { _pages = []; Preview(); return; }
        var settings = Settings();
        var units = _units;
        var rifles = RifleData() is { } rf ? SideStore.Copy(rf) : null;
        var workups = WorkupData() is { } wf ? SideStore.Copy(wf) : null;
        const string model = "Gordon's";   // the model's short name (user)
        var cancel = _buildCancel = new CancellationTokenSource();
        var token = cancel.Token;
        BinderText = Loc.T("Paper.Working");
        Building = Run();

        async Task Run()
        {
            List<BinderPage> pages;
            try { pages = (List<BinderPage>)(await RunWork(() => PaperFacts.BinderPages(chosen, settings, units, rifles, workups, model, token)))!; }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("binder pages", e); pages = []; }
            Post(() =>
            {
                if (mine != _built || !IsOpen) return;
                _pages = pages;
                BinderText = Loc.F("Paper.Binder.Count", pages.Count);
                if (pages.Count < chosen.Count) SayProblem?.Invoke(Loc.F("Paper.Binder.Skipped", chosen.Count - pages.Count), null);
                Preview();
            });
        }
    }

    [RelayCommand]
    void ChooseWorkup(PaperChoice choice)
    {
        if (choice.Id == SelectedWorkup) return;
        SelectedWorkup = choice.Id;
        foreach (var c in WorkupChoices) c.On = c.Id == choice.Id;
        _report = null;
        Page = 0;
        Show();
    }

    [RelayCommand]
    void ToggleBinder(PaperChoice choice)
    {
        if (!_binderOff.Remove(choice.Id)) _binderOff.Add(choice.Id);
        _pages = [];
        Page = 0;
        Reload();
    }

    // ── the preview ──────────────────────────────────────────────────────────────────────────────────────────

    Func<int, CancellationToken, byte[]>? Painter(out int count)
    {
        count = 0;
        var paper = Paper;
        switch (Kind)
        {
            case PaperKind.Labels when LabelSheetNow() is { Count: > 0 } sheet:
                count = LabelsPdf.PageCount(sheet);
                return (i, t) => LabelsPdf.PagePng(sheet, i, PreviewPixels, t);
            case PaperKind.Report when _report is { } r:
                count = WorkupReportPdf.PageCount(r, paper);
                return (i, t) => WorkupReportPdf.PagePng(r, paper, i, PreviewPixels, t);
            case PaperKind.Binder when _pages.Count > 0:
                var pages = _pages;
                count = pages.Count;
                return (i, t) => BinderPdf.PagePng(pages, paper, i, PreviewPixels, t);
        }
        return null;
    }

    void Preview()
    {
        if (!IsOpen) return;
        long mine = ++_drawn;
        _cancel?.Cancel();
        if (Painter(out int count) is not { } paint || count == 0) { (PagePicture, PageCount, Page) = (null, 0, 0); return; }
        PageCount = count;
        if (Page > count - 1) Page = count - 1;
        int page = Page;
        var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        Previewing = Task.Run(() =>
        {
            byte[]? png;
            try { png = paint(page, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { System.Diagnostics.Trace.TraceError($"Ogive paper preview failed: {e}"); png = null; }
            Post(() => { if (mine == _drawn && IsOpen) PagePicture = png; });
        });
    }

    partial void OnIsLetterChanged(bool value)
    {
        if (!IsOpen || _reloading) return;
        if (IsLabels) Reload(); else Preview();
    }

    [RelayCommand] void PreviousPage() { if (Page > 0) { Page--; Preview(); } }
    [RelayCommand] void NextPage() { if (Page < PageCount - 1) { Page++; Preview(); } }
    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    // ── the PDF ──────────────────────────────────────────────────────────────────────────────────────────────

    (string Name, Action<string> Write)? Job()
    {
        var paper = Paper;
        switch (Kind)
        {
            case PaperKind.Labels when LabelSheetNow() is { Count: > 0 } sheet:
                return (Format.FileName(Loc.F("Paper.Labels.FileName", sheet.Title), "Labels") + ".pdf", path => LabelsPdf.Write(sheet, path));
            case PaperKind.Report when _report is { } r:
                return (Format.FileName(Loc.F("Paper.Report.FileName", r.Title), "Workup") + ".pdf", path => WorkupReportPdf.Write(r, path, paper));
            case PaperKind.Binder when _pages.Count > 0:
                var pages = _pages;
                return (Format.FileName(Loc.T("Paper.Binder.FileName"), "Binder") + ".pdf", path => BinderPdf.Write(pages, path, paper));
        }
        return null;
    }

    [RelayCommand]
    public async Task SavePdf()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Paper.StillWriting")); return; }
        if (Job() is not { } job) { Say?.Invoke(Loc.T("Paper.NothingToPrint")); return; }
        if (PickSave == null || await PickSave(Loc.T("Paper.SaveTitle"), job.Name) is not { } path) return;
        try
        {
            Writing = Task.Run(() => job.Write(path));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", System.IO.Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task Print()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Paper.StillWriting")); return; }
        if (Job() is not { } job) { Say?.Invoke(Loc.T("Paper.NothingToPrint")); return; }
        try
        {
            string path = CardPdf.PrintPath(job.Name);
            Writing = Task.Run(() => job.Write(path));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: Say?.Invoke(Loc.T("Paper.SentToPrinter")); break;
                case PrintResult.Opened: Say?.Invoke(Loc.T("Paper.OpenedToPrint")); break;
                default: SayProblem?.Invoke(Loc.T("Paper.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Paper.CouldNotPrint0", Trouble.Reason(e)), e); }
    }

    // ── the side file ────────────────────────────────────────────────────────────────────────────────────────

    string? _unsaid;

    SideBook<AmmoLabelFile> OpenBook()
    {
        var book = AmmoLabels.Open(Store());
        ReadOnly = book.ReadOnly;
        FileNote = book.Notice ?? "";
        _unsaid = book.Notice;
        return book;
    }

    void SayNotice()
    {
        if (_unsaid is not { } notice || SayProblem is not { } say) return;
        _unsaid = null;
        say(notice, null);
    }
}

/// <summary>What the paper pages print of a load, found in the user's own files (no Avalonia, no screen).</summary>
public static class PaperFacts
{
    /// <summary>A barrel's title as the Workup guide shows it: "rifle · barrel".</summary>
    public static string Barrel(RifleFile f, string barrelId)
    {
        if (Core.Store.Rifles.FindBarrel(f, barrelId) is not { } b) return "";
        var r = Core.Store.Rifles.RifleOf(f, barrelId);
        string Name(string n) => n.Trim().Length > 0 ? n.Trim() : Loc.T("Workup.BarrelUnnamed");
        return Loc.F("Workup.BarrelTitle", Name(r?.Name ?? ""), Name(b.Name));
    }

    /// <summary>The barrel a load is shot in, as a title; "" when none is named.</summary>
    public static string Rifle(RifleFile f, LoadLink load) => Core.Store.Rifles.UseOf(f, load) is { } use ? Barrel(f, use.Barrel) : "";

    /// <summary>The load's newest workup, with the charge picked in it when there is one; "" when it has none.</summary>
    public static string Workup(WorkupFile f, LoadLink load, UnitSet units)
    {
        var all = Workups.For(f, load);
        if (all.Count == 0) return "";
        var w = all.LastOrDefault(x => x.PickedKg is not null) ?? all[^1];
        string name = w.Name.Trim().Length > 0 ? w.Name.Trim() : Loc.T("Workup.Unnamed");
        return w.PickedKg is { } kg
            ? Loc.F("Paper.Binder.WorkupPicked", name, Format.Charge(kg, units) + " " + Format.Label(Format.ChargeUnit(units)))
            : name;
    }

    /// <summary>A label's face and its QR lines: the load (cartridge, bullet weight and bullet, charge and powder, primer and brass, OAL), then
    /// the date and lot, the rifle and the note. Only what the user's load and boxes hold; no model figure.</summary>
    internal static LabelContent Label(PaperLoad load, string title, string date, string lot, string rifle, string note, bool qr)
    {
        string J(string sep, params string[] parts) => string.Join(sep, parts.Select(p => p.Trim()).Where(p => p.Length > 0));
        lot = AmmoLabels.Text(lot); rifle = AmmoLabels.Text(rifle); note = AmmoLabels.Text(note);
        // (6): the bullet's weight and the charge come first on their lines, so a long bullet or powder
        // name ("Shooters World Match Rifle (D073-06)") is what a small label cuts with "…", never the numbers
        var lines = new List<string>
        {
            J(" ", load.Weight, load.Id.Bullet),
            J(" · ", load.Charge, load.Id.Powder),
            J(" · ", load.Primer, load.Brass),
            load.Oal.Length > 0 ? Loc.T("Plan.Pdf.Oal") + " " + load.Oal : "",
            J(" · ", date, lot.Length > 0 ? Loc.T("Paper.Labels.Lot") + " " + lot : ""),
            rifle,
            note,
        };
        var qrLines = new List<(string, string)>
        {
            (Loc.T("Plan.Pdf.Caliber"), load.Id.Caliber), (Loc.T("Plan.Pdf.Bullet"), load.Bullet), (Loc.T("Plan.Pdf.Powder"), load.Id.Powder),
            (Loc.T("Plan.Pdf.Charge"), load.Charge), (Loc.T("Paper.Labels.Date"), date), (Loc.T("Paper.Labels.Lot"), lot),
            (Loc.T("Plan.Pdf.Rifle"), rifle), (Loc.T("Fields.Primer"), load.Primer), (Loc.T("Fields.Brass"), load.Brass),
            (Loc.T("Plan.Pdf.Oal"), load.Oal), (Loc.T("Plan.Pdf.Notes"), note),
        };
        return new LabelContent(load.Heading(title), lines.Where(l => l.Trim().Length > 0).ToList(), qrLines.Where(l => l.Item2.Trim().Length > 0).ToList(), qr);
    }

    /// <summary>The binder's pages, one for each load that opens (off the screen's thread; GMP's engine runs once a load).</summary>
    public static List<BinderPage> BinderPages(IReadOnlyList<BinderSource> sources, Settings settings, UnitSet units, RifleFile? rifles,
        WorkupFile? workups, string modelName, CancellationToken cancel)
    {
        var pages = new List<BinderPage>();
        foreach (var src in sources)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var doc = src.Snapshot != null ? new LoadDocument(new System.Xml.Linq.XDocument(src.Snapshot)) : GrtLoadFile.Open(src.Path);
                var snapshot = src.Snapshot ?? doc.Snapshot();
                var link = src.Path.Length > 0 ? LoadLinks.Of(src.Path, LoadLinks.IdentityOf(doc, src.Path)) : null;
                string rifle = link != null && rifles != null ? Rifle(rifles, link) : "";
                string workup = link != null && workups != null ? Workup(workups, link, units) : "";
                pages.Add(Binder.Page(doc, src.Path, src.Title, Binder.Model(snapshot, settings), units, rifle, workup, modelName));
            }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("binder page", e); }
        }
        return pages;
    }
}
