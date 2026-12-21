using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The bench screen's place in the shell. It opens from the Workup guide (or the search
/// box) on the chosen workup, writes through the guide's own book, and goes back to the guide when it closes.</summary>
public sealed partial class ShellViewModel
{
    public RangeMode.RangeModeViewModel RangeMode { get; } = new();

    /// <summary>Opens range mode on a workup; false when it cannot (no such workup, no steps, a file it cannot write).</summary>
    public bool OpenRangeMode(string workupId)
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        RangeMode.Say = Say;
        RangeMode.SayProblem = (text, e) => SayProblem(text, e);
        RangeMode.Book = Workup.Book;
        RangeMode.Store = () => Workup.Store();
        RangeMode.Sunlight = Prefs.RangeSunlight;
        RangeMode.SunlightChanged = on => { Prefs.RangeSunlight = on; Prefs.Save(); };
        RangeMode.FullScreen = on => Host?.SetFullScreen(on);
        // When the guide is not opened again (another sheet is up), the guide's "back from range
        // mode" flag is cleared, so the guide opened later from the menu gives the keys to its first box
        RangeMode.Closed = () => { if (!AnyOverlay) OpenWorkup(); else Workup.BackFromRangeMode = false; };
        // The Hands-free range sheet's keys, voice, cool-downs and waits (its own books, read once)
        RangeHands.SayProblem = (text, e) => SayProblem(text, e);
        RangeMode.Hands = () => RangeHands.HandsBook;
        RangeMode.Waits = () => RangeHands.WaitsBook;
        RangeMode.Voice = () => RangeHands.SharedVoice;
        if (RangeMode.Open(workupId, Units)) return true;
        OpenWorkup();
        return false;
    }

    /// <summary>The search box's action: range mode on the workup the Workup guide has chosen for the open load.</summary>
    IEnumerable<PaletteItem> RangeModeActions(string g)
    {
        yield return new("keypad", Loc.T("RangeMode.Title"), Loc.T("RangeMode.Detail"), "", g, () =>
        {
            OpenWorkup();
            if (Workup.IsOpen && Workup.HasWorkup && Workup.CanEdit) Workup.OpenRangeMode();
        });
    }
}
