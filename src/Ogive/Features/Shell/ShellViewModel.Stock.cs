using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Stock sheet's place in the shell. Kept apart from the shell's main file, which only lists the
/// sheet with the others and calls <see cref="StockActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>Opens Stock: components on hand, and what a round of the open load costs. The side file is read the first
    /// time (and only then); the brass lots are the Brass sheet's.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenStock()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Brass.Say = Say;
        Brass.SayProblem = (text, e) => SayProblem(text, e);
        Stock.Say = Say;
        Stock.SayProblem = (text, e) => SayProblem(text, e);
        Stock.CurrentLoad = () => Session;
        Stock.BrassData = () => Brass.Current();
        // The ladder's charges are GMP's (the Ladder page's steps, else the saved ladder), the plan the newest
        // test plan of the open load, the money region the one kept in the preferences
        Stock.LadderCharges = PlanLadderCharges;
        Stock.PlanFor = () => Session is { } s ? PlanForImport(s) : null;
        Stock.UseMoneyRegion(Prefs);
        Stock.Open(Units);
    }

    /// <summary>The search box's actions for it: open Stock, and add a powder.</summary>
    IEnumerable<PaletteItem> StockActions(string g)
    {
        yield return new("powder", Loc.T("Stock.Title"), Loc.T("Stock.Detail"), "", g, OpenStock);
        yield return new("plus", Loc.T("Stock.NewPowderAction"), Loc.T("Stock.NewPowderDetail"), "", g, () =>
        {
            OpenStock();
            if (Stock.IsOpen && Stock.CanEdit) Stock.NewPowder();
        });
        // The Costs page (a ladder's cost, "what if", N rounds, spent between two days)
        yield return new("powder", Loc.T("Cost.Action"), Loc.T("Cost.ActionDetail"), "", g, () =>
        {
            OpenStock();
            if (Stock.IsOpen) Stock.SelectId(Features.Stock.StockViewModel.CostsId);
        });
    }
}
