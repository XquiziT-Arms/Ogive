using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>GMP's ★ assistants are orange (<see cref="Palette.Star"/>) on the canvas and in the search box,
/// in both themes; a step toward the text colour under the pointer, ghost when disabled; the bore area's ruler and the
/// search box's other icons keep their colours.</summary>
public sealed class StarUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    static Color Of(Icon i) => Assert.IsAssignableFrom<ISolidColorBrush>(i.Foreground).Color;

    static (MainWindow, ShellViewModel) Open(ThemeVariant theme)
    {
        var shell = TestHome.Shell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900, RequestedThemeVariant = theme };
        window.Show();
        Settle();
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
        Settle();
        return (window, shell);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void The_canvas_stars_are_orange_hover_a_step_and_the_ruler_keeps_its_colour(string theme)
    {
        HeadlessUi.Run(() =>
        {
            var p = theme == "dark" ? Palette.Dark : Palette.Light;
            var (window, shell) = Open(theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light);
            using var _ = shell;
            var icons = window.GetVisualDescendants().OfType<Icon>().Where(i => i.IsEffectivelyVisible).ToList();
            var stars = icons.Where(i => i.Kind == "star").ToList();
            Assert.NotEmpty(stars);
            Assert.All(stars, s => Assert.Equal(p.Star, Of(s)));
            var ruler = icons.FirstOrDefault(i => i.Kind == "ruler" && i.FindAncestorOfType<Button>() is { } b && b.Classes.Contains("icon"));
            if (ruler != null) Assert.NotEqual(p.Star, Of(ruler));

            // under the pointer: a step toward the text colour, still orange
            var star = stars[0];
            var button = star.FindAncestorOfType<Button>()!;
            var centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(centre);
            Settle();
            Assert.Equal(p.StarHover, Of(star));
            window.MouseMove(new Point(1, 1));
            Settle();
            Assert.Equal(p.Star, Of(star));

            // a disabled button's star is ghost, like its text would be
            button.IsEnabled = false;
            Settle();
            Assert.Equal(p.TextGhost, Of(star));
            button.IsEnabled = true;
            Settle();
            Assert.Equal(p.Star, Of(star));
            window.Close();
        });
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void The_search_boxs_assistants_are_orange_and_its_other_icons_muted(string theme)
    {
        HeadlessUi.Run(() =>
        {
            var p = theme == "dark" ? Palette.Dark : Palette.Light;
            var (window, shell) = Open(theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light);
            using var _ = shell;
            shell.ShowPalette();
            Settle();
            shell.Palette.Query = Loc.T("Assist.PcdTitle");
            Settle();
            var view = window.GetVisualDescendants().OfType<Ogive.Features.Palette.PaletteView>().First();
            var icons = view.GetVisualDescendants().OfType<Icon>().Where(i => i.IsEffectivelyVisible && i.Classes.Contains("listicon")).ToList();
            var stars = icons.Where(i => i.Kind == "star").ToList();
            Assert.NotEmpty(stars);
            Assert.All(stars, s => Assert.Equal(p.Star, Of(s)));
            shell.Palette.Query = "";
            Settle();
            var others = view.GetVisualDescendants().OfType<Icon>().Where(i => i.IsEffectivelyVisible && i.Classes.Contains("listicon") && i.Kind != "star").ToList();
            Assert.NotEmpty(others);
            Assert.All(others, o => Assert.Equal(p.TextMuted, Of(o)));
            shell.Palette.Close();
            window.Close();
        });
    }
}
