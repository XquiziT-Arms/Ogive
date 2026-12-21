using System.Globalization;

namespace Ogive.Core;

/// <summary>A rectangle in screen pixels (what the system reports for a monitor and a window's position).</summary>
public readonly record struct PixelBox(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    /// <summary>The pixels this box shares with another (0 when they do not meet).</summary>
    public long Overlap(PixelBox other)
    {
        long w = Math.Min(Right, other.Right) - (long)Math.Max(X, other.X);
        long h = Math.Min(Bottom, other.Bottom) - (long)Math.Max(Y, other.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }

    public bool Holds(PixelBox inner) => inner.X >= X && inner.Y >= Y && inner.Right <= Right && inner.Bottom <= Bottom;
}

/// <summary>A monitor as the system reports it: its whole area and the part windows may use (no menu bar, task bar or
/// Dock), both in pixels, and its scale (2 on a Retina screen, 1.5 for Windows' 150 %).</summary>
public sealed record ScreenInfo(PixelBox Bounds, PixelBox WorkArea, double Scaling, bool Primary);

/// <summary>The monitors there are now. The app reads them from Avalonia's <c>Screens</c>; the tests hand in a made-up
/// list, so a lost monitor and mixed scales are tested on a computer with one screen.</summary>
public interface IScreenList
{
    IReadOnlyList<ScreenInfo> All { get; }
}

/// <summary>A made-up list of monitors (tests, and a host that cannot tell).</summary>
public sealed class FixedScreens(params ScreenInfo[] screens) : IScreenList
{
    public IReadOnlyList<ScreenInfo> All { get; set; } = screens;
}

/// <summary>Where a window was: its top-left corner in pixels (as the system places windows) and its size in
/// device-independent units (as Avalonia sizes them), so the same window keeps its size on a screen of another scale.</summary>
public sealed class WindowPlace
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; } = 900;
    public double Height { get; set; } = 600;
    /// <summary>It filled its screen (the wall view's full screen).</summary>
    public bool FullScreen { get; set; }

    public WindowPlace Copy() => new() { X = X, Y = Y, Width = Width, Height = Height, FullScreen = FullScreen };

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y} {Width:0.#}x{Height:0.#}{(FullScreen ? " full" : "")}");
}

/// <summary>The places of the windows for one monitor setup.</summary>
public sealed class ScreenSetupPlaces
{
    /// <summary><see cref="ScreenFit.SetupKey"/> of the monitors these places were made on.</summary>
    public string Setup { get; set; } = "";
    /// <summary>Window id (a tile's id, or "wall") to its place.</summary>
    public Dictionary<string, WindowPlace> Places { get; set; } = [];
}

/// <summary>Where a window goes so it is always on a screen. Every place a window is given goes through
/// <see cref="Fit"/>: a place kept from a monitor that is no longer there, a size larger than the screen it lands on, a
/// screen of another scale. No Avalonia here; the window service hands in the monitors.</summary>
public static class ScreenFit
{
    /// <summary>The smallest a popped-out window is made (device-independent units).</summary>
    public const double MinWidth = 320, MinHeight = 220;
    /// <summary>The farthest a kept coordinate may be from 0 and the largest kept size: anything beyond is not a place.</summary>
    public const int MaxCoordinate = 1_000_000;
    public const double MaxSize = 20_000;
    /// <summary>How many monitor setups and windows per setup the preferences keep.</summary>
    public const int MaxSetups = 8, MaxPlaces = 32, MaxIdLength = 40, MaxSetupLength = 400;

    /// <summary>The monitor setup as a short text that stays the same while the same monitors sit in the same places at
    /// the same scales, whatever order the system lists them in: "1920x1080+0+0@1.5;2560x1440+1920+0@1".</summary>
    public static string SetupKey(IReadOnlyList<ScreenInfo> screens)
    {
        var parts = screens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ThenBy(s => s.Bounds.Width).ThenBy(s => s.Bounds.Height)
            .Select(s => string.Create(CultureInfo.InvariantCulture,
                $"{s.Bounds.Width}x{s.Bounds.Height}{Signed(s.Bounds.X)}{Signed(s.Bounds.Y)}@{Math.Round(s.Scaling, 2):0.##}"));
        string key = string.Join(";", parts);
        return key.Length > MaxSetupLength ? key[..MaxSetupLength] : key;
        static string Signed(int v) => v < 0 ? v.ToString(CultureInfo.InvariantCulture) : "+" + v.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A usable scale: the system's, or 1 when it reports none.</summary>
    public static double Scale(ScreenInfo s) => double.IsFinite(s.Scaling) && s.Scaling is >= 0.25 and <= 8 ? s.Scaling : 1;

    /// <summary>The window's box in pixels if it stood on that screen (its size scaled by that screen's scale).</summary>
    public static PixelBox BoxOn(WindowPlace place, ScreenInfo screen)
    {
        double s = Scale(screen);
        return new(place.X, place.Y, (int)Math.Round(Clean(place.Width, 900) * s), (int)Math.Round(Clean(place.Height, 600) * s));
    }

    /// <summary>The screen a window stands on: the one its top-left corner is on (the corner its place is kept by, so
    /// screens at different scales give one answer), else the one it covers most of, else none (null: it is off every
    /// screen).</summary>
    public static ScreenInfo? ScreenOf(WindowPlace place, IReadOnlyList<ScreenInfo> screens)
    {
        foreach (var s in screens)
            if (s.Bounds.Width > 0 && s.Bounds.Height > 0 && place.X >= s.Bounds.X && place.X < s.Bounds.Right && place.Y >= s.Bounds.Y && place.Y < s.Bounds.Bottom)
                return s;
        ScreenInfo? best = null;
        long most = 0;
        foreach (var s in screens)
        {
            long overlap = BoxOn(place, s).Overlap(s.WorkArea);
            if (overlap > most) { most = overlap; best = s; }
        }
        return best;
    }

    /// <summary>The main screen: the one the system calls primary, else the first.</summary>
    public static ScreenInfo? Primary(IReadOnlyList<ScreenInfo> screens) => screens.FirstOrDefault(s => s.Primary) ?? screens.FirstOrDefault();

    /// <summary>A window of that size in the middle of a screen's usable area (the size cut to fit it).</summary>
    public static WindowPlace Centered(ScreenInfo screen, double width, double height)
    {
        var place = new WindowPlace { Width = width, Height = height };
        Shrink(place, screen);
        var box = BoxOn(place, screen);
        place.X = screen.WorkArea.X + Math.Max(0, (screen.WorkArea.Width - box.Width) / 2);
        place.Y = screen.WorkArea.Y + Math.Max(0, (screen.WorkArea.Height - box.Height) / 2);
        return place;
    }

    /// <summary>The place made whole and on a screen. A window that covers part of a screen stays on that screen, moved
    /// in just far enough that all of it shows, and made smaller when it is larger than the screen; a window on no screen
    /// at all (its monitor was unplugged, or the place was kept on another setup) goes to the middle of the main screen.
    /// The size stays in device-independent units, so on a screen of another scale it keeps its size to the eye. With no
    /// screens known (a host that cannot tell) the place is only made whole.</summary>
    public static WindowPlace Fit(WindowPlace place, IReadOnlyList<ScreenInfo> screens)
    {
        var fitted = place.Copy();
        fitted.Width = Clean(fitted.Width, 900);
        fitted.Height = Clean(fitted.Height, 600);
        fitted.X = Math.Clamp(fitted.X, -MaxCoordinate, MaxCoordinate);
        fitted.Y = Math.Clamp(fitted.Y, -MaxCoordinate, MaxCoordinate);
        var usable = screens.Where(s => s.WorkArea.Width > 0 && s.WorkArea.Height > 0).ToList();
        if (usable.Count == 0) return fitted;
        var screen = ScreenOf(fitted, usable);
        if (screen == null) return Keep(Centered(Primary(usable)!, fitted.Width, fitted.Height), fitted.FullScreen);
        Shrink(fitted, screen);
        var box = BoxOn(fitted, screen);
        var work = screen.WorkArea;
        fitted.X = Math.Clamp(fitted.X, work.X, Math.Max(work.X, work.Right - box.Width));
        fitted.Y = Math.Clamp(fitted.Y, work.Y, Math.Max(work.Y, work.Bottom - box.Height));
        return fitted;
    }

    /// <summary>True when the whole window shows on one screen's usable area (what <see cref="Fit"/> always gives).</summary>
    public static bool OnScreen(WindowPlace place, IReadOnlyList<ScreenInfo> screens) =>
        screens.Any(s => s.WorkArea.Holds(BoxOn(place, s)));

    /// <summary>A second screen for a new window: the largest screen other than the one the main window is on; the main
    /// window's own when there is only one.</summary>
    public static ScreenInfo? Other(WindowPlace main, IReadOnlyList<ScreenInfo> screens)
    {
        var home = ScreenOf(main, screens) ?? Primary(screens);
        return screens.Where(s => s != home).OrderByDescending(s => (long)s.WorkArea.Width * s.WorkArea.Height).FirstOrDefault() ?? home;
    }

    static WindowPlace Keep(WindowPlace place, bool full) { place.FullScreen = full; return place; }

    static void Shrink(WindowPlace place, ScreenInfo screen)
    {
        double s = Scale(screen);
        double roomW = screen.WorkArea.Width / s, roomH = screen.WorkArea.Height / s;
        place.Width = Math.Min(Math.Max(place.Width, Math.Min(MinWidth, roomW)), roomW);
        place.Height = Math.Min(Math.Max(place.Height, Math.Min(MinHeight, roomH)), roomH);
        // whole pixels, rounded down, so the scaled box never comes out one pixel wider than the screen
        place.Width = Math.Floor(place.Width * s) / s;
        place.Height = Math.Floor(place.Height * s) / s;
    }

    static double Clean(double v, double fallback) => double.IsFinite(v) && v > 0 ? Math.Min(v, MaxSize) : fallback;

    /// <summary>The preferences' places made whole: known setups only, short ids, finite numbers, newest setup first and
    /// at most <see cref="MaxSetups"/> of them. False when anything had to be dropped or changed.</summary>
    public static bool Clean(List<ScreenSetupPlaces>? setups, out List<ScreenSetupPlaces> clean)
    {
        bool good = setups != null;
        clean = [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var setup in setups ?? [])
        {
            if (setup == null || string.IsNullOrEmpty(setup.Setup) || setup.Setup.Length > MaxSetupLength || !seen.Add(setup.Setup)) { good = false; continue; }
            var places = new Dictionary<string, WindowPlace>(StringComparer.Ordinal);
            foreach (var (id, place) in setup.Places ?? [])
            {
                if (!IsId(id) || place == null || places.Count >= MaxPlaces) { good = false; continue; }
                bool whole = double.IsFinite(place.Width) && double.IsFinite(place.Height) && place.Width is > 0 and <= MaxSize && place.Height is > 0 and <= MaxSize
                    && Math.Abs((long)place.X) <= MaxCoordinate && Math.Abs((long)place.Y) <= MaxCoordinate;
                if (!whole) { good = false; continue; }
                places[id] = place.Copy();
            }
            if (setup.Places == null) good = false;
            if (clean.Count >= MaxSetups) { good = false; continue; }
            clean.Add(new ScreenSetupPlaces { Setup = setup.Setup, Places = places });
        }
        return good;
    }

    /// <summary>A window id as Ogive writes one: lower-case letters, digits, dots and dashes.</summary>
    public static bool IsId(string? id) => id is { Length: > 0 and <= MaxIdLength } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-');

    /// <summary>Keeps a window's place under the setup, the setup moved to the front.</summary>
    public static void Remember(List<ScreenSetupPlaces> setups, string setupKey, string id, WindowPlace place)
    {
        if (!IsId(id) || setupKey.Length is 0 or > MaxSetupLength) return;
        int i = setups.FindIndex(s => s.Setup == setupKey);
        var setup = i >= 0 ? setups[i] : new ScreenSetupPlaces { Setup = setupKey };
        if (i >= 0) setups.RemoveAt(i);
        setups.Insert(0, setup);
        if (setup.Places.Count >= MaxPlaces && !setup.Places.ContainsKey(id)) return;
        setup.Places[id] = place.Copy();
        if (setups.Count > MaxSetups) setups.RemoveRange(MaxSetups, setups.Count - MaxSetups);
    }

    /// <summary>A window's place kept under the setup; null when there is none.</summary>
    public static WindowPlace? Recall(IEnumerable<ScreenSetupPlaces> setups, string setupKey, string id) =>
        setups.FirstOrDefault(s => s.Setup == setupKey)?.Places.GetValueOrDefault(id)?.Copy();
}
