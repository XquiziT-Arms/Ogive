using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Cases sheet's place in the shell, and the Pcd assistant's link to it (the weights it
/// keeps per brass lot). Kept apart from the shell's main file, which only lists the sheet with the others and calls
/// <see cref="CasesActions"/> and <see cref="WireCases"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The Cases sheet: per brass lot, the cases' kept weights, sorting into bins, and logs.</summary>
    public Cases.CasesViewModel Cases { get; } = new();

    /// <summary>Called once from the constructor: the assistant reads the lots and keeps weights in the Cases sheet's book.</summary>
    void WireCases()
    {
        AssistPcd.BrassData = () => Brass.Current();
        AssistPcd.CasesBook = () => Cases.Book();
        AssistPcd.Say = text => Say(text);
        AssistPcd.SayProblem = (text, e) => SayProblem(text, e);
        Cases.Say = text => Say(text);
        Cases.SayProblem = (text, e) => SayProblem(text, e);
        Cases.CurrentLoad = () => Session;
        Cases.BrassData = () => Brass.Current();
        Cases.Copy = text => Host?.CopyTextAsync(text) ?? Task.CompletedTask;
        Brass.ShowCases = id => OpenCases(id);
    }

    /// <summary>The Library tile's command: Cases on the open load's lot, else the first. The one Cases tile (CasesRow) runs
    /// it.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    void OpenAllCases() => OpenCases();

    /// <summary>Opens Cases (on a lot; null: the open load's lot). The side file is read the first time (and only then).</summary>
    public void OpenCases(string? lotId = null)
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Brass.Say = Say;
        Brass.SayProblem = (text, e) => SayProblem(text, e);
        if (Brass.IsOpen) Brass.Close();
        if (Brass.IsOpen) return;   // a box on it does not read: it stays open and has said why
        Cases.Open(Units, lotId);
    }

    /// <summary>What the Library's Cases by lot row ran until (N1) left one Cases tile; the same as
    /// <see cref="OpenAllCases"/>, kept for the tests and callers that name it.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    void OpenCasesFromLibrary() => OpenCases();

    /// <summary>The search box's actions for it: open Cases on each part.</summary>
    IEnumerable<PaletteItem> CasesActions(string g)
    {
        yield return new("ruler", Loc.T("Cases.Title"), Loc.T("Cases.Detail"), "", g, () => OpenCases());
        yield return new("ladder", Loc.T("Cases.SortAction"), Loc.T("Cases.SortDetail"), "", g, () =>
        {
            OpenCases();
            if (Cases.IsOpen) Cases.ChoosePart(Cases.Parts.First(p => p.Key == Features.Cases.CasesViewModel.Sorting));
        });
        yield return new("target", Loc.T("Cases.LogAction"), Loc.T("Cases.LogDetail"), "", g, () =>
        {
            OpenCases();
            if (Cases.IsOpen) Cases.ChoosePart(Cases.Parts.First(p => p.Key == Features.Cases.CasesViewModel.Logs));
        });
    }
}
