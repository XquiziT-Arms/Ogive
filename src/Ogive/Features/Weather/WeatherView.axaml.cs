using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Weather;

/// <summary>The Conditions sheet. A click on the scrim closes it; a string's box is written when
/// it is left (one undo step).</summary>
public sealed partial class WeatherView : UserControl
{
    WeatherViewModel? _vm;

    public WeatherView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as WeatherViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        StringBoxes.AddHandler(LostFocusEvent, (_, _) => (DataContext as WeatherViewModel)?.Commit(), RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.Reloaded -= OnReloaded;
            _vm = DataContext as WeatherViewModel;
            if (_vm != null) _vm.Reloaded += OnReloaded;
        };
    }

    // when the control that had the keyboard went away with the change (a log deleted, an import done), the keys go to the
    // chosen row of the list shown, or to Import CSV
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
            var rows = _vm.OnStrings ? _vm.Strings : _vm.Logs;
            var list = _vm.OnStrings ? StringList : LogList;
            int at = -1;
            for (int i = 0; i < rows.Count; i++) if (rows[i].On) at = i;
            Control? target = at >= 0 && list.ContainerFromIndex(at) is { } c
                ? (c.Focusable ? c : c.GetVisualDescendants().OfType<Control>().FirstOrDefault(x => x.Focusable && x.IsEffectivelyEnabled))
                : _vm.OnLogs ? (_vm.HasImport ? ImportNowButton : ImportButton) : null;
            target?.Focus(how);
        });
    }
}
