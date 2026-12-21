using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Season;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>What the merged walk showed in the sheets' keyboard handling.</summary>
public sealed class PreMergeLateAllUiTests
{
    /// <summary>While the season summary is worked out, Cancel is the only button that takes the keys. A full run once
    /// had the work end between two Tab presses: Cancel hid with the keys on it and they left the sheet. Now they go to
    /// Refresh. The work is held here until the keys are on Cancel, so the order is fixed.</summary>
    [Fact]
    public void Season_cancel_hiding_with_the_keys_hands_them_to_refresh()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            Func<SeasonResult>? pending = null;
            TaskCompletionSource<SeasonResult>? gate = null;
            shell.Season.RunWork = work => { pending = work; gate = new(); return gate.Task; };
            var store = new Ogive.Core.Store.SideStore(TestHome.NewFolder("late-all-season"));
            shell.Season.Store = () => store;
            shell.OpenSeason();
            Settle();
            Assert.True(shell.Season.Running);
            var view = window.GetVisualDescendants().OfType<SeasonView>().First();
            var cancel = view.FindControl<Button>("SeasonCancel")!;
            var refresh = view.FindControl<Button>("SeasonRefresh")!;
            Assert.False(refresh.IsEffectivelyEnabled);
            Assert.True(cancel.Focus(NavigationMethod.Tab));
            Settle();

            gate!.SetResult(pending!());
            Settle();

            Assert.False(shell.Season.Running);
            Assert.False(cancel.IsVisible);
            Assert.Same(refresh, window.FocusManager!.GetFocusedElement());
            shell.Season.Close();
            Settle();
            window.Close();
        });
    }

    /// <summary>the reading look (typeface, spacing, click targets) hangs on the window's classes; a popped-out
    /// window takes them as it opens and again when an option changes, as it takes motion.</summary>
    [Fact]
    public void A_popped_out_window_reads_the_way_the_main_window_does()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            static bool Look(Window w) => w.Classes.Contains("easyread") && w.Classes.Contains("widespace") && w.Classes.Contains("bigtargets");
            static bool None(Window w) => !w.Classes.Contains("easyread") && !w.Classes.Contains("widespace") && !w.Classes.Contains("bigtargets");
            var pop = window.PopOuts!;
            pop.PopOut("canvas.numbers");
            Settle();
            var first = Assert.Single(pop.Windows);
            Assert.True(None(first));
            shell.Access.EasyRead = shell.Access.WideSpacing = shell.Access.BigTargets = true;
            Settle();
            Assert.True(Look(window) && Look(first));
            pop.PopOut("canvas.pressure");
            Settle();
            Assert.All(pop.Windows, w => Assert.True(Look(w)));
            shell.Access.EasyRead = shell.Access.WideSpacing = shell.Access.BigTargets = false;
            Settle();
            Assert.All(pop.Windows, w => Assert.True(None(w)));
            pop.CloseAll();
            Settle();
            window.Close();
        });
    }
}
