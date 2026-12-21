using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Batch sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="BatchActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Batch.BatchViewModel Batch { get; } = new();

    /// <summary>Opens Batch on the open load: variations from a CSV, formula columns, recipes and CSV export. The recipes
    /// file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenBatch()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Batch.Say = Say;
        Batch.SayProblem = (text, e) => SayProblem(text, e);
        Batch.CurrentLoad = () => Session;
        Batch.Barrels = BarrelSetups;
        Batch.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name, (Loc.T("Shell.CommaSeparatedValues"), "csv"))
            ?? Task.FromResult<string?>(null);
        Batch.PickOpen = () => Host?.PickOpenFileAsync(Loc.T("Batch.ImportCsv"), Loc.T("Shell.CommaSeparatedValues"), "csv", "txt", "tsv")
            ?? Task.FromResult<string?>(null);
        // A recipe is deleted only after a yes
        Batch.Ask = async (title, text, yes, no) => await ConfirmAsync(title, text, yes, "", no, danger: true) == "primary";
        Batch.Open(Units);
    }

    /// <summary>The search box's action for it: open Batch (with a load open).</summary>
    IEnumerable<PaletteItem> BatchActions(string g)
    {
        if (Session == null) yield break;
        yield return new("ladder", Loc.T("Batch.Title"), Loc.T("Batch.Detail"), "", g, OpenBatch);
    }
}
