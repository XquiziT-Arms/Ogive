using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

/// <summary>The Your data sheet's Open data region. Everything Ogive keeps goes out to one plain
/// folder (<see cref="OpenData"/>: JSON byte for byte, CSV tables, the loads, photos and PDFs, the format docs) and comes
/// back from one; the region also says what happens to the data if Ogive stops. Nothing leaves the computer.</summary>
public sealed partial class YourDataViewModel
{
    public const string OpenTab = "open";

    /// <summary>The Loads folder (null: none; the shell gives it).</summary>
    public Func<string?> LoadsFolder { get; set; } = () => null;
    /// <summary>GMP's user tables folder (null: none).</summary>
    public Func<string?> UserDbFolder { get; set; } = () => null;
    /// <summary>Ogive's settings file (null: none).</summary>
    public Func<string?> PrefsFile { get; set; } = () => null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOpenNote))] string _openNote = "";
    public bool HasOpenNote => OpenNote.Length > 0;
    public bool IsOpenDataTab => Tab == OpenTab;

    OpenDataPlaces Places() => new(StoreNow, PrefsFile(), LoadsFolder(), UserDbFolder());

    /// <summary>When a folder was made, as the user reads dates ("" when the manifest's date does not read).</summary>
    static string MadeText(string made) =>
        DateTimeOffset.TryParse(made, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d)
            ? d.ToString("g", Loc.Culture) : "";

    void ShowOpenData() => OnPropertyChanged(nameof(DataFolder));

    /// <summary>Writes everything to a new folder inside the one picked.</summary>
    [RelayCommand]
    public async Task ExportEverything()
    {
        if (Busy) return;
        CommitKeep();
        string? parent = await PickFolder(Loc.T("YourData.Open.PickExport"));
        if (parent == null || !IsOpen) return;
        var places = Places();
        Busy = true;
        try
        {
            var made = (OpenDataExported?)await FileWork(() => OpenData.Export(places, parent, null, CrashLog.Version()));
            if (made == null) return;
            OpenNote = Loc.F("YourData.Open.Exported012", Path.GetFileName(made.Folder), made.Files.ToString(Loc.Culture), SizeText(made.Bytes));
            Say?.Invoke(OpenNote);
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            Trouble.Log("export everything", e);
            OpenNote = Loc.F("YourData.Open.NotExported0", Trouble.Reason(e));
            SayProblem?.Invoke(OpenNote, e);
        }
        finally { Busy = false; }
    }

    /// <summary>Brings an exported folder back after saying what it holds and asking: the side files as a restore writes
    /// them (a backup first), loads, kept versions, journals and GMP's user tables only added.</summary>
    [RelayCommand]
    public async Task ImportFolder()
    {
        if (Busy) return;
        CommitKeep();
        string? folder = await PickFolder(Loc.T("YourData.Open.PickImport"));
        if (folder == null || !IsOpen) return;
        var places = Places();
        Busy = true;
        try
        {
            string problem = "";
            OpenDataChecked? c;
            try { c = (OpenDataChecked?)await FileWork(() => OpenData.Check(folder, out problem)); }
            catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("check an open-data folder", e); c = null; problem = "YourData.Open.Unreadable"; }
            if (c == null)
            {
                OpenNote = Loc.T(problem.Length > 0 ? problem : "YourData.Open.Damaged");
                SayProblem?.Invoke(OpenNote, null);
                return;
            }
            if (!IsOpen) return;
            Busy = false;
            string answer = await Confirm(Loc.T("YourData.Open.ImportTitle"),
                Loc.F("YourData.Open.ImportText01234", MadeText(c.Manifest.Made), c.SideFiles.Count.ToString(Loc.Culture), c.Loads.ToString(Loc.Culture),
                    c.HistoryCopies.ToString(Loc.Culture), (c.UserDatabase + c.Journals).ToString(Loc.Culture)),
                Loc.T("YourData.Open.ImportButton"), "", null, false);
            if (answer != "primary" || !IsOpen || Busy) return;
            Busy = true;
            var done = (OpenDataImported?)await FileWork(() => OpenData.Import(places, c));
            if (done == null) return;
            OpenNote = Loc.F("YourData.Open.Imported0123", done.SideFiles.Count.ToString(Loc.Culture),
                (done.LoadsAdded + done.LoadsKeptBoth).ToString(Loc.Culture), done.HistoryAdded.ToString(Loc.Culture),
                (done.UserDbAdded + done.JournalsAdded).ToString(Loc.Culture));
            if (done.Before != null) OpenNote += " " + Loc.F("YourData.Open.Before0", Path.GetFileName(done.Before));
            Say?.Invoke(OpenNote);
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            Trouble.Log("import an open-data folder", e);
            OpenNote = Loc.F("YourData.Open.NotImported0", Trouble.Reason(e));
            SayProblem?.Invoke(OpenNote, e);
        }
        finally { Busy = false; if (IsOpen) ShowTab(); }
    }
}
