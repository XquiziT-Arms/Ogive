using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Optics &amp; zero sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="OpticsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Optics.OpticsViewModel Optics { get; } = new();

    /// <summary>Opens Optics &amp; zero: the user's scopes, their tall-target tests and zeros. The side file is read the
    /// first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenOptics()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Optics.Say = Say;
        Optics.SayProblem = (text, e) => SayProblem(text, e);
        Optics.CurrentLoad = () => Session;
        Optics.Open(Units);
    }

    /// <summary>The search box's actions for it: open Optics &amp; zero, and add a scope.</summary>
    IEnumerable<PaletteItem> OpticsActions(string g)
    {
        yield return new("ruler", Loc.T("Optics.Title"), Loc.T("Optics.Detail"), "", g, OpenOptics);
        yield return new("plus", Loc.T("Optics.NewScopeAction"), Loc.T("Optics.NewScopeDetail"), "", g, () =>
        {
            OpenOptics();
            if (Optics.IsOpen && Optics.CanEdit) Optics.NewScope();
        });
    }
}
