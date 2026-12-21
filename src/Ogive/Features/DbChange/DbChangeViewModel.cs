using System.Collections.ObjectModel;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Changes = Ogive.Core.DbChange;

namespace Ogive.Features.DbChange;

/// <summary>An older database the sheet can compare with: an updater copy (its time and data version) or one picked.</summary>
public sealed record DbSourceRow(OldDatabase Source, string Title, string Sub)
{
    public string Spoken => Sub.Length > 0 ? Title + ", " + Sub : Title;

    /// <summary>The tooltip: the whole name (the box may cut it) above the file's place.</summary>
    public string Tip => Spoken + "\n" + Source.Path;
}

/// <summary>A line of a side-by-side table: what it is, the old and the new value, and whether they differ.</summary>
public sealed record DbLine(string Label, string Old, string New, bool Changed)
{
    public string Spoken => Label + ": " + Old + ", " + New;
}

/// <summary>A load with changed entries, as listed: its name, what changed, its inputs and GMP's results with the old and
/// the new data, a note, and whether the new data can be used (a load whose entries were only removed can only keep its own).</summary>
public sealed record DbChangeRow(DbChangeItem Item, string Title, string PartsText, IReadOnlyList<DbLine> Inputs,
    IReadOnlyList<DbLine> Results, string Note, bool CanAccept)
{
    public bool HasNote => Note.Length > 0;
    public bool HasInputs => Inputs.Count > 0;
    public string Spoken => Title + ". " + PartsText;
}

/// <summary>A choice made, as listed: the load, what was chosen and when, and the results with the old and the new data.</summary>
public sealed record DbChoiceRow(DbChoice Choice, string Title, string What, string Results)
{
    public string Spoken => Title + ", " + What + (Results.Length > 0 ? ", " + Results : "");
}

/// <summary>One load of a check, worked out off the screen's thread: the load as saved and with the new data (XML), each
/// run once with GMP's engine.</summary>
public sealed record DbChecked(DbChangeItem Item, XDocument Saved, XDocument? Updated, Simulation? Old, Simulation? New);

/// <summary>A check: the loads, its counts, the data versions compared and what was compared with; a reason when it could not run.</summary>
public sealed record DbCheck(IReadOnlyList<DbChecked> Loads, int Checked, int Unreadable, int OldVersion, int NewVersion, string Problem);

/// <summary>The Database changes sheet. After an update of GMP's database, the powders, bullets
/// and cartridges of the user's loads that changed, and each such load run through GMP's engine with the old and the new
/// data, side by side in GMP's formats. For each load the user keeps the old data (the load is pinned and not listed
/// again until that entry changes again) or uses the new (the load file is rewritten with GMP's own code, the file before
/// kept in the load history); each is one undo step. A load is never changed without that choice. Model estimates; no
/// network. No Avalonia types here.</summary>
public sealed partial class DbChangeViewModel : ObservableObject
{
    public const int MaxChoicesShown = 40;

    readonly RunGate _gate = new();
    // the choices made since the sheet opened, newest last: what Undo takes back. A copy of each, so a choice
    // no longer in the file (pushed out past the cap, or the file changed by another program) can still be taken back
    readonly List<DbChoice> _mine = [];
    UnitSet _units = UnitSet.Metric;
    DbCheck? _check;
    OldDatabase? _old;
    UpdateTouch? _touch;
    SideStore? _store;
    SideBook<DbChangeFile>? _book;
    object? _ticketOwner;

    // ── seams ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The database in use (the shell's): the check reads it again from its file in a copy of its own.</summary>
    public Func<ReloadingDb?> Database { get; set; } = () => null;
    /// <summary>The load files to check: the loads folder's and the recent ones.</summary>
    public Func<IEnumerable<string>> LoadPaths { get; set; } = () => [];
    public Func<IReadOnlyList<LoadSession>> OpenLoads { get; set; } = () => [];
    public Func<Grt.Engine.Settings> Settings { get; set; } = () => new();
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load history the app keeps (the Your data sheet's book, so both see every version); null: one of its own.</summary>
    public Func<SideBook<HistoryFile>>? History { get; set; }
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>A load file was written: an open tab on it reads it again.</summary>
    public Action<string>? FileReplaced { get; set; }
    public Func<string, string, string[], Task<string?>> PickOpen { get; set; } = (_, _, _) => Task.FromResult<string?>(null);
    public Func<string, Task<string?>> PickFolder { get; set; } = _ => Task.FromResult<string?>(null);
    public Action<string>? OpenLoad { get; set; }
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;
    /// <summary>Runs the check off the screen's thread; tests and the screenshots run it at once.</summary>
    public Func<Func<DbCheck>, Task<DbCheck>> RunWork { get; set; } = work => Task.Run(work);

    // ── what is shown ────────────────────────────────────────────────────────────────────────────────────────────

    public ObservableCollection<DbSourceRow> Sources { get; } = [];
    public ObservableCollection<DbChangeRow> Rows { get; } = [];
    public ObservableCollection<DbChoiceRow> Choices { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _running;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] string _databaseText = "";
    [ObservableProperty] string _comparedText = "";
    [ObservableProperty] string _countsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] bool _hasSources;
    [ObservableProperty] bool _hasRows;
    [ObservableProperty] bool _hasChoices;
    [ObservableProperty] DbSourceRow? _source;

    public bool HasNote => Note.Length > 0;
    public bool HasFileNote => FileNote.Length > 0;
    /// <summary>The check going on (tests wait for it).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    SideStore StoreNow => _store ??= Store();
    SideBook<DbChangeFile> Book => _book ??= DbChanges.Open(StoreNow);
    SideBook<HistoryFile> HistoryBook => History?.Invoke() ?? (_history ??= LoadHistory.Open(StoreNow));
    SideBook<HistoryFile>? _history;
    /// <summary>The store the history's copies are in: the folder of its index.</summary>
    SideStore HistoryStore => new(Path.GetDirectoryName(HistoryBook.File)!);

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens the sheet: lists the copies GMP's updater kept beside the database in use and checks the loads
    /// against the newest one (with none, the sheet asks for an older database or an update file).</summary>
    public void Open(UnitSet units)
    {
        _units = units;
        _mine.Clear();
        CanUndo = false;
        FileNote = Book.Notice ?? "";
        if (Book.Notice is { } notice) SayProblem?.Invoke(notice, null);
        IsOpen = true;
        ListSources();
        ShowChoices();
        if (Sources.FirstOrDefault() is { } newest) Check(newest);
        else if (_old == null && _touch == null) { Clear(); Note = Loc.T("DbChange.NoCopies"); }
    }

    /// <summary>Opens the sheet and checks against <paramref name="old"/> (the screenshots and tests).</summary>
    public void OpenWith(UnitSet units, OldDatabase old)
    {
        Open(units);
        if (Sources.FirstOrDefault(s => BrassLots.PathComparer.Equals(s.Source.Path, old.Path)) is not { } row)
            Sources.Insert(0, row = RowOf(old));
        HasSources = true;
        Check(row);
    }

    [RelayCommand]
    public void Close()
    {
        _gate.Stop();
        Running = false;
        IsOpen = false;
    }

    public void Relocalize()
    {
        if (!IsOpen) return;
        ListSources();
        ShowAll();
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (IsOpen) ShowAll();
    }

    void ListSources()
    {
        var db = Database();
        int version = db?.Source is { } src ? Changes.VersionOf(src) : 0;
        DatabaseText = db is not { Available: true }
            ? Loc.T("DbChange.NoDatabase")
            : Loc.F("DbChange.InUse0", Path.GetFileName(db.Source!.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
              + (version > 0 ? "  ·  " + Loc.F("DbChange.Version0", version.ToString(Loc.Culture)) : "");
        var picked = Sources.Where(s => !s.Source.Backup).Select(s => RowOf(s.Source)).ToList();
        var selected = Source?.Source.Path;
        Sources.Clear();
        foreach (var b in Changes.Backups(db?.Source)) Sources.Add(RowOf(b));
        foreach (var p in picked) Sources.Add(p);
        HasSources = Sources.Count > 0;
        _setting = true;
        Source = Sources.FirstOrDefault(s => selected != null && BrassLots.PathComparer.Equals(s.Source.Path, selected));
        _setting = false;
    }

    static DbSourceRow RowOf(OldDatabase o)
    {
        string when = o.When == DateTime.MinValue ? "" : o.When.ToLocalTime().ToString("g", Loc.Culture);
        string title = o.Backup ? Loc.F("DbChange.Copy0", when) : Path.GetFileName(o.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        string sub = o.Version > 0 ? Loc.F("DbChange.Version0", o.Version.ToString(Loc.Culture)) : o.Backup ? "" : when;
        return new(o, title, sub);
    }

    bool _setting;

    partial void OnSourceChanged(DbSourceRow? value)
    {
        if (!_setting && value != null && IsOpen) Check(value);
    }

    // ── choosing what to compare with ────────────────────────────────────────────────────────────────────────────

    /// <summary>Checks the loads against an older database.</summary>
    public void Check(DbSourceRow row)
    {
        _setting = true;
        Source = row;
        _setting = false;
        _old = row.Source;
        _touch = null;
        ComparedText = Loc.F("DbChange.Against0", row.Spoken);
        Start();
    }

    /// <summary>Asks for an older database file and checks against it.</summary>
    [RelayCommand]
    public async Task PickOldFile()
    {
        var path = await PickOpen(Loc.T("DbChange.PickFile"), Loc.T("DbChange.DatabaseKind"), ["db"]);
        if (path is not { Length: > 0 } || !IsOpen) return;
        AddPicked(Changes.Picked(path));
    }

    /// <summary>Asks for a folder of GMP's plain database files and checks against it.</summary>
    [RelayCommand]
    public async Task PickOldFolder()
    {
        var path = await PickFolder(Loc.T("DbChange.PickFolder"));
        if (path is not { Length: > 0 } || !IsOpen) return;
        if (!ReloadingDb.HasPlainFiles(path)) { Note = Loc.T("DbChange.NotAFolder"); return; }
        AddPicked(Changes.Picked(path));
    }

    void AddPicked(OldDatabase old)
    {
        var row = Sources.FirstOrDefault(s => BrassLots.PathComparer.Equals(s.Source.Path, old.Path)) ?? RowOf(old);
        if (!Sources.Contains(row)) Sources.Add(row);
        HasSources = true;
        Check(row);
    }

    /// <summary>Asks for a GMP update file (.grtupd) and lists the entries of the loads it wrote or deleted.</summary>
    [RelayCommand]
    public async Task PickUpdate()
    {
        var path = await PickOpen(Loc.T("DbChange.PickUpdate"), Loc.T("DbChange.UpdateKind"), ["grtupd"]);
        if (path is not { Length: > 0 } || !IsOpen) return;
        CheckUpdate(path);
    }

    /// <summary>Checks the loads against what an update file touched (tests call it with a path).</summary>
    public void CheckUpdate(string path)
    {
        UpdateTouch touch;
        try { touch = Changes.ReadUpdate(path); }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is InvalidDataException or FileTooLargeException or FormatException or System.Text.Json.JsonException)
        {
            Trouble.Log("read an update file", e);
            Clear();
            Note = Loc.F("DbChange.NotAnUpdate0", Path.GetFileName(path));
            return;
        }
        _touch = touch;
        _old = null;
        _setting = true;
        Source = null;
        _setting = false;
        ComparedText = Loc.F("DbChange.AgainstUpdate0", Path.GetFileName(path), touch.ToVersion.ToString(Loc.Culture));
        Start();
    }

    // ── the check ────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void CheckAgain()
    {
        if (_old != null || _touch != null) Start();
    }

    void Start()
    {
        string? newSource = Database()?.Source;
        var old = _old;
        var touch = _touch;
        var paths = LoadPaths().ToList();
        var settings = Settings();
        Clear();
        Note = "";
        Running = true;
        var owner = _ticketOwner = new object();
        var ticket = _gate.Start(owner, "");
        var token = ticket.Token;
        Working = Finish(ticket, owner, RunWork(() => Work(newSource, old, touch, paths, settings, token)));
    }

    async Task Finish(RunGate.Ticket ticket, object owner, Task<DbCheck> work)
    {
        DbCheck check;
        try { check = await work; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            bool mine = _gate.Current(ticket, IsOpen, owner, () => "") && ReferenceEquals(owner, _ticketOwner);
            _gate.Done(ticket);
            if (mine)
            {
                Running = false;
                if (e is not OperationCanceledException) { Trouble.Log("database changes", e); Note = Loc.T("DbChange.Failed"); }
            }
            return;
        }
        bool current = _gate.Current(ticket, IsOpen, owner, () => "") && ReferenceEquals(owner, _ticketOwner);
        _gate.Done(ticket);
        if (!current) { if (!_gate.Busy) Running = false; return; }
        Running = false;
        _check = check;
        ShowAll();
    }

    /// <summary>The check itself (off the screen's thread): opens the database in use again from its file and the older
    /// one, finds the changed entries with GMP's code, and runs each changed load with the old and the new data.</summary>
    public static DbCheck Work(string? newSource, OldDatabase? old, UpdateTouch? touch, IReadOnlyList<string> paths, Grt.Engine.Settings settings, CancellationToken token)
    {
        if (newSource == null) return new([], 0, 0, 0, 0, Loc.T("DbChange.NoDatabase"));
        using var now = ReloadingDb.Open(newSource);
        if (!now.Available) return new([], 0, 0, 0, 0, Loc.T("DbChange.NoDatabase"));
        ReloadingDb? before = null;
        try
        {
            if (old != null)
            {
                before = ReloadingDb.Open(old.Path);
                if (!before.Available) return new([], 0, 0, 0, 0, Loc.F("DbChange.OldUnreadable0", Path.GetFileName(old.Path)));
            }
            var scan = Changes.Scan(paths, now, before, touch, token);
            var loads = new List<DbChecked>();
            foreach (var item in scan.Items)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var saved = GrtLoadFile.Open(item.Path);
                    var updated = item.OnlyRemoved ? null : Changes.WithNewData(item.Path, now, item.Parts);
                    var (o, n) = updated != null ? Changes.Run(saved, updated, settings) : (Changes.RunSaved(saved, settings), null);
                    loads.Add(new(item, saved.Snapshot(), updated?.Snapshot(), o, n));
                }
                catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
                {
                    Trouble.Log("database change " + Path.GetFileName(item.Path), e);
                }
            }
            int oldVersion = old?.Version ?? touch?.FromVersion ?? 0;
            int newVersion = Changes.VersionOf(newSource);
            if (newVersion == 0 && touch != null) newVersion = touch.ToVersion;
            return new(loads, scan.Checked, scan.Unreadable, Math.Max(0, oldVersion), newVersion, "");
        }
        finally { before?.Dispose(); }
    }

    void Clear()
    {
        _check = null;
        Rows.Clear();
        HasRows = false;
        CountsText = "";
    }

    void ShowAll()
    {
        ShowRows();
        ShowChoices();
    }

    void ShowRows()
    {
        Rows.Clear();
        if (_check is not { } check) { HasRows = false; return; }
        if (check.Problem.Length > 0) { Note = check.Problem; HasRows = false; CountsText = ""; return; }
        var data = Book.Data;
        int chosen = 0;
        foreach (var load in check.Loads)
        {
            if (DbChanges.Covering(data, load.Item.Path, load.Item.Parts) != null) { chosen++; continue; }
            Rows.Add(RowOf(load));
        }
        HasRows = Rows.Count > 0;
        var counts = new List<string>
        {
            Loc.F("DbChange.Checked0", check.Checked.ToString(Loc.Culture)),
            Loc.F("DbChange.Changed0", Rows.Count.ToString(Loc.Culture)),
        };
        if (chosen > 0) counts.Add(Loc.F("DbChange.Chosen0", chosen.ToString(Loc.Culture)));
        if (check.Unreadable > 0) counts.Add(Loc.F("DbChange.Unreadable0", check.Unreadable.ToString(Loc.Culture)));
        CountsText = string.Join("  ·  ", counts);
        Note = Rows.Count == 0 ? Loc.T(check.Loads.Count == 0 ? "DbChange.NoneChanged" : "DbChange.AllChosen") : "";
    }

    DbChangeRow RowOf(DbChecked load)
    {
        var item = load.Item;
        string parts = string.Join("  ·  ", item.Parts.Select(PartText));
        var inputs = new List<DbLine>();
        if (load.Updated != null)
            foreach (var d in LoadDiff.Of(new LoadDocument(new XDocument(load.Saved)), new LoadDocument(new XDocument(load.Updated)), _units, onlyChanged: true))
                inputs.Add(new(d.Label, d.Before, d.After, d.Changed));
        var results = Results(load.Old, load.New, load.Updated == null);
        // Against an update file Ogive cannot tell whose values the load held, and says so
        string note = item.OnlyRemoved ? Loc.T("DbChange.OnlyRemoved")
            : item.Parts.Any(p => !p.Removed && p.CantTell) ? Loc.T("DbChange.CantTell")
            : item.Parts.Any(p => !p.Removed && !p.LoadHeldOld) ? Loc.T("DbChange.OwnValues") : "";
        return new(item, item.Title, parts, inputs, results, note, !item.OnlyRemoved && load.Updated != null);
    }

    static string PartText(DbPart p)
    {
        string kind = Loc.T("Kinds.One." + p.Table);
        return p.Removed ? Loc.F("DbChange.Removed0", kind + ": " + p.Name) : Loc.F("DbChange.PartChanged0", kind + ": " + p.Name);
    }

    IReadOnlyList<DbLine> Results(Simulation? old, Simulation? now, bool noNew)
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        var eu = _units.Result(Quantity.Energy);
        string dash = "—";
        string Of(Simulation? s, Func<Simulation, string> f) => s is { HasNumbers: true } ? f(s) : dash;
        DbLine Line(string label, Func<Simulation, string> f)
        {
            string a = Of(old, f), b = noNew ? dash : Of(now, f);
            return new(label, a, b, !noNew && a != b);
        }
        return
        [
            Line(Loc.F("YourData.Compare.Velocity0", Format.Label(vu)), s => Format.MuzzleVelocity(s.Result.MuzzleVelocity, _units)),
            Line(Loc.F("YourData.Compare.Pressure0", Format.Label(pu)), s => Format.Pressure(s.Result.MaxPressure, _units)),
            Line(Loc.F("YourData.Compare.Energy0", Format.Label(eu)), s => Format.Energy(s.Result.MuzzleEnergy, _units)),
            Line(Loc.T("YourData.Compare.Fill"), s => Loc.F("Common.Percent", Format.Percent(s.Result.LoadRatio, 1))),
            Line(Loc.T("YourData.Compare.Burnt"), s => Loc.F("Common.Percent", Format.Percent(s.Result.z, 1))),
            Line(Loc.T("YourData.Compare.BarrelTime"), s => Loc.F("Common.Milliseconds", Format.Milliseconds(s.Result.MuzzleTime))),
        ];
    }

    void ShowChoices()
    {
        Choices.Clear();
        foreach (var c in Enumerable.Reverse(Book.Data.Choices).Take(MaxChoicesShown)) Choices.Add(ChoiceRowOf(c));
        HasChoices = Choices.Count > 0;
    }

    DbChoiceRow ChoiceRowOf(DbChoice c)
    {
        string title = c.Load.FileName.Length > 0 ? c.Load.FileName : Path.GetFileNameWithoutExtension(c.Load.Path);
        string when = DateTime.TryParse(c.Made, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
            ? t.ToLocalTime().ToString("g", Loc.Culture) : "";
        string what = Loc.F(c.Choice == DbChoice.Accepted ? "DbChange.UsedNew0" : "DbChange.KeptOld0", when);
        // A simulated velocity, so GMP's result mask "0.0", as the compare lines above use.
        string V(double? ms) => ms is double v ? Format.MuzzleVelocity(v, _units) + " " + Format.Label(_units.Result(Quantity.Velocity)) : "—";
        string P(double? bar) => bar is double v ? Format.Pressure(v, _units) + " " + Format.Label(_units.Result(Quantity.Pressure)) : "—";
        string results = c.OldVelocityMs == null && c.OldPressureBar == null ? ""
            : Loc.F("DbChange.ChoiceResults0", V(c.OldVelocityMs) + ", " + P(c.OldPressureBar), V(c.NewVelocityMs) + ", " + P(c.NewPressureBar));
        return new(c, title, what, results);
    }

    // ── choices ──────────────────────────────────────────────────────────────────────────────────────────────────

    DbChecked? LoadOf(DbChangeRow row) => _check?.Loads.FirstOrDefault(l => ReferenceEquals(l.Item, row.Item));

    DbChoice NewChoice(DbChecked load, string choice)
    {
        var c = DbChanges.For(load.Item, choice, _check?.OldVersion ?? 0, _check?.NewVersion ?? 0, Now());
        if (load.Old is { HasNumbers: true } o) { c.OldVelocityMs = o.Result.MuzzleVelocity; c.OldPressureBar = o.Result.MaxPressure; }
        if (load.New is { HasNumbers: true } n) { c.NewVelocityMs = n.Result.MuzzleVelocity; c.NewPressureBar = n.Result.MaxPressure; }
        return c;
    }

    /// <summary>Keeps the old data for the load: the load file is not touched; the choice is kept (one undo step) and the
    /// load is not listed again until the database changes one of its entries again.</summary>
    [RelayCommand]
    public void Pin(DbChangeRow? row)
    {
        if (row == null || LoadOf(row) is not { } load) return;
        var choice = NewChoice(load, DbChoice.Pinned);
        if (!Book.Change(f => f.Choices.Add(choice), out var problem))
        {
            SayProblem?.Invoke(Loc.T("DbChange.NotWritten"), problem);
            return;
        }
        Done(choice);
        Say?.Invoke(Loc.F("DbChange.Pinned0", row.Title));
    }

    /// <summary>Uses the new data for the load: refused when its tab has changes not saved or the file changed since the
    /// check. The file as it is is kept in the load history first, the load is written with GMP's own code (the new rows
    /// applied as a pick from the database applies them), the written file is kept too, and the choice is kept: one undo step.</summary>
    [RelayCommand]
    public void Accept(DbChangeRow? row)
    {
        if (row == null || !row.CanAccept || LoadOf(row) is not { } load || Database() is not { Available: true } db) return;
        string path = row.Item.Path;
        if (OpenOn(path) is { Changed: true })
        {
            SayProblem?.Invoke(Loc.F("DbChange.Unsaved0", row.Title), null);
            return;
        }
        byte[] before;
        try { before = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes); }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            SayProblem?.Invoke(Loc.F("DbChange.NotUsed0", Trouble.Reason(e)), e);
            return;
        }
        if (LoadHistory.HashOf(before) != row.Item.FileHash)
        {
            SayProblem?.Invoke(Loc.F("DbChange.FileChanged0", row.Title), null);
            return;
        }
        var choice = NewChoice(load, DbChoice.Accepted);
        bool written = false;
        try
        {
            var doc = Changes.WithNewData(path, db, row.Item.Parts);
            var id = LoadLinks.IdentityOf(doc, path);
            var history = HistoryBook;
            var store = HistoryStore;
            var kept = LoadHistory.Keep(history, store, path, before, id, LoadHistory.HowReplaced);
            choice.BeforeHash = LoadHistory.HashOf(before);
            choice.BeforeVersion = kept?.Id ?? LatestVersion(history, path, choice.BeforeHash);
            GrtLoadFile.Save(doc, path);
            written = true;
            var after = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
            choice.AfterHash = LoadHistory.HashOf(after);
            choice.AfterVersion = LoadHistory.Keep(history, store, path, after, LoadLinks.IdentityOf(doc, path), LoadHistory.HowSaved)?.Id ?? "";
            if (!Book.Change(f => f.Choices.Add(choice), out var problem)) throw problem ?? new IOException("The choices could not be written.");
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException or System.Xml.XmlException or InvalidOperationException or KeyNotFoundException)
        {
            Trouble.Log("use the new data", e);
            if (written)
            {
                try { AtomicFile.WriteAllBytes(path, before); }   // the choice was not kept: the file goes back as it was
                catch (Exception back) when (Trouble.IsFileProblem(back)) { Trouble.Log("put a load back", back); }
                FileReplaced?.Invoke(path);
            }
            SayProblem?.Invoke(Loc.F("DbChange.NotUsed0", Trouble.Reason(e)), e);
            return;
        }
        FileReplaced?.Invoke(path);
        Done(choice);
        Say?.Invoke(Loc.F("DbChange.Accepted0", row.Title));
    }

    static string LatestVersion(SideBook<HistoryFile> history, string path, string hash) =>
        LoadHistory.Find(history.Data, Path.GetFullPath(path))?.Versions.LastOrDefault(v => v.Hash == hash)?.Id ?? "";

    LoadSession? OpenOn(string path) =>
        OpenLoads().FirstOrDefault(s => s.Path is { } p && BrassLots.PathComparer.Equals(Path.GetFullPath(p), Path.GetFullPath(path)));

    void Done(DbChoice choice)
    {
        _mine.Add(choice);
        CanUndo = true;
        ShowAll();
    }

    /// <summary>Takes back the last choice made in the sheet, as one step: for a use of the new data the load file is put
    /// back from the load history (the file as it is kept first), refused when the file or its tab changed since.</summary>
    [RelayCommand]
    public void Undo()
    {
        if (_mine.Count == 0) return;
        string id = _mine[^1].Id;
        // A choice no longer in the file is still taken back from the copy made with it: a use of the new
        // data puts the load back from the load history by its hash (or says why it cannot); a keep has nothing to undo
        // in the load file, and the load is listed again
        var kept = Book.Data.Choices.FirstOrDefault(c => c.Id == id);
        var choice = kept ?? _mine[^1];
        string path = choice.Load.Path;
        string title = choice.Load.FileName.Length > 0 ? choice.Load.FileName : Path.GetFileNameWithoutExtension(path);
        if (choice.Choice == DbChoice.Accepted)
        {
            if (OpenOn(path) is { Changed: true }) { SayProblem?.Invoke(Loc.F("DbChange.Unsaved0", title), null); return; }
            try
            {
                var now = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
                if (LoadHistory.HashOf(now) != choice.AfterHash) { SayProblem?.Invoke(Loc.F("DbChange.UndoChanged0", title), null); return; }
                var store = HistoryStore;
                var old = choice.BeforeHash.Length == 0 ? null : LoadHistory.Get(store, choice.BeforeHash);
                if (old == null) { SayProblem?.Invoke(Loc.T("DbChange.UndoMissing"), null); return; }
                var history = HistoryBook;
                var link = LoadLinks.Read(path) ?? new LoadIdentity("", "", "", title);
                LoadHistory.Keep(history, store, path, now, link, LoadHistory.HowReplaced);
                AtomicFile.WriteAllBytes(path, old);
                LoadHistory.Keep(history, store, path, old, LoadLinks.Read(path) ?? link, LoadHistory.HowRestored, choice.BeforeVersion);
            }
            catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
            {
                Trouble.Log("undo a database change", e);
                SayProblem?.Invoke(Loc.F("DbChange.NotUndone0", Trouble.Reason(e)), e);
                return;
            }
            FileReplaced?.Invoke(path);
        }
        if (kept != null && !Book.Change(f => f.Choices.RemoveAll(c => c.Id == id), out var problem))
        {
            SayProblem?.Invoke(Loc.T("DbChange.NotWritten"), problem);
            return;
        }
        _mine.RemoveAt(_mine.Count - 1);
        CanUndo = _mine.Count > 0;
        ShowAll();
        Say?.Invoke(Loc.F("DbChange.Undone0", title));
    }

    /// <summary>Opens the load in a tab.</summary>
    [RelayCommand]
    public void Show(DbChangeRow? row)
    {
        if (row != null) OpenLoad?.Invoke(row.Item.Path);
    }
}
