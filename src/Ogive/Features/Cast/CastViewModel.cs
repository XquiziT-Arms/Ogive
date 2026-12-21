using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Cast;

/// <summary>A casting in the list, kept and updated in place while it is there.</summary>
public sealed partial class CastRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>One of a few kinds (cooling, coat, leading level), as a choice.</summary>
public sealed partial class CastChoice(string group, string kind) : ObservableObject
{
    public string Group { get; } = group;
    public string Kind { get; } = kind;
    public string Title => Loc.T($"Cast.{Group}.{(Kind.Length == 0 ? "unsaid" : Kind)}");
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A slug as a choice for the casting ("" = none), and as a row of the slug list.</summary>
public sealed partial class CastSlugRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    public string Spoken => Detail.Length > 0 ? $"{Title}, {Detail}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>A weighed bullet of the casting's lot, in the shown unit.</summary>
public sealed record CastWeightRow(int No, string NoText, string Weight, string Spoken);

/// <summary>A leading note of the open load.</summary>
public sealed record LeadingNoteRow(string Id, string Date, string Level, string Mix, string Text, bool Heavy, string Spoken);

/// <summary>The Cast bullets sheet. The user's alloy log (each casting's mix, hardness, how it was
/// cooled and its date, the size it was sized to, gas check and lube or powder coat), held against the barrel slugs they
/// measured (throat and groove); the measured weights of each casting, kept as a bullet lot in bullets.json; the
/// old hardness rule of thumb beside the open load's peak pressure from GMP's engine (labelled a rule of thumb, the peak a
/// model estimate); and leading notes kept per load. GMP's bullet data and engine are used as they are: Ogive has no
/// friction model of its own. Not load advice. Everything lives in cast.json (and the weights in bullets.json), side files
/// (<see cref="SideStore"/>), never in the load; every change is one undo step of the sheet and is written at once.</summary>
public sealed partial class CastViewModel : ObservableObject
{
    SideBook<CastFile>? _book;
    SideBook<BulletFile>? _ownBullets;
    string _cast = "";
    (string Mix, string Date, string Bhn, string Sized, string CoatName, string Notes) _stored = ("", "", "", "", "", "");
    LoadSession? _watched;
    UnitSet _units = UnitSet.Metric;
    // which file each step of this sheet was made in (true: bullets.json), newest last; started afresh as the sheet opens
    readonly List<bool> _undoIn = [], _redoIn = [];

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new casting's and note's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    /// <summary>The bullet lots as the Bullets sheet holds them (the shell gives its book, so both sheets share one
    /// undo and one copy of the file); null: the sheet opens bullets.json itself.</summary>
    public Func<SideBook<BulletFile>>? BulletBook { get; set; }
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public ObservableCollection<CastRow> Casts { get; } = [];
    public ObservableCollection<CastSlugRow> Slugs { get; } = [];
    public ObservableCollection<CastSlugRow> SlugChoices { get; } = [];
    public ObservableCollection<CastWeightRow> Weights { get; } = [];
    public ObservableCollection<LeadingNoteRow> Notes { get; } = [];
    public IReadOnlyList<CastChoice> Coolings { get; } = CastEntry.Coolings.Select(k => new CastChoice("Cooling", k)).ToList();
    public IReadOnlyList<CastChoice> Coats { get; } = CastEntry.Coats.Select(k => new CastChoice("Coat", k)).ToList();
    public IReadOnlyList<CastChoice> Levels { get; } = LeadingNote.Levels.Select(k => new CastChoice("Level", k)).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoCasts))] bool _hasCasts;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the casting's boxes
    [ObservableProperty] string _mix = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DateBad))] string _dateText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BhnBad))] string _bhnText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SizedBad))] string _sizedText = "";
    [ObservableProperty] string _coatName = "";
    [ObservableProperty] string _notesText = "";
    [ObservableProperty] bool _gasCheck;

    // sizing against the slug
    [ObservableProperty] bool _hasSlugs;
    [ObservableProperty] string _sizingText = "";
    [ObservableProperty] string _sizingFact = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewThroatBad))] string _newThroat = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewGrooveBad))] string _newGroove = "";
    [ObservableProperty] string _newSlugName = "";

    // the weights
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewWeightBad))] string _newWeight = "";
    [ObservableProperty] bool _hasWeights;
    [ObservableProperty] string _weightStats = "";
    [ObservableProperty] string _lotText = "";

    // hardness and the open load
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _canNote;
    [ObservableProperty] string _loadText = "";
    [ObservableProperty] string _ruleText = "";
    [ObservableProperty] string _modelText = "";
    [ObservableProperty] string _compareText = "";
    [ObservableProperty] string _bulletDataText = "";
    [ObservableProperty] string _engineText = "";

    // the leading notes
    [ObservableProperty] string _newNote = "";
    [ObservableProperty] string _newLevel = LeadingNote.None;
    [ObservableProperty] bool _hasNotes;

    public bool NoCasts => !HasCasts;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public string LengthUnit => Format.Label(LengthDef);
    public string WeightUnit => Format.Label(WeightDef);
    public string SelectedId => _cast;
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public CastFile? Data => _book?.Data;

    public bool DateBad => DateText.Trim().Length > 0 && EntryDates.Store(DateText, Loc.Culture) == null;
    public bool BhnBad => BhnText.Trim().Length > 0 && ParseBhn(BhnText) == null;
    public bool SizedBad => Bad(SizedText, LengthDef, CastLog.DiameterOk);
    public bool NewThroatBad => Bad(NewThroat, LengthDef, CastLog.DiameterOk);
    public bool NewGrooveBad => Bad(NewGroove, LengthDef, CastLog.DiameterOk);
    public bool NewWeightBad => Bad(NewWeight, WeightDef, BulletLots.WeightOk);

    UnitDef LengthDef => Format.UnitOf(Fields.Oal, _units);
    UnitDef WeightDef => Format.UnitOf(Fields.BulletWeight, _units);
    int Fine => LengthDef.Decimals + 1;

    static bool Bad(string text, UnitDef unit, Func<double, bool> ok) => text.Trim().Length > 0 && Parse(text, unit, ok) == null;

    static double? Parse(string text, UnitDef unit, Func<double, bool> ok)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double b = unit.ToBase(v);
        return ok(b) ? b : null;
    }

    static double? ParseBhn(string text) => Format.TryParseShown(text, Loc.Culture, out double v) && CastLog.BhnOk(v) ? v : null;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        Current();
        _undoIn.Clear();
        _redoIn.Clear();
        Watch(CurrentLoad());
        if (NewLevel.Length == 0) NewLevel = LeadingNote.None;
        Reload();
        IsOpen = true;
    }

    /// <summary>The alloy log as it is now, read the first time it is asked.</summary>
    public CastFile Current()
    {
        if (_book == null)
        {
            _book = CastLog.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    /// <summary>The bullet lots the weights go into: the Bullets sheet's book, or one of the sheet's own.</summary>
    SideBook<BulletFile> Bullets => BulletBook?.Invoke() ?? (_ownBullets ??= BulletLots.Open(Store()));

    void Watch(LoadSession? s)
    {
        if (ReferenceEquals(s, _watched)) return;
        if (_watched != null) _watched.Simulated -= OnSimulated;
        _watched = s;
        if (s != null) s.Simulated += OnSimulated;
    }

    void OnSimulated(Simulation _)
    {
        if (IsOpen) ShowLoad();
    }

    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
        Watch(null);
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        foreach (var c in Coolings.Concat(Coats).Concat(Levels)) c.Relocalize();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        if (IsOpen) Commit();
        _units = units;
        UnitsChanged();
        (NewThroat, NewGroove, NewWeight) = ("", "", "");
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(WeightUnit));
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && (Mix, DateText, BhnText, SizedText, CoatName, Lines(NotesText)) != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Writes what was typed in the casting's boxes as one undo step; the sheet calls it as a box is left. A value
    /// that does not read is not written and stays in its box marked. True when the boxes were written or there was nothing
    /// to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _cast, mix = Mix, coatName = CoatName, notes = Lines(NotesText);
        string? date = DateText.Trim().Length == 0 ? "" : EntryDates.Store(DateText, Loc.Culture);
        double? bhn = BhnText.Trim().Length == 0 ? null : ParseBhn(BhnText);
        double? sized = SizedText.Trim().Length == 0 ? null : Parse(SizedText, LengthDef, CastLog.DiameterOk);
        bool keepBhn = BhnBad, keepSized = SizedBad, keepDate = date == null;
        bool reads = !keepBhn && !keepSized && !keepDate;
        var keep = (Mix, DateText, BhnText, SizedText, CoatName, NotesText);
        bool done = Change(f =>
        {
            if (CastLog.Find(f, id) is not { } c) return;
            (c.Mix, c.CoatName, c.Notes) = (mix, coatName, notes);
            if (!keepDate) c.Date = date!;
            if (!keepBhn) c.Bhn = bhn;
            if (!keepSized) c.SizedM = sized;
        });
        if (done && reads) return true;
        (Mix, DateText, BhnText, SizedText, CoatName, NotesText) = keep;
        return false;
    }

    bool _writeFailed;

    bool Change(Action<CastFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool stepped = false;
        void Stepped() => stepped = true;
        _book.Changed += Stepped;
        bool done;
        Exception? problem;
        try { done = _book.Change(edit, out problem); }
        finally { _book.Changed -= Stepped; }
        if (stepped) { _undoIn.Add(false); _redoIn.Clear(); }
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Cast.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string? _bulletsNotice;

    bool ChangeBullets(Action<BulletFile> edit)
    {
        var book = Bullets;
        if (book.ReadOnly) { Say?.Invoke(Loc.T("Cast.BulletsReadOnly")); return false; }
        bool stepped = false;
        void Stepped() => stepped = true;
        book.Changed += Stepped;
        bool done;
        Exception? problem;
        try { done = book.Change(edit, out problem); }
        finally { book.Changed -= Stepped; }
        if (stepped) { _undoIn.Add(true); _redoIn.Clear(); }
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Cast.NotWritten"), problem);
        if (book.Notice is { } n && n != _bulletsNotice) { _bulletsNotice = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string CastTitle(CastEntry c) => c.Mix.Trim().Length > 0 ? c.Mix : Loc.T("Cast.Unnamed");
    string Len(double m) => $"{Format.In(m, LengthDef, Fine)} {LengthUnit}";
    string SignedLen(double m) => Format.Signed(Format.In(m, LengthDef, Fine)) + " " + LengthUnit;
    string Mass(double kg) => $"{Format.In(kg, WeightDef)} {WeightUnit}";
    string Bhn(double b) => Format.Number(b, b == Math.Round(b) ? 0 : 1);

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        if (f.Casts.All(c => c.Id != _cast)) _cast = f.Casts.Count > 0 ? f.Casts[^1].Id : "";
        Sync(Casts, f.Casts.Select(c => c.Id).ToList(), id => new CastRow(id), r => r.Id);
        foreach (var row in Casts)
        {
            var c = CastLog.Find(f, row.Id)!;
            row.Title = CastTitle(c);
            row.Detail = string.Join(" · ", new[]
            {
                EntryDates.Show(c.Date, Loc.Culture),
                c.Bhn is { } b ? Loc.F("Cast.BhnShort", Bhn(b)) : "",
                c.Cooling.Length > 0 ? Loc.T("Cast.Cooling." + c.Cooling) : "",
            }.Where(x => x.Trim().Length > 0));
            row.On = row.Id == _cast;
        }
        HasCasts = f.Casts.Count > 0;
        var sel = CastLog.Find(f, _cast);
        HasSelected = sel != null;
        _stored = sel == null ? ("", "", "", "", "", "")
            : (sel.Mix, EntryDates.Show(sel.Date, Loc.Culture), sel.Bhn is { } h ? Format.Editable(Bhn(h)) : "",
               sel.SizedM is { } s ? Format.Editable(Format.In(s, LengthDef, Fine)) : "", sel.CoatName, sel.Notes);
        (Mix, DateText, BhnText, SizedText, CoatName, NotesText) = _stored;
        GasCheck = sel?.GasCheck ?? false;
        foreach (var c in Coolings) c.On = sel != null && c.Kind == sel.Cooling;
        foreach (var c in Coats) c.On = sel != null && c.Kind == sel.Coat;
        foreach (var c in Levels) c.On = c.Kind == NewLevel;

        Sync(Slugs, f.Slugs.Select(s => s.Id).ToList(), id => new CastSlugRow(id), r => r.Id);
        foreach (var row in Slugs) Fill(row, CastLog.FindSlug(f, row.Id)!, false);
        HasSlugs = f.Slugs.Count > 0;
        Sync(SlugChoices, new[] { "" }.Concat(f.Slugs.Select(s => s.Id)).ToList(), id => new CastSlugRow(id), r => r.Id);
        foreach (var row in SlugChoices)
        {
            if (row.Id.Length == 0) { row.Title = Loc.T("Cast.NoSlug"); row.Detail = ""; }
            else Fill(row, CastLog.FindSlug(f, row.Id)!, true);
            row.On = sel != null && row.Id == sel.Slug;
        }
        ShowSizing(sel, sel == null ? null : CastLog.FindSlug(f, sel.Slug));
        ShowWeights(sel);
        ShowLoad();
        CanUndo = !ReadOnly && (_undoIn.Count > 0 || book.CanUndo);
        CanRedo = !ReadOnly && (_redoIn.Count > 0 || book.CanRedo);
        Reloaded?.Invoke();
    }

    void Fill(CastSlugRow row, CastSlug s, bool choice)
    {
        row.Title = s.Name.Trim().Length > 0 ? s.Name : Loc.T("Cast.UnnamedSlug");
        row.Detail = string.Join(" · ", new[]
        {
            s.ThroatM is { } t ? Loc.F("Cast.ThroatShort", Len(t)) : "",
            s.GrooveM is { } g ? Loc.F("Cast.GrooveShort", Len(g)) : "",
        }.Where(x => x.Length > 0));
        if (!choice) row.On = false;
    }

    // the rows of a list follow the ids in order, kept in place when they stay
    static void Sync<T>(ObservableCollection<T> rows, IReadOnlyList<string> ids, Func<string, T> make, Func<T, string> idOf)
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

    void ShowSizing(CastEntry? c, CastSlug? slug)
    {
        if (c == null) { (SizingText, SizingFact) = ("", ""); return; }
        if (c.SizedM == null) { (SizingText, SizingFact) = (Loc.T("Cast.SizingNoSize"), ""); return; }
        if (slug == null) { (SizingText, SizingFact) = (Loc.T("Cast.SizingNoSlug"), ""); return; }
        var s = CastNotes.Sizing(c, slug);
        var parts = new List<string>();
        if (s.OverGrooveM is { } g) parts.Add(Loc.F("Cast.OverGroove", SignedLen(g)));
        if (s.OverThroatM is { } t) parts.Add(Loc.F("Cast.OverThroat", SignedLen(t)));
        SizingText = parts.Count > 0 ? string.Join("\n", parts) : Loc.T("Cast.SizingSlugEmpty");
        SizingFact = s.OverThroat ? Loc.T("Cast.LargerThanThroat") : s.NotOverGroove ? Loc.T("Cast.NotOverGroove") : "";
    }

    void ShowWeights(CastEntry? c)
    {
        Weights.Clear();
        var lot = c == null || c.BulletLot.Length == 0 ? null : BulletLots.Find(Bullets.Data, c.BulletLot);
        if (lot != null)
            foreach (var p in lot.Pieces.Where(p => p.WeightKg != null).OrderBy(p => p.No))
            {
                string w = Format.In(p.WeightKg!.Value, WeightDef);
                Weights.Add(new(p.No, p.No.ToString(Loc.Culture), w, $"{Loc.F("Cast.PieceNo", p.No)}, {w} {WeightUnit}"));
            }
        HasWeights = Weights.Count > 0;
        LotText = c == null ? "" : lot != null ? Loc.F("Cast.IntoLot", lot.Name.Trim().Length > 0 ? lot.Name : Loc.T("Bullets.Unnamed"))
            : c.BulletLot.Length > 0 ? Loc.T("Cast.LotGone") : Loc.T("Cast.LotNew");
        if (CastNotes.Weights(lot) is { } st)
        {
            int d = WeightDef.Decimals + 1;
            string sd = st.Sd is { } s ? $"{Format.Number(WeightDef.FromBase(s) - WeightDef.FromBase(0), d)} {WeightUnit}" : "–";   // no SD under two pieces
            string spread = Format.Number(WeightDef.FromBase(st.Max) - WeightDef.FromBase(st.Min), d);
            WeightStats = Loc.F("Cast.WeightStats", st.Count, Mass(st.Mean), sd, $"{spread} {WeightUnit}");
        }
        else WeightStats = "";
    }

    void ShowLoad()
    {
        var s = CurrentLoad();
        HasLoad = s != null;
        var link = s == null ? null : LoadLinks.For(s);
        CanNote = link != null && HasSelected && !ReadOnly;
        LoadText = s == null ? Loc.T("Cast.NoLoad") : link == null ? Loc.T("Cast.LoadNotSaved") : Loc.F("Cast.ForLoad", s.Title);
        var sel = _book == null ? null : CastLog.Find(_book.Data, _cast);
        string unit = Format.Label(_units.Result(Quantity.Pressure));
        RuleText = sel?.Bhn is { } b ? Loc.F("Cast.Rule", Bhn(b), $"{Format.Pressure(CastNotes.RuleOfThumbBar(b), _units)} {unit}")
            : sel != null ? Loc.T("Cast.RuleNoBhn") : "";
        var sim = s?.Latest;
        ModelText = s == null ? "" : CastNotes.ModelPeakBar(sim) is { } peak
            ? Loc.F("Cast.ModelPeak", $"{Format.Pressure(peak, _units)} {unit}") : Loc.T("Cast.ModelNone");
        CompareText = CastNotes.Hardness(sel?.Bhn, sim) is { } h
            ? Loc.F(h.Over >= 0 ? "Cast.CompareAbove" : "Cast.CompareBelow", Format.Percent(Math.Abs(h.Over))) : "";
        if (s == null) { BulletDataText = ""; EngineText = ""; }
        else
        {
            var (d, r) = CastNotes.BulletData(s);
            BulletDataText = Loc.F("Cast.BulletData", d is { } dd ? Len(dd) : Loc.T("Cast.NotSet"),
                r is { } rr ? $"{Format.Pressure(rr, _units)} {unit}" : Loc.T("Cast.NotSet"));
            EngineText = sim is { Bnp1: true } ? Loc.T("Cast.EngineBnp1") : Loc.T("Cast.EngineGordon");
        }
        Notes.Clear();
        if (link != null && _book != null)
            foreach (var n in CastLog.NotesOf(_book.Data, link))
            {
                string level = Loc.T("Cast.Level." + n.Level), date = EntryDates.Show(n.Date, Loc.Culture);
                Notes.Add(new(n.Id, date, level, n.Mix, n.Text, n.Level == LeadingNote.Heavy,
                    string.Join(", ", new[] { date, level, n.Mix, n.Text }.Where(x => x.Trim().Length > 0))));
            }
        HasNotes = Notes.Count > 0;
    }

    // ── changes ────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void Select(CastRow row)
    {
        Commit();
        _cast = row.Id;
        NewWeight = "";
        Reload();
    }

    /// <summary>A new casting dated today, its mix and kinds taken from the one chosen (a new pour of the same alloy).</summary>
    [RelayCommand]
    public void NewCast()
    {
        Commit();
        string id = CastLog.NewId();
        var from = _book == null ? null : CastLog.Find(_book.Data, _cast);
        var c = new CastEntry
        {
            Id = id,
            Mix = from?.Mix ?? "",
            Cooling = from?.Cooling ?? CastEntry.NoCooling,
            Coat = from?.Coat ?? CastEntry.NoCoat,
            CoatName = from?.CoatName ?? "",
            GasCheck = from?.GasCheck ?? false,
            Slug = from?.Slug ?? "",
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
        };
        if (Change(f => f.Casts.Add(c)))
        {
            _cast = id;
            Reload();
        }
    }

    /// <summary>The chosen casting taken away; its bullet lot stays in bullets.json, and leading notes keep its mix.</summary>
    [RelayCommand]
    public void DeleteCast()
    {
        if (!HasSelected) return;
        string id = _cast;
        if (Change(f => CastLog.Delete(f, id))) Say?.Invoke(Loc.T("Cast.Deleted"));
    }

    [RelayCommand] void ChooseCooling(CastChoice c) => PickCooling(c.Kind);
    [RelayCommand] void ChooseCoat(CastChoice c) => PickCoat(c.Kind);
    [RelayCommand] void ChooseLevel(CastChoice c) => PickLevel(c.Kind);
    [RelayCommand] void ChooseSlug(CastSlugRow row) => PickSlug(row.Id);

    public void PickCooling(string kind) => Pick(CastEntry.Coolings.Contains(kind), c => c.Cooling = kind);
    public void PickCoat(string kind) => Pick(CastEntry.Coats.Contains(kind), c => c.Coat = kind);
    public void PickSlug(string id) => Pick(id.Length == 0 || _book?.Data.Slugs.Any(s => s.Id == id) == true, c => c.Slug = id);

    public void PickLevel(string kind)
    {
        if (!LeadingNote.Levels.Contains(kind)) return;
        NewLevel = kind;
        foreach (var c in Levels) c.On = c.Kind == kind;
    }

    [RelayCommand]
    public void ToggleGasCheck() => Pick(true, c => c.GasCheck = !c.GasCheck);

    void Pick(bool ok, Action<CastEntry> set)
    {
        if (!ok || !HasSelected || ReadOnly) return;
        Commit();
        string id = _cast;
        Change(f => { if (CastLog.Find(f, id) is { } c) set(c); });
    }

    /// <summary>Adds the slug typed in the slug row (a throat or a groove at least) and holds the chosen casting against it.</summary>
    [RelayCommand]
    public void AddSlug()
    {
        if (ReadOnly) return;
        Commit();
        if (NewThroatBad || NewGrooveBad) { Say?.Invoke(Loc.T("Cast.SlugNotRead")); return; }
        double? t = NewThroat.Trim().Length > 0 ? Parse(NewThroat, LengthDef, CastLog.DiameterOk) : null;
        double? g = NewGroove.Trim().Length > 0 ? Parse(NewGroove, LengthDef, CastLog.DiameterOk) : null;
        if (t == null && g == null) { Say?.Invoke(Loc.T("Cast.SlugEmpty")); return; }
        string id = CastLog.NewId(), cast = _cast;
        int n = (_book?.Data.Slugs.Count ?? 0) + 1;
        var slug = new CastSlug
        {
            Id = id,
            Name = NewSlugName.Trim().Length > 0 ? NewSlugName.Trim() : Loc.F("Cast.NewSlugName", n),
            ThroatM = t, GrooveM = g,
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
        };
        if (Change(f =>
            {
                f.Slugs.Add(slug);
                if (CastLog.Find(f, cast) is { } c) c.Slug = id;
            }))
            (NewSlugName, NewThroat, NewGroove) = ("", "", "");
    }

    [RelayCommand]
    public void DeleteSlug(CastSlugRow row)
    {
        if (row.Id.Length == 0) return;
        Commit();
        Change(f => CastLog.DeleteSlug(f, row.Id));
    }

    /// <summary>Adds the weighed bullet to the casting's bullet lot (made, named after the casting, on the first).</summary>
    [RelayCommand]
    public void AddWeight()
    {
        if (!HasSelected || ReadOnly || _book == null) return;
        Commit();
        if (NewWeight.Trim().Length == 0 || NewWeightBad) { Say?.Invoke(Loc.T("Cast.WeightNotRead")); return; }
        double kg = Parse(NewWeight, WeightDef, BulletLots.WeightOk)!.Value;
        var c = CastLog.Find(_book.Data, _cast)!;
        string lotId = c.BulletLot;
        if (lotId.Length == 0 || BulletLots.Find(Bullets.Data, lotId) == null)
        {
            // the lot comes first, then the casting names it: two steps, both undone by the sheet's undo. When
            // the casting's link cannot be written, the lot just made is taken back, so no empty lot is left in bullets.json
            // (and the next try does not make another)
            string newId = BulletLots.NewId(), name = Loc.F("Cast.LotName", CastTitle(c), EntryDates.Show(c.Date, Loc.Culture)).Trim();
            var lot = new BulletLot { Id = newId, Name = name, Bullet = c.Mix, Date = c.Date };
            if (!ChangeBullets(f => f.Lots.Add(lot))) return;
            string castId = c.Id;
            if (!Change(f => { if (CastLog.Find(f, castId) is { } cc) cc.BulletLot = newId; }))
            {
                if (_undoIn.Count > 0 && _undoIn[^1] && BulletLots.Find(Bullets.Data, newId) is { Pieces.Count: 0 } && Bullets.Undo(out _))
                    _undoIn.RemoveAt(_undoIn.Count - 1);
                Reload();
                return;
            }
            lotId = newId;
        }
        bool full = false;
        bool done = ChangeBullets(f =>
        {
            if (BulletLots.Find(f, lotId) is not { } lot) return;
            if (lot.Pieces.Count >= BulletLots.MaxPieces) { full = true; return; }
            lot.Pieces.Add(new BulletPiece { No = BulletLots.NextNo(lot), WeightKg = kg });
        });
        if (full) Say?.Invoke(Loc.F("Bullets.LotFull", BulletLots.MaxPieces));
        else if (done) NewWeight = "";
    }

    [RelayCommand]
    public void DeleteWeight(CastWeightRow row)
    {
        if (_book == null || CastLog.Find(_book.Data, _cast) is not { } c || c.BulletLot.Length == 0) return;
        string lotId = c.BulletLot;
        ChangeBullets(f => BulletLots.Find(f, lotId)?.Pieces.RemoveAll(p => p.No == row.No));
    }

    /// <summary>Adds a leading note to the open (saved) load, with the chosen casting.</summary>
    [RelayCommand]
    public void AddNote()
    {
        if (ReadOnly || _book == null) return;
        Commit();
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link) { Say?.Invoke(Loc.T("Cast.LoadNotSaved")); return; }
        var c = CastLog.Find(_book.Data, _cast);
        if (c == null) { Say?.Invoke(Loc.T("Cast.NoCastChosen")); return; }
        var note = new LeadingNote
        {
            Id = CastLog.NewId(),
            Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)),
            Level = NewLevel,
            Cast = c.Id,
            Mix = c.Mix,
            Text = Lines(NewNote).Trim(),
        };
        if (Change(f => CastLog.AddNote(f, link, note))) NewNote = "";
    }

    [RelayCommand]
    public void DeleteNote(LeadingNoteRow row)
    {
        if (!Notes.Any(n => n.Id == row.Id)) return;   // only a note of the open load
        Change(f => CastLog.DeleteNote(f, row.Id));
    }

    [RelayCommand]
    public void Undo() => Step(true);

    [RelayCommand]
    public void Redo() => Step(false);

    // a step of this sheet's own, in the file it was made in; with none, the alloy log's own undo
    void Step(bool undo)
    {
        if (_book == null) return;
        Commit();
        var (from, to) = undo ? (_undoIn, _redoIn) : (_redoIn, _undoIn);
        bool inBullets = from.Count > 0 && from[^1];
        Exception? problem;
        bool done = inBullets
            ? undo ? Bullets.Undo(out problem) : Bullets.Redo(out problem)
            : undo ? _book.Undo(out problem) : _book.Redo(out problem);
        // The which-file marker goes only once the step is done (or that file has no step left to take back);
        // a write that failed keeps it, so the next press acts on the same file
        if (from.Count > 0 && (done || problem == null)) from.RemoveAt(from.Count - 1);
        if (done) to.Add(inBullets);
        else if (problem != null) SayProblem?.Invoke(Loc.T("Cast.NotWritten"), problem);
        Reload();
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
