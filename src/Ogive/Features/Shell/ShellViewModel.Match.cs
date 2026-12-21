using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Match log sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="MatchActions"/>. An ammo lot's cases are the Brass sheet's
/// lots (their ids only).</summary>
public sealed partial class ShellViewModel
{
    public Match.MatchViewModel Match { get; } = new();

    /// <summary>Opens the Match log: matches, the ammo lots they were shot with, and each lot's results. The side file is
    /// read the first time. Nothing is sent anywhere.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenMatches()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Brass.Say = Say;
        Brass.SayProblem = (text, e) => SayProblem(text, e);
        Match.Say = Say;
        Match.SayProblem = (text, e) => SayProblem(text, e);
        Match.CurrentLoad = () => Session;
        Match.BrassData = () => Brass.Current();
        Match.SearchFolders = () => new[] { _loadsFolder }
            .Concat(Prefs.Recent.Select(r => SafeFolder(r.Path))).Where(f => f.Length > 0).Distinct(Core.Store.BrassLots.PathComparer).ToList();
        Match.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        Match.Open(Units);
    }

    /// <summary>The search box's actions for it: open the Match log, and start a match.</summary>
    IEnumerable<PaletteItem> MatchActions(string g)
    {
        yield return new("star", Loc.T("Match.Title"), Loc.T("Match.Detail"), "", g, OpenMatches);
        yield return new("plus", Loc.T("Match.NewMatchAction"), Loc.T("Match.NewMatchDetail"), "", g, () =>
        {
            OpenMatches();
            if (Match.IsOpen && Match.CanEdit) Match.NewMatch();
        });
    }
}
