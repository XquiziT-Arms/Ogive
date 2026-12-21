using Avalonia;
using Avalonia.Controls;

namespace Ogive.Design;

/// <summary>A row of equal shares, like a one-row UniformGrid, until a child's text needs more than its share
/// (a long word in another language); then each child gets its own width and the spare room is split evenly.</summary>
public sealed class EvenRow : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int n = Children.Count;
        if (n == 0) return finalSize;
        double share = finalSize.Width / n, wanted = 0;
        bool even = true;
        foreach (var child in Children)
        {
            wanted += child.DesiredSize.Width;
            if (child.DesiredSize.Width > share + 0.5) even = false;
        }
        double spare = Math.Max(0, finalSize.Width - wanted) / n, squeeze = wanted > finalSize.Width ? finalSize.Width / wanted : 1, x = 0;
        foreach (var child in Children)
        {
            double w = even ? share : child.DesiredSize.Width * squeeze + spare;
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w;
        }
        return finalSize;
    }
}
