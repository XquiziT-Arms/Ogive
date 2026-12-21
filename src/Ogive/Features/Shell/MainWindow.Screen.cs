using Avalonia;
using Avalonia.Controls;

namespace Ogive.Features.Shell;

/// <summary>The window opens inside the screen. Its design size (1440 × 900) and its least size are cut
/// to the screen's work area (the screen less the taskbar or the Dock, in the window's own units), so at 150 %, 200 % or
/// 250 % on a small screen it opens whole, centred, and can still be made smaller than the screen.</summary>
public sealed partial class MainWindow
{
    /// <summary>The opening size and least size for a work area, all in the window's own units (DIP).</summary>
    public static (Size Size, Size Least) Opening(Size design, Size least, Size work)
    {
        if (work.Width <= 0 || work.Height <= 0) return (design, least);
        var size = new Size(Math.Min(design.Width, work.Width), Math.Min(design.Height, work.Height));
        return (size, new Size(Math.Min(least.Width, size.Width), Math.Min(least.Height, size.Height)));
    }

    /// <summary>The work area of the screen the window opens on, in its own units; empty when no screen is known.</summary>
    Size WorkArea()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is not { Scaling: > 0 }) return default;
        return new Size(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling);
    }

    /// <summary>The least window size: the whole of a 1080p screen at 200 % (960 × 540). The work area there is shorter
    /// (about 516 above the taskbar), so on such a screen the window reaches under the taskbar rather than going below
    /// this size. Below <see cref="PageFloor"/> the pages scroll and the places show their icons
    /// only.</summary>
    public static readonly Size Least = new(960, 540);

    /// <summary>The least window size the pages are laid out for (the work area of a 1080p screen at 150 %); in a smaller
    /// window they keep this size and scroll, so nothing is cut or squeezed out of reach.</summary>
    public static readonly Size PageFloor = new(1280, 672);

    /// <summary>The canvas needs more height than the other pages: its charts, the barrel-time strip and the
    /// sensitivity bars sit under the hero numbers. Below this height it scrolls rather than squash them.</summary>
    public const double CanvasFloorHeight = 800;

    /// <summary>The least window height a page is laid out for.</summary>
    public static double FloorHeight(Page page) => page == Page.Canvas ? CanvasFloorHeight : PageFloor.Height;

    double Floor() => DataContext is ShellViewModel { Page: var page } ? FloorHeight(page) : PageFloor.Height;

    /// <summary>Gives the pages the room of the scroller they sit in, never less than <see cref="PageFloor"/> less the bar
    /// and the tabs above them: a size, not infinity, so the lists and charts inside keep their own scrolling.</summary>
    void FitPages()
    {
        double top = PageScroll.TranslatePoint(default, Root)?.Y ?? 0;   // In the scaled content's own units
        var view = PageScroll.Bounds.Size;
        double width = Math.Max(view.Width, PageFloor.Width), height = Math.Max(view.Height, Floor() - top);
        if (Math.Abs(Pages.Width - width) > 0.5 || double.IsNaN(Pages.Width)) Pages.Width = width;
        if (Math.Abs(Pages.Height - height) > 0.5 || double.IsNaN(Pages.Height)) Pages.Height = height;
    }

    /// <summary>Whether the pages are larger than the window shows and scroll (tests).</summary>
    public bool PagesScroll => Pages.Width > PageScroll.Bounds.Width + 0.5 || Pages.Height > PageScroll.Bounds.Height + 0.5;

    /// <summary>Cuts the size from the XAML to the work area (before the window shows; the shots and the tests set their
    /// own size afterwards).</summary>
    void FitToScreen()
    {
        var (size, least) = Opening(new Size(Width, Height), Least, WorkArea());
        (MinWidth, MinHeight, Width, Height) = (least.Width, least.Height, size.Width, size.Height);
        (Pages.Width, Pages.Height) = (Math.Max(Width, PageFloor.Width), Math.Max(Height, PageFloor.Height));
        PageScroll.SizeChanged += (_, _) => FitPages();
        // a page with another floor (the canvas) refits when it is shown
        System.ComponentModel.PropertyChangedEventHandler pageShown = (_, e) => { if (e.PropertyName is nameof(ShellViewModel.Page) or null) FitPages(); };
        ShellViewModel? watched = null;
        DataContextChanged += (_, _) =>
        {
            if (watched != null) watched.PropertyChanged -= pageShown;
            watched = DataContext as ShellViewModel;
            if (watched != null) watched.PropertyChanged += pageShown;
            FitPages();
        };
    }
}
