using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Privacy;

namespace Ogive.Features.YourData;

/// <summary>The Your data sheet's privacy choices.
/// <list type="bullet">
/// <item>A bundle may be made for sharing (<see cref="ShareFilter"/>): serial numbers, names, notes and places are left out
/// unless ticked. Its photos lose their GPS position and camera details whether or not (<see cref="PhotoPrivacy"/>).</item>
/// <item>A bundle, and a backup made by hand, may be locked with a password (<see cref="LockedFile"/>). Opening one asks for
/// it (<see cref="AskPassword"/>). The password is kept nowhere: a lost password means a lost file.</item>
/// </list></summary>
public sealed partial class YourDataViewModel
{
    // ── a bundle made for sharing ────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty] bool _forSharing;
    [ObservableProperty] bool _keepSerials;
    [ObservableProperty] bool _keepNames;
    [ObservableProperty] bool _keepNotes;
    [ObservableProperty] bool _keepPlaces;

    /// <summary>What the next bundle keeps; null when it is not made for sharing (only the photos' details go).</summary>
    public ShareKeep? ShareChoice => ForSharing ? new(KeepSerials, KeepNames, KeepNotes, KeepPlaces) : null;

    // ── locking with a password ──────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty, NotifyPropertyChangedFor(nameof(BundleLockNote), nameof(HasBundleLockNote))] bool _lockBundle;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BundleLockNote), nameof(HasBundleLockNote))] string _bundlePassword = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BundleLockNote), nameof(HasBundleLockNote))] string _bundlePasswordAgain = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BackupLockNote), nameof(HasBackupLockNote))] bool _lockBackup;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BackupLockNote), nameof(HasBackupLockNote))] string _backupPassword = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BackupLockNote), nameof(HasBackupLockNote))] string _backupPasswordAgain = "";

    /// <summary>Why the typed password cannot be used yet ("" when it can, or when the file is not to be locked).</summary>
    public string BundleLockNote => PasswordNote(LockBundle, BundlePassword, BundlePasswordAgain);
    public bool HasBundleLockNote => BundleLockNote.Length > 0;
    public string BackupLockNote => PasswordNote(LockBackup, BackupPassword, BackupPasswordAgain);
    public bool HasBackupLockNote => BackupLockNote.Length > 0;
    /// <summary>Said under every password box, plainly.</summary>
    public string LostPasswordText => Loc.T("Privacy.Lock.Lost");
    public string PasswordLengthText => Loc.F("Privacy.Lock.MinLength", LockedFile.MinPassword.ToString(Loc.Culture));

    static string PasswordNote(bool on, string password, string again)
    {
        if (!on) return "";
        if (!LockedFile.Supported) return Loc.T(LockedFile.NoAes);
        if (password.Length < LockedFile.MinPassword) return Loc.F("Privacy.Lock.MinLength", LockedFile.MinPassword.ToString(Loc.Culture));
        if (password != again) return Loc.T("Privacy.Lock.NoMatch");
        return "";
    }

    /// <summary>The password a new bundle is locked with: null when it is not to be locked; false when the boxes are not
    /// ready (said, and nothing is written).</summary>
    bool BundlePasswordNow(out string? password)
    {
        password = LockBundle ? BundlePassword : null;
        if (!HasBundleLockNote) return true;
        SayProblem?.Invoke(BundleLockNote, null);
        return false;
    }

    bool BackupPasswordNow(out string? password)
    {
        password = LockBackup ? BackupPassword : null;
        if (!HasBackupLockNote) return true;
        SayProblem?.Invoke(BackupLockNote, null);
        return false;
    }

    /// <summary>Forgets the typed passwords (after a file was locked, and when the sheet closes).</summary>
    void ForgetPasswords()
    {
        BundlePassword = BundlePasswordAgain = BackupPassword = BackupPasswordAgain = "";
        AskText = "";
    }

    // ── asking for the password of a locked file ─────────────────────────────────────────────────────────────────

    /// <summary>Asks for the password of a locked file (its name); null when the user goes back. Null here: the sheet's own
    /// box asks (tests and the screenshots set it).</summary>
    public Func<string, Task<string?>>? AskPassword { get; set; }

    [ObservableProperty] bool _askOpen;
    [ObservableProperty] string _askTitle = "";
    [ObservableProperty] string _askText = "";
    TaskCompletionSource<string?>? _ask;

    Task<string?> Ask(string file) => AskPassword != null ? AskPassword(file) : AskInline(file);

    async Task<string?> AskInline(string file)
    {
        _ask?.TrySetResult(null);
        var ask = _ask = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        AskTitle = Loc.F("Privacy.Lock.AskTitle0", file);
        AskText = "";
        AskOpen = true;
        try { return await ask.Task; }
        finally
        {
            if (ReferenceEquals(_ask, ask)) { _ask = null; AskOpen = false; AskText = ""; }
        }
    }

    [RelayCommand]
    public void AskDone()
    {
        if (AskText.Length == 0) return;
        _ask?.TrySetResult(AskText);
    }

    [RelayCommand]
    public void AskBack() => _ask?.TrySetResult(null);

    partial void OnIsOpenChanged(bool value)
    {
        if (value) return;
        _ask?.TrySetResult(null);
        ForgetPasswords();
    }
}
