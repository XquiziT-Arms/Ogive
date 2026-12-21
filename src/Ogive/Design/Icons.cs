using Avalonia.Media;

namespace Ogive.Design;

/// <summary>Ogive's own icons: line drawings on a 24 unit grid, stroked 1.6 with round ends (see the Icon control).
/// All are drawn for Ogive; add one by adding a name and its path here.</summary>
public static class Icons
{
    static readonly Dictionary<string, string> Paths = new()
    {
        ["search"] = "M11 4a7 7 0 1 0 0 14a7 7 0 0 0 0-14z M16.2 16.2L20 20",
        ["sun"] = "M12 8a4 4 0 1 0 0 8a4 4 0 0 0 0-8z M12 2.5v2 M12 19.5v2 M2.5 12h2 M19.5 12h2 M5.3 5.3l1.4 1.4 M17.3 17.3l1.4 1.4 M5.3 18.7l1.4-1.4 M17.3 6.7l1.4-1.4",
        ["moon"] = "M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z",
        ["plus"] = "M12 5v14 M5 12h14",
        ["folder"] = "M3.5 7a2 2 0 0 1 2-2h4l2 2.5h7a2 2 0 0 1 2 2V17a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z",
        ["save"] = "M5 4h11l3 3v12a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1z M8.5 4v4.5h6V4 M8 20v-6h8v6",
        ["undo"] = "M8 5L4 9l4 4 M4 9h10a5 5 0 0 1 0 10h-3",
        ["redo"] = "M16 5l4 4-4 4 M20 9H10a5 5 0 0 0 0 10h3",
        ["pin"] = "M9 3.5h6l-1 5.5l3 3v2H7v-2l3-3z M12 14v6.5",
        ["close"] = "M6.5 6.5l11 11 M17.5 6.5l-11 11",
        ["check"] = "M5 12.5l4.5 4.5L19 7.5",
        ["pen"] = "M15.5 4.5l4 4L9 19l-5 1 1-5z M13 7l4 4",
        ["alert"] = "M12 4L21.5 20h-19z M12 10v4.5 M12 17.2v.3",
        ["stop"] = "M8.3 3h7.4L21 8.3v7.4L15.7 21H8.3L3 15.7V8.3z M12 7.5v6 M12 16.4v.3",
        ["cartridge"] = "M9 21V11.5l1.5-2V7c0-2 .7-3.6 1.5-5c.8 1.4 1.5 3 1.5 5v2.5l1.5 2V21z M9 18h6",
        ["bullet"] = "M3 8.5h8c4 0 7.5 1.6 10 3.5c-2.5 1.9-6 3.5-10 3.5H3z M7 8.5v7",
        ["powder"] = "M12 3c.5 3 4.5 5 4.5 10a4.5 4.5 0 0 1-9 0c0-2 1-3.2 2-4c.2 1.6 1 2.4 1.5 2.6C11 9 10.8 5.8 12 3z",
        ["barrel"] = "M2.5 9.5h17v5h-17z M19.5 8.5h2v7h-2z M5.5 12h11",
        ["ladder"] = "M5 20v-4 M10 20v-8 M15 20v-11 M20 20V5",
        ["canvas"] = "M3 19c3 0 4-13 7-13s4 10 11 11",
        ["library"] = "M4 4h7v7H4z M13 4h7v7h-7z M4 13h7v7H4z M13 13h7v7h-7z",
        ["info"] = "M12 3a9 9 0 1 0 0 18a9 9 0 0 0 0-18z M12 11v5.5 M12 7.6v.3",
        ["help"] = "M12 3a9 9 0 1 0 0 18a9 9 0 0 0 0-18z M9.6 9.4a2.5 2.5 0 1 1 3.4 2.4c-.6.3-1 .8-1 1.5v.6 M12 16.4v.3",
        ["chevron"] = "M9 6l6 6-6 6",
        ["back"] = "M15 6l-6 6 6 6",
        ["sliders"] = "M4 7h9 M17 7h3 M4 12h3 M11 12h9 M4 17h11 M19 17h1 M15 5v4 M9 10v4 M17 15v4",
        ["copy"] = "M9 9h10v11H9z M15 9V4.5H5V16h4",
        ["export"] = "M12 15V4 M8 8l4-4 4 4 M5 14v5a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-5",
        ["download"] = "M12 4v11 M8 11l4 4 4-4 M5 14v5a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1v-5",   // The update check
        ["flame"] = "M12 3c.5 3 4.5 5 4.5 10a4.5 4.5 0 0 1-9 0c0-2 1-3.2 2-4c.2 1.6 1 2.4 1.5 2.6C11 9 10.8 5.8 12 3z",
        ["wave"] = "M2.5 12c2.2-6 4.2-6 6.4 0s4.2 6 6.4 0s3.4-5 6.2-1.5",
        ["down"] = "M6 9l6 6 6-6",
        ["up"] = "M6 15l6-6 6 6",
        ["trash"] = "M5 7h14 M9.5 7V4.5h5V7 M7 7l1 13h8l1-13 M10 11v5.5 M14 11v5.5",
        ["arrow"] = "M5 12h14 M13 6l6 6-6 6",
        ["clock"] = "M12 3a9 9 0 1 0 0 18a9 9 0 0 0 0-18z M12 7v5l3.5 2",
        ["file"] = "M6 3h8l4 4v14H6z M14 3v4h4",
        ["ruler"] = "M3 15L15 3l6 6L9 21z M7.5 13.5l1.5 1.5 M10.5 10.5l1.5 1.5 M13.5 7.5l1.5 1.5",
        ["star"] = "M12 3.5l2.6 5.3 5.9.9-4.3 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.3-4.1 5.9-.9z",
        ["lock"] = "M7.5 11V8a4.5 4.5 0 0 1 9 0v3 M5.5 11h13v9.5h-13z M12 14.5v2.5",
        ["shield"] = "M12 3l7.5 3v5.5c0 4.5-3 8-7.5 9.5c-4.5-1.5-7.5-5-7.5-9.5V6z M12 8v5 M12 15.8v.3",
        ["swap"] = "M7 4L3.5 7.5L7 11 M3.5 7.5h17 M17 13l3.5 3.5L17 20 M20.5 16.5h-17",
        ["keypad"] = "M6 2.5h12a1.5 1.5 0 0 1 1.5 1.5v16a1.5 1.5 0 0 1-1.5 1.5H6A1.5 1.5 0 0 1 4.5 20V4A1.5 1.5 0 0 1 6 2.5z M8 6h8 M8.5 10.5h.01 M12 10.5h.01 M15.5 10.5h.01 M8.5 14h.01 M12 14h.01 M15.5 14h.01 M8.5 17.5h.01 M12 17.5h.01 M15.5 17.5h.01",
        ["target"] = "M12 4a8 8 0 1 0 0 16a8 8 0 0 0 0-16z M12 9.5a2.5 2.5 0 1 0 0 5a2.5 2.5 0 0 0 0-5z M12 1.5V4 M12 20v2.5 M1.5 12H4 M20 12h2.5",
        // The Accessibility page, an open eye
        ["eye"] = "M2 12c2.5-4.5 6-7 10-7s7.5 2.5 10 7c-2.5 4.5-6 7-10 7s-7.5-2.5-10-7z M12 9a3 3 0 1 0 0 6a3 3 0 0 0 0-6z",
    };

    static readonly Dictionary<string, Geometry> Cache = new();

    public static Geometry Get(string name)
    {
        if (Cache.TryGetValue(name, out var g)) return g;
        g = Geometry.Parse(Paths.TryGetValue(name, out var p) ? p : Paths["info"]);
        Cache[name] = g;
        return g;
    }

    public static IEnumerable<string> Names => Paths.Keys;

    /// <summary>An icon's path data (the same text <see cref="Get"/> parses), for drawing it where Avalonia is not
    /// (the load card's PDF).</summary>
    public static string Data(string name) => Paths.TryGetValue(name, out var p) ? p : Paths["info"];

    /// <summary>The Ogive mark on a 24 grid: a bullet's pointed arch, with a pressure curve rising inside it.</summary>
    public const string MarkArch = "M6.5 20.5V13C6.5 8.6 8.9 5.2 12 2.6C15.1 5.2 17.5 8.6 17.5 13V20.5";
    public const string MarkCurve = "M6.5 17.5C9 17.5 9.6 11.5 11.4 11.5C13.2 11.5 13.6 15.4 17.5 15.8";
}
