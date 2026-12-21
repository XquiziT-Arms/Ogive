using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Manual check sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="ManualActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Manual.ManualViewModel Manual { get; } = new();

    /// <summary>Opens Manual check: published loads the user typed in from their own manuals, set beside GMP's engine. The
    /// side file is read the first time; the powder lists wait for the database, as the Explorer's do. It
    /// opens from the Library without a load too, and then says to open one (<c>Manual.NoLoad</c>).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenManual()
    {
        if (WaitForDatabase(OpenManual)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Manual.Say = Say;
        Manual.SayProblem = (text, e) => SayProblem(text, e);
        Manual.CurrentLoad = () => Session;
        Manual.Barrels = BarrelSetups;
        Manual.Settings = () => Settings;
        Manual.PowderRows = () => PowderSynth.Rows(Db, User);
        Manual.Ask = ConfirmAsync;
        Manual.OpenCalibration = () => _ = ManualToCalibrationAsync();
        Manual.Open(Units);
    }

    /// <summary>Powder Calibration from Manual check: a typed row is asked about first. When the sheet would start from
    /// files, its question is asked while Manual check is still open, so Cancel leaves the keys in Manual check; a file pick
    /// cancelled after it closed gives them to the window's anchor (Search).</summary>
    async Task ManualToCalibrationAsync()
    {
        if (Session is { } s && CalibLoads() is { } loads && !Calib.CanOpen(s, loads))
        {
            if (await ConfirmAsync(Loc.T("Calib.PowderCalibration"), Loc.T("Calib.StartFromFilesText"), Loc.T("Calib.AddFilesButton"), "") != "primary") return;
            if (!await Manual.TryClose()) return;
            if (!await CalibrationFromFiles(ask: false) && !AnyOverlay) KeysHome?.Invoke();
            return;
        }
        if (await Manual.TryClose()) OpenCalibration();
    }

    /// <summary>Gives the keys to the window's anchor (the search box) when nothing holds them; the window
    /// sets it.</summary>
    public Action? KeysHome { get; set; }

    /// <summary>The search box's action for it: open Manual check (with a load open).</summary>
    IEnumerable<PaletteItem> ManualActions(string g)
    {
        if (Session == null) yield break;
        yield return new("library", Loc.T("Manual.Title"), Loc.T("Manual.Detail"), "", g, OpenManual);
    }
}
