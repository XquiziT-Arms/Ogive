using System.Text.Json.Nodes;
using Avalonia.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>Make it yours. The text size, the canvas's tiles and panels, saved layouts, the shortcut
/// editor and favourite powders and bullets; and above all that an older prefs file and today's look are left as they
/// were.</summary>
public class Round29YoursTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static ShellViewModel Shell(out Prefs prefs, string name = "yours", UserDb? user = null)
    {
        prefs = Prefs.Load(Path.Combine(TestHome.NewFolder(name), "prefs.json"));
        return new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("loads"), user ?? new UserDb(TestHome.NewFolder("userdb")));
    }

    /// <summary>The prefs as a file holds them after a save (a file of the test's own, so no other test's save races it).</summary>
    static Prefs Reread(Prefs prefs)
    {
        string file = Path.Combine(TestHome.NewFolder("reread"), "prefs.json");
        prefs.Save(file);
        return Prefs.Load(file);
    }

    static readonly string[] NewFields = ["TextScale", "ResultTiles", "PanelOrder", "HiddenPanels", "InspectorRight", "Layouts", "KeyOverrides", "FavPowders", "FavBullets"];

    // ── the prefs ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_2_4_0_prefs_file_loads_unchanged_with_todays_look()
    {
        string dir = TestHome.NewFolder("prefs-240");
        string file = Path.Combine(dir, "prefs.json");
        var was = new Prefs { Theme = "light", Imperial = false, Language = "fi", GroupRingMm = 12, TourDone = true };
        was.Save(file);
        // the file wrote it: none of the fields
        var node = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        foreach (string f in NewFields) node.Remove(f);
        File.WriteAllText(file, node.ToJsonString());
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, p.Problem);
        Assert.False(File.Exists(file + ".bad"));
        Assert.Equal("light", p.Theme); Assert.Equal("fi", p.Language); Assert.Equal(12, p.GroupRingMm); Assert.True(p.TourDone); Assert.False(p.Imperial);
        Assert.Equal(1, p.TextScale);
        Assert.Empty(p.ResultTiles); Assert.Empty(p.PanelOrder); Assert.Empty(p.HiddenPanels); Assert.False(p.InspectorRight);
        Assert.Empty(p.Layouts); Assert.Empty(p.KeyOverrides); Assert.Empty(p.FavPowders); Assert.Empty(p.FavBullets);
        using var shell = new ShellViewModel(p, NoLibrary, TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        Assert.True(shell.CanvasLayout.IsToday);
        Assert.Equal(1, shell.TextScale);
        foreach (var c in KeyMap.Commands) Assert.True(shell.Keys.IsDefault(c.Id), c.Id);
    }

    [Fact]
    public void Round_29_settings_read_back_as_written_and_save_the_same_again()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-29"), "prefs.json");
        var was = new Prefs
        {
            TextScale = 1.5,
            ResultTiles = [ResultTiles.Pressure, ResultTiles.Velocity],
            PanelOrder = [CanvasPanels.Charts, CanvasPanels.Tiles, CanvasPanels.Views, CanvasPanels.Charge],
            HiddenPanels = [CanvasPanels.Charge],
            InspectorRight = true,
            Layouts = [new ScreenLayout("Reading", [ResultTiles.Velocity], [.. CanvasPanels.Order], [CanvasPanels.Inspector], false, 1.75)],
            KeyOverrides = new() { ["card"] = "Shift+K", ["pin"] = "" },
            FavPowders = ["Hodgdon|H4350"],
            FavBullets = ["Berger|Hybrid|140|6.706"],
        };
        was.Save(file);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, p.Problem);
        Assert.Equal(1.5, p.TextScale);
        Assert.Equal(was.ResultTiles, p.ResultTiles); Assert.Equal(was.PanelOrder, p.PanelOrder); Assert.Equal(was.HiddenPanels, p.HiddenPanels);
        Assert.True(p.InspectorRight);
        var l = Assert.Single(p.Layouts);
        Assert.Equal("Reading", l.Name); Assert.Equal(1.75, l.TextScale); Assert.Equal([CanvasPanels.Inspector], l.HiddenPanels);
        Assert.Equal("Shift+K", p.KeyOverrides["card"]); Assert.Equal("", p.KeyOverrides["pin"]);
        Assert.Equal(was.FavPowders, p.FavPowders); Assert.Equal(was.FavBullets, p.FavBullets);
        string again = Path.Combine(Path.GetDirectoryName(file)!, "again.json");
        p.Save(again);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(again));
    }

    [Fact]
    public void Wrong_round_29_values_are_put_right_and_the_file_is_called_damaged()
    {
        string file = Path.Combine(TestHome.NewFolder("prefs-29-bad"), "prefs.json");
        File.WriteAllText(file, """
            {"Theme":"light","TextScale":9,"ResultTiles":["velocity","nope","velocity"],"PanelOrder":["charts","x"],
             "HiddenPanels":["charts","charge"],"Layouts":[{"Name":"","Tiles":[]},{"Name":"A","Tiles":["burnt"],"PanelOrder":[],"HiddenPanels":[],"InspectorRight":true,"TextScale":7}],
             "KeyOverrides":{"card":"Ctrl+Nope","nothing":"K"},"FavPowders":["", "no bar", "A|B", "a|b"],"FavBullets":null}
            """);
        var p = Prefs.Load(file);
        Assert.Equal(PrefsProblem.Damaged, p.Problem);
        Assert.Equal("light", p.Theme);
        Assert.Equal(1, p.TextScale);
        Assert.Equal([ResultTiles.Velocity], p.ResultTiles);
        Assert.Equal([CanvasPanels.Charts], p.PanelOrder);
        Assert.Equal([CanvasPanels.Charge], p.HiddenPanels);   // the charts always stay
        var l = Assert.Single(p.Layouts);
        Assert.Equal("A", l.Name); Assert.Equal(2, l.TextScale);
        Assert.True(p.KeyOverrides.ContainsKey("nothing"));   // a newer Ogive's command is kept, and no key runs it here
        var map = new KeyMap(p.KeyOverrides);
        Assert.Empty(map.Keys("card"));   // keys that cannot be read give the command none
        Assert.Equal("palette", map.Find(Key.K, false, false, false, false)?.Id);
        Assert.Equal(["A|B"], p.FavPowders);
        Assert.Empty(p.FavBullets);
        p.Save(file);
        Assert.Equal(PrefsProblem.None, Prefs.Load(file).Problem);
    }

    // ── the text size ────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0.5, 1)]
    [InlineData(1.52, 1.5)]
    [InlineData(1.53, 1.55)]
    [InlineData(5, 2)]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    public void The_text_size_is_kept_in_5_percent_steps_from_100_to_200(double v, double want) =>
        Assert.Equal(want, TextScale.Clean(v), 9);

    [Fact]
    public void The_drawn_size_is_held_down_while_the_window_is_too_small_and_never_below_100()
    {
        Assert.Equal(1.5, TextScale.Effective(1.5, 1920, 1080, 1280, 672), 9);
        Assert.Equal(1280.0 * 1.2 / 1280, TextScale.Effective(2, 1536, 1000, 1280, 672), 9);
        Assert.Equal(1, TextScale.Effective(2, 1000, 600, 1280, 672), 9);
        Assert.Equal(2, TextScale.Effective(2, 2560, 1440, 1280, 672), 9);
        Assert.Equal(1.25, TextScale.Effective(1.25, 0, 0, 1280, 672), 9);   // no window yet: the size chosen
    }

    [Fact]
    public void The_keys_step_the_text_size_through_its_stops()
    {
        Assert.Equal(1.1, TextScale.Next(1, 1), 9);
        Assert.Equal(1.25, TextScale.Next(1.15, 1), 9);
        Assert.Equal(2, TextScale.Next(2, 1), 9);
        Assert.Equal(1.75, TextScale.Next(2, -1), 9);
        Assert.Equal(1.5, TextScale.Next(1.55, -1), 9);
        Assert.Equal(1, TextScale.Next(1, -1), 9);
    }

    [Fact]
    public void The_shell_keeps_the_text_size_and_its_keys_step_it()
    {
        using var shell = Shell(out var prefs);
        Assert.True(shell.RunKey("textBigger"));
        Assert.Equal(1.1, prefs.TextScale, 9);
        Assert.True(shell.RunKey("textBigger"));
        Assert.Equal(1.25, shell.TextScale, 9);
        Assert.True(shell.RunKey("textSmaller"));
        Assert.Equal(1.1, prefs.TextScale, 9);
        Assert.True(shell.RunKey("textReset"));
        Assert.Equal(1, prefs.TextScale);
        shell.SetTextScale(1.8);
        Assert.Equal(1.8, Reread(prefs).TextScale, 9);
    }

    // ── the canvas's tiles and panels ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Todays_tiles_give_todays_row_of_cards()
    {
        var cards = ResultTiles.Cards(null);
        Assert.Equal(3, cards.Count);
        Assert.Equal([ResultTiles.Velocity], cards[0].Tiles); Assert.Equal(1, cards[0].Weight);
        Assert.Equal([ResultTiles.Pressure], cards[1].Tiles); Assert.Equal(1.45, cards[1].Weight);
        Assert.Equal([ResultTiles.Fill, ResultTiles.Burnt, ResultTiles.Time], cards[2].Tiles); Assert.Equal(1.45, cards[2].Weight, 9);
        Assert.True(cards[2].IsSmall);
        Assert.True(ResultTiles.IsDefault([]));
        Assert.True(ResultTiles.IsDefault(["x"]));
    }

    [Fact]
    public void Small_tiles_apart_make_cards_of_their_own_and_a_lone_one_keeps_some_width()
    {
        var cards = ResultTiles.Cards([ResultTiles.Burnt, ResultTiles.Pressure, ResultTiles.Fill, ResultTiles.Time, ResultTiles.Burnt]);
        Assert.Equal(3, cards.Count);
        Assert.Equal([ResultTiles.Burnt], cards[0].Tiles); Assert.Equal(0.75, cards[0].Weight, 9);
        Assert.Equal([ResultTiles.Fill, ResultTiles.Time], cards[2].Tiles); Assert.Equal(1.45 * 2 / 3, cards[2].Weight, 9);
    }

    [Fact]
    public void Panels_keep_every_one_once_and_only_some_may_hide()
    {
        Assert.Equal([CanvasPanels.Charge, CanvasPanels.Tiles, CanvasPanels.Views, CanvasPanels.Charts],
            CanvasPanels.Normalize([CanvasPanels.Charge, "x", CanvasPanels.Charge, null!]));
        Assert.Equal([CanvasPanels.Tiles, CanvasPanels.Inspector], CanvasPanels.Hidden([CanvasPanels.Charts, CanvasPanels.Views, CanvasPanels.Tiles, CanvasPanels.Inspector]));
        Assert.True(CanvasLayout.Today.IsToday);
        Assert.True(CanvasLayout.From(null, null, null, false).IsToday);
        Assert.False(CanvasLayout.From(null, null, null, true).IsToday);
        Assert.True(CanvasLayout.From(null, null, [CanvasPanels.Charge, CanvasPanels.Tiles], false)
            .Same(CanvasLayout.From(null, null, [CanvasPanels.Tiles, CanvasPanels.Charge], false)));
    }

    [Fact]
    public void Todays_canvas_is_kept_as_no_entry_at_all()
    {
        using var shell = Shell(out var prefs);
        shell.SetCanvasLayout(CanvasLayout.From([ResultTiles.Pressure], [CanvasPanels.Charts], [CanvasPanels.Charge], true));
        Assert.Equal([ResultTiles.Pressure], prefs.ResultTiles);
        Assert.Equal(CanvasPanels.Charts, prefs.PanelOrder[0]);
        Assert.True(prefs.InspectorRight);
        Assert.False(shell.CanvasLayout.IsToday);
        shell.SetCanvasLayout(CanvasLayout.Today);
        Assert.Empty(prefs.ResultTiles); Assert.Empty(prefs.PanelOrder); Assert.Empty(prefs.HiddenPanels); Assert.False(prefs.InspectorRight);
        Assert.True(shell.CanvasLayout.IsToday);
    }

    [Fact]
    public void The_sheet_moves_hides_and_brings_back_the_canvas_and_keeps_one_tile()
    {
        using var shell = Shell(out var prefs);
        shell.OpenYours();
        var y = shell.Yours;
        Assert.True(y.IsOpen);
        Assert.True(y.IsTodaysLook);
        Assert.Equal(ResultTiles.Offered, y.Tiles.Select(t => t.Id));
        Assert.False(y.Tiles[0].CanUp);
        y.Tiles[1].UpCommand.Execute(null);   // pressure first
        Assert.Equal(ResultTiles.Pressure, prefs.ResultTiles[0]);
        foreach (var t in y.Tiles.Skip(1)) t.Shown = false;
        Assert.Equal([ResultTiles.Pressure], prefs.ResultTiles);
        y.Tiles[0].Shown = false;   // the last one stays
        Assert.True(y.Tiles[0].Shown);
        Assert.Equal([ResultTiles.Pressure], prefs.ResultTiles);
        y.Panels.First(p => p.Id == CanvasPanels.Charge).Shown = false;
        y.InspectorRight = true;
        Assert.Equal([CanvasPanels.Charge], prefs.HiddenPanels);
        Assert.True(prefs.InspectorRight);
        y.InspectorShown = false;
        Assert.Contains(CanvasPanels.Inspector, prefs.HiddenPanels);
        Assert.False(y.IsTodaysLook);
        y.TodaysLookCommand.Execute(null);
        Assert.True(shell.CanvasLayout.IsToday);
        Assert.True(y.IsTodaysLook);
        Assert.All(y.Tiles, t => Assert.Equal(ResultTiles.All.Contains(t.Id), t.Shown));   // The extra tiles stay off
    }

    // ── layouts ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Layouts_are_kept_by_name_used_and_deleted()
    {
        using var shell = Shell(out var prefs);
        shell.OpenYours();
        var y = shell.Yours;
        y.SaveLayout();   // no name: nothing kept
        Assert.Empty(prefs.Layouts);
        shell.SetCanvasLayout(CanvasLayout.From([ResultTiles.Velocity], null, [CanvasPanels.Charge], true));
        shell.SetTextScale(1.5);
        y.Reload();
        y.LayoutName = "  At the bench  ";
        y.KeepTextSize = true;
        y.SaveLayout();
        var l = Assert.Single(prefs.Layouts);
        Assert.Equal("At the bench", l.Name);
        Assert.Equal(1.5, l.TextScale);
        Assert.Equal("", y.LayoutName);
        Assert.Single(y.Layouts);
        // the same name again replaces it
        y.LayoutName = "at the bench";
        y.KeepTextSize = false;
        y.SaveLayout();
        Assert.Null(Assert.Single(prefs.Layouts).TextScale);
        y.LayoutName = "Reading";
        y.KeepTextSize = true;
        shell.SetCanvasLayout(CanvasLayout.Today);
        y.SaveLayout();
        Assert.Equal(2, prefs.Layouts.Count);
        // using one puts its canvas (and its text size) on screen
        shell.SetTextScale(1);
        y.Layouts[0].UseCommand.Execute(null);
        Assert.Equal([ResultTiles.Velocity], shell.CanvasLayout.Tiles);
        Assert.True(shell.CanvasLayout.InspectorRight);
        Assert.Equal(1, shell.TextScale);
        y.Layouts[1].UseCommand.Execute(null);
        Assert.True(shell.CanvasLayout.IsToday);
        Assert.Equal(1.5, shell.TextScale, 9);
        y.Layouts[0].DeleteCommand.Execute(null);
        Assert.Equal("Reading", Assert.Single(prefs.Layouts).Name);
    }

    [Fact]
    public void No_more_layouts_than_the_limit_are_kept()
    {
        using var shell = Shell(out var prefs);
        shell.OpenYours();
        for (int i = 0; i < ScreenLayout.MaxLayouts + 3; i++)
        {
            shell.Yours.LayoutName = "L" + i;
            shell.Yours.SaveLayout();
        }
        Assert.Equal(ScreenLayout.MaxLayouts, prefs.Layouts.Count);
        shell.Yours.LayoutName = new string('x', 200);
        shell.Yours.SaveLayout();
        Assert.Equal(ScreenLayout.MaxLayouts, prefs.Layouts.Count);
        shell.Yours.LayoutName = "L0";
        shell.Yours.SaveLayout();   // replacing one still works when full
        Assert.Equal(ScreenLayout.MaxLayouts, prefs.Layouts.Count);
    }

    // ── the keys ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_default_keys_run_what_the_window_always_ran()
    {
        var map = new KeyMap();
        KeyCommand? F(Key k, bool shift = false, bool alt = false, bool typing = false, bool sheet = false) => map.Find(k, shift, alt, typing, sheet);
        Assert.Equal("palette", F(Key.K)?.Id);
        Assert.Equal("cartridge", F(Key.K, true)?.Id);    // ⌘⇧K is GMP's cartridge key
        Assert.Equal("palette", F(Key.K, false, true)?.Id);
        Assert.Equal("save", F(Key.S)?.Id);
        Assert.Equal("saveAs", F(Key.S, true)?.Id);
        Assert.Equal("redo", F(Key.Z, true)?.Id);
        Assert.Equal("redo", F(Key.Y)?.Id);
        Assert.Equal("undo", F(Key.Z)?.Id);
        Assert.Null(F(Key.Z, typing: true));             // the box has its own undo
        Assert.Null(F(Key.Z, true, typing: true));       // and Shift+Z never falls back to undo
        Assert.Equal("canvas", F(Key.D1)?.Id);
        Assert.Equal("theme", F(Key.L, true)?.Id);
        Assert.Null(F(Key.L));
        Assert.Equal("moveTabRight", F(Key.PageDown, true)?.Id);
        Assert.Equal("nextTab", F(Key.PageDown, true, typing: true)?.Id);   // typing: the tab moves on rather than over
        Assert.Equal("textBigger", F(Key.OemPlus)?.Id);
        Assert.Equal("yours", F(Key.OemComma)?.Id);
        Assert.Null(F(Key.P, typing: true));
        Assert.Null(F(Key.D, sheet: true));
        Assert.Equal("save", F(Key.S, sheet: true)?.Id);
        Assert.Null(F(Key.C));
        foreach (var c in KeyMap.Commands) Assert.True(map.IsDefault(c.Id), c.Id);
        // no default key belongs to two commands
        var all = KeyMap.Commands.SelectMany(c => c.Defaults).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    [Fact]
    public void Keys_read_and_write_as_text_and_reserved_ones_are_refused()
    {
        Assert.Equal(new KeyChord(Key.K, true), KeyChord.Parse("Shift+K"));
        Assert.Equal(new KeyChord(Key.F5, false, true), KeyChord.Parse(new KeyChord(Key.F5, false, true).ToString()));
        Assert.Null(KeyChord.Parse("Nope"));
        Assert.Null(KeyChord.Parse(""));
        Assert.Null(KeyChord.Parse(null));
        Assert.True(KeyMap.Reserved(new KeyChord(Key.C)));
        Assert.True(KeyMap.Reserved(new KeyChord(Key.Tab)));
        Assert.True(KeyMap.Reserved(new KeyChord(Key.F1)));
        Assert.False(KeyMap.Reserved(new KeyChord(Key.J)));
        var map = new KeyMap(new Dictionary<string, string> { ["card"] = "C Shift+K K Nope", ["pin"] = "" });
        Assert.Equal([new KeyChord(Key.K, true), new KeyChord(Key.K)], map.Keys("card"));
        Assert.Empty(map.Keys("palette"));   // its default went to the card
        Assert.Empty(map.Keys("pin"));
        Assert.Equal("card", map.Find(Key.K, false, false, false, false)?.Id);
        Assert.Null(KeyMap.Entry("save", [new KeyChord(Key.S)]));
        Assert.Equal("Shift+K", KeyMap.Entry("save", [new KeyChord(Key.K, true)]));
    }

    [Fact]
    public void A_key_given_to_another_command_moves_and_reset_brings_all_back()
    {
        using var shell = Shell(out var prefs);
        shell.SetKeys("card", [new KeyChord(Key.K)]);
        Assert.Equal([new KeyChord(Key.K)], shell.Keys.Keys("card"));
        Assert.Empty(shell.Keys.Keys("palette"));
        Assert.Equal("K", prefs.KeyOverrides["card"]);
        Assert.Equal("", prefs.KeyOverrides["palette"]);
        Assert.Equal("card", shell.Keys.Find(Key.K, false, false, false, false)?.Id);
        // it is in the shortcut sheet too
        Assert.Contains(shell.ShortcutGroups.SelectMany(g => g.Lines), l => l.Keys.Contains("K") && l.Text == Loc.T("Card.Save"));
        shell.SetKeys("card", null);
        Assert.False(prefs.KeyOverrides.ContainsKey("card"));
        shell.ResetKeys();
        Assert.Empty(prefs.KeyOverrides);
        Assert.Equal("palette", shell.Keys.Find(Key.K, false, false, false, false)?.Id);
        // the prefs read back give the same keys
        shell.SetKeys("pin", [new KeyChord(Key.J, true)]);
        Assert.Equal("pin", new KeyMap(Reread(prefs).KeyOverrides).Find(Key.J, true, false, false, false)?.Id);
    }

    [Fact]
    public void A_key_that_does_nothing_here_is_not_taken()
    {
        using var shell = Shell(out _);
        Assert.False(shell.RunKey("canvas"));   // no load open
        Assert.False(shell.RunKey("close"));    // no tab
        Assert.False(shell.RunKey("nothing"));
        Assert.True(shell.RunKey("library"));
        Assert.Equal(Page.Library, shell.Page);
        Assert.True(shell.RunKey("yours"));
        Assert.True(shell.Yours.IsOpen);
        Assert.True(shell.RunKey("yours"));
        Assert.False(shell.Yours.IsOpen);
    }

    [Fact]
    public async Task The_editor_takes_new_keys_and_says_where_one_came_from()
    {
        using var shell = Shell(out var prefs);
        shell.OpenYours();
        var y = shell.Yours;
        Assert.Equal(KeyMap.Commands.Count, y.KeyRows.Count);
        var card = y.KeyRows.First(r => r.Command.Id == "card");
        Assert.False(y.CaptureKey(Key.J, true, false, false));   // nothing waiting
        card.ChangeCommand.Execute(null);
        Assert.True(y.IsCapturing);
        Assert.True(card.IsCapturing);
        Assert.True(y.CaptureKey(Key.LeftShift, false, true, false));   // a modifier alone waits on
        Assert.True(y.IsCapturing);
        Assert.False(y.CaptureKey(Key.Tab, false, false, false));       // Tab moves on
        Assert.True(y.CaptureKey(Key.J, false, false, false));          // the command key is needed
        Assert.True(y.IsCapturing);
        Assert.Contains(OperatingSystem.IsMacOS() ? "⌘" : "Ctrl", y.KeyMessage);
        Assert.True(y.CaptureKey(Key.C, true, false, false));           // copy is the system's
        Assert.True(y.IsCapturing);
        Assert.Empty(prefs.KeyOverrides);
        Assert.True(y.CaptureKey(Key.K, true, false, false));           // the search box's key moves to the card
        Assert.False(y.IsCapturing);
        Assert.Equal("K", prefs.KeyOverrides["card"]);
        Assert.Empty(shell.Keys.Keys("palette"));
        Assert.Contains(Loc.T("Shell.SearchAndCommands"), y.KeyMessage);
        Assert.True(card.IsChanged);
        Assert.True(y.AnyKeyChanged);
        // Backspace takes a command's keys away, Esc stops waiting, reset gives it back
        var pin = y.KeyRows.First(r => r.Command.Id == "pin");
        pin.ChangeCommand.Execute(null);
        Assert.True(y.CaptureKey(Key.Back, false, false, false));
        Assert.Empty(shell.Keys.Keys("pin"));
        Assert.Equal(Loc.T("Yours.NoKeys"), pin.KeysText);
        pin.ChangeCommand.Execute(null);
        Assert.True(y.CaptureKey(Key.Escape, false, false, false));
        Assert.False(y.IsCapturing);
        pin.ResetCommand.Execute(null);
        Assert.True(shell.Keys.IsDefault("pin"));
        // With keys changed, reset all asks first; Cancel leaves every key as it is
        Assert.True(y.AnyKeyChanged);
        y.ResetAllKeysCommand.Execute(null);
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Yours.ResetAllAsk"), shell.ConfirmTitle);
        shell.Answer("cancel");
        await Task.Yield();
        Assert.Equal("K", prefs.KeyOverrides["card"]);
        Assert.True(y.AnyKeyChanged);
        y.ResetAllKeysCommand.Execute(null);
        shell.Answer("primary");
        await Task.Yield();
        Assert.Empty(prefs.KeyOverrides);
        Assert.False(y.AnyKeyChanged);
        // with nothing changed there is nothing to ask
        y.ResetAllKeysCommand.Execute(null);
        Assert.False(shell.ConfirmOpen);
    }

    // ── favourites ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Favourite_keys_match_without_case_and_the_list_stays_tidy()
    {
        Assert.Equal("Hodgdon|H4350", Favourites.PowderKey(" Hodgdon ", "H4350"));
        Assert.Equal("Berger|A/B|140|6.706", Favourites.BulletKey("Berger", "A|B", 140, 6.706));
        var list = new List<string>();
        Assert.True(Favourites.Toggle(list, "Hodgdon|H4350"));
        Assert.True(Favourites.Has(list, "HODGDON|h4350"));
        Assert.False(Favourites.Toggle(list, "hodgdon|H4350"));
        Assert.Empty(list);
        for (int i = 0; i < Favourites.MaxEach + 5; i++) Favourites.Toggle(list, "M|" + i);
        Assert.Equal(Favourites.MaxEach, list.Count);
        Assert.Equal("M|" + (Favourites.MaxEach + 4), list[0]);   // the newest first
        Assert.Equal(["A|B"], Favourites.Clean(["A|B", "a|b", "", "  ", "none", new string('x', 500) + "|y", null!]));
        Assert.StartsWith("Berger Hybrid", Favourites.Label("Berger|Hybrid|140|6.706"));
    }

    [Fact]
    public void Favourite_powders_come_first_in_the_picker_once_and_the_star_takes_them_away()
    {
        var user = new UserDb(TestHome.NewFolder("userdb-fav"));
        string loads = TestHome.NewFolder("loads");
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("prefs-fav"), "prefs.json"));
        using var shell = new ShellViewModel(prefs, NoLibrary, loads, user);
        Assert.True(shell.OpenPath(Load(0)));
        var (maker, _, lot) = UserEntries.Names("propellant", shell.Session!.Doc);
        UserEntries.Save(user, NoLibrary, "propellant", shell.Session.Doc, maker, "Alpha", lot);
        UserEntries.Save(user, NoLibrary, "propellant", shell.Session.Doc, maker, "Bravo", lot);
        shell.ShowPalette("propellant");
        var before = shell.Palette.Items.ToList();
        Assert.All(before, i => Assert.False(i.Starred));
        Assert.True(before.All(i => i.HasStar));
        var bravo = before.First(i => i.Title.Contains("Bravo"));
        bravo.ToggleStar();
        Assert.Equal([Favourites.PowderKey(maker, "Bravo")], prefs.FavPowders);
        var after = shell.Palette.Items.ToList();
        Assert.Contains("Bravo", after[0].Title);
        Assert.Equal(Loc.T("Yours.FavouritesGroup"), after[0].Group);
        Assert.True(after[0].Starred);
        Assert.Single(after, i => i.Title.Contains("Bravo"));   // not again below
        Assert.Equal(before.Count, after.Count);
        // the sheet lists it and takes it away
        shell.Palette.Close();
        shell.OpenYours();
        var row = Assert.Single(shell.Yours.Powders);
        Assert.Contains("Bravo", row.Label);
        Assert.True(shell.Yours.NoBullets);
        row.RemoveCommand.Execute(null);
        Assert.Empty(prefs.FavPowders);
        Assert.Empty(shell.Yours.Powders);
        Assert.Empty(Reread(prefs).FavPowders);
    }

    [Fact]
    public void The_loads_powder_is_starred_from_the_search_box()
    {
        using var shell = Shell(out var prefs);
        Assert.True(shell.OpenPath(Load(0)));
        var (maker, name, _) = UserEntries.Names("propellant", shell.Session!.Doc);
        shell.ToggleLoadFavourite("propellant");
        Assert.Equal([Favourites.PowderKey(maker, name)], prefs.FavPowders);
        shell.ToggleLoadFavourite("propellant");
        Assert.Empty(prefs.FavPowders);
        shell.ToggleLoadFavourite("caliber");   // cartridges have no favourites
        Assert.Empty(prefs.FavPowders);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_language_has_the_sheets_words_and_their_placeholders()
    {
        string dir = Path.Combine(Root(), "src", "Ogive", "Lang");
        var en = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "en.json")))!.AsObject();
        var keys = en.Select(kv => kv.Key).Where(k => k.StartsWith("Yours.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count > 80);
        var banned = new System.Text.RegularExpressions.Regex(@"\b(safe|best|recommend\w*|optimal|CUP|GRT)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (string file in Directory.GetFiles(dir, "*.json"))
        {
            var lang = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            foreach (string k in keys)
            {
                string? v = lang[k]?.GetValue<string>();
                Assert.False(string.IsNullOrWhiteSpace(v), $"{Path.GetFileName(file)}: {k}");
                for (int i = 0; i < 3; i++)
                    Assert.Equal(en[k]!.GetValue<string>().Contains("{" + i + "}"), v!.Contains("{" + i + "}"));
                if (Path.GetFileName(file) == "en.json") Assert.False(banned.IsMatch(v), k);
            }
        }
    }

    static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
}
