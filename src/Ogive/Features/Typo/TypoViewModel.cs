using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Canvas;

namespace Ogive.Features.Typo;

/// <summary>The words of a flag, in the language and units in use. They say why; they never give a
/// value to use, and pressures are model estimates.</summary>
public static class TypoWords
{
    public static string Shown(FieldDef f, double baseValue, UnitSet u)
    {
        if (f == Fields.Charge) return Format.Charge(baseValue, u) + " " + Format.Label(Format.ChargeUnit(u));
        var (text, unit) = FieldViewModel.Shown(f, baseValue, u);
        return unit.Length > 0 ? text + " " + unit : text;
    }

    static string Fill(double ratio) => Format.Percent(ratio, 1) + " %";

    public static string Title(TypoFlag f) => Loc.F("Typo.ItemTitle", f.Field.FullLabel, Loc.T("Typo.Kind." + f.Kind));

    public static string Why(TypoFlag f, UnitSet u)
    {
        string S(double v) => Shown(f.Field, v, u);
        string Std() => f.Standard.Length > 0 ? " " + Loc.F("Typo.Standard", f.Standard) : "";
        if (f.Field == Fields.Charge && f.Kind != TypoKinds.Pressure)
        {
            string fill = f.Fill is { } r ? Fill(r) : "";
            return f.Kind switch
            {
                TypoKinds.Fit => Loc.F("Typo.Why.Fit", S(f.Value), fill),
                TypoKinds.Low => Loc.F("Typo.Why.Low", S(f.Value), fill),
                _ => Loc.F("Typo.Why.ChargeFill", S(f.Value), fill) + " " + Loc.F("Typo.ChargeReadsAs", S(f.Meant ?? 0), f.MeantFill is { } m ? Fill(m) : "") + " " + Loc.T("Typo.Reason." + f.Kind),
            };
        }
        return f.Kind switch
        {
            TypoKinds.Pressure => Loc.F("Typo.Why.Pressure", Shown(Fields.MaxPressure, f.Value, u), f.Source, Shown(Fields.MaxPressure, f.Reference ?? 0, u)) + Std(),
            TypoKinds.Limit => Loc.F("Typo.Why.Limit", S(f.Value), f.Source, S(f.Reference ?? 0)) + Std(),
            TypoKinds.Magazine => Loc.F("Typo.Why.Magazine", S(f.Value), S(f.Reference ?? 0)),
            TypoKinds.Lands => Loc.F("Typo.Why.Lands", S(f.Value), f.Source.Trim().Length > 0 ? f.Source.Trim() : Loc.T("Typo.TheBarrel"), S(f.Reference ?? 0)),
            TypoKinds.Range => Loc.F("Typo.Why.Outside", f.Field.FullLabel, S(f.Value), f.Source, S(f.Low), S(f.High)),
            _ => Loc.F("Typo.Why.Outside", f.Field.FullLabel, S(f.Value), f.Source, S(f.Low), S(f.High)) + " "
                + Loc.F("Typo.ReadsAs", S(f.Meant ?? 0)) + " " + Loc.T("Typo.Reason." + f.Kind),
        };
    }
}

/// <summary>One flag on the sheet.</summary>
public sealed partial class TypoItem(TypoFlag flag, bool isChecked, string date, TypoViewModel owner) : ObservableObject
{
    public TypoFlag Flag { get; } = flag;
    public bool IsChecked { get; } = isChecked;
    public bool CanMark => owner.CanMark;
    public string Title => TypoWords.Title(Flag);
    public string Why => TypoWords.Why(Flag, owner.Units);
    public string CheckedOn => IsChecked && date.Length > 0 ? Loc.F("Typo.CheckedOn", EntryDates.Show(date, Loc.Culture)) : "";
    public bool HasCheckedOn => CheckedOn.Length > 0;
    public string Tone => IsChecked ? "muted" : Flag.Kind is TypoKinds.Fit or TypoKinds.Pressure or TypoKinds.Limit ? "danger" : "warn";
    public string ShowName => Loc.F("Typo.ShowFieldName", Flag.Field.FullLabel);
    public string MarkName => Loc.F(IsChecked ? "Typo.UnmarkName" : "Typo.MarkCheckedName", Title);
    public string MarkText => Loc.T(IsChecked ? "Typo.Unmark" : "Typo.MarkChecked");
    [RelayCommand] void Show() => owner.Show(this);
    [RelayCommand] void Mark() => owner.Mark(this, !IsChecked);
}

/// <summary>The typo check. Flags likely typos in the open load (<see cref="TypoCheck"/>), each with
/// why and a link to its field; the user can mark one "checked, it's right". It never blocks and never changes a value:
/// the load is only read. Marks of a saved load live in typo-checks.json; an unsaved load's are kept for the
/// session only. The flags are worked out again after every run of the load, so the canvas's chip stays current.</summary>
public sealed partial class TypoViewModel : ObservableObject
{
    public TypoViewModel()
    {
        Tools = () => _bulletsSeen.Now(Store())?.Tools;
        RiflesData = () => _riflesSeen.Now(Store());
    }

    readonly Seen<BulletFile> _bulletsSeen = new(BulletLots.Kind);
    readonly Seen<RifleFile> _riflesSeen = new(Ogive.Core.Store.Rifles.Kind);

    /// <summary>A side file read again only when it changed on disk (its time or length).</summary>
    sealed class Seen<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        (string Path, DateTime When, long Length) _seen;
        T? _data;

        public T? Now(SideStore store)
        {
            string path = store.PathOf(kind.Name);
            var info = new FileInfo(path);
            var now = info.Exists ? (path, info.LastWriteTimeUtc, info.Length) : (path, default(DateTime), -1L);
            if (now != _seen) { _seen = now; _data = store.PeekGood(kind); }
            return _data;
        }
    }

    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Func<ReloadingDb?> Db { get; set; } = () => null;
    // the seating tools (Bullets) and the rifles' lands (Rifles) as their files read now: only looked at, never through
    // those sheets' books, so a run never opens them (nor says anything about their files) before the user does
    public Func<SeatingTools?> Tools { get; set; }
    public Func<RifleFile?> RiflesData { get; set; }
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Takes the user to a flag's field (the shell closes the sheet and focuses it on the canvas).</summary>
    public Action<FieldDef>? ShowField { get; set; }

    SideBook<TypoChecksFile>? _book;
    readonly ConditionalWeakTable<LoadSession, List<TypoMark>> _kept = new();
    IReadOnlyList<TypoFlag> _flags = [];

    public UnitSet Units { get; private set; } = UnitSet.Metric;
    public ObservableCollection<TypoItem> Open { get; } = [];
    public ObservableCollection<TypoItem> Checked { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _loadTitle = "";
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] bool _unsaved;
    [ObservableProperty] bool _readOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasChip), nameof(ChipText), nameof(OpenText))] int _count;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CheckedText))] int _checkedCount;
    [ObservableProperty] string _status = "";

    public bool HasFileNote => FileNote.Length > 0;
    public bool CanMark => !ReadOnly;
    public bool HasChip => HasLoad && Count > 0;
    public string ChipText => Loc.F("Typo.Chip", Count.ToString("N0", Loc.Culture));
    public string OpenText => Loc.F("Typo.OpenCount", Count.ToString("N0", Loc.Culture));
    public string CheckedText => Loc.F("Typo.CheckedCount", CheckedCount.ToString("N0", Loc.Culture));
    public bool HasOpen => Open.Count > 0;
    public bool HasChecked => Checked.Count > 0;
    /// <summary>The flags as last worked out (checked or not).</summary>
    public IReadOnlyList<TypoFlag> Flags => _flags;

    /// <summary>Opens the sheet on the open load.</summary>
    public void OpenSheet(UnitSet units)
    {
        Units = units;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand] public void Close() => IsOpen = false;

    public void SetUnits(UnitSet units)
    {
        if (ReferenceEquals(units, Units)) return;
        Units = units;
        Rebuild();
    }

    public void Relocalize()
    {
        Rebuild();
        OnPropertyChanged(nameof(ChipText));
        OnPropertyChanged(nameof(OpenText));
        OnPropertyChanged(nameof(CheckedText));
    }

    /// <summary>Works the flags out again for the open load (after a run of it; <paramref name="sim"/> is that run, else the
    /// load's latest). The load is only read.</summary>
    public void Refresh(Simulation? sim = null)
    {
        AdoptAll();   // Marks of a load saved since go into typo-checks.json
        var s = CurrentLoad();
        HasLoad = s != null;
        if (s == null)
        {
            _flags = [];
            LoadTitle = "";
            Unsaved = false;
            Rebuild();
            return;
        }
        LoadTitle = s.Title;
        Unsaved = LoadLinks.For(s) == null;
        try
        {
            var snap = s.Doc.Snapshot();
            var tools = Tools();
            var ctx = new TypoContext(Db(), s.Settings, tools, tools == null ? null : Seating.Lands(RiflesData(), LoadLinks.For(s)));
            _flags = TypoCheck.Run(snap, sim ?? s.Latest, ctx);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _flags = []; }
        Rebuild();
    }

    SideBook<TypoChecksFile> Book()
    {
        if (_book == null)
        {
            _book = TypoChecks.Open(Store());
            ReadOnly = _book.ReadOnly;
            FileNote = _book.Notice ?? "";
            if (_book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        return _book;
    }

    IReadOnlyList<TypoMark> MarksNow(LoadSession s)
    {
        bool held = _kept.TryGetValue(s, out var list);
        if (LoadLinks.For(s) is { } link)
        {
            var marks = TypoChecks.MarksOf(Book().Data, link);
            // Marks made before the save that could not be written yet still count
            return held ? marks.Where(m => list!.All(k => k.Key != m.Key)).Concat(list!).ToList() : marks;
        }
        return held ? list! : [];
    }

    /// <summary>The load <paramref name="s"/> was saved. The marks made while it had no file (kept for its
    /// tab alone) are written into typo-checks.json under its link, so they outlive the tab and show when the load is opened
    /// again. The shell calls this after a save; the sheet also does it for every load it holds marks of whenever it
    /// refreshes or marks.</summary>
    public void Saved(LoadSession s)
    {
        if (Adopt(s) && ReferenceEquals(CurrentLoad(), s)) { Unsaved = false; Rebuild(); }
    }

    void AdoptAll()
    {
        foreach (var held in _kept.Select(p => p.Key).ToList()) Adopt(held);
    }

    /// <summary>Moves a saved load's marks from its tab into the file; true when they were written (or there were none to
    /// write). Marks that cannot be written stay with the tab (and still count) until a later try.</summary>
    bool Adopt(LoadSession s)
    {
        if (!_kept.TryGetValue(s, out var list) || LoadLinks.For(s) is not { } link) return false;
        if (list.Count == 0) { _kept.Remove(s); return true; }
        var book = Book();
        if (book.ReadOnly) { ReadOnly = true; return false; }
        if (!book.Change(f => Put(f, link, list), out var problem))
        {
            SayProblem?.Invoke(Loc.T("Typo.NotWritten"), problem);
            return false;
        }
        _kept.Remove(s);
        return true;
    }

    /// <summary>The marks into the load's record (made when it has none), each replacing the record's mark of its kind and
    /// field; the file's own tidy step keeps the newest.</summary>
    static void Put(TypoChecksFile f, LoadLink link, IEnumerable<TypoMark> marks)
    {
        var rec = TypoChecks.LoadOf(f, link);
        if (rec == null) { rec = new TypoLoadChecks { Load = link }; f.Loads.Add(rec); }
        else rec.Load = link;
        foreach (var m in marks)
        {
            rec.Marks.RemoveAll(x => x.Key == m.Key);
            rec.Marks.Add(new TypoMark { Kind = m.Kind, Section = m.Section, Name = m.Name, Stamp = m.Stamp, Date = m.Date });
        }
    }

    void Rebuild()
    {
        Open.Clear();
        Checked.Clear();
        var s = CurrentLoad();
        if (s != null && _flags.Count > 0)
        {
            var marks = MarksNow(s);
            foreach (var f in _flags)
            {
                var mark = marks.FirstOrDefault(m => m.Key == f.Key && m.Stamp == f.Stamp);
                (mark != null ? Checked : Open).Add(new TypoItem(f, mark != null, mark?.Date ?? "", this));
            }
        }
        Count = Open.Count;
        CheckedCount = Checked.Count;
        OnPropertyChanged(nameof(HasOpen));
        OnPropertyChanged(nameof(HasChecked));
        OnPropertyChanged(nameof(CanMark));
        Status = !HasLoad ? Loc.T("Typo.NoLoad") : _flags.Count == 0 ? Loc.T("Typo.None") : Open.Count == 0 ? Loc.T("Typo.AllChecked") : "";        ShowSteps();
    }

    /// <summary>Takes the user to the flag's field.</summary>
    public void Show(TypoItem item)
    {
        Close();
        ShowField?.Invoke(item.Flag.Field);
    }

    /// <summary>Marks the flag "checked, it's right", or takes the mark away. Only the mark is written; the load is not.</summary>
    public void Mark(TypoItem item, bool on)
    {
        var s = CurrentLoad();
        if (s == null || ReadOnly) return;
        string date = Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        AdoptAll();
        if (LoadLinks.For(s) is { } link)
        {
            var book = Book();
            if (book.ReadOnly) { ReadOnly = true; Rebuild(); return; }
            if (!book.Change(f => TypoChecks.Set(f, link, item.Flag, on, date), out var problem))
            {
                SayProblem?.Invoke(Loc.T("Typo.NotWritten"), problem);
                return;
            }
            if (book.Notice is { } n && n != FileNote) { FileNote = n; SayProblem?.Invoke(n, null); }
            if (_kept.TryGetValue(s, out var held)) held.RemoveAll(m => m.Key == item.Flag.Key);   // The file has it now
        }
        else
        {
            var list = _kept.GetOrCreateValue(s);
            TypoChecks.Set(list, item.Flag, on, date);
        }
        Rebuild();
        Say?.Invoke(on ? Loc.F("Typo.MarkedSaid", item.Title) : Loc.F("Typo.UnmarkedSaid", item.Title));
    }
}
