using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The privacy page's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="PrivacyActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Privacy.PrivacyViewModel Privacy { get; } = new();

    /// <summary>Opens the privacy page: what Ogive keeps and where, what comes in and goes out, and no network.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenPrivacy()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Privacy.Open();
    }

    /// <summary>The search box's action for it.</summary>
    IEnumerable<PaletteItem> PrivacyActions(string g)
    {
        yield return new("lock", Loc.T("Privacy.Title"), Loc.T("Privacy.Detail"), "", g, OpenPrivacy);
    }
}
