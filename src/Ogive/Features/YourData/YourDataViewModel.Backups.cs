using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

/// <summary>A backup, as the list shows it (newest first).</summary>
public sealed record BackupRow(BackupInfo Info, string When, string Size)
{
    /// <summary>Locked with a password: restoring it asks for the password.</summary>
    public bool Locked { get; init; }
    public string Spoken => Locked ? $"{When}, {Size}, {Loc.T("Privacy.Lock.Locked")}" : $"{When}, {Size}";
    public string LockedTip => Loc.T("Privacy.Lock.Locked");
    /// <summary>The row's Restore says which backup it brings back.</summary>
    public string RestoreName => Loc.F("YourData.Backup.RestoreSpoken0", When);
}

public sealed partial class YourDataViewModel
{
    public ObservableCollection<BackupRow> BackupRows { get; } = [];

    string _storedKeep = "";
    bool _showingBackups;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(KeepBad), nameof(HasDraft))] string _keepText = "";
    [ObservableProperty] bool _autoBackup = true;
    [ObservableProperty] string _backupFolder = "";

    public bool HasBackups => BackupRows.Count > 0;
    public bool KeepBad => ReadKeep(KeepText) == null;
    public bool CanEditBackups => !Prefs.ReadOnly && !Busy;
    public string KeepRange => Loc.F("YourData.Backup.KeepRange", Backups.MinKeep.ToString(Loc.Culture), Backups.MaxKeep.ToString(Loc.Culture));

    static int? ReadKeep(string text) =>
        int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, Loc.Culture, out int n) && n >= Backups.MinKeep && n <= Backups.MaxKeep ? n : null;

    void ShowBackups()
    {
        _showingBackups = true;
        try
        {
            var p = Prefs.Data;
            AutoBackup = p.AutoBackup;
            _storedKeep = p.KeepBackups.ToString(Loc.Culture);
            KeepText = _storedKeep;
            BackupFolder = Backups.Folder(StoreNow);
            BackupRows.Clear();
            foreach (var b in Backups.List(StoreNow))
                BackupRows.Add(new(b, WhenText(b.Made.ToUniversalTime()), SizeText(b.Bytes)) { Locked = Core.Privacy.LockedFile.IsLocked(b.Path) });
            OnPropertyChanged(nameof(HasBackups));
            OnPropertyChanged(nameof(CanEditBackups));
            OnPropertyChanged(nameof(KeepRange));
            OnPropertyChanged(nameof(HasDraft));
        }
        finally { _showingBackups = false; }
    }

    partial void OnAutoBackupChanged(bool value)
    {
        if (_showingBackups || !IsOpen || Prefs.Data.AutoBackup == value) return;
        if (!Prefs.Change(f => f.AutoBackup = value, out var problem))
        {
            SayProblem?.Invoke(Loc.T("YourData.Backup.NotWritten"), problem);
            ShowBackups();
        }
    }

    /// <summary>Writes the keep-count box when it was changed (the oldest backups beyond it go at once). False when it does
    /// not read (it stays as typed and marked) or the write failed.</summary>
    public bool CommitKeep()
    {
        if (KeepText == _storedKeep) return true;
        if (Prefs.ReadOnly) { KeepText = _storedKeep; return true; }
        if (ReadKeep(KeepText) is not { } keep) return false;
        if (!Prefs.Change(f => f.KeepBackups = keep, out var problem))
        {
            SayProblem?.Invoke(Loc.T("YourData.Backup.NotWritten"), problem);
            return false;
        }
        _storedKeep = KeepText = keep.ToString(Loc.Culture);
        Backups.Prune(StoreNow, keep);
        if (IsOpen && Tab == BackupsTab) ShowBackups();
        OnPropertyChanged(nameof(HasDraft));
        return true;
    }

    /// <summary>Makes a backup of the side files now (the oldest beyond the keep-count go).</summary>
    [RelayCommand]
    public async Task BackUpNow()
    {
        if (Busy) return;
        CommitKeep();
        if (!BackupPasswordNow(out string? password)) return;
        var store = StoreNow;
        int keep = Prefs.Data.KeepBackups;
        Busy = true;
        try
        {
            var made = (string?)await FileWork(() =>
            {
                string? m = Backups.Make(store, null, password);
                if (m != null) Backups.Prune(store, keep);
                return m;
            });
            if (made != null && password != null) BackupPassword = BackupPasswordAgain = "";
            Say?.Invoke(made == null ? Loc.T("YourData.Backup.Nothing") : Loc.T(password != null ? "Privacy.Backup.MadeLocked" : "YourData.Backup.Made"));
        }
        catch (Exception e) when (Trouble.IsFileProblem(e))
        {
            Trouble.Log("back up", e);
            SayProblem?.Invoke(Loc.F("YourData.Backup.NotMade0", Trouble.Reason(e)), e);
        }
        finally { Busy = false; if (IsOpen && Tab == BackupsTab) ShowBackups(); }
    }

    /// <summary>Puts the side files back as a backup holds them, after asking; a backup of how they are now is made first.</summary>
    [RelayCommand]
    public async Task RestoreBackup(BackupRow? row)
    {
        if (row == null || Busy) return;
        string answer = await Confirm(Loc.T("YourData.Backup.RestoreTitle"), Loc.F("YourData.Backup.RestoreText", row.When),
            Loc.T("YourData.Backup.RestoreButton"), "", null, false);
        if (answer != "primary" || !IsOpen) return;
        string? password = null;
        if (Core.Privacy.LockedFile.IsLocked(row.Info.Path))
        {
            password = await Ask(Path.GetFileName(row.Info.Path));   // A locked backup
            if (password == null || !IsOpen) return;
        }
        var store = StoreNow;
        Busy = true;
        try
        {
            string problem = "";
            await KeepsDone();
            var result = (RestoreResult?)await FileWork(() => { lock (_historyGate) return Backups.Restore(store, row.Info.Path, out problem, null, password); });   // not while a keep writes
            if (result == null) SayProblem?.Invoke(Loc.T(problem.Length > 0 ? problem : "YourData.Backup.Damaged"), null);
            else if (result.Before != null) Say?.Invoke(Loc.F("YourData.Backup.RestoredBefore01", row.When, Path.GetFileName(result.Before)));
            else Say?.Invoke(Loc.F("YourData.Backup.Restored0", row.When));
        }
        catch (Exception e) when (Trouble.IsFileProblem(e))
        {
            Trouble.Log("restore a backup", e);
            SayProblem?.Invoke(Loc.F("YourData.Backup.NotRestored0", Trouble.Reason(e)), e);
        }
        finally { Busy = false; if (IsOpen) ShowTab(); }
    }

    [RelayCommand]
    public void ShowBackupFolder()
    {
        var folder = Backups.Folder(StoreNow);
        Directory.CreateDirectory(folder);
        Reveal.InFolder(BackupRows.FirstOrDefault()?.Info.Path ?? folder);
    }

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditBackups));
        CanExport = CurrentLoad()?.Path is { Length: > 0 } && !value;
    }
}
