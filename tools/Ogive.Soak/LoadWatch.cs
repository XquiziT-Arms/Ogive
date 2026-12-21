using System.Diagnostics;
using System.Globalization;

namespace Ogive.Soak;

/// <summary>The machine's load average, logged every 10 minutes beside the CSV (soak.load.csv). If it
/// stays above 4 for more than 10 minutes (two readings in a row, 10 minutes apart, both above) the run is "not quiet"
/// and is done again.</summary>
public sealed class LoadWatch
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    public const double Limit = 4;
    public const string Header = "elapsed_s,load_1m,load_5m,load_15m,not_quiet";

    readonly List<(TimeSpan At, double One)> readings = new();

    public int Count => readings.Count;
    public double Highest => readings.Count == 0 ? 0 : readings.Max(r => r.One);

    /// <summary>True once the load has been above the limit from one reading to a later one at least an interval
    /// away, with every reading between them above too.</summary>
    public bool NotQuiet { get; private set; }

    public void Add(TimeSpan at, double oneMinute)
    {
        readings.Add((at, oneMinute));
        if (NotQuiet) return;
        int i = readings.Count - 1;
        if (readings[i].One <= Limit) return;
        int first = i;
        while (first > 0 && readings[first - 1].One > Limit) first--;
        if (readings[i].At - readings[first].At >= Interval) NotQuiet = true;
    }

    public static string Line(TimeSpan at, (double One, double Five, double Fifteen) l, bool notQuiet) =>
        string.Join(",", at.TotalSeconds.ToString("0", CultureInfo.InvariantCulture),
            l.One.ToString("0.00", CultureInfo.InvariantCulture), l.Five.ToString("0.00", CultureInfo.InvariantCulture),
            l.Fifteen.ToString("0.00", CultureInfo.InvariantCulture), notQuiet ? "1" : "0");

    /// <summary>The three load averages from "0.52 0.41 0.30 1/234 5678" (/proc/loadavg) or "{ 0.52 0.41 0.30 }" (macOS
    /// sysctl vm.loadavg); null when the text is neither.</summary>
    public static (double One, double Five, double Fifteen)? Parse(string text)
    {
        var parts = text.Split(new[] { ' ', '{', '}', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return null;
        var v = new double[3];
        for (int i = 0; i < 3; i++)
            if (!double.TryParse(parts[i].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return (v[0], v[1], v[2]);
    }

    /// <summary>The load now; null on Windows (it has no load average) or when it cannot be read.</summary>
    public static (double One, double Five, double Fifteen)? Read()
    {
        try
        {
            if (File.Exists("/proc/loadavg")) return Parse(File.ReadAllText("/proc/loadavg"));
            if (OperatingSystem.IsMacOS())
            {
                var info = new ProcessStartInfo("/usr/sbin/sysctl", "-n vm.loadavg") { RedirectStandardOutput = true, UseShellExecute = false };
                using var p = Process.Start(info);
                if (p == null) return null;
                string text = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                return Parse(text);
            }
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Trace.TraceWarning($"Soak: load average: {e.Message}");
        }
        return null;
    }
}
