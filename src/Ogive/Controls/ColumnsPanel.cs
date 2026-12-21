using Avalonia;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>Its children side by side in equal columns while each column has <see cref="MinColumnWidth"/>, and
/// one under the other when the room is narrower (the keyboard sheet at 150 and 200 % text, where two columns would
/// leave the keys no room). A column with nothing in it takes no room.</summary>
public sealed class ColumnsPanel : Panel
{
    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<ColumnsPanel, double>(nameof(MinColumnWidth), 300);

    static ColumnsPanel() => AffectsMeasure<ColumnsPanel>(MinColumnWidthProperty);

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    /// <summary>Whether the children stand side by side at this width.</summary>
    public bool SideBySide(double width) => Children.Count > 1 && !double.IsInfinity(width) && width >= Children.Count * MinColumnWidth;

    bool _side;

    protected override Size MeasureOverride(Size available)
    {
        _side = SideBySide(available.Width);
        double w = 0, h = 0;
        if (_side)
        {
            var each = new Size(available.Width / Children.Count, double.PositiveInfinity);
            foreach (var c in Children) { c.Measure(each); h = Math.Max(h, c.DesiredSize.Height); }
            return new Size(available.Width, h);
        }
        foreach (var c in Children)
        {
            c.Measure(new Size(available.Width, double.PositiveInfinity));
            w = Math.Max(w, c.DesiredSize.Width);
            h += c.DesiredSize.Height;
        }
        return new Size(double.IsInfinity(available.Width) ? w : available.Width, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0, x = 0, each = Children.Count > 0 ? final.Width / Children.Count : final.Width;
        foreach (var c in Children)
        {
            if (_side) { c.Arrange(new Rect(x, 0, each, final.Height)); x += each; }
            else { c.Arrange(new Rect(0, y, final.Width, c.DesiredSize.Height)); y += c.DesiredSize.Height; }
        }
        return final;
    }
}
