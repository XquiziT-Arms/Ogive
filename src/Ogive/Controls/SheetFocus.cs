using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Controls;

/// <summary>Showing a sheet puts the keyboard in it: the control named First, else the first box shown, else the
/// choice that is on (with its ring only when opened from the keyboard); else, quietly, the first tick box or button. Focus left on a
/// canvas field behind the sheet would otherwise keep its ring drawn over the sheet and leave Tab walking the
/// canvas. Closing it gives the keyboard back to where it was (<see cref="GiveBack"/>).</summary>
public static class SheetFocus
{
    // Kept per window: a sheet left showing in another window (a closed one, a test's or the shots tool's) must not
    // count as open here, nor may that window's remembered control be given the keys.
    static readonly List<WeakReference<Control>> Sheets = [];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, Anchor> Anchors = new();

    /// <summary>Whether the last key or press in a window was a key: a sheet opened by a click takes
    /// the keys quietly, with no ring, and one opened from the keyboard shows where they went. A window that has seen
    /// neither yet counts as clicked.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, System.Runtime.CompilerServices.StrongBox<bool>> LastWasKey = new();

    static SheetFocus()
    {
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>((top, _) => LastWasKey.GetOrCreateValue(top).Value = true,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>((top, _) => LastWasKey.GetOrCreateValue(top).Value = false,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>How a sheet shown now in <paramref name="v"/>'s window gives its first control the keys: as Tab (with
    /// the ring) when the last input was a key, else quietly.</summary>
    internal static NavigationMethod ShowMethod(Visual v) =>
        TopLevel.GetTopLevel(v) is { } top && LastWasKey.TryGetValue(top, out var key) && key.Value ? NavigationMethod.Tab : NavigationMethod.Unspecified;

    /// <summary>The control to give the keys back to, and how it last got them: one reached by the keyboard comes
    /// back with its ring (:focus-visible), one that was clicked comes back quietly.</summary>
    sealed record Anchor(WeakReference<IInputElement> Element, NavigationMethod How);

    /// <summary>The way <paramref name="v"/> got the keys, as far as its ring tells: Tab when it shows one.</summary>
    internal static NavigationMethod HowFocused(Visual v) => v is Control c && c.Classes.Contains(":focus-visible") ? NavigationMethod.Tab : NavigationMethod.Unspecified;

    /// <summary>Remembers what had the keyboard when a sheet (or the search box, the tour, ...) opens, and puts it
    /// back when the last one in that window closes: a sheet opened from the search box, or from one button to the
    /// next, returns to the control the keys were on before any of them. Nothing is restored if that control has
    /// gone, is disabled, or the keys have been taken somewhere else on purpose.</summary>
    public static void GiveBack(Control view) => Register(view);

    /// <summary>Adds <paramref name="view"/> once: false (and nothing added) when it is already held.</summary>
    static bool Register(Control view)
    {
        if (Registrations(view) > 0) return false;
        Sheets.RemoveAll(w => !w.TryGetTarget(out _));
        Sheets.Add(new(view));
        Describe(view);
        view.AddHandler(InputElement.KeyDownEvent, RingOnTab, Avalonia.Interactivity.RoutingStrategies.Bubble);
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Visual.IsVisibleProperty) return;
            var top = TopLevel.GetTopLevel(view);
            if (top == null) return;
            if (view.IsVisible)
            {
                Describe(view);
                if (top.FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } now && !InSheet(now))
                    Anchors.AddOrUpdate(top, new(new((IInputElement)now), HowFocused(now)));
                return;
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (AnySheetOpen(top) || !Anchors.TryGetValue(top, out var anchor) || !anchor.Element.TryGetTarget(out var back)) return;
                var focused = top.FocusManager?.GetFocusedElement() as Visual;
                bool free = focused == null || !focused.IsEffectivelyVisible || InSheet(focused) || ReferenceEquals(focused, top);
                if (free && back is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } c && TopLevel.GetTopLevel(c) == top)
                    back.Focus(anchor.How);
                Anchors.Remove(top);
            }, DispatcherPriority.Input);
        };
        return true;
    }

    /// <summary>On a sheet with one control, Tab comes back to the control that has the keys and Avalonia
    /// leaves it as it was, so a sheet opened by a click never showed where the keys are. Tab (or Shift+Tab) that would
    /// land on the focused control gives it the keys again as Tab, with its ring.</summary>
    static void RingOnTab(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || (e.KeyModifiers & ~KeyModifiers.Shift) != KeyModifiers.None || sender is not Control view
            || TopLevel.GetTopLevel(view) is not { } top || top.FocusManager?.GetFocusedElement() is not InputElement focused
            || !view.IsVisualAncestorOf(focused) || focused.Classes.Contains(":focus-visible")) return;
        var next = TabFrom(focused, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? NavigationDirection.Previous : NavigationDirection.Next);
        if (next != null && !ReferenceEquals(next, focused)) return;
        top.FocusManager!.Focus(null, NavigationMethod.Unspecified, KeyModifiers.None);   // the same element again raises nothing: let go for a moment, then take the keys as Tab
        focused.Focus(NavigationMethod.Tab);
        e.Handled = true;
    }

    /// <summary>The stop Tab (or Shift+Tab) goes to from <paramref name="from"/>, by the window's own order.</summary>
    internal static IInputElement? TabFrom(IInputElement from, NavigationDirection direction) =>
        from is Visual v && TopLevel.GetTopLevel(v)?.FocusManager is { } fm
            ? fm.FindNextElement(direction, new FindNextElementOptions { FocusedElement = from as InputElement }) : null;

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> Described = new();

    /// <summary>Each card of a sheet (a <c>Border.overlay</c>, the chart and picker over Your entries
    /// included) keeps Tab and Shift+Tab inside it, as the tour and the question box do, and tells a screen reader it
    /// is a window of its own, named by its heading unless it carries a name already. Done once per card.</summary>
    internal static void Describe(Control view)
    {
        foreach (var card in view.GetSelfAndLogicalDescendants().OfType<Border>().Where(b => b.Classes.Contains("overlay")))
        {
            if (Described.TryGetValue(card, out _)) continue;
            Described.Add(card, card);
            KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
            if (AutomationProperties.GetControlTypeOverride(card) == null)
                AutomationProperties.SetControlTypeOverride(card, AutomationControlType.Window);
            // a plain Border is left out of the screen reader's view of controls, its window role and name with it:
            // put it in (where the name check first heard the cards)
            if (AutomationProperties.GetAccessibilityView(card) == AccessibilityView.Default)
                AutomationProperties.SetAccessibilityView(card, AccessibilityView.Control);
            if (string.IsNullOrEmpty(AutomationProperties.GetName(card)) && !card.IsSet(AutomationProperties.NameProperty)
                && card.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("heading") || t.Classes.Contains("title")) is { } heading)
                card.Bind(AutomationProperties.NameProperty, heading.GetObservable(TextBlock.TextProperty));
        }
    }

    /// <summary>How many times <paramref name="view"/> is registered (tests: once at most).</summary>
    internal static int Registrations(Control view) => Sheets.Count(w => w.TryGetTarget(out var c) && ReferenceEquals(c, view));

    static bool AnySheetOpen(TopLevel top)
    {
        Sheets.RemoveAll(w => !w.TryGetTarget(out _));
        return Sheets.Any(w => w.TryGetTarget(out var c) && c.IsVisible && c.IsEffectivelyVisible && ReferenceEquals(TopLevel.GetTopLevel(c), top));
    }

    static bool InSheet(Visual v)
    {
        for (Visual? x = v; x != null; x = x.GetVisualParent())
            if (Sheets.Any(w => w.TryGetTarget(out var c) && ReferenceEquals(c, x))) return true;
        return false;
    }

    /// <summary>A sheet inside another sheet (<paramref name="host"/>), such as a chart over Your entries: showing
    /// <paramref name="inner"/> puts the keys in it (as <see cref="FocusFirstOnShow"/>), and hiding it gives them back
    /// to the control of the host that last had them, unless they were taken somewhere else on purpose.</summary>
    public static void Nested(Control host, Control inner)
    {
        Anchor? last = null;
        host.AddHandler(InputElement.GotFocusEvent, (_, e) =>
        {
            if (e.Source is Visual v && !ReferenceEquals(v, inner) && !inner.IsVisualAncestorOf(v))
                last = new(new((IInputElement)v), e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional ? NavigationMethod.Tab : NavigationMethod.Unspecified);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        inner.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Visual.IsVisibleProperty) return;
            if (inner.IsVisible) { Dispatcher.UIThread.Post(() => FocusFirst(inner), DispatcherPriority.Input); return; }
            Dispatcher.UIThread.Post(() =>
            {
                if (!host.IsEffectivelyVisible || last == null || !last.Element.TryGetTarget(out var back)) return;
                var top = TopLevel.GetTopLevel(host);
                var focused = top?.FocusManager?.GetFocusedElement() as Visual;
                bool free = focused == null || !focused.IsEffectivelyVisible || ReferenceEquals(focused, inner) || inner.IsVisualAncestorOf(focused) || ReferenceEquals(focused, top);
                if (free && back is Control { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }) back.Focus(last.How);
            }, DispatcherPriority.Input);
        };
    }

    /// <summary>A control that hides while it has the keys (a Cancel button shown only while work
    /// runs) hands them to <paramref name="next"/> once the hiding is done, so Tab stays in the sheet instead of the keys
    /// going nowhere. The ring comes along only if it had one; nothing moves if the keys went somewhere on purpose.</summary>
    public static void HandOnHide(Control hiding, Control next)
    {
        NavigationMethod how = NavigationMethod.Unspecified;
        hiding.AddHandler(InputElement.GotFocusEvent, (_, e) =>
            how = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional ? NavigationMethod.Tab : NavigationMethod.Unspecified,
            Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        hiding.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Visual.IsVisibleProperty || hiding.IsVisible) return;
            bool had = hiding.IsKeyboardFocusWithin;
            var top = TopLevel.GetTopLevel(hiding);
            Dispatcher.UIThread.Post(() =>
            {
                var focused = top?.FocusManager?.GetFocusedElement() as Visual;
                bool free = focused == null || ReferenceEquals(focused, top) || !focused.IsEffectivelyVisible
                    || ReferenceEquals(focused, hiding) || hiding.IsVisualAncestorOf(focused);
                if ((had || focused == null) && free && next is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }) next.Focus(how);
            }, DispatcherPriority.Input);
        };
    }

    /// <summary>When the control that has the keys inside the open
    /// <paramref name="view"/> turns off, hides or goes away with its row (Run while a run goes, a deleted row's
    /// button, Undo at the end of the steps), the keys go to <paramref name="pick"/>'s choice for it, with the ring
    /// when the lost control had it, rather than dropping to the window behind the sheet. <paramref name="pick"/> is
    /// handed the lost control (detached by then, its DataContext and Name still readable); null leaves the keys where
    /// they fell. A screen reader says the control the keys land on.</summary>
    public static void Rehome(Control view, Func<Control, Control?> pick)
    {
        Control? last = null;
        NavigationMethod how = NavigationMethod.Unspecified;
        bool queued = false;
        void Check()
        {
            queued = false;
            if (last is not { } lost || !view.IsEffectivelyVisible || TopLevel.GetTopLevel(view) is not { } top) return;
            // the keys are somewhere live (still here, or taken on purpose): left there. Gone, on the window itself, or on
            // a control now off or hidden (the question box just closed, giving them back to a button now off): rehomed
            var now = top.FocusManager?.GetFocusedElement() as Control;
            bool back = lost.IsEffectivelyEnabled && lost.IsEffectivelyVisible && lost.IsAttachedToVisualTree();
            if (now != null && !ReferenceEquals(now, top) && now.IsEffectivelyEnabled && now.IsEffectivelyVisible && now.IsAttachedToVisualTree())
            {
                // the keys are on a question over the sheet while the control under it went off (Reset all, then the
                // question): looked at again once the question lets them go, after the window gave them back
                if (!back && !ReferenceEquals(now, lost) && !view.IsVisualAncestorOf(now)) { now.LostFocus -= Released; now.LostFocus += Released; }
                return;
            }
            // a control that came back on by now (a quick run: Run off and on again) takes the keys back itself
            if ((back ? lost : pick(lost)) is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } target) target.Focus(how);
        }
        void Queue()
        {
            if (queued) return;
            queued = true;
            // after the layout that builds the new rows, so the next row's button is there to take the keys
            Dispatcher.UIThread.Post(Check, DispatcherPriority.Background);
        }
        void Released(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (sender is Control c) c.LostFocus -= Released;
            Queue();
        }
        void Watch(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == InputElement.IsEffectivelyEnabledProperty || e.Property == Visual.IsVisibleProperty) Queue();
        }
        void Gone(object? sender, VisualTreeAttachmentEventArgs e) => Queue();
        view.AddHandler(InputElement.GotFocusEvent, (_, e) =>
        {
            if (e.Source is not Control c || ReferenceEquals(c, last)) return;
            if (last != null) { last.PropertyChanged -= Watch; last.DetachedFromVisualTree -= Gone; }
            last = c;
            how = e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional || HowFocused(c) == NavigationMethod.Tab ? NavigationMethod.Tab : NavigationMethod.Unspecified;
            c.PropertyChanged += Watch;
            c.DetachedFromVisualTree += Gone;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // a sheet shown again starts fresh: the keys it held last time are not followed
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property != Visual.IsVisibleProperty || view.IsVisible || last == null) return;
            last.PropertyChanged -= Watch; last.DetachedFromVisualTree -= Gone;
            last = null;
        };
    }

    /// <summary>The control to Rehome to: the first of <paramref name="choices"/> that can take the keys.</summary>
    public static Control? FirstLive(params Control?[] choices) =>
        choices.FirstOrDefault(c => c is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true, Focusable: true } && c.IsAttachedToVisualTree());

    public static void FocusFirstOnShow(Control view)
    {
        if (!Register(view)) return;
        view.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Visual.IsVisibleProperty || !view.IsVisible) return;
            Dispatcher.UIThread.Post(() => FocusFirst(view), DispatcherPriority.Input);
        };
    }

    /// <summary>The keys into <paramref name="view"/>: the control named First, else the first box shown, else the
    /// choice that is on (with the ring only when the sheet was opened from the keyboard, U19); else, quietly, the
    /// first tick box or button.</summary>
    static void FocusFirst(Control view)
    {
        if (!view.IsEffectivelyVisible) return;
        var buttons = view.GetVisualDescendants().OfType<Button>().Where(c => c.IsEffectivelyEnabled && c.IsEffectivelyVisible).ToList();
        var first = (view.FindControl<Control>("First") is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } named ? named : null)
            ?? view.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(c => c.IsEffectivelyEnabled && c.IsEffectivelyVisible) as Control
            ?? buttons.FirstOrDefault(c => c.Classes.Contains("on"));
        if (first != null)
        {
            first.Focus(ShowMethod(view));
            (first as TextBox)?.SelectAll();
            return;
        }
        // nothing to type in: the keyboard goes in quietly (no ring, no tooltip until Tab is pressed)
        Control? quiet = view.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => c.IsEffectivelyEnabled && c.IsEffectivelyVisible)
            ?? (Control?)buttons.FirstOrDefault();
        quiet?.Focus(NavigationMethod.Unspecified);
    }
}
