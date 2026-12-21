using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Store;

namespace Ogive.Features.Transfer;

/// <summary>A line of the counts: one kind of record and how many are new here, new there, the same, changed on both.</summary>
public sealed record TransferGroup(string Name, string Counts)
{
    public string Spoken => $"{Name}. {Counts}";
}

/// <summary>A record that needs the user: new there (comes in only when ticked) or changed on both sides (keep mine, take
/// theirs, keep both: never taken without an answer).</summary>
public sealed partial class TransferItem : ObservableObject
{
    public TransferItem(MoveRecord record, Action changed)
    {
        Record = record;
        _changed = changed;
        _take = record.Take;
    }

    readonly Action _changed;
    public MoveRecord Record { get; }
    public string Title => Record.Title.Length > 0 ? Record.Title
        : Record.PartKind == MovePartKind.Side && Record.Array == "" ? Loc.T("Transfer.Record.File") : Record.Key;
    public string Group => Loc.T(Record.Group);
    public bool IsNew => Record.State == MoveState.NewThere;
    public bool IsClash => Record.State == MoveState.Changed;
    public bool CanKeepBoth => IsClash && Record.CanKeepBoth;
    public string State => Loc.T(IsNew ? "Transfer.State.NewThere" : "Transfer.State.Changed");
    /// <summary>For a setting: its value here and in the move file.</summary>
    public string Detail => Record.PartKind == MovePartKind.Settings
        ? Loc.F("Transfer.Values01", Short(Record.Mine), Short(Record.Theirs)) : "";
    public bool HasDetail => Detail.Length > 0;
    public string Spoken => HasDetail ? $"{Group}: {Title}. {State}. {Detail}" : $"{Group}: {Title}. {State}";

    static string Short(JsonNode? n)
    {
        string s = n?.ToJsonString() ?? "-";
        if (s.Length > 40) s = s[..39] + "…";
        return s;
    }

    [ObservableProperty] bool _take;
    partial void OnTakeChanged(bool value) { Record.Take = value; _changed(); }

    public bool Mine { get => Record.Choice == MoveChoice.Mine; set { if (value) Choose(MoveChoice.Mine); } }
    public bool Theirs { get => Record.Choice == MoveChoice.Theirs; set { if (value) Choose(MoveChoice.Theirs); } }
    public bool Both { get => Record.Choice == MoveChoice.Both; set { if (value) Choose(MoveChoice.Both); } }

    public void Choose(MoveChoice c)
    {
        if (c == MoveChoice.Both && !Record.CanKeepBoth) return;
        Record.Choice = c;
        OnPropertyChanged(nameof(Mine));
        OnPropertyChanged(nameof(Theirs));
        OnPropertyChanged(nameof(Both));
        _changed();
    }
}

/// <summary>The "Move to another computer" sheet. It writes the profile in use's data to one
/// move file (<see cref="MoveFile"/>; on a stick, no cloud, no network), opens one and shows what differs record by record
/// (<see cref="MoveMerge"/>): new here, new there, the same, changed on both sides. A record new there comes in only when
/// ticked; one changed on both sides always asks; Apply makes a backup first and Undo brings everything back in one step.
/// It also makes a portable copy (<see cref="PortableCopy"/>).</summary>
public sealed partial class TransferViewModel : ObservableObject
{
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<Prefs> Prefs { get; set; } = () => new Prefs();
    public Func<string> PrefsFile { get; set; } = () => Core.Prefs.DefaultFile;
    public Func<string> LoadsFolder { get; set; } = () => "";
    public Func<string?> UserFolder { get; set; } = () => null;
    public Func<string> BaseDir { get; set; } = () => AppContext.BaseDirectory;
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    public Func<string, Task<string?>> PickSave { get; set; } = _ => Task.FromResult<string?>(null);
    public Func<Task<string?>> PickOpen { get; set; } = () => Task.FromResult<string?>(null);
    public Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);
    /// <summary>Called after an apply or undo changed files, so open books and screens read them again.</summary>
    public Action? Changed { get; set; }

    public ObservableCollection<TransferGroup> Groups { get; } = [];
    public ObservableCollection<TransferItem> Items { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _includeLoads = true;
    [ObservableProperty] string _password = "";
    [ObservableProperty] string _passwordAgain = "";
    [ObservableProperty] string _status = "";
    [ObservableProperty] bool _hasMerge;
    [ObservableProperty] string _mergeFrom = "";
    [ObservableProperty] string _waiting = "";
    [ObservableProperty] bool _canApply;
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _isPortable;
    [ObservableProperty] bool _onRemovable;
    [ObservableProperty] bool _busy;

    public MoveMerge? Merge { get; private set; }
    MoveUndo? _undo;

    /// <summary>On a Mac the signed app cannot be copied: the sheet says so where the copy button would be.</summary>
    public bool CanCopyProgram => !PortableCopy.InsideBundle(BaseDir());
    public bool CannotCopyProgram => !CanCopyProgram;
    public string PortableState => IsPortable ? Loc.T("Portable.On") : "";
    /// <summary>What a move file takes and what stays. In portable mode what stays is on the drive, with
    /// this copy, not on the computer.</summary>
    public string WriteText => Loc.T(IsPortable ? "HelpR77.Transfer.WriteTextPortable" : "Transfer.WriteText");
    public bool HasStatus => Status.Length > 0;
    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnIsPortableChanged(bool value)
    {
        OnPropertyChanged(nameof(PortableState));
        OnPropertyChanged(nameof(WriteText));
    }

    public void Open()
    {
        Status = "";
        OnPropertyChanged(nameof(CanCopyProgram));
        OnPropertyChanged(nameof(CannotCopyProgram));
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void Relocalize()
    {
        OnPropertyChanged(nameof(PortableState));
        OnPropertyChanged(nameof(WriteText));
        if (Merge != null) Show();
    }

    string? PasswordToUse(out bool ok)
    {
        ok = true;
        if (Password.Length == 0 && PasswordAgain.Length == 0) return null;
        if (Password != PasswordAgain) { ok = false; return null; }
        return Password;
    }

    /// <summary>Asks where, then writes the move file.</summary>
    [RelayCommand]
    public async Task WriteMove()
    {
        var password = PasswordToUse(out bool ok);
        if (!ok) { Status = Loc.T("Transfer.Mismatch"); return; }
        string name = "Ogive " + Now().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + MoveFile.Extension;
        var target = await PickSave(name);
        if (string.IsNullOrEmpty(target)) return;
        WriteMoveTo(target, password);
    }

    /// <summary>Writes the move file to <paramref name="target"/>; says so, or why not (nothing written then).</summary>
    public bool WriteMoveTo(string target, string? password = null)
    {
        try
        {
            string why = MoveFile.Write(Store(), PrefsFile(), LoadsFolder(), target, IncludeLoads, password, Now());
            if (why.Length > 0) { Status = Loc.T(why) + " " + Loc.T("Transfer.NothingWritten"); return false; }
            Password = PasswordAgain = "";
            Status = Loc.F("Transfer.Written0", target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Loc.F("Shell.CouldntSave0", Trouble.Reason(e));
            return false;
        }
    }

    /// <summary>Asks for a move file, then opens it.</summary>
    [RelayCommand]
    public async Task OpenMove()
    {
        var path = await PickOpen();
        if (string.IsNullOrEmpty(path)) return;
        OpenMoveFile(path);
    }

    /// <summary>Opens and checks a move file and shows what differs; nothing is written.</summary>
    public bool OpenMoveFile(string path)
    {
        string? password = Password.Length > 0 ? Password : null;
        var content = MoveFile.Open(path, password, out string problem);
        if (content == null)
        {
            Status = problem == Core.Privacy.LockedFile.Needed ? Loc.T("Transfer.Needed")
                : Loc.T(problem.StartsWith("Transfer.", StringComparison.Ordinal) ? problem : "Transfer.Bad.Damaged") + " " + Loc.T("Transfer.NothingWritten");
            return false;
        }
        Password = PasswordAgain = "";
        Merge = MoveMerge.Compare(Store(), Prefs(), LoadsFolder(), content);
        _undo = null;
        CanUndo = false;
        Show();
        Status = Merge.Records.Any(r => r.State is MoveState.NewThere or MoveState.Changed) ? "" : Loc.T("Transfer.NothingDiffers");
        return true;
    }

    void Show()
    {
        Groups.Clear();
        Items.Clear();
        if (Merge == null) { HasMerge = false; return; }
        MergeFrom = Loc.F("Transfer.From0", Made(Merge.Content.Manifest.Made));
        foreach (var g in Merge.Records.GroupBy(r => r.Group))
        {
            int here = g.Count(r => r.State == MoveState.NewHere), there = g.Count(r => r.State == MoveState.NewThere),
                same = g.Count(r => r.State == MoveState.Same), both = g.Count(r => r.State == MoveState.Changed);
            string counts = string.Join(" · ", new[]
            {
                Loc.F("Transfer.NewHere", here), Loc.F("Transfer.NewThere", there), Loc.F("Transfer.Same", same), Loc.F("Transfer.Changed", both),
            });
            Groups.Add(new TransferGroup(Loc.T(g.Key), counts));
        }
        // clashes first: they must be answered
        foreach (var r in Merge.Records.Where(r => r.State == MoveState.Changed).Concat(Merge.Records.Where(r => r.State == MoveState.NewThere)))
            Items.Add(new TransferItem(r, Refresh));
        HasMerge = true;
        Refresh();
    }

    static string Made(string iso) =>
        DateTime.TryParse(iso, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var d)
            ? d.ToLocalTime().ToString("g", Loc.Culture) : iso;

    void Refresh()
    {
        int open = Merge?.Clashes.Count(r => !r.Answered) ?? 0;
        Waiting = open > 0 ? Loc.F("Transfer.Unanswered0", open) : "";
        CanApply = Merge != null && open == 0 && Merge.AnyToApply && !Busy;
    }

    /// <summary>Ticks every record new there.</summary>
    [RelayCommand]
    public void TakeAll()
    {
        foreach (var i in Items.Where(i => i.IsNew)) i.Take = true;
    }

    /// <summary>Applies what was accepted (a backup first); says what happened.</summary>
    [RelayCommand]
    public void Apply()
    {
        if (Merge == null) return;
        if (!Merge.AllAnswered) { Status = Loc.T("Transfer.Unanswered"); return; }
        if (!Merge.AnyToApply) { Status = Loc.T("Transfer.NothingChosen"); return; }
        try
        {
            var undo = Merge.Apply(Store(), Prefs(), Now(), out string problem, PrefsFile());
            if (undo == null) { Status = Loc.T(problem) + " " + Loc.T("Transfer.NothingWritten"); return; }
            _undo = undo;
            CanUndo = true;
            bool settings = undo.SettingsBefore.Count > 0;
            Merge = null;
            Show();
            Status = Loc.T("Transfer.Applied") + (settings ? " " + Loc.T("Transfer.SettingsLater") : "");
            Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Loc.F("Shell.CouldntSave0", Trouble.Reason(e));
        }
    }

    /// <summary>Puts back everything the last apply changed.</summary>
    [RelayCommand]
    public void Undo()
    {
        if (_undo == null) return;
        try
        {
            bool ok = MoveMerge.Undo(Store(), Prefs(), _undo, out string problem, Now(), PrefsFile());
            _undo = null;
            CanUndo = false;
            Status = ok ? Loc.T("Transfer.Undone") : Loc.T(problem.StartsWith("Transfer.", StringComparison.Ordinal) ? problem : "Transfer.UndoPartly");
            Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = Loc.T("Transfer.UndoPartly");
        }
    }

    /// <summary>Asks for an empty folder, then makes the portable copy there.</summary>
    [RelayCommand]
    public async Task MakeCopy()
    {
        if (!CanCopyProgram) { Status = Loc.T("Portable.Copy.MacApp"); return; }
        var folder = await PickFolder();
        if (string.IsNullOrEmpty(folder)) return;
        Busy = true;
        try
        {
            var (_, said) = await Task.Run(() => Copy(folder));
            Status = said;
        }
        finally { Busy = false; }
    }

    /// <summary>Makes the portable copy in <paramref name="folder"/>; says so, or why not (nothing written then).</summary>
    public bool MakeCopyTo(string folder)
    {
        var (ok, said) = Copy(folder);
        Status = said;
        return ok;
    }

    (bool, string) Copy(string folder)
    {
        try
        {
            string why = PortableCopy.Make(folder, BaseDir(), Store().Folder, LoadsFolder(), UserFolder());
            if (why.Length > 0) return (false, Loc.T(why) + " " + Loc.T("Transfer.NothingWritten"));
            return (true, Loc.F("Transfer.CopyMade0", folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (false, Loc.F("Shell.CouldntSave0", Trouble.Reason(e)));
        }
    }
}
