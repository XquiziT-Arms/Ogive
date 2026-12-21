using Avalonia.Controls;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Features.Screens;

/// <summary>What the shell asks of the window service. No window types here, so the shell's view model
/// stays free of Avalonia's windows; a host without windows (tests of the view models) has none.</summary>
public interface IPopOuts
{
    /// <summary>Opens the tile in a window of its own (brings it to the front when it is open already).</summary>
    void PopOut(string tileId);
    /// <summary>Opens the wall view (brings it to the front when it is open already).</summary>
    void ShowWall();
    /// <summary>Gives the keys to the next Ogive window (the previous one when <paramref name="back"/>).</summary>
    void Step(bool back);
    /// <summary>How many windows are popped out (the wall view counts).</summary>
    int Count { get; }
}

/// <summary>What a tile is built from: the shell (its canvas, ladder and sheets follow the open load) and the window
/// service (the parts it keeps for popped-out windows, such as its own second opinion).</summary>
public sealed record TileContext(ShellViewModel Shell, ScreenWindows Windows);

/// <summary>A view that can be popped out or put on the wall. <paramref name="Build"/> makes a new control each time
/// (the same tile can be popped out and on the wall at once); <paramref name="NeedsLoad"/> keeps it out of the search box
/// while no load is open; <paramref name="Width"/> and <paramref name="Height"/> are its window's first size.</summary>
public sealed record ScreenTile(string Id, string TitleKey, string Icon, Func<TileContext, Control> Build, bool NeedsLoad = true,
    double Width = 900, double Height = 560)
{
    public string Title => Loc.T(TitleKey);
}

/// <summary>Every view that can leave the main window. One list, so a feature added later (the find,
/// access, profiles and speed builders' charts and tables) adds its tiles with <see cref="Add"/> and gets the pop-out,
/// the wall view, the places and the keyboard switching with nothing else to do.</summary>
public static class ScreenTiles
{
    /// <summary>The window id of the wall view (kept with the tiles' ids in the preferences).</summary>
    public const string WallId = "wall";

    static readonly List<ScreenTile> _all =
    [
        new("canvas.numbers", "Screens.Tile.Numbers", "target", c => new NumbersTile { DataContext = c.Shell.Canvas }, Width: 980, Height: 260),
        new("canvas.pressure", "Canvas.PressureOverTime", "flame",
            c => ChartTile.Of(c.Shell.Canvas, "Canvas.Pressure", "PressureChartCaption", "PressureChart", "Canvas.PressureOverTime", "MuzzlePressureText")),
        new("canvas.velocity", "Canvas.VelocityOverTime", "wave",
            c => ChartTile.Of(c.Shell.Canvas, "Canvas.Velocity", "VelocityChartCaption", "VelocityChart", "Canvas.VelocityOverTime")),
        new("canvas.burn", "Canvas.PowderBurntOverTime", "powder",
            c => ChartTile.Of(c.Shell.Canvas, "Canvas.PowderBurnt", null, "BurnChart", "Canvas.PowderBurntOverTime", captionKey: "Canvas.OverTime")),
        new("canvas.travel", "Canvas.PressureAlongTheBarrel", "barrel",
            c => ChartTile.Of(c.Shell.Canvas, "Canvas.Pressure", "TravelChartCaption", "TravelChart", "Canvas.PressureAlongTheBarrel")),
        new("canvas.nodes", "Screens.Tile.Nodes", "clock", c => new NodesTile { DataContext = c.Shell.Canvas }, Width: 640, Height: 620),
        new("ladder.chart", "Screens.Tile.LadderChart", "ladder", c => new LadderChartTile { DataContext = c.Shell.Ladder }),
        new("ladder.table", "Screens.Tile.LadderTable", "ladder", c => new LadderTableTile { DataContext = c.Shell.Ladder }, Width: 640, Height: 640),
        new("second.compare", "Second.Title", "swap", c => new OpinionTile { DataContext = c.Windows.Opinion() }, Width: 1100, Height: 760),
        new("yourdata.compare", "Screens.Tile.Compare", "swap", c => new CompareTile { DataContext = c.Shell.YourData }, NeedsLoad: false, Width: 1100, Height: 760),
    ];

    /// <summary>The wall view's first set, used until the user picks its tiles.</summary>
    public static readonly IReadOnlyList<string> WallDefault = ["canvas.numbers", "canvas.pressure", "canvas.velocity", "ladder.chart"];

    // the later features' tiles, added the way any feature adds its own
    static ScreenTiles() => SenseTiles.AddTo();

    public static IReadOnlyList<ScreenTile> All => _all;

    public static ScreenTile? Find(string? id) => _all.FirstOrDefault(t => t.Id == id);

    /// <summary>Adds a tile (a later feature's chart or table). An id already listed, or one that is not a window id
    /// (<see cref="ScreenFit.IsId"/>), is refused.</summary>
    public static bool Add(ScreenTile tile)
    {
        if (!ScreenFit.IsId(tile.Id) || tile.Id == WallId || Find(tile.Id) != null) return false;
        _all.Add(tile);
        return true;
    }

    /// <summary>The wall's tiles from the preferences: known ids only, in the user's order; the first set when none is kept.</summary>
    public static IReadOnlyList<ScreenTile> Wall(IReadOnlyList<string> kept)
    {
        var ids = kept.Count > 0 ? kept : WallDefault;
        return ids.Select(Find).OfType<ScreenTile>().ToList();
    }
}
