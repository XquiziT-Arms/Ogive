using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Shell;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests;

/// <summary>At 150 %, 200 % and 250 % a laptop's work area is smaller than the 1440 × 900 window, and the
/// least size (1120 × 700) was larger than some of them. The window now opens cut to the work area, its least size is
/// 960 × 540 (a 1080p screen at 200 %), the pages keep the size they are laid out for (1280 × 672) and scroll below it,
/// and the bar's places show their icons only when their words leave no room. The words themselves are checked with the
/// real font by the self-test (scenes floor-* and least-*) and by the shots <c>--fit</c> at those sizes.</summary>
public sealed class WindowFitUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    public static TheoryData<double, double> WorkAreas() => new()
    {
        { 1536, 816 },   // 1920 × 1080 at 125 %, a 4K screen's 3840 × 2160 at 250 %, less the taskbar
        { 1280, 672 },   // 1920 × 1080 at 150 %
        { 960, 540 },    // 1920 × 1080 at 200 %
        { 2560, 1400 },  // a large screen: nothing is cut
    };

    [Theory]
    [MemberData(nameof(WorkAreas))]
    public void The_window_opens_inside_the_work_area_and_can_be_made_smaller(double w, double h)
    {
        var (size, least) = MainWindow.Opening(new Size(1440, 900), MainWindow.Least, new Size(w, h));
        Assert.True(size.Width <= w && size.Height <= h, $"{size} in {w} × {h}");
        Assert.Equal(Math.Min(1440, w), size.Width);
        Assert.Equal(Math.Min(900, h), size.Height);
        Assert.True(least.Width <= size.Width && least.Height <= size.Height);
        Assert.True(least.Width <= 960 && least.Height <= 540);
    }

    [Fact]
    public void A_screen_smaller_than_the_least_size_lowers_it()
    {
        var (size, least) = MainWindow.Opening(new Size(1440, 900), MainWindow.Least, new Size(800, 450));
        Assert.Equal(new Size(800, 450), size);
        Assert.Equal(new Size(800, 450), least);
        // no screen known: the window keeps its own sizes
        Assert.Equal((new Size(1440, 900), MainWindow.Least), MainWindow.Opening(new Size(1440, 900), MainWindow.Least, default));
    }

    [Fact]
    public void The_least_size_fits_a_1080p_screen_at_200_percent()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell };
            Assert.True(window.MinWidth <= 960 && window.MinHeight <= 540, $"{window.MinWidth} × {window.MinHeight}");
            window.Close();
        });
    }

    [Theory]
    [InlineData(960, 540, true)]
    [InlineData(1280, 600, true)]
    [InlineData(1280, 672, true)]    // 150 %: the canvas scrolls a little rather than squash its charts
    [InlineData(1440, 900, false)]
    [InlineData(2400, 1300, false)]
    public void The_pages_scroll_only_below_the_size_they_are_laid_out_for(int width, int height, bool scroll)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = width, Height = height };
            window.Show();
            Settle();
            Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
            Settle();
            var scroller = window.FindControl<ScrollViewer>("PageScroll")!;
            var pages = window.FindControl<Panel>("Pages")!;
            double top = scroller.TranslatePoint(default, window)!.Value.Y;
            Assert.Equal(scroll, window.PagesScroll);
            // a size, never infinity, so the lists and charts in the pages keep their own scrolling
            Assert.True(double.IsFinite(pages.Bounds.Height) && double.IsFinite(pages.Bounds.Width));
            Assert.True(pages.Bounds.Width >= Math.Max(scroller.Bounds.Width, MainWindow.PageFloor.Width) - 0.5);
            Assert.True(pages.Bounds.Height >= Math.Max(scroller.Bounds.Height, MainWindow.FloorHeight(Page.Canvas) - top) - 0.5);
            if (!scroll) Assert.Equal(scroller.Bounds.Size, pages.Bounds.Size);
            // the ladder is laid out for less height than the canvas
            shell.Page = Page.Ladder;
            Settle();
            Assert.True(pages.Bounds.Height >= Math.Max(scroller.Bounds.Height, MainWindow.PageFloor.Height - top) - 0.5);
            Assert.True(pages.Bounds.Height < Math.Max(scroller.Bounds.Height, MainWindow.FloorHeight(Page.Canvas) - top) - 0.5
                || scroller.Bounds.Height >= MainWindow.FloorHeight(Page.Canvas) - top);
            shell.Page = Page.Canvas;
            Settle();
            // the window grows again: the pages follow it
            window.Width = 2600;
            window.Height = 1400;
            Settle();
            Assert.False(window.PagesScroll);
            Assert.Equal(scroller.Bounds.Size, pages.Bounds.Size);
            window.Close();
        });
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("mac")]
    public void A_narrow_window_shows_the_places_as_icons_with_their_words_in_the_tooltip(string chrome)
    {
        HeadlessUi.Run(() =>
        {
            var was = MainWindow.Chrome;
            MainWindow.Chrome = chrome;
            try
            {
                Loc.Use("de");
                using var shell = TestHome.Shell();
                var window = new MainWindow { DataContext = shell, Width = 2600, Height = 900 };
                window.Show();
                Settle();
                Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
                Settle();
                var buttons = window.FindControl<Control>("Places")!.GetVisualDescendants().OfType<Button>().ToList();
                Assert.Equal(4, buttons.Count);
                TextBlock Words(Button b) => b.GetVisualDescendants().OfType<TextBlock>().First();
                Assert.False(window.PlacesNarrow);
                Assert.All(buttons, b => Assert.True(Words(b).IsVisible));

                window.Width = MainWindow.Least.Width;
                Settle();
                Assert.True(window.PlacesNarrow);
                Assert.All(buttons, b =>
                {
                    Assert.False(Words(b).IsVisible);
                    Assert.Equal(Words(b).Text, ToolTip.GetTip(b));
                });
                // that the bar's parts do not run into each other needs the real font: the self-test's least-* scenes and
                // the shots --fit check it (FitAudit.Bar); headless letters are much wider than Inter's
                // the places still go where they say
                buttons[1].Command!.Execute(buttons[1].CommandParameter);
                Settle();
                Assert.Equal(Page.Ladder, shell.Page);

                window.Width = 2600;
                Settle();
                Assert.False(window.PlacesNarrow);
                Assert.All(buttons, b => { Assert.True(Words(b).IsVisible); Assert.Null(ToolTip.GetTip(b)); });
                window.Close();
            }
            finally
            {
                MainWindow.Chrome = was;
                Loc.Use("en");
            }
        });
    }
}
