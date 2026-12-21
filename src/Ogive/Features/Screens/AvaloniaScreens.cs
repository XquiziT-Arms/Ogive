using Avalonia;
using Avalonia.Controls;
using Ogive.Core;

namespace Ogive.Features.Screens;

/// <summary>The system's monitors as <see cref="ScreenFit"/> reads them (pixels, each with its own scale).
/// Empty when the system tells none (the headless tests), and the places are then only made whole.</summary>
public sealed class AvaloniaScreens(TopLevel top) : IScreenList
{
    public IReadOnlyList<ScreenInfo> All
    {
        get
        {
            try
            {
                return top.Screens?.All.Select(s => new ScreenInfo(Box(s.Bounds), Box(s.WorkingArea), s.Scaling, s.IsPrimary)).ToList() ?? [];
            }
            catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("screens", e); return []; }
        }
    }

    static PixelBox Box(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);
}
