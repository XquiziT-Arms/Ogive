using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;

namespace Ogive.Features.Season;

/// <summary>One row of a section: its cells under the section's heads, and a line under it (a string's shots).</summary>
public sealed record SeasonRow(IReadOnlyList<string> Cells, string Detail, string Line, string Spoken)
{
    public string Title => Cells.Count > 0 ? Cells[0] : "";
    public bool HasLine => Line.Length > 0;
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>One part of the summary as the sheet and the PDF show it, every text in the user's language and units.</summary>
public sealed record SeasonSection(string Heading, string Intro, IReadOnlyList<string> Heads, IReadOnlyList<SeasonRow> Rows,
    IReadOnlyList<string> Lines, string Empty)
{
    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => Rows.Count == 0 && Empty.Length > 0;
    public bool HasLines => Lines.Count > 0;
    public string LinesText => string.Join("\n", Lines);
}

/// <summary>A year or season summary from the user's own records between two days
/// (<see cref="Core.Season"/>): rounds per rifle and barrel, components and cost, workups started and kept and loads saved,
/// the strings with the lowest SD and ES with their shots, the smallest groups, and measured against the model by month.
/// The sheet reads the loads and side files and never writes anything; it prints as a vector PDF (A4 or Letter) as the
/// dope card does, and nothing leaves the computer. A late result after the sheet closed is dropped (<see cref="RunGate"/>).</summary>
public sealed partial class SeasonViewModel : ObservableObject
{
    readonly RunGate _gate = new();
    UnitSet _units = UnitSet.Metric;
    SeasonResult? _result;
    int _unread;

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The loads open in tabs (read as they are now, unsaved changes and all).</summary>
    public Func<IReadOnlyList<LoadSession>> OpenLoads { get; set; } = () => [];
    /// <summary>The load files the user keeps (the loads folder and recent loads).</summary>
    public Func<IReadOnlyList<string>> LoadPaths { get; set; } = () => [];
    public Func<Settings> SettingsNow { get; set; } = () => new Settings();
    public Func<DateTime> Today { get; set; } = () => DateTime.Today;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Where the reading runs (a test runs it in place, or holds it).</summary>
    public Func<Func<SeasonResult>, Task<SeasonResult>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>Asks where to save (title, file name, extension); null when the user cancels.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The paper chosen here (kept as the card's).</summary>
    public Action<CardPaper>? PaperChosen { get; set; }
    /// <summary>The PDF being written (the quit check waits on it).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _running;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty] string _fromText = "";
    [ObservableProperty] string _toText = "";
    [ObservableProperty] string _dateNote = "";
    [ObservableProperty] bool _hasDateNote;
    [ObservableProperty] string _note = "";
    [ObservableProperty] bool _hasNote;
    [ObservableProperty] string _summary = "";
    [ObservableProperty] bool _hasResult;
    [ObservableProperty] string _rangeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4))] bool _isLetter;

    public ObservableCollection<SeasonSection> Sections { get; } = [];

    /// <summary>The last result (tests read it).</summary>
    public SeasonResult? Result => _result;
    public bool IsA4 => !IsLetter;
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public string DateHint => Loc.F("Season.DateHint", EntryDates.Example(Loc.Culture));

    partial void OnNoteChanged(string value) => HasNote = value.Length > 0;
    partial void OnDateNoteChanged(string value) => HasDateNote = value.Length > 0;

    public void SetPaper(CardPaper paper) => IsLetter = paper == CardPaper.Letter;
    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    internal static readonly UnitDef Metre = new(Quantity.Length, "m", 1, 0);
    internal static readonly UnitDef Yard = new(Quantity.Length, "yd", Grt.Engine.Units.Yard, 0);
    UnitDef VelocityUnit => _units.Result(Quantity.Velocity);
    /// <summary>Distances: the range row; group sizes go by the length row.</summary>
    bool Imperial => RangeDays.Imperial(_units);

    /// <summary>Opens the sheet on this year so far and reads it.</summary>
    public void Open(UnitSet units)
    {
        _units = units;
        IsOpen = true;
        if (FromText.Length == 0 || ToText.Length == 0) SetDates(Core.Season.ThisYear(Today()));
        _ = Read();
    }

    [RelayCommand]
    public void Close()
    {
        _gate.Stop();
        IsOpen = false;
        Running = false;
        Progress = 0;
        ProgressText = "";
    }

    [RelayCommand]
    public void Cancel() => _gate.Cancel();

    [RelayCommand]
    public Task Refresh() => Read();

    [RelayCommand]
    public Task ThisYear() { SetDates(Core.Season.ThisYear(Today())); return Read(); }

    [RelayCommand]
    public Task LastYear() { SetDates(Core.Season.LastYear(Today())); return Read(); }

    void SetDates((DateTime From, DateTime To) r)
    {
        FromText = EntryDates.Show(EntryDates.Stored(r.From), Loc.Culture);
        ToText = EntryDates.Show(EntryDates.Stored(r.To), Loc.Culture);
    }

    public void Relocalize()
    {
        OnPropertyChanged(nameof(DateHint));
        if (!IsOpen) return;
        if (_result is { } r) SetDates((r.From, r.To));
        Show();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (IsOpen) Show();
    }

    /// <summary>The dates typed, or null (and said why).</summary>
    (DateTime From, DateTime To)? Dates()
    {
        DateTime? Read(string text) => EntryDates.Store(text.Trim(), Loc.Culture) is { } s ? EntryDates.Parse(s) : null;
        if (Read(FromText) is not { } from || Read(ToText) is not { } to) { DateNote = Loc.F("Season.BadDate", EntryDates.Example(Loc.Culture)); return null; }
        if (!Core.Season.RangeOk(from, to)) { DateNote = Loc.T("Season.BadRange"); return null; }
        DateNote = "";
        return (from, to);
    }

    T? ReadOne<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try { return SideStore.ReadOne(kind, Store().PathOf(name)); }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { return null; }
    }

    /// <summary>Reads the loads and side files and works the summary out away from the window. Nothing is written.</summary>
    public async Task Read()
    {
        if (!IsOpen) return;
        if (Dates() is not { } range) { Say?.Invoke(DateNote); return; }
        var insight = new InsightFiles(ReadOne(RangeDays.Kind, RangeDays.Name), ReadOne(StringDays.Kind, StringDays.Name),
            ReadOne(RangePlans.Kind, RangePlans.Name), ReadOne(Core.Store.Rifles.Kind, Core.Store.Rifles.Name), ReadOne(LotsData.Kind, LotsData.Name))
        {
            Conditions = ReadOne(StringConditions.Kind, StringConditions.Name), Weather = ReadOne(WeatherLogs.Kind, WeatherLogs.Name),
        };
        var files = new SeasonFiles(insight, ReadOne(Core.Store.Stock.Kind, Core.Store.Stock.Name), ReadOne(BrassLots.Kind, BrassLots.Name),
            ReadOne(MatchLog.Kind, MatchLog.Name), ReadOne(Workups.Kind, Workups.Name), ReadOne(LoadHistory.Kind, LoadHistory.Name));
        // the open loads as they are now (copies: the work never holds a tab's document)
        var open = new List<InsightSource>();
        foreach (var s in OpenLoads())
            if (LoadLinks.For(s) is { } link && open.All(o => !BrassLots.PathComparer.Equals(o.Link.Path, link.Path)))
                open.Add(new(link, new LoadDocument(s.Doc.Snapshot(), s.Path)));
        var paths = LoadPaths().Concat(LinkedPaths(files)).Where(p => p.Length > 0)
            .Select(p => { try { return Path.GetFullPath(p); } catch (Exception e) when (e is ArgumentException or NotSupportedException) { return ""; } })
            .Where(p => p.Length > 0 && open.All(o => !BrassLots.PathComparer.Equals(o.Link.Path, p)))
            .Distinct(BrassLots.PathComparer).ToList();
        var settings = SettingsNow();
        var ticket = _gate.Start(null, "");
        var token = ticket.Token;
        Running = true;
        Note = "";
        Progress = 0;
        ProgressText = Loc.T("Season.Running");
        SeasonResult? result = null;
        int unread = 0;
        try
        {
            result = await RunWork(() =>
            {
                var loads = new List<InsightSource>(open);
                foreach (var p in paths)
                {
                    token.ThrowIfCancellationRequested();
                    if (ReadLoad(p) is { } src) loads.Add(src);
                    else Interlocked.Increment(ref unread);
                }
                return Core.Season.Compute(loads, settings, files, range.From, range.To, token, (done, total) => UiJobs.Post(() =>
                {
                    if (!_gate.Owns(ticket) || !IsOpen) return;
                    Progress = total > 0 ? (double)done / total : 0;
                    ProgressText = Loc.F("Season.Progress", Format.Number(done, 0), Format.Number(total, 0));
                }));
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("reading the season summary", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, IsOpen, null, () => "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (IsOpen && owned && ticket.Cancelled) { Note = Loc.T("Season.Cancelled"); Say?.Invoke(Note); }
            return;
        }
        if (result == null) { Note = Loc.T("Season.Failed"); Say?.Invoke(Note); return; }
        _result = result;
        _unread = unread;
        Show();
        Say?.Invoke(Summary);
    }

    // every load a side file links to (barrel uses, lots, range days, match lots, workups), so a load shot in the dates is
    // read even when it is not in the loads folder or the recent list
    static IEnumerable<string> LinkedPaths(SeasonFiles f) =>
        (f.Insight.Rifles?.Uses.Select(u => u.Load.Path) ?? [])
            .Concat(f.Insight.Lots?.Loads.Select(l => l.Load.Path) ?? [])
            .Concat(f.Insight.Days?.Days.Select(d => d.Load?.Path ?? "") ?? [])
            .Concat(f.Matches?.Lots.Select(l => l.Load?.Path ?? "") ?? [])
            .Concat(f.Workups?.Workups.Select(w => w.Load.Path) ?? []);

    static InsightSource? ReadLoad(string path)
    {
        try
        {
            if (!File.Exists(path) || !GrtLoadFile.IsLoadPath(path)) return null;
            var doc = GrtLoadFile.Open(path);
            return new(LoadLinks.Of(path, LoadLinks.IdentityOf(doc, path)), doc);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    // ── showing ─────────────────────────────────────────────────────────────────────────────────────────────────

    static string N(long n) => Format.Number(n, 0);
    string Date(string stored) => EntryDates.Show(stored, Loc.Culture);
    string V(double? ms, int decimals) => ms is { } v && double.IsFinite(v) ? Format.In(v, VelocityUnit, decimals) : "";
    string VUnit => Format.Label(VelocityUnit);
    string Charge(double kg) => kg > 0 ? Format.Charge(kg, _units) : "";
    string ChargeUnit => Format.Label(Format.ChargeUnit(_units));

    static SeasonRow Row(IReadOnlyList<string> heads, string[] cells, string line = "")
    {
        var parts = new List<string>();
        for (int i = 1; i < cells.Length && i < heads.Count; i++)
            if (cells[i].Length > 0) parts.Add($"{heads[i]}: {cells[i]}");
        string detail = string.Join("  ·  ", parts);
        string spoken = string.Join(". ", new[] { cells.Length > 0 ? cells[0] : "", detail, line }.Where(t => t.Length > 0));
        return new(cells, detail, line, spoken);
    }

    void Show()
    {
        Sections.Clear();
        if (_result is not { } r) { HasResult = false; Summary = ""; RangeText = ""; return; }
        RangeText = Loc.F("Season.Range", Date(EntryDates.Stored(r.From)), Date(EntryDates.Stored(r.To)));
        foreach (var s in Build(r)) Sections.Add(s);
        HasResult = true;
        var parts = new List<string> { Loc.F("Season.LoadsRead", N(r.LoadsRead)), Loc.F("Season.StringsCount", N(r.Strings)) };
        if (r.UndatedStrings > 0) parts.Add(Loc.F("Season.UndatedCount", N(r.UndatedStrings)));
        if (_unread > 0) parts.Add(Loc.F("Season.UnreadCount", N(_unread)));
        Summary = $"{RangeText}  ·  {string.Join("  ·  ", parts)}";
    }

    IEnumerable<SeasonSection> Build(SeasonResult r)
    {
        yield return RiflesPart(r);
        yield return CostsPart(r);
        yield return WorkupsPart(r);
        yield return SavedPart(r);
        yield return SpreadPart(r, Loc.T("Season.SdCaps"), r.LowestSd);
        yield return SpreadPart(r, Loc.T("Season.EsCaps"), r.LowestEs);
        yield return GroupsPart(r);
        yield return ModelPart(r);
    }

    SeasonSection RiflesPart(SeasonResult r)
    {
        string[] heads = [Loc.T("Season.HeadBarrel"), Loc.T("Season.HeadFired"), Loc.T("Season.HeadAtStart"), Loc.T("Season.HeadAtEnd"), Loc.T("Season.HeadCleanings")];
        var rows = r.Barrels.Select(b =>
        {
            string rifle = b.Rifle.Length > 0 ? b.Rifle : Loc.T("Season.UnnamedRifle");
            string barrel = b.Barrel.Length > 0 ? b.Barrel : Loc.T("Season.UnnamedBarrel");
            return Row(heads, [$"{rifle} · {barrel}", N(b.Fired), N(b.AtStart), N(b.AtEnd), N(b.Cleanings)]);
        }).ToList();
        var lines = new List<string>();
        if (r.Barrels.Count > 0) lines.Add(Loc.F("Season.RiflesTotal", N(r.Barrels.Sum(b => (long)b.Fired))));
        lines.Add(Loc.F("Season.MatchesCount", N(r.Matches)));
        foreach (var m in r.MatchRifles) lines.Add(Loc.F("Season.MatchRifle", m.Rifle, N(m.Rounds), N(m.Matches)));
        lines.Add(Loc.T("Season.LifeNote"));
        return new(Loc.T("Season.RiflesCaps"), Loc.T("Season.RiflesIntro"), heads, rows, lines, Loc.T("Season.RiflesNone"));
    }

    string Kind(string kind) => kind switch
    {
        StockItem.Powder => Loc.T("Season.KindPowder"),
        StockItem.Primer => Loc.T("Season.KindPrimer"),
        StockItem.Bullet => Loc.T("Season.KindBullet"),
        _ => "",
    };

    SeasonSection CostsPart(SeasonResult r)
    {
        string[] heads = [Loc.T("Season.HeadComponent"), Loc.T("Season.HeadKind"), Loc.T("Season.HeadAmount"), Loc.T("Season.HeadUses")];
        if (r.Cost is not { } c) return new(Loc.T("Season.CostCaps"), Loc.T("Season.CostIntro"), heads, [], [], Loc.T("Season.NoStock"));
        var mass = _units[Quantity.GunMass];
        var rows = c.Parts.Select(p => Row(heads, [p.Name.Length > 0 ? p.Name : "–", Kind(p.Kind),
            p.Kind == StockItem.Powder ? $"{mass.FromBase(p.Amount).ToString("0.###", Loc.Culture)} {Format.Label(mass)}" : N((long)Math.Round(p.Amount)),
            N(p.Uses)])).ToList();
        var lines = new List<string>();
        if (c.Spent.Uses.Count > 0)
        {
            lines.Add(Loc.F("Season.Spent", Money.Show(c.Spent.Total), N(c.Spent.Rounds)));
            lines.Add(c.PerRound is { } per ? Loc.F("Season.PerRound", Money.Show(per))
                : Loc.F("Season.NotCounted", string.Join(", ", c.Spent.Unpriced.Where(u => u.Length > 0).DefaultIfEmpty("–"))));
        }
        if (c.Matches.Rounds > 0)
        {
            lines.Add(c.Matches.Total is { } t ? Loc.F("Season.MatchCost", Money.Show(t), N(c.Matches.Rounds)) : Loc.F("Season.MatchCostNone", N(c.Matches.Rounds)));
            if (c.Matches.Total is not null && !c.Matches.Complete) lines.Add(Loc.T("Season.MatchCostPart"));
        }
        lines.Add(Loc.T("Season.BrassNote"));
        return new(Loc.T("Season.CostCaps"), Loc.T("Season.CostIntro"), heads, rows, lines, Loc.T("Season.CostNone"));
    }

    SeasonSection WorkupsPart(SeasonResult r)
    {
        string[] heads = [Loc.T("Season.HeadLoad"), Loc.T("Season.HeadStarted"), Loc.T("Season.HeadSteps"), Loc.T("Season.HeadShots"),
            Loc.F("Season.HeadPicked", ChargeUnit)];
        var rows = r.Loads.Workups.Select(w => Row(heads, [w.Name.Length > 0 ? $"{w.Load} · {w.Name}" : w.Load, Date(w.Created), N(w.Steps), N(w.Shots),
            w.PickedKg is { } kg ? Charge(kg) : Loc.T("Season.NotPicked")])).ToList();
        var lines = new List<string> { Loc.F("Season.WorkupsCount", N(r.Loads.Workups.Count)), Loc.F("Season.KeptCount", N(r.Loads.Kept)) };
        return new(Loc.T("Season.LoadsCaps"), Loc.T("Season.LoadsIntro"), heads, rows, lines, Loc.T("Season.LoadsNone"));
    }

    SeasonSection SavedPart(SeasonResult r)
    {
        string[] heads = [Loc.T("Season.HeadLoad"), Loc.T("Season.HeadSaves"), Loc.T("Season.HeadLast"), Loc.T("Season.HeadNew")];
        var rows = r.Loads.Saved.Select(s => Row(heads, [s.Load, N(s.Saves), Date(s.Last), s.New ? Loc.T("Season.NewMark") : ""])).ToList();
        var lines = r.Loads.Saved.Count > 0
            ? new List<string> { Loc.F("Season.SavedCount", N(r.Loads.Saved.Count)), Loc.F("Season.NewCount", N(r.Loads.Saved.Count(s => s.New))) }
            : [];
        return new(Loc.T("Season.SavedCaps"), Loc.T("Season.SavedIntro"), heads, rows, lines, Loc.T("Season.SavedNone"));
    }

    SeasonSection SpreadPart(SeasonResult r, string heading, IReadOnlyList<SeasonString> list)
    {
        string[] heads = [Loc.T("Season.HeadString"), Loc.T("Season.HeadDate"), Loc.F("Season.HeadCharge", ChargeUnit), Loc.T("Season.HeadShots"),
            Loc.F("Season.HeadMean", VUnit), Loc.F("Season.HeadSd", VUnit), Loc.F("Season.HeadEs", VUnit)];
        var rows = list.Select(s => Row(heads, [$"{s.Load} · {s.Name}", Date(s.Date), Charge(s.MassKg), N(s.Shots), V(s.MeanMs, 0), V(s.SdMs, 1), V(s.EsMs, 1)],
            Loc.F("Season.ShotsLine", VUnit, string.Join(", ", s.Velocities.Select(v => V(v, 0)))))).ToList();
        return new(heading, Loc.F("Season.StringsIntro", Core.Season.MinShots), heads, rows, [], Loc.F("Season.StringsNone", Core.Season.MinShots));
    }

    /// <summary>A group's distance to a tenth, as GMP's shot-group window writes it ("0.#": 109.4 yd for
    /// 100 m, 91.4 m for 100 yd; a whole distance stays whole).</summary>
    internal static string Distance(double m, UnitDef unit) => unit.FromBase(m).ToString("0.#", Loc.Culture);

    SeasonSection GroupsPart(SeasonResult r)
    {
        var dist = Imperial ? Yard : Metre;
        string[] heads = [Loc.T("Season.HeadGroup"), Loc.T("Season.HeadDate"), Loc.T("Season.HeadHits"), Loc.F("Season.HeadDistance", Format.Label(dist)),
            Loc.T("Season.HeadGroupEs"), Loc.T("Season.HeadAngle"), Loc.T("Season.HeadRadius")];
        var rows = r.SmallestGroups.Select(g => Row(heads, [$"{g.Load} · {g.Group}", Date(g.Date), N(g.Shots), Distance(g.DistanceM, dist),
            ShotGroupText.Length(g.EsMm, UnitRows.LengthImperial(_units)), ShotGroupText.Moa(g.EsMm, g.DistanceM) + " · " + ShotGroupText.Mil(g.EsMm, g.DistanceM),
            ShotGroupText.Length(g.MeanRadiusMm, UnitRows.LengthImperial(_units))])).ToList();
        var lines = new List<string> { Loc.F("Season.GroupsCount", N(r.Groups)) };
        if (r.UndatedGroups > 0) lines.Add(Loc.F("Season.UndatedGroups", N(r.UndatedGroups)));
        return new(Loc.T("Season.GroupsCaps"), Loc.F("Season.GroupsIntro", Core.Season.MinHits), heads, rows, lines, Loc.T("Season.GroupsNone"));
    }

    string Signed(double? ms)
    {
        if (ms is not { } m || !double.IsFinite(m)) return "";
        double v = VelocityUnit.FromBase(m) - VelocityUnit.FromBase(0);
        return v.ToString("+#,0.0;−#,0.0;0.0", Loc.Culture);
    }

    static string Verdict(InsightVerdict v) => v switch
    {
        InsightVerdict.Above => Loc.T("Insights.OffsetAbove"),
        InsightVerdict.Below => Loc.T("Insights.OffsetBelow"),
        InsightVerdict.CannotTell => Loc.T("Insights.CannotTell"),
        _ => Loc.T("Insights.TooFew"),
    };

    SeasonSection ModelPart(SeasonResult r)
    {
        string[] heads = [Loc.T("Season.HeadMonth"), Loc.F("Season.HeadOffset", VUnit), Loc.T("Season.HeadInterval"), Loc.T("Season.HeadStrings"), Loc.T("Season.HeadShots")];
        SeasonRow One(string name, Insight o) => Row(heads, [name, Signed(o.Value), o.Low is not null && o.High is not null ? $"{Signed(o.Low)} … {Signed(o.High)}" : "",
            N(o.Strings), N(o.Shots)], Verdict(o.Verdict));
        var rows = new List<SeasonRow>();
        foreach (var m in r.Model.Months)
        {
            var month = DateTime.ParseExact(m.Month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            rows.Add(One(month.ToString("Y", Loc.Culture), m.Offset));
        }
        if (r.Model.All is { } all) rows.Add(One(Loc.T("Season.WholeRange"), all));
        var lines = new List<string>();
        if (r.Model.NoModel > 0) lines.Add(Loc.F("Season.NoModel", N(r.Model.NoModel)));
        lines.Add(Loc.T("Season.ModelNote"));
        return new(Loc.T("Season.ModelCaps"), Loc.T("Season.ModelIntro"), heads, rows, lines, Loc.T("Season.ModelNone"));
    }

    // ── the PDF ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The summary as it stands, for the PDF (null: nothing read yet).</summary>
    public SeasonSheet? Sheet()
    {
        if (!HasResult || _result == null) return null;
        string footer = string.Join(" · ", new[] { Loc.T("Season.Title"), RangeText, DateTime.Now.ToString("d", Loc.Culture) });
        return new SeasonSheet(Loc.T("Season.CardHeading"), RangeText, Summary, Sections.ToList(), [Loc.T("Season.NotAdvice"), Loc.T("Season.StaysHere")], footer);
    }

    string PdfName => Format.FileName(Loc.F("Season.FileName", RangeText), "Season") + ".pdf";

    [RelayCommand]
    public async Task SavePdf()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Season.StillWriting")); return; }
        if (Sheet() is not { } sheet) { Say?.Invoke(Loc.T("Season.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Season.PdfTitle"), PdfName, "pdf") is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => SeasonPdf.Write(sheet, path, paper));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task Print()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Season.StillWriting")); return; }
        if (Sheet() is not { } sheet) { Say?.Invoke(Loc.T("Season.NothingToSave")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(PdfName);
            Writing = Task.Run(() => SeasonPdf.Write(sheet, path, paper));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: Say?.Invoke(Loc.T("Season.SentToPrinter")); break;
                case PrintResult.Opened: Say?.Invoke(Loc.T("Season.OpenedToPrint")); break;
                default: SayProblem?.Invoke(Loc.T("Season.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Season.CouldNotPrint0", Trouble.Reason(e)), e); }
    }
}
