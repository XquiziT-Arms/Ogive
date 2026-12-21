using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The text size. The window's whole content sits in <c>Scaled</c>, a layout
/// transform, so at 150 % every page is laid out in two thirds of the room and drawn half as large again: the layouts
/// reflow rather than grow off the edge. The size is held down while the window is too small to give the pages
/// <see cref="PageFloor"/> of room at it (the pages never scroll because of the text size). In a window smaller
/// than <see cref="Least"/> (a 1080p screen at 250 %) it goes under 100 %, so the pages and sheets keep 960 × 540.</summary>
public sealed partial class MainWindow
{
    double _scale = 1;
    // One transform, its value changed in place, and the pop-ups' styles added once and bound to
    // PopupFontSize. A drag of the window's edge below its least size changes the size drawn with every pixel; it used
    // to build a new transform and take the styles off and on again each time, which styled the whole window again
    // (and remade Batch's rows' panel). Now a resize, a text size and a display scale change only values.
    readonly ScaleTransform _transform = new(1, 1);

    /// <summary>The size the window is drawn at now (tests).</summary>
    public double DrawnScale => _scale;

    public static readonly StyledProperty<object?> PopupFontSizeProperty =
        AvaloniaProperty.Register<MainWindow, object?>(nameof(PopupFontSize), AvaloniaProperty.UnsetValue);

    /// <summary>The words' size in the tips, drop-down lists and menus: unset at 100 % (their own size, as always),
    /// else 13 × the size drawn.</summary>
    public object? PopupFontSize
    {
        get => GetValue(PopupFontSizeProperty);
        set => SetValue(PopupFontSizeProperty, value);
    }

    /// <summary>Called from the constructor: the size follows the prefs and the window's room.</summary>
    void FollowTextScale()
    {
        Styles.Add(PopupStyles());
        SizeChanged += (_, _) => ApplyTextScale();
    }

    /// <summary>Draws the window at the user's text size, as far as its room allows; the shell hears the size drawn.</summary>
    internal void ApplyTextScale()
    {
        if (Shell is not { } shell) return;
        var size = ClientSize;
        double s = TextScale.Effective(shell.TextScale, size.Width, size.Height, PageFloor.Width, PageFloor.Height, Least.Width, Least.Height);
        shell.EffectiveScale = s;
        if (Math.Abs(s - _scale) < 1e-9 && (s == 1) == (Scaled.LayoutTransform == null)) return;
        _scale = s;
        if (s == 1) Scaled.LayoutTransform = null;
        else
        {
            _transform.ScaleX = _transform.ScaleY = s;
            if (!ReferenceEquals(Scaled.LayoutTransform, _transform)) Scaled.LayoutTransform = _transform;
        }
        object popup = s == 1 ? AvaloniaProperty.UnsetValue : Math.Round(13 * s, 1);
        if (!Equals(PopupFontSize, popup)) PopupFontSize = popup;
        FitTitleBar();
        FitPages();
        Avalonia.Threading.Dispatcher.UIThread.Post(PlaceToast, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Tips, drop-down lists and menus open in their own windows, outside the transform: their words are set
    /// larger (or smaller) in step (their own drawings stay as they are). At 100 % the binding gives nothing, so they
    /// look as they always did. Added once; only <see cref="PopupFontSize"/> changes.</summary>
    Styles PopupStyles() =>
    [
        Font<ToolTip>(),
        Font<ComboBoxItem>(),
        Font<MenuItem>(),
        Font<FlyoutPresenter>(),
        Font<MenuFlyoutPresenter>(),
    ];

    Style Font<T>() where T : Control => new(x => x.OfType<T>())
    {
        Setters = { new Setter(TemplatedControl.FontSizeProperty, new Avalonia.Data.Binding(nameof(PopupFontSize)) { Source = this }) },
    };

    /// <summary>A key as the shortcuts know it: the number pad's plus, minus and nought are the row's.</summary>
    static Key ShortcutKey(Key k) => k switch
    {
        Key.Add => Key.OemPlus,
        Key.Subtract => Key.OemMinus,
        Key.NumPad0 => Key.D0,
        _ => k,
    };
}
