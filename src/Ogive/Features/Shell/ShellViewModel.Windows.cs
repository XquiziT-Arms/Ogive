using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>Following the system's theme, and the hooks the taskbar's jump list hangs on. Kept
/// apart from the shell's main file, which only calls these.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Set while the system's light or dark is put in <see cref="Dark"/>: the setting stays "system".</summary>
    bool _followed;

    /// <summary>The recent loads changed (a load was saved or opened): the jump list is made again.</summary>
    public event Action? RecentChanged;

    /// <summary>The user changed the theme setting (dark, light or following the system): the look is worked out again.</summary>
    public event Action? ThemeSettingChanged;

    /// <summary>Ogive follows the system's light or dark and its accent colour, as they change.</summary>
    public bool FollowSystemTheme
    {
        get => Prefs.Theme == SystemLook.Follow;
        set
        {
            if (value == FollowSystemTheme) return;
            Prefs.Theme = value ? SystemLook.Follow : Dark ? "dark" : "light";
            Prefs.Save();
            OnPropertyChanged();
            ThemeSettingChanged?.Invoke();
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ToggleFollowSystemTheme()
    {
        FollowSystemTheme = !FollowSystemTheme;
        Say(FollowSystemTheme ? Loc.T("Win.Theme.FollowingNow") : Loc.T("Win.Theme.OwnNow"));
    }

    /// <summary>The system's light or dark, put in <see cref="Dark"/> while following it; the setting stays "system".
    /// A switch of the theme by the user (the button, the key, the search box) ends the following.</summary>
    public void FollowedDark(bool dark)
    {
        if (!FollowSystemTheme || Dark == dark) return;
        _followed = true;
        try { Dark = dark; }
        finally { _followed = false; }
    }

    /// <summary>The search box's action: follow the system's theme, or stop following it.</summary>
    IEnumerable<PaletteItem> WindowsActions(string g)
    {
        yield return FollowSystemTheme
            ? new("swap", Loc.T("Win.Theme.StopFollowing"), Loc.T("Win.Theme.StopFollowingDetail"), "", g, ToggleFollowSystemTheme)
            : new("swap", Loc.T("Win.Theme.Follow"), Loc.T("Win.Theme.FollowDetail"), "", g, ToggleFollowSystemTheme);
    }
}
