using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Ogive.Controls;
using Ogive.Design;
using Pal = Ogive.Design.Palette;

namespace Ogive.Features.Equipment;

/// <summary>A scale's drift, check by check (oldest on the left): what it read minus the check weight's stated mass, in
/// the user's mass unit, around a zero line, with the tolerance as a band. A point past the tolerance is drawn in the warning
/// colour. A record of the checks; nothing is fitted or forecast.</summary>
public sealed partial class DriftChart : DrawnChart
{
    public static readonly StyledProperty<double[]?> ValuesProperty = AvaloniaProperty.Register<DriftChart, double[]?>(nameof(Values));
    public static readonly StyledProperty<double> ToleranceProperty = AvaloniaProperty.Register<DriftChart, double>(nameof(Tolerance));
    public static readonly StyledProperty<string> UnitProperty = AvaloniaProperty.Register<DriftChart, string>(nameof(Unit), "");
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<DriftChart>();

    static DriftChart() => AffectsRender<DriftChart>(ValuesProperty, ToleranceProperty, UnitProperty, FontFamilyProperty);
    public DriftChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public double[]? Values { get => GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Tolerance { get => GetValue(ToleranceProperty); set => SetValue(ToleranceProperty, value); }
    public string Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var p = Pal.Of(this);
        double w = Bounds.Width, h = Bounds.Height;
        if (!Draw.AtLeast(w, 80) || !Draw.AtLeast(h, 40)) return;
        var v = (Values ?? []).Where(double.IsFinite).ToArray();
        double tol = double.IsFinite(Tolerance) && Tolerance > 0 ? Tolerance : 0;
        double top = Math.Max(tol * 1.4, v.Length > 0 ? v.Max(Math.Abs) * 1.15 : 0);
        if (!(top > 0)) top = 1;
        double step = Draw.NiceStep(top, 2);
        top = Math.Ceiling(top / step - 1e-9) * step;
        var muted = Pal.Brush(p.TextMuted);
        string ticks = Draw.Tick(top, step);
        var probe = Draw.Text("+" + ticks, FontFamily, 10.5, muted);
        var plot = new Rect(probe.Width + 14, 8, Math.Max(10, w - probe.Width - 22), Math.Max(10, h - 16));
        double Y(double x) => plot.Center.Y - plot.Height / 2 * Math.Clamp(x / top, -1, 1);
        if (tol > 0)
            ctx.DrawRectangle(Pal.Brush(p.OkSoft), null, new Rect(plot.Left, Y(tol), plot.Width, Y(-tol) - Y(tol)));
        var grid = new Pen(Pal.Brush(p.Grid), 1);
        foreach (double g in new[] { top, -top }) ctx.DrawLine(grid, new(plot.Left, Y(g)), new(plot.Right, Y(g)));
        ctx.DrawLine(new Pen(Pal.Brush(p.BorderStrong), 1), new(plot.Left, Y(0)), new(plot.Right, Y(0)));
        foreach (double g in new[] { top, 0, -top })
        {
            var t = Draw.Text(g > 0 ? "+" + Draw.Tick(g, step) : g < 0 ? "−" + Draw.Tick(-g, step) : Draw.Tick(0, step), FontFamily, 10.5, muted);
            ctx.DrawText(t, new(plot.Left - 8 - t.Width, Y(g) - t.Height / 2));
        }
        if (Unit.Length > 0)
        {
            var u = Draw.Text(Unit, FontFamily, 10.5, muted);
            ctx.DrawText(u, new(plot.Right - u.Width, plot.Top));
        }
        if (v.Length == 0) return;
        Point At(int i) => new(v.Length == 1 ? plot.Center.X : plot.Left + 8 + (plot.Width - 16) * i / (v.Length - 1), Y(v[i]));
        if (v.Length > 1)
        {
            var line = new StreamGeometry();
            using (var c = line.Open())
            {
                c.BeginFigure(At(0), false);
                for (int i = 1; i < v.Length; i++) c.LineTo(At(i));
                c.EndFigure(false);
            }
            ctx.DrawGeometry(null, new Pen(Pal.Brush(p.Accent), 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        }
        for (int i = 0; i < v.Length; i++)
        {
            bool off = tol > 0 && Math.Abs(v[i]) > tol + 1e-12;
            ctx.DrawEllipse(Pal.Brush(off ? p.Warn : p.Accent), new Pen(Pal.Brush(p.Surface), 1.5), At(i), 4, 4);
        }
    }
}

/// <summary>The drift checks as a table and in words (see <see cref="DrawnChart"/>).</summary>
public sealed partial class DriftChart
{
    protected override object? DataKey => (Values, Tolerance, Unit);
    protected override bool IsData(AvaloniaProperty property) =>
        property == ValuesProperty || property == ToleranceProperty || property == UnitProperty;

    protected override Ogive.Core.ChartTable BuildTable()
    {
        var v = Values ?? [];
        if (v.Length == 0) return Ogive.Core.ChartTable.Empty;
        int d = Ogive.Core.ChartWords.Places(v.Append(Tolerance), 3);
        double tol = double.IsFinite(Tolerance) && Tolerance > 0 ? Tolerance : 0;
        var rows = v.Select((x, i) => (IReadOnlyList<string>)new List<string>
        {
            (i + 1).ToString(Ogive.Core.Loc.Culture), Ogive.Core.ChartWords.Value(x, d, Unit),
            tol > 0 && double.IsFinite(x) && Math.Abs(x) > tol ? Ogive.Core.Loc.T("Access.Drift.Past") : "",
        }).ToList();
        var words = new List<string>
        {
            Ogive.Core.ChartWords.LineWords(Ogive.Core.Loc.T("Access.Drift.Name"), v.Select((x, i) => ((double)(i + 1), x)).ToList(),
                new(Ogive.Core.Loc.T("Access.Drift.Check"), "", 0), new(Ogive.Core.Loc.T("Access.Drift.Name"), Unit, d)),
        };
        if (tol > 0) words.Add(Ogive.Core.ChartWords.Pair(Ogive.Core.Loc.T("Access.Drift.Tolerance"), "± " + Ogive.Core.ChartWords.Value(tol, d, Unit)));
        int past = v.Count(x => double.IsFinite(x) && tol > 0 && Math.Abs(x) > tol);
        if (past > 0) words.Add(Ogive.Core.Loc.F("Access.Drift.PastCount", past));
        return Ogive.Core.ChartWords.Table([Ogive.Core.Loc.T("Access.Drift.Check"), Ogive.Core.Loc.T("Access.Drift.Name"), Ogive.Core.Loc.T("Access.Col.Note")], rows, words);
    }
}
