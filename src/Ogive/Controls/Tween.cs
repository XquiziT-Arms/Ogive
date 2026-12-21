using System.Diagnostics;
using Avalonia.Threading;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>Runs a value from 0 to 1 on Ogive's easing curve and hands each step to a callback. Starting again
/// while it runs simply restarts it; with motion off it lands at once.</summary>
public sealed class Tween(Action<double> apply)
{
    DispatcherTimer? _timer;
    readonly Stopwatch _clock = new();
    TimeSpan _duration;

    public bool Running => _timer?.IsEnabled == true;

    public void Start(TimeSpan duration)
    {
        if (!Tokens.Motion || duration <= TimeSpan.Zero) { _timer?.Stop(); apply(1); return; }
        _duration = duration;
        _clock.Restart();
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1000.0 / 90), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();
        apply(0);
    }

    void Tick()
    {
        double t = _clock.Elapsed.TotalMilliseconds / _duration.TotalMilliseconds;
        if (t >= 1) { _timer!.Stop(); apply(1); }
        else apply(Tokens.Ease(t));
    }
}

/// <summary>Drawing helpers shared by the charts.</summary>
static class Draw
{
    /// <summary>A label's or tip's edge kept inside [<paramref name="lo"/>, <paramref name="hi"/>]. When the control is
    /// narrower than the label the bounds cross, and <c>Math.Clamp</c> throws there, inside Render (This keeps the low
    /// bound instead.</summary>
    internal static double Within(double value, double lo, double hi) => Math.Max(lo, Math.Min(value, hi));

    /// <summary>A size is at least <paramref name="least"/> and finite. Written so that NaN fails: <c>w &lt; 120</c> is
    /// false for NaN, so an early return written that way let a NaN size through.</summary>
    internal static bool AtLeast(double size, double least) => size >= least && double.IsFinite(size);

    /// <summary>The ticks from the first multiple of <paramref name="step"/> at or above <paramref name="from"/> up to
    /// <paramref name="to"/> (with <paramref name="slack"/>), at most <paramref name="most"/> of them. Counted, not
    /// added up: <c>v += step</c> never moves past a value whose last bit is larger than the step, so a loop written that
    /// way could hang on a huge or non-finite axis. None when the step or ends are not finite.</summary>
    internal static IEnumerable<double> Ticks(double from, double to, double step, double slack = 1e-9, int most = 64)
    {
        if (!(step > 0) || !double.IsFinite(step) || !double.IsFinite(from) || !double.IsFinite(to)) yield break;
        double first = Math.Ceiling(from / step - 1e-9) * step;
        for (int k = 0; k < most; k++)
        {
            double v = first + k * step;
            if (v > to + slack) yield break;
            yield return v;
        }
    }

    public static Avalonia.Media.FormattedText Text(string s, Avalonia.Media.FontFamily family, double size, Avalonia.Media.IBrush brush,
        Avalonia.Media.FontWeight weight = Avalonia.Media.FontWeight.Normal)
    {
        var t = new Avalonia.Media.FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, Avalonia.Media.FlowDirection.LeftToRight,
            new Avalonia.Media.Typeface(family, Avalonia.Media.FontStyle.Normal, weight), size, brush);
        t.SetFontFeatures(Tabular);
        return t;
    }

    static readonly Avalonia.Media.FontFeatureCollection Tabular = [Avalonia.Media.FontFeature.Parse("tnum")];

    /// <summary>Round axis steps: 1, 2, 2.5 or 5 times a power of ten, about <paramref name="count"/> of them.</summary>
    public static double NiceStep(double range, int count)
    {
        if (!(range > 0)) return 1;
        double raw = range / Math.Max(1, count), mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), n = raw / mag;
        return (n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10) * mag;
    }

    public static string Tick(double v, double step)
    {
        if (Math.Abs(v) < step * 1e-6) v = 0;
        int d = step >= 1 ? 0 : Math.Min(4, (int)Math.Ceiling(-Math.Log10(step) - 1e-9));
        if (step >= 1 || d == 0) return v.ToString("N0", Ogive.Core.Loc.Culture);
        return v.ToString("F" + d, Ogive.Core.Loc.Culture);
    }

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
