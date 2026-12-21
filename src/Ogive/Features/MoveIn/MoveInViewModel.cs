using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.MoveIn;

/// <summary>A setup in the list: what it is, where, and a line of what it holds.</summary>
public sealed partial class MoveInRow : ObservableObject
{
    public MoveInRow(MoveInSetup setup) => Setup = setup;

    public MoveInSetup Setup { get; }
    [ObservableProperty] bool _on;

    public string Title => Loc.T("MoveIn.Kind." + Setup.Kind);
    public string Folder => Setup.Folder;
    public string Summary => string.Join("  ·  ", Setup.Found.Select(n => n.Text));
    public string SpokenName => $"{Title}, {Summary}";

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(SpokenName));
    }
}

/// <summary>One line of the report, with its kind (found, done, skipped) for its mark.</summary>
public sealed record MoveInLine(string Text, string Kind)
{
    public bool IsFound => Kind == "found";
    public bool IsDone => Kind == "done";
    public bool IsSkipped => Kind == "skipped";
}

/// <summary>The moving-in wizard. It looks for an existing GMP or Gordon's Reloading Tool setup
/// (<see cref="Core.MoveIn"/>), lets the user pick one and what to bring, uses it where it is or copies it, and reports
/// what was found, done and skipped, and why. The originals are only read. No Avalonia types; the reading and copying
/// run off the screen's thread, and each await comes back to the thread that started it.</summary>
public sealed partial class MoveInViewModel : ObservableObject
{
    public const string Looking = "looking", Choose = "choose", Nothing = "nothing", Report = "report";

    /// <summary>The places to look (the app's: GMP's and Gordon's Reloading Tool's folders on this computer). Null: only
    /// a folder the user picks.</summary>
    public Func<IReadOnlyList<MoveInPlace>>? Places { get; set; }
    public Func<string, Task<string?>>? PickFolder { get; set; }
    /// <summary>Ogive's data folder, for a copy (the shell gives <see cref="AppPaths.DataFolder"/>).</summary>
    public Func<string> DataFolder { get; set; } = () => AppPaths.DataFolder;
    /// <summary>Ogive's own loads folder, for copied loads.</summary>
    public Func<string> LoadsTarget { get; set; } = () => Path.Combine(AppPaths.DataFolder, "Loads");
    /// <summary>Uses the chosen setup (in place, or the copy made): the shell's part. Returns the report's done lines.</summary>
    public Func<MoveInSetup, bool, MoveInChoice, MoveInResult?, IReadOnlyList<string>>? Use { get; set; }
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    /// <summary>Called once when the wizard closes (the first run's tour waits for it).</summary>
    public Action? Closed { get; set; }

    readonly string _scratch = Path.Combine(EntryLink.TempRoot, "ogive-movein-" + Guid.NewGuid().ToString("N")[..12]);
    readonly List<MoveInSetup> _all = [];
    CancellationTokenSource? _cancel;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLooking), nameof(IsChoose), nameof(IsNothing), nameof(IsReport), nameof(Heading))]
    string _step = Looking;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGo), nameof(CanClose))] bool _busy;
    [ObservableProperty] string _note = "";

    public bool IsLooking => Step == Looking;
    public bool IsChoose => Step == Choose;
    public bool IsNothing => Step == Nothing;
    public bool IsReport => Step == Report;
    public string Heading => Loc.T(IsReport ? "MoveIn.ReportTitle" : "MoveIn.Title");
    public bool CanClose => !Busy;

    public ObservableCollection<MoveInRow> Rows { get; } = [];
    public ObservableCollection<MoveInLine> Lines { get; } = [];
    /// <summary>The chosen setup's own skipped lines, under the choice.</summary>
    public ObservableCollection<MoveInLine> ChosenSkipped { get; } = [];
    public bool HasChosenSkipped => ChosenSkipped.Count > 0;

    MoveInRow? _chosen;
    public MoveInRow? Chosen
    {
        get => _chosen;
        private set
        {
            if (_chosen == value) return;
            _chosen = value;
            foreach (var r in Rows) r.On = r == value;
            if (value != null)
            {
                var s = value.Setup;
                (BringEntries, BringPowders, BringLoads, BringSettings) = (s.EntryCount > 0, s.Powders > 0, s.LoadCount > 0, s.Settings.Any);
                if (!s.CanUseInPlace) InPlace = false;   // Gordon's Reloading Tool's files are only ever copied
            }
            ShowChosen();
            OnPropertyChanged();
            NotifyChoice();
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGo))] bool _bringEntries;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGo))] bool _bringPowders;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGo))] bool _bringLoads;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGo))] bool _bringSettings;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCopy), nameof(GoText), nameof(HowText))] bool _inPlace;

    public bool IsCopy { get => !InPlace; set => InPlace = !value; }
    public bool HasEntries => Chosen?.Setup.EntryCount > 0;
    public bool HasPowders => Chosen?.Setup.Powders > 0;
    public bool HasLoads => Chosen?.Setup.LoadCount > 0;
    public bool HasSettings => Chosen?.Setup.Settings.Any == true;
    public bool CanInPlace => Chosen?.Setup.CanUseInPlace == true;
    public string EntriesText => Loc.F("MoveIn.Bring.Entries", Chosen?.Setup.EntryCount ?? 0);
    public string PowdersText => Loc.F("MoveIn.Bring.Powders", Chosen?.Setup.Powders ?? 0);
    public string LoadsText => Loc.F("MoveIn.Bring.Loads", Chosen?.Setup.LoadCount ?? 0);
    public string SettingsText => Loc.T("MoveIn.Bring.Settings");
    public string InPlaceText => Loc.T("MoveIn.InPlace");
    public string CopyText => Loc.T("MoveIn.Copy");
    public string HowText => Chosen == null ? "" : Loc.T(Chosen.Setup.Kind == MoveInKind.Gordons ? "MoveIn.HowGordons"
        : InPlace ? "MoveIn.HowInPlace" : "MoveIn.HowCopy");
    public string GoText => Loc.T(InPlace ? "MoveIn.GoInPlace" : "MoveIn.GoCopy");
    public bool CanGo => !Busy && Chosen != null && (BringEntries && HasEntries || BringPowders && HasPowders || BringLoads && HasLoads || BringSettings && HasSettings);

    /// <summary>Opens the wizard from search: it looks again.</summary>
    public void Open()
    {
        IsOpen = true;
        Look = LookAsync();
    }

    /// <summary>The last look started (the tests wait for it).</summary>
    public Task Look { get; private set; } = Task.CompletedTask;

    /// <summary>The first run: looks quietly, and opens only when something was found; <paramref name="none"/> runs
    /// when nothing was (then the tour starts at once).</summary>
    public async Task FirstRunAsync(Action none)
    {
        await (Look = LookAsync());
        if (Rows.Count > 0) IsOpen = true;
        else none();
    }

    /// <summary>Looks in every place, off the screen's thread.</summary>
    public async Task LookAsync()
    {
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        Forget();
        Rows.Clear();
        Lines.Clear();
        Chosen = null;
        Note = "";
        Step = Looking;
        var places = Places?.Invoke() ?? [];
        IReadOnlyList<MoveInSetup> found;
        try { found = await Task.Run(() => Core.MoveIn.Find(places, _scratch, cancel.Token), cancel.Token); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        Show(found);
    }

    void Show(IReadOnlyList<MoveInSetup> found)
    {
        foreach (var s in found)
        {
            _all.Add(s);
            Rows.Add(new MoveInRow(s));
        }
        Step = Rows.Count > 0 ? Choose : Nothing;
        if (Rows.Count > 0 && Chosen == null) Chosen = Rows[0];
    }

    [RelayCommand] public void Pick(MoveInRow? row) { if (row != null && !Busy) Chosen = row; }

    /// <summary>"Look in another folder…": a folder the user picks, looked at the same way.</summary>
    [RelayCommand]
    public async Task LookElsewhereAsync()
    {
        if (PickFolder == null || Busy) return;
        if (await PickFolder(Loc.T("MoveIn.PickTitle")) is not { } folder) return;
        await LookInAsync(folder);
    }

    /// <summary>Looks in one folder (the picked one) and adds what it holds.</summary>
    public async Task LookInAsync(string folder)
    {
        Busy = true;
        try
        {
            var setup = await Task.Run(() => Core.MoveIn.Classify(folder) is { } kind
                ? Core.MoveIn.Scan(new MoveInPlace(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), kind), _scratch) : null);
            if (setup is not { HasAnything: true })
            {
                Note = Loc.F("MoveIn.NothingIn", folder);
                if (Rows.Count == 0) Step = Nothing;
                return;
            }
            Note = "";
            var same = Rows.FirstOrDefault(r => Core.Store.BrassLots.PathComparer.Equals(r.Folder, setup.Folder));
            if (same != null) { Chosen = same; return; }
            _all.Add(setup);
            var row = new MoveInRow(setup);
            Rows.Add(row);
            Step = Choose;
            Chosen = row;
        }
        finally { Busy = false; }
    }

    /// <summary>Brings the chosen setup in: in place, or copied first (off the screen's thread); then the report.</summary>
    [RelayCommand]
    public async Task GoAsync()
    {
        if (!CanGo || Chosen == null) return;
        var setup = Chosen.Setup;
        bool inPlace = InPlace && setup.CanUseInPlace;
        var what = new MoveInChoice(BringEntries && HasEntries, BringPowders && HasPowders, BringLoads && HasLoads, BringSettings && HasSettings);
        Busy = true;
        try
        {
            MoveInResult? copy = null;
            if (!inPlace && (what.Entries || what.Powders || what.Loads))
            {
                string root = Core.MoveIn.NewCopyFolder(DataFolder(), Now()), loads = LoadsTarget();
                copy = await Task.Run(() => Core.MoveIn.Copy(setup, what, root, loads));
            }
            var done = Use?.Invoke(setup, inPlace, what, copy) ?? [];
            _lastCopy = copy;
            ShowReport(setup, done, copy);
            Step = Report;
        }
        finally { Busy = false; }
    }

    void ShowReport(MoveInSetup setup, IReadOnlyList<string> done, MoveInResult? copy)
    {
        Lines.Clear();
        Lines.Add(new(Loc.F("MoveIn.ReportFrom", Loc.T("MoveIn.Kind." + setup.Kind), setup.Folder), "head"));
        foreach (var n in setup.Found) Lines.Add(new(n.Text, "found"));
        foreach (var d in done) Lines.Add(new(d, "done"));
        foreach (var n in setup.Skipped) Lines.Add(new(n.Text, "skipped"));
        foreach (var n in copy?.Left ?? []) Lines.Add(new(n.Text, "skipped"));
        foreach (var f in copy?.Failed ?? []) Lines.Add(new(Loc.F("MoveIn.Failed", f), "skipped"));
        if (!setup.Skipped.Any() && copy?.Left.Count is null or 0 && copy?.Failed.Count is null or 0)
            Lines.Add(new(Loc.T("MoveIn.NothingSkipped"), "skipped"));
        Lines.Add(new(Loc.T("MoveIn.OriginalsUntouched"), "head"));
    }

    void ShowChosen()
    {
        ChosenSkipped.Clear();
        foreach (var n in Chosen?.Setup.Skipped ?? []) ChosenSkipped.Add(new(n.Text, "skipped"));
        OnPropertyChanged(nameof(HasChosenSkipped));
    }

    void NotifyChoice()
    {
        foreach (var name in new[] { nameof(HasEntries), nameof(HasPowders), nameof(HasLoads), nameof(HasSettings), nameof(CanInPlace),
            nameof(EntriesText), nameof(PowdersText), nameof(LoadsText), nameof(SettingsText), nameof(HowText), nameof(GoText), nameof(CanGo),
            nameof(InPlaceText), nameof(CopyText) })
            OnPropertyChanged(name);
    }

    /// <summary>The language changed (the wizard itself may have changed it): every text it made is made again.</summary>
    public void Relocalize()
    {
        foreach (var r in Rows) r.Relocalize();
        ShowChosen();
        NotifyChoice();
        OnPropertyChanged(nameof(Heading));
        if (IsReport && Chosen != null)
        {
            // the done lines were made by the shell in the language of the moment; the found and skipped lines are made again
            var done = Lines.Where(l => l.IsDone).Select(l => l.Text).ToList();
            ShowReport(Chosen.Setup, done, _lastCopy);
        }
    }

    MoveInResult? _lastCopy;

    [RelayCommand]
    public void Close()
    {
        if (Busy || !IsOpen) return;
        _cancel?.Cancel();
        IsOpen = false;
        Forget();
        var closed = Closed;
        Closed = null;
        closed?.Invoke();
    }

    void Forget()
    {
        Core.MoveIn.Forget(_all);
        _all.Clear();
        try { if (Directory.Exists(_scratch)) Directory.Delete(_scratch, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
