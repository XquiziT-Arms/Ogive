using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Features.Calib;
using Ogive.Features.Measure;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>Measured data and fitting (0.7): the Measured page (the load's shots, Chrono vs Sim) and the two sheets that
/// fit the powder to them, Powder Calibration and OBT Auto Fit. Kept apart from the shell's main file; the main file
/// only calls the hooks here.</summary>
public sealed partial class ShellViewModel
{
    public MeasureViewModel Measure { get; } = new();
    public CalibViewModel Calib { get; } = new();
    public AutoFit.AutoFitViewModel AutoFit { get; } = new();

    public bool IsMeasured => Page == Page.Measured;

    void WireFit()
    {
        Measure.Say = Say;
        Measure.Calibrate = OpenCalibration;
        Measure.AutoFit = OpenAutoFit;
        WireImport();
        Calib.Say = Say;
        Calib.Ask = ConfirmAsync;
        Calib.Wrote = FitWrote;
        Calib.ChronoDistance = () => Prefs.ChronoDistanceM;
        Calib.KeepChronoDistance = d => { Prefs.ChronoDistanceM = d; Prefs.Save(); };
        AutoFit.Say = Say;
        AutoFit.Wrote = FitWrote;
    }

    /// <summary>The user database or the BNP1 store was written: the counts, the entry states and the loads again.</summary>
    void FitWrote()
    {
        ShowOwnCounts();
        Canvas.ShowEntryStates();
        // The loads run again when any runs Kolbe's model; the app's model stays as it is kept
        if (Tabs.Any(t => t.Session.Settings.Model == Grt.Engine.InteriorModel.Bnp1)) ApplyModel(fromPanel: false);
    }

    void RelocalizeFit()
    {
        Measure.Relocalize();
        Calib.Relocalize();
        AutoFit.Relocalize();
    }

    void UnitsChangedFit()
    {
        Measure.SetUnits(Units);
        Calib.SetUnits(Units);
        AutoFit.SetUnits(Units);
    }

    void PageChangedFit(Page value)
    {
        OnPropertyChanged(nameof(IsMeasured));
        Measure.Shown = value == Page.Measured;
    }

    bool EscapeFit()
    {
        if (Calib.IsOpen) { if (Calib.TextAsk.IsOpen) Calib.TextAsk.Back(); else _ = Calib.Close(); return true; }
        if (AutoFit.IsOpen) { AutoFit.Close(); return true; }
        return false;
    }

    [RelayCommand] void GoMeasured() => RunCommand("measured");

    /// <summary>Opens Powder Calibration on the load's powder, with every open load that uses the same powder; when none
    /// has measured charges, offers to start from load files instead.</summary>
    public void OpenCalibration()
    {
        if (Session is not { } s || CalibLoads() is not { } loads) return;
        if (Calib.CanOpen(s, loads)) Calib.Open(s, loads, s.Settings, Units, User, Model.Store);
        else _ = CalibrationFromFiles(ask: true);
    }

    List<(string, LoadSession)>? CalibLoads()
    {
        if (Session is not { } s) return null;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        var loads = new List<(string, LoadSession)> { (ActiveTab!.Title, s) };
        loads.AddRange(Tabs.Where(t => t != ActiveTab).Select(t => (t.Title, t.Session)));
        return loads;
    }

    /// <summary>Powder Calibration started from load files alone (picked; asked about first when <paramref name="ask"/>).
    /// A pick or a read that comes back after the load shown changed, or while any overlay is open (a sheet, Your
    /// entries, the tour, the search box, About, Shortcuts), is dropped: the sheet never opens over another.</summary>
    internal Task<bool> CalibrationFromFiles(bool ask)
    {
        if (Session is not { } s || CalibLoads() is null) return Task.FromResult(false);
        return Calib.OpenFromFiles(s, s.Settings, Units, User, Model.Store, () => Session == s && !AnyOverlay, ask);
    }

    /// <summary>Opens OBT Auto Fit on the load, in either model (GMP fits Gordon's, Kolbe's or both).</summary>
    public void OpenAutoFit()
    {
        if (Session is not { } s || WaitForDatabase(OpenAutoFit)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        AutoFit.Open(s, Db, User, Prefs, s.Settings, Units);
    }

    /// <summary>The Measured page with a new sheet, ready for the first shots.</summary>
    void AddMeasurementResults()
    {
        Page = Page.Measured;
        Measure.NewSheetCommand.Execute(null);
    }

    IEnumerable<PaletteItem> FitActions(string g)
    {
        yield return new("plus", Loc.T("Measure.AddMeasurementResults"), Loc.T("Measure.ANewSheetForShots"), "", g, AddMeasurementResults);
        yield return new("wave", Loc.T("ChronoSim.ChronoVsSim"), Loc.T("ChronoSim.MeasuredAgainstSimulatedSpeed"), "", g, () => { Page = Page.Measured; Measure.ShowStats = false; });
        yield return new("ruler", Loc.T("Measure.Stats.Tab"), Loc.T("Measure.Stats.PaletteDetail"), "", g, () => { Page = Page.Measured; Measure.ShowStats = true; });
        yield return new("sliders", Loc.T("Calib.PowderCalibration"), Loc.T("Calib.FitThePowderToYour"), "", g, OpenCalibration);
        yield return new("folder", Loc.T("Calib.FromFilesAction"), Loc.T("Calib.FromFilesDetail"), "", g, () => _ = CalibrationFromFiles(ask: false));
        yield return new("target", Loc.T("AutoFit.ObtAutoFit"), Loc.T("AutoFit.FitFromTheOriginalPowder"), "", g, OpenAutoFit);
    }
}
