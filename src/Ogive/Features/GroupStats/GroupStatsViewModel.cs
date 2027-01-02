using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.GroupStats;

/// <summary>A group of the load with hits: its sheet, its name and its hits (GMP's), as a choice; <see cref="On"/> when it
/// is taken together with the others.</summary>
public sealed partial class GroupItem(GroupShots shots) : ObservableObject
{
    public GroupShots Shots { get; internal set; } = shots;
    public string Sheet => Shots.Sheet;
    public string Group => Shots.Group;
    [ObservableProperty] string _title = "";
    [ObservableProperty] bool _on;
    public override string ToString() => Title;
}

/// <summary>One line of a figures table, as shown: the figure, its value and its interval.</summary>
public sealed record StatLine(string Figure, string Value, string Range, string Spoken)
{
    public override string ToString() => Spoken;
}

/// <summary>One line of the size ranges: the shots, and the extreme spread and mean radius to expect (middle and range).</summary>
public sealed record SizeLine(string Shots, string EsMid, string EsRange, string MrMid, string MrRange, string Spoken)
{
    public string[] Cells => [Shots, EsMid, EsRange, MrMid, MrRange];
    public override string ToString() => Spoken;
}

/// <summary>The Group statistics sheet. Plain statistics of the open load's shot groups (GMP's
/// hits, from its own shot group tabs): one group's SD across and up, mean radius and the round-normal model's CEP, each
/// with its 90 % interval and a note when the shots are few; several groups taken together; the group sizes to expect for
/// a number of shots; and the ladder target read, each step's point of impact per charge (GroupStatsViewModel.Ladder.cs).
/// The choices (groups, shots, the ladder's sheet and charges) are kept per load in group-stats.json, each change one step
/// of the sheet's own undo; the load is never changed. Records and uncertainty only: no screen names a charge to load.</summary>
public sealed partial class GroupStatsViewModel : ObservableObject
{
    public const int One = 0, Together = 1, Ladder = 2;   // and ShotMarker = 3 (GroupStatsViewModel.ShotMarker.cs)
    /// <summary>The shots the size ranges always show.</summary>
    public static readonly int[] DefaultShots = [3, 5, 10];

    SideBook<GroupStatsFile>? _book;
    LoadGroupStats? _loose;   // the choices for a load not yet saved, or of a file another program holds: in memory only
    UnitSet _units = UnitSet.Metric;
    bool _quiet;

    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public ObservableCollection<GroupItem> Groups { get; } = [];
    public ObservableCollection<StatLine> StatLines { get; } = [];
    public ObservableCollection<SizeLine> SizeLines { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLoadNote))] string _loadNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOne), nameof(IsTogether), nameof(IsLadder), nameof(ShowsSpread))] int _mode;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsSpread))] bool _hasGroups;
    [ObservableProperty] GroupItem? _selected;
    [ObservableProperty] bool _hasSpread;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSpreadNote))] string _spreadNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFewNote))] string _fewNote = "";
    [ObservableProperty] string _spreadTitle = "";
    /// <summary>What the measured mean radius is about and how far it is from the shot-group window's.</summary>
    [ObservableProperty] string _centreNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _shotsText = "";
    [ObservableProperty] bool _shotsBad;
    [ObservableProperty] bool _hasSizes;
    [ObservableProperty] string _sizeSetup = "";
    [ObservableProperty] IReadOnlyList<string> _sizeHeaders = [];

    string _shotsStored = "";

    public bool CanEdit => !ReadOnly;
    public bool IsOne => Mode == One;
    public bool IsTogether => Mode == Together;
    public bool IsLadder => Mode == Ladder;
    /// <summary>The figures and size ranges are shown (one group or groups together, with groups to show).</summary>
    public bool ShowsSpread => HasGroups && Mode is One or Together;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasLoadNote => LoadNote.Length > 0;
    public bool HasSpreadNote => SpreadNote.Length > 0;
    public bool HasFewNote => FewNote.Length > 0;
    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && (ShotsText != _shotsStored || Charges.Any(b => b.Text != b.Stored) || RankDraft);
    public string File => _book?.File ?? "";
    /// <summary>The data as it is now (tests).</summary>
    public GroupStatsFile? Data => _book?.Data;
    /// <summary>The spread shown (tests; null: none).</summary>
    public GroupSpread? Spread { get; private set; }
    /// <summary>The size ranges shown (tests).</summary>
    public IReadOnlyList<SizeRange> Sizes { get; private set; } = [];
    /// <summary>Group sizes: the length row.</summary>
    bool Imperial => UnitRows.LengthImperial(_units);
    public UnitSet Units => _units;

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        _units = units;
        if (_book == null)
        {
            _book = Store is { } st ? GroupStatsStore.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        _loose = null;
        Relabel();
        Reload(force: true);
        IsOpen = true;
    }

    /// <summary>Closes the sheet; a box that does not read keeps it open, marked, unless the write itself failed.</summary>
    [RelayCommand]
    public void Close()
    {
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    public void Relocalize()
    {
        Relabel();
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        Commit();
        _units = units;
        Relabel();
        if (IsOpen) Reload(force: true);
    }

    void Relabel()
    {
        SizeHeaders =
        [
            Loc.T("GroupStats.ColShots"), Loc.T("GroupStats.ColEsMid"), Loc.T("GroupStats.ColEsRange"),
            Loc.T("GroupStats.ColMrMid"), Loc.T("GroupStats.ColMrRange"),
        ];
        RelabelLadder();
        RelabelRanking();
        RelabelShotMarker();
    }

    [RelayCommand] void ShowOne() { Commit(); Mode = One; Show(); }
    [RelayCommand] void ShowTogether() { Commit(); Mode = Together; Show(); }
    [RelayCommand] void ShowLadder() { Commit(); Mode = Ladder; Show(); }

    // ── the load's record ────────────────────────────────────────────────────────────────────────────────────────

    LoadLink? Link => CurrentLoad() is { } s ? LoadLinks.For(s) : null;

    /// <summary>The open load's record (not changed here): the loose one, from the file, or none yet.</summary>
    LoadGroupStats? Current
    {
        get
        {
            if (CurrentLoad() == null) return null;
            if (_loose != null) return _loose;
            return Link is { } link && _book != null ? GroupStatsStore.LoadOf(_book.Data, link) : null;
        }
    }

    LoadGroupStats Shown => Current ?? new LoadGroupStats();

    bool _writeFailed;

    /// <summary>Changes the open load's record: one undo step in group-stats.json, or the loose record of an unsaved load (or
    /// of a file held by another program).</summary>
    bool Edit(Action<LoadGroupStats> edit)
    {
        if (CurrentLoad() == null) return false;
        if (ReadOnly || Link is not { } link || _book == null)
        {
            _loose ??= Current is { } stored ? GroupStatsStore.Copy(stored) : new LoadGroupStats();
            edit(_loose);
            Reload(force: true);
            return true;
        }
        bool done = _book.Change(f => edit(GroupStatsStore.For(f, link)), out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("GroupStats.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload(force: done);
        return done;
    }

    /// <summary>Writes the typed boxes (the shots and the ladder's charges) together: one undo step. False when one does not
    /// read (it stays as typed and marked) or the write failed.</summary>
    public bool Commit()
    {
        bool shots = ShotsText != _shotsStored;
        var charges = Charges.Where(b => b.Text != b.Stored).ToList();
        if (!shots && charges.Count == 0 && !RankDraft) return true;
        if (CurrentLoad() == null) { ShotsText = _shotsStored; foreach (var b in charges) b.Text = b.Stored; ResetRankBoxes(); return true; }
        int? n = null;
        if (shots)
        {
            if (ReadShots(ShotsText) is not { } v) { ShotsBad = true; return false; }
            n = v;
        }
        var values = new List<(ChargeBox Box, double? Kg)>();
        foreach (var b in charges)
        {
            if (!b.Reads(out var kg)) { b.Bad = true; return false; }
            values.Add((b, kg));
        }
        if (!ReadRankBoxes(out var rank)) return false;
        if (!shots && values.Count == 0 && rank == null) return true;
        return Edit(r =>
        {
            if (n is { } v) r.Shots = v;
            foreach (var (box, kg) in values) GroupStatsStore.SetCharge(r, box.Sheet, box.Group, kg);
            rank?.Invoke(r);
        });
    }

    /// <summary>The typed shots: emptied, 0 (the default rows only); else 2 to <see cref="Core.GroupStats.MaxShots"/>.</summary>
    internal static int? ReadShots(string text)
    {
        if (text.Trim().Length == 0) return 0;
        if (!Format.TryParseShown(text, Loc.Culture, out double v) || v != Math.Floor(v)) return null;
        return v >= 2 && v <= Core.GroupStats.MaxShots ? (int)v : null;
    }

    partial void OnShotsTextChanged(string value) => ShotsBad = false;

    void Reload(bool force = false)
    {
        var s = CurrentLoad();
        LoadTitle = s == null ? "" : LoadLinks.IdentityOf(s) is var id && id.FileName.Length > 0 ? id.FileName : Loc.T("GroupStats.Unsaved");
        var r = Shown;
        _quiet = true;
        try
        {
            ReadGroups(s, r);
            string shots = r.Shots > 0 ? r.Shots.ToString(Loc.Culture) : "";
            if (force || ShotsText == _shotsStored || shots != _shotsStored) ShotsText = shots;
            _shotsStored = shots;
            ShotsBad = false;
            FillLadder(s, r, force);
            FillRanking(r, force);
        }
        finally { _quiet = false; }
        LoadNote = s == null ? Loc.T("GroupStats.NoLoad")
            : !HasGroups ? Loc.T("GroupStats.NoGroups")
            : LoadLinks.For(s) == null ? Loc.T("GroupStats.NotSaved") : "";
        CanUndo = _book?.CanUndo == true && Link != null && _loose == null;
        CanRedo = _book?.CanRedo == true && Link != null && _loose == null;
        OnPropertyChanged(nameof(HasDraft));
        Show();
    }

    /// <summary>The load's groups with hits (GMP's), each once by its sheet's title and its name.</summary>
    void ReadGroups(LoadSession? s, LoadGroupStats r)
    {
        var found = new List<(GroupShots Shots, string Title, bool On)>();
        if (s != null)
        {
            var seen = new HashSet<(string, string)>();
            foreach (var sheet in ShotGroups.Sheets(s.Doc))
                foreach (var g in sheet.Sheet.Groups)
                    if (Core.GroupStats.ShotsOf(sheet.Title, sheet.Sheet, g) is { } shots && seen.Add((sheet.Title, g.Name)))
                        found.Add((shots, Loc.F("GroupStats.GroupTitle", NameOf(sheet.Title), NameOf(g.Name), shots.Count),
                            GroupStatsStore.IsTogether(r, sheet.Title, g.Name)));
        }
        // the same groups as shown: the items stay (a box just ticked keeps the keyboard focus), only what they hold changes
        if (found.Select(x => (x.Shots.Sheet, x.Shots.Group)).SequenceEqual(Groups.Select(i => (i.Sheet, i.Group))))
        {
            for (int i = 0; i < found.Count; i++) (Groups[i].Shots, Groups[i].Title, Groups[i].On) = found[i];
        }
        else
        {
            Groups.Clear();
            foreach (var (shots, title, on) in found)
            {
                var item = new GroupItem(shots) { Title = title, On = on };
                item.PropertyChanged += (sender, e) => { if (e.PropertyName == nameof(GroupItem.On)) Toggled((GroupItem)sender!); };
                Groups.Add(item);
            }
        }
        HasGroups = Groups.Count > 0;
        Selected = Groups.FirstOrDefault(g => g.Sheet == r.Shown.Sheet && g.Group == r.Shown.Group) ?? Groups.FirstOrDefault();
    }

    static string NameOf(string name) => name.Trim().Length > 0 ? name.Trim() : Loc.T("GroupStats.NoName");

    void Toggled(GroupItem item)
    {
        if (_quiet || !IsOpen) return;
        Commit();
        Edit(r => GroupStatsStore.SetTogether(r, item.Sheet, item.Group, item.On));
    }

    partial void OnSelectedChanged(GroupItem? value)
    {
        if (_quiet || !IsOpen || value == null) return;
        Commit();
        Edit(r => r.Shown = new GroupPick { Sheet = value.Sheet, Group = value.Group });
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("GroupStats.NotWritten"), problem);
        Reload(force: true);
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null || Link == null || _loose != null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("GroupStats.NotWritten"), problem);
        Reload(force: true);
    }

    // ── the figures ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A length in the spread's unit, in the format GMP's shot-group window uses (<see cref="ShotGroupText"/>):
    /// mm or inches and, with a distance, MOA and MIL (as the Group sheet's figures); an angle as MIL and
    /// MOA; pixels without a scale.</summary>
    internal string Len(double v, GroupUnit unit, double distanceM, bool full = true) => unit switch
    {
        GroupUnit.Mm => ShotGroupText.Length(v, Imperial)
            + (full && distanceM > 0 ? " · " + ShotGroupText.Moa(v, distanceM) + " · " + ShotGroupText.Mil(v, distanceM) : ""),
        GroupUnit.Mil => ShotGroupText.Mil(v, 1) + (full ? " · " + ShotGroupText.Moa(v, 1) : ""),
        _ => ShotGroupText.Px(v),
    };

    string Range(Estimate e, GroupUnit u, double d) =>
        e.Low is { } lo && e.High is { } hi ? Len(lo, u, d, false) + " – " + Len(hi, u, d, false) : "–";

    /// <summary>The figures and size ranges of what the sheet shows now: the chosen group, or the groups taken together.</summary>
    void Show()
    {
        StatLines.Clear();
        SizeLines.Clear();
        Spread = null;
        Sizes = [];
        SpreadNote = FewNote = SpreadTitle = SizeSetup = CentreNote = "";
        if (Mode == Ladder) { ShowLadderRead(); ShowRanking(); HasSpread = HasSizes = false; return; }
        if (Mode == ShotMarker) { ShowShotMarkerString(); HasSpread = HasSizes = false; return; }
        var groups = Mode == One
            ? (Selected is { } g ? [g.Shots] : new List<GroupShots>())
            : Groups.Where(i => i.On).Select(i => i.Shots).ToList();
        if (Mode == Together && groups.Count == 0 && HasGroups) SpreadNote = Loc.T("GroupStats.PickTogether");
        var (used, unit, leftOut) = Core.GroupStats.Usable(groups);
        var sp = Core.GroupStats.Of(groups);
        Spread = sp;
        HasSpread = sp != null;
        if (sp == null) { HasSizes = false; return; }
        double d = sp.DistanceM;
        SpreadTitle = Mode == One ? Selected?.Title ?? "" : Loc.F("GroupStats.TogetherTitle", sp.Groups, sp.Shots);

        void Line(string key, string value, string range)
        {
            string fig = Loc.T(key);
            StatLines.Add(new StatLine(fig, value, range, range == "–" ? $"{fig}: {value}" : $"{fig}: {value}, {Loc.T("GroupStats.ColRange")} {range}"));
        }
        Line("GroupStats.FigShots", Mode == One ? sp.Shots.ToString(Loc.Culture) : Loc.F("GroupStats.ShotsInGroups", sp.Shots, sp.Groups), "–");
        if (sp.Df >= 1)
        {
            Line("GroupStats.FigSdX", Len(sp.SdX.Value, unit, d), Range(sp.SdX, unit, d));
            Line("GroupStats.FigSdY", Len(sp.SdY.Value, unit, d), Range(sp.SdY, unit, d));
        }
        Line("GroupStats.FigMeanRadius", Len(sp.MeanRadius, unit, d), "–");
        // One group also gets GMP's mean radius, about its weighted centre, named after the shot-group sheet
        // that shows the same figure
        double window = Mode == One && groups.Count == 1 && unit != GroupUnit.Mil ? groups[0].WindowMeanRadius : double.NaN;
        if (double.IsFinite(window)) Line("Numbers.GroupStats.FigWindowMeanRadius", Len(window, unit, d), "–");
        CentreNote = CentreNoteOf(sp.MeanRadius, window);
        if (sp.Df >= 1)
        {
            Line("GroupStats.FigLongRun", Len(sp.LongRunMeanRadius.Value, unit, d), Range(sp.LongRunMeanRadius, unit, d));
            Line("GroupStats.FigCep", Len(sp.Cep.Value, unit, d), Range(sp.Cep, unit, d));
        }
        Line(Mode == One ? "GroupStats.FigEs" : "GroupStats.FigLargestEs", Len(sp.LargestEs, unit, d), "–");

        var notes = new List<string>();
        if (unit == GroupUnit.Mil) notes.Add(Loc.T("GroupStats.InMil"));
        if (unit == GroupUnit.Px) notes.Add(Loc.T("GroupStats.InPx"));
        if (Mode == Together && leftOut > 0) notes.Add(Loc.F("GroupStats.LeftOut", leftOut));
        SpreadNote = string.Join(" ", notes);
        FewNote = sp.Df < 1 ? Loc.T("GroupStats.NoSpread") : sp.Few ? Loc.F("GroupStats.Few", ShotStats.FewShots) : "";
        ShowSizes(sp, unit);
    }

    /// <summary>The note under the figures: the measured mean radius is about the plain average, the
    /// window's about a weighted centre, and, for one group, how far apart the two are here (they can differ by a quarter
    /// or more when one hit is far from the rest).</summary>
    internal static string CentreNoteOf(double measured, double window)
    {
        string note = Loc.T("Numbers.GroupStats.CentreNote");
        if (!double.IsFinite(window) || !(window > 0) || !double.IsFinite(measured)) return note;
        return note + " " + Loc.F("Numbers.GroupStats.CentreGap0", Loc.F("Common.Percent", Format.Percent(Math.Abs(measured - window) / window)));
    }

    readonly Dictionary<(double, int, int), SizeRange?> _sizeCache = [];

    /// <summary>The size ranges for the default shots and the typed one, from the spread's σ and its degrees of freedom.</summary>
    void ShowSizes(GroupSpread sp, GroupUnit unit)
    {
        HasSizes = false;
        if (sp.Df < 1 || !(sp.Sigma.Value > 0)) return;
        var shots = DefaultShots.ToList();
        if (Shown.Shots > 0 && !shots.Contains(Shown.Shots)) shots.Add(Shown.Shots);
        shots.Sort();
        var sizes = new List<SizeRange>();
        foreach (int n in shots)
        {
            var key = (sp.Sigma.Value, sp.Df, n);
            if (!_sizeCache.TryGetValue(key, out var range))
            {
                if (_sizeCache.Count > 64) _sizeCache.Clear();
                range = _sizeCache[key] = Core.GroupStats.Expected(sp.Sigma.Value, sp.Df, n);
            }
            if (range != null) sizes.Add(range);
        }
        Sizes = sizes;
        double d = sp.DistanceM;
        foreach (var z in sizes)
        {
            string esMid = Len(z.EsMid, unit, d, false), esRange = Len(z.EsLow, unit, d, false) + " – " + Len(z.EsHigh, unit, d, false);
            string mrMid = Len(z.MrMid, unit, d, false), mrRange = Len(z.MrLow, unit, d, false) + " – " + Len(z.MrHigh, unit, d, false);
            SizeLines.Add(new SizeLine(z.Shots.ToString(Loc.Culture), esMid, esRange, mrMid, mrRange,
                Loc.F("GroupStats.SizeSpoken", z.Shots, esMid, esRange, mrMid, mrRange)));
        }
        HasSizes = sizes.Count > 0;
        SizeSetup = Loc.F("GroupStats.SizeSetup", sp.Shots, Len(sp.Sigma.Value, unit, d, false));
    }

    [RelayCommand]
    public void ShowFile() { if (_book != null) Reveal.InFolder(_book.File); }
}
