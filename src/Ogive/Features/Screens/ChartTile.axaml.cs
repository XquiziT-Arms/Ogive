using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Screens;

/// <summary>A curve of the canvas (or any view model with a chart) on its own, for a popped-out window or
/// the wall. Bound to the same view model as the canvas, so it changes with the open load.</summary>
public sealed partial class ChartTile : UserControl
{
    string _headingKey = "", _nameKey = "";
    string? _captionKey;

    public ChartTile()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => { Loc.Changed += Relocalize; Relocalize(); };
        DetachedFromVisualTree += (_, _) => Loc.Changed -= Relocalize;
    }

    /// <summary>A tile of <paramref name="source"/>'s chart at <paramref name="chartPath"/>: its heading, its caption (a
    /// property at <paramref name="captionPath"/>, or a fixed text at <paramref name="captionKey"/>) and an optional line at
    /// the right (<paramref name="sidePath"/>); <paramref name="nameKey"/> is what a screen reader says for the chart.</summary>
    public static ChartTile Of(object source, string headingKey, string? captionPath, string chartPath, string nameKey,
        string? sidePath = null, string? captionKey = null)
    {
        var tile = new ChartTile { DataContext = source, _headingKey = headingKey, _nameKey = nameKey, _captionKey = captionKey };
        tile.Chart.Bind(CurveChart.ModelProperty, new ReflectionBinding(chartPath));
        if (captionPath != null) tile.Caption.Bind(TextBlock.TextProperty, new ReflectionBinding(captionPath));
        if (sidePath != null)
        {
            tile.Side.Bind(TextBlock.TextProperty, new ReflectionBinding(sidePath));
            tile.Side.Bind(ToolTip.TipProperty, new ReflectionBinding(sidePath));
        }
        tile.Relocalize();
        return tile;
    }

    void Relocalize()
    {
        Heading.Text = Loc.T(_headingKey);
        if (_captionKey != null) Caption.Text = Loc.T(_captionKey);
        Avalonia.Automation.AutomationProperties.SetName(Chart, Loc.T(_nameKey));
        Chart.InvalidateVisual();
    }
}
