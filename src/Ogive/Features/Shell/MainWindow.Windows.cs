using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ogive.Features.Shell;

/// <summary>The window moved to a screen with another scale (a laptop at 150 % and a monitor at
/// 100 %). Windows keeps the window's size in pixels across the move by default, and Avalonia rescales it, so a window
/// that fitted the first screen can stand over the edge of the second; it is fitted to the new screen's work area again,
/// its least size cut to that screen's work area (and grown back to it when there is room), and what the controls draw themselves (the
/// charts) is drawn again at the new scale.</summary>
public sealed partial class MainWindow
{
    double _scaling;

    /// <summary>Where the window goes and how large it is after a move to a screen with <paramref name="work"/> as its
    /// work area (in pixels) at <paramref name="scaling"/>: no larger than the work area, its least size cut to it, and
    /// moved in so the whole window is on the screen (its top-left corner first, so the title bar can always be
    /// reached). Sizes are in the window's own units, positions in pixels.</summary>
    public static (PixelPoint Position, Size Size, Size Least) DpiMove(PixelPoint position, Size size, PixelRect work,
        double scaling, Size least)
    {
        if (work.Width <= 0 || work.Height <= 0 || !(scaling > 0) || !double.IsFinite(scaling)) return (position, size, least);
        var area = new Size(work.Width / scaling, work.Height / scaling);
        // (nit): the least size is cut to the new screen's area, not to the window's size, so a window let
        // go below its least size on a 1080p screen at 250 % (768 × 412) grows back to it on a screen with room
        var cut = new Size(Math.Min(least.Width, area.Width), Math.Min(least.Height, area.Height));
        var fitted = new Size(Math.Max(Math.Min(size.Width, area.Width), cut.Width), Math.Max(Math.Min(size.Height, area.Height), cut.Height));
        int w = (int)Math.Ceiling(fitted.Width * scaling), h = (int)Math.Ceiling(fitted.Height * scaling);
        int x = Math.Max(work.X, Math.Min(position.X, work.Right - w));
        int y = Math.Max(work.Y, Math.Min(position.Y, work.Bottom - h));
        return (new PixelPoint(x, y), fitted, cut);
    }

    /// <summary>Called once from the constructor: follows the scale of the screen the window is on.</summary>
    void FollowScaling()
    {
        Opened += (_, _) => _scaling = RenderScaling;
        ScalingChanged += (_, _) =>
        {
            double now = RenderScaling;
            if (Math.Abs(now - _scaling) < 0.001) return;
            _scaling = now;
            Rescaled();
        };
    }

    /// <summary>The window is on a screen with another scale: fitted to it, and drawn again.</summary>
    void Rescaled()
    {
        if (WindowState == WindowState.Normal && (Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            var (position, size, least) = DpiMove(Position, new Size(Width, Height), screen.WorkingArea, screen.Scaling, Least);
            (MinWidth, MinHeight) = (least.Width, least.Height);
            if (Math.Abs(size.Width - Width) > 0.5) Width = size.Width;
            if (Math.Abs(size.Height - Height) > 0.5) Height = size.Height;
            if (position != Position) Position = position;
        }
        ApplyTextScale();   // the size drawn follows the new room at once (nit)
        foreach (var v in this.GetVisualDescendants()) v.InvalidateVisual();
    }
}
