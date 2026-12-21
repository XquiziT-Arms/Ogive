using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Ogive.SelfTest;

/// <summary>The keyboard-reach check, shared by the shots tool, the self-test's walk and the UI
/// tests. It walks Tab the way the keyboard does (from what has the keys, in the sheet that holds them, else the window)
/// until it comes round again, and names every control a click can work that Tab never reached. Areas the arrows walk
/// on purpose (a group that takes Tab once, or none) count as reached when one of theirs is.</summary>
public static class KeyAudit
{
    const int MostSteps = 4000;

    /// <summary>One line per control on screen that Tab never reaches: <c>NO KEY scene: Button 'Close'</c>.</summary>
    public static IEnumerable<string> Check(Window win, string scene)
    {
        var start = win.FocusManager?.GetFocusedElement() as Visual;
        Visual scope = Scope(start) ?? win;
        return Unreached(scope, Walk(win, start as IInputElement, scope), scene);
    }

    /// <summary>The controls in <paramref name="scope"/> a click can work that are not in <paramref name="reached"/>.</summary>
    internal static IEnumerable<string> Unreached(Visual scope, HashSet<IInputElement> reached, string scene)
    {
        foreach (var c in Targets(scope))
        {
            if (reached.Contains(c)) continue;
            if (reached is Reached r && RowKey(c) is { } key && r.Rows.Contains(key)) continue;
            if (Group(c, scope) is { } g && reached.Any(r => r is Visual v && v.GetVisualAncestors().Contains(g))) continue;
            yield return $"NO KEY {scene}: {c.GetType().Name}{(string.IsNullOrEmpty(c.Name) ? "" : "#" + c.Name)} '{Name(c)}'";
        }
    }

    /// <summary>The controls Tab reaches from <paramref name="start"/> (or the first one) before it comes round again.
    /// It presses Tab for real (a key-down where the keys are), since the focus manager's own search can part from what
    /// the key does inside scrolled areas; the keys and every scrolled offset are put back afterwards.</summary>
    internal static HashSet<IInputElement> Walk(Window win, IInputElement? start, Visual scope)
    {
        var seen = new Reached();
        var fm = win.FocusManager;
        if (fm == null) return seen;
        var before = fm.GetFocusedElement();
        var offsets = win.GetVisualDescendants().OfType<ScrollViewer>().Select(v => (v, v.Offset)).ToList();
        try
        {
            if (start == null)
            {
                FocusManager.FindFirstFocusableElement(scope as IInputElement ?? win)?.Focus(NavigationMethod.Tab);
                start = fm.GetFocusedElement();
            }
            var at = start;
            for (int i = 0; at is Interactive here && i < MostSteps; i++)
            {
                if (!seen.Add(at)) break;
                if (at is InputElement atRow && RowKey(atRow) is { } rowKey) seen.Rows.Add(rowKey);
                here.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Tab, Source = here });
                // late merge: a layout pass between presses, as between real key presses. Tab into a scrolled area
                // brings the control into view; until the area lays out again its virtual rows (Manual check's list)
                // give Tab nowhere to go, so a walk with no passes stopped on the sheet's This load segment
                win.UpdateLayout();
                var next = fm.GetFocusedElement();
                if (ReferenceEquals(next, at)) break;
                at = next;
            }
        }
        finally
        {
            if (before != null && !ReferenceEquals(fm.GetFocusedElement(), before)) before.Focus();
            foreach (var (v, o) in offsets) if (v.Offset != o) v.Offset = o;
        }
        return seen;
    }

    /// <summary>A sheet or question that keeps the keys inside it (Tab cycles there).</summary>
    static Visual? Scope(Visual? v)
    {
        for (; v != null; v = v.GetVisualParent())
            if (v is InputElement e && KeyboardNavigation.GetTabNavigation(e) is KeyboardNavigationMode.Cycle or KeyboardNavigationMode.Contained) return v;
        return null;
    }

    /// <summary>The nearest group Tab enters once or never (the arrows walk it), up to the scope.</summary>
    static Visual? Group(Visual c, Visual scope)
    {
        foreach (var a in c.GetVisualAncestors())
        {
            if (ReferenceEquals(a, scope)) return null;
            if (a is InputElement e && KeyboardNavigation.GetTabNavigation(e) is KeyboardNavigationMode.Once or KeyboardNavigationMode.None) return a;
        }
        return null;
    }

    /// <summary>What Tab reached, with the rows of virtual lists by what they show: such a list makes its rows again as
    /// the walk scrolls it, so the button put back in view afterwards is another than the one Tab reached (late merge,
    /// the virtual lists).</summary>
    sealed class Reached : HashSet<IInputElement>
    {
        public readonly HashSet<(Type, object, string)> Rows = [];
    }

    /// <summary>A control in a row of a virtual list, by its kind, its row's item and its name; null for any other.</summary>
    static (Type, object, string)? RowKey(InputElement c) =>
        c.DataContext is { } item && c.GetVisualAncestors().Any(a => a is VirtualizingStackPanel) ? (c.GetType(), item, Name(c)) : null;

    /// <summary>What a click can work: shown, enabled, a stop for the keys, and not a part of another control.</summary>
    static IEnumerable<InputElement> Targets(Visual scope)
    {
        foreach (var c in scope.GetVisualDescendants().OfType<InputElement>())
        {
            if (c is not (Button or ToggleButton or TextBox or ComboBox or Slider or Ogive.Controls.ScrubField)) continue;
            if (!c.IsEffectivelyVisible || !c.IsEffectivelyEnabled || !c.Focusable || !KeyboardNavigation.GetIsTabStop(c)) continue;
            if (c.TemplatedParent is Control owner && owner is not Avalonia.Controls.Presenters.ContentPresenter && owner.Focusable) continue;   // a spinner's button, a box's part
            if (c.Bounds.Width <= 0 || c.Bounds.Height <= 0) continue;
            yield return c;
        }
    }

    static string Name(InputElement c)
    {
        if (c is not Control control) return "";
        try { return ControlAutomationPeer.CreatePeerForElement(control).GetName() ?? ""; }
        catch (InvalidOperationException) { return ""; }
    }
}
