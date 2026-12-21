using Grt.Core;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Wildcat;

namespace Ogive.Features.Shell;

/// <summary>The Wildcat sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="WildcatActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>A new case from a parent caliber: necked, improved or shortened, drawn to scale, saved as one of the
    /// user's calibers.</summary>
    public WildcatViewModel Wildcat { get; } = new();

    /// <summary>Opens the sheet on the open load's caliber when it has one. Not under another sheet, a question or the tour.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenWildcat()
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !Wildcat.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Wildcat.Say = Say;
        Wildcat.SayProblem = (text, e) => SayProblem(text, e);
        Wildcat.Open(User, Db, Units, LoadCaliber);
    }

    /// <summary>The open load's caliber as an entry (its caliberfile section), or null without a load or a named caliber.</summary>
    UserEntry? LoadCaliber() =>
        Session != null && CaliberDesign.FromLoad(Session.Doc)?.Original is { } e && e.Get("cipname").Trim().Length > 0 ? e : null;

    IEnumerable<PaletteItem> WildcatActions(string g)
    {
        yield return new("cartridge", Loc.T("Wildcat.Title"), Loc.T("Wildcat.Detail"), "", g, OpenWildcat);
    }
}
