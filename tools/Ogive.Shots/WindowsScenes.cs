using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Ogive.Design;
using Ogive.Setup;
using Ogive.ShellEx;

namespace Ogive.Shots;

/// <summary>Ogive in Windows' accent colour and in high contrast, and a load as Explorer shows it
/// (thumbnails, and the preview pane), drawn by the handlers' own code.</summary>
static partial class Program
{
    static void WindowsScenes(bool dark, string tag, string lang, IReadOnlyList<string> loads)
    {
        var looks = new (string Name, SystemLookInput Input)[]
        {
            ("windows-accent", new(dark, Color.Parse("#0078D4"), false, null)),   // Windows' default blue
            ("windows-high-contrast", new(dark, null, true, dark ? SystemColors.Black : SystemColors.White)),
        };
        foreach (var (name, input) in looks)
        {
            var look = SystemLook.Resolve(SystemLook.Follow, input);
            Palette.Use(look.DarkSet, look.LightSet);
            Palette.Install(Application.Current!);
            try
            {
                using var shell = Shell(dark, _loads);
                shell.OpenPath(loads[^1]);
                var win = Window(shell);
                Settle(400);
                Save(win, $"{name}-{tag}");
                win.Close();
            }
            finally
            {
                Palette.Use(Palette.Dark, Palette.Light);
                Palette.Install(Application.Current!);
            }
        }

        var words = SetupLang.Load(typeof(LoadPreview).Assembly, lang, CultureInfo.InvariantCulture);
        var data = loads.Select(p => { using var f = File.OpenRead(p); return (Name: Path.GetFileNameWithoutExtension(p), Data: LoadPreview.Read(f)); }).ToList();
        var pane = dark ? ThumbLook.Dark : ThumbLook.Light;
        var explorer = Color.FromUInt32(dark ? 0xFF191919 : 0xFFF9F9F9);
        var ink = Color.FromUInt32(pane.Text.Value);

        // thumbnails: Explorer keeps one picture whatever its theme, so the card is always the light one
        var row = new WrapPanel { Margin = new Thickness(24) };
        foreach (var (fileName, d) in data)
        {
            var tile = new StackPanel { Width = 256, Margin = new Thickness(0, 0, 24, 24), Spacing = 8 };
            tile.Children.Add(new Image { Source = Picture(CurveRaster.Draw(d, 256, 192, ThumbLook.Light), 256, 192), Width = 256, Height = 192 });
            tile.Children.Add(new TextBlock { Text = fileName + ".grtload", Foreground = new SolidColorBrush(ink), FontSize = 12,
                TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(tile);
        }
        // and an unreadable load: the thumbnail falls back to the file type's icon (here: the card with no curve)
        Shoot("explorer-thumbnail-" + tag, new Border { Background = new SolidColorBrush(explorer), Child = row }, 900, 300);

        // the preview pane, at Explorer's usual width
        const int w = 380, h = 600;
        var text = PreviewText.Of(data[^1].Data, data[^1].Name, words, imperial: true);
        var layout = PreviewLayout.For(w, h, 1, text.Numbers.Count);
        var canvas = new Canvas { Width = w, Height = h, Background = new SolidColorBrush(Color.FromUInt32(pane.Card.Value)) };
        void Put(Control c, PreviewLayout.Box b) { Canvas.SetLeft(c, b.X); Canvas.SetTop(c, b.Y); c.Width = b.Width; c.Height = b.Height; canvas.Children.Add(c); }
        TextBlock Words(string s, int size, FontWeight weight, Argb colour, bool wrap = false) => new()
        {
            Text = s, FontSize = size, FontWeight = weight, Foreground = new SolidColorBrush(Color.FromUInt32(colour.Value)),
            TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Put(Words(text.Title, layout.TitleSize, FontWeight.SemiBold, pane.Text), layout.Title);
        Put(Words(text.Subtitle, layout.TextSize, FontWeight.Normal, pane.TextMuted), layout.Subtitle);
        for (int i = 0; i < text.Numbers.Count; i++) Put(Words(text.Numbers[i], layout.TextSize, FontWeight.Normal, pane.Text), layout.Numbers[i]);
        Put(new Image { Source = Picture(CurveRaster.Draw(data[^1].Data, layout.Graph.Width, layout.Graph.Height, pane, frame: false), layout.Graph.Width, layout.Graph.Height) }, layout.Graph);
        Put(Words(text.Label, layout.SmallSize, FontWeight.Normal, pane.TextMuted, wrap: true), layout.Label);
        var side = new StackPanel { Orientation = Orientation.Horizontal };
        side.Children.Add(canvas);
        // a damaged load: the pane says so
        var none = PreviewText.Of(null, "Damaged", words, imperial: true);
        var noneCanvas = new Canvas { Width = w, Height = 160, Margin = new Thickness(24, 0, 0, 0), Background = canvas.Background };
        var noneLayout = PreviewLayout.For(w, 160, 1, none.Numbers.Count, none.Message);   // the handler's own layout
        void PutNone(Control c, PreviewLayout.Box b) { Canvas.SetLeft(c, b.X); Canvas.SetTop(c, b.Y); c.Width = b.Width; c.Height = b.Height; noneCanvas.Children.Add(c); }
        PutNone(Words(none.Title, noneLayout.TitleSize, FontWeight.SemiBold, pane.Text), noneLayout.Title);
        PutNone(Words(none.Numbers[0], noneLayout.TextSize, FontWeight.Normal, pane.Text, wrap: none.Message), noneLayout.Numbers[0]);
        side.Children.Add(noneCanvas);
        Shoot("explorer-preview-" + tag, new Border { Background = new SolidColorBrush(explorer), Padding = new Thickness(24), Child = side }, 2 * w + 72, h + 48);
    }

    /// <summary>BGRA premultiplied pixels (top-down) as a bitmap.</summary>
    static WriteableBitmap Picture(byte[] px, int width, int height)
    {
        var bmp = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var fb = bmp.Lock();
        for (int y = 0; y < height; y++) Marshal.Copy(px, y * width * 4, fb.Address + y * fb.RowBytes, width * 4);
        return bmp;
    }

    static void Shoot(string name, Control content, int width, int height)
    {
        var win = new Window { Content = content, Width = width, Height = height };
        NameScope.SetNameScope(win, new NameScope());   // the fit check looks for the shell's named parts
        win.Show();
        Settle(200);
        Save(win, name);
        win.Close();
    }
}
