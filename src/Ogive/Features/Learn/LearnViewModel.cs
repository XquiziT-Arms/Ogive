using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Learn;

/// <summary>A part of the sheet: Why it changed, What each input does, Glossary, Help. The first two show with a load.</summary>
public sealed partial class LearnTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _shown = true;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>One line of "Why it changed": an input's own share, the part the inputs make together, the part GMP's
/// re-fit of the burn rate makes (BNP1 mode), or the whole move. The texts are in the units the sheet shows; a share
/// without a percent shows a dash. An input GMP gives no result for alone shows dashes and says so in <see cref="Note"/>.</summary>
public sealed record WhyLine(string Name, string Change, string Velocity, string VelocityShare, string Pressure, string PressureShare)
{
    public bool IsRest { get; init; }
    public bool IsRefit { get; init; }
    public bool IsWhole { get; init; }
    public bool IsInput => !IsRest && !IsRefit && !IsWhole;
    public bool IsMuted => IsRest || IsRefit;
    public string Note { get; init; } = "";
    public bool HasNote => Note.Length > 0;
    public string Spoken => HasNote ? $"{Name}: {Change}; {Note}"
        : Loc.F("Learn.Why.Spoken", Name, Change, Velocity, VelocityShare, Pressure, PressureShare);
}

/// <summary>An input's explainer card: what it is (its glossary text) and two small charts of what stepping it does to
/// the muzzle velocity and the peak pressure, run through GMP's engine.</summary>
public sealed partial class InputCard(FieldDef field) : ObservableObject
{
    public FieldDef Field { get; } = field;
    public GlossTerm? Term { get; } = Glossary.For(field);
    internal InputCurve? Curve;
    internal bool Ran;
    public string Title => Field.FullLabel;
    public string Text => Term?.Text ?? FieldTips.Help(Field);
    public bool HasTerm => Term != null;
    [ObservableProperty] bool _busy;
    [ObservableProperty] bool _hasCharts;
    [ObservableProperty] string _span = "";
    [ObservableProperty] string _note = "";
    /// <summary>Muzzle velocity (solid, left axis) and peak pressure (dashed, right axis, with the ceiling) at each step,
    /// the load's own point as a marker of its own.</summary>
    [ObservableProperty] TradeChartModel _chart = TradeChartModel.Empty;
    [ObservableProperty] string _chartName = "";
    [ObservableProperty] string _axisKey = "";
    public void Relocalize() { OnPropertyChanged(nameof(Title)); OnPropertyChanged(nameof(Text)); }
}

/// <summary>One glossary entry as the sheet lists it; <see cref="Selected"/> is the one an input's tip opened.</summary>
public sealed partial class GlossLine(GlossTerm term) : ObservableObject
{
    public GlossTerm Entry { get; } = term;
    public string Id => Entry.Id;
    public string Term => Entry.Term;
    public string Text => Entry.Text;
    [ObservableProperty] bool _selected;
}

/// <summary>A page of the help in the sheet's list of pages.</summary>
public sealed partial class HelpLine(HelpPage page) : ObservableObject
{
    public HelpPage Page { get; } = page;
    public string Id => Page.Id;
    public string Icon => Page.Icon;
    public string Title => Page.Title;
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A hit of the help search as the help's list shows it: the page (or "Glossary: term") and the passage
/// with the words marked.</summary>
public sealed record HelpHitLine(HelpHit Hit, string Title, string Spoken)
{
    public string Icon => Hit.Icon;
    public IReadOnlyList<TextPiece> Excerpt => Hit.Excerpt;
}

/// <summary>A paragraph of the page shown, as text and as pieces with the words searched for marked.</summary>
public sealed record MarkedParagraph(int Index, string Text, IReadOnlyList<TextPiece> Pieces);

/// <summary>The Explain and help sheet. "Why it changed" splits the last edit's move into each changed
/// input's own share, run through GMP's engine, and the part the inputs make together (<see cref="WhyChanged"/>); "What
/// each input does" draws a card for each input (<see cref="InputCurves"/>); the glossary and Ogive's own help, with its
/// safety page, need no load. It reads the load and never changes it, and it keeps no file. The runs go off the UI
/// thread; a late result never writes into a closed sheet or over a newer one.</summary>
public sealed partial class LearnViewModel : ObservableObject
{
    public const string WhyTab = "why", InputsTab = "inputs", GlossaryTab = "glossary", HelpTab = "help";

    UnitSet _units = UnitSet.Metric;
    CancellationTokenSource? _cancel;
    long _run;
    WhyResult? _why;
    EditPair? _whyFor;
    (LoadSession Session, Simulation Sim)? _cardsFor;

    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>Runs the work of "Why it changed" (tests run it on their own thread or hold it).</summary>
    public Func<Func<WhyResult>, Task<WhyResult>> WhyWork { get; set; } = work => Task.Run(work);
    /// <summary>Runs one card's curve (tests run it on their own thread or hold it).</summary>
    public Func<Func<InputCurve?>, Task<InputCurve?>> CurveWork { get; set; } = work => Task.Run(work);
    /// <summary>The glossary entry to show was chosen: the view brings it into sight.</summary>
    public event Action<GlossLine>? ShowEntry;
    /// <summary>The help's "Check for updates" button (the shell's check; null: the button does nothing).</summary>
    public Action? CheckUpdates { get; set; }
    [RelayCommand] void CheckForUpdates() => CheckUpdates?.Invoke();

    public IReadOnlyList<LearnTab> Tabs { get; } =
        [new(WhyTab, "Learn.Tab.Why"), new(InputsTab, "Learn.Tab.Inputs"), new(GlossaryTab, "Learn.Tab.Glossary"), new(HelpTab, "Learn.Tab.Help")];
    public ObservableCollection<WhyLine> WhyLines { get; } = [];
    public ObservableCollection<InputCard> Cards { get; } = [];
    public ObservableCollection<GlossLine> GlossLines { get; } = [];
    public IReadOnlyList<HelpLine> Pages { get; } = HelpPages.All.Select(p => new HelpLine(p)).ToList();
    public ObservableCollection<string> Paragraphs { get; } = [];
    /// <summary><see cref="Paragraphs"/> as the page draws them, every word the help search found marked.</summary>
    public ObservableCollection<MarkedParagraph> Marked { get; } = [];
    /// <summary>The help search's hits, in the order <see cref="HelpSearch.Find"/> gives them.</summary>
    public ObservableCollection<HelpHitLine> Hits { get; } = [];
    /// <summary>The search box is to take the keys (Ctrl+F, ⌘F on a Mac, or the palette's line).</summary>
    public event Action? FocusSearch;
    /// <summary>A hit was opened: the view brings its paragraph into sight (-1: the page's top).</summary>
    public event Action<int>? ShowBlock;

    public Task Working { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWhyTab), nameof(IsInputsTab), nameof(IsGlossaryTab), nameof(IsHelpTab))] string _tab = WhyTab;
    public bool IsWhyTab => Tab == WhyTab;
    public bool IsInputsTab => Tab == InputsTab;
    public bool IsGlossaryTab => Tab == GlossaryTab;
    public bool IsHelpTab => Tab == HelpTab;
    [ObservableProperty] string _loadTitle = "";

    // why it changed
    [ObservableProperty] bool _whyBusy;
    [ObservableProperty] bool _hasWhy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasWhyNote))] string _whyNote = "";
    public bool HasWhyNote => WhyNote.Length > 0;
    [ObservableProperty] string _whyHeader = "";
    [ObservableProperty] bool _whyModelChanged;
    [ObservableProperty] string _velocityHead = "";
    [ObservableProperty] string _pressureHead = "";

    // what each input does
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasInputsNote))] string _inputsNote = "";
    public bool HasInputsNote => InputsNote.Length > 0;
    [ObservableProperty] bool _hasCards;

    // glossary
    [ObservableProperty] string _glossSearch = "";
    [ObservableProperty] string _glossCount = "";
    [ObservableProperty] bool _glossEmpty;
    [ObservableProperty] string _selectedTerm = "";

    // help
    [ObservableProperty] string _pageId = HelpPages.All[0].Id;
    [ObservableProperty] string _pageTitle = "";
    [ObservableProperty] string _pageIcon = "";
    [ObservableProperty] IReadOnlyList<TextPiece> _titlePieces = [];

    // help search
    [ObservableProperty] string _helpQuery = "";
    /// <summary>The box holds something (the count line shows).</summary>
    [ObservableProperty] bool _hasQuery;
    /// <summary>The box holds enough to search: the hits take the place of the page list.</summary>
    [ObservableProperty] bool _searching;
    [ObservableProperty] string _helpCount = "";
    /// <summary>The page side shows a glossary entry a hit opened, not a page.</summary>
    [ObservableProperty] bool _showsTerm;
    string _termShown = "";
    /// <summary>The key that puts the keys in the search box: Ctrl+F, ⌘F on a Mac.</summary>
    public static string SearchKey => OperatingSystem.IsMacOS() ? "⌘F" : "Ctrl+F";
    public string SearchHint => Loc.F("HelpR79.SearchHint", SearchKey);

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the sheet at a part: <paramref name="term"/> picks a glossary entry, <paramref name="page"/> a page
    /// of the help. Without a load the sheet opens at the glossary or the help.</summary>
    public void Open(UnitSet units, string tab = WhyTab, string? term = null, string? page = null)
    {
        _units = units;
        bool load = CurrentLoad() is { Latest: not null };
        Tabs[0].Shown = Tabs[1].Shown = load;
        if (!load && tab is WhyTab or InputsTab) tab = GlossaryTab;
        LoadTitle = CurrentLoad()?.Title ?? "";
        _why = null; _whyFor = null; _cardsFor = null;
        Cards.Clear();
        HasCards = false;
        GlossSearch = "";
        SelectedTerm = term ?? "";
        FillGlossary();
        HelpQuery = "";
        FillHits();
        ShowPage(page ?? PageId);
        IsOpen = true;
        ChooseTab(Tabs.First(t => t.Id == tab));
    }

    [RelayCommand]
    public void Close()
    {
        Stop();
        WhyBusy = false;
        foreach (var c in Cards) c.Busy = false;
        IsOpen = false;
    }

    void Stop()
    {
        _run++;
        _cancel?.Cancel();
        _cancel = null;
    }

    public void Relocalize()
    {
        foreach (var t in Tabs) t.Relocalize();
        foreach (var p in Pages) p.Relocalize();
        if (!IsOpen) return;
        foreach (var c in Cards) { c.Relocalize(); ShowCard(c); }
        ShowWhy();
        FillGlossary();
        OnPropertyChanged(nameof(SearchHint));
        FillHits();
        ShowShown();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (!IsOpen) return;
        ShowWhy();
        foreach (var c in Cards) ShowCard(c);
    }

    [RelayCommand]
    public void ChooseTab(LearnTab tab)
    {
        if (!tab.Shown) return;
        foreach (var t in Tabs) t.On = t == tab;
        Tab = tab.Id;
        if (!IsOpen) return;
        if (tab.Id == WhyTab) RunWhy();
        else if (tab.Id == InputsTab) RunCards();
        else if (tab.Id == GlossaryTab && GlossLines.FirstOrDefault(l => l.Selected) is { } line) ShowEntry?.Invoke(line);
    }

    // ── why it changed ───────────────────────────────────────────────────────────────────────────────────────────

    void RunWhy()
    {
        if (CurrentLoad() is not { } s) return;
        var pair = EditWatch.For(s).Last;
        if (pair != null && ReferenceEquals(pair, _whyFor) && _why != null) { ShowWhy(); return; }
        _why = null;
        _whyFor = pair;
        ShowWhy();
        if (pair == null || !pair.Then.HasNumbers || !pair.Now.HasNumbers) return;
        Stop();
        long run = _run;
        var token = (_cancel = new CancellationTokenSource()).Token;
        WhyBusy = true;
        Working = Finish(WhyWork(() => WhyChanged.Of(pair, token)));

        async Task Finish(Task<WhyResult> work)
        {
            WhyResult? result = null;
            try { result = await work; }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive why failed: {e}"); }
            if (run != _run || !IsOpen) return;   // closed, or a newer run: dropped
            WhyBusy = false;
            _why = result;
            ShowWhy();
        }
    }

    double V(double ms) { var u = _units.Result(Quantity.Velocity); return u.FromBase(ms) - u.FromBase(0); }
    double P(double bar) { var u = _units.Result(Quantity.Pressure); return u.FromBase(bar) - u.FromBase(0); }
    string Vt(double ms) => Format.Signed(V(ms).ToString("+0.0;-0.0;0.0", Loc.Culture));
    string Pt(double bar) => Format.Signed(P(bar).ToString("+#,##0;-#,##0;0", Loc.Culture));
    static string Share(double? pct) => pct is { } p ? Format.Signed(p.ToString("0;-0;0", Loc.Culture) + "%") : "–";

    string Change(WhyRow r)
    {
        var (from, unit) = Canvas.FieldViewModel.Shown(r.Field, r.From, _units);
        var (to, _) = Canvas.FieldViewModel.Shown(r.Field, r.To, _units);
        return $"{from} → {to} {unit}".TrimEnd();
    }

    void ShowWhy()
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        VelocityHead = $"{Loc.T("Learn.Why.Velocity")} ({Format.Label(vu)})";
        PressureHead = $"{Loc.T("Learn.Why.Pressure")} ({Format.Label(pu)})";
        WhyLines.Clear();
        WhyHeader = "";
        HasWhy = false;
        var pair = _whyFor;
        WhyModelChanged = pair is { SameSettings: false };
        WhyNote = CurrentLoad() == null ? Loc.T("Learn.Why.NoLoad")
            : pair == null ? Loc.T("Learn.Why.None")
            : !pair.Then.HasNumbers || !pair.Now.HasNumbers ? Loc.T("Learn.Why.NoNumbers")
            : WhyBusy ? Loc.T("Learn.Why.Working")
            : "";
        if (_why is not { } w || WhyBusy) return;
        WhyHeader = Loc.F("Learn.Why.Header", $"{Vt(w.TotalVelocityMs)} {Format.Label(vu)}", $"{Pt(w.TotalPressureBar)} {Format.Label(pu)}");
        foreach (var r in w.Rows)
            WhyLines.Add(r.HasNumbers
                ? new(r.Field.FullLabel, Change(r), Vt(r.VelocityMs), Share(r.VelocityPercent), Pt(r.PressureBar), Share(r.PressurePercent))
                : new(r.Field.FullLabel, Change(r), "–", "–", "–", "–") { Note = Loc.T("Learn.Why.NoResultAlone") });
        // the inputs' part together, and GMP's re-fit of the burn rate (BNP1 mode): each shown as it is, at the core's
        // thresholds in base units, so a line shows or hides as its percent does in any units
        if (w.ShowsRest)
            WhyLines.Add(new(Loc.T("Learn.Why.Together"), "", Vt(w.RestVelocityMs), Share(w.RestVelocityPercent), Pt(w.RestPressureBar), Share(w.RestPressurePercent)) { IsRest = true });
        if (w.ShowsRefit)
            WhyLines.Add(new(Loc.T("Learn.Why.Refit"), "", Vt(w.RefitVelocityMs), Share(w.RefitVelocityPercent), Pt(w.RefitPressureBar), Share(w.RefitPressurePercent)) { IsRefit = true });
        WhyLines.Add(new(Loc.T("Learn.Why.Whole"), "", Vt(w.TotalVelocityMs), w.Rows.Count > 0 ? Share(WhyChanged.Percent(w.TotalVelocityMs, w.TotalVelocityMs, WhyChanged.MinVelocityMs)) : "–",
            Pt(w.TotalPressureBar), w.Rows.Count > 0 ? Share(WhyChanged.Percent(w.TotalPressureBar, w.TotalPressureBar, WhyChanged.MinPressureBar)) : "–") { IsWhole = true });
        HasWhy = true;
    }

    // ── what each input does ─────────────────────────────────────────────────────────────────────────────────────

    void RunCards()
    {
        if (CurrentLoad() is not { Latest: { } now } s) return;
        if (_cardsFor is { } f && ReferenceEquals(f.Session, s) && ReferenceEquals(f.Sim, now) && Cards.Count > 0) return;
        _cardsFor = (s, now);
        Cards.Clear();
        foreach (var field in InputCurves.Inputs) Cards.Add(new InputCard(field));
        HasCards = now.HasNumbers;
        InputsNote = now.HasNumbers ? "" : Loc.T("Learn.Inputs.NoNumbers");
        if (!now.HasNumbers) return;
        Stop();
        long run = _run;
        var token = (_cancel = new CancellationTokenSource()).Token;
        var load = s.Doc.Snapshot();
        var settings = s.Settings;
        foreach (var c in Cards) { c.Busy = true; ShowCard(c); }
        Working = Fill();

        async Task Fill()
        {
            foreach (var card in Cards.ToList())
            {
                InputCurve? curve = null;
                try { curve = await CurveWork(() => InputCurves.Of(load, now, settings, card.Field, token)); }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive input card failed: {e}"); }
                if (run != _run || !IsOpen) return;   // closed, or a newer run: dropped
                card.Curve = curve;
                card.Ran = true;
                card.Busy = false;
                ShowCard(card);
            }
        }
    }

    void ShowCard(InputCard card)
    {
        card.HasCharts = false;
        card.Chart = TradeChartModel.Empty;
        card.Span = card.ChartName = "";
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        string vName = Loc.T("Explorer.Trade.Axis.Velocity"), pName = Loc.T("Explorer.Trade.Axis.Pressure");
        card.AxisKey = Loc.F("Explorer.Trade.AxisKey", vName, pName);
        card.Note = card.Busy ? Loc.T("Learn.Inputs.Working") : card.Ran && card.Curve == null ? Loc.T("Learn.Inputs.Zero") : "";
        if (card.Curve is not { Drawable: true } curve) return;
        var points = curve.Points.Where(p => p.Valid).ToList();
        double X(double v) => card.Field.Quantity is null ? v : Format.UnitOf(card.Field, _units).FromBase(v);
        string unit = card.Field.Quantity is null ? card.Field.PlainUnit : Format.Label(Format.UnitOf(card.Field, _units));
        string Xt(LadderPoint p) => $"{Canvas.FieldViewModel.Shown(card.Field, p.Value, _units).Text} {unit}".TrimEnd();
        string V(LadderPoint p) => $"{Format.Velocity(p.VelocityMs, _units)} {Format.Label(vu)}";
        string P(LadderPoint p) => $"{Format.Pressure(p.PressureBar, _units)} {Format.Label(pu)}";
        double ceiling = curve.MaxAllowedBar;
        bool Past(LadderPoint p) => ceiling > 0 && p.PressureBar > ceiling;
        TradePoint Point(LadderPoint p, string? own = null) => new(X(p.Value), vu.FromBase(p.VelocityMs), pu.FromBase(p.PressureBar), Past(p),
            string.Join("\n", new[] { own, $"{card.Title} {Xt(p)}", $"{vName} {V(p)}", $"{pName} {P(p)}", Loc.T("Explorer.ModelEstimate") }.OfType<string>()));
        var (a, b) = (points[0], points[^1]);
        card.Span = Loc.F("Learn.Inputs.Span", Xt(a), Xt(b), V(a), V(b), P(a), P(b));
        // velocity in the velocity colour, pressure (second axis) in the pressure colour (2.0 access, U10)
        var series = new List<TradeSeries> { new(0, card.Title, card.Span, points.Select(p => Point(p)).ToList()) { Ink2 = 1 } };
        var mine = curve.Points[curve.Own];
        if (mine.Valid)
            series.Add(new(2, Loc.T("Chart.ThisLoad"), $"{Loc.T("Chart.ThisLoad")}: {Xt(mine)}, {V(mine)}, {P(mine)}. {Loc.T("Explorer.ModelEstimate")}",
                [Point(mine, Loc.T("Chart.ThisLoad"))]));
        card.Chart = new TradeChartModel(series)
        {
            XName = card.Title, XUnit = unit,
            YName = vName, YUnit = Format.Label(vu), Y2Name = pName, Y2Unit = Format.Label(pu),
            Ceiling = ceiling > 0 ? pu.FromBase(ceiling) : double.NaN, CeilingAxis = ceiling > 0 ? 2 : 0,
            CeilingLabel = ceiling > 0 ? Loc.F("Explorer.Trade.CeilingAt", $"{Format.Pressure(ceiling, _units)} {Format.Label(pu)}") : "",
        };
        card.ChartName = $"{card.Title}. {card.Span}";
        card.HasCharts = true;
    }

    /// <summary>Opens the glossary at a card's entry.</summary>
    [RelayCommand]
    public void ShowTerm(InputCard card)
    {
        if (card.Term is not { } t) return;
        GlossSearch = "";
        SelectedTerm = t.Id;
        FillGlossary();
        ChooseTab(Tabs.First(x => x.Id == GlossaryTab));
    }

    // ── glossary ─────────────────────────────────────────────────────────────────────────────────────────────────

    partial void OnGlossSearchChanged(string value) { if (IsOpen) FillGlossary(); }

    void FillGlossary()
    {
        GlossLines.Clear();
        foreach (var t in Glossary.Find(GlossSearch)) GlossLines.Add(new GlossLine(t) { Selected = t.Id == SelectedTerm });
        GlossEmpty = GlossLines.Count == 0;
        GlossCount = GlossEmpty ? Loc.T("Learn.Gloss.None") : Loc.F("Learn.Gloss.Count", GlossLines.Count);
    }

    // ── help ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void ChoosePage(HelpLine line) => ShowPage(line.Id);

    void ShowPage(string id)
    {
        var page = HelpPages.ById(id);
        ShowsTerm = false;
        _termShown = "";
        PageId = page.Id;
        PageIcon = page.Icon;
        foreach (var p in Pages) p.On = p.Id == page.Id;
        Fill(page.Title, HelpSearch.Filled(page, KeyText));
    }

    /// <summary>A glossary entry on the page side, as a hit of the help search opened it.</summary>
    void ShowEntryAsPage(string id)
    {
        if (Glossary.ById(id) is not { } t) { ShowPage(PageId); return; }
        ShowsTerm = true;
        _termShown = t.Id;
        PageIcon = HelpSearch.GlossaryIcon;
        foreach (var p in Pages) p.On = false;
        Fill(t.Term, [t.Text]);
    }

    /// <summary>The title and the paragraphs, every word of the search marked (none while it is too short).</summary>
    void Fill(string title, IReadOnlyList<string> paragraphs)
    {
        string q = Searching ? HelpQuery : "";
        PageTitle = title;
        TitlePieces = HelpSearch.Mark(title, q);
        Paragraphs.Clear();
        Marked.Clear();
        for (int i = 0; i < paragraphs.Count; i++)
        {
            Paragraphs.Add(paragraphs[i]);
            Marked.Add(new MarkedParagraph(i, paragraphs[i], HelpSearch.Mark(paragraphs[i], q)));
        }
    }

    /// <summary>Draws again what the page side shows (the page, or the glossary entry a hit opened).</summary>
    void ShowShown()
    {
        if (ShowsTerm) ShowEntryAsPage(_termShown);
        else ShowPage(PageId);
    }

    // ── help search ───────────────────────────────────────────────────────────────────────────────────

    partial void OnHelpQueryChanged(string value) { if (IsOpen) { FillHits(); ShowShown(); } }

    /// <summary>The hits of the box's words and the count the screen reader hears (a polite live region).</summary>
    void FillHits()
    {
        Hits.Clear();
        HasQuery = HelpSearch.Clean(HelpQuery).Length > 0;
        Searching = HelpSearch.Enough(HelpQuery);
        if (!Searching) { HelpCount = HasQuery ? Loc.T("HelpR79.TooShort") : ""; return; }
        var hits = HelpSearch.Find(HelpQuery, KeyText);
        foreach (var h in hits)
        {
            string title = h.IsGlossary ? Loc.F("HelpR79.InGlossary", h.PageTitle) : h.PageTitle;
            Hits.Add(new HelpHitLine(h, title, Loc.F("HelpR79.HitSpoken", title, h.Plain)));
        }
        HelpCount = hits.Count == 0 ? Loc.T("HelpR79.None") : Loc.F("HelpR79.Count", hits.Count, HelpSearch.PageCount(hits));
    }

    /// <summary>Ctrl+F (⌘F on a Mac) or the palette's line: the help, with the keys in its search box.</summary>
    public void StartSearch()
    {
        if (Tabs.First(t => t.Id == HelpTab) is { } help) ChooseTab(help);
        FocusSearch?.Invoke();
    }

    /// <summary>Shows a hit: its page (or glossary entry) with every word marked, its passage brought into sight.</summary>
    [RelayCommand]
    public void OpenHit(HelpHitLine line)
    {
        if (line.Hit.IsGlossary) ShowEntryAsPage(line.Hit.TermId);
        else ShowPage(line.Hit.PageId);
        ShowBlock?.Invoke(line.Hit.Block);
    }

    /// <summary>Opens the first hit (Enter in the box); false when there is none.</summary>
    public bool OpenFirstHit()
    {
        if (Hits.Count == 0) return false;
        OpenHit(Hits[0]);
        return true;
    }

    /// <summary>The glossary entry shown on the page side, in the glossary itself.</summary>
    [RelayCommand]
    public void ShowShownTerm()
    {
        if (_termShown.Length == 0) return;
        GlossSearch = "";
        SelectedTerm = _termShown;
        FillGlossary();
        ChooseTab(Tabs.First(x => x.Id == GlossaryTab));
    }

    /// <summary>Esc while the help's search box holds words empties it (true); an empty box lets Esc close the sheet.</summary>
    public bool EscapeSearch()
    {
        if (!IsHelpTab || HelpQuery.Length == 0) return false;
        HelpQuery = "";
        return true;
    }

    /// <summary>The key the user has for a KeyMap command now (the shell's <c>KeyHint</c>; "" when it
    /// has none). The shell sets it when it opens the sheet; without it a command's default key is named.</summary>
    public Func<string, string>? KeyHint { get; set; }

    /// <summary>A <c>{{key:ID}}</c> token's text: "" for an ID that is not a command (the filler then says it has no key).</summary>
    string KeyText(string id) =>
        Ogive.Features.Shell.KeyMap.Command(id) is not { } command ? ""
        : KeyHint != null ? KeyHint(id)
        : command.Defaults.Count > 0 ? command.Defaults[0].Text(OperatingSystem.IsMacOS()) : "";
}
