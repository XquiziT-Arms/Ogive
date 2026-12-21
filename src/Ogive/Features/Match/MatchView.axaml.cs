using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Match;

public sealed partial class MatchView : UserControl
{
    MatchViewModel? _vm;

    public MatchView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as MatchViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a match's, a stage's or a lot's box is written when it is left (one undo step)
        MatchPane.AddHandler(LostFocusEvent, (_, _) => (DataContext as MatchViewModel)?.Commit(), RoutingStrategies.Bubble);
        LotPane.AddHandler(LostFocusEvent, (_, _) => (DataContext as MatchViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as MatchViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a match, stage or lot deleted), the keys go to
    // the chosen row of the list shown, or to its New button when there is none
    void OnReloaded()
    {
        if (!IsVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        var before = top.FocusManager?.GetFocusedElement() as Control;
        if (before != null && !this.IsVisualAncestorOf(before)) return;
        var how = before != null ? Ogive.Controls.SheetFocus.HowFocused(before) : NavigationMethod.Unspecified;
        Dispatcher.UIThread.Post(() =>
        {
            if (top.FocusManager?.GetFocusedElement() is Control now && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree()) return;
            if (_vm == null) return;
            var rows = _vm.ShowLots ? _vm.Lots : _vm.Matches;
            var list = _vm.ShowLots ? LotList : List;
            int at = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].On) at = i;
            Control? target = at >= 0 && list.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : _vm.ShowLots ? AddLotButton : AddButton;
            target?.Focus(how);
        });
    }
}
