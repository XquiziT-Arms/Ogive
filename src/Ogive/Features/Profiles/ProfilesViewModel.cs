using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Profiles;

namespace Ogive.Features.Profiles;

/// <summary>A profile in the sheet's list.</summary>
public sealed partial class ProfileRow(ProfileInfo info, string title, string detail) : ObservableObject
{
    public ProfileInfo Info => info;
    public string Id => info.Id;
    public string Title => title;
    public string Detail => detail;
    public bool Locked => info.Locked;
    /// <summary>Locked and sealed at rest (the lock shows); a locked profile whose files are open on disk
    /// (too big to seal, or a seal that failed for any other reason) shows a warning instead
    /// (<see cref="NotSealed"/>).</summary>
    public bool Sealed => info.Locked && !info.NotSealed;
    public bool NotSealed => info.Locked && info.NotSealed;
    public string Spoken => detail.Length > 0 ? $"{title}. {detail}" : title;
    [ObservableProperty] bool _on;
}

/// <summary>A deleted profile that can be brought back.</summary>
public sealed class BinRow(DeletedProfile kept, string detail)
{
    public DeletedProfile Kept => kept;
    public string Id => kept.Id;
    public string Title => kept.Name;
    public string Detail => detail;
    public bool Locked => kept.Locked;
    /// <summary>The button's spoken name: "Bring back" with the profile's name and when it goes.</summary>
    public string Spoken => $"{Loc.F("Profiles.BringBackOne", kept.Name)}. {detail}";
}

/// <summary>A thing that can be copied, with its tick.</summary>
public sealed partial class ShareRow(ShareItem item, string kind) : ObservableObject
{
    public ShareItem Item => item;
    public string Title => item.Title.Length > 0 ? item.Title : "—";
    public string Detail => item.Detail.Length > 0 ? $"{kind} · {item.Detail}" : kind;
    public string Spoken => $"{Title}. {Detail}";
    [ObservableProperty] bool _chosen;
}

/// <summary>The Profiles sheet. Several people (or uses) on one computer each have their own loads,
/// rifles, lots, units, language and layout: a profile is a data folder of its own (<see cref="ProfileService"/>), the
/// default one the data Ogive always had. A switch closes Ogive and starts it in the other profile. Chosen things are
/// copied from one profile to another (never shared), the copy one undo step. A profile can have a password: it is then
/// sealed while not in use (the locked format), and opened only with the password.</summary>
public sealed partial class ProfilesViewModel : ObservableObject
{
    // ── what the shell hands in (tests set them) ──
    public Func<ProfileService> Service { get; set; } = () => ProfileSession.Service ?? new ProfileService(AppPaths.Root);
    /// <summary>The profile in use ("" the default one).</summary>
    public Func<string> InUse { get; set; } = () => ProfileSession.Id;
    /// <summary>The settings a new profile starts from (the ones in use).</summary>
    public Func<Prefs> Settings { get; set; } = () => new Prefs();
    /// <summary>A profile's loads folder (the shell knows the default one's, beside the app).</summary>
    public Func<string, string> LoadsOf { get; set; } = id => Path.Combine(AppPaths.Root, "Loads");
    /// <summary>Asks before the switch closes this run (unsaved loads); false: stay.</summary>
    public Func<Task<bool>> Leave { get; set; } = () => Task.FromResult(true);
    /// <summary>Closes Ogive and starts it again (with a ticket for an opened locked profile).</summary>
    public Action<string?> Restart { get; set; } = _ => { };
    /// <summary>Asks a yes/no question (title, text, yes); true for yes.</summary>
    public Func<string, string, string, Task<bool>> Ask { get; set; } = (_, _, _) => Task.FromResult(true);
    /// <summary>Loads were copied into the profile in use (the library shows them).</summary>
    public Action? CopiedIn { get; set; }
    public Func<DateTime> Today { get; set; } = () => DateTime.Today;

    public ObservableCollection<ProfileRow> Rows { get; } = [];
    public ObservableCollection<ProfileRow> Others { get; } = [];
    public ObservableCollection<ShareRow> ShareItems { get; } = [];
    /// <summary>The deleted profiles that can still be brought back.</summary>
    public ObservableCollection<BinRow> Bin { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelected), nameof(SelIsDefault), nameof(SelInUse), nameof(SelLocked), nameof(CanSwitch),
        nameof(CanDelete), nameof(CanLock), nameof(SetPasswordText), nameof(SelHeading), nameof(NeedsPassword))]
    ProfileRow? _selected;
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _newName = "";
    [ObservableProperty] string _password = "";
    [ObservableProperty] string _newPassword = "";
    [ObservableProperty] string _newPasswordAgain = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice))] string _notice = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasUnlockNote))] string _unlockNote = "";
    [ObservableProperty] bool _busy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasShareWith), nameof(NoOthers))] ProfileRow? _shareWith;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Push))] bool _pull = true;
    [ObservableProperty] string _shareText = "";
    [ObservableProperty] string _chosenText = "";
    [ObservableProperty] bool _canUndoCopy;
    /// <summary>The current-password box is to get the keys (the sheet opened on a locked profile, or a switch
    /// to one failed); the view gives them and sets this back.</summary>
    [ObservableProperty] bool _passwordFocusWanted;
    /// <summary>A deleted profile whose name is taken now, being brought back under a new one.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasRestoring), nameof(RestoreText), nameof(RestoreButtonText))] BinRow? _restoring;
    [ObservableProperty] string _restoreName = "";
    /// <summary>The name found taken (said beside the new-name box).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(RestoreText))] string _restoreTaken = "";
    /// <summary>The new-name box is to get the keys.</summary>
    [ObservableProperty] bool _restoreFocusWanted;

    public bool HasSelected => Selected != null;
    public bool SelIsDefault => Selected?.Info.IsDefault ?? false;
    public bool SelInUse => Selected?.Info.Active ?? false;
    public bool SelLocked => Selected?.Locked ?? false;
    public bool CanSwitch => Selected != null && !SelInUse;
    public bool CanDelete => Selected != null && !SelIsDefault && !SelInUse;
    /// <summary>The default profile is the data Ogive always had: it is never sealed.</summary>
    public bool CanLock => Selected != null && !SelIsDefault;
    /// <summary>A locked profile's actions (switch, delete, change or take away the password) need its password.</summary>
    public bool NeedsPassword => SelLocked;
    public string SetPasswordText => SelLocked ? Loc.T("Profiles.ChangePassword") : Loc.T("Profiles.SetPassword");
    public string SelHeading => Selected == null ? "" : SelInUse ? Loc.F("Profiles.InUseHeading", Selected.Title) : Selected.Title;
    public bool HasNotice => Notice.Length > 0;
    public bool HasUnlockNote => UnlockNote.Length > 0;
    public bool HasShareWith => ShareWith != null;
    public bool NoOthers => Others.Count == 0;
    public bool HasBin => Bin.Count > 0;
    public bool HasRestoring => Restoring != null;
    public string RestoreText => Restoring != null ? Loc.F("Profiles.BringBackTaken", RestoreTaken) : "";
    public string RestoreButtonText => Restoring is { } r ? Loc.F("Profiles.BringBackOne", r.Title) : Loc.T("Profiles.BringBack");
    public bool Push { get => !Pull; set => Pull = !value; }
    public string MinLengthText => Loc.F("Privacy.Lock.MinLength", LockedFile.MinPassword);

    ShareUndo? _undo;
    string _undoFolder = "";

    public void Open()
    {
        Notice = "";
        Show(InUse());
        // A locked profile too big to seal is said, not left to look locked; so is one
        // whose seal failed for another reason
        var big = Rows.Where(r => r.NotSealed && r.Info.TooBig).Select(r => r.Title).ToList();
        var other = Rows.Where(r => r.NotSealed && !r.Info.TooBig).Select(r => r.Title).ToList();
        var notes = new List<string>();
        if (big.Count > 0) notes.Add(Loc.F("Data.Profiles.NotSealedNote0", string.Join(", ", big)));
        if (other.Count > 0) notes.Add(Loc.F("Data.Profiles.NotSealedNoteOther0", string.Join(", ", other)));
        if (notes.Count > 0) Say(string.Join(" ", notes));
        IsOpen = true;
    }

    /// <summary>At a start, opens the sheet when the start found locked profiles too big to seal (their
    /// files are open on disk), so the user is told at once; the sheet's note names them. False (nothing opened) when
    /// there are none. The shell's start calls it beside <c>AskProfileUnlock</c>.</summary>
    public bool TellNotSealed(IReadOnlyList<string>? notSealed = null)
    {
        if ((notSealed ?? ProfileSession.NotSealed).Count == 0 || IsOpen) return false;
        Open();
        return true;
    }

    /// <summary>Opens on a locked profile a start did not open (it asks for its password).</summary>
    public void OpenToUnlock(string id)
    {
        Open();
        if (Rows.FirstOrDefault(r => r.Id == id) is { } row)
        {
            Select(row);
            UnlockNote = Loc.F("Profiles.UnlockNote", row.Title);
            // The keys go to the password the note asks for; the note is read with it (the box's help text)
            // and said where it shows (a polite live line)
            PasswordFocusWanted = true;
        }
    }

    [RelayCommand]
    public void Close()
    {
        IsOpen = false;
        ClearPasswords();
        UnlockNote = "";
        Restoring = null;
        RestoreName = "";
    }

    void ClearPasswords() => Password = NewPassword = NewPasswordAgain = "";

    public void Relocalize()
    {
        if (IsOpen) Show(Selected?.Id ?? InUse());
    }

    string NameOf(ProfileInfo p) => p.IsDefault && p.Name.Length == 0 ? Loc.T("Profiles.DefaultName") : p.Name;

    void Show(string select)
    {
        var service = Service();
        string inUse = InUse();
        Rows.Clear();
        foreach (var p in service.List(inUse))
        {
            var bits = new List<string>();
            if (p.Active) bits.Add(Loc.T("Profiles.InUse"));
            if (p.IsDefault) bits.Add(Loc.T("Profiles.IsDefault"));
            // A locked profile too big to seal is open on disk; it is not called locked (nor one whose seal failed for
            // another reason)
            if (p.Locked) bits.Add(!p.NotSealed ? Loc.T("Profiles.Locked") : p.TooBig ? Loc.T("Data.Profiles.NotSealed") : Loc.T("Data.Profiles.NotSealedOther"));
            Rows.Add(new(p, NameOf(p), string.Join(" · ", bits)));
        }
        Select(Rows.FirstOrDefault(r => r.Id == select) ?? Rows.FirstOrDefault(r => r.Info.Active) ?? Rows[0]);
        string with = ShareWith?.Id ?? "";
        Others.Clear();
        foreach (var r in Rows.Where(r => !r.Info.Active && !r.Locked)) Others.Add(r);
        OnPropertyChanged(nameof(NoOthers));
        ShareWith = Others.FirstOrDefault(o => o.Id == with) ?? Others.FirstOrDefault();
        LoadShare();
        ShowBin(service);
        ProfileSession.RefreshStamp();
    }

    /// <summary>The deleted profiles still kept, with the day each goes.</summary>
    void ShowBin(ProfileService service)
    {
        Bin.Clear();
        try
        {
            foreach (var d in service.Deleted())
            {
                string on = DateTime.TryParseExact(d.On, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var day) ? day.ToString("d", Loc.Culture) : d.On;
                string until = ProfileService.KeptUntil(d.Disk).ToString("d", Loc.Culture);
                Bin.Add(new BinRow(d, Loc.F("Profiles.BinDetail", on, until)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile bin", e); }
        if (Restoring is { } r && Bin.FirstOrDefault(b => b.Id == r.Id) is { } again) Restoring = again;
        else Restoring = null;
        OnPropertyChanged(nameof(HasBin));
    }

    [RelayCommand]
    public void Select(ProfileRow? row)
    {
        if (row == null) return;
        foreach (var r in Rows) r.On = ReferenceEquals(r, row);
        Selected = row;
        Name = row.Title;
        ClearPasswords();
        UnlockNote = "";
    }

    void Say(string text) => Notice = text;

    /// <summary>A problem key said: a wrong password in the profile's words (the speaks of a file).</summary>
    static string Problem(string key) => key.Length == 0 || key == LockedFile.WrongOrDamaged ? Loc.T("Profiles.Wrong") : Loc.T(key);

    // ── making, naming, switching, deleting ──────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void MakeProfile()
    {
        string name = ProfileBook.CleanName(NewName);
        if (name.Length == 0) { Say(Loc.T("Profiles.NameNeeded")); return; }
        try
        {
            var entry = Service().Create(name, Settings(), Today());
            NewName = "";
            Show(entry.Id);
            Say(Loc.F("Profiles.Made", entry.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trouble.Log("profile make", e);
            Say(Loc.T("Profiles.Problem.Write"));
        }
    }

    [RelayCommand]
    public void Rename()
    {
        if (Selected is not { } row) return;
        string name = ProfileBook.CleanName(Name);
        if (name.Length == 0 && !row.Info.IsDefault) { Say(Loc.T("Profiles.NameNeeded")); return; }
        try
        {
            if (Service().Rename(row.Id, name)) { Show(row.Id); Say(Loc.T("Profiles.Renamed")); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile rename", e); Say(Loc.T("Profiles.Problem.Write")); }
    }

    /// <summary>Closes Ogive (asking about unsaved loads first) and starts it in the chosen profile; a locked one opens only
    /// with its password, checked before anything closes.</summary>
    [RelayCommand]
    public async Task SwitchAsync()
    {
        if (Selected is not { } row || row.Info.Active || Busy) return;
        var service = Service();
        string password = Password;
        if (row.Locked)
        {
            if (password.Length == 0) { Say(Loc.T("Profiles.PasswordNeeded")); return; }
            Busy = true;
            try
            {
                bool right = await Task.Run(() => service.CheckPassword(row.Id, password, out _));
                if (!right) { Password = ""; Say(Problem("")); PasswordFocusWanted = true; return; }
            }
            finally { Busy = false; }
        }
        if (!await Leave()) { Password = ""; return; }
        Busy = true;
        bool opened = false;
        string before = InUse();
        try
        {
            string? ticket = null;
            if (row.Locked)
            {
                string problem = "";
                opened = await Task.Run(() => service.Unseal(row.Id, password, out problem));
                if (!opened) { Say(Problem(problem)); PasswordFocusWanted = true; return; }
                ticket = service.IssueTicket(row.Id);
            }
            service.SetActive(row.Id);
            ClearPasswords();
            Restart(ticket);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Trouble.Log("profile switch", e);
            // The profile this switch opened is sealed again before anything is said, and the one in
            // use stays the next start's, so nothing of it is left plain
            if (opened) SealAgain(service, row.Id, before);
            Say(Loc.T("Profiles.Problem.Write"));
            if (row.Locked) PasswordFocusWanted = true;
        }
        finally { Busy = false; Password = ""; }
    }

    /// <summary>After a switch failed past opening a locked profile: sealed again, the profile in use
    /// chosen for the next start again.</summary>
    static void SealAgain(ProfileService service, string id, string inUse)
    {
        try { service.Seal(id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Trouble.Log("profile seal", e); }
        try { service.SetActive(inUse); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Trouble.Log("profile switch", e); }
    }

    [RelayCommand]
    public async Task DeleteAsync()
    {
        if (Selected is not { } row || !CanDelete) return;
        string password = Password;
        if (row.Locked && password.Length == 0) { Say(Loc.T("Profiles.PasswordNeeded")); return; }
        if (!await Ask(Loc.T("Profiles.DeleteTitle"), Loc.F("Profiles.DeleteKeptText", row.Title), Loc.T("Profiles.Delete"))) return;
        var service = Service();
        string problem = "";
        Busy = true;
        try
        {
            bool done = await Task.Run(() => service.Delete(row.Id, InUse(), password, out problem));
            ClearPasswords();
            if (!done) { Say(Problem(problem)); return; }
            Show(InUse());
            Say(Loc.F("Profiles.DeletedKept", row.Title));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile delete", e); Say(Loc.T("Profiles.Problem.Write")); }
        finally { Busy = false; }
    }

    /// <summary>Brings a deleted profile back with all its data (a locked one still sealed). A name another
    /// profile has now asks for a new one; nothing is overwritten.</summary>
    [RelayCommand]
    public void BringBack(BinRow? row)
    {
        if (row == null || Busy) return;
        Restoring = null;
        BringBackAs(row, null);
    }

    /// <summary>Brings back the profile whose name was taken, under the new name typed.</summary>
    [RelayCommand]
    public void BringBackRenamed()
    {
        if (Restoring is not { } row || Busy) return;
        string name = ProfileBook.CleanName(RestoreName);
        if (name.Length == 0) { Say(Loc.T("Profiles.NameNeeded")); RestoreFocusWanted = true; return; }
        BringBackAs(row, name);
    }

    void BringBackAs(BinRow row, string? name)
    {
        var service = Service();
        try
        {
            if (service.BringBack(row.Id, name, Loc.T("Profiles.DefaultName"), out string problem))
            {
                Restoring = null;
                RestoreName = "";
                Show(row.Id);
                Say(Loc.F("Profiles.BroughtBack", Selected?.Title ?? row.Title));
                return;
            }
            if (problem == "Profiles.BringBackTaken")
            {
                RestoreTaken = name ?? row.Title;
                Restoring = row;
                RestoreName = name ?? row.Title;
                // said beside the new-name box (and read with it as its help text), where the keys go
                Say("");
                RestoreFocusWanted = true;
                return;
            }
            Say(problem == "Profiles.BringBackFull" ? Loc.F(problem, ProfileBook.MaxProfiles) : Problem(problem));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile bring back", e);
            Say(Loc.T("Profiles.Problem.Write"));
        }
    }

    // ── passwords ────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public async Task SetPasswordAsync()
    {
        if (Selected is not { } row || !CanLock || Busy) return;
        string current = Password, next = NewPassword;
        if (row.Locked && current.Length == 0) { Say(Loc.T("Profiles.PasswordNeeded")); return; }
        if (next.Length < LockedFile.MinPassword) { Say(MinLengthText); return; }
        if (next != NewPasswordAgain) { Say(Loc.T("Privacy.Lock.NoMatch")); return; }
        var service = Service();
        string inUse = InUse(), problem = "";
        bool was = row.Locked;
        Busy = true;
        try
        {
            bool done = await Task.Run(() => service.SetPassword(row.Id, inUse, current, next, out problem));
            ClearPasswords();
            if (!done) { Say(Problem(problem)); return; }
            Show(row.Id);
            Say(was ? Loc.T("Profiles.PasswordChanged") : row.Info.Active ? Loc.T("Profiles.PasswordSetInUse") : Loc.T("Profiles.PasswordSet"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile password", e); Say(Loc.T("Profiles.Problem.Write")); }
        finally { Busy = false; }
    }

    [RelayCommand]
    public async Task RemovePasswordAsync()
    {
        if (Selected is not { Locked: true } row || Busy) return;
        string current = Password;
        if (current.Length == 0) { Say(Loc.T("Profiles.PasswordNeeded")); return; }
        var service = Service();
        string problem = "";
        Busy = true;
        try
        {
            bool done = await Task.Run(() => service.RemovePassword(row.Id, current, out problem));
            ClearPasswords();
            if (!done) { Say(Problem(problem)); return; }
            Show(row.Id);
            Say(Loc.T("Profiles.PasswordRemoved"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile password", e); Say(Loc.T("Profiles.Problem.Write")); }
        finally { Busy = false; }
    }

    // ── copying between profiles ─────────────────────────────────────────────────────────────────────────────

    [RelayCommand] void PullFrom() => Pull = true;
    [RelayCommand] void PushTo() => Pull = false;

    partial void OnShareWithChanged(ProfileRow? value) => LoadShare();
    partial void OnPullChanged(bool value) => LoadShare();

    static string KindName(ShareKind k) => Loc.T(k switch
    {
        ShareKind.Load => "Profiles.Kind.Load",
        ShareKind.Rifle => "Profiles.Kind.Rifle",
        ShareKind.Lot => "Profiles.Kind.Lot",
        _ => "Profiles.Kind.Checklist",
    });

    (string Folder, string Loads) Place(string id) => (Service().FolderOf(id), LoadsOf(id));

    /// <summary>The things the copy's source has: the other profile's when pulling, this one's when pushing.</summary>
    void LoadShare()
    {
        foreach (var r in ShareItems) r.PropertyChanged -= Ticked;
        ShareItems.Clear();
        if (ShareWith is { } with && !with.Locked)
        {
            var (folder, loads) = Place(Pull ? with.Id : InUse());
            foreach (var item in ProfileShare.Items(folder, loads))
            {
                var row = new ShareRow(item, KindName(item.Kind));
                row.PropertyChanged += Ticked;
                ShareItems.Add(row);
            }
        }
        Count();
    }

    void Ticked(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShareRow.Chosen)) Count();
    }

    void Count() => ChosenText = Loc.F("Profiles.ChosenCount", ShareItems.Count(r => r.Chosen));

    [RelayCommand]
    public void ChooseAll()
    {
        bool all = ShareItems.Any(r => !r.Chosen);
        foreach (var r in ShareItems) r.Chosen = all;
    }

    [RelayCommand]
    public async Task CopyAsync()
    {
        if (ShareWith is not { Locked: false } with || Busy) return;
        var chosen = ShareItems.Where(r => r.Chosen).Select(r => r.Item).ToList();
        if (chosen.Count == 0) { ShareText = Loc.T("Profiles.NothingChosen"); return; }
        string here = InUse();
        var (fromFolder, fromLoads) = Place(Pull ? with.Id : here);
        var (toFolder, toLoads) = Place(Pull ? here : with.Id);
        Busy = true;
        try
        {
            var result = await Task.Run(() => ProfileShare.Copy(fromFolder, fromLoads, toFolder, toLoads, chosen));
            _undo = result.Undo;
            _undoFolder = toFolder;
            CanUndoCopy = true;
            ShareText = result.Skipped > 0 ? Loc.F("Profiles.CopiedSkipped", result.Copied, result.Skipped) : Loc.F("Profiles.Copied", result.Copied);
            foreach (var r in ShareItems) r.Chosen = false;
            if (Pull) CopiedIn?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Trouble.Log("profile copy", e);
            ShareText = Loc.T("Profiles.Problem.Copy");
        }
        finally { Busy = false; }
    }

    /// <summary>Takes the last copy back, as one step: the other profile's files as they were (a load changed since is kept).</summary>
    [RelayCommand]
    public void UndoCopy()
    {
        if (_undo is not { } undo) return;
        _undo = null;
        CanUndoCopy = false;
        bool here = ProfileShare.SameFolder(_undoFolder, Service().FolderOf(InUse()));
        ShareText = undo.Run(out _) ? Loc.T("Profiles.CopyUndone") : Loc.T("Profiles.Problem.Copy");
        if (here) CopiedIn?.Invoke();
        LoadShare();
    }
}
