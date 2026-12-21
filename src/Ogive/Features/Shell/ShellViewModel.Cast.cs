using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Cast bullets sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="CastActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Cast.CastViewModel Cast { get; } = new();

    /// <summary>Opens Cast bullets: the alloy log, slugs, weights, the hardness rule of thumb and leading notes. The side file
    /// is read the first time (and only then); the weights go into the Bullets sheet's own book.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenCast()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Cast.Say = Say;
        Cast.SayProblem = (text, e) => SayProblem(text, e);
        Cast.CurrentLoad = () => Session;
        Cast.BulletBook = () => Bullets.Book;
        Cast.Open(Units);
    }

    /// <summary>The search box's actions for it: open Cast bullets, and add a casting.</summary>
    IEnumerable<PaletteItem> CastActions(string g)
    {
        yield return new("bullet", Loc.T("Cast.Title"), Loc.T("Cast.Detail"), "", g, OpenCast);
        yield return new("plus", Loc.T("Cast.NewCastAction"), Loc.T("Cast.NewCastDetail"), "", g, () =>
        {
            OpenCast();
            if (Cast.IsOpen && Cast.CanEdit) Cast.NewCast();
        });
    }
}
