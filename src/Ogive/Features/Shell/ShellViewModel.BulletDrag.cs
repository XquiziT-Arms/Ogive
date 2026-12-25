using Ogive.Core;
using Ogive.Features.BulletDrag;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The bullet drag sheet's place in the shell (McCoy's MC DRAG from the bullet's shape).</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The bullet's drag and BC worked from its shape, with the twist for a stability factor of 1.5.</summary>
    public BulletDragViewModel BulletDrag { get; } = new();

    /// <summary>Opens the sheet on the open load's bullet. Not under another sheet, a question or the tour.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBulletDrag()
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !BulletDrag.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        BulletDrag.Say = Say;
        BulletDrag.SayProblem = (text, e) => SayProblem(text, e);
        BulletDrag.Open(() => Session, () => Bullets.Book, Units);
    }

    IEnumerable<PaletteItem> BulletDragActions(string g)
    {
        yield return new("bullet", Loc.T("BulletDrag.Title"), Loc.T("BulletDrag.Detail"), "", g, OpenBulletDrag);
    }
}
