using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.App.Services;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Group;

/// <summary>A sheet or a group in a segment row.</summary>
public sealed record GroupTab(int Index, string Title, bool On, string Unnamed = "")
{
    /// <summary>What a screen reader hears: the title, or <see cref="Unnamed"/> when the user left it blank.</summary>
    public string Spoken => string.IsNullOrWhiteSpace(Title) ? Unnamed : Title;
}

/// <summary>A figure beside the target: its label, the length in mm or inches, and the angle at the distance.</summary>
public sealed record GroupFigure(string Label, string Value, string Angle);

/// <summary>A shot in the list: its number, where it hit from the target's centre, and whether it is a flyer. The rows
/// live on across changes (<see cref="GroupViewModel"/> sets them in place), so a row's buttons stay where the keys and a
/// screen reader are, and the flyer button reports its new state.</summary>
public sealed partial class GroupShot(int index, string number, string where, bool flyer) : ObservableObject
{
    /// <summary>The shot's place among the group's points (the point of aim counted), which the commands change.</summary>
    [ObservableProperty] int _index = index;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FlyerName), nameof(DeleteName))] string _number = number;
    [ObservableProperty] string _where = where;
    [ObservableProperty] bool _flyer = flyer;

    /// <summary>What a screen reader says for the row's buttons: the action with the shot's number ("Flyer, shot 3"), so
    /// a list of identical buttons can be told apart.</summary>
    public string FlyerName => Loc.F("Group.FlyerShot", Number);
    public string DeleteName => Loc.F("Group.DeleteShot", Number);
}

/// <summary>Shot groups: GMP's shot group tabs (its ShotGroupTabViewModel, Gordon's Reloading Tool's shot group
/// window) with Ogive's face. The sheets live in the load as GMP keeps them (<see cref="ShotGroups"/>), so a load
/// opens the same in GMP; every change is written to the load as one undo step. Shots are clicked on the target or
/// typed as distances from its centre; the figures are GMP's <see cref="ShotGroupStats"/>.</summary>
public sealed partial class GroupViewModel : ObservableObject
{
    const double MmPerInch = 25.4, MPerYard = 0.9144;

    LoadSession? _session;
    long _id;
    /// <summary>Group sizes and rings by the length row; the shooting distance by the range row.</summary>
    bool _imperial, _rangeImperial, _showing, _writing;
    string? _shownDistance;
    int _epoch;   // counts opens and closes: a photo read finishing late must not write into a sheet shown since
    readonly List<(double X, double Y)> _refPoints = [];

    /// <summary>The program's file picker for a photo (set by the shell); null path when cancelled.</summary>
    public Func<Task<string?>>? PickPhoto { get; set; }
    /// <summary>Where the ring settings are kept between runs (set by the shell).</summary>
    public Prefs? Prefs { get; set; }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _poaMode;
    /// <summary>Setting the scale: two clicks on the picture, then the distance between them.</summary>
    [ObservableProperty] bool _referenceMode;
    [ObservableProperty] string _refDistanceText = "";
    /// <summary>The scale's two points typed instead of clicked (1.1, review N18): how far across and down the picture,
    /// in percent, 0 at the left and top edge. A valid set of four is the two points, as two clicks are.</summary>
    [ObservableProperty] string _refX1Text = "", _refY1Text = "", _refX2Text = "", _refY2Text = "";
    bool _syncingRef;
    [ObservableProperty] string _noteText = "";
    [ObservableProperty] int _noteIndex = -1;
    [ObservableProperty] bool _ringsOn;
    /// <summary>The distance between two rings in the length unit; kept in the preferences, not in the load.</summary>
    [ObservableProperty] string _ringText = "";
    [ObservableProperty] TargetPicture? _picture;
    [ObservableProperty] string _rightText = "";
    [ObservableProperty] string _upText = "";
    /// <summary>The shooting distance as typed; the view hands it over on Enter or when the box loses focus, so
    /// one entry is one undo step and the text is never rewritten while it is being typed.</summary>
    [ObservableProperty] string _distanceText = "";
    /// <summary>The sheet's tab is ticked "Show in report" (GMP's box, which its report and Ogive's card follow).</summary>
    [ObservableProperty] bool _showOnCard = true;
    [ObservableProperty] string _problem = "";
    [ObservableProperty] string _scoreText = "";

    public ShotGroupSheet? Sheet { get; private set; }
    public int GroupIndex { get; private set; }
    public ShotGroup? Group => Sheet is { } s && GroupIndex < s.Groups.Count ? s.Groups[GroupIndex] : null;
    /// <summary>How else a photo gets in: the paste keys of this system, or a dropped file.</summary>
    public string PasteHint => Loc.F("Group.PasteHint", OperatingSystem.IsMacOS() ? "⌘V" : "Ctrl+V");
    public bool HasSheet => Sheet != null;
    public bool NoSheet => Sheet == null;
    public bool HasPicture => Picture != null;
    public bool NeedsPicture => Sheet != null && Picture == null;
    public bool HasScale => Sheet is { } s && s.MmPerPixelOf(Group) > 0;
    public bool NoScale => HasSheet && HasPicture && !HasScale;
    public bool ShotsMode => !PoaMode && !ReferenceMode;
    public bool HasNotes => NoteRows.Count > 0;
    public bool NoteSelected => NoteIndex >= 0 && NoteIndex < NoteRows.Count;
    public bool RefReady => ReferenceMode && _refPoints.Count == 2;
    public string RefStep => Loc.T(_refPoints.Count switch { 0 => "Group.RefFirst", 1 => "Group.RefSecond", _ => "Group.RefDistance" });
    public bool HasFigures => Figures.Count > 0;
    public bool HasShots => Shots.Count > 0;
    public bool HasScore => ScoreText.Length > 0;
    public bool HasProblem => Problem.Length > 0;
    public bool ManySheets => Sheets.Count > 1;
    public string LengthUnit => _imperial ? "in" : "mm";
    public string DistanceUnit => _rangeImperial ? "yd" : "m";

    public ObservableCollection<GroupTab> Sheets { get; } = [];
    public ObservableCollection<GroupTab> Groups { get; } = [];
    public ObservableCollection<GroupFigure> Figures { get; } = [];
    public ObservableCollection<GroupShot> Shots { get; } = [];
    public ObservableCollection<GroupTab> NoteRows { get; } = [];

    partial void OnPoaModeChanged(bool value)
    {
        if (value) ReferenceMode = false;
        OnPropertyChanged(nameof(ShotsMode));
    }

    partial void OnReferenceModeChanged(bool value)
    {
        if (value) PoaMode = false;
        _refPoints.Clear();
        if (value) { RefDistanceText = ""; SeedRefBoxes(); }
        OnPropertyChanged(nameof(ShotsMode));
        RefreshRef();
        if (!_showing) Show();
    }

    /// <summary>The boxes start at the line the sheet already has (its scale, or the plain starting line).</summary>
    void SeedRefBoxes()
    {
        if (Sheet is not { } sheet) return;
        var r = sheet.ReferenceOf(Group);
        SetRefBoxes((r.X1, r.Y1), (r.X2, r.Y2));
    }

    void SetRefBoxes((double X, double Y) a, (double X, double Y) b)
    {
        _syncingRef = true;
        try { (RefX1Text, RefY1Text, RefX2Text, RefY2Text) = (Percent(a.X), Percent(a.Y), Percent(b.X), Percent(b.Y)); }
        finally { _syncingRef = false; }
    }

    /// <summary>Points cleared by a click: the boxes no longer show the old numbers.</summary>
    void ClearRefBoxes()
    {
        _syncingRef = true;
        try { RefX1Text = RefY1Text = RefX2Text = RefY2Text = ""; }
        finally { _syncingRef = false; }
    }

    static string Percent(double v) => (v * 100).ToString("0.#", Loc.Culture);

    partial void OnRefX1TextChanged(string value) => TypedRefPoints();
    partial void OnRefY1TextChanged(string value) => TypedRefPoints();
    partial void OnRefX2TextChanged(string value) => TypedRefPoints();
    partial void OnRefY2TextChanged(string value) => TypedRefPoints();

    /// <summary>Four numbers from 0 to 100 are the scale's two points, as two clicks are; anything else is no reference
    /// (the points are cleared, so Set scale is off) and says so, unless a box is only empty while it is typed.</summary>
    void TypedRefPoints()
    {
        if (_syncingRef || !ReferenceMode) return;
        var v = new double[4];
        string[] t = [RefX1Text, RefY1Text, RefX2Text, RefY2Text];
        // a box still showing a clicked point keeps that point exactly (the box shows it to 0.1 %)
        double[] had = _refPoints.Count == 2 ? [_refPoints[0].X, _refPoints[0].Y, _refPoints[1].X, _refPoints[1].Y] : [];
        for (int i = 0; i < 4; i++)
        {
            if (had.Length == 4 && t[i] == Percent(had[i])) { v[i] = had[i] * 100; continue; }
            if (!Format.TryParse(t[i], out v[i]) || double.IsNaN(v[i]) || v[i] < 0 || v[i] > 100)
            {
                // what the boxes show is not two points, so there is no reference to set; said, unless a box is only
                // empty (still being typed)
                if (_refPoints.Count > 0) { _refPoints.Clear(); RefreshRef(); Show(); }
                Problem = t.Any(string.IsNullOrWhiteSpace) ? "" : Loc.T("Group.RefPointBad");
                return;
            }
        }
        _refPoints.Clear();
        _refPoints.Add((v[0] / 100, v[1] / 100));
        _refPoints.Add((v[2] / 100, v[3] / 100));
        Problem = "";
        RefreshRef();
        Show();
    }

    void RefreshRef()
    {
        OnPropertyChanged(nameof(RefReady));
        OnPropertyChanged(nameof(RefStep));
    }
    partial void OnProblemChanged(string value) => OnPropertyChanged(nameof(HasProblem));
    partial void OnScoreTextChanged(string value) => OnPropertyChanged(nameof(HasScore));
    [RelayCommand] void UseShots() => PoaMode = ReferenceMode = false;
    [RelayCommand] void UsePoa() => PoaMode = true;
    [RelayCommand] void UseReference() => ReferenceMode = true;

    /// <summary>Opens on the load's first sheet (or the one shown last, when it is still there).</summary>
    public void Open(LoadSession session, bool imperial) => Open(session, imperial, imperial);

    /// <summary>Opens in the units shown (lengths by the length row, the distance by the range row).</summary>
    public void Open(LoadSession session, UnitSet units) => Open(session, UnitRows.LengthImperial(units), Core.Store.RangeDays.Imperial(units));

    void Open(LoadSession session, bool imperial, bool rangeImperial)
    {
        if (!ReferenceEquals(session, _session)) { _id = 0; GroupIndex = 0; }
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _session = session;
        session.InputsChanged += OnInputsChanged;
        _imperial = imperial;
        _rangeImperial = rangeImperial;
        _epoch++;
        Problem = "";
        PoaMode = ReferenceMode = false;
        NoteIndex = -1;
        RingsOn = Prefs?.GroupRings ?? false;
        RingText = RingLength(Prefs?.GroupRingMm ?? 10);
        RightText = UpText = "";
        _shownDistance = null;
        Reload();
        IsOpen = true;
    }

    /// <summary>The units changed while the sheet is open: the figures, the shot list, the rings and what is typed
    /// but not yet used follow.</summary>
    public void SetUnits(UnitSet units)
    {
        bool imperial = UnitRows.LengthImperial(units), rangeImperial = Core.Store.RangeDays.Imperial(units);
        if (!IsOpen || (imperial == _imperial && rangeImperial == _rangeImperial)) return;
        if (imperial != _imperial)
        {
            double k = imperial ? 1 / MmPerInch : MmPerInch;
            string Typed(string text) => Format.TryParse(text, out double v) && double.IsFinite(v) ? (v * k).ToString("0.###", Loc.Culture) : text;
            (RefDistanceText, RightText, UpText) = (Typed(RefDistanceText), Typed(RightText), Typed(UpText));
        }
        _imperial = imperial;
        _rangeImperial = rangeImperial;
        _showing = true;
        RingText = RingLength(Prefs?.GroupRingMm ?? 10);   // shown again, never written back rounded
        _showing = false;
        Show();
    }

    [RelayCommand]
    public void Close()
    {
        if (_session != null) _session.InputsChanged -= OnInputsChanged;
        _epoch++;
        IsOpen = false;
        // a closed sheet holds no photo: the sheet's bytes and the decorated copy the view draws are let go (0.11)
        _refPoints.Clear();
        Picture = null;
        Sheet = null;
    }

    // a change to the load made elsewhere (an undo or redo): show the load as it is now, so the next click never
    // writes back the sheet as it was before (GMP's SyncTabs)
    void OnInputsChanged(string section, string name)
    {
        if (!_writing && IsOpen) Reload();
    }

    /// <summary>Reads the sheets from the load again: after a change, or an undo while open.</summary>
    void Reload()
    {
        if (_session is not { } s) return;
        var sheets = ShotGroups.Sheets(s.Doc);
        if (sheets.Count > 0 && sheets.All(x => x.Id != _id)) { _id = sheets[0].Id; GroupIndex = 0; }
        var now = sheets.FirstOrDefault(x => x.Id == _id);
        Sheet = now?.Sheet;
        _showing = true;
        ShowOnCard = now?.ShowInReport ?? true;
        _showing = false;
        // a GMP sheet with no group gets "Group 1", as GMP's shot group tab adds it on open
        if (now != null && Sheet!.Groups.Count == 0)
        {
            Sheet = Sheet with { Groups = [new ShotGroup(Loc.F("Group.GroupName", 1))] };
            GroupIndex = 0;
        }
        if (Sheet != null && GroupIndex >= Sheet.Groups.Count) GroupIndex = Math.Max(0, Sheet.Groups.Count - 1);
        Sheets.Clear();
        foreach (var (x, i) in sheets.Select((x, i) => (x, i))) Sheets.Add(new(i, x.Title, x.Id == _id, Loc.T("Group.UntitledSheet")));
        Show();
    }

    /// <summary>Shows the sheet: the drawing, the group tabs, the figures and the shot list.</summary>
    void Show()
    {
        _showing = true;
        Groups.Clear();
        Figures.Clear();
        var shots = new List<(int Index, string Number, string Where, bool Flyer)>();
        ScoreText = "";
        Picture = Sheet is { } sh ? Decorated(sh) : null;
        NoteRows.Clear();
        if (Sheet is { } sheet)
        {
            foreach (var (g, i) in sheet.Groups.Select((g, i) => (g, i))) Groups.Add(new(i, g.Name, i == GroupIndex, Loc.F("Group.GroupName", i + 1)));
            // only when the stored distance reads differently: a click elsewhere never rewrites what is being typed
            string distance = Distance(sheet.ShootDistanceM);
            if (distance != _shownDistance) DistanceText = _shownDistance = distance;
            if (Group is { } group)
            {
                if (ShotGroups.Figures(sheet, group) is { } f) AddFigures(f);
                int n = 0;
                foreach (var (p, i) in group.Points.Select((p, i) => (p, i)))
                {
                    if (p.PointOfAim) continue;
                    var (right, up) = ShotGroups.ToMm(sheet, group, p);
                    shots.Add((i, (++n).ToString(Loc.Culture), HasScale ? $"{Signed(right)} / {Signed(up)} {LengthUnit}" : "", p.Flyer));
                }
                foreach (var (note, k) in group.Notes.Select((note, k) => (note, k)))
                    NoteRows.Add(new(k, $"#{k + 1} {note.Text.Split('\n')[0].Trim()}", k == NoteIndex));
                var score = ShotGroupScore.Of(group);
                if (score.Any) ScoreText = Loc.F("Group.ScoreText", score.Total, score.Max, score.X);
            }
        }
        SetShots(shots);
        if (NoteIndex >= NoteRows.Count) NoteIndex = -1;
        ShowNoteText();
        _showing = false;
        foreach (var name in new[] { nameof(HasNotes), nameof(NoteSelected), nameof(RefReady), nameof(RefStep), nameof(Sheet), nameof(Group), nameof(HasSheet), nameof(NoSheet), nameof(HasPicture), nameof(NeedsPicture),
                     nameof(HasScale), nameof(NoScale), nameof(HasFigures), nameof(HasShots), nameof(ManySheets), nameof(LengthUnit), nameof(DistanceUnit) })
            OnPropertyChanged(name);
    }

    /// <summary>Sets the shot list in place, row by row: the rows (and so their buttons, where the keys may be) stay, a
    /// changed flyer is reported by its button, and only rows past the new end are added or removed.</summary>
    void SetShots(List<(int Index, string Number, string Where, bool Flyer)> now)
    {
        for (int k = 0; k < now.Count; k++)
        {
            var (index, number, where, flyer) = now[k];
            if (k < Shots.Count)
            {
                var row = Shots[k];
                row.Index = index;
                row.Number = number;
                row.Where = where;
                row.Flyer = flyer;
            }
            else Shots.Add(new(index, number, where, flyer));
        }
        while (Shots.Count > now.Count) Shots.RemoveAt(Shots.Count - 1);
    }

    /// <summary>The drawing with what sits on it: the group's notes, the scale's points while it is being set, the rings.</summary>
    TargetPicture? Decorated(ShotGroupSheet sheet)
    {
        if (ShotGroups.Picture(sheet, GroupIndex) is not { } pic) return null;
        var g = Group;
        IReadOnlyList<(double, double)> refs = !ReferenceMode ? [] : _refPoints.Count > 0 ? _refPoints.ToList()
            : sheet.MmPerPixelOf(g) > 0 && sheet.ReferenceOf(g) is var r ? [(r.X1, r.Y1), (r.X2, r.Y2)] : [];
        return pic with
        {
            Notes = g == null ? [] : ShotGroups.NoteBoxes(sheet, g, _imperial),
            RefPoints = refs,
            Rings = RingsOn && ShotGroups.Rings(sheet, g, RingMm()) is { } rings ? rings : null,
        };
    }

    void AddFigures(GroupFigures f)
    {
        Figures.Add(new(Loc.T("Group.Shots"), f.Count.ToString(Loc.Culture), ""));
        if (!f.HasScale) { Figures.Add(new(Loc.T("Group.Es"), ShotGroupText.Px(f.EsPx), "")); return; }   // GMP: ES in px, nothing else, without a scale
        // no angle without a distance (a GMP sheet can hold 0)
        void Add(string key, double mm) => Figures.Add(new(Loc.T(key), $"{Length(mm)} {LengthUnit}", f.DistanceM > 0
            ? $"{ShotGroupText.Moa(mm, f.DistanceM)}  ·  {ShotGroupText.Mil(mm, f.DistanceM)}"
            : "–"));
        Add("Group.Es", f.EsMm);
        Add("Group.MeanRadius", f.MeanRadiusMm);
        Add("Group.Sd", f.SdMm);
        Add("Group.Width", f.WidthMm);
        Add("Group.Height", f.HeightMm);
        Add("Group.Minimum", f.MinMm);
        Add("Group.Mean", f.MeanMm);
        if (f.PoaHorizontalMm is { } h) Add("Group.PoaH", h);
        if (f.PoaVerticalMm is { } v) Add("Group.PoaV", v);
    }

    string Length(double mm) => ShotGroupText.Length(mm, _imperial, unit: false);
    string Signed(double mm) => Format.Signed((mm >= 0 ? "+" : "") + Length(mm));
    // GMP's "0.##" (ShotGroupViewModel)
    string Distance(double m) => (_rangeImperial ? m / MPerYard : m).ToString("0.##", Loc.Culture);

    /// <summary>Writes a changed sheet to the load (one undo step) and shows it. False when nothing was written.</summary>
    bool Commit(ShotGroupSheet sheet)
    {
        if (_session is not { } s) return false;
        _writing = true;
        try
        {
            if (!ShotGroups.Write(s.Doc, _id, sheet)) { Reload(); return false; }
        }
        catch (InvalidOperationException) { Problem = Loc.T("Group.Locked"); return false; }
        finally { _writing = false; }
        Problem = "";
        Reload();
        return true;
    }

    ShotGroupSheet WithGroup(ShotGroupSheet sheet, ShotGroup g) =>
        sheet with { Groups = sheet.Groups.Select((x, i) => i == GroupIndex ? g : x).ToList() };

    /// <summary>A new sheet on Ogive's plain target, with one empty group.</summary>
    [RelayCommand]
    void NewSheet()
    {
        if (_session is not { } s) return;
        var sheet = Fresh();
        _writing = true;
        try { _id = ShotGroups.Add(s.Doc, sheet); }
        catch (InvalidOperationException) { Problem = Loc.T("Group.Locked"); return; }
        finally { _writing = false; }
        GroupIndex = 0;
        Reload();
    }

    ShotGroupSheet Fresh() => ShotGroups.NewSheet(Loc.T("Group.NewSheet"), Loc.F("Group.GroupName", 1), _rangeImperial ? 100 * MPerYard : 100);

    /// <summary>A sheet GMP made without a picture gets Ogive's plain target and its scale; its shots stay.</summary>
    [RelayCommand]
    void UsePlainTarget()
    {
        if (Sheet is not { } sheet) return;
        var plain = ShotGroups.NewSheet(sheet.Title, "");
        Commit(sheet with { Picture = plain.Picture, Ref1X = plain.Ref1X, Ref1Y = plain.Ref1Y, Ref2X = plain.Ref2X, Ref2Y = plain.Ref2Y, RefDistanceMm = plain.RefDistanceMm });
    }

    [RelayCommand]
    void AddGroup()
    {
        if (Sheet is not { } sheet) return;
        GroupIndex = sheet.Groups.Count;
        Commit(sheet with { Groups = [.. sheet.Groups, new ShotGroup(Loc.F("Group.GroupName", sheet.Groups.Count + 1))] });
    }

    [RelayCommand]
    void SelectGroup(GroupTab? tab)
    {
        if (tab == null) return;
        GroupIndex = tab.Index;
        Show();
    }

    [RelayCommand]
    void SelectSheet(GroupTab? tab)
    {
        if (tab == null || _session is not { } s) return;
        var sheets = ShotGroups.Sheets(s.Doc);
        if (tab.Index >= sheets.Count) return;
        _id = sheets[tab.Index].Id;
        GroupIndex = 0;
        Reload();
    }

    /// <summary>A click on the target: a shot (or the point of aim in that mode) where it fell, or removes the shot
    /// nearest it.</summary>
    public void Pick(double x, double y, bool remove)
    {
        if (Sheet is not { } sheet || Group is not { } g) return;
        if (ReferenceMode)
        {
            if (remove) { _refPoints.Clear(); ClearRefBoxes(); RefreshRef(); Show(); return; }
            if (_refPoints.Count >= 2) { _refPoints.Clear(); ClearRefBoxes(); }
            _refPoints.Add((Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)));
            if (_refPoints.Count == 2) SetRefBoxes(_refPoints[0], _refPoints[1]);
            RefreshRef();
            Show();
            return;
        }
        if (remove)
        {
            int i = ShotGroups.Nearest(sheet, g, x, y, 0.025);
            if (i >= 0) Commit(WithGroup(sheet, g with { Points = g.Points.Where((_, k) => k != i).ToList() }));
            return;
        }
        Place(sheet, g, new ShotPoint(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)));
    }

    void Place(ShotGroupSheet sheet, ShotGroup g, ShotPoint p)
    {
        if (PoaMode) Commit(WithGroup(sheet, g with { Points = [.. g.Points.Where(q => !q.PointOfAim), p with { PointOfAim = true }] }));
        else Commit(WithGroup(sheet, g with { Points = [.. g.Points, p] }));
    }

    /// <summary>A shot typed as how far right of and above the target's centre it hit.</summary>
    [RelayCommand]
    void AddTyped()
    {
        if (Sheet is not { } sheet || Group is not { } g) return;
        if (!Format.TryParse(RightText, out double right) || !Format.TryParse(UpText, out double up)) { Problem = Loc.T("Group.TypeBoth"); return; }
        double k = _imperial ? MmPerInch : 1;
        if (ShotGroups.FromMm(sheet, g, right * k, up * k) is not { } p) { Problem = Loc.T("Group.NoReference"); return; }
        if (p.X is < 0 or > 1 || p.Y is < 0 or > 1) { Problem = Loc.T("Group.OffTarget"); return; }
        RightText = UpText = "";
        Place(sheet, g, p);
    }

    [RelayCommand]
    void DeleteShot(GroupShot? shot)
    {
        if (shot == null || Sheet is not { } sheet || Group is not { } g) return;
        Commit(WithGroup(sheet, g with { Points = g.Points.Where((_, k) => k != shot.Index).ToList() }));
    }

    [RelayCommand]
    void ToggleFlyer(GroupShot? shot)
    {
        if (shot == null || Sheet is not { } sheet || Group is not { } g || shot.Index >= g.Points.Count) return;
        Commit(WithGroup(sheet, g with { Points = g.Points.Select((p, k) => k == shot.Index ? p with { Flyer = !p.Flyer } : p).ToList() }));
    }

    [RelayCommand]
    void ClearPoa()
    {
        if (Sheet is not { } sheet || Group is not { } g || g.Poa is null) return;
        Commit(WithGroup(sheet, g with { Points = g.Points.Where(p => !p.PointOfAim).ToList() }));
    }

    // the view sets the text on Enter or lost focus only: one entry, one undo step; a bad value puts back the old
    // text, as GMP does
    partial void OnDistanceTextChanged(string value)
    {
        if (_showing || Sheet is not { } sheet) return;
        if (!Format.TryParse(value, out double d) || d <= 0)
        {
            _showing = true;
            DistanceText = _shownDistance = Distance(sheet.ShootDistanceM);
            _showing = false;
            return;
        }
        double m = _rangeImperial ? d * MPerYard : d;
        // the text as shown already stands for the stored distance: nothing to write (no drift from rounding)
        if (value.Trim() == Distance(sheet.ShootDistanceM) || Math.Abs(m - sheet.ShootDistanceM) <= 1e-9) return;
        Commit(sheet with { ShootDistanceM = m });
    }

    partial void OnShowOnCardChanged(bool value)
    {
        if (_showing || _session is not { } s || Sheet is null) return;
        _writing = true;
        try
        {
            if (!ShotGroups.SetShowInReport(s.Doc, _id, value)) { Reload(); return; }
        }
        catch (InvalidOperationException) { Problem = Loc.T("Group.Locked"); return; }
        finally { _writing = false; }
        Problem = "";
    }

    // ── a photo as the background ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Asks for a photo of a real target (PNG or JPEG) and puts it behind the shots. The file is read off the
    /// screen's thread; if the sheet is closed or another opened while it was read, the result is dropped.</summary>
    [RelayCommand]
    async Task LoadPhotoAsync()
    {
        // with no sheet yet, the photo gets a new one, made only once a photo is picked and read (a cancelled picker
        // leaves no empty sheet behind), in the same undo step as the photo
        if (PickPhoto == null) return;
        await PutPhotoAsync(async () => await PickPhoto() is { } path ? await Task.Run(() => ShotGroups.ReadPhoto(path)) : null);
    }

    /// <summary>A picture file dropped on the target area.</summary>
    public Task DropPhotoAsync(string path) => PutPhotoAsync(async () => await Task.Run(() => ShotGroups.ReadPhoto(path)));

    /// <summary>A picture from the clipboard (Ctrl+V): picture data or a copied file, read by format name as GMP does.</summary>
    public Task PastePhotoAsync(IEnumerable<string> formats, Func<string, Task<object?>> getData) => PutPhotoAsync(() => ClipboardPhotoAsync(formats, getData));

    /// <summary>The first format that gives a usable picture; when none does, what was wrong with the copied file or
    /// picture data; null when the clipboard holds no picture at all (text, say).</summary>
    static async Task<(ShotGroupPicture? Picture, string? Error)?> ClipboardPhotoAsync(IEnumerable<string> formats, Func<string, Task<object?>> getData)
    {
        (ShotGroupPicture? Picture, string? Error)? bad = null;
        foreach (var format in ClipboardImages.Order(formats))
        {
            object? data;
            try { data = await getData(format); }
            catch (Exception) { continue; }   // a format the platform cannot deliver (seen on macOS and X11)
            if (data is IEnumerable<IStorageItem> files)
            {
                foreach (var path in files.Select(f => f.TryGetLocalPath()).OfType<string>())
                {
                    var file = await Task.Run(() => ShotGroups.ReadPhoto(path));
                    if (file.Picture != null) return file;
                    bad = file;
                }
            }
            else if (data is byte[])
            {
                var read = await Task.Run(() => ClipboardImages.Bytes(format, data) is { } bytes
                    ? ShotGroups.ReadPhoto(bytes, Loc.T("Group.ClipboardName")) : (null, "Group.PhotoUnreadable"));
                if (read.Picture is { } pic)
                    return (pic with { Name = pic.Name + (pic.Type == "jpeg" ? ".jpg" : ".png") }, null);
                if (IsPictureFormat(format)) bad ??= read;   // other bytes (rich text and the like) say nothing
            }
        }
        return bad;
    }

    static bool IsPictureFormat(string format) => format == ClipboardImages.Bitmap || format is "Unknown_Format_8" or "Unknown_Format_17" or "CF_DIB" or "CF_DIBV5"
        || new[] { "png", "jpg", "jpeg", "jfif", "tiff", "gif", "bmp", "image" }.Any(k => format.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>The one way a photo gets behind the shots, wherever it comes from.</summary>
    async Task PutPhotoAsync(Func<Task<(ShotGroupPicture? Picture, string? Error)?>> read)
    {
        if (!IsOpen || _session == null) return;
        int epoch = _epoch;
        long id = _id;
        bool fresh = Sheet == null;
        // the view does not wait for a drop or a paste, so a failure is said on the sheet here
        try { await ReadAndPutAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("a target photo", e);
            Problem = Loc.T("Group.PhotoUnreadable");
        }

        async Task ReadAndPutAsync()
        {
            if (await read() is not var (pic, error)) return;
            if (epoch != _epoch || !IsOpen || id != _id || (Sheet == null) != fresh || _session is not { } s) return;   // a late result never writes
            if (pic == null) { Problem = Loc.T(error ?? "Group.PhotoUnreadable"); return; }
            // all the load's photos together must leave a load GMP and Ogive can open again
            if (!ShotGroups.Fits(s.Doc, Sheet ?? Fresh(), pic)) { Problem = Loc.T("Group.LoadTooBig"); return; }
            PoaMode = ReferenceMode = false;
            using (s.Doc.UndoStep())
            {
                if (fresh) NewSheet();
                if (Sheet is { } sheet && Commit(ShotGroups.WithPhoto(sheet, pic)))
                    ReferenceMode = true;   // the next step: tell the program how far apart two points are
            }
        }
    }

    /// <summary>The two clicked points and the typed distance set the scale (one undo step).</summary>
    [RelayCommand]
    void SetScale()
    {
        if (Sheet is not { } sheet || _refPoints.Count != 2) return;
        if (!Format.TryParse(RefDistanceText, out double d) || d <= 0) { Problem = Loc.T("Group.RefBad"); return; }
        double mm = d * (_imperial ? MmPerInch : 1);
        var (a, b) = (_refPoints[0], _refPoints[1]);
        double w = sheet.Picture?.Width ?? 1, h = sheet.Picture?.Height ?? 1;
        if (Math.Abs(a.X - b.X) * w + Math.Abs(a.Y - b.Y) * h < 2) { Problem = Loc.T("Group.RefClose"); return; }
        _refPoints.Clear();
        ReferenceMode = false;
        Commit(ShotGroups.WithScale(sheet, GroupIndex, a, b, mm));
    }

    // ── dragging a shot ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A shot dragged to (x, y) and let go: one write, so one undo step however long the drag was.</summary>
    public void MoveShot(int index, double x, double y)
    {
        if (!IsOpen || Sheet is not { } sheet || Group is not { } g || index < 0 || index >= g.Points.Count) return;
        var moved = ShotGroups.MoveShot(g, index, x, y);
        if (moved.Points[index] == g.Points[index]) return;
        Commit(WithGroup(sheet, moved));
    }

    // ── notes ────────────────────────────────────────────────────────────────────────────────────────────────────

    void ShowNoteText() => NoteText = Group is { } g && NoteIndex >= 0 && NoteIndex < g.Notes.Count ? g.Notes[NoteIndex].Text : "";

    partial void OnNoteIndexChanged(int value)
    {
        OnPropertyChanged(nameof(NoteSelected));
        if (_showing) return;
        _showing = true;
        ShowNoteText();
        _showing = false;
        for (int i = 0; i < NoteRows.Count; i++) NoteRows[i] = NoteRows[i] with { On = i == value };
    }

    [RelayCommand]
    void SelectNote(GroupTab? tab) { if (tab != null) NoteIndex = tab.Index; }

    [RelayCommand]
    void AddNote()
    {
        if (Sheet is not { } sheet || Group is not { } g) return;
        string text = NoteText.Trim().Length > 0 && NoteIndex < 0 ? NoteText.Trim() : Loc.T("Group.NoteNew");
        NoteIndex = g.Notes.Count;
        Commit(WithGroup(sheet, g with { Notes = [.. g.Notes, ShotGroups.NewNote(g, text)] }));
    }

    [RelayCommand]
    void DeleteNote()
    {
        if (Sheet is not { } sheet || Group is not { } g || NoteIndex < 0 || NoteIndex >= g.Notes.Count) return;
        int i = NoteIndex;
        NoteIndex = -1;
        Commit(WithGroup(sheet, g with { Notes = g.Notes.Where((_, k) => k != i).ToList() }));
    }

    // the view hands the text over on lost focus (one entry, one undo step), like the distance
    partial void OnNoteTextChanged(string value)
    {
        if (_showing || Sheet is not { } sheet || Group is not { } g || NoteIndex < 0 || NoteIndex >= g.Notes.Count) return;
        if (g.Notes[NoteIndex].Text == value) return;
        int i = NoteIndex;
        Commit(WithGroup(sheet, g with { Notes = g.Notes.Select((n, k) => k == i ? n with { Text = value } : n).ToList() }));
    }

    // ── scoring rings (a view setting kept in the preferences, as GMP keeps no rings in the file) ───────────────

    string RingLength(double mm) => (_imperial ? mm / MmPerInch : mm).ToString("0.##", Loc.Culture);

    double RingMm() => Format.TryParse(RingText, out double d) && d > 0 ? RingClamp(d * (_imperial ? MmPerInch : 1)) : (Prefs?.GroupRingMm ?? 10);

    /// <summary>A ring size kept to what a target can have (0.1 to 1000 mm), so a huge typed size never reaches the
    /// settings file as infinity.</summary>
    static double RingClamp(double mm) => Math.Clamp(mm, 0.1, 1000);

    partial void OnRingsOnChanged(bool value)
    {
        if (Prefs != null && Prefs.GroupRings != value) { Prefs.GroupRings = value; Prefs.Save(); }
        if (!_showing && Sheet != null) Show();
    }

    partial void OnRingTextChanged(string value)
    {
        if (_showing) return;
        if (Format.TryParse(value, out double d) && d > 0 && Prefs != null)
        {
            double mm = RingClamp(d * (_imperial ? MmPerInch : 1));
            if (Math.Abs(mm - Prefs.GroupRingMm) > 1e-9) { Prefs.GroupRingMm = mm; Prefs.Save(); }
        }
        if (Sheet != null) Show();
    }

    /// <summary>Scores the group's shots by the rings and writes it as GMP's shot score (one undo step).</summary>
    [RelayCommand]
    void ScoreByRings()
    {
        if (Sheet is not { } sheet || Group is not { } g) return;
        if (ShotGroups.ScoreByRings(sheet, g, RingMm()) is not { } scored) { Problem = Loc.T("Group.NoReference"); return; }
        Commit(WithGroup(sheet, scored));
    }
}
