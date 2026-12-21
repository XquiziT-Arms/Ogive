using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;

namespace Ogive.Features.RangeHands;

public sealed partial class RangeHandsView : UserControl
{
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };

    RangeHandsViewModel? Vm => DataContext as RangeHandsViewModel;

    public RangeHandsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => Vm?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // the cool-down lengths are written when their box is left
        CoolBoxes.AddHandler(LostFocusEvent, (_, _) => Vm?.CommitCool(), RoutingStrategies.Bubble);
        // every key reaches the sheet first: a number pad's or foot pedal's key runs its action (Esc is the window's)
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _clock.Tick += (_, _) => Vm?.Tick();
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible) _clock.Start(); else _clock.Stop();
        };
    }

    /// <summary>Avalonia's key as the store names it.</summary>
    public static string KeyName(Key key) => RangeKeys.Canonical(key.ToString());

    public static HandsMods ModsOf(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Shift) ? HandsMods.Shift : 0) | (m.HasFlag(KeyModifiers.Alt) ? HandsMods.Alt : 0)
        | (m.HasFlag(KeyModifiers.Control) ? HandsMods.Ctrl : 0) | (m.HasFlag(KeyModifiers.Meta) ? HandsMods.Meta : 0);

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (Vm is not { IsOpen: true } vm || e.Handled || e.Key is Key.Tab or Key.Escape) return;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        bool waiting = vm.Capturing || vm.Testing;
        if (!waiting)
        {
            // a focused button keeps Enter and Space; a box keeps the minus sign (a cold barrel)
            if (focused is Button && e.Key is Key.Enter or Key.Space) return;
            if (focused is TextBox && e.Key is Key.Subtract or Key.OemMinus) return;
            // in a cool-down box Enter writes the length instead of logging a shot
            if (focused is TextBox tb && CoolBoxes.IsVisualAncestorOf(tb) && e.Key == Key.Enter)
            {
                vm.CommitCool();
                e.Handled = true;
                return;
            }
        }
        if (vm.Press(KeyName(e.Key), ModsOf(e.KeyModifiers))) e.Handled = true;
    }
}
