using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Ogive.Controls;

/// <summary>A picture from its encoded bytes (a JPEG or PNG), decoded off the screen's thread and let go when the control
/// leaves the window or the bytes change. A picture larger than <see cref="MaxSide"/> either way is decoded smaller (a
/// tall narrow one too, by its height); a smaller one as it is, never scaled up.</summary>
public sealed class BytesImage : Image
{
    public static readonly StyledProperty<byte[]?> DataProperty = AvaloniaProperty.Register<BytesImage, byte[]?>(nameof(Data));
    public byte[]? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }

    /// <summary>The largest width or height decoded.</summary>
    public const int MaxSide = 1280;
    Bitmap? _bitmap;
    int _decoding;

    static BytesImage() => DataProperty.Changed.AddClassHandler<BytesImage>((c, _) => c.Decode());

    /// <summary>The width to decode a picture of this size to, or null to decode it as it is.</summary>
    public static int? DecodeWidth(int width, int height)
    {
        if (width <= MaxSide && height <= MaxSide) return null;
        double scale = Math.Min((double)MaxSide / width, (double)MaxSide / height);
        return Math.Max(1, (int)Math.Round(width * scale));
    }

    async void Decode()
    {
        int mine = ++_decoding;
        var old = _bitmap;
        _bitmap = null;
        Source = null;
        old?.Dispose();
        if (!this.IsAttachedToVisualTree() || Data is not { Length: > 0 } data) return;
        var bitmap = await Task.Run(() => Load(data));
        if (mine != _decoding || !this.IsAttachedToVisualTree()) { bitmap?.Dispose(); return; }   // the bytes changed meanwhile
        _bitmap = bitmap;
        Source = bitmap;
    }

    static Bitmap? Load(byte[] data)
    {
        try
        {
            int? width;
            using (var codec = SKCodec.Create(new MemoryStream(data)))
            {
                if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0) return null;
                width = DecodeWidth(codec.Info.Width, codec.Info.Height);
            }
            using var stream = new MemoryStream(data);
            return width is { } w ? Bitmap.DecodeToWidth(stream, w, BitmapInterpolationMode.MediumQuality) : new Bitmap(stream);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException or OutOfMemoryException) { return null; }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_bitmap == null) Decode();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _decoding++;   // a decode still running is dropped
        Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }
}
