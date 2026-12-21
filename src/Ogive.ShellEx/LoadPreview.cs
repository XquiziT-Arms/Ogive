using Grt.Core;
using Grt.Engine;

namespace Ogive.ShellEx;

/// <summary>What a load's thumbnail and preview show: its pressure curve as GMP's engine gives it, run in the model of
/// Gordon's Reloading Tool with the load's own powder (no database is opened in Explorer), and the few numbers beside
/// it. A model estimate, labelled so wherever it is shown.</summary>
public sealed class PreviewData
{
    public required double[] TimeMs { get; init; }
    public required double[] PressureBar { get; init; }
    public required double MaxPressureBar { get; init; }
    /// <summary>The cartridge's maximum allowed pressure in bar; 0 = not set.</summary>
    public required double MaxAllowedBar { get; init; }
    public required double VelocityMs { get; init; }
    /// <summary>Caliber, bullet and powder as the load names them (empty when it does not).</summary>
    public required string Caliber { get; init; }
    public required string Bullet { get; init; }
    public required string Powder { get; init; }

    /// <summary>GMP's rule for "this result has numbers to show", and a curve to draw.</summary>
    public bool HasCurve => TimeMs.Length > 1;
}

public static class LoadPreview
{
    /// <summary>A load's bytes as Explorer hands them over: no larger than GMP reads (<see cref="BoundedFile.MaxBytes"/>).
    /// They are read as GMP reads a file (<see cref="GrtLoadFile.Open"/>: no DTD, the same fixes), from a private copy
    /// that is deleted again. Null when the bytes are not a load the engine can run.</summary>
    public static PreviewData? Read(Stream bytes, string? tempFolder = null)
    {
        string folder = tempFolder ?? Path.GetTempPath();
        string path = Path.Combine(folder, "ogive-preview-" + Guid.NewGuid().ToString("N") + GrtLoadFile.Extension);
        try
        {
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.None))
            {
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = bytes.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += n;
                    if (total > BoundedFile.MaxBytes) return null;
                    file.Write(buffer, 0, n);
                }
            }
            return Run(GrtLoadFile.Open(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidOperationException
            or FormatException or ArgumentException or OverflowException or NullReferenceException or KeyNotFoundException or IndexOutOfRangeException
            or NotSupportedException or ObjectDisposedException)
        {
            return null;
        }
        finally
        {
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The load through GMP's <c>Interior.Run</c> with GMP's default settings (the model of Gordon's Reloading
    /// Tool). Null when the result has no numbers (GMP's rule).</summary>
    public static PreviewData? Run(LoadDocument doc)
    {
        var load = doc.Snapshot();
        var (w, _) = GrtLoad.Parse(load);
        var r = Interior.Run(load, new Settings());
        if (r.invalidData || r.invalidPressure || r.invalidPropellant || r.Points.Count < 2) return null;
        var time = new double[r.Points.Count];
        var pressure = new double[r.Points.Count];
        for (int i = 0; i < time.Length; i++) { time[i] = r.Points[i].time; pressure[i] = r.Points[i].pressure; }
        return new PreviewData
        {
            TimeMs = time, PressureBar = pressure, MaxPressureBar = r.MaxPressure, MaxAllowedBar = w.pMaxZul,
            VelocityMs = r.MuzzleVelocity,
            Caliber = Text(doc, "caliber", "CaliberName"),
            Bullet = Join(Text(doc, "projectile", "mname"), Text(doc, "projectile", "pname")),
            Powder = Join(Text(doc, "propellant", "mname"), Text(doc, "propellant", "pname")),
        };
    }

    static string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));

    /// <summary>An input's text through GMP's <see cref="LoadDocument.Get"/>, as Ogive's Library card reads it
    /// (<c>Prefs.Card</c>), on one line and cut to a line's length.</summary>
    static string Text(LoadDocument doc, string section, string input)
    {
        var value = (doc.Get(section, input) ?? "").Trim().Replace('\r', ' ').Replace('\n', ' ');
        return value.Length > 80 ? value[..79] + "…" : value;
    }
}
