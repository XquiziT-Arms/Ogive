using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>What the Mac and Linux builds' review found the shell must say or guard.
/// <list type="bullet">
/// <item>S2: macOS running Ogive from App Translocation's hidden read-only copy (or a read-only volume) is said at start,
/// with what to do; a setting that could not be written, or a loads folder that could not be read, is said once.</item>
/// <item>S3: one press of a shortcut runs its command once, though the Mac's menu (its key equivalent) and the window
/// both get it.</item>
/// </list></summary>
public sealed partial class ShellViewModel
{
    // ── S2: the hidden copy, the settings that were not written ──────────────────────────────────────────────────

    /// <summary>At start: when macOS runs this copy where it cannot keep its Loads folder or find the READ ME beside it
    /// (<see cref="Platform.MacPlace.Hidden"/>), the person is told to move Ogive.app and open it again.</summary>
    public void TellHiddenCopy(bool hidden)
    {
        if (hidden) SayProblem(Loc.T("Mac.Translocated"));
    }

    bool _prefsNotSavedSaid;

    void WatchPrefsSaves()
    {
        Prefs.SaveFailed += PrefsNotSaved;
        Library.FolderUnread = LoadsUnread;
    }

    bool _loadsUnreadSaid;

    /// <summary>The loads folder is there but could not be read (Library, Find, Insights): said once a run, so an empty
    /// list is never silent about why. From any thread.</summary>
    internal void LoadsUnread(Exception e)
    {
        if (_loadsUnreadSaid || _disposed) return;
        _loadsUnreadSaid = true;
        Post(() => { if (!_disposed) SayProblem(Loc.F("Shell.LoadsFolderUnread0", Trouble.Reason(e)), e); });
    }

    /// <summary>The settings could not be written: said once a run (a toggle saves on every click; one notice is enough
    /// to know nothing is being kept), on the UI thread.</summary>
    void PrefsNotSaved(Exception e)
    {
        if (_prefsNotSavedSaid || _disposed) return;
        _prefsNotSavedSaid = true;
        Post(() => { if (!_disposed) SayProblem(Loc.F("Shell.SettingsNotSaved0", Trouble.Reason(e)), e); });
    }

    // ── S3: one press, one run ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>How close together the window's key press and the Mac menu's key equivalent of the same press come (they
    /// arrive in the same turn of the run loop; a person cannot press, release and press again this fast).</summary>
    internal const int SamePressMs = 350;

    /// <summary>The clock <see cref="RunPressed"/> reads (milliseconds); tests set it.</summary>
    internal Func<long> PressClock { get; set; } = () => Environment.TickCount64;

    (string Id, bool FromMenu, long At)? _lastPress;

    /// <summary>Runs the command of a shortcut, from the window's key press or from the Mac's app menu (a click, or the
    /// menu's key equivalent), the way the window always ran it (<see cref="RunKey"/>, or the registry's line for the
    /// pickers). When the other of the two ran the same command within <see cref="SamePressMs"/>, this is the same press
    /// arriving twice: it does nothing and counts as handled, so ⌘, opens Make it yours once instead of opening and
    /// closing it. False when the command does nothing here (the key is then not taken).</summary>
    public bool RunPressed(string id, bool fromMenu)
    {
        long now = PressClock();
        if (_lastPress is { } last && last.Id == id && last.FromMenu != fromMenu && now - last.At is >= 0 and < SamePressMs)
        {
            _lastPress = null;
            return true;
        }
        bool ran = KeyMap.FromRegistry(id) ? RunCommand(id) : RunKey(id);
        _lastPress = ran ? (id, fromMenu, now) : null;
        return ran;
    }
}
