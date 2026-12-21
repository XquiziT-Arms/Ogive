using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Hands-free range sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="RangeHandsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public RangeHands.RangeHandsViewModel RangeHands { get; } = new();

    /// <summary>Opens Hands-free range: the voice, the keys of a number pad or foot pedal, and the bench (with a saved load
    /// open). The side files are read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenRangeHands()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        RangeHands.Say = Say;
        RangeHands.SayProblem = (text, e) => SayProblem(text, e);
        RangeHands.CurrentLoad = () => Session;
        if (Session == null && RangeHands.IsBenchTab) RangeHands.Tab = Features.RangeHands.RangeHandsViewModel.VoiceTab;
        RangeHands.Open(Units);
    }

    /// <summary>The search box's action for it (with or without a load: the voice and keys need none).</summary>
    IEnumerable<PaletteItem> RangeHandsActions(string g)
    {
        yield return new("wave", Loc.T("RangeHands.Title"), Loc.T("RangeHands.Detail"), "", g, OpenRangeHands);
    }
}
