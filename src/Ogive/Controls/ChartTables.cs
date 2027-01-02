using Ogive.Core;
using CW = Ogive.Core.ChartWords;

namespace Ogive.Controls;

// Each chart's data as a table and in words, from its own model (see DrawnChart). Kept here,
// apart from the drawing, so a chart's file changes only in its first line.

public sealed partial class CurveChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        var lines = new List<ChartLine>();
        if (m.X.Length > 0) lines.Add(new(m.Overlays.Count > 0 ? Loc.T("Access.Words.Main") : "", Zip(m.X, m.Y)));
        lines.AddRange(m.Overlays.Select(o => new ChartLine(o.Name, Zip(o.X, o.Y))));
        var extra = new List<string>();
        if (m.Limit is { } limit && double.IsFinite(limit)) extra.Add(CW.Pair(m.LimitLabel, CW.Value(limit, m.YDecimals, m.YUnit)));
        if (m.Zone is { } zone) extra.Add(zone.Words(m.YDecimals, m.YUnit));
        extra.AddRange(m.Marks.Where(k => k.Label.Length > 0).Select(k => CW.Pair(k.Label, CW.Value(k.X, m.XDecimals, m.XUnit))));
        return CW.Lines(lines, new("", m.XUnit, m.XDecimals), new("", m.YUnit, m.YDecimals), extra);
    }

    internal static IReadOnlyList<(double X, double Y)> Zip(double[] x, double[] y) =>
        Enumerable.Range(0, Math.Min(x.Length, y.Length)).Select(i => (x[i], y[i])).ToList();
}

public sealed partial class LadderChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        var pts = m.Points.Where(p => p.Valid).ToList();
        if (pts.Count == 0 && m.Measured.Count == 0) return ChartTable.Empty;
        string v = Loc.T("Ladder.Velocity"), pr = Loc.T("Ladder.Pressure");
        var charge = new ChartAxis(m.AxisName, m.ChargeUnit, m.ChargeDecimals);
        var vel = new ChartAxis(v, m.VelocityUnit, 0);
        var pres = new ChartAxis(pr, m.PressureUnit, 0);
        var words = new List<string> { CW.LineWords(v, pts.Select(p => (p.Charge, p.Velocity)).ToList(), charge, vel) };
        if (m.ShowPressure) words.Add(CW.LineWords(pr, pts.Select(p => (p.Charge, p.Pressure)).ToList(), charge, pres));
        if (m.PressureLimit is { } lim && double.IsFinite(lim)) words.Add(CW.Pair(Loc.T("Canvas.Limit"), CW.Value(lim, 0, m.PressureUnit)));
        if (m.ShowPressure && m.Zone is { } zone) words.Add(zone.Words(0, m.PressureUnit));
        if (m.Measured.Count > 0)
            words.Add(CW.LineWords(m.MeasuredName, m.Measured.Select(p => (p.Charge, p.Velocity)).ToList(), charge, new(v, m.VelocityUnit, 1)));
        var cols = new List<string> { m.AxisName, v };
        if (m.ShowPressure) cols.Add(pr);
        var rows = pts.Select(p =>
        {
            var r = new List<string> { CW.Value(p.Charge, m.ChargeDecimals, m.ChargeUnit), CW.Value(p.Velocity, 0, m.VelocityUnit) };
            if (m.ShowPressure) r.Add(CW.Value(p.Pressure, 0, m.PressureUnit));
            return (IReadOnlyList<string>)r;
        }).ToList();
        if (m.Measured.Count > 0)
        {
            cols.Add(m.MeasuredName);
            foreach (var q in m.Measured)
            {
                var r = new List<string> { CW.Value(q.Charge, m.ChargeDecimals, m.ChargeUnit), "" };
                if (m.ShowPressure) r.Add("");
                r.Add(CW.Value(q.Velocity, 1, m.VelocityUnit));
                rows.Add(r);
            }
            foreach (var r in rows.Take(pts.Count)) ((List<string>)r).Add("");
        }
        return CW.Table(cols, rows, words);
    }
}

public sealed partial class LadderTargetChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Points.Count == 0) return ChartTable.Empty;
        int cd = CW.Places(m.Points.Select(p => p.Charge), 2);
        int ld = CW.Places(m.Points.SelectMany(p => new[] { p.Right, p.Up }));
        string Half(double? h) => h is { } x && double.IsFinite(x) && x > 0 ? " ± " + CW.Num(x, ld) : "";
        var rows = m.Points.Select(p => (IReadOnlyList<string>)new List<string>
        {
            p.Label, CW.Value(p.Charge, cd, m.ChargeUnit),
            CW.Value(p.Right, ld, m.LengthUnit) + Half(p.RightHalf), CW.Value(p.Up, ld, m.LengthUnit) + Half(p.UpHalf),
        }).ToList();
        var words = new List<string> { CW.Pair(m.TargetName, Loc.F("Access.Words.Points", m.Points.Count)) };
        words.Add(CW.LineWords(m.UpName, m.Points.Select(p => (p.Charge, p.Up)).ToList(), new(m.ChargeName, m.ChargeUnit, cd), new(m.UpName, m.LengthUnit, ld)));
        words.Add(CW.LineWords(m.RightName, m.Points.Select(p => (p.Charge, p.Right)).ToList(), new(m.ChargeName, m.ChargeUnit, cd), new(m.RightName, m.LengthUnit, ld)));
        return CW.Table([Loc.T("Access.Col.Item"), m.ChargeName, m.RightName, m.UpName], rows, words);
    }
}

public sealed partial class TradeoffChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.IsEmpty) return ChartTable.Empty;
        var all = m.Lines.SelectMany(l => l.Points).ToList();
        var x = new ChartAxis(m.XName, m.XUnit, CW.Places(all.Select(p => p.X), 2));
        var y = new ChartAxis(m.YName, m.YUnit, CW.Places(all.Select(p => p.Y)));
        var y2 = new ChartAxis(m.Y2Name, m.Y2Unit, CW.Places(all.Select(p => p.Y2)));
        var words = new List<string>();
        if (m.Lines.Count > 1) words.Add(Loc.F("Access.Words.Lines", m.Lines.Count));
        foreach (var l in m.Lines)
        {
            words.Add(CW.LineWords(l.Name + (m.HasY2 ? " · " + m.YName : ""), l.Points.Select(p => (p.X, p.Y)).ToList(), x, y));
            if (m.HasY2) words.Add(CW.LineWords(l.Name + " · " + m.Y2Name, l.Points.Select(p => (p.X, p.Y2)).ToList(), x, y2));
        }
        if (m.HasCeiling && m.CeilingLabel.Length > 0) words.Add(m.CeilingLabel);
        var cols = new List<string> { Loc.T("Access.Col.Line"), m.XName, m.YName };
        if (m.HasY2) cols.Add(m.Y2Name);
        var rows = new List<IReadOnlyList<string>>();
        foreach (var l in m.Lines)
            foreach (var p in l.Points)
            {
                var r = new List<string> { l.Name, CW.Value(p.X, x.Decimals, m.XUnit), p.HasY ? CW.Value(p.Y, y.Decimals, m.YUnit) : "" };
                if (m.HasY2) r.Add(p.HasY2 ? CW.Value(p.Y2, y2.Decimals, m.Y2Unit) : "");
                rows.Add(r);
            }
        return CW.Table(cols, rows, words);
    }
}

public sealed partial class HistogramChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        var b = m.Bins;
        if (b.IsEmpty) return ChartTable.Empty;
        int d = CW.Places([b.Start, b.Start + b.Width], 3);
        string Range(int i) => $"{CW.Num(b.Start + i * b.Width, d)} – {CW.Value(b.Start + (i + 1) * b.Width, d, m.Unit)}";
        var rows = Enumerable.Range(0, b.Counts.Length)
            .Select(i => (IReadOnlyList<string>)new List<string> { Range(i), b.Counts[i].ToString("N0", Loc.Culture) }).ToList();
        var words = new List<string> { Loc.F("Access.Words.Samples", b.Total.ToString("N0", Loc.Culture)) };
        int top = Array.IndexOf(b.Counts, b.Tallest);
        if (top >= 0 && b.Tallest > 0) words.Add(Loc.F("Access.Words.Most", b.Tallest.ToString("N0", Loc.Culture), Range(top)));
        foreach (var k in m.Marks.Where(k => double.IsFinite(k.Value)))
        {
            string name = k.Kind switch
            {
                HistMarkKind.Own => Loc.T("Spreads.Dist.Own"),
                HistMarkKind.Mean => Loc.T("Spreads.Dist.Mean"),
                HistMarkKind.P5 => Loc.T("Spreads.Dist.P5"),
                HistMarkKind.P95 => Loc.T("Spreads.Dist.P95"),
                _ => Loc.T("Spreads.Dist.Ceiling"),
            };
            words.Add(CW.Pair(name, CW.Value(k.Value, d, m.Unit)));
        }
        return CW.Table([m.AxisName.Length > 0 ? m.AxisName : Loc.T("Access.Col.Value"), Loc.T("Access.Col.Count")], rows, words);
    }
}

public sealed partial class SpreadChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Points.Count == 0) return ChartTable.Empty;
        int cd = CW.Places(m.Points.Select(p => p.Charge), 2);
        string charge = Loc.T("Ladder.Charge"), mean = m.AxisName.Length > 0 ? m.AxisName : Loc.T("Access.Col.Mean");
        var rows = m.Points.Select(p => (IReadOnlyList<string>)new List<string>
        {
            CW.Value(p.Charge, cd, m.ChargeUnit), CW.Value(p.Mean, 1, m.VelocityUnit),
            CW.Value(p.Se, 1, m.VelocityUnit), p.Shots.ToString(Loc.Culture),
        }).ToList();
        var words = new List<string>
        {
            CW.LineWords(mean, m.Points.Select(p => (p.Charge, p.Mean)).ToList(), new(charge, m.ChargeUnit, cd), new(mean, m.VelocityUnit, 1)),
        };
        words.AddRange(m.Flats.Select(f => CW.Pair(m.FlatName, Loc.F("Access.Words.Span", CW.Value(f.From, cd, m.ChargeUnit), CW.Value(f.To, cd, m.ChargeUnit)))));
        return CW.Table([charge, mean, Loc.T("Access.Col.Se"), Loc.T("Access.Col.Shots")], rows, words);
    }
}

public sealed partial class VelocityVerticalChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Points.Count == 0) return ChartTable.Empty;
        int xd = CW.Places(m.Points.Select(p => p.X), 1), yd = CW.Places(m.Points.Select(p => p.Y), 2);
        var rows = m.Points.Select((p, i) => (IReadOnlyList<string>)new List<string>
        {
            i < m.Labels.Count ? m.Labels[i] : (i + 1).ToString(Loc.Culture), CW.Value(p.X, xd, m.XUnit), CW.Value(p.Y, yd, m.YUnit),
        }).ToList();
        var words = new List<string> { Loc.F("Access.Words.Points", m.Points.Count) };
        if (m.LineWords.Length > 0) words.Add(CW.Pair(m.LineName, m.LineWords));
        return CW.Table([Loc.T("Access.Col.Item"), m.XName, m.YName], rows, words);
    }
}

public sealed partial class ShotChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        var shown = m.Focused is { } one ? [one] : m.Series.ToList();
        if (shown.All(s => s.Shots.Count == 0)) return ChartTable.Empty;
        string shot = Loc.T("Measure.Chart.Shot"), name = Loc.T("Measure.Name"), velocity = Loc.F("Measure.Chart.Velocity", m.VelocityUnit),
            pressure = Loc.F("Measure.Chart.Pressure", m.PressureUnit);
        var rows = shown.SelectMany(s => s.Shots.Select((d, k) => (IReadOnlyList<string>)new List<string>
        {
            s.Name, (k + 1).ToString(Loc.Culture), CW.Value(d.Velocity, 1, ""), CW.Value(d.Pressure, 1, ""),
            d.Excluded ? Loc.T("Measure.Chart.LeftOut") : "",
        })).ToList();
        var words = new List<string>();
        foreach (var s in shown)
        {
            var parts = new List<string> { s.MassText.Length > 0 ? $"{s.Name} ({s.MassText} {m.MassUnit})" : s.Name };
            if (s.Average(d => d.Velocity) is { } v) parts.Add(CW.Pair(Loc.T("Measure.Chart.Average"), m.AverageText(v, false)));
            if (s.Average(d => d.Pressure) is { } b) parts.Add(CW.Pair(Loc.T("Measure.Chart.Average"), m.AverageText(b, true)));
            words.Add(string.Join(", ", parts));
        }
        return CW.Table([name, shot, velocity, pressure, Loc.T("Measure.Chart.LeftOut")], rows, words);
    }
}

public sealed partial class LotHistoryChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.IsEmpty) return ChartTable.Empty;
        int d = CW.Places(m.Series.SelectMany(s => s.Points).Select(p => p.Value), 2);
        string Day(double oa) => DateTime.FromOADate(oa).ToString("d", Loc.Culture);
        string Val(double v) => CW.Num(v, d);
        string axis = m.AxisName.Length > 0 ? m.AxisName : Loc.T("Access.Col.Value");
        var shown = m.Series.Where(s => s.Points.Count > 0).ToList();
        var words = new List<string>();
        if (shown.Count > 1) words.Add(Loc.F("Access.Words.Lines", shown.Count));
        words.AddRange(shown.Select(s => CW.LineWords(s.Label, s.Points.Select(p => (p.Day.ToOADate(), p.Value)).ToList(), Day, Val, axis)));
        if (m.ZeroLabel.Length > 0) words.Add(CW.Pair(m.ZeroLabel, CW.Num(0, d)));
        var rows = shown.SelectMany(s => s.Points.Select(p =>
            (IReadOnlyList<string>)new List<string> { s.Label, p.Day.ToString("d", Loc.Culture), Val(p.Value) })).ToList();
        return CW.Table([Loc.T("Access.Col.Line"), Loc.T("Access.Col.Day"), axis], rows, words);
    }
}

public sealed partial class RoundsChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (!m.HasPoints) return ChartTable.Empty;
        int yd = CW.Places(m.Series.SelectMany(s => s.Points).Select(p => p.Value));
        var lines = m.Series.Select(s => new ChartLine(m.Series.Count > 1 ? s.Name : "", s.Points.Select(p => (p.Rounds, p.Value)).ToList())).ToList();
        return CW.Lines(lines, new(m.XName, "", 0), new(m.YName, "", yd));
    }
}

public sealed partial class BrassLengthChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Dots.Count == 0) return ChartTable.Empty;
        int d = CW.Places(m.Dots.Select(p => p.Length), 3);
        var rows = m.Dots.Select(p => (IReadOnlyList<string>)new List<string>
        {
            p.Firing.ToString(Loc.Culture), CW.Value(p.Length, d, m.Unit), Loc.T(p.Trim ? "Access.Brass.Trimmed" : "Access.Brass.Measured"),
        }).ToList();
        var words = new List<string>
        {
            CW.LineWords(m.LengthName, m.Dots.Select(p => ((double)p.Firing, p.Length)).ToList(), new(m.FiringName, "", 0), new(m.LengthName, m.Unit, d)),
        };
        if (m.TrimAt is { } t && double.IsFinite(t)) words.Add(CW.Pair(m.TrimAtName, CW.Value(t, d, m.Unit)));
        return CW.Table([m.FiringName, m.LengthName, Loc.T("Access.Col.Kind")], rows, words);
    }
}

public sealed partial class ManualChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Points.Count == 0) return ChartTable.Empty;
        int d = CW.Places(m.Points.SelectMany(p => new[] { p.Published, p.Model }));
        var rows = m.Points.Select(p => (IReadOnlyList<string>)new List<string>
        {
            CW.Value(p.Published, d, m.Unit), CW.Value(p.Model, d, m.Unit), CW.Value(p.Model - p.Published, d, m.Unit),
        }).ToList();
        var words = new List<string>
        {
            CW.LineWords(m.ModelName, m.Points.Select(p => (p.Published, p.Model)).ToList(), new(m.PublishedName, m.Unit, d), new(m.ModelName, m.Unit, d)),
        };
        return CW.Table([m.PublishedName, m.ModelName, Loc.T("Access.Col.Change")], rows, words);
    }
}

public sealed partial class ShiftChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Rows.Count == 0) return ChartTable.Empty;
        int d = CW.Places(m.Rows.SelectMany(r => new[] { r.Value ?? double.NaN, r.Low ?? double.NaN, r.High ?? double.NaN }), 2);
        var rows = m.Rows.Select(r => (IReadOnlyList<string>)new List<string>
        {
            r.Label, CW.Value(r.Value, d, m.Unit), CW.Value(r.Se, d, m.Unit), CW.Value(r.Low, d, m.Unit), CW.Value(r.High, d, m.Unit),
            r.Few ? Loc.T("Access.Words.Few") : "",
        }).ToList();
        var words = new List<string> { Loc.F("Access.Words.Rows", m.Rows.Count) };
        words.AddRange(CW.HighLow(m.Rows.Where(r => r.Value.HasValue).Select(r => (r.Label, r.Value!.Value)), d, m.Unit));
        if (m.ZeroName.Length > 0) words.Add(CW.Pair(m.ZeroName, CW.Value(0, d, m.Unit)));
        return CW.Table([Loc.T("Access.Col.Item"), Loc.T("Access.Col.Change"), Loc.T("Access.Col.Se"), Loc.T("Access.Col.Low"),
            Loc.T("Access.Col.High"), Loc.T("Access.Col.Note")], rows, words);
    }
}

public sealed partial class TraceChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        var lines = new List<ChartLine>();
        bool both = m.Measured != null && m.Model != null;
        if (m.Measured is { } a) lines.Add(new(both ? m.MeasuredName : "", CurveChart.Zip(a.TimeMs, a.Percent)));
        if (m.Model is { } b) lines.Add(new(both ? m.ModelName : "", CurveChart.Zip(b.TimeMs, b.Percent)));
        var extra = m.StartName.Length > 0 ? new[] { CW.Pair(m.StartName, CW.Value(0, 2, "ms")) } : null;
        return CW.Lines(lines, new(m.TimeAxis, "", 3), new(m.ShareAxis, "%", 0), extra);
    }
}

public sealed partial class FlatSpotChart
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Points.Count == 0 && m.Curve.Count == 0) return ChartTable.Empty;
        int cd = CW.Places(m.Points.Select(p => p.Charge).Concat(m.Curve.Select(c => c.Charge)), 2);
        string charge = Loc.T("Ladder.Charge");
        var cx = new ChartAxis(charge, m.ChargeUnit, cd);
        var words = new List<string>();
        if (m.Points.Count > 0)
            words.Add(CW.LineWords(m.MeasuredName, m.Points.Select(p => (p.Charge, p.Mean)).ToList(), cx, new(m.AxisName, m.VelocityUnit, 1)));
        if (m.Curve.Count > 0) words.Add(CW.LineWords(m.ModelName, m.Curve.Select(c => (c.Charge, c.Velocity)).ToList(), cx, new(m.AxisName, m.VelocityUnit, 0)));
        words.AddRange(m.Stretches.Select(f => CW.Pair(m.StretchName, Loc.F("Access.Words.Span", CW.Value(f.From, cd, m.ChargeUnit), CW.Value(f.To, cd, m.ChargeUnit)))));
        var rows = m.Points.Select(p => (IReadOnlyList<string>)new List<string>
        {
            CW.Value(p.Charge, cd, m.ChargeUnit), CW.Value(p.Mean, 1, m.VelocityUnit) + (double.IsFinite(p.Half) && p.Half > 0 ? " ± " + CW.Num(p.Half, 1) : ""),
            p.Shots.ToString(Loc.Culture),
        }).ToList();
        if (rows.Count == 0)
            return CW.Lines([new ChartLine(m.ModelName, m.Curve.Select(c => (c.Charge, c.Velocity)).ToList())], cx, new(m.AxisName, m.VelocityUnit, 0));
        return CW.Table([charge, m.MeasuredName, Loc.T("Access.Col.Shots")], rows, words);
    }
}

public sealed partial class HeatGrid
{
    /// <summary>A heat grid is already a table a screen reader walks cell by cell; its words say its size and where
    /// it is highest and lowest (by each cell's own text).</summary>
    internal static ChartTable Words(HeatGridModel m)
    {
        if (m.Cells.Count == 0 || m.Columns.Count == 0) return ChartTable.Empty;
        var words = new List<string>
        {
            CW.Pair(m.RowTitle.Length > 0 ? m.RowTitle : Loc.T("Access.Col.Rows"), m.Rows.Count.ToString(Loc.Culture)) + ", "
                + CW.Pair(m.ColumnTitle.Length > 0 ? m.ColumnTitle : Loc.T("Access.Col.Columns"), m.Columns.Count.ToString(Loc.Culture)),
        };
        var valued = m.Cells.Select((c, i) => (c, i)).Where(t => t.c.Value is { } v && double.IsFinite(v)).ToList();
        if (valued.Count > 1)
        {
            string Where(int i) => $"{(i / m.Columns.Count < m.Rows.Count ? m.Rows[i / m.Columns.Count] : "")} × {m.Columns[i % m.Columns.Count]}";
            var hi = valued.MaxBy(t => t.c.Value!.Value);
            var lo = valued.MinBy(t => t.c.Value!.Value);
            if (hi.c.Value > lo.c.Value)
            {
                words.Add(Loc.F("Access.Words.Highest", hi.c.Text, Where(hi.i)));
                words.Add(Loc.F("Access.Words.Lowest", lo.c.Text, Where(lo.i)));
            }
        }
        int over = m.Cells.Count(c => c.Over);
        if (over > 0) words.Add(Loc.F("Access.Words.Over", over));
        return CW.Only(words);
    }
}

public sealed partial class NodeStrip
{
    protected override object? DataKey => Model;

    protected override ChartTable BuildTable()
    {
        var m = Model;
        if (m.Nodes.Count == 0) return ChartTable.Empty;
        string ms = "ms";
        var rows = m.Nodes.Select(n => (IReadOnlyList<string>)new List<string>
        {
            n.Name, CW.Value(n.TimeMs, 3, ms),
            n.Nearest ? Loc.T("Access.Nodes.Nearest") : n.Tone == NodeTone.Unreliable ? Loc.T("Access.Nodes.Unreliable")
                : n.Tone == NodeTone.Doubtful ? Loc.T("Access.Nodes.Doubtful") : "",
        }).ToList();
        var words = new List<string> { CW.Pair(Loc.T("Access.Nodes.Load"), CW.Value(m.LoadMs, 3, ms)) };
        if (m.Nodes.FirstOrDefault(n => n.Nearest) is { } near) words.Add(CW.Pair(Loc.T("Access.Nodes.Nearest"), $"{near.Name}, {CW.Value(near.TimeMs, 3, ms)}"));
        return CW.Table([Loc.T("Access.Col.Item"), Loc.T("Access.Col.Time"), Loc.T("Access.Col.Note")], rows, words);
    }
}
