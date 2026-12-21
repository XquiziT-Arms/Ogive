using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The trust badge of the canvas's result, worked out after every run, and its sheet.</summary>
public sealed partial class ShellViewModel
{
    public Trust.TrustViewModel Trust { get; } = new();
    bool _trustWired;

    void WireTrust()
    {
        if (_trustWired) return;
        _trustWired = true;
        Trust.CurrentLoad = () => Session;
        Trust.Store = () => Model.Store;
        Trust.User = () => User;
        Trust.Follow = FollowTrust;
    }

    void TrustSimulated(Simulation sim)
    {
        WireTrust();
        Trust.Refresh(sim);
    }

    /// <summary>A reason's link (the sheet has closed): the Measured page, Chrono vs Sim, Powder calibration, the BNP1 burn
    /// rate, or a lesson.</summary>
    void FollowTrust(TrustLink link)
    {
        switch (link)
        {
            case TrustLink.Measured: if (HasLoad && !PlacesShut) { Page = Page.Measured; Measure.ShowStats = true; } break;
            case TrustLink.ChronoVsSim: if (HasLoad && !PlacesShut) { Page = Page.Measured; Measure.ShowStats = false; } break;
            case TrustLink.Calibration: OpenCalibration(); break;
            case TrustLink.BurnRate: OpenBurnRate(); break;
            case TrustLink.LessonFill: OpenLessons("fill"); break;
            case TrustLink.LessonBurnout: OpenLessons("burnout"); break;
        }
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenTrust()
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !Trust.IsOpen)) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireTrust();
        Trust.OpenSheet(Units);
    }

    IEnumerable<PaletteItem> TrustActions(string g)
    {
        yield return new("shield", Loc.T("Trust.Title"), Loc.T("Trust.Detail"), "", g, OpenTrust);
    }
}
