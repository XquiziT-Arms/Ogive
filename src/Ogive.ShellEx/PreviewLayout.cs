namespace Ogive.ShellEx;

/// <summary>Where the preview's words and curve go in a pane <c>width</c> × <c>height</c> pixels at a scale,
/// worked out without a window so it is tested anywhere (and drawn the same in the shots).</summary>
public sealed record PreviewLayout(PreviewLayout.Box Title, PreviewLayout.Box Subtitle, IReadOnlyList<PreviewLayout.Box> Numbers,
    PreviewLayout.Box Graph, PreviewLayout.Box Label, int TitleSize, int TextSize, int SmallSize)
{
    public readonly record struct Box(int X, int Y, int Width, int Height);

    /// <summary>The lines the label below the curve may wrap to.</summary>
    public const int LabelLines = 3;

    /// <summary>The lines a message in place of the numbers (no curve) may wrap to.</summary>
    public const int MessageLines = 3;

    /// <summary>With <c>message</c>, the one line in place of the numbers is a message that wraps to
    /// <see cref="MessageLines"/> lines (the handler and the Shots scene both draw it so).</summary>
    public static PreviewLayout For(int width, int height, double scale, int numbers, bool message = false)
    {
        scale = double.IsFinite(scale) ? Math.Clamp(scale, 0.5, 4) : 1;
        int S(double v) => (int)Math.Round(v * scale);
        int margin = S(16), inner = Math.Max(0, width - 2 * margin);
        int titleSize = S(17), textSize = S(13), smallSize = S(11);
        int y = margin;
        Box Next(int size, double gap = 1.45)
        {
            var b = new Box(margin, y, inner, (int)Math.Round(size * gap));
            y += b.Height;
            return b;
        }
        var title = Next(titleSize, 1.6);
        var subtitle = Next(textSize);
        y += S(8);
        var lines = new List<Box>();
        for (int i = 0; i < numbers; i++) lines.Add(Next(textSize, message ? 1.45 * MessageLines : 1.45));
        y += S(12);
        int labelHeight = (int)Math.Round(smallSize * 1.4 * LabelLines);   // the model-estimate note wraps
        int graphHeight = Math.Max(0, Math.Min(height - margin - labelHeight - S(6) - y, (int)(inner * 0.75)));
        var graph = new Box(margin, y, inner, graphHeight);
        y += graphHeight + S(6);
        var label = new Box(margin, y, inner, Math.Max(0, Math.Min(labelHeight, height - y)));
        return new(title, subtitle, lines, graph, label, titleSize, textSize, smallSize);
    }
}
