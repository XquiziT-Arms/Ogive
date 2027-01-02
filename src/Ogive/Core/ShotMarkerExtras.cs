using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Grt.Core.Import.ShotMarker;

namespace Ogive.Core;

/// <summary>A least-squares straight line y = Intercept + Slope·x through N points, and how much of y's spread it explains
/// (r², 0 to 1).</summary>
public sealed record LineFit(int N, double Slope, double Intercept, double R2);

/// <summary>The mean and the sample standard deviation (n − 1) of N values; Sd is NaN for fewer than two.</summary>
public sealed record MeanSd(int N, double Mean, double Sd);

/// <summary>A shot's bullet angles as ShotMarker's shot log gives them (degrees).</summary>
public sealed record ShotAngles(double YawDeg, double PitchDeg);

/// <summary>One shot of a string that counts here: its number in the string, its velocity (m/s), its vertical impact
/// (mm, up positive, as ShotMarker gives it) and its angles when the shot log has them.</summary>
public sealed record SmExtraShot(int Number, double VelocityMs, double VerticalMm, ShotAngles? Angles);

/// <summary>What a string shows: its shots with a velocity and a position (sighters and left-out shots not counted), the
/// line of vertical impact on velocity (null when it cannot be drawn), whether that line says anything
/// (<see cref="ShotMarkerExtras.ClearLink"/>), and the yaw and pitch of its shots (null when the file has none).</summary>
public sealed record SmStringExtras(SmString String, IReadOnlyList<SmExtraShot> Shots, LineFit? Fit, bool Clear, MeanSd? Yaw, MeanSd? Pitch)
{
    public bool HasAngles => Yaw != null;
}

/// <summary>What a ShotMarker export shows beyond the group. Per string, the velocity of each shot against its
/// vertical impact with a least-squares line (a string that climbs with speed shows a slope; one without a clear link says
/// so), and each shot's yaw and pitch from the shot log's own columns. Display and statistics only: the strings are GMP's
/// (<see cref="ShotMarkerImport"/>); the angles are read here because GMP's reader does not keep them, from the same
/// blocks, in the same order, and matched to GMP's shots by their position so a shot is never given another's angles.</summary>
public static class ShotMarkerExtras
{
    /// <summary>Fewer shots than this and a line says nothing, whatever its r².</summary>
    public const int MinShots = 8;
    /// <summary>A line that explains less of the vertical spread than this is no clear link.</summary>
    public const double MinR2 = 0.3;

    /// <summary>The least-squares line through the points; null for fewer than two, a value that is not finite, or all
    /// at one x. r² is 1 when every y is the same (the line passes through them all).</summary>
    public static LineFit? Fit(IReadOnlyList<(double X, double Y)> points)
    {
        int n = points.Count;
        if (n < 2 || points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y))) return null;
        double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
        double sxx = 0, sxy = 0, syy = 0;
        foreach (var (x, y) in points)
        {
            sxx += (x - mx) * (x - mx);
            sxy += (x - mx) * (y - my);
            syy += (y - my) * (y - my);
        }
        if (!(sxx > 1e-12 * Math.Max(1, mx * mx))) return null;
        double slope = sxy / sxx;
        double r2 = syy > 0 ? Math.Clamp(sxy * sxy / (sxx * syy), 0, 1) : 1;
        return new LineFit(n, slope, my - slope * mx, r2);
    }

    /// <summary>Whether a line shows a clear link: enough shots and enough of the spread explained.</summary>
    public static bool ClearLink(LineFit? fit) => fit is { N: >= MinShots } f && f.R2 >= MinR2;

    /// <summary>The mean and sample SD of the values; null for none.</summary>
    public static MeanSd? Stats(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return null;
        double mean = values.Average();
        double sd = values.Count < 2 ? double.NaN : Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
        return new MeanSd(values.Count, mean, sd);
    }

    /// <summary>Slope (mm of vertical per m/s) in inches per 100 fps.</summary>
    public static double InchesPer100Fps(double mmPerMs) => mmPerMs * 100 * 0.3048 / 25.4;

    /// <summary>A string's figures: its shots that count (<see cref="ShotMarkerImport.VelocityShots"/> with a position),
    /// the line of vertical on velocity and the angles, when <paramref name="angles"/> holds one for each of the string's
    /// shots in order (else none are shown).</summary>
    public static SmStringExtras Of(SmString s, IReadOnlyList<ShotAngles?>? angles)
    {
        bool aligned = angles != null && angles.Count == s.Shots.Count;
        var index = new Dictionary<SmShot, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < s.Shots.Count; i++) index[s.Shots[i]] = i;
        var shots = ShotMarkerImport.VelocityShots(s)
            .Where(sh => sh.IsPlottable)
            .Select(sh => new SmExtraShot(sh.Number, sh.VelocityMps!.Value, sh.YMm, aligned ? angles![index[sh]] : null))
            .ToList();
        var fit = Fit([.. shots.Select(x => (x.VelocityMs, x.VerticalMm))]);
        var withAngles = shots.Where(x => x.Angles != null).Select(x => x.Angles!).ToList();
        return new SmStringExtras(s, shots, fit, ClearLink(fit),
            Stats([.. withAngles.Select(a => a.YawDeg)]), Stats([.. withAngles.Select(a => a.PitchDeg)]));
    }

    /// <summary>The strings of an export with their figures, in GMP's order; a .tar has no angles (its shots carry none
    /// that GMP reads). <paramref name="log"/> gets what could not be read.</summary>
    public static IReadOnlyList<SmStringExtras> Read(string path, IList<string> log)
    {
        var strings = ShotMarkerImport.Read(path, log);
        IReadOnlyList<CsvString>? csv = null;
        if (strings.Count > 0 && Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var r = new StreamReader(path);
                csv = CsvStrings(r);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("shotmarker angles", e); }
        }
        var result = new List<SmStringExtras>();
        for (int i = 0; i < strings.Count; i++)
            result.Add(Of(strings[i], csv != null && csv.Count == strings.Count ? AnglesFor(strings[i], csv[i]) : null));
        return result;
    }

    /// <summary>One string of the shot log as read here: each shot row's position and its angles (null when a cell is
    /// empty or not a number).</summary>
    public sealed record CsvShot(double XMm, double YMm, ShotAngles? Angles);
    public sealed record CsvString(IReadOnlyList<CsvShot> Shots);

    /// <summary>The angles of the string's shots in order, when the shot log's string has the same shots at the same
    /// positions; else null (never a shot given another's angles).</summary>
    public static IReadOnlyList<ShotAngles?>? AnglesFor(SmString s, CsvString csv)
    {
        if (csv.Shots.Count != s.Shots.Count) return null;
        for (int i = 0; i < csv.Shots.Count; i++)
            if (csv.Shots[i].XMm != s.Shots[i].XMm || csv.Shots[i].YMm != s.Shots[i].YMm) return null;
        return csv.Shots.Select(x => x.Angles).ToList();
    }

    static readonly Regex IdPrefix = new(@"^(?<prefix>[A-Za-z]*?)S?(?<num>\d+)$", RegexOptions.Compiled);

    /// <summary>The shot log's strings as GMP's reader (SmCsvReader) makes them: a block per string header, its shot rows
    /// (a row without a position is skipped), split by the shot id's letter prefix (the block's own target first, then the
    /// others in the order they first appear), a block without shots left out.</summary>
    public static IReadOnlyList<CsvString> CsvStrings(TextReader csv)
    {
        var result = new List<CsvString>();
        List<(string Prefix, CsvShot Shot)>? rows = null;
        string[]? columns = null;

        void Flush()
        {
            if (rows is { Count: > 0 })
            {
                var order = new List<string>();
                foreach (var (p, _) in rows) if (!order.Contains(p)) order.Add(p);
                string first = order.Contains("") ? "" : order[0];
                foreach (string p in new[] { first }.Concat(order.Where(x => x != first)))
                    result.Add(new CsvString([.. rows.Where(r => r.Prefix == p).Select(r => r.Shot)]));
            }
            rows = null;
            columns = null;
        }

        while (csv.ReadLine() is { } line)
        {
            if (line.Trim().Length == 0) continue;
            string[] cells = Split(line);
            if (cells.Any(c => Is(c, "x mm")) && cells.Any(c => Is(c, "y mm")))
            {
                columns = cells;
                rows = [];
                continue;
            }
            if (columns == null || cells.Length > 0 && cells[0].Trim().Length > 0)
            {
                if (rows != null) Flush();
                continue;
            }
            double? Col(string name)
            {
                int i = Array.FindIndex(columns, c => Is(c, name));
                return i >= 0 && i < cells.Length && double.TryParse(cells[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
            }
            if (Col("x mm") is not { } x || Col("y mm") is not { } y) continue;
            int idAt = Array.FindIndex(columns, c => Is(c, "id"));
            string id = idAt >= 0 && idAt < cells.Length ? cells[idAt].Trim() : "";
            var m = id.Length > 0 ? IdPrefix.Match(id) : Match.Empty;
            string prefix = m.Success ? m.Groups["prefix"].Value : "";
            ShotAngles? angles = Col("yaw deg") is { } yaw && Col("pitch deg") is { } pitch && double.IsFinite(yaw) && double.IsFinite(pitch)
                ? new ShotAngles(yaw, pitch) : null;
            rows!.Add((prefix, new CsvShot(x, y, angles)));
        }
        Flush();
        return result;
    }

    static bool Is(string cell, string name) => cell.Trim().Equals(name, StringComparison.OrdinalIgnoreCase);

    static string[] Split(string line)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (c == ',' && !quoted) { cells.Add(cur.ToString()); cur.Clear(); continue; }
            cur.Append(c);
        }
        cells.Add(cur.ToString());
        return [.. cells];
    }
}
