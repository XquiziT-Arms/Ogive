using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Group;
using Xunit;

namespace Ogive.Tests;

/// <summary>A shot row's flyer button tells a screen reader its new state, and the keys stay in the
/// list after a toggle or a delete (the rows live on; they are not rebuilt from the data).</summary>
public sealed class ShotRowTests
{
    const string Load = "000 6.5 CM 144 H4350.grtload";

    static (Window Window, GroupView View, GroupViewModel Vm) Show(LoadSession session, int shots)
    {
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        for (int i = 0; i < shots; i++) vm.Pick(0.5 + i * 0.05, 0.5, remove: false);
        if (!Application.Current!.Styles.OfType<Avalonia.Themes.Fluent.FluentTheme>().Any())
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        var view = new GroupView { DataContext = vm };
        var window = new Window { Content = view, Width = 900, Height = 700 };
        window.Show();
        Settle(window);
        return (window, view, vm);
    }

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    static List<StateButton> Flyers(Visual view) => view.GetVisualDescendants().OfType<StateButton>().ToList();

    static List<Button> Deletes(Visual view) => view.GetVisualDescendants().OfType<Button>()
        .Where(b => b is not StateButton && b.DataContext is GroupShot).ToList();

    [Fact]
    public void Toggling_a_flyer_raises_the_toggle_state_change_on_the_button_the_screen_reader_holds_and_keeps_the_keys()
    {
        HeadlessUi.Run(() =>
        {
            using var session = LoadSession.Open(GmpLoads.Path_(Load));
            var (window, view, vm) = Show(session, 3);
            var button = Flyers(view)[1];
            button.Focus(NavigationMethod.Tab);
            var peer = (StateButtonPeer)ControlAutomationPeer.CreatePeerForElement(button);
            var said = new List<(object? Old, object? New)>();
            peer.PropertyChanged += (_, e) => { if (e.Property == TogglePatternIdentifiers.ToggleStateProperty) said.Add((e.OldValue, e.NewValue)); };

            ((IToggleProvider)peer).Toggle();
            Settle(window);

            Assert.True(vm.Shots[1].Flyer);
            Assert.Equal([(ToggleState.Off, ToggleState.On)], said);
            Assert.Equal(ToggleState.On, peer.ToggleState);
            Assert.Same(button, window.FocusManager!.GetFocusedElement());
            Assert.Same(button, Flyers(view)[1]);

            ((IToggleProvider)peer).Toggle();
            Settle(window);
            Assert.False(vm.Shots[1].Flyer);
            Assert.Equal((ToggleState.On, ToggleState.Off), said[^1]);
            Assert.Same(button, window.FocusManager!.GetFocusedElement());
            window.Close();
        });
    }

    [Fact]
    public void Deleting_a_shot_leaves_the_keys_on_a_delete_button_of_the_list()
    {
        HeadlessUi.Run(() =>
        {
            using var session = LoadSession.Open(GmpLoads.Path_(Load));
            var (window, view, vm) = Show(session, 3);

            // a shot in the middle: the keys stay on the row in its place, which now names the next shot
            var middle = Deletes(view)[1];
            middle.Focus(NavigationMethod.Tab);
            ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(middle)).Invoke();
            Settle(window);
            Assert.Equal(2, vm.Shots.Count);
            var focused = window.FocusManager!.GetFocusedElement() as Button;
            Assert.NotNull(focused);
            Assert.Same(vm.Shots[1], focused!.DataContext);
            Assert.Equal(vm.Shots[1].DeleteName, AutomationProperties.GetName(focused));

            // the last shot: its row goes, so the keys move to the delete button of the row before it
            var last = Deletes(view)[1];
            last.Focus(NavigationMethod.Tab);
            ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(last)).Invoke();
            Settle(window);
            Assert.Single(vm.Shots);
            focused = window.FocusManager!.GetFocusedElement() as Button;
            Assert.NotNull(focused);
            Assert.Same(vm.Shots[0], focused!.DataContext);
            Assert.IsNotType<StateButton>(focused);

            // the only shot: the keys stay in the sheet
            Deletes(view)[0].Focus(NavigationMethod.Tab);
            ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(Deletes(view)[0])).Invoke();
            Settle(window);
            Assert.Empty(vm.Shots);
            var now = window.FocusManager!.GetFocusedElement() as Visual;
            Assert.NotNull(now);
            Assert.True(now!.GetVisualAncestors().Contains(view), "the keys left the sheet: " + now);
            window.Close();
        });
    }
}
