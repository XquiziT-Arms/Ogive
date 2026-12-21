using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Ogive.Controls;

/// <summary>Tooltips from the keyboard: a control with a tooltip that gets focus by Tab or the arrow keys shows its
/// tooltip until it loses focus, so the full names and help reach those who do not use a mouse. 2.0 access (A5): the tip
/// sits beside the control with its foot level with the control's, so it grows upward and leaves the row below (the next
/// stop: a tab strip, a result line) in view; Esc takes the tip away first (<see cref="Dismiss"/>), and the sheet stays.</summary>
public static class KeyboardTips
{
    /// <summary>Where a keyboard tip opens: right of the control, bottoms level.</summary>
    public const PlacementMode Placement = PlacementMode.RightEdgeAlignedBottom;

    /// <summary>Closes the tip open on <paramref name="focused"/>, if any; true when one was closed (the Esc is then spent).</summary>
    public static bool Dismiss(object? focused)
    {
        if (focused is not Control c || !ToolTip.GetIsOpen(c)) return false;
        ToolTip.SetIsOpen(c, false);
        return true;
    }

    static bool _installed;
    // the controls whose placement was set here, so it is cleared again (hover tips go back to the pointer)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> Placed = new();

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        InputElement.GotFocusEvent.AddClassHandler<Control>((c, e) =>
        {
            if (ReferenceEquals(e.Source, c) && e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional && ToolTip.GetTip(c) != null)
            {
                // anchored beside the control, not at the pointer (which is wherever it was last left)
                if (!c.IsSet(ToolTip.PlacementProperty)) { ToolTip.SetPlacement(c, Placement); Placed.AddOrUpdate(c, Placed); }
                ToolTip.SetIsOpen(c, true);
            }
        }, RoutingStrategies.Bubble);
        // typing in a box takes its tip away: it would sit over the text being written
        InputElement.KeyDownEvent.AddClassHandler<TextBox>((t, e) =>
        {
            if (ToolTip.GetIsOpen(t) && e.Key is not (Key.Tab or Key.LeftShift or Key.RightShift)) ToolTip.SetIsOpen(t, false);
        }, RoutingStrategies.Tunnel);
        InputElement.LostFocusEvent.AddClassHandler<Control>((c, e) =>
        {
            if (!ReferenceEquals(e.Source, c)) return;
            if (ToolTip.GetIsOpen(c)) ToolTip.SetIsOpen(c, false);
            if (Placed.Remove(c)) c.ClearValue(ToolTip.PlacementProperty);
        }, RoutingStrategies.Bubble);
    }
}
