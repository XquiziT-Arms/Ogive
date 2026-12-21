using Avalonia.Controls;

namespace Ogive.Features.Screens;

/// <summary>The canvas's sensitivity view as two tiles (<see cref="ScreenTiles.Add"/>):
/// peak pressure over powder temperature, and what moves the result (each input alone). Each keeps the sweep running
/// while it is shown (<see cref="Canvas.CanvasViewModel.WatchSense"/>), so it follows the open load with the canvas on
/// any view.</summary>
static class SenseTiles
{
    internal static void AddTo()
    {
        ScreenTiles.Add(new("sense.temperature", "Fields.PowderTemperature", "sliders",
            c => Watched(ChartTile.Of(c.Shell.Canvas, "Fields.PowderTemperature", "SenseChartCaption", "SenseChart", "Sense.Sensitivity",
                sidePath: "SenseLimitText"), c)));
        ScreenTiles.Add(new("sense.inputs", "Sense.WhatMovesTheResult", "sliders",
            c => Watched(new SenseTile { DataContext = c.Shell.Canvas }, c), Width: 640, Height: 560));
    }

    static Control Watched(Control tile, TileContext c)
    {
        IDisposable? watch = null;
        tile.AttachedToVisualTree += (_, _) => { watch?.Dispose(); watch = c.Shell.Canvas.WatchSense(); };
        tile.DetachedFromVisualTree += (_, _) => { watch?.Dispose(); watch = null; };
        return tile;
    }
}
