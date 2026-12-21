using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The update check. Ogive reads one small file on its
/// GitHub page (<see cref="UpdateLinks.File"/>) and sends nothing about the person or their loads. There is no in-place
/// updater: Download opens the releases page in the browser.
/// <list type="bullet">
/// <item>At the start, once the window is quiet (no question, sheet or tour, the first-run tour seen), Ogive asks once
/// whether to check when it starts. With the check on, it checks at most once a day, in the background; a newer version
/// is shown once in the update pop-up, and a check that fails says nothing.</item>
/// <item>"Check for updates" (About, the help, the search box) checks now and always answers: the pop-up, "You have the
/// newest version", or a question that offers the releases page.</item>
/// </list>
/// The network code is in <see cref="UpdateInfo"/> only; the shell reads through <see cref="FetchUpdate"/>, which the
/// tests replace.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The check every new shell uses. The tests set it to one that fails (TestHome), so no test goes online.</summary>
    internal static Func<CancellationToken, Task<UpdateInfo>> DefaultFetchUpdate = UpdateLinks.Fetch;

    /// <summary>This shell's check; tests give each shell its own.</summary>
    internal Func<CancellationToken, Task<UpdateInfo>> FetchUpdate { get; set; } = DefaultFetchUpdate;
    /// <summary>The time now in Unix seconds (tests set it).</summary>
    internal Func<long> UpdateNow { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Opens a web page in the browser (tests set it so nothing is launched).</summary>
    internal Func<string, bool> OpenWeb { get; set; } = EntryLink.Open;
    /// <summary>The version running, compared with the file's (tests set it).</summary>
    internal string UpdateCurrent { get; set; } = Version;

    /// <summary>The update pop-up is open.</summary>
    [ObservableProperty] bool _updateOpen;
    /// <summary>"Ogive 13.22.0 is out".</summary>
    [ObservableProperty] string _updateTitle = "";
    /// <summary>"You have 13.21.0."</summary>
    [ObservableProperty] string _updateYouHave = "";
    /// <summary>The new version's notes, as the file gives them.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UpdateHasNotes))] string _updateNotes = "";
    public bool UpdateHasNotes => UpdateNotes.Length > 0;
    /// <summary>A check by hand is under way (its button waits).</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))] bool _updateChecking;

    /// <summary>Check for a new version when Ogive starts. Turning it either way also answers the start's question.</summary>
    public bool UpdateAuto
    {
        get => Prefs.UpdateAuto;
        set
        {
            if (Prefs.UpdateAuto == value && Prefs.UpdateAsked) return;
            Prefs.UpdateAuto = value;
            Prefs.UpdateAsked = true;
            Prefs.Save();
            OnPropertyChanged();
        }
    }
    [RelayCommand] public void ToggleUpdateAuto() => UpdateAuto = !UpdateAuto;

    /// <summary>Shows the pop-up for <paramref name="info"/> and remembers it was shown.</summary>
    void ShowUpdate(UpdateInfo info)
    {
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Palette.Close();
        UpdateTitle = Loc.F("Update.Title0", info.Version);
        UpdateYouHave = Loc.F("Update.YouHave0", UpdateCurrent);
        UpdateNotes = info.Text;
        UpdateOpen = true;
        if (Prefs.UpdateShownVersion != info.Version) { Prefs.UpdateShownVersion = info.Version; Prefs.Save(); }
    }

    [RelayCommand] public void CloseUpdate() => UpdateOpen = false;

    /// <summary>Download: the releases page in the browser. Ogive itself downloads nothing.</summary>
    [RelayCommand]
    public void DownloadUpdate()
    {
        UpdateOpen = false;
        OpenReleases();
    }

    void OpenReleases()
    {
        if (!OpenWeb(UpdateLinks.Releases)) SayProblem(Loc.F("Update.NoBrowser0", UpdateLinks.Releases));
    }

    void NoteCheck()
    {
        Prefs.UpdateLastCheck = UpdateNow();
        Prefs.Save();
    }

    bool CanCheckForUpdates() => !UpdateChecking;

    /// <summary>"Check for updates": checks now and always says what it found.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    public async Task CheckForUpdatesAsync()
    {
        if (UpdateChecking) return;
        UpdateChecking = true;
        Say(Loc.T("Update.Checking"));
        UpdateInfo info;
        try
        {
            try { info = await FetchUpdate(CancellationToken.None); }
            finally { NoteCheck(); }
        }
        catch (Exception e)
        {
            Trouble.Log("The update check failed", e);
            UpdateChecking = false;
            if (await ConfirmAsync(Loc.T("Update.FailedTitle"), Loc.T("Update.FailedText"), Loc.T("Update.OpenReleases"), "", Loc.T("About.Close")) == "primary")
                OpenReleases();
            return;
        }
        UpdateChecking = false;
        if (UpdateInfo.IsNewer(info.Version, UpdateCurrent)) ShowUpdate(info);
        else Say(Loc.F("Update.Newest0", UpdateCurrent));
    }

    // ── at the start ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>False in the tests (TestHome): a test's window never asks the start's question by itself; the start's
    /// steps are tested through <see cref="UpdateStartStepAsync"/>.</summary>
    internal static bool StartTimerOn = true;

    DispatcherTimer? _updateTimer;
    bool _updateStartDone, _updateStartBusy;
    UpdateInfo? _updateWaiting;

    /// <summary>Nothing else is on screen or waiting: no question, notice, sheet, palette or tour, and the first-run tour
    /// has been seen. The start's question and pop-up come only then.</summary>
    internal bool UpdateQuiet => !AnyOverlay && !UpdateOpen && !UpdateChecking && Prefs.TourDone && !_tourAfterNotice && _notices.Count == 0;

    /// <summary>The app's start (never a test's): tries <see cref="UpdateStartStepAsync"/> every few seconds until it
    /// has nothing left to do. Never blocks the window.</summary>
    public void StartUpdateCheck()
    {
        if (!StartTimerOn || _updateTimer != null || _disposed) return;
        _updateTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _updateTimer.Tick += UpdateTick;
        _updateTimer.Start();
    }

    async void UpdateTick(object? sender, EventArgs e)
    {
        if (_updateStartBusy) return;
        _updateStartBusy = true;
        try { if (await UpdateStartStepAsync()) StopUpdateTimer(); }
        catch (Exception x) { Trouble.Log("The update check at the start failed", x); StopUpdateTimer(); }   // never a problem box
        finally { _updateStartBusy = false; }
    }

    void StopUpdateTimer()
    {
        if (_updateTimer == null) return;
        _updateTimer.Stop();
        _updateTimer.Tick -= UpdateTick;
    }

    /// <summary>One step of the start's check. True when this start has nothing more to do; false: try again later
    /// (the window is not quiet yet). Asks the once-only question, then, with the check on and due, checks in the
    /// background; a failed check says nothing, and a newer version not shown before waits for a quiet window.</summary>
    internal async Task<bool> UpdateStartStepAsync()
    {
        if (_updateStartDone) return true;
        if (_updateWaiting is { } waiting)
        {
            if (!UpdateQuiet) return false;
            _updateWaiting = null;
            _updateStartDone = true;
            ShowUpdate(waiting);
            return true;
        }
        if (!Prefs.UpdateAsked)
        {
            if (!UpdateQuiet) return false;
            string answer = await ConfirmAsync(Loc.T("Update.AskTitle"), Loc.T("Update.AskText"), Loc.T("Update.Yes"), "", Loc.T("Update.No"));
            UpdateAuto = answer == "primary";   // No and Esc are both no; About turns it on later
        }
        if (!Prefs.UpdateAuto || !UpdateInfo.IsDue(Prefs.UpdateLastCheck, UpdateNow())) { _updateStartDone = true; return true; }
        UpdateInfo? found = null;
        try { found = await FetchUpdate(CancellationToken.None); }
        catch (Exception e) { Trouble.Log("The update check at the start failed", e); }   // said nowhere: the start stays calm
        NoteCheck();
        if (found == null || !UpdateInfo.IsNewer(found.Version, UpdateCurrent) || found.Version == Prefs.UpdateShownVersion)
        {
            _updateStartDone = true;
            return true;
        }
        _updateWaiting = found;
        return await UpdateStartStepAsync();
    }
}
