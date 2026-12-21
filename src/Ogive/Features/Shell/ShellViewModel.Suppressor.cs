using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Suppressor sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="SuppressorActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Suppressor.SuppressorViewModel Suppressor { get; } = new();

    /// <summary>Opens Suppressor: the user's cans, their logs and reminders, and the open load's strings and groups tagged
    /// can on or off. The side file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenSuppressor()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Suppressor.Say = Say;
        Suppressor.SayProblem = (text, e) => SayProblem(text, e);
        Suppressor.CurrentLoad = () => Session;
        Suppressor.Open(Units);
    }

    /// <summary>The search box's actions for it: open Suppressor, and a new suppressor.</summary>
    IEnumerable<PaletteItem> SuppressorActions(string g)
    {
        yield return new("barrel", Loc.T("Suppressor.Title"), Loc.T("Suppressor.Detail"), "", g, OpenSuppressor);
        yield return new("plus", Loc.T("Suppressor.NewCanAction"), Loc.T("Suppressor.NewCanDetail"), "", g, () =>
        {
            OpenSuppressor();
            if (Suppressor.IsOpen && Suppressor.CanEdit) Suppressor.NewCan();
        });
    }
}
