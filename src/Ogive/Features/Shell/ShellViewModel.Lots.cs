using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Palette;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Features.Shell;

/// <summary>The Lots sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others and calls <see cref="LotsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Lots.LotsViewModel Lots { get; } = new();

    /// <summary>Opens Lots: powder and primer lots, which lot each string of the open load was shot with, each lot's offset
    /// against the model and the new-lot check. The side file is read the first time. The stock items are the Stock
    /// sheet's (read without changing anything when that sheet was not opened).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenLots()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Lots.Say = Say;
        Lots.SayProblem = (text, e) => SayProblem(text, e);
        Lots.CurrentLoad = () => Session;
        Lots.StockItems = () => Stock.Data?.Items ?? SideStore.ReadOne(StockData.Kind, Lots.Store().PathOf(StockData.Name))?.Items;
        Lots.Bnp1Store = () => Model.Store;
        Lots.OpenCalibration = OpenLotCalibration;
        Lots.Open(Units);
    }

    /// <summary>Powder Calibration on a copy of the open load that holds only one lot's strings: the user decides there.
    /// The copy is never saved, and the load is not changed by opening it.</summary>
    void OpenLotCalibration(string name, LoadSession copy)
    {
        if (Session is not { } s) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Calib.Open(s, [(name, copy)], s.Settings, Units, User, Model.Store);
    }

    /// <summary>The search box's actions for it: open Lots.</summary>
    IEnumerable<PaletteItem> LotsActions(string g)
    {
        yield return new("powder", Loc.T("Lots.Title"), Loc.T("Lots.Detail"), "", g, OpenLots);
    }
}
