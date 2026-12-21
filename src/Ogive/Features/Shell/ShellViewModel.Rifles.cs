using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Rifles sheet's place in the shell. Kept apart from the shell's main file, which only lists the
/// sheet with the others and calls <see cref="RiflesActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Rifles.RiflesViewModel Rifles { get; } = new();

    /// <summary>Opens Rifles: the user's rifles and barrels, the barrel log and the twist check. The side file is read the
    /// first time (and only then).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenRifles()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Rifles.Say = Say;
        Rifles.SayProblem = (text, e) => SayProblem(text, e);
        Rifles.CurrentLoad = () => Session;
        Rifles.SearchFolders = () => new[] { _loadsFolder }
            .Concat(Prefs.Recent.Select(r => SafeFolder(r.Path))).Where(f => f.Length > 0).Distinct(Core.Store.BrassLots.PathComparer).ToList();
        Rifles.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        Rifles.Open(Units);
    }

    /// <summary>The search box's actions for it: open Rifles, and add a rifle.</summary>
    IEnumerable<PaletteItem> RiflesActions(string g)
    {
        yield return new("barrel", Loc.T("Rifles.Title"), Loc.T("Rifles.Detail"), "", g, OpenRifles);
        yield return new("plus", Loc.T("Rifles.NewRifleAction"), Loc.T("Rifles.NewRifleDetail"), "", g, () =>
        {
            OpenRifles();
            if (Rifles.IsOpen && Rifles.CanEdit) Rifles.NewRifle();
        });
    }
}
