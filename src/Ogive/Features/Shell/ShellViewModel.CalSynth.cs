using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>Synthesis and calibration files (0.8): where the synthesis sheet's settings files and result lists go, the
/// pictures for its HTML export, and the files Powder Calibration adds. Kept apart from the shell's main file, which
/// only calls <see cref="WireCalSynth"/> and <see cref="CalSynthActions"/>.</summary>
public sealed partial class ShellViewModel
{
    void WireCalSynth()
    {
        Synth.PickOpenConfig = () => Host?.PickOpenFileAsync(Loc.T("Synth.OpenConfig"), Loc.T("Synth.ConfigKind"), "xml") ?? Task.FromResult<string?>(null);
        Synth.PickSaveConfig = name => Host?.PickSaveFileAsync(Loc.T("Synth.SaveConfig"), name, (Loc.T("Synth.ConfigKind"), "xml")) ?? Task.FromResult<string?>(null);
        Synth.PickSaveResults = (name, html) => Host?.PickSaveFileAsync(Loc.T(html ? "Synth.ExportHtml" : "Synth.ExportText"), name,
            html ? ("HTML", "html") : (Loc.T("Synth.TextKind"), "txt")) ?? Task.FromResult<string?>(null);
        Synth.DrawCharts = (p, v, w, h) => Host?.DrawCharts(p, v, w, h);
        Synth.Wrote = Say;
        Calib.PickFiles = () => Host?.PickOpenAsync() ?? Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>The search box's actions for them: open a synthesis settings file, add load files to a calibration.</summary>
    IEnumerable<PaletteItem> CalSynthActions(string g)
    {
        yield return new("folder", Loc.T("Synth.OpenConfigAction"), Loc.T("Synth.OpenConfigDetail"), "", g, () =>
        {
            OpenSynth();
            if (Synth.IsOpen) Synth.OpenConfigCommand.Execute(null);
        });
        yield return new("plus", Loc.T("Calib.AddFilesAction"), Loc.T("Calib.AddFilesDetail"), "", g, () =>
        {
            // no open load has measured charges: the files picked are the calibration's own
            if (Session is { } s && CalibLoads() is { } loads && !Calib.CanOpen(s, loads)) { _ = CalibrationFromFiles(ask: false); return; }
            OpenCalibration();
            if (Calib.IsOpen) Calib.AddFilesCommand.Execute(null);
        });
        yield return new("export", Loc.T("Synth.ShowInBrowserAction"), Loc.T("Synth.ShowInBrowserDetail"), "", g, () =>
        {
            OpenSynth();
            if (Synth.IsOpen && Synth.HasResults) Synth.ShowInBrowserCommand.Execute(null);
        });
    }
}
