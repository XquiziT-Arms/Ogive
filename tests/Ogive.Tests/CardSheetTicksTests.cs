using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.CardExtra;
using Xunit;

namespace Ogive.Tests;

/// <summary>The card sheet keeps the session's ticks; opening it again never ticks a box the user
/// unticked.</summary>
public sealed class CardSheetTicksTests
{
    static readonly IReadOnlyList<CardChargeChoice> Charges = Enumerable.Range(0, 3).Select(i => new CardChargeChoice("0:" + i, "c" + i, true)).ToList();
    static readonly IReadOnlyList<CardGroupChoice> Groups = [new("0:0", "g0", true)];

    [Fact]
    public void An_unticked_box_stays_unticked_at_the_next_open()
    {
        var vm = new CardExtraViewModel();
        bool m = true, g = true;
        vm.Open(Charges, Groups, CardPaper.A4, (mm, gg, _, _, _) => { m = mm; g = gg; });
        Assert.True(vm.ShowMeasurements && vm.ShowShotGroup);   // ticked the first time
        vm.ShowShotGroup = false;
        vm.SaveCommand.Execute(null);
        Assert.True(m);
        Assert.False(g);

        vm.Open(Charges, Groups, CardPaper.A4, (mm, gg, _, _, _) => { m = mm; g = gg; });
        Assert.False(vm.ShowShotGroup);
        Assert.True(vm.ShowMeasurements);
        vm.PrintCommand.Execute(null);
        Assert.False(g);                                       // no target photo on the card by mistake

        // a load without a shot group in between does not tick it again
        vm.Open(Charges, [], CardPaper.A4, (_, _, _, _, _) => { });
        vm.Close();
        vm.Open(Charges, Groups, CardPaper.A4, (_, _, _, _, _) => { });
        Assert.False(vm.ShowShotGroup);
    }
}
