using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>A shot group sheet's target: the picture, fitted and centred, with each group's shots. The group being
/// edited is drawn strong with its centre and mean radius; the others faint. Flyers are open rings and the point of
/// aim a cross. When <see cref="Interactive"/>, a click reports where on the picture it fell (0..1), a right click or
/// a Ctrl/⌘ click asks for the nearest shot to go.</summary>
public sealed class ShotTargetView : Control
{
    public static readonly StyledProperty<TargetPicture?> PictureProperty =
        AvaloniaProperty.Register<ShotTargetView, TargetPicture?>(nameof(Picture));
    public static readonly StyledProperty<bool> InteractiveProperty =
        AvaloniaProperty.Register<ShotTargetView, bool>(nameof(Interactive));

    static ShotTargetView() => AffectsRender<ShotTargetView>(PictureProperty);

    public ShotTargetView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public TargetPicture? Picture { get => GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public bool Interactive { get => GetValue(InteractiveProperty); set => SetValue(InteractiveProperty, value); }

    /// <summary>A click on the picture: x and y normalized to it, and whether it asks to remove a shot.</summary>
    public event Action<double, double, bool>? Picked;

    /// <summary>A shot dragged and let go: its index in the shown group's points and where it now is (normalized). The
    /// drag itself is only drawn here; the owner writes once, when it is let go, so a drag is one undo step.</summary>
    public event Action<int, double, double>? ShotMoved;

    /// <summary>While set, a press never grabs a shot (setting the scale takes every click).</summary>
    public bool NoDrag { get => GetValue(NoDragProperty); set => SetValue(NoDragProperty, value); }
    public static readonly StyledProperty<bool> NoDragProperty = AvaloniaProperty.Register<ShotTargetView, bool>(nameof(NoDrag));

    int _drag = -1;
    (double X, double Y) _dragAt;
    bool _dragMoved;

    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Image);

    byte[]? _decoded;
    Bitmap? _bitmap;

    // the decoded picture is let go when the control leaves the window (it can be megabytes)
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _bitmap?.Dispose();
        _bitmap = null;
        _decoded = null;
    }

    /// <summary>The widest a picture is decoded: about a large screen's width, so a 24 MP photo is not held as a
    /// 100 MB bitmap for a view a few hundred points wide.</summary>
    const int DecodeWidth = 2560;
    /// <summary>A picture this big is decoded off the screen's thread (the view draws without it until then).</summary>
    const int DecodeAsideBytes = 2_000_000;
    /// <summary>Or one with this many pixels: a small, well-packed file can hold a huge picture, and it is the pixels that
    /// take the time (about 0.3 s for 36 MP).</summary>
    const long DecodeAsidePixels = 1_000_000;

    /// <summary>Whether a picture of this many bytes and pixels is decoded off the screen's thread.</summary>
    internal static bool DecodesAside(int bytes, int width, int height) => bytes >= DecodeAsideBytes || (long)width * height >= DecodeAsidePixels;

    Bitmap? Bitmap(TargetPicture p)
    {
        if (ReferenceEquals(p.Data, _decoded)) return _bitmap;
        _bitmap?.Dispose();
        _bitmap = null;
        var data = _decoded = p.Data;
        int width = Math.Clamp(p.Width, 1, DecodeWidth);
        if (!DecodesAside(data.Length, p.Width, p.Height)) return _bitmap = Decode(data, width);
        _ = Task.Run(() => Decode(data, width)).ContinueWith(t =>
        {
            if (!ReferenceEquals(data, _decoded)) { t.Result?.Dispose(); return; }   // another picture by now
            _bitmap = t.Result;
            InvalidateVisual();
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return null;
    }

    static Bitmap? Decode(byte[] data, int width)
    {
        try { return Avalonia.Media.Imaging.Bitmap.DecodeToWidth(new MemoryStream(data), width, BitmapInterpolationMode.MediumQuality); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException or OutOfMemoryException) { return null; }
    }

    /// <summary>Where the picture sits: fitted inside the bounds, keeping its shape.</summary>
    Rect Frame(TargetPicture p)
    {
        double s = Math.Min(Bounds.Width / p.Width, Bounds.Height / p.Height);
        double w = p.Width * s, h = p.Height * s;
        return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Interactive || Picture is not { } p) return;
        var pt = e.GetCurrentPoint(this);
        var f = Frame(p);
        if (!f.Contains(pt.Position)) return;
        bool remove = pt.Properties.IsRightButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (!remove && !NoDrag && GrabAt(p, f, pt.Position) is var i and >= 0)
        {
            _drag = i;
            _dragMoved = false;
            _dragAt = (p.Groups.First(g => g.Index == p.Current).Points[i].X, p.Groups.First(g => g.Index == p.Current).Points[i].Y);
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        Picked?.Invoke((pt.Position.X - f.X) / f.Width, (pt.Position.Y - f.Y) / f.Height, remove);
        e.Handled = true;
    }

    /// <summary>The shown group's shot under the pointer (within 11 px), else -1.</summary>
    static int GrabAt(TargetPicture p, Rect f, Point at)
    {
        var g = p.Groups.FirstOrDefault(x => x.Index == p.Current);
        if (g == null) return -1;
        int best = -1;
        double bestD = 11;
        for (int i = 0; i < g.Points.Count; i++)
        {
            double d = Math.Sqrt(Math.Pow(f.X + g.Points[i].X * f.Width - at.X, 2) + Math.Pow(f.Y + g.Points[i].Y * f.Height - at.Y, 2));
            if (d <= bestD) (best, bestD) = (i, d);
        }
        return best;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag < 0 || Picture is not { } p) return;
        var f = Frame(p);
        var at = e.GetPosition(this);
        _dragAt = (Math.Clamp((at.X - f.X) / f.Width, 0, 1), Math.Clamp((at.Y - f.Y) / f.Height, 0, 1));
        _dragMoved = true;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag < 0) return;
        int i = _drag;
        _drag = -1;
        e.Pointer.Capture(null);
        InvalidateVisual();
        if (_dragMoved) ShotMoved?.Invoke(i, _dragAt.X, _dragAt.Y);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_drag >= 0) { _drag = -1; InvalidateVisual(); }   // lost without a release: nothing is written
    }

    static Color Hex(string s, Color fallback) => Color.TryParse(s, out var c) ? c : fallback;

    public override void Render(DrawingContext ctx)
    {
        var pal = Palette.Of(this);
        if (Picture is not { } p || !Draw.AtLeast(Bounds.Width, 8) || !Draw.AtLeast(Bounds.Height, 8) || p.Width <= 0 || p.Height <= 0) return;   // NaN passed "< 8"
        var f = Frame(p);
        if (Bitmap(p) is { } bmp) ctx.DrawImage(bmp, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height), f);
        else ctx.DrawRectangle(new SolidColorBrush(pal.Raised), null, f);
        ctx.DrawRectangle(null, new Pen(new SolidColorBrush(pal.BorderStrong), 1), f);
        double r = Math.Clamp(f.Width / 110, 3, 7);
        Point At(double x, double y) => new(f.X + x * f.Width, f.Y + y * f.Height);
        if (p.Rings is { } rings)
        {
            var ringPen = new Pen(new SolidColorBrush(pal.Accent, 0.75), 1);
            var c0 = At(rings.CenterX, rings.CenterY);
            using (ctx.PushClip(f))
                for (int k = 1; k <= Math.Min(rings.Count, 64); k++)   // bounded: a count from a damaged file must not stall a draw
                {
                    double rad = rings.Spacing * k * f.Width;
                    ctx.DrawEllipse(null, ringPen, c0, rad, rad);
                    var ft = new FormattedText((11 - k).ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        Typeface.Default, 10, new SolidColorBrush(pal.Accent, 0.9));
                    ctx.DrawText(ft, c0 + new Vector(rad - rings.Spacing * f.Width / 2 - ft.Width / 2, -ft.Height - 1));
                }
        }
        foreach (var g in p.Groups.OrderBy(g => g.Index == p.Current ? 1 : 0))
        {
            bool strong = p.Current < 0 || g.Index == p.Current;
            var colour = pal.Pin(g.Index);
            double alpha = strong ? 1 : 0.45;
            var fill = new SolidColorBrush(colour, alpha);
            var edge = new Pen(new SolidColorBrush(pal.Surface, 0.9 * alpha), 1.2);
            if (strong && g.CenterX is { } cx && g.CenterY is { } cy && g.MeanRadius > 0)
            {
                var c = At(cx, cy);
                ctx.DrawEllipse(null, new Pen(new SolidColorBrush(colour, 0.85), 1.4, new DashStyle([4, 3], 0)), c, g.MeanRadius * f.Width, g.MeanRadius * f.Width);
                var cross = new Pen(new SolidColorBrush(colour), 1.4);
                ctx.DrawLine(cross, c + new Vector(-5, 0), c + new Vector(5, 0));
                ctx.DrawLine(cross, c + new Vector(0, -5), c + new Vector(0, 5));
            }
            int pi = -1;
            foreach (var s in g.Points)
            {
                pi++;
                var c = _drag == pi && g.Index == p.Current ? At(_dragAt.X, _dragAt.Y) : At(s.X, s.Y);
                if (s.PointOfAim)
                {
                    var aim = new Pen(new SolidColorBrush(pal.Accent, alpha), 2);
                    ctx.DrawEllipse(null, aim, c, r * 1.6, r * 1.6);
                    ctx.DrawLine(aim, c + new Vector(-r * 2.4, 0), c + new Vector(r * 2.4, 0));
                    ctx.DrawLine(aim, c + new Vector(0, -r * 2.4), c + new Vector(0, r * 2.4));
                }
                else if (s.Flyer) ctx.DrawEllipse(null, new Pen(new SolidColorBrush(pal.Danger, alpha), 2), c, r, r);
                else ctx.DrawEllipse(fill, edge, c, r, r);
            }
        }
        foreach (var n in p.Notes)
        {
            var box = new Rect(f.X + n.X * f.Width, f.Y + n.Y * f.Height, n.W * f.Width, n.H * f.Height);
            ctx.DrawRectangle(new SolidColorBrush(Hex(n.BackColor, pal.Accent), Math.Clamp(n.Alpha, 0, 1)), null, box);
            var ft = new FormattedText(n.Text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12,
                new SolidColorBrush(Hex(n.ForeColor, pal.AccentText))) { MaxTextWidth = Math.Max(10, box.Width - 8), MaxTextHeight = Math.Max(10, box.Height - 4), Trimming = TextTrimming.CharacterEllipsis };
            ctx.DrawText(ft, box.TopLeft + new Vector(4, 2));
        }
        for (int k = 0; k < p.RefPoints.Count; k++)
        {
            var c = At(p.RefPoints[k].X, p.RefPoints[k].Y);
            var mark = new Pen(new SolidColorBrush(pal.Warn), 2);
            ctx.DrawEllipse(null, mark, c, 7, 7);
            ctx.DrawLine(mark, c + new Vector(-11, 0), c + new Vector(11, 0));
            ctx.DrawLine(mark, c + new Vector(0, -11), c + new Vector(0, 11));
            if (k == 1) ctx.DrawLine(new Pen(new SolidColorBrush(pal.Warn, 0.8), 1.4, new DashStyle([4, 3], 0)), At(p.RefPoints[0].X, p.RefPoints[0].Y), c);
        }
    }
}
