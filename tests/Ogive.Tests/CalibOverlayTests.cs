using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Calib;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>I10 and nit 35: nothing the user did not just ask for opens or changes under another
/// overlay. A late "from files" read never opens Powder Calibration over Your entries, the tour, the search box, About,
/// Shortcuts or the model panel, and a ladder step is never applied behind one.</summary>
public sealed class CalibOverlayTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>The first example load file with measured charges, as Powder Calibration reads it.</summary>
    static readonly Lazy<string> Measured = new(() => Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal)
        .First(p => { try { PowderCalibration.Read(p); return true; } catch (InvalidDataException) { return false; } }));

    /// <summary>Starts calibration from files with the pick held back; <paramref name="meanwhile"/> runs while the
    /// file dialog is still up, then the pick comes back. True when the sheet opened.</summary>
    static async Task<bool> LateStart(ShellViewModel shell, Action meanwhile)
    {
        var pick = new TaskCompletionSource<IReadOnlyList<string>>();
        shell.Calib.PickFiles = () => pick.Task;
        var start = shell.CalibrationFromFiles(ask: false);
        meanwhile();
        pick.SetResult([Measured.Value]);
        bool opened = await start;
        Assert.Equal(opened, shell.Calib.IsOpen);
        return opened;
    }

    [Fact]
    public async Task A_late_read_never_opens_calibration_over_another_overlay()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        shell.Calib.Gated();

        // Your entries
        Assert.False(await LateStart(shell, () => shell.OpenEntriesCommand.Execute(null)));
        Assert.True(shell.Entries.IsOpen);
        await shell.Entries.Close();
        // the tour
        Assert.False(await LateStart(shell, shell.StartTour));
        Assert.True(shell.TourOpen);
        shell.TourSkip();
        shell.TourFinish();
        // the search box
        Assert.False(await LateStart(shell, () => shell.ShowPalette()));
        shell.Palette.Close();
        // About, Shortcuts, the model panel
        Assert.False(await LateStart(shell, () => shell.ShowAboutCommand.Execute(null)));
        shell.AboutOpen = false;
        Assert.False(await LateStart(shell, shell.ShowShortcuts));
        shell.ShortcutsOpen = false;
        Assert.False(await LateStart(shell, () => shell.ShowModelCommand.Execute(null)));
        shell.ModelOpen = false;
        Assert.False(shell.AnyOverlay);

        // with nothing open meanwhile, the same start opens the sheet
        Assert.True(await LateStart(shell, () => { }));
        await CalibGate.Settled(shell.Calib);
        Assert.True(await shell.Calib.Close());
    }

    [Fact]
    public async Task A_ladder_step_is_not_applied_behind_Your_entries()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        shell.Page = Page.Ladder;
        var ladder = shell.Ladder;
        ladder.RefreshNow();
        var session = shell.Session!;
        double charge = session.GetBase(Fields.Charge);
        int step = Enumerable.Range(0, ladder.Sweep!.Points.Count)
            .First(i => ladder.Sweep.Points[i].Valid && !ladder.Rows[i].IsLoad && ladder.Sweep.Points[i].Sim.Level != PressureLevel.Over);
        ladder.Select(step);

        await shell.OpenEntriesCommand.ExecuteAsync(null);
        Assert.True(shell.Entries.IsOpen);
        await shell.ApplyLadderStepCommand.ExecuteAsync(null);   // a grid cell's peer Invoke, a double-click
        Assert.False(shell.ConfirmOpen);
        Assert.Equal(charge, session.GetBase(Fields.Charge));

        await shell.Entries.Close();
        await shell.ApplyLadderStepCommand.ExecuteAsync(null);
        Assert.Equal(ladder.Sweep!.Points[step].Value, session.GetBase(Fields.Charge), 9);
    }
}
