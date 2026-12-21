using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Ogive.Controls;

/// <summary>What a <see cref="ScrubField"/> edits.</summary>
public interface IScrubValue : INotifyPropertyChanged
{
    string Label { get; }
    string Text { get; }
    string UnitLabel { get; }
    string? Hint { get; }
    /// <summary>Moves the value by a number of steps (fractions allowed).</summary>
    void Nudge(double steps);
    /// <summary>Takes typed text; false when it is not a number.</summary>
    bool Commit(string text);
    /// <summary>Groups a drag into one undo step.</summary>
    IDisposable BeginScrub();

    // What a screen reader is told beyond the text (all optional: a row that gives none is read and set as text).
    /// <summary>The value as a number in the unit shown; null for a choice or a value not given yet.</summary>
    double? Number => null;
    /// <summary>The range the number can be set within, in the unit shown; null where there is none to give.</summary>
    double? Minimum => null;
    double? Maximum => null;
    /// <summary>One step of an arrow key, in the unit shown.</summary>
    double? SmallChange => null;
}

/// <summary>A number you can drag. Drag sideways to scrub (Shift = ten times coarser, Alt = ten times finer), click
/// to type, Up/Down to step. One row: label on the left, value and unit on the right.</summary>
public sealed class ScrubField : Border
{
    public static readonly StyledProperty<IScrubValue?> FieldProperty = AvaloniaProperty.Register<ScrubField, IScrubValue?>(nameof(Field));

    const double PixelsPerStep = 4;
    readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _value = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock _unit = new() { VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Around the unit: a plain place for a unit, a small pill for a note such as "default" (which is not one).</summary>
    readonly Border _unitBox = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    readonly TextBox _edit = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
    // The text the box was opened with, and whether the user changed it since; a box left as it was
    // opened commits nothing (no "User entered" mark, no undo step, no save), as GMP's Text setter does
    string _opened = "";
    bool _typed, _setting;
    Point _start;
    bool _pressed, _scrubbing;
    double _applied;
    IDisposable? _group;

    public ScrubField()
    {
        Classes.Add("scrub");
        _label.Classes.Add("scrub-label");
        _value.Classes.Add("scrub-value");
        _unit.Classes.Add("scrub-unit");
        _edit.Classes.Add("scrub-edit");
        var grid = new Grid { ColumnDefinitions = new("*,Auto,Auto") };
        Grid.SetColumn(_value, 1);
        Grid.SetColumn(_edit, 1);
        _unitBox.Classes.Add("scrub-unitbox");
        _unitBox.Child = _unit;
        var unitPlace = new Panel { Children = { _unitBox } };
        unitPlace.Classes.Add("scrub-unitplace");
        Grid.SetColumn(unitPlace, 2);
        grid.Children.Add(_label);
        grid.Children.Add(_value);
        grid.Children.Add(_edit);
        grid.Children.Add(unitPlace);
        Child = grid;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        _edit.KeyDown += EditKeyDown;
        _edit.LostFocus += (_, _) => EndEdit(true);
        _edit.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !_setting) _typed = true; };
    }

    public IScrubValue? Field { get => GetValue(FieldProperty); set => SetValue(FieldProperty, value); }

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        Field is { Number: not null, Minimum: { } lo, Maximum: { } hi } && double.IsFinite(lo) && double.IsFinite(hi) && hi > lo
            ? new ScrubFieldRangePeer(this) : new ScrubFieldPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != FieldProperty) return;
        if (change.OldValue is IScrubValue old) old.PropertyChanged -= FieldChanged;
        if (change.NewValue is IScrubValue now) now.PropertyChanged += FieldChanged;
        Show();
    }

    void FieldChanged(object? sender, PropertyChangedEventArgs e) => Show();

    void Show()
    {
        var f = Field;
        _label.Text = f?.Label ?? "";
        _value.Text = f?.Text ?? "";
        _unit.Text = f?.UnitLabel ?? "";
        _unitBox.Classes.Set("note", f != null && f.UnitLabel.Length > 0 && f.UnitLabel == Ogive.Core.Loc.T("Fields.Default"));
        ToolTip.SetTip(this, Tip(f?.Hint));
        // what a screen reader says for the row: the input's name; its value and unit come from the peer
        Avalonia.Automation.AutomationProperties.SetName(this, f?.Label ?? "");
        Avalonia.Automation.AutomationProperties.SetHelpText(this, f?.Hint ?? "");
        if (Avalonia.Automation.Peers.ControlAutomationPeer.FromElement(this) is ScrubFieldPeer peer) peer.Changed(f);
    }

    string? _tipText;
    object? _tip;

    /// <summary>The hover tip: the first line (the input's full name) in bold, the rest wrapped below it. Kept while
    /// the text is the same, so an open tip does not flicker as the value steps.</summary>
    object? Tip(string? text)
    {
        if (text == _tipText) return _tip;
        _tipText = text;
        _tip = TipContent.Of(text);
        return _tip;
    }

    /// <summary>The tip shows on keyboard focus too (<see cref="KeyboardTips"/>); it goes when the focus leaves or typing starts.</summary>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        ToolTip.SetIsOpen(this, false);
    }

    // ── scrubbing ────────────────────────────────────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_edit.IsVisible || Field == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = true;
        _scrubbing = false;
        _applied = 0;
        _start = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pressed || Field is not { } f) return;
        double dx = e.GetPosition(this).X - _start.X;
        if (!_scrubbing)
        {
            if (Math.Abs(dx) < 3) return;
            _scrubbing = true;
            _group = f.BeginScrub();
            Classes.Set("scrubbing", true);
        }
        double scale = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0.1 : 1;
        double steps = Math.Truncate(dx / PixelsPerStep);
        if (steps == _applied) return;
        f.Nudge((steps - _applied) * scale);
        _applied = steps;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed) return;
        _pressed = false;
        // read before letting go: giving up the capture raises capture-lost, which ends the scrub (so a drag would
        // otherwise end by opening the box for typing)
        bool scrubbed = _scrubbing;
        e.Pointer.Capture(null);
        if (scrubbed) EndScrub();
        else BeginEdit();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressed = false;
        if (_scrubbing) EndScrub();
    }

    void EndScrub()
    {
        _scrubbing = false;
        Classes.Set("scrubbing", false);
        _group?.Dispose();
        _group = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Field is not { } f || _edit.IsVisible) return;
        double scale = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 0.1 : 1;
        switch (e.Key)
        {
            case Key.Up or Key.Right: f.Nudge(scale); e.Handled = true; break;
            case Key.Down or Key.Left: f.Nudge(-scale); e.Handled = true; break;
            case Key.Enter or Key.F2: BeginEdit(); e.Handled = true; break;
        }
    }

    // ── typing ───────────────────────────────────────────────────────────────────────────────────────────────

    public void BeginEdit()
    {
        if (Field is not { } f) return;
        ToolTip.SetIsOpen(this, false);
        Opened(Ogive.Core.Format.Editable(f.Text));
        _typed = false;
        _value.IsVisible = false;
        _edit.IsVisible = true;
        Classes.Set("editing", true);
        _edit.Focus();
        _edit.SelectAll();
    }

    void EditKeyDown(object? sender, KeyEventArgs e)
    {
        double scale = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        switch (e.Key)
        {
            case Key.Enter: EndEdit(true); Focus(); e.Handled = true; break;
            case Key.Escape: EndEdit(false); Focus(); e.Handled = true; break;
            case Key.Up or Key.Down when Field is { } f:
                f.Commit(_edit.Text ?? "");
                f.Nudge(e.Key == Key.Up ? scale : -scale);
                Opened(Ogive.Core.Format.Editable(f.Text));
                _typed = false;
                _edit.SelectAll();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Puts the shown value in the box without counting it as typed.</summary>
    void Opened(string text)
    {
        _setting = true;
        try { _edit.Text = _opened = text; }
        finally { _setting = false; }
    }

    /// <summary>True when the user changed the box since it was opened: typing the same digits back over a changed
    /// text still counts (GMP marks it), only a box left untouched does not.</summary>
    /// <summary>The box typed in (for tests).</summary>
    internal TextBox Box => _edit;

    internal bool Typed => _typed || (_edit.Text ?? "") != _opened;

    void EndEdit(bool commit)
    {
        if (!_edit.IsVisible) return;
        _edit.IsVisible = false;
        _value.IsVisible = true;
        Classes.Set("editing", false);
        if (commit && Typed) Field?.Commit(_edit.Text ?? "");
        Show();
    }
}

/// <summary>A tip of several lines: the first, a title, in bold when more follow; all wrapped to a readable width.</summary>
public static class TipContent
{
    public static object? Of(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Split('\n');
        if (lines.Length == 1) return text;
        var panel = new StackPanel { Spacing = 3, MaxWidth = 340 };
        for (int i = 0; i < lines.Length; i++)
            panel.Children.Add(new TextBlock { Text = lines[i], TextWrapping = TextWrapping.Wrap, FontWeight = i == 0 ? FontWeight.SemiBold : FontWeight.Normal });
        return panel;
    }
}
