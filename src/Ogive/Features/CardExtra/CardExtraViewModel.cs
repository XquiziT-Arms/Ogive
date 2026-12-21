using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Features.Card;

namespace Ogive.Features.CardExtra;

/// <summary>The load card's sheet: the paper (A4 or US Letter, remembered), a tick box for each extra the load has
/// (measurements, a shot group), then Save or Print. The two boxes keep their ticks for the session (an unticked box
/// stays unticked at the next open, as in 0.8); the lists of charges and groups open on their defaults each time, as
/// they belong to the load shown. Beside them, a preview of the PDF's pages, paged through.</summary>
public sealed partial class CardExtraViewModel : ObservableObject
{
    Action<bool, bool, CardPick, CardPaper, bool>? _go;
    Func<bool, bool, CardPick, CardPaper, LoadCardModel?>? _card;
    long _drawn;
    // the preview: one page drawn at a time on a pool thread; a newer request cancels the one being drawn and waits
    // as the only next one. The photos are decoded once for as long as the sheet is open.
    readonly object _gate = new();
    (LoadCardModel Card, CardPaper Paper, int Page, long Mine)? _next;
    bool _running;
    CancellationTokenSource? _cancel;
    CardPdf.PrintImages? _photos;
    readonly List<CardPdf.PrintImages> _closed = [];

    /// <summary>Where a preview page drawn off the UI thread comes back (tests: run in place).</summary>
    public Action<Action> Post { get; set; } = UiJobs.Post;
    /// <summary>The newest preview page being drawn, its result shown or dropped included (tests wait on it).</summary>
    public Task Previewing { get; private set; } = Task.CompletedTask;
    /// <summary>The open sheet's decoded photos (tests).</summary>
    internal CardPdf.PrintImages? Photos { get { lock (_gate) return _photos; } }
    /// <summary>The preview's width in pixels: twice the width it is shown at, so it stays sharp.</summary>
    public const int PreviewPixels = 2 * 200;

    /// <summary>The page shown in the preview, as a PNG; null while there is none (every page of the PDF,
    /// paged through, drawn by the PDF's own painter).</summary>
    [ObservableProperty] byte[]? _pagePicture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoOn))] int _page;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanPage), nameof(CanGoBack), nameof(CanGoOn))] int _pageCount;
    public bool HasPreview => _card != null;
    public bool CanPage => PageCount > 1;
    public bool CanGoBack => Page > 0;
    public bool CanGoOn => Page < PageCount - 1;
    public string PageText => PageCount > 0 ? Loc.F("Sturdy.PageOf", Page + 1, PageCount) : "";

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _hasMeasurements;
    [ObservableProperty] bool _hasShotGroup;
    /// <summary>The load has notes to put on the card; the tick box is off each time the sheet opens.</summary>
    [ObservableProperty] bool _hasNotes;
    [ObservableProperty] bool _showNotes;
    [ObservableProperty] bool _showMeasurements = true;
    [ObservableProperty] bool _showShotGroup = true;
    /// <summary>The charges and groups the card can show, each with a tick; the first six and three are ticked, so the
    /// card stays one page unless the user asks for more.</summary>
    [ObservableProperty] IReadOnlyList<CardPickRow> _charges = [];
    [ObservableProperty] IReadOnlyList<CardPickRow> _groups = [];
    public bool CanPickCharges => Charges.Count > 1;
    public bool CanPickGroups => Groups.Count > 1;
    /// <summary>More is ticked than a page holds: the rest goes on the next page of the PDF; said in the sheet.</summary>
    public bool ShowsFlow => (HasNotes && ShowNotes) || (HasMeasurements && ShowMeasurements && CardExtras.FirstPageRows(Charges.Count(c => c.IsOn)) < Charges.Count(c => c.IsOn))
        || (HasShotGroup && ShowShotGroup && (Groups.Count(c => c.IsOn) > CardExtras.MaxGroups + CardExtras.GroupsOver || Groups.Where(c => c.IsOn).Select(c => c.Key.Split(':')[0]).Distinct().Count() > 1));

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4), nameof(PreviewHeight))] bool _isLetter;
    /// <summary>The preview frame's height on screen: the paper's shape at a width of 200, and its 1 px border.</summary>
    public double PreviewHeight { get { var (w, h) = CardPapers.Points(IsLetter ? CardPaper.Letter : CardPaper.A4); return Math.Round(200 * h / w) + 2; } }
    public bool IsA4 => !IsLetter;
    public bool HasExtras => HasMeasurements || HasShotGroup || HasNotes;

    /// <summary>Asks; <paramref name="go"/> gets the ticks (each false when the load has no such data), the paper and
    /// whether it is Print (else Save).</summary>
    public void Open(bool measurements, bool shotGroup, CardPaper paper, Action<bool, bool, CardPaper, bool> go) =>
        Open(Enumerable.Range(0, measurements ? 1 : 0).Select(_ => new CardChargeChoice("", "", true)).ToList(),
             Enumerable.Range(0, shotGroup ? 1 : 0).Select(_ => new CardGroupChoice("", "", true)).ToList(), paper,
             (m, g, _, chosen, print) => go(m, g, chosen, print));

    /// <summary>As above, with the charges and groups to choose from; <paramref name="go"/> also gets what was picked
    /// (a null set when the default was left alone).</summary>
    public void Open(IReadOnlyList<CardChargeChoice> charges, IReadOnlyList<CardGroupChoice> groups, CardPaper paper, Action<bool, bool, CardPick, CardPaper, bool> go,
        Func<bool, bool, CardPick, CardPaper, LoadCardModel?>? card = null)
    {
        // no preview is drawn from the previous load's choices while this load's are set
        _card = null;
        ShowNotes = false;
        OnPropertyChanged(nameof(HasPreview));
        HasMeasurements = charges.Count > 0;
        HasShotGroup = groups.Count > 0;
        Charges = charges.Select(c => new CardPickRow(c.Key, c.Text, c.Default, Flow)).ToList();
        Groups = groups.Select(c => new CardPickRow(c.Key, c.Text, c.Default, Flow)).ToList();
        OnPropertyChanged(nameof(CanPickCharges));
        OnPropertyChanged(nameof(CanPickGroups));
        OnPropertyChanged(nameof(ShowsFlow));
        OnPropertyChanged(nameof(HasExtras));
        IsLetter = paper == CardPaper.Letter;
        _go = go;
        lock (_gate) _photos ??= new CardPdf.PrintImages(1);
        _card = card;
        IsOpen = true;
        Page = 0;
        Preview();
    }

    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        _go = null;
        _card = null;
        ++_drawn;   // a page still being drawn is dropped
        lock (_gate)
        {
            _next = null;
            _cancel?.Cancel();
            if (_photos is { } photos) { if (_running) _closed.Add(photos); else photos.Dispose(); }
            _photos = null;
        }
        (PagePicture, PageCount, Page) = (null, 0, 0);
    }

    void Flow() { OnPropertyChanged(nameof(ShowsFlow)); Preview(); }
    partial void OnShowMeasurementsChanged(bool value) => Flow();
    partial void OnShowShotGroupChanged(bool value) => Flow();
    partial void OnShowNotesChanged(bool value) => Flow();
    partial void OnIsLetterChanged(bool value) => Preview();

    [RelayCommand] void PreviousPage() { if (Page > 0) { Page--; Preview(); } }
    [RelayCommand] void NextPage() { if (Page < PageCount - 1) { Page++; Preview(); } }

    /// <summary>Draws the page shown, as the PDF will have it, off the UI thread: the card is made here (it reads the
    /// load), the page drawn on a pool thread, one at a time. A newer page cancels the one being drawn (it stops
    /// before its photos are decoded); a page that comes back after the sheet closed or changed is dropped.</summary>
    void Preview()
    {
        if (!IsOpen || _card is not { } make) return;
        long mine = ++_drawn;
        var (m, g, pick, paper) = Chosen();
        if (make(m, g, pick, paper) is not { } card) { (PagePicture, PageCount, Page) = (null, 0, 0); return; }
        int count = CardPdf.PageCount(card);
        PageCount = count;
        if (Page > count - 1) Page = count - 1;
        lock (_gate)
        {
            _next = (card, paper, Page, mine);
            _cancel?.Cancel();
            if (_running) return;   // the drawing thread takes it when the page it draws ends
            _running = true;
            Previewing = Task.Run(Draw);
        }
    }

    /// <summary>The drawing thread: the newest page asked for, until none is waiting.</summary>
    void Draw()
    {
        while (true)
        {
            (LoadCardModel Card, CardPaper Paper, int Page, long Mine) job;
            CardPdf.PrintImages? photos;
            CancellationToken token;
            lock (_gate)
            {
                foreach (var old in _closed) old.Dispose();   // the sheet closed while a page was drawn with them
                _closed.Clear();
                if (_next is not { } next) { _running = false; return; }
                job = next;
                _next = null;
                _cancel?.Dispose();
                _cancel = new CancellationTokenSource();
                token = _cancel.Token;
                photos = _photos;
            }
            if (photos == null) continue;   // closed
            byte[]? png;
            try { png = CardPdf.PagePng(job.Card, job.Paper, job.Page, PreviewPixels, photos, token); }
            catch (OperationCanceledException) { continue; }   // a newer page is waiting
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError($"Ogive card preview failed: {e}");
                png = null;
            }
            long mine = job.Mine;
            Post(() => { if (mine == _drawn && IsOpen) PagePicture = png; });
        }
    }

    /// <summary>What the card is made of as the sheet stands: the ticks (a list with nothing ticked is the same as its
    /// box unticked), what is picked and the paper.</summary>
    (bool Measurements, bool ShotGroup, CardPick Pick, CardPaper Paper) Chosen()
    {
        var pick = Pick();
        bool m = HasMeasurements && ShowMeasurements && (pick.Charges == null || pick.Charges.Count > 0);
        bool g = HasShotGroup && ShowShotGroup && (pick.Groups == null || pick.Groups.Count > 0);
        return (m, g, pick, IsLetter ? CardPaper.Letter : CardPaper.A4);
    }

    /// <summary>What is ticked: null for a list left as offered (the default, which stays the one-page card).</summary>
    CardPick Pick()
    {
        static IReadOnlySet<string>? Of(IReadOnlyList<CardPickRow> rows) =>
            rows.All(r => r.IsOn == r.Default) ? null : rows.Where(r => r.IsOn).Select(r => r.Key).ToHashSet();
        return new(Of(Charges), Of(Groups)) { Notes = HasNotes && ShowNotes };
    }

    [RelayCommand] void UseA4() => IsLetter = false;
    [RelayCommand] void UseLetter() => IsLetter = true;

    [RelayCommand] void Save() => Finish(false);
    [RelayCommand] void Print() => Finish(true);

    void Finish(bool print)
    {
        var go = _go;
        var (m, g, pick, paper) = Chosen();
        Close();
        go?.Invoke(m, g, pick, paper, print);
    }
}

/// <summary>One charge or group in the Save sheet, with its tick.</summary>
public sealed partial class CardPickRow(string key, string text, bool isOn, Action changed) : ObservableObject
{
    public string Key { get; } = key;
    public string Text { get; } = text;
    /// <summary>Ticked when the sheet opened: what the one-page card shows.</summary>
    public bool Default { get; } = isOn;
    [ObservableProperty] bool _isOn = isOn;
    partial void OnIsOnChanged(bool value) => changed();
}
