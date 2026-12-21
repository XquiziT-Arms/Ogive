using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Handguns sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="HandgunsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Handguns.HandgunsViewModel Handguns { get; } = new();

    /// <summary>Opens Handguns: the open load's power factor against the user's threshold, its model estimate at the coldest
    /// temperature, its crimp log, and the user's handguns with their plunk tests and feed notes. The side file is read the
    /// first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenHandguns()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Handguns.Say = Say;
        Handguns.SayProblem = (text, e) => SayProblem(text, e);
        Handguns.CurrentLoad = () => Session;
        Handguns.Open(Units);
    }

    /// <summary>The search box's action for it: open Handguns (with or without a load open: the guns and their logs are kept
    /// apart from any load).</summary>
    IEnumerable<PaletteItem> HandgunsActions(string g)
    {
        yield return new("target", Loc.T("Handguns.Title"), Loc.T("Handguns.Detail"), "", g, OpenHandguns);
    }
}
