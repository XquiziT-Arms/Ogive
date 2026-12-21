using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Bullets sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="BulletsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Bullets.BulletsViewModel Bullets { get; } = new();

    /// <summary>Opens Bullets: the bullet lots, the open load's seating lengths and the jump planner. The side file is read
    /// the first time (and only then); the distance to the lands comes from the Rifles sheet's own book.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBullets()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Bullets.Say = Say;
        Bullets.SayProblem = (text, e) => SayProblem(text, e);
        Bullets.CurrentLoad = () => Session;
        Bullets.RiflesData = () =>
        {
            // the barrel log, through the Rifles sheet's own book, so both sheets see one file
            try { return RifleData(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        };
        Bullets.Open(Units);
    }

    /// <summary>The search box's actions for it: open Bullets, and add a lot.</summary>
    IEnumerable<PaletteItem> BulletsActions(string g)
    {
        yield return new("bullet", Loc.T("Bullets.Title"), Loc.T("Bullets.Detail"), "", g, OpenBullets);
        yield return new("plus", Loc.T("Bullets.NewLotAction"), Loc.T("Bullets.NewLotDetail"), "", g, () =>
        {
            OpenBullets();
            if (Bullets.IsOpen && Bullets.CanEdit) Bullets.NewLot();
        });
    }
}
