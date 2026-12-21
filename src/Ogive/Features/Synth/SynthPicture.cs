using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Ogive.Controls;
using Ogive.Design;

namespace Ogive.Features.Synth;

/// <summary>The pictures in the HTML export of the synthesis results (GMP puts a diagram per result there): the
/// result's pressure and velocity charts, stacked, drawn on light paper like the load card.</summary>
public static class SynthPicture
{
    /// <summary>Lays the charts out inside <paramref name="host"/> (a panel of the window, so the app's styles reach
    /// them), draws them twice the size for sharpness and takes them out again. Null when nothing could be drawn.</summary>
    public static byte[]? Draw(Panel host, ChartModel pressure, ChartModel velocity, int width, int height)
    {
        if (width <= 0 || height <= 0 || pressure.X.Length == 0) return null;
        bool motion = Tokens.Motion;
        Tokens.Motion = false;
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,*"), Margin = new Thickness(width < 300 ? 2 : 8) };
        grid.Children.Add(new CurveChart { Model = pressure });
        var v = new CurveChart { Model = velocity };
        Grid.SetRow(v, 1);
        grid.Children.Add(v);
        var paper = new ThemeVariantScope
        {
            RequestedThemeVariant = ThemeVariant.Light, Width = width, Height = height,
            Child = new Border { Background = Brushes.White, Child = grid },
        };
        host.Children.Add(paper);
        try
        {
            paper.Measure(new Size(width, height));
            paper.Arrange(new Rect(0, 0, width, height));
            paper.UpdateLayout();
            using var picture = new RenderTargetBitmap(new PixelSize(width * 2, height * 2), new Vector(192, 192));
            picture.Render(paper);
            using var png = new MemoryStream();
            picture.Save(png, new PngBitmapEncoderOptions());
            return png.ToArray();
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
            return null;
        }
        finally
        {
            host.Children.Remove(paper);
            Tokens.Motion = motion;
        }
    }
}
