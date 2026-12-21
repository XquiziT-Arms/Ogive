using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Group statistics sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="GroupStatsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public GroupStats.GroupStatsViewModel GroupStats { get; } = new();

    /// <summary>Opens Group statistics: the open load's shot groups, together, the sizes to expect and the ladder target.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenGroupStats()
    {
        if (Session == null) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        GroupStats.Say = Say;
        GroupStats.SayProblem = (text, e) => SayProblem(text, e);
        GroupStats.CurrentLoad = () => Session;
        GroupStats.Open(Units);
    }

    /// <summary>The search box's action for it: open Group statistics (with a load open).</summary>
    IEnumerable<PaletteItem> GroupStatsActions(string g)
    {
        if (Session == null) yield break;
        yield return new("target", Loc.T("GroupStats.Title"), Loc.T("GroupStats.Detail"), "", g, OpenGroupStats);
    }
}
