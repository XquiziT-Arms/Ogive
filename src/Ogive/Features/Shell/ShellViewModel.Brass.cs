using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Brass sheet's place in the shell. Kept apart from the shell's main file, which only lists the
/// sheet with the others and calls <see cref="BrassActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens Brass: the user's lots of cases. The side file is read the first time (and only then).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBrass()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Brass.Say = Say;
        Brass.SayProblem = (text, e) => SayProblem(text, e);
        Brass.CurrentLoad = () => Session;
        Brass.SearchFolders = () => new[] { _loadsFolder }
            .Concat(Prefs.Recent.Select(r => SafeFolder(r.Path))).Where(f => f.Length > 0).Distinct(Core.Store.BrassLots.PathComparer).ToList();
        string kind = Loc.T("Brass.FileKind"), ext = Core.Store.BrassLots.Extension.TrimStart('.');
        Brass.PickOpen = title => Host?.PickOpenFileAsync(title, kind, ext, "json") ?? Task.FromResult<string?>(null);
        Brass.PickSave = (title, name) => Host?.PickSaveFileAsync(title, name, (kind, ext)) ?? Task.FromResult<string?>(null);
        Brass.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        Brass.Open(Units);
    }

    static string SafeFolder(string path)
    {
        try { return System.IO.Path.GetDirectoryName(path) ?? ""; }
        catch (ArgumentException) { return ""; }
    }

    /// <summary>The search box's actions for it: open Brass, and start a lot.</summary>
    IEnumerable<PaletteItem> BrassActions(string g)
    {
        yield return new("cartridge", Loc.T("Brass.Title"), Loc.T("Brass.Detail"), "", g, OpenBrass);
        yield return new("plus", Loc.T("Brass.NewLotAction"), Loc.T("Brass.NewLotDetail"), "", g, () =>
        {
            OpenBrass();
            if (Brass.IsOpen && Brass.CanEdit) Brass.NewLot();
        });
    }
}
