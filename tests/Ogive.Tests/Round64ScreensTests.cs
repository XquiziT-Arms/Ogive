using System.Text.Json;
using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Features.Screens;
using Xunit;

namespace Ogive.Tests;

/// <summary>pop-out windows and the wall view. The places are pixels on a list of monitors that
/// the tests make up (an unplugged monitor, mixed scales, a monitor left of the main one at negative coordinates); every
/// place given to a window passes through <see cref="ScreenFit.Fit"/>, and none of them ends up off screen. The places
/// are kept per monitor setup in Ogive's own preferences, beside its keys (none of which change).</summary>
[Collection("Language")]
public class Round64ScreensTests
{
    static ScreenInfo Screen(int x, int y, int w, int h, double scale = 1, bool primary = false, int taskbar = 40) =>
        new(new PixelBox(x, y, w, h), new PixelBox(x, y, w, h - taskbar), scale, primary);

    static readonly ScreenInfo Laptop = Screen(0, 0, 1920, 1080, 1, primary: true);
    static readonly ScreenInfo Right = Screen(1920, 0, 2560, 1440);
    static readonly ScreenInfo LeftOf = Screen(-1920, 0, 1920, 1080);

    static WindowPlace At(int x, int y, double w = 900, double h = 600, bool full = false) => new() { X = x, Y = y, Width = w, Height = h, FullScreen = full };

    // ── on screen, whatever happened to the monitors ─────────────────────────────────────────────────────────────

    [Fact]
    public void A_window_on_an_unplugged_monitor_comes_back_on_the_main_screen()
    {
        var place = At(2600, 300);
        Assert.True(ScreenFit.OnScreen(ScreenFit.Fit(place, [Laptop, Right]), [Laptop, Right]));
        Assert.Equal(2600, ScreenFit.Fit(place, [Laptop, Right]).X);   // still there with both: left alone
        var back = ScreenFit.Fit(place, [Laptop]);
        Assert.True(ScreenFit.OnScreen(back, [Laptop]), back.ToString());
        Assert.Equal((1920 - 900) / 2, back.X);   // the middle of the main screen
        Assert.Equal((1040 - 600) / 2, back.Y);
        Assert.Equal(900, back.Width);
        // full screen is kept: it comes back full screen on the main screen
        Assert.True(ScreenFit.Fit(At(2600, 300, full: true), [Laptop]).FullScreen);
    }

    [Fact]
    public void A_window_half_off_its_screen_moves_in_just_far_enough()
    {
        var fitted = ScreenFit.Fit(At(1500, 900), [Laptop]);
        Assert.Equal(1920 - 900, fitted.X);
        Assert.Equal(1040 - 600, fitted.Y);
        Assert.True(ScreenFit.OnScreen(fitted, [Laptop]));
        // above the top and left of the left edge
        var corner = ScreenFit.Fit(At(-200, -150), [Laptop]);
        Assert.Equal((0, 0), (corner.X, corner.Y));
    }

    [Fact]
    public void A_monitor_left_of_the_main_one_keeps_its_negative_coordinates()
    {
        var screens = new[] { LeftOf, Laptop };
        var on = ScreenFit.Fit(At(-1500, 200), screens);
        Assert.Equal((-1500, 200), (on.X, on.Y));
        var past = ScreenFit.Fit(At(-2400, 200), screens);
        Assert.Equal(-1920, past.X);
        Assert.True(ScreenFit.OnScreen(past, screens));
        // a window across both screens moves onto the one its top-left corner is on
        Assert.Equal(-900, ScreenFit.Fit(At(-300, 100), screens).X);
        Assert.Equal(1920 - 900, ScreenFit.Fit(At(1700, 100), [Laptop, Right]).X);
        // a corner in no screen (the gap above a lower monitor): the screen it covers most
        var low = Screen(1920, 400, 1920, 1080);
        Assert.Equal((1920 + 100, 400), (ScreenFit.Fit(At(2020, 100), [Laptop, low]).X, ScreenFit.Fit(At(2020, 100), [Laptop, low]).Y));
    }

    [Fact]
    public void Mixed_scales_size_the_window_by_the_screen_it_stands_on()
    {
        var big = Screen(0, 0, 3840, 2160, 2, primary: true, taskbar: 60);   // a 4K screen at 200 %
        var screens = new[] { big, LeftOf };
        // 1000 × 700 at 200 % is 2000 × 1400 pixels: moved in so all of it shows
        var onBig = ScreenFit.Fit(At(3000, 1800, 1000, 700), screens);
        Assert.Equal((3840 - 2000, 2100 - 1400), (onBig.X, onBig.Y));
        Assert.Equal((1000, 700), (onBig.Width, onBig.Height));
        Assert.True(ScreenFit.OnScreen(onBig, screens));
        // the same size on the 100 % screen is 1000 × 700 pixels
        var onLeft = ScreenFit.Fit(At(-1000, 500, 1000, 700), screens);
        Assert.Equal((-1000, 1040 - 700), (onLeft.X, onLeft.Y));
        Assert.True(ScreenFit.OnScreen(onLeft, screens));
        // a scale the system did not report counts as 100 %
        Assert.Equal(1, ScreenFit.Scale(Screen(0, 0, 100, 100, double.NaN)));
        Assert.Equal(1, ScreenFit.Scale(Screen(0, 0, 100, 100, 0)));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.5)]
    public void A_window_larger_than_the_screen_is_made_to_fit_at_any_scale(double scale)
    {
        var screen = Screen(0, 0, 1920, 1080, scale, primary: true);
        var fitted = ScreenFit.Fit(At(-50, -50, 5000, 4000), [screen]);
        Assert.True(ScreenFit.OnScreen(fitted, [screen]), $"{fitted} at {scale}");
        Assert.True(fitted.Width * scale <= 1920 && fitted.Height * scale <= 1040);
        Assert.True(fitted.Width * scale > 1918, $"{fitted.Width}");   // fills it, to the pixel
    }

    [Fact]
    public void Damaged_numbers_are_made_whole_and_no_screens_leave_the_place_as_it_is()
    {
        var fitted = ScreenFit.Fit(At(int.MaxValue, int.MinValue, double.NaN, double.PositiveInfinity), []);
        Assert.Equal((ScreenFit.MaxCoordinate, -ScreenFit.MaxCoordinate), (fitted.X, fitted.Y));
        Assert.Equal((900, 600), (fitted.Width, fitted.Height));
        Assert.True(ScreenFit.OnScreen(ScreenFit.Fit(At(int.MaxValue, int.MinValue, -5, 1e12), [Laptop]), [Laptop]));
        // a screen of no size is no screen
        var nothing = Screen(0, 0, 0, 0);
        Assert.Equal(123, ScreenFit.Fit(At(123, 45), [nothing]).X);
    }

    [Fact]
    public void Every_place_made_up_at_random_ends_on_screen()
    {
        var rnd = new Random(64);
        var setups = new[]
        {
            new[] { Laptop }, new[] { Laptop, Right }, new[] { LeftOf, Laptop }, new[] { Screen(0, 0, 3840, 2160, 2.5, true), Screen(-1080, -400, 1080, 1920, 1) },
            new[] { Screen(0, 0, 1366, 768, 1, true), Screen(1366, -200, 1920, 1200, 1.25), Screen(3286, 0, 2560, 1440, 1.5) },
        };
        for (int i = 0; i < 4000; i++)
        {
            var screens = setups[rnd.Next(setups.Length)];
            var place = At(rnd.Next(-9000, 9000), rnd.Next(-9000, 9000), rnd.Next(1, 8000), rnd.Next(1, 8000));
            var fitted = ScreenFit.Fit(place, screens);
            Assert.True(ScreenFit.OnScreen(fitted, screens), $"{place} -> {fitted}");
            Assert.True(fitted.Width >= 1 && fitted.Height >= 1);
        }
    }

    [Fact]
    public void A_second_window_goes_to_the_other_screen()
    {
        Assert.Equal(Right, ScreenFit.Other(At(100, 100), [Laptop, Right]));
        Assert.Equal(Laptop, ScreenFit.Other(At(2200, 100), [Laptop, Right]));
        Assert.Equal(Laptop, ScreenFit.Other(At(100, 100), [Laptop]));
        var centred = ScreenFit.Centered(Right, 1000, 600);
        Assert.Equal((1920 + (2560 - 1000) / 2, (1400 - 600) / 2), (centred.X, centred.Y));
    }

    // ── kept per monitor setup ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_setup_is_the_same_whatever_order_the_system_lists_its_monitors()
    {
        Assert.Equal(ScreenFit.SetupKey([Laptop, Right]), ScreenFit.SetupKey([Right, Laptop]));
        Assert.NotEqual(ScreenFit.SetupKey([Laptop, Right]), ScreenFit.SetupKey([Laptop]));
        Assert.NotEqual(ScreenFit.SetupKey([Laptop]), ScreenFit.SetupKey([Screen(0, 0, 1920, 1080, 1.5, true)]));
        Assert.Contains("-1920", ScreenFit.SetupKey([LeftOf, Laptop]));
    }

    [Fact]
    public void Places_are_kept_per_setup_and_capped()
    {
        var setups = new List<ScreenSetupPlaces>();
        string two = ScreenFit.SetupKey([Laptop, Right]), one = ScreenFit.SetupKey([Laptop]);
        ScreenFit.Remember(setups, two, "canvas.pressure", At(2400, 200));
        ScreenFit.Remember(setups, one, "canvas.pressure", At(100, 100));
        Assert.Equal(2400, ScreenFit.Recall(setups, two, "canvas.pressure")!.X);
        Assert.Equal(100, ScreenFit.Recall(setups, one, "canvas.pressure")!.X);
        Assert.Null(ScreenFit.Recall(setups, two, "ladder.chart"));
        Assert.Equal(one, setups[0].Setup);   // newest first
        // a recalled place is a copy: changing it changes nothing kept
        ScreenFit.Recall(setups, two, "canvas.pressure")!.X = 5;
        Assert.Equal(2400, ScreenFit.Recall(setups, two, "canvas.pressure")!.X);
        for (int i = 0; i < 20; i++) ScreenFit.Remember(setups, $"setup {i}", "wall", At(i, i));
        Assert.Equal(ScreenFit.MaxSetups, setups.Count);
        for (int i = 0; i < 50; i++) ScreenFit.Remember(setups, one, $"tile-{i}", At(i, i));
        Assert.True(setups[0].Places.Count <= ScreenFit.MaxPlaces);
        // ids Ogive never writes are refused
        ScreenFit.Remember(setups, one, "../../etc", At(1, 1));
        ScreenFit.Remember(setups, one, "", At(1, 1));
        ScreenFit.Remember(setups, "", "wall", At(1, 1));
        Assert.DoesNotContain(setups, s => s.Places.ContainsKey("../../etc") || s.Setup.Length == 0);
    }

    [Fact]
    public void The_places_round_trip_through_prefs_beside_every_key_it_had()
    {
        string dir = TestHome.NewFolder("screens-prefs");
        string file = Path.Combine(dir, "prefs.json");
        // a prefs.json from before this round reads with no notice and no places
        var before = new Prefs { Theme = "light", Language = "de" };
        before.Save(file);
        var oldKeys = JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().Select(p => p.Name)
            .Where(n => n is not (nameof(Prefs.WindowPlaces) or nameof(Prefs.WallTiles))).ToList();
        var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(file))!;
        json.Remove(nameof(Prefs.WindowPlaces));
        json.Remove(nameof(Prefs.WallTiles));
        File.WriteAllText(file, JsonSerializer.Serialize(json));
        var read = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, read.Problem);
        Assert.Empty(read.WindowPlaces);
        Assert.Empty(read.WallTiles);
        Assert.Equal("de", read.Language);

        ScreenFit.Remember(read.WindowPlaces, ScreenFit.SetupKey([Laptop, Right]), "canvas.pressure", At(2400, 200, 1000, 640.5, full: true));
        read.WallTiles = ["ladder.chart", "canvas.numbers"];
        read.Save(file);
        var back = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, back.Problem);
        var place = ScreenFit.Recall(back.WindowPlaces, ScreenFit.SetupKey([Right, Laptop]), "canvas.pressure")!;
        Assert.Equal("2400,200 1000x640.5 full", place.ToString());
        Assert.Equal(["ladder.chart", "canvas.numbers"], back.WallTiles);
        // every key the file had is still there, with its value
        var keys = JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.All(oldKeys, k => Assert.Contains(k, keys));
        Assert.Equal("light", back.Theme);
        Assert.Equal("de", back.Language);
    }

    [Fact]
    public void Damaged_places_in_prefs_are_dropped_and_the_rest_kept()
    {
        string file = Path.Combine(TestHome.NewFolder("screens-prefs-bad"), "prefs.json");
        File.WriteAllText(file, """
        {
          "Theme": "light",
          "WindowPlaces": [
            { "Setup": "1920x1080+0+0@1", "Places": { "canvas.pressure": { "X": 10, "Y": 20, "Width": 800, "Height": 500 },
                                                       "BAD ID": { "X": 1, "Y": 1, "Width": 1, "Height": 1 },
                                                       "wall": { "X": 1, "Y": 1, "Width": 1e9, "Height": 10 },
                                                       "ladder.chart": null } },
            { "Setup": "1920x1080+0+0@1", "Places": {} },
            { "Setup": "", "Places": {} },
            null,
            { "Setup": "x", "Places": null }
          ],
          "WallTiles": [ "canvas.burn", "canvas.burn", "No Such Tile!", "a-newer-tile" ]
        }
        """);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, p.Problem);
        Assert.Equal("light", p.Theme);
        Assert.Equal(2, p.WindowPlaces.Count);
        Assert.Equal(["canvas.pressure"], p.WindowPlaces[0].Places.Keys);
        Assert.Equal(["canvas.burn", "a-newer-tile"], p.WallTiles);   // a newer Ogive's tile is kept, not shown
        Assert.Equal(["canvas.burn"], ScreenTiles.Wall(p.WallTiles).Select(t => t.Id));
        // wrong kinds cost only their own field
        File.WriteAllText(file, """{ "Theme": "light", "WindowPlaces": "here", "WallTiles": 7 }""");
        p = Prefs.Load(file);
        Assert.Equal("light", p.Theme);
        Assert.Empty(p.WindowPlaces);
        Assert.Empty(p.WallTiles);
    }

    // ── the tiles ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_wall_starts_with_its_first_set_and_shows_known_tiles_only()
    {
        Assert.Equal(ScreenTiles.WallDefault, ScreenTiles.Wall([]).Select(t => t.Id));
        Assert.Equal(["canvas.burn", "ladder.table"], ScreenTiles.Wall(["nothing.here", "canvas.burn", "ladder.table"]).Select(t => t.Id));
        Assert.Equal(1, ScreenWindows.WallColumns(1));
        Assert.Equal(2, ScreenWindows.WallColumns(2));
        Assert.Equal(2, ScreenWindows.WallColumns(4));
        Assert.Equal(3, ScreenWindows.WallColumns(5));
        Assert.Equal(3, ScreenWindows.WallColumns(9));
        Assert.Equal(4, ScreenWindows.WallColumns(10));
    }

    [Fact]
    public void Every_tile_has_a_window_id_and_words_and_a_later_tile_is_added_once()
    {
        Loc.Use("en");
        var en = Lang(Path.Combine(SourceLang(), "en.json"));
        Assert.True(ScreenTiles.All.Count >= 10);
        Assert.Equal(ScreenTiles.All.Count, ScreenTiles.All.Select(t => t.Id).Distinct().Count());
        foreach (var t in ScreenTiles.All)
        {
            Assert.True(ScreenFit.IsId(t.Id), t.Id);
            Assert.True(en.ContainsKey(t.TitleKey), t.TitleKey);
            Assert.True(t.Width >= ScreenFit.MinWidth && t.Height >= ScreenFit.MinHeight, t.Id);
        }
        Assert.All(ScreenTiles.WallDefault, id => Assert.NotNull(ScreenTiles.Find(id)));
        // the find, access, profiles and speed builders' tiles come in this way
        Assert.False(ScreenTiles.Add(new ScreenTile("canvas.pressure", "Screens.Wall", "canvas", _ => null!)));
        Assert.False(ScreenTiles.Add(new ScreenTile(ScreenTiles.WallId, "Screens.Wall", "canvas", _ => null!)));
        Assert.False(ScreenTiles.Add(new ScreenTile("Not An Id", "Screens.Wall", "canvas", _ => null!)));
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_screens_words_are_one_block_in_every_language_with_no_advice()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var keys = en.Keys.Where(k => k.StartsWith("Screens.")).ToList();
        Assert.True(keys.Count >= 15);
        Assert.Equal("Pop out: {0}", en["Screens.PopOut0"]);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var t = Lang(file);
            var all = t.Keys.ToList();
            int first = all.IndexOf(keys[0]);
            Assert.True(first >= 0, $"{Path.GetFileName(file)}: no {keys[0]}");
            Assert.Equal(keys, all.Skip(first).Take(keys.Count).ToList());
            foreach (var k in keys)
            {
                string v = t[k];
                Assert.False(string.IsNullOrWhiteSpace(v), $"{Path.GetFileName(file)} {k}");
                Assert.False(banned.IsMatch(v), $"{Path.GetFileName(file)} {k}");
                Assert.DoesNotContain("CUP", v);
                Assert.DoesNotContain("GRT", v);
                Assert.Equal(Regex.Matches(en[k], @"\{\d\}").Select(m => m.Value).Order(), Regex.Matches(v, @"\{\d\}").Select(m => m.Value).Order());
            }
        }
    }

    // ── the search box ───────────────────────────────────────────────────────────────────────────────────────────

    sealed class FakePopOuts : IPopOuts
    {
        public List<string> Opened { get; } = [];
        public int Steps;
        public int Count { get; set; }
        public void PopOut(string tileId) => Opened.Add(tileId);
        public void ShowWall() => Opened.Add(ScreenTiles.WallId);
        public void Step(bool back) => Steps++;
    }

    [Fact]
    public void The_search_box_pops_out_tiles_opens_the_wall_and_steps_windows()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        var pop = new FakePopOuts();
        shell.PopOuts = pop;
        shell.ShowPalette();
        shell.Palette.Query = "Pop out";
        // no load open: only the tiles that need none
        Assert.DoesNotContain(shell.Palette.Items, i => i.Title == Loc.F("Screens.PopOut0", Loc.T("Canvas.PressureOverTime")));
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.F("Screens.PopOut0", Loc.T("Screens.Tile.Compare")));
        shell.Palette.Close();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Canvas.PressureOverTime");
        shell.Palette.Items.First(i => i.Title == Loc.F("Screens.PopOut0", Loc.T("Canvas.PressureOverTime"))).Run();
        Assert.Equal(["canvas.pressure"], pop.Opened);
        Assert.False(shell.Palette.IsOpen);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Screens.Wall");
        shell.Palette.Items.First(i => i.Title == Loc.T("Screens.Wall")).Run();
        Assert.Equal(ScreenTiles.WallId, pop.Opened[^1]);
        // the next window only while one is popped out
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Screens.NextWindow");
        Assert.DoesNotContain(shell.Palette.Items, i => i.Title == Loc.T("Screens.NextWindow"));
        shell.Palette.Close();
        pop.Count = 1;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Screens.NextWindow");
        shell.Palette.Items.First(i => i.Title == Loc.T("Screens.NextWindow")).Run();
        Assert.Equal(1, pop.Steps);
        // with no window service (a host without windows) none of these are offered
        shell.PopOuts = null;
        shell.ShowPalette();
        shell.Palette.Query = "Pop out";
        Assert.DoesNotContain(shell.Palette.Items, i => i.Title.StartsWith("Pop out", StringComparison.Ordinal));
        shell.Palette.Close();
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
