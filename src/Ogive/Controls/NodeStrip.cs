using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

public enum NodeTone { Normal, Doubtful, Unreliable }

/// <summary>One node on a <see cref="NodeStrip"/>: its name, its barrel time in ms, how far it can be trusted.</summary>
public sealed record StripNode(string Name, double TimeMs, bool Nearest, NodeTone Tone);

/// <summary>What a <see cref="NodeStrip"/> shows.</summary>
public sealed record StripModel(double LoadMs, IReadOnlyList<StripNode> Nodes)
{
    public static readonly StripModel Empty = new(0, []);
}

/// <summary>Barrel time as a line: the barrel's nodes as posts along a time axis, the load as a brass marker that
/// glides between them, and the gap to the nearest node drawn in.</summary>
public sealed partial class NodeStrip : DrawnChart
{
    public static readonly StyledProperty<StripModel> ModelProperty =
        AvaloniaProperty.Register<NodeStrip, StripModel>(nameof(Model), StripModel.Empty);
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<NodeStrip>();

    readonly Tween _tween;
    double _from, _shown;

    public NodeStrip()
    {
        _tween = new(t => { _shown = Draw.Lerp(_from, Model.LoadMs, t); InvalidateVisual(); });
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public StripModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ModelProperty) return;
        _from = _shown > 0 ? _shown : Model.LoadMs;
        _tween.Start(Tokens.Fast);
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        if (m.Nodes.Count == 0 || !(m.LoadMs > 0)) return;
        double load = _shown > 0 ? _shown : m.LoadMs;
        var faint = Palette.Brush(p.TextFaint);
        var muted = Palette.Brush(p.TextMuted);
        double left = 28, right = Bounds.Width - 28, axisY = Math.Round(Bounds.Height * 0.66) + 0.5;
        double post = Math.Clamp(Bounds.Height * 0.34, 44, 150);
        // written so a NaN or infinite size fails too: "right - left < 120" is false for NaN
        if (!Draw.AtLeast(right - left, 120) || !Draw.AtLeast(Bounds.Height, 150) || !double.IsFinite(load)) return;

        // the window: around the load, wide enough for a few nodes each side
        var nearest = m.Nodes.FirstOrDefault(n => n.Nearest) ?? m.Nodes.OrderBy(n => Math.Abs(n.TimeMs - m.LoadMs)).First();
        double spacing = m.Nodes.Count > 1 ? (m.Nodes[^1].TimeMs - m.Nodes[0].TimeMs) / (m.Nodes.Count - 1) : m.LoadMs * 0.1;
        int each = Math.Clamp((int)((right - left) / 150), 1, 4);
        double half = Math.Max(spacing * (each + 0.35), Math.Abs(m.LoadMs - nearest.TimeMs) + spacing * 0.6);
        // nodes at one time with the load on them leave no window: a tenth of the load's time each side, as for one node
        if (!(half > 0)) half = m.LoadMs * 0.1;
        double from = nearest.TimeMs - half, to = nearest.TimeMs + half;
        if (!double.IsFinite(from) || !double.IsFinite(to) || !(to > from)) return;
        double Px(double ms) => left + (ms - from) / (to - from) * (right - left);

        // the axis with fine ticks
        ctx.DrawLine(new Pen(Palette.Brush(p.BorderStrong), 1), new(left, axisY), new(right, axisY));
        double step = Draw.NiceStep(to - from, 8);
        foreach (double v in Draw.Ticks(from, to, step, step * 0.001, 32))
        {
            double x = Math.Round(Px(v)) + 0.5;
            ctx.DrawLine(new Pen(Palette.Brush(p.BorderStrong), 1), new(x, axisY), new(x, axisY + 5));
            var t = Draw.Text(v.ToString("0.00", Ogive.Core.Loc.Culture), FontFamily, 10.5, faint);
            ctx.DrawText(t, new(Draw.Within(x - t.Width / 2, 0, Bounds.Width - t.Width), axisY + 9));
        }
        var unit = Draw.Text("ms", FontFamily, 10.5, faint);
        ctx.DrawText(unit, new(right - unit.Width, axisY + 26));

        // the gap between the load and its nearest node
        double lx = Px(load), nx = Px(nearest.TimeMs);
        if (Math.Abs(lx - nx) > 1)
            ctx.FillRectangle(Palette.Brush(Palette.Mix(p.Accent, 0.16)), new Rect(Math.Min(lx, nx), axisY - post, Math.Abs(lx - nx), post));

        // the nodes: a post, the name above it, the time over the name
        // (two names closer than 8 px would touch: the second one's post is drawn taller, so they alternate)
        double lastRight = double.NegativeInfinity;
        bool lastRaised = false;
        foreach (var n in m.Nodes)
        {
            if (n.TimeMs < from || n.TimeMs > to) continue;
            double x = Math.Round(Px(n.TimeMs)) + 0.5;
            var tone = n.Tone switch { NodeTone.Unreliable => p.Danger, NodeTone.Doubtful => p.Warn, _ => n.Nearest ? p.Text : p.TextMuted };
            double labelWidth = Math.Max(
                Draw.Text(n.Name, FontFamily, n.Nearest ? 17 : 13, faint, n.Nearest ? FontWeight.SemiBold : FontWeight.Medium).Width,
                Draw.Text(n.TimeMs.ToString("0.000", Ogive.Core.Loc.Culture), FontFamily, 11, faint).Width);
            bool raised = x - labelWidth / 2 < lastRight + 8 && !lastRaised;
            (lastRight, lastRaised) = (x + labelWidth / 2, raised);
            double top = axisY - (n.Nearest ? post + 16 : post) - (raised ? 36 : 0);
            ctx.DrawLine(new Pen(Palette.Brush(Palette.Mix(tone, n.Nearest ? 1 : 0.55)), n.Nearest ? 2 : 1.2), new(x, top), new(x, axisY));
            ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(Palette.Brush(tone), n.Nearest ? 2 : 1.4), new Point(x, top), n.Nearest ? 4.5 : 3.5, n.Nearest ? 4.5 : 3.5);
            var name = Draw.Text(n.Name, FontFamily, n.Nearest ? 17 : 13, Palette.Brush(n.Nearest ? p.Text : tone), n.Nearest ? FontWeight.SemiBold : FontWeight.Medium);
            var time = Draw.Text(n.TimeMs.ToString("0.000", Ogive.Core.Loc.Culture), FontFamily, 11, n.Nearest ? muted : faint);
            ctx.DrawText(name, new(x - name.Width / 2, top - 10 - name.Height));
            ctx.DrawText(time, new(x - time.Width / 2, top - 12 - name.Height - time.Height));
        }

        // the load: a brass marker hanging under the axis
        var accent = Palette.Brush(p.Accent);
        double mx = Math.Round(lx) + 0.5;
        ctx.DrawLine(new Pen(accent, 2), new(mx, axisY - post), new(mx, axisY + 34));
        ctx.DrawEllipse(Palette.Brush(Palette.Mix(p.Accent, 0.25)), null, new Point(mx, axisY), 8, 8);
        ctx.DrawEllipse(Palette.Brush(p.Surface), new Pen(accent, 2.2), new Point(mx, axisY), 4.5, 4.5);
        var label = Draw.Text(Loc.T("Chart.ThisLoad"), FontFamily, 11.5, Palette.Brush(p.AccentInk), FontWeight.SemiBold);
        var value = Draw.Text(load.ToString("0.000", Ogive.Core.Loc.Culture) + " ms", FontFamily, 11, muted);
        double w = Math.Max(label.Width, value.Width);
        double bx = Draw.Within(mx - w / 2, 2, Bounds.Width - w - 2);
        ctx.DrawText(label, new(bx + (w - label.Width) / 2, axisY + 40));
        ctx.DrawText(value, new(bx + (w - value.Width) / 2, axisY + 41 + label.Height));
    }
}
