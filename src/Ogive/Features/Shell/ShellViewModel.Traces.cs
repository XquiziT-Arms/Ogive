using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Pressure traces sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="TracesActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Traces.TracesViewModel Traces { get; } = new();

    /// <summary>Opens Pressure traces: strain-gauge traces kept with the open load, drawn over GMP's pressure–time curve. The
    /// side file is read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenTraces()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Traces.Say = Say;
        Traces.SayProblem = (text, e) => SayProblem(text, e);
        Traces.CurrentLoad = () => Session;
        Traces.PickOpen = () => Host?.PickOpenFileAsync(Loc.T("Traces.PickTitle"), Loc.T("Traces.FileKind"), "csv", "txt", "tsv") ?? Task.FromResult<string?>(null);
        Traces.Open(Units);
    }

    /// <summary>The search box's action for it: open Pressure traces (with a load open).</summary>
    IEnumerable<PaletteItem> TracesActions(string g)
    {
        if (Session == null) yield break;
        yield return new("wave", Loc.T("Traces.Title"), Loc.T("Traces.Detail"), "", g, OpenTraces);
    }
}
