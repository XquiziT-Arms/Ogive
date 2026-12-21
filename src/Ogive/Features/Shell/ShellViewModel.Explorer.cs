using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Explorer sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="ExplorerActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Explorer.ExplorerViewModel Explorer { get; } = new();

    /// <summary>Opens Explorer on the open load: the powder finder (and, from step B, goal seek and trade-off). The side file
    /// is read the first time; the database is waited for, as powder synthesis does.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenExplorer()
    {
        if (Session == null || WaitForDatabase(OpenExplorer)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Explorer.Say = Say;
        Explorer.SayProblem = (text, e) => SayProblem(text, e);
        Explorer.CurrentLoad = () => Session;
        Explorer.PowderRows = () => PowderSynth.Rows(Db, User);
        Explorer.OpenLoad = OpenExplorerLoad;
        Explorer.PickSave = (title, name, ext) => Host?.PickSaveFileAsync(title, name, (Loc.T("Shell.CommaSeparatedValues"), "csv"))
            ?? Task.FromResult<string?>(null);
        WireTradeoff();
        Explorer.Open(Units);
    }

    /// <summary>A finder row as a new unsaved load in a new tab (the open load is not changed).</summary>
    void OpenExplorerLoad(Grt.Core.LoadDocument doc, string powder)
    {
        Explorer.Close();
        if (Explorer.IsOpen) return;   // a ceiling that does not read keeps the sheet open (it has said why)
        AddTab(new LoadSession(doc, Settings, Post));
        Say(Loc.F("Explorer.Opened", powder));
    }

    /// <summary>The search box's action for it: open Explorer (with a load open).</summary>
    IEnumerable<PaletteItem> ExplorerActions(string g)
    {
        if (Session == null) yield break;
        yield return new("search", Loc.T("Explorer.Title"), Loc.T("Explorer.Detail"), "", g, OpenExplorer);
    }
}
