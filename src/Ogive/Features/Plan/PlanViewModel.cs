using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;

namespace Ogive.Features.Plan;

/// <summary>A plan of the open load in the list, kept and updated in place while it is there.</summary>
public sealed partial class PlanRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>The Test plan sheet. From the open load and either its ladder (the Ladder page's steps) or charges
/// the user types, a plan of how many shots each charge gets, fired in sequence or in a randomised order whose seed is
/// shown and printed (the same seed, the same order; Re-roll draws another). The plan prints as a vector PDF with a blank
/// tally grid, A4 or Letter, previewed page by page. Plans live in range-plans.json, a side file linked to the load
/// (<see cref="RangePlans"/>); every change is one step of the sheet's own undo and is written at once. Ogive lists only
/// the charges the user typed or the ladder they built: it never suggests a charge or judges one.</summary>
public sealed partial class PlanViewModel : ObservableObject
{
    SideBook<PlanFile>? _book;
    string _selected = "";
    LoadSession? _session;
    UnitSet _units = UnitSet.Metric;
    (string Name, string Charges, string Shots, string Seed) _stored = ("", "", "", "");
    long _drawn;
    CancellationTokenSource? _cancel;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new plan's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>A new seed (tests set it).</summary>
    public Func<int> NewSeed { get; set; } = RangePlans.NewSeed;
    /// <summary>The ladder's charges (kg, lowest first) for the open load: the Ladder page's steps, else the load's own
    /// saved ladder; null when it has none.</summary>
    public Func<IReadOnlyList<double>?> LadderCharges { get; set; } = () => null;
    /// <summary>True when the ladder's charges were chosen for this load: the load's own saved ladder, or a range the
    /// user set on the Ladder page; false for Ogive's own default range. Only a chosen ladder starts a new plan; any
    /// ladder can still be copied with "From the ladder".</summary>
    public Func<bool> LadderIsChosen { get; set; } = () => false;
    /// <summary>For each of the given charges (kg), whether the simulation puts it over the pressure limit; null when
    /// that cannot be told. Steps over the limit are not copied from the ladder.</summary>
    public Func<IReadOnlyList<double>, IReadOnlyList<bool>?> OverLimit { get; set; } = _ => null;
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

    public ObservableCollection<PlanRow> Plans { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoPlans))] bool _hasPlans;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanMake))] bool _readOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanMake))] bool _hasLoad;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadText = "";

    // the boxes' drafts: what is typed, not yet written
    [ObservableProperty] string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChargesBad))] string _chargesText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShotsBad))] string _shotsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SeedBad))] string _seedText = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsTyped))] bool _isLadder;
    [ObservableProperty] bool _hasLadder;
    [ObservableProperty] string _ladderText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSequence))] bool _isRandom;
    [ObservableProperty] string _countText = "";
    [ObservableProperty] string _orderText = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4), nameof(PreviewHeight))] bool _isLetter;
    [ObservableProperty] byte[]? _pagePicture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoOn))] int _page;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PageText), nameof(CanPage), nameof(CanGoBack), nameof(CanGoOn), nameof(HasPreview))] int _pageCount;

    public bool NoPlans => !HasPlans;
    public bool CanEdit => !ReadOnly;
    public bool CanMake => HasLoad && !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool IsTyped => !IsLadder;
    public bool IsSequence => !IsRandom;
    public bool IsA4 => !IsLetter;
    public bool HasPreview => PageCount > 0;
    public bool CanPage => PageCount > 1;
    public bool CanGoBack => Page > 0;
    public bool CanGoOn => Page < PageCount - 1;
    public string PageText => PageCount > 0 ? Loc.F("Sturdy.PageOf", Page + 1, PageCount) : "";
    public double PreviewHeight { get { var (w, h) = CardPapers.Points(Paper); return Math.Round(220 * h / w) + 2; } }
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public string ChargeUnit => Format.Label(Format.ChargeUnit(_units));
    public string ChargesHint => Loc.F("Plan.ChargesHint", ChargeUnit);
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";

    public bool ChargesBad => IsTyped && HasSelected && RangePlans.ParseCharges(ChargesText, Format.ChargeUnit(_units), Loc.Culture) == null;
    public bool ShotsBad => HasSelected && ParseShots(ShotsText) == null;
    public bool SeedBad => HasSelected && IsRandom && ParseSeed(SeedText) == null;

    /// <summary>The data as it is now (tests).</summary>
    public PlanFile? Data => _book?.Data;
    /// <summary>The chosen plan (tests).</summary>
    public RangePlan? Selected => _book is { } b ? RangePlans.Find(b.Data, _selected) : null;

    /// <summary>Opens on the open load's plans (the newest chosen); <paramref name="session"/> null or not saved: the
    /// sheet says why no plan can be made.</summary>
    public void Open(LoadSession? session, UnitSet units, CardPaper paper)
    {
        _session = session;
        _units = units;
        OnPropertyChanged(nameof(ChargeUnit));   // the sheet was bound before any load was open
        OnPropertyChanged(nameof(ChargesHint));
        _selected = "";
        IsLetter = paper == CardPaper.Letter;
        _book ??= OpenBook();
        SayNotice();   // read first for Range days or the Import sheet before the notice could be said
        IsOpen = true;
        Page = 0;
        Reload();
        if (Plans.Count > 0) { _selected = Plans[^1].Id; Reload(); }
    }

    /// <summary>Closes the sheet when what was typed is written. A box that does not read keeps the sheet open on what was
    /// typed, the box marked; a write that was refused was already said, and the sheet closes (R1).</summary>
    [RelayCommand]
    public void Close()
    {
        // a box that does not read keeps the sheet open, marked; a write that failed closes it (the edit is dropped and
        // "could not be written, so nothing was changed" was said): a full disk or a lost folder never traps the sheet
        // or the quit
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
        ++_drawn;   // a page still being drawn is dropped
        _cancel?.Cancel();
        (PagePicture, PageCount, Page) = (null, 0, 0);
        _session = null;
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        OnPropertyChanged(nameof(ChargesHint));
        OnPropertyChanged(nameof(PageText));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        OnPropertyChanged(nameof(ChargeUnit));
        OnPropertyChanged(nameof(ChargesHint));
        if (IsOpen) Reload();
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && (Name, ChargesText, ShotsText, SeedText) != _stored;

    static int? ParseShots(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 1 && v <= RangePlans.MaxShots && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    static int? ParseSeed(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= RangePlans.MinSeed && v <= RangePlans.MaxSeed && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    string ChargesShown(RangePlan p) => string.Join("; ", p.Charges.Select(c => Format.Charge(c.MassKg, _units)));
    string ChargeShown(double kg) => Format.Charge(kg, _units) + " " + ChargeUnit;
    static string SeedShown(int seed) => seed.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Writes what was typed in the boxes as one undo step; the sheet calls it as a box is left. A box that does
    /// not read (charges that are not charges, shots or a seed out of range) is not written and stays marked. True when
    /// it was written or there was nothing to write; false when a box did not read or the write was refused.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        var p = Selected;
        if (p == null) return true;
        string name = Name;
        var charges = p.Source == RangePlan.Typed ? RangePlans.ParseCharges(ChargesText, Format.ChargeUnit(_units), Loc.Culture) : null;
        bool chargesChanged = p.Source == RangePlan.Typed && ChargesText != _stored.Charges;
        int? shots = ParseShots(ShotsText), seed = ParseSeed(SeedText);
        bool seedChanged = SeedText != _stored.Seed;
        var keep = (Name, ChargesText, ShotsText, SeedText);
        bool done = Change(f =>
        {
            if (RangePlans.Find(f, id) is not { } plan) return;
            plan.Name = name;
            if (chargesChanged && charges != null) plan.Charges = charges.Select(kg => new PlanCharge { MassKg = kg }).ToList();
            if (shots is { } n) plan.Shots = n;
            if (seedChanged && seed is { } s) plan.Seed = s;
        });
        if (done && (!chargesChanged || charges != null) && shots != null && (!seedChanged || seed != null)) return true;
        (Name, ChargesText, ShotsText, SeedText) = keep;   // a refused write, or a box that does not read: what was typed stays
        return false;
    }

    /// <summary>The last write was refused (Close then closes rather than trapping the sheet: R1).</summary>
    bool _writeFailed;

    bool Change(Action<PlanFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Plan.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    void Reload()
    {
        if (_book is not { } book) return;
        var link = _session != null ? LoadLinks.For(_session) : null;
        HasLoad = link != null;
        LoadText = _session == null ? Loc.T("Plan.NoLoad") : link == null ? Loc.T("Plan.LoadNotSaved") : Loc.F("Plan.ForLoad", _session.Title);
        var mine = link != null ? RangePlans.For(book.Data, link) : [];
        if (mine.All(p => p.Id != _selected)) _selected = mine.Count > 0 ? mine[^1].Id : "";
        for (int i = Plans.Count - 1; i >= 0; i--)
            if (mine.All(p => p.Id != Plans[i].Id)) Plans.RemoveAt(i);
        for (int i = 0; i < mine.Count; i++)
        {
            var p = mine[i];
            int at = -1;
            for (int j = 0; j < Plans.Count; j++) if (Plans[j].Id == p.Id) { at = j; break; }
            PlanRow row;
            if (at < 0) Plans.Insert(i, row = new PlanRow(p.Id));
            else { row = Plans[at]; if (at != i) Plans.Move(at, i); }
            row.Title = Title(p);
            row.Detail = string.Join(" · ", new[] { EntryDates.Show(p.Created, Loc.Culture), Loc.F("Plan.RowCount", p.Charges.Count, p.Shots) }.Where(x => x.Trim().Length > 0));
            row.On = p.Id == _selected;
        }
        HasPlans = mine.Count > 0;
        var sel = RangePlans.Find(book.Data, _selected);
        HasSelected = sel != null;
        var ladder = LadderCharges();
        HasLadder = ladder is { Count: > 0 };
        if (sel != null)
        {
            IsLadder = sel.Source == RangePlan.FromLadder;
            IsRandom = sel.Order == RangePlan.Randomised;
            _stored = (sel.Name, ChargesShown(sel), sel.Shots.ToString(Loc.Culture), SeedShown(sel.Seed));
            (Name, ChargesText, ShotsText, SeedText) = _stored;
            LadderText = IsLadder ? (sel.Charges.Count > 0 ? Loc.F("Plan.LadderCharges", ChargesShown(sel), ChargeUnit) : Loc.T("Plan.LadderEmpty"))
                : HasLadder ? Loc.T("Plan.LadderReady") : Loc.T("Plan.NoLadder");
            CountText = Loc.F("Plan.Count", sel.Charges.Count, sel.Shots, RangePlans.TotalShots(sel));
            OrderText = IsRandom ? Loc.F("Plan.SeedNote", SeedShown(sel.Seed)) : Loc.T("Plan.SequenceNote");
        }
        else
        {
            _stored = ("", "", "", "");
            (Name, ChargesText, ShotsText, SeedText) = _stored;
            (LadderText, CountText, OrderText) = ("", "", "");
            (IsLadder, IsRandom) = (false, false);
        }
        OnPropertyChanged(nameof(ChargesBad));
        OnPropertyChanged(nameof(ShotsBad));
        OnPropertyChanged(nameof(SeedBad));
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        Preview();
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    static string Title(RangePlan p) => p.Name.Trim().Length > 0 ? p.Name : Loc.T("Plan.Unnamed");

    // ── the printed sheet ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The chosen plan as the PDF prints it, in the user's language and units; null when none is chosen.</summary>
    public PlanSheet? Sheet()
    {
        if (Selected is not { } p) return null;
        var s = _session;
        var summary = new List<(string, string)>();
        if (s != null)
        {
            var id = LoadLinks.IdentityOf(s);
            string Of(FieldDef f) { double v = s.GetBase(f); var u = Format.UnitOf(f, _units); return v > 0 && double.IsFinite(v) ? Format.In(v, u) + " " + Format.Label(u) : ""; }
            string weight = Of(Fields.BulletWeight);
            foreach (var (key, value) in new[]
            {
                ("Plan.Pdf.Caliber", id.Caliber),
                ("Plan.Pdf.Bullet", string.Join(" ", new[] { id.Bullet, weight }.Where(x => x.Length > 0))),
                ("Plan.Pdf.Powder", id.Powder),
                ("Plan.Pdf.Oal", Of(Fields.Oal)),
                ("Plan.Pdf.Barrel", Of(Fields.BarrelLength)),
            })
                if (value.Trim().Length > 0) summary.Add((Loc.T(key), value.Trim()));
        }
        var order = RangePlans.Order(p);
        var rows = order.Select((shot, i) => new PlanSheetRow(i + 1, ChargeShown(p.Charges[shot.Charge].MassKg), Loc.F("Plan.Pdf.ShotOf", shot.Shot, p.Shots),
            p.Order == RangePlan.InSequence && i > 0 && order[i - 1].Charge != shot.Charge)).ToList();
        bool random = p.Order == RangePlan.Randomised;
        string seed = SeedShown(p.Seed);
        string footer = string.Join(" · ", new[] { Title(p), random ? Loc.F("Plan.Pdf.SeedShort", seed) : Loc.T("Plan.Pdf.SequenceShort"), EntryDates.Show(p.Created, Loc.Culture) }
            .Where(x => x.Trim().Length > 0));
        return new(Title(p), s?.Title ?? p.Load.FileName, summary,
            random ? Loc.F("Plan.Pdf.Randomised", seed) : Loc.T("Plan.Pdf.InSequence"),
            Loc.F("Plan.Count", p.Charges.Count, p.Shots, RangePlans.TotalShots(p)),
            Loc.F("Plan.Pdf.Velocity", Format.Label(_units.Result(Quantity.Velocity))), footer, rows);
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
        int count = PlanPdf.PageCount(sheet, paper);
        PageCount = count;
        if (Page > count - 1) Page = count - 1;
        int page = Page;
        var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        Previewing = Task.Run(() =>
        {
            byte[]? png;
            try { png = PlanPdf.PagePng(sheet, paper, page, PreviewPixels, token); }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError($"Ogive plan preview failed: {e}");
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

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    void Select(PlanRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Page = 0;
        Reload();
    }

    /// <summary>A new plan for the open load: the ladder's charges when the ladder was chosen for the load (its saved
    /// ladder, or a range the user set), else none yet to type; five shots each, in sequence, with a seed ready for a
    /// randomised order. Ogive's own default range is never copied unasked.</summary>
    [RelayCommand]
    public void NewPlan()
    {
        if (_session is not { } s || LoadLinks.For(s) is not { } link || ReadOnly) return;
        Commit();
        string id = RangePlans.NewId();
        var today = Today().ToDateTime(TimeOnly.MinValue);
        int over = 0;
        var charges = LadderIsChosen() && LadderCharges() is { Count: > 0 } ladder ? Copyable(ladder, out over) : [];
        bool fromLadder = charges.Count > 0;
        var plan = new RangePlan
        {
            Id = id, Name = Loc.F("Plan.NewName", EntryDates.Show(EntryDates.Stored(today), Loc.Culture)), Created = EntryDates.Stored(today), Load = link,
            Source = fromLadder ? RangePlan.FromLadder : RangePlan.Typed, Seed = RangePlans.TidySeed(NewSeed()),
            Charges = charges,
        };
        if (Change(f => f.Plans.Add(plan)))
        {
            _selected = id;
            Page = 0;
            Reload();
            if (over > 0) Say?.Invoke(Loc.F("Plan.LadderOverLimit", over));
        }
    }

    /// <summary>The ladder's charges a plan takes: good masses, at most <see cref="RangePlans.MaxCharges"/>, without the
    /// steps the simulation puts over the pressure limit (<paramref name="over"/> counts them). A printed plan never
    /// carries a step the Ladder page marks as over the limit.</summary>
    List<PlanCharge> Copyable(IReadOnlyList<double> ladder, out int over)
    {
        var good = ladder.Where(RangePlans.GoodMass).ToList();
        var marks = OverLimit(good);
        if (marks == null || marks.Count != good.Count) marks = null;
        over = marks?.Count(m => m) ?? 0;
        return good.Where((_, i) => marks == null || !marks[i]).Take(RangePlans.MaxCharges).Select(kg => new PlanCharge { MassKg = kg }).ToList();
    }

    [RelayCommand]
    public void DeletePlan()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => RangePlans.Delete(f, id))) Say?.Invoke(Loc.T("Plan.Deleted"));
    }

    /// <summary>The charges come from the ladder: its steps as they are now are copied into the plan, but for steps over
    /// the pressure limit, which are left out and counted in a notice. Nothing is changed when every step is over it.</summary>
    [RelayCommand]
    public void UseLadder()
    {
        if (!HasSelected) return;
        Commit();
        var ladder = LadderCharges();
        if (ladder is not { Count: > 0 }) { Say?.Invoke(Loc.T("Plan.NoLadder")); Reload(); return; }
        string id = _selected;
        var charges = Copyable(ladder, out int over);
        if (charges.Count == 0 && over > 0) { Say?.Invoke(Loc.F("Plan.LadderOverLimit", over)); Reload(); return; }
        if (Change(f => { if (RangePlans.Find(f, id) is { } p) { p.Source = RangePlan.FromLadder; p.Charges = charges; } }) && over > 0)
            Say?.Invoke(Loc.F("Plan.LadderOverLimit", over));
    }

    /// <summary>The charges are typed: the plan's charges stay, now in the box to change.</summary>
    [RelayCommand]
    public void UseTyped()
    {
        if (!HasSelected || IsTyped) return;
        Commit();
        string id = _selected;
        Change(f => { if (RangePlans.Find(f, id) is { } p) p.Source = RangePlan.Typed; });
    }

    [RelayCommand] public void InSequence() => SetOrder(RangePlan.InSequence);
    [RelayCommand] public void Randomise() => SetOrder(RangePlan.Randomised);

    void SetOrder(string order)
    {
        if (!HasSelected || Selected?.Order == order) return;
        Commit();
        string id = _selected;
        Change(f => { if (RangePlans.Find(f, id) is { } p) p.Order = order; });
    }

    /// <summary>Another seed, so another randomised order (the old one comes back with Undo, or by typing its seed).</summary>
    [RelayCommand]
    public void Reroll()
    {
        if (!HasSelected) return;
        Commit();
        string id = _selected;
        int old = Selected?.Seed ?? 0, seed = RangePlans.TidySeed(NewSeed());
        for (int i = 0; i < 4 && seed == old; i++) seed = RangePlans.TidySeed(NewSeed());
        if (Change(f => { if (RangePlans.Find(f, id) is { } p) { p.Seed = seed; p.Order = RangePlan.Randomised; } }))
            Say?.Invoke(Loc.F("Plan.Rerolled", SeedShown(seed)));
    }

    [RelayCommand] public void MoreShots() => StepShots(1);
    [RelayCommand] public void FewerShots() => StepShots(-1);

    void StepShots(int by)
    {
        if (!HasSelected) return;
        Commit();
        string id = _selected;
        int now = Selected?.Shots ?? RangePlans.DefaultShots, next = Math.Clamp(now + by, 1, RangePlans.MaxShots);
        if (next != now) Change(f => { if (RangePlans.Find(f, id) is { } p) p.Shots = next; });
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Plan.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Plan.NotWritten"), problem);
        Reload();
    }

    // ── the PDF ──────────────────────────────────────────────────────────────────────────────────────────────

    string FileNameOf(PlanSheet sheet) => Format.FileName(Loc.F("Plan.FileName", sheet.Title), "Plan") + ".pdf";

    /// <summary>Saves the plan's PDF where the user picks (written off the screen's thread, whole or not at all).</summary>
    [RelayCommand]
    public async Task SavePdf()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Card.StillWriting")); return; }
        if (Sheet() is not { Rows.Count: > 0 } sheet) { Say?.Invoke(Loc.T("Plan.NothingToPrint")); return; }
        if (PickSave == null || await PickSave(Loc.T("Plan.SaveTitle"), FileNameOf(sheet)) is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => PlanPdf.Write(sheet, path, paper));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    /// <summary>Prints the plan as the card prints: the PDF in a temp folder of its own, handed to the system (Windows
    /// prints it; the other platforms open it to print).</summary>
    [RelayCommand]
    public async Task Print()
    {
        Commit();
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Card.StillWriting")); return; }
        if (Sheet() is not { Rows.Count: > 0 } sheet) { Say?.Invoke(Loc.T("Plan.NothingToPrint")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(FileNameOf(sheet));
            Writing = Task.Run(() => PlanPdf.Write(sheet, path, paper));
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

    // ── for the import ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The load's newest plan with charges, for the Import sheet's offer (the side file is read the first time).</summary>
    public RangePlan? LatestFor(LoadSession session)
    {
        if (LoadLinks.For(session) is not { } link) return null;
        _book ??= OpenBook();
        return RangePlans.Latest(_book.Data, link) is { } p ? SideStore.Copy(new PlanFile { Plans = [p] }).Plans[0] : null;
    }

    // ── for a range day ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The plans with charges of a load, oldest first, as (id, title), for a range day to link to (the side file
    /// is read the first time). The same load as <see cref="RangePlans.For"/> finds it: by path, or else by fingerprint.</summary>
    public IReadOnlyList<(string Id, string Title)> ChoicesFor(LoadLink? load)
    {
        if (load == null) return [];
        _book ??= OpenBook();
        return RangePlans.For(_book.Data, load).Where(p => p.Charges.Count > 0).Select(p => (p.Id, Title(p))).ToList();
    }

    /// <summary>A plan's title from its id, as the sheet shows it; null when no plan has that id.</summary>
    public string? TitleOf(string id)
    {
        if (id.Length == 0) return null;
        _book ??= OpenBook();
        return RangePlans.Find(_book.Data, id) is { } p ? Title(p) : null;
    }

    // the side file's notice (a damaged file repaired, a file that only reads) not yet said
    string? _unsaid;

    /// <summary>Reads the side file. Its notice is said at once when the sheet can say it, else the next time the sheet
    /// opens: exactly once, whether the sheet, Range days or the Import sheet read the file first.</summary>
    SideBook<PlanFile> OpenBook()
    {
        var book = RangePlans.Open(Store());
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
