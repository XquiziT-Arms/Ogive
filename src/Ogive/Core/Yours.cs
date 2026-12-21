namespace Ogive.Core;

/// <summary>The text size. The whole window is drawn larger (MainWindow's
/// <c>Scaled</c> transform), so every layout reflows at the new size.</summary>
public static class TextScale
{
    public const double Min = 1, Max = 2, Step = 0.05;
    /// <summary>The steps the keys and the search box move through (the slider moves in 5 % steps).</summary>
    public static readonly double[] Steps = [1.0, 1.1, 1.25, 1.5, 1.75, 2.0];

    /// <summary>A size as the prefs keep it: finite, in 5 % steps, from 100 % to 200 %.</summary>
    public static double Clean(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v / Step) * Step, Min, Max) : Min;

    /// <summary>The size actually drawn: the chosen one, but never so large that the window holds less than
    /// <paramref name="leastW"/> × <paramref name="leastH"/> of room (the smallest window Ogive is laid out for).
    /// And below 100 % in a window smaller than <paramref name="smallestW"/> × <paramref name="smallestH"/> (its
    /// least size, 960 × 540): a 1080p screen at 250 % holds a window of only about 768 × 412, where the sheets were cut
    /// off; there the whole window is drawn smaller, so it is still laid out in 960 × 540 (never under half size).</summary>
    public static double Effective(double chosen, double windowW, double windowH, double leastW, double leastH,
        double smallestW = 0, double smallestH = 0)
    {
        double c = Clean(chosen);
        if (!(windowW > 0 && windowH > 0 && leastW > 0 && leastH > 0)) return c;
        double floor = smallestW > 0 && smallestH > 0 ? Math.Clamp(Math.Min(windowW / smallestW, windowH / smallestH), 0.5, Min) : Min;
        return Math.Max(floor, Math.Min(c, Math.Min(windowW / leastW, windowH / leastH)));
    }

    /// <summary>The next step up (<paramref name="direction"/> &gt; 0) or down from <paramref name="current"/>.</summary>
    public static double Next(double current, int direction)
    {
        double c = Clean(current);
        if (direction > 0) { foreach (double s in Steps) if (s > c + 1e-9) return s; return Max; }
        for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i] < c - 1e-9) return Steps[i];
        return Min;
    }

    public static string Percent(double v) => Loc.F("Common.Percent", (Clean(v) * 100).ToString("0", Loc.Culture));
}

/// <summary>The canvas's result tiles, which the user picks and orders.</summary>
public static class ResultTiles
{
    public const string Velocity = "velocity", Pressure = "pressure", Fill = "fill", Burnt = "burnt", Time = "time";
    /// <summary>The rest of GMP's default result list (<c>ResultValueLists.Default</c>), offered as
    /// small tiles the user may add: effective efficiency, gas outflow velocity, spin, recoil energy and IPSC/MIP.</summary>
    public const string Efficiency = "efficiency", Outflow = "outflow", Spin = "spin", Recoil = "recoil", Factors = "factors";
    /// <summary>Today's tiles, in the canvas's own order: the canvas as it comes.</summary>
    public static readonly string[] All = [Velocity, Pressure, Fill, Burnt, Time];
    /// <summary>The tiles that are only shown when the user adds them, in GMP's order.</summary>
    public static readonly string[] Extra = [Efficiency, Outflow, Spin, Recoil, Factors];
    /// <summary>Every tile the user can pick: today's, then the extra ones.</summary>
    public static readonly string[] Offered = [.. All, .. Extra];

    /// <summary>The small tiles share a card when they stand together, as the three do on today's canvas.</summary>
    public static bool Small(string id) => id is not (Velocity or Pressure);

    /// <summary>The tiles to show, in order: known ids once each; an empty or unusable list is today's tiles.</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string>? tiles)
    {
        var list = (tiles ?? []).Where(t => t != null && Offered.Contains(t)).Distinct().ToList();
        return list.Count == 0 ? All : list;
    }

    public static bool IsDefault(IEnumerable<string>? tiles) => Normalize(tiles).SequenceEqual(All);

    /// <summary>One card on the canvas: a big tile, or small tiles side by side; its share of the row's width.</summary>
    public sealed record Card(IReadOnlyList<string> Tiles, double Weight)
    {
        public bool IsSmall => Small(Tiles[0]);
    }

    /// <summary>The cards for <paramref name="tiles"/>. Today's order gives today's row: velocity 1, pressure 1.45 and
    /// the three small tiles 1.45 between them.</summary>
    public static IReadOnlyList<Card> Cards(IEnumerable<string>? tiles)
    {
        var cards = new List<Card>();
        var run = new List<string>();
        void Flush()
        {
            // At most three small tiles share a card, as on today's canvas; more start the next card
            for (int i = 0; i < run.Count; i += 3)
            {
                var part = run.Skip(i).Take(3).ToList();
                cards.Add(new(part, Math.Max(0.75, 1.45 * part.Count / 3)));
            }
            run.Clear();
        }
        foreach (string t in Normalize(tiles))
        {
            if (Small(t)) { run.Add(t); continue; }
            Flush();
            cards.Add(new([t], t == Velocity ? 1 : 1.45));
        }
        Flush();
        return cards;
    }

    public static string Label(string id) => id switch
    {
        Velocity => Loc.T("Yours.TileVelocity"),
        Pressure => Loc.T("Yours.TilePressure"),
        Fill => Loc.T("Yours.TileFill"),
        Burnt => Loc.T("Yours.TileBurnt"),
        Efficiency => Loc.T("Result.Efficiency"),
        Outflow => Loc.T("Result.Outflow"),
        Spin => Loc.T("Result.Spin"),
        Recoil => Loc.T("Result.RecoilEnergy"),
        Factors => Loc.T("Result.IpscMip"),
        _ => Loc.T("Yours.TileTime"),
    };
}

/// <summary>The canvas's panels, which the user orders, hides, and puts on either side.</summary>
public static class CanvasPanels
{
    public const string Tiles = "tiles", Views = "views", Charts = "charts", Charge = "charge", Inspector = "inspector";
    /// <summary>The result column's panels top to bottom, as today; the messages line stays at the foot.</summary>
    public static readonly string[] Order = [Tiles, Views, Charts, Charge];
    /// <summary>The panels that may be hidden: the charts and the view switch (which holds the tools) always stay.</summary>
    public static readonly string[] Hideable = [Tiles, Charge, Inspector];

    public static IReadOnlyList<string> Normalize(IEnumerable<string>? order)
    {
        var list = (order ?? []).Where(p => p != null && Order.Contains(p)).Distinct().ToList();
        foreach (string p in Order) if (!list.Contains(p)) list.Add(p);
        return list;
    }

    public static IReadOnlyList<string> Hidden(IEnumerable<string>? hidden) =>
        (hidden ?? []).Where(p => p != null && Hideable.Contains(p)).Distinct().ToList();

    public static string Label(string id) => id switch
    {
        Tiles => Loc.T("Yours.PanelTiles"),
        Views => Loc.T("Yours.PanelViews"),
        Charts => Loc.T("Yours.PanelCharts"),
        Charge => Loc.T("Yours.PanelCharge"),
        _ => Loc.T("Yours.PanelInspector"),
    };
}

/// <summary>A saved layout for a task (say "At the bench" or "Reading"). Text size is kept with it when the
/// user asked for that (null: the layout leaves the text size as it is).</summary>
public sealed record ScreenLayout(string Name, List<string> Tiles, List<string> PanelOrder, List<string> HiddenPanels,
    bool InspectorRight, double? TextScale)
{
    public const int MaxLayouts = 20, MaxName = 60;
}

/// <summary>How the canvas is laid out: its tiles in order, its panels top to bottom, those hidden, and the
/// inspector's side. <see cref="Today"/> is the canvas as it has always been.</summary>
public sealed record CanvasLayout(IReadOnlyList<string> Tiles, IReadOnlyList<string> Panels, IReadOnlyList<string> Hidden, bool InspectorRight)
{
    public static readonly CanvasLayout Today = new(ResultTiles.All, CanvasPanels.Order, [], false);

    public static CanvasLayout From(IEnumerable<string>? tiles, IEnumerable<string>? panels, IEnumerable<string>? hidden, bool right) =>
        new(ResultTiles.Normalize(tiles), CanvasPanels.Normalize(panels), CanvasPanels.Hidden(hidden), right);

    public bool Shows(string panel) => !Hidden.Contains(panel);

    public bool IsToday => Tiles.SequenceEqual(Today.Tiles) && Panels.SequenceEqual(Today.Panels) && Hidden.Count == 0 && !InspectorRight;

    public bool Same(CanvasLayout o) => Tiles.SequenceEqual(o.Tiles) && Panels.SequenceEqual(o.Panels)
        && Hidden.OrderBy(h => h).SequenceEqual(o.Hidden.OrderBy(h => h)) && InspectorRight == o.InspectorRight;
}

/// <summary>Favourite powders and bullets, pinned at the top of the pickers. A favourite is known by its
/// maker and name (a bullet also by its weight and diameter), so it still matches after the database is updated or
/// another one is chosen.</summary>
public static class Favourites
{
    public const int MaxEach = 60, MaxKey = 400;

    public static string PowderKey(string maker, string name) => Join(maker, name);

    public static string BulletKey(string maker, string name, double grain, double diameterMm) =>
        Join(maker, name, grain > 0 ? grain.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "",
            diameterMm > 0 ? diameterMm.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "");

    /// <summary>Keys are kept as the database writes the names (to show them) and matched without regard to case.</summary>
    public static readonly StringComparer Compare = StringComparer.OrdinalIgnoreCase;

    static string Join(params string[] parts) => string.Join("|", parts.Select(p => (p ?? "").Replace("|", "/").Trim()));

    /// <summary>A list as the prefs keep it: no blanks, no repeats, no overlong keys, at most <see cref="MaxEach"/>.</summary>
    public static List<string> Clean(IEnumerable<string>? keys) =>
        (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k) && k.Length <= MaxKey && k.Contains('|')).Distinct(Compare).Take(MaxEach).ToList();

    public static bool Has(IEnumerable<string> list, string key) => list.Contains(key, Compare);

    /// <summary>The words a favourite shows in the lists: maker and name, and a bullet's weight.</summary>
    public static string Label(string key)
    {
        var parts = key.Split('|');
        string text = string.Join(" ", parts.Take(2).Where(p => p.Length > 0));
        if (parts.Length > 2 && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gr) && gr > 0)
            text += " · " + Loc.F("Yours.Grains", gr.ToString("0.#", Loc.Culture));
        return text;
    }

    /// <summary>Adds or takes away <paramref name="key"/>; true when it is now a favourite.</summary>
    public static bool Toggle(List<string> list, string key)
    {
        if (list.RemoveAll(k => Compare.Equals(k, key)) > 0) return false;
        list.Insert(0, key);
        if (list.Count > MaxEach) list.RemoveRange(MaxEach, list.Count - MaxEach);
        return true;
    }
}
