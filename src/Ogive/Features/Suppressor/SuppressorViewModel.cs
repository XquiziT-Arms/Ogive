using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Suppressor;

/// <summary>A can in the list, kept and updated in place while the can is there.</summary>
public sealed partial class CanRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] bool _on;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] bool _due;
    public string Spoken => string.Join(", ", new[] { Title, Detail, Due ? Loc.T("Suppressor.DueShort") : "" }.Where(x => x.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>An entry of the can's log.</summary>
public sealed record CanEventRow(string Id, string Kind, string DateText, string Detail, string Note)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasNote => Note.Length > 0;
    public string Spoken => string.Join(", ", new[] { Kind, DateText, Detail, Note }.Where(x => x.Length > 0));
}

/// <summary>A tag to pick for a string or group: a can's id, "off", or "" for none.</summary>
public sealed record TagChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A choice among fixed keys (a log entry's kind, a first round's state), its words from the language file.</summary>
public sealed partial class CanChoice(string key, string prefix) : ObservableObject
{
    public string Key { get; } = key;
    public string Title => Loc.T(prefix + Key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A measured string of the open load, with its tag. A pick the user makes is written at once (one undo step).
/// The row is kept across the sheet's refills while the string is there, so its picker is never taken away under the pick.</summary>
public sealed partial class CanStringRow : ObservableObject
{
    internal Action<CanStringRow>? Picked;
    bool _filling;

    public CanStringRow(string key, CanString s) { Key = key; String = s; }

    public string Key { get; }
    public CanString String { get; internal set; }
    public string Title => String.S.Sheet.Length > 0 ? $"{String.S.Sheet} · {String.S.Name}" : String.S.Name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty] string _firstText = "";
    public double? FirstMs => SuppressorStats.FirstShot(String.Velocities);
    public bool CanLogFirst => FirstMs != null;
    [ObservableProperty] IReadOnlyList<TagChoice> _choices = [];
    [ObservableProperty] TagChoice? _pick;
    public string Spoken => $"{Title}, {Detail}";

    internal void Fill(CanString s, IReadOnlyList<TagChoice> choices, string pickId, string detail, string firstText)
    {
        _filling = true;
        String = s;
        if (!choices.SequenceEqual(Choices)) Choices = choices;
        Pick = Choices.FirstOrDefault(c => c.Id == pickId) ?? Choices.FirstOrDefault();
        (Detail, FirstText) = (detail, firstText);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanLogFirst));
        _filling = false;
    }

    partial void OnPickChanged(TagChoice? value)
    {
        if (!_filling && value != null) Picked?.Invoke(this);
    }
}

/// <summary>A shot group of the open load, with its tag; kept across refills like <see cref="CanStringRow"/>.</summary>
public sealed partial class CanGroupRow : ObservableObject
{
    internal Action<CanGroupRow>? Picked;
    bool _filling;

    public CanGroupRow(string key, CanGroup g) { Key = key; Group = g; }

    public string Key { get; }
    public CanGroup Group { get; internal set; }
    public string Title => Group.Sheet.Length > 0 ? $"{Group.Sheet} · {Group.Name}" : Group.Name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    public (double Right, double Up)? First => SuppressorStats.FirstHit(Group);
    public bool CanLogFirst => First != null;
    [ObservableProperty] IReadOnlyList<TagChoice> _choices = [];
    [ObservableProperty] TagChoice? _pick;
    public string Spoken => $"{Title}, {Detail}";

    internal void Fill(CanGroup g, IReadOnlyList<TagChoice> choices, string pickId, string detail)
    {
        _filling = true;
        Group = g;
        if (!choices.SequenceEqual(Choices)) Choices = choices;
        Pick = Choices.FirstOrDefault(c => c.Id == pickId) ?? Choices.FirstOrDefault();
        Detail = detail;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanLogFirst));
        _filling = false;
    }

    partial void OnPickChanged(TagChoice? value)
    {
        if (!_filling && value != null) Picked?.Invoke(this);
    }
}

/// <summary>A measured change, as words: what, the change ± SE, the interval, the shot counts, and "too few shots".</summary>
public sealed record ShiftLine(string Title, string Change, string Interval, string Counts, bool Few, string FewText)
{
    public bool HasInterval => Interval.Length > 0;
    public string Spoken => string.Join(", ", new[] { Title, Change, Interval, Counts, Few ? FewText : "" }.Where(x => x.Length > 0));
}

/// <summary>The Suppressor sheet. The user's suppressors (name, rifle, mount, length, weight,
/// notes), each with a dated log of rounds fired, cleanings and first-round shifts, a round count and a cleaning reminder
/// that is only ever said; and, for the open load, which strings and shot groups were shot with which can on or with none,
/// and the velocity and point-of-impact change that follows from them, with error bars. GMP's engine has no suppressor
/// model: everything here is measured, nothing goes into a prediction. All of it lives in suppressors.json, a side file
/// (<see cref="SideStore"/>); every change is one step of the sheet's own undo and is written at once.</summary>
public sealed partial class SuppressorViewModel : ObservableObject
{
    SideBook<SuppressorFile>? _book;
    string _selected = "";
    (string Name, string Rifle, string Mount, string Length, string Weight, string Remind, string Notes) _stored = ("", "", "", "", "", "", "");

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>Today, for a new entry's date (tests set it).</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    UnitSet _units = UnitSet.Metric;

    public ObservableCollection<CanRow> Cans { get; } = [];
    public ObservableCollection<CanEventRow> Events { get; } = [];
    public ObservableCollection<CanStringRow> Strings { get; } = [];
    public ObservableCollection<CanGroupRow> Groups { get; } = [];
    public ObservableCollection<ShiftLine> VelocityLines { get; } = [];
    public ObservableCollection<ShiftLine> PoiLines { get; } = [];
    public ObservableCollection<ShiftLine> FirstLines { get; } = [];
    public IReadOnlyList<CanChoice> Kinds { get; } = CanEvent.Kinds.Select(k => new CanChoice(k, "Suppressor.Kind.")).ToList();
    public IReadOnlyList<CanChoice> States { get; } = CanEvent.States.Select(k => new CanChoice(k, "Suppressor.State.")).ToList();

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoCans))] bool _hasCans;
    [ObservableProperty] bool _hasSelected;
    [ObservableProperty] bool _hasEvents;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit))] bool _readOnly;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";

    // the boxes' drafts
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _rifle = "";
    [ObservableProperty] string _mount = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LengthBad))] string _lengthText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WeightBad))] string _weightText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RemindBad))] string _remindText = "";
    [ObservableProperty] string _notesText = "";

    // the count and the reminder
    [ObservableProperty] string _roundsText = "";
    [ObservableProperty] string _sinceText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReminder))] string _reminderText = "";
    [ObservableProperty] bool _isDue;

    // the new log entry
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsRounds), nameof(ShowsFirst), nameof(NewRoundsBad), nameof(NewShiftBad))] string _newKind = CanEvent.Fired;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewDateBad))] string _newDate = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewRoundsBad))] string _newRounds = "";
    [ObservableProperty] string _newState = CanEvent.Cold;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewShiftBad))] string _newVelocity = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewShiftBad))] string _newUp = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NewShiftBad))] string _newRight = "";
    [ObservableProperty] string _newNote = "";

    // the open load and the measured changes
    [ObservableProperty] string _openLoadText = "";
    [ObservableProperty] bool _canTag;
    [ObservableProperty] bool _hasStrings;
    [ObservableProperty] bool _hasGroups;
    [ObservableProperty] bool _hasVelocity;
    [ObservableProperty] bool _hasPoi;
    [ObservableProperty] bool _hasFirst;
    [ObservableProperty] string _velocityEmpty = "";
    [ObservableProperty] string _poiEmpty = "";
    [ObservableProperty] string _velocityNote = "";
    [ObservableProperty] string _poiNote = "";
    [ObservableProperty] string _firstEmpty = "";
    [ObservableProperty] ShiftChartModel _velocityChart = ShiftChartModel.Empty;
    [ObservableProperty] ShiftChartModel _poiChart = ShiftChartModel.Empty;
    [ObservableProperty] ShiftChartModel _firstChart = ShiftChartModel.Empty;

    public bool NoCans => !HasCans;
    public bool CanEdit => !ReadOnly;
    public bool HasFileNote => FileNote.Length > 0;
    public bool HasReminder => ReminderText.Length > 0;
    public bool ShowsRounds => NewKind == CanEvent.Fired;
    public bool ShowsFirst => NewKind == CanEvent.First;
    public string LengthUnit => Format.Label(LengthUnitDef);
    public string WeightUnit => Format.Label(WeightUnitDef);
    public string VelocityUnit => Format.Label(VelocityUnitDef);
    public string AngleUnit => Imperial ? "MOA" : "MIL";
    public string DateHint => Loc.F("Suppressor.DateHint", EntryDates.Example(Loc.Culture));
    public string ShiftHint => Loc.F("Suppressor.ShiftHint", VelocityUnit, AngleUnit);
    public string SelectedId => _selected;
    public string File => _book?.File ?? "";

    public bool LengthBad => LengthText.Trim().Length > 0 && ParseLength(LengthText) == null;
    public bool WeightBad => WeightText.Trim().Length > 0 && ParseWeight(WeightText) == null;
    public bool RemindBad => RemindText.Trim().Length > 0 && ParseRounds(RemindText) is not ( >= 1);
    public bool NewDateBad => EntryDates.Store(NewDate, Loc.Culture) == null;
    public bool NewRoundsBad => ShowsRounds && NewRounds.Trim().Length > 0 && ParseRounds(NewRounds) is not ( >= 1);
    public bool NewShiftBad => ShowsFirst && (Bad(NewVelocity, MaxVelocityShown) || Bad(NewUp, MaxAngleShown) || Bad(NewRight, MaxAngleShown));

    bool Imperial => ReferenceEquals(_units, UnitSet.Imperial) || _units[Quantity.Length].Symbol == "in";
    UnitDef LengthUnitDef => _units[Quantity.Length];
    UnitDef WeightUnitDef => _units[Quantity.GunMass];
    UnitDef VelocityUnitDef => _units.Result(Quantity.Velocity);
    double MaxVelocityShown => VelocityUnitDef.FromBase(Suppressors.MaxShiftMs) - VelocityUnitDef.FromBase(0);
    double MaxAngleShown => ToAngle(Suppressors.MaxShiftMil);
    double ToAngle(double mil) => Imperial ? mil * MoaPerMil : mil;
    double FromAngle(double shown) => Imperial ? shown / MoaPerMil : shown;
    /// <summary>MOA in one MIL: GMP's <see cref="ShotGroupUnits.Moa"/> over <see cref="ShotGroupUnits.Mil"/>.</summary>
    static double MoaPerMil => ShotGroupUnits.Moa(1, 1) / ShotGroupUnits.Mil(1, 1);

    /// <summary>The data as it is now (tests).</summary>
    public SuppressorFile? Data => _book?.Data;

    public void Open(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        Current();
        if (NewDate.Length == 0) NewDate = EntryDates.Show(EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Loc.Culture);
        PickKind(NewKind);
        PickState(NewState);
        Reload();
        IsOpen = true;
    }

    /// <summary>The cans as they are now, read the first time it is asked.</summary>
    public SuppressorFile Current()
    {
        if (_book == null)
        {
            _book = Suppressors.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book.Data;
    }

    [RelayCommand]
    public void Close()
    {
        // a box that does not read keeps the sheet open, marked; a write that failed closes it (as Brass: R1)
        _writeFailed = false;
        if (!Commit() && !_writeFailed) return;
        IsOpen = false;
    }

    /// <summary>The language changed: texts made here are made again.</summary>
    public void Relocalize()
    {
        foreach (var k in Kinds) k.Relocalize();
        foreach (var s in States) s.Relocalize();
        OnPropertyChanged(nameof(DateHint));
        OnPropertyChanged(nameof(ShiftHint));
        if (IsOpen) Reload();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        UnitsChanged();
        if (IsOpen) Reload();
    }

    void UnitsChanged()
    {
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(WeightUnit));
        OnPropertyChanged(nameof(VelocityUnit));
        OnPropertyChanged(nameof(AngleUnit));
        OnPropertyChanged(nameof(ShiftHint));
    }

    /// <summary>A box is typed and not yet written (the quit check asks about it).</summary>
    public bool HasDraft => IsOpen && HasSelected && (Name, Rifle, Mount, LengthText, WeightText, RemindText, Lines(NotesText)) != _stored;

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    static int? ParseRounds(string text) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && v >= 0 && v <= Suppressors.MaxRounds && Math.Abs(v - Math.Round(v)) < 1e-9 ? (int)Math.Round(v) : null;

    double? ParseLength(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double m = LengthUnitDef.ToBase(v);
        return double.IsFinite(m) && m > 0 && m <= Suppressors.MaxLengthM ? m : null;
    }

    double? ParseWeight(string text)
    {
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return null;
        double kg = WeightUnitDef.ToBase(v);
        return double.IsFinite(kg) && kg > 0 && kg <= Suppressors.MaxWeightKg ? kg : null;
    }

    static bool Bad(string text, double max) =>
        text.Trim().Length > 0 && !(Format.TryParseShown(text, Loc.Culture, out double v) && Math.Abs(v) <= max);

    static double? Shown(string text) => text.Trim().Length > 0 && Format.TryParseShown(text, Loc.Culture, out double v) ? v : null;

    /// <summary>Writes what was typed in the boxes as one undo step; the sheet calls it as a box is left. A length, weight
    /// or reminder that does not read is not written and stays in its box marked. True when written or nothing to write.</summary>
    public bool Commit()
    {
        if (_book == null || !HasDraft || ReadOnly) return true;
        string id = _selected;
        bool lengthOk = LengthText.Trim().Length == 0 || ParseLength(LengthText) != null;
        bool weightOk = WeightText.Trim().Length == 0 || ParseWeight(WeightText) != null;
        bool remindOk = RemindText.Trim().Length == 0 || ParseRounds(RemindText) is >= 1;
        double? length = LengthText.Trim().Length == 0 ? null : ParseLength(LengthText);
        double? weight = WeightText.Trim().Length == 0 ? null : ParseWeight(WeightText);
        int? remind = RemindText.Trim().Length == 0 ? null : ParseRounds(RemindText);
        string name = Name, rifle = Rifle, mount = Mount, notes = Lines(NotesText);
        var keep = (Name, Rifle, Mount, LengthText, WeightText, RemindText, NotesText);
        bool done = Change(f =>
        {
            if (Suppressors.Find(f, id) is not { } can) return;
            (can.Name, can.Rifle, can.Mount, can.Notes) = (name, rifle, mount, notes);
            if (lengthOk) can.LengthM = length;
            if (weightOk) can.WeightKg = weight;
            if (remindOk) can.RemindRounds = remind;
        });
        if (done && lengthOk && weightOk && remindOk) return true;
        (Name, Rifle, Mount, LengthText, WeightText, RemindText, NotesText) = keep;
        return false;
    }

    bool _writeFailed;

    bool Change(Action<SuppressorFile> edit)
    {
        if (_book == null || ReadOnly) return false;
        bool done = _book.Change(edit, out var problem);
        if (!done) _writeFailed = true;
        if (!done && problem != null) SayProblem?.Invoke(Loc.T("Suppressor.NotWritten"), problem);
        if (_book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
        Reload();
        return done;
    }

    string Shown(double baseValue, UnitDef unit, int decimals) => Format.In(baseValue, unit, decimals);
    string Title(Can can) => can.Name.Trim().Length > 0 ? can.Name : Loc.T("Suppressor.Unnamed");

    void Reload()
    {
        if (_book is not { } book) return;
        var f = book.Data;
        var ordered = Suppressors.ByRifle(f);
        if (f.Cans.All(c => c.Id != _selected)) _selected = ordered.Count > 0 ? ordered[0].Id : "";
        for (int i = Cans.Count - 1; i >= 0; i--)
            if (f.Cans.All(c => c.Id != Cans[i].Id)) Cans.RemoveAt(i);
        for (int i = 0; i < ordered.Count; i++)
        {
            var can = ordered[i];
            int at = -1;
            for (int j = 0; j < Cans.Count; j++) if (Cans[j].Id == can.Id) { at = j; break; }
            CanRow row;
            if (at < 0) Cans.Insert(i, row = new CanRow(can.Id));
            else { row = Cans[at]; if (at != i) Cans.Move(at, i); }
            row.Title = Title(can);
            row.Detail = string.Join(" · ", new[] { Loc.F("Suppressor.RoundsShort", Suppressors.Rounds(can)), can.Rifle.Trim(), can.Mount.Trim() }.Where(x => x.Length > 0));
            row.Due = Suppressors.CleaningDue(can);
            row.On = can.Id == _selected;
        }
        HasCans = f.Cans.Count > 0;
        var sel = Suppressors.Find(f, _selected);
        HasSelected = sel != null;
        Events.Clear();
        if (sel != null)
        {
            _stored = (sel.Name, sel.Rifle, sel.Mount,
                sel.LengthM is { } m ? Shown(m, LengthUnitDef, LengthUnitDef.Decimals) : "",
                sel.WeightKg is { } w ? Shown(w, WeightUnitDef, Imperial ? 2 : 3) : "",
                sel.RemindRounds is { } r ? r.ToString(Loc.Culture) : "", sel.Notes);
            (Name, Rifle, Mount, LengthText, WeightText, RemindText, NotesText) = _stored;
            int rounds = Suppressors.Rounds(sel), since = Suppressors.RoundsSinceCleaned(sel);
            RoundsText = Loc.F("Suppressor.RoundsThrough", rounds);
            SinceText = Suppressors.LastCleaned(sel) is { } last
                ? Loc.F("Suppressor.SinceCleaned", since, EntryDates.Show(last, Loc.Culture))
                : Loc.T("Suppressor.NeverCleaned");
            IsDue = Suppressors.CleaningDue(sel);
            ReminderText = sel.RemindRounds is { } at2
                ? IsDue ? Loc.F("Suppressor.ReminderDue", since, at2) : Loc.F("Suppressor.ReminderAt", at2, Math.Max(0, at2 - since))
                : "";
            foreach (var e in Suppressors.Log(sel)) Events.Add(RowOf(e));
        }
        else
        {
            _stored = ("", "", "", "", "", "", "");
            (Name, Rifle, Mount, LengthText, WeightText, RemindText, NotesText) = _stored;
            (RoundsText, SinceText, ReminderText) = ("", "", "");
            IsDue = false;
        }
        HasEvents = Events.Count > 0;
        CanUndo = book.CanUndo;
        CanRedo = book.CanRedo;
        ShowFirst(sel);
        ShowOpenLoad(f, sel);
        Reloaded?.Invoke();
    }

    /// <summary>Raised after the sheet was filled again (the view puts the focus back when its control went away).</summary>
    public event Action? Reloaded;

    string Velocity(double ms, bool signed = true)
    {
        var u = VelocityUnitDef;
        string t = Format.Number(u.FromBase(ms) - u.FromBase(0), 1);
        return signed ? Format.Signed(ms > 0 ? "+" + t : t) : t;
    }

    string Angle(double mil, bool signed = true)
    {
        string t = Format.Number(ToAngle(mil), 2);
        return signed ? Format.Signed(mil > 0 ? "+" + t : t) : t;
    }

    CanEventRow RowOf(CanEvent e)
    {
        string detail = e.Kind switch
        {
            CanEvent.Fired => Loc.F(e.Tag.Length > 0 ? "Suppressor.RoundsTagged" : "Suppressor.RoundsN", e.Rounds ?? 0),
            CanEvent.First => string.Join(" · ", new[]
            {
                CanEvent.States.Contains(e.State) ? Loc.T("Suppressor.State." + e.State) : "",
                e.VelocityMs is { } v ? $"{Velocity(v)} {VelocityUnit}" : "",
                e.UpMil is { } u ? Loc.F("Suppressor.UpN", Angle(u), AngleUnit) : "",
                e.RightMil is { } r ? Loc.F("Suppressor.RightN", Angle(r), AngleUnit) : "",
            }.Where(x => x.Length > 0)),
            _ => "",
        };
        string kind = CanEvent.Kinds.Contains(e.Kind) ? Loc.T("Suppressor.Kind." + e.Kind) : e.Kind;
        return new(e.Id, kind, EntryDates.Show(e.Date, Loc.Culture), detail, e.Note);
    }

    ShiftLine LineOf(string title, Shift s, Func<double, bool, string> show, string unit)
    {
        string counts = Loc.F("Suppressor.Counts", s.NOn, s.NOff);
        if (s.Diff is not { } d) return new(title, Loc.T("Suppressor.NoNumber"), "", counts, true, Loc.T("Suppressor.TooFew"));
        string change = s.Se is { } se ? Loc.F("Suppressor.ChangeSe", show(d, true), show(se, false), unit) : $"{show(d, true)} {unit}";
        string interval = s.Low is { } lo && s.High is { } hi ? Loc.F("Suppressor.Interval", show(lo, true), show(hi, true), unit) : "";
        return new(title, change, interval, counts, s.Few, Loc.T("Suppressor.TooFew"));
    }

    MeanLineResult MeanLine(string title, MeanShift m, Func<double, bool, string> show, string unit)
    {
        string counts = Loc.F("Suppressor.Entries", m.N);
        if (m.Mean is not { } mean) return new(new(title, Loc.T("Suppressor.NoNumber"), "", counts, true, Loc.T("Suppressor.TooFew")), null);
        string change = m.Se is { } se ? Loc.F("Suppressor.ChangeSe", show(mean, true), show(se, false), unit) : $"{show(mean, true)} {unit}";
        string interval = m.Low is { } lo && m.High is { } hi ? Loc.F("Suppressor.Interval", show(lo, true), show(hi, true), unit) : "";
        return new(new(title, change, interval, counts, m.Few, Loc.T("Suppressor.TooFew")), mean);
    }

    sealed record MeanLineResult(ShiftLine Line, double? Mean);

    void ShowFirst(Can? sel)
    {
        FirstLines.Clear();
        var rows = new List<ShiftRow>();
        if (sel != null)
        {
            var firsts = sel.Events.Where(e => e.Kind == CanEvent.First).ToList();
            var u = VelocityUnitDef;
            double V(double ms) => u.FromBase(ms) - u.FromBase(0);
            void Add(string title, MeanShift m, Func<double, bool, string> show, string unit, Func<double, double> toShown)
            {
                if (m.N == 0) return;
                FirstLines.Add(MeanLine(title, m, show, unit).Line);
                if (unit == VelocityUnit) rows.Add(new(title, m.Mean is { } x ? toShown(x) : null, m.Se is { } se ? Math.Abs(toShown(se)) : null,
                    m.Low is { } lo ? toShown(lo) : null, m.High is { } hi ? toShown(hi) : null, m.Few));
            }
            foreach (var state in new[] { CanEvent.Cold, CanEvent.Clean, "" })
            {
                var set = state.Length == 0 ? firsts : firsts.Where(e => e.State == state).ToList();
                if (state.Length == 0 && firsts.Select(e => e.State).Distinct().Count() < 2) continue;   // "all" only when both are there
                string which = state.Length == 0 ? Loc.T("Suppressor.State.all") : Loc.T("Suppressor.State." + state);
                Add(Loc.F("Suppressor.FirstVelocity", which), SuppressorStats.Mean(set.Select(e => e.VelocityMs).OfType<double>().ToList()), Velocity, VelocityUnit, V);
                Add(Loc.F("Suppressor.FirstUp", which), SuppressorStats.Mean(set.Select(e => e.UpMil).OfType<double>().ToList()), Angle, AngleUnit, ToAngle);
                Add(Loc.F("Suppressor.FirstRight", which), SuppressorStats.Mean(set.Select(e => e.RightMil).OfType<double>().ToList()), Angle, AngleUnit, ToAngle);
            }
        }
        HasFirst = FirstLines.Count > 0;
        FirstEmpty = Loc.T("Suppressor.FirstEmpty");
        // one chart per unit would be two scales: the chart draws the velocity rows only, the table says every row
        FirstChart = rows.Count == 0 ? ShiftChartModel.Empty : new(rows, VelocityUnit) { ZeroName = Loc.T("Suppressor.ZeroFirst") };
    }

    TagChoice[] ChoicesOf(SuppressorFile f) =>
        [new("", Loc.T("Suppressor.TagNone")), new(Suppressors.Off, Loc.T("Suppressor.TagOff")),
            .. Suppressors.ByRifle(f).Select(c => new TagChoice(c.Id, Loc.F("Suppressor.TagOn", Title(c))))];

    void ShowOpenLoad(SuppressorFile f, Can? sel)
    {
        VelocityLines.Clear();
        PoiLines.Clear();
        (VelocityNote, PoiNote) = ("", "");
        VelocityChart = PoiChart = ShiftChartModel.Empty;
        var s = CurrentLoad();
        var link = s != null ? LoadLinks.For(s) : null;
        CanTag = link != null && !ReadOnly;
        if (s == null) OpenLoadText = Loc.T("Suppressor.NoOpenLoad");
        else if (link == null) OpenLoadText = Loc.T("Suppressor.OpenLoadNotSaved");
        else OpenLoadText = Loc.F("Suppressor.OpenLoad", s.Title);
        var choices = ChoicesOf(f);
        var strings = s != null ? SuppressorStats.Strings(s.Doc) : [];
        var groups = s != null ? SuppressorStats.Groups(s.Doc) : [];
        var taggedStrings = new List<(CanString, string)>();
        var taggedGroups = new List<(CanGroup, string)>();
        var stringRows = new List<CanStringRow>();
        var groupRows = new List<CanGroupRow>();
        foreach (var cs in strings)
        {
            string tag = link != null ? Suppressors.TagOf(f, link, cs.S.Sheet, cs.S.TitleIndex, cs.S.Charge, cs.S.MassKg) : "";
            taggedStrings.Add((cs, tag));
            string detail = string.Join(" · ", new[]
            {
                cs.S.MassKg > 0 ? Format.Charge(cs.S.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units)) : Loc.T("Suppressor.NoMass"),
                Loc.F("Suppressor.ShotsN", cs.Velocities.Count),
                cs.S.Spread.MeanMs is { } mean ? $"{Format.Velocity(mean, _units)} {VelocityUnit}" : "",
            }.Where(x => x.Length > 0));
            string first = SuppressorStats.FirstShot(cs.Velocities) is { } fs ? Loc.F("Suppressor.FirstShotIs", Velocity(fs), VelocityUnit) : "";
            string key = $"{cs.S.Sheet}|{cs.S.TitleIndex}|{cs.S.Charge}|{cs.S.MassKg:R}";
            var row = Strings.FirstOrDefault(r => r.Key == key) ?? new CanStringRow(key, cs) { Picked = Tagged };
            row.Fill(cs, choices, tag, detail, first);
            stringRows.Add(row);
        }
        Sync(Strings, stringRows);
        foreach (var g in groups)
        {
            string tag = link != null ? Suppressors.GroupTagOf(f, link, g.Sheet, g.TitleIndex, g.Group) : "";
            taggedGroups.Add((g, tag));
            string detail = !g.Scaled ? Loc.T("Suppressor.NoScale")
                : string.Join(" · ", new[] { Loc.F("Suppressor.HitsN", g.HitsMil.Count), g.FromPoa ? "" : Loc.T("Suppressor.NoPoa") }.Where(x => x.Length > 0));
            string key = $"{g.Sheet}|{g.TitleIndex}|{g.Group}";
            var row = Groups.FirstOrDefault(r => r.Key == key) ?? new CanGroupRow(key, g) { Picked = TaggedGroup };
            row.Fill(g, choices, tag, detail);
            groupRows.Add(row);
        }
        Sync(Groups, groupRows);
        HasStrings = Strings.Count > 0;
        HasGroups = Groups.Count > 0;

        // the measured change for the chosen can
        if (sel != null)
        {
            var (rows, noMass) = SuppressorStats.Velocity(taggedStrings, sel.Id, Suppressors.Off);
            var chart = new List<ShiftRow>();
            var u = VelocityUnitDef;
            double V(double ms) => u.FromBase(ms) - u.FromBase(0);
            foreach (var r in rows)
            {
                string title = Format.Charge(r.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units));
                VelocityLines.Add(LineOf(title, r.Shift, Velocity, VelocityUnit));
                var sh = r.Shift;
                chart.Add(new(title, sh.Diff is { } d ? V(d) : null, sh.Se is { } se ? V(se) : null, sh.Low is { } lo ? V(lo) : null, sh.High is { } hi ? V(hi) : null, sh.Few));
            }
            if (noMass > 0) VelocityNote = Loc.F("Suppressor.LeftOutNoMass", noMass);
            VelocityChart = chart.Count == 0 ? ShiftChartModel.Empty : new(chart, VelocityUnit) { ZeroName = Loc.T("Suppressor.ZeroOff") };
            var poi = SuppressorStats.Poi(taggedGroups, sel.Id, Suppressors.Off);
            if (poi.Up.NOn + poi.Up.NOff > 0 && poi.Up.NOn > 0 && poi.Up.NOff > 0)
            {
                PoiLines.Add(LineOf(Loc.T("Suppressor.PoiUp"), poi.Up, Angle, AngleUnit));
                PoiLines.Add(LineOf(Loc.T("Suppressor.PoiRight"), poi.Right, Angle, AngleUnit));
                ShiftRow RowOfShift(string t, Shift sh) => new(t, sh.Diff is { } d ? ToAngle(d) : null, sh.Se is { } se ? ToAngle(se) : null,
                    sh.Low is { } lo ? ToAngle(lo) : null, sh.High is { } hi ? ToAngle(hi) : null, sh.Few);
                PoiChart = new([RowOfShift(Loc.T("Suppressor.PoiUp"), poi.Up), RowOfShift(Loc.T("Suppressor.PoiRight"), poi.Right)], AngleUnit) { ZeroName = Loc.T("Suppressor.ZeroOff") };
            }
            if (poi.Unscaled > 0) PoiNote = Loc.F("Suppressor.LeftOutNoScale", poi.Unscaled);
        }
        HasVelocity = VelocityLines.Count > 0;
        HasPoi = PoiLines.Count > 0;
        VelocityEmpty = sel == null ? "" : Loc.T("Suppressor.VelocityEmpty");
        PoiEmpty = sel == null ? "" : Loc.T("Suppressor.PoiEmpty");
    }

    /// <summary>Makes the list hold the rows wanted, in order, keeping the ones that stay (their pickers stay put).</summary>
    static void Sync<T>(ObservableCollection<T> list, List<T> wanted) where T : class
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (!wanted.Contains(list[i])) list.RemoveAt(i);
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = list.IndexOf(wanted[i]);
            if (at < 0) list.Insert(i, wanted[i]);
            else if (at != i) list.Move(at, i);
        }
    }

    // ── commands ─────────────────────────────────────────────────────────────────────────────────────────────

    string TodayStored => EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));

    void Tagged(CanStringRow row)
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || row.Pick is not { } pick || ReadOnly) { Reload(); return; }
        Commit();
        var st = row.String;
        string today = TodayStored;
        if (Change(f => Suppressors.Tag(f, link, st.S.Sheet, st.S.TitleIndex, st.S.Charge, st.S.MassKg, pick.Id, st.Fired, today))
            && pick.Id.Length > 0 && pick.Id != Suppressors.Off && st.Fired > 0)
            Say?.Invoke(Loc.F("Suppressor.RoundsAdded", st.Fired, pick.Title));
    }

    void TaggedGroup(CanGroupRow row)
    {
        if (CurrentLoad() is not { } s || LoadLinks.For(s) is not { } link || row.Pick is not { } pick || ReadOnly) { Reload(); return; }
        Commit();
        var g = row.Group;
        Change(f => Suppressors.TagGroup(f, link, g.Sheet, g.TitleIndex, g.Group, pick.Id));
    }

    [RelayCommand]
    void Select(CanRow row)
    {
        if (row.Id == _selected) return;
        Commit();
        _selected = row.Id;
        Reload();
    }

    [RelayCommand]
    public void NewCan()
    {
        Commit();
        string id = Suppressors.NewId();
        string rifle = _book is { } b && Suppressors.Find(b.Data, _selected) is { } sel ? sel.Rifle : "";
        if (Change(f => f.Cans.Add(new Can { Id = id, Name = Loc.T("Suppressor.NewCanName"), Rifle = rifle })))
        {
            _selected = id;
            Reload();
        }
    }

    [RelayCommand]
    public void DeleteCan()
    {
        if (!HasSelected) return;
        string id = _selected;
        if (Change(f => Suppressors.Delete(f, id))) Say?.Invoke(Loc.T("Suppressor.Deleted"));
    }

    public void PickKind(string kind)
    {
        NewKind = CanEvent.Kinds.Contains(kind) ? kind : CanEvent.Fired;
        foreach (var k in Kinds) k.On = k.Key == NewKind;
    }

    public void PickState(string state)
    {
        NewState = CanEvent.States.Contains(state) ? state : CanEvent.Cold;
        foreach (var s in States) s.On = s.Key == NewState;
    }

    [RelayCommand] void ChooseKind(CanChoice choice) => PickKind(choice.Key);
    [RelayCommand] void ChooseState(CanChoice choice) => PickState(choice.Key);

    /// <summary>Adds the entry typed in the new-entry row to the chosen can's log. Rounds need a count; a first-round shift
    /// needs a velocity or a point-of-impact shift; a date that is not one is not taken.</summary>
    [RelayCommand]
    public void AddEvent()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string? date = EntryDates.Store(NewDate, Loc.Culture);
        if (date == null) { Say?.Invoke(Loc.F("Suppressor.DateNotRead", EntryDates.Example(Loc.Culture))); return; }
        var e = new CanEvent { Id = Suppressors.NewId(), Kind = NewKind, Date = date, Note = NewNote.Trim() };
        if (ShowsRounds)
        {
            if (ParseRounds(NewRounds) is not ( >= 1 and var n)) { Say?.Invoke(Loc.T("Suppressor.RoundsNeeded")); return; }
            e.Rounds = n;
        }
        if (ShowsFirst)
        {
            if (NewShiftBad) { Say?.Invoke(Loc.T("Suppressor.ShiftNotRead")); return; }
            var u = VelocityUnitDef;
            double? v = Shown(NewVelocity), up = Shown(NewUp), right = Shown(NewRight);
            if (v == null && up == null && right == null) { Say?.Invoke(Loc.T("Suppressor.ShiftNeeded")); return; }
            e.State = NewState;
            e.VelocityMs = v is { } vv ? u.ToBase(vv) - u.ToBase(0) : null;
            e.UpMil = up is { } uu ? FromAngle(uu) : null;
            e.RightMil = right is { } rr ? FromAngle(rr) : null;
        }
        string id = _selected;
        if (Change(f => Suppressors.Find(f, id)?.Events.Add(e))) (NewRounds, NewVelocity, NewUp, NewRight, NewNote) = ("", "", "", "", "");
    }

    /// <summary>A cleaning today, in one step (the reminder starts again from it).</summary>
    [RelayCommand]
    public void CleanedToday()
    {
        if (!HasSelected || ReadOnly) return;
        Commit();
        string id = _selected, today = TodayStored;
        if (Change(f => Suppressors.Find(f, id)?.Events.Add(new CanEvent { Id = Suppressors.NewId(), Kind = CanEvent.Cleaned, Date = today })))
            Say?.Invoke(Loc.T("Suppressor.CleanedSaid"));
    }

    [RelayCommand]
    public void DeleteEvent(CanEventRow row)
    {
        string id = _selected;
        Change(f => Suppressors.Find(f, id)?.Events.RemoveAll(e => e.Id == row.Id));
    }

    /// <summary>Logs a string's first shot against the rest as a first-round shift of the chosen can (in the state chosen
    /// for a new entry: cold or clean).</summary>
    [RelayCommand]
    public void LogFirstShot(CanStringRow row)
    {
        if (!HasSelected || ReadOnly || row.FirstMs is not { } ms) return;
        Commit();
        string id = _selected, today = TodayStored, state = NewState, note = row.Title;
        if (Change(f => Suppressors.Find(f, id)?.Events.Add(new CanEvent { Id = Suppressors.NewId(), Kind = CanEvent.First, Date = today, State = state, VelocityMs = ms, Note = note })))
            Say?.Invoke(Loc.T("Suppressor.FirstLogged"));
    }

    /// <summary>Logs a group's first hit against the rest as a first-round shift of the chosen can.</summary>
    [RelayCommand]
    public void LogFirstHit(CanGroupRow row)
    {
        if (!HasSelected || ReadOnly || row.First is not { } hit) return;
        Commit();
        string id = _selected, today = TodayStored, state = NewState, note = row.Title;
        if (Change(f => Suppressors.Find(f, id)?.Events.Add(new CanEvent { Id = Suppressors.NewId(), Kind = CanEvent.First, Date = today, State = state, UpMil = hit.Up, RightMil = hit.Right, Note = note })))
            Say?.Invoke(Loc.T("Suppressor.FirstLogged"));
    }

    [RelayCommand]
    public void Undo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Undo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Suppressor.NotWritten"), problem);
        Reload();
    }

    [RelayCommand]
    public void Redo()
    {
        if (_book == null) return;
        Commit();
        if (!_book.Redo(out var problem) && problem != null) SayProblem?.Invoke(Loc.T("Suppressor.NotWritten"), problem);
        Reload();
    }

    /// <summary>Shows the folder the side files are in.</summary>
    [RelayCommand]
    void ShowFile()
    {
        if (_book != null) Reveal.InFolder(System.IO.File.Exists(_book.File) ? _book.File : Path.GetDirectoryName(_book.File)!);
    }
}
