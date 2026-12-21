using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Wildcat;

namespace Ogive.Tests;

/// <summary>A wildcat from a parent caliber in GMP's database, necked, improved or shortened,
/// its capacity an estimate unless measured, saved as the user's own caliber through GMP's user-database code, and
/// never given a pressure the user didn't type.</summary>
public class Round63WildcatTests
{
    static readonly DateTime Noon = new(2026, 12, 6, 12, 0, 0);

    /// <summary>The example load's caliber entry, as GMP's caliber designer reads it out of the load.</summary>
    static UserEntry ParentOf(string example) =>
        Assert.IsType<CaliberDesign>(CaliberDesign.FromLoad(GrtLoadFile.Open(GmpLoads.Path_(example)))).Original;

    static (UserEntry Entry, WildcatCase Shape) Parent(string example)
    {
        var entry = ParentOf(example);
        return (entry, Assert.IsType<WildcatCase>(WildcatCase.Of(entry.Get)));
    }

    static WildcatCase Made(WildcatCase parent, WildcatChange change)
    {
        var (shape, problem) = Wildcat.Make(parent, change);
        Assert.Null(problem);
        return Assert.IsType<WildcatCase>(shape);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Every_example_caliber_is_a_bottleneck_parent_and_no_change_leaves_it_as_it_is(string example)
    {
        var (_, p) = Parent(example);
        Assert.True(p.IsBottleneck);
        Assert.Equal(p, Made(p, new WildcatChange()));
        Assert.Equal(p, Made(p, new WildcatChange(0, p.G1, p.Alpha, p.P2)));
        Assert.True(p.Inside > 0);
    }

    /// <summary>The shoulder's length along the axis from its two diameters and its angle.</summary>
    static double Run(WildcatCase c) => (c.P2 - c.H1) / 2 / Math.Tan(c.Alpha / 2 * Math.PI / 180);

    [Fact]
    public void Necking_up_widens_the_neck_by_the_bullet_keeps_the_wall_and_the_shoulder_foot_and_adds_room()
    {
        var (_, p) = Parent(GmpLoads.Examples[0]);
        var w = Made(p, new WildcatChange(Bullet: p.G1 + 0.5));
        Assert.Equal(p.G1 + 0.5, w.G1, 9);
        Assert.Equal(p.H1 + 0.5, w.H1, 9);
        Assert.Equal(p.H2 + 0.5, w.H2, 9);
        Assert.Equal(p.Wall, w.Wall, 9);
        Assert.Equal(p.L1, w.L1, 9);
        Assert.Equal(p.P2, w.P2, 9);
        Assert.Equal(p.L3, w.L3, 9);
        Assert.True(w.L2 < p.L2);              // the wider neck meets the shoulder lower down
        Assert.True(w.Inside > p.Inside);

        var down = Made(p, new WildcatChange(Bullet: p.G1 - 0.5));
        Assert.True(down.L2 > p.L2);
        Assert.True(down.Inside < p.Inside);
        // the shoulder line is the parent's: the same angle from the same foot, its length changed by exactly the
        // run the new neck needs (a difference, so a parent whose values don't quite agree isn't redrawn)
        Assert.Equal(Run(w) - Run(p), (w.L2 - w.L1) - (p.L2 - p.L1), 6);
        Assert.Equal(Run(down) - Run(p), (down.L2 - down.L1) - (p.L2 - p.L1), 6);
    }

    [Fact]
    public void Improving_the_shoulder_keeps_the_neck_and_moves_the_shoulder_foot_up_to_a_steeper_angle()
    {
        var (_, p) = Parent(GmpLoads.Examples[1]);
        var w = Made(p, new WildcatChange(Alpha: 80, ShoulderDiameter: p.P1));
        Assert.Equal(80, w.Alpha);
        Assert.Equal(p.P1, w.P2, 9);
        Assert.Equal(p.L2, w.L2, 9);
        Assert.Equal(p.L3, w.L3, 9);
        Assert.Equal(p.G1, w.G1, 9);
        Assert.True(w.L1 > p.L1);
        Assert.Equal(Run(w) - Run(p), (w.L2 - w.L1) - (p.L2 - p.L1), 6);
        Assert.True(w.Inside > p.Inside);   // blown out and steeper: more room
    }

    [Fact]
    public void Shortening_moves_every_length_down_and_the_shoulder_down_the_taper()
    {
        var (_, p) = Parent(GmpLoads.Examples[0]);
        var w = Made(p, new WildcatChange(ShortenBy: 2));
        Assert.Equal(p.L1 - 2, w.L1, 9);
        Assert.Equal(p.L2 - 2, w.L2, 9);
        Assert.Equal(p.L3 - 2, w.L3, 9);
        Assert.Equal(p.L6 - 2, w.L6, 9);
        Assert.InRange(w.P2, p.P2 - 1e-9, p.P1 + 1e-9);   // on the taper, between the shoulder and the base
        Assert.Equal(p.NeckLength, w.NeckLength, 9);
        Assert.True(w.Inside < p.Inside);
    }

    [Fact]
    public void Changes_that_cant_make_a_case_are_refused_with_a_key_that_exists()
    {
        var (_, p) = Parent(GmpLoads.Examples[0]);
        (WildcatChange Change, string Key)[] cases =
        [
            (new(ShortenBy: -1), "Wildcat.Problem.Shorten"),
            (new(ShortenBy: p.L1), "Wildcat.Problem.TooShort"),
            (new(Bullet: p.P2), "Wildcat.Problem.NeckTooWide"),
            (new(Bullet: -1), "Wildcat.Problem.Bullet"),
            (new(Alpha: 180), "Wildcat.Problem.Angle"),
            (new(ShoulderDiameter: p.P1 + 1), "Wildcat.Problem.ShoulderOverBody"),
            (new(ShoulderDiameter: p.H1), "Wildcat.Problem.ShoulderUnderNeck"),
            (new(Alpha: 0.5), "Wildcat.Problem.TooShort"),
        ];
        foreach (var (change, key) in cases)
        {
            var (shape, problem) = Wildcat.Make(p, change);
            Assert.Null(shape);
            Assert.Equal(key, problem);
            Assert.True(Loc.Has(key), key);
        }
        Assert.True(Loc.Has("Wildcat.Problem.NoNeck"));
        Assert.True(Loc.Has("Wildcat.Problem.NotACase"));
        // a caliber without a shoulder isn't a parent
        Assert.Null(WildcatCase.Of(c => c is "P2" or "H1" ? "10" : "5"));
        Assert.Null(WildcatCase.Of(_ => ""));
    }

    [Fact]
    public void The_estimate_starts_from_the_parents_capacity_and_a_measured_capacity_always_wins()
    {
        var (_, p) = Parent(GmpLoads.Examples[0]);
        Assert.Equal(40, Wildcat.Estimate(p, 40, p)!.Value, 9);
        Assert.Null(Wildcat.Estimate(p, 0, p));
        var w = Made(p, new WildcatChange(Bullet: p.G1 + 0.5));
        double est = Wildcat.Estimate(p, 40, w)!.Value;
        Assert.Equal(40 + Wildcat.Grains(w.Inside - p.Inside), est, 9);
        Assert.True(est > 40);
        // GMP's grain of water: 1 cm³ is 15.40135474 grains H2O
        Assert.Equal(15.40135474, Wildcat.Grains(1000), 6);
        Assert.Equal((est, false), Wildcat.Capacity(est, null));
        Assert.Equal((41.5, true), Wildcat.Capacity(est, 41.5));
        Assert.Equal((41.5, true), Wildcat.Capacity(null, 41.5));
        Assert.Equal(((double?)null, false), Wildcat.Capacity(null, null));
    }

    [Fact]
    public void The_entry_is_written_by_GMPs_caliber_designer_with_only_the_changes_and_no_pressure_unless_typed()
    {
        var (parent, p) = Parent(GmpLoads.Examples[0]);
        var w = Made(p, new WildcatChange(Bullet: p.G1 + 0.5));
        var e = Wildcat.Entry(parent, p, w, "  My wildcat  ", 45.04, null, "a note");
        Assert.Equal("My wildcat", e.Get("cipname"));
        Assert.Equal("45", e.Get("V"));
        Assert.Equal("", e.Get("Pmax"));
        Assert.Equal("a note", e.Get("descr"));
        foreach (var c in Wildcat.Cleared) Assert.Equal("", e.Get(c));
        foreach (var c in DbEntry.Columns["caliber"].Where(c => c.StartsWith("c_", StringComparison.Ordinal))) Assert.Equal("", e.Get(c));
        Assert.Equal(Math.Round(w.G1, 3), WildcatCase.Number(e.Get("G1")), 9);
        Assert.Equal(Math.Round(w.L2, 3), WildcatCase.Number(e.Get("L2")), 9);
        // untouched columns keep the parent's own text
        foreach (var c in new[] { "L1", "L3", "L6", "P1", "P2", "alpha", "E", "R" }) Assert.Equal(parent.Get(c), e.Get(c));

        var typed = Wildcat.Entry(parent, p, w, "x", null, 4300.456, "n");
        Assert.Equal(4300.46, WildcatCase.Number(typed.Get("Pmax")), 9);
        Assert.Equal("", typed.Get("V"));

        // the bore is kept only while the bullet is the parent's
        var cut = Made(p, new WildcatChange(ShortenBy: 1));
        var shortened = Wildcat.Entry(parent.With("c_Q", "34.5").With("c_L1", "60"), p, cut, "y", null, null, "");
        Assert.Equal("34.5", shortened.Get("c_Q"));
        Assert.Equal("", shortened.Get("c_L1"));
    }

    [Fact]
    public void A_saved_wildcat_opens_cleanly_in_GMPs_user_database_and_applies_to_a_load()
    {
        var folder = TestHome.NewFolder("wildcat-userdb");
        var user = new UserDb(folder, () => Noon);
        var (parent, p) = Parent(GmpLoads.Examples[0]);
        var w = Made(p, new WildcatChange(ShortenBy: 1, Bullet: p.G1 + 0.4, Alpha: 40));
        var entry = Wildcat.Entry(parent, p, w, "Test wildcat", 50.2, null, "note");
        var saved = Wildcat.Save(user, entry, null);
        Assert.Equal("Test wildcat", saved.Get("cipname"));
        Assert.Equal("userfile", saved.Get("mode"));

        // GMP reads the file back: the one caliber, as written
        var read = UserDbFile.Read(user.PathOf("caliber"));
        var (table, back) = Assert.Single(read);
        Assert.Equal("caliber", table);
        Assert.True(back.SameAs(saved));
        Assert.Equal("", back.Get("Pmax"));
        var again = Assert.Single(new UserDb(folder).Entries("caliber"));
        Assert.Equal("Test wildcat", again.Get("cipname"));
        Assert.Equal(WildcatCase.Of(again.Get), WildcatCase.Of(saved.Get));
        var shape = Assert.IsType<WildcatCase>(WildcatCase.Of(again.Get));
        Assert.Equal(w.G1, shape.G1, 3);
        Assert.Equal(w.Alpha, shape.Alpha, 3);

        // GMP puts it into a load the way it puts any caliber
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        DbEntry.Apply("caliber", again.Get, doc);
        var design = Assert.IsType<CaliberDesign>(CaliberDesign.FromLoad(doc));
        Assert.Equal("Test wildcat", design.Get("cipname"));
        Assert.Equal(again.Get("G1"), design.Get("G1"));

        // a second save of the same name gets GMP's own " Copy" name, never overwriting
        var second = Wildcat.Save(user, entry, null);
        Assert.NotEqual("Test wildcat", second.Get("cipname"));
        Assert.Equal(2, user.Entries("caliber").Count);
    }

    [Fact]
    public void The_outline_is_GMPs_drawing_in_mm_from_the_head()
    {
        var (parent, p) = Parent(GmpLoads.Examples[1]);
        var outline = Wildcat.Outline(c => parent.Get(c));
        Assert.NotEmpty(outline);
        var pts = outline.SelectMany(x => x).ToList();
        Assert.InRange(pts.Max(x => x.Z), p.L3 - 0.2, p.L3 + 0.2);
        Assert.InRange(pts.Max(x => Math.Abs(x.R)), Math.Max(p.P1, WildcatCase.Number(parent.Get("R"))) / 2 - 0.2,
            Math.Max(p.P1, WildcatCase.Number(parent.Get("R"))) / 2 + 0.2);
        Assert.InRange(pts.Min(x => x.Z), -0.2, 0.2);
        Assert.Empty(Wildcat.Outline(_ => ""));
    }

    [Fact]
    public void The_sheet_starts_from_the_load_caliber_estimates_lets_a_measurement_win_and_saves_without_a_pressure()
    {
        var folder = TestHome.NewFolder("wildcat-sheet");
        var user = new UserDb(folder, () => Noon);
        var parent = ParentOf(GmpLoads.Examples[0]);
        var vm = new WildcatViewModel();
        vm.Open(user, null, UnitSet.Metric, () => parent);
        Assert.True(vm.IsOpen);
        Assert.True(vm.HasParent);
        Assert.Equal(parent.Get("cipname").Trim(), vm.ParentTitle);
        Assert.Equal($"{vm.ParentTitle}, {Loc.T("Wildcat.FromLoad")}", vm.Parents[0].ToString());   // its spoken name
        Assert.NotNull(vm.Shape);
        Assert.Equal(WildcatCase.Of(parent.Get), vm.Shape);   // nothing changed yet
        Assert.False(vm.CanSave);                             // no name
        Assert.Equal(Loc.T("Wildcat.GiveItAName"), vm.Problem);
        Assert.NotNull(vm.Picture);

        vm.AngleText = "40";
        vm.NameText = "Sheet wildcat";
        Assert.Equal(40, vm.Shape!.Alpha);
        Assert.Equal("", vm.Problem);
        Assert.True(vm.CanSave);
        Assert.Equal(Loc.T("Wildcat.NoPressure"), vm.PressureLine);
        if (vm.Estimate is { } est)
            Assert.Contains(Loc.T("Wildcat.SavedEstimate").Split("{0}")[0], vm.CapacityText);

        // a measured case wins
        vm.EmptyText = "12";
        vm.WaterText = "15";
        Assert.False(vm.WeightBad);
        Assert.NotNull(vm.Measured);
        Assert.Contains(Loc.T("Wildcat.SavedMeasured").Split("{0}")[0], vm.CapacityText);
        vm.WaterText = "10";
        Assert.True(vm.WeightBad);
        Assert.Equal(Loc.T("Wildcat.Problem.Weights"), vm.Problem);
        vm.WaterText = "15";

        vm.PressureText = "abc";
        Assert.True(vm.PressureBad);
        Assert.False(vm.CanSave);
        vm.PressureText = "";
        vm.Save();
        Assert.True(vm.HasSaved);
        var saved = Assert.Single(UserDbFile.Read(user.PathOf("caliber"))).Entry;
        Assert.Equal("Sheet wildcat", saved.Get("cipname"));
        Assert.Equal("", saved.Get("Pmax"));
        Assert.Contains(Loc.T("Wildcat.NoteMeasured"), saved.Get("descr"));
        Assert.Contains(Loc.T("Wildcat.NoteNoPressure"), saved.Get("descr"));
        // the name is now taken
        Assert.Equal(Loc.T("Entry.Taken.caliber"), vm.Problem);

        // the user's own pressure, in the unit shown, saved as bar and said to be theirs
        vm.NameText = "With pressure";
        vm.PressureText = "4000";
        Assert.Equal(4000, vm.Pressure!.Value, 6);
        Assert.Contains("4", vm.PressureLine);
        vm.Save();
        var withP = user.Entries("caliber").Single(e => e.Get("cipname") == "With pressure");
        Assert.Equal(4000, WildcatCase.Number(withP.Get("Pmax")), 6);
        Assert.Contains(Loc.T("Wildcat.NotePressure"), withP.Get("descr"));

        vm.ShortenText = "x";
        Assert.True(vm.ShortenBad);
        Assert.Null(vm.Shape);
        Assert.False(vm.CanSave);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void A_box_still_showing_the_parents_rounded_value_changes_nothing_and_inches_convert()
    {
        var parent = ParentOf(GmpLoads.Examples[2]);
        var vm = new WildcatViewModel();
        vm.Open(new UserDb(TestHome.NewFolder("wildcat-in"), () => Noon), null, UnitSet.Imperial, () => parent);
        Assert.Equal(WildcatCase.Of(parent.Get), vm.Shape);
        vm.ShortenText = "0.1";
        Assert.Equal(WildcatCase.Of(parent.Get)!.L3 - 2.54, vm.Shape!.L3, 6);
        vm.SetUnits(UnitSet.Metric);
        Assert.Equal("2.54", vm.ShortenText);
        Assert.Equal(WildcatCase.Of(parent.Get)!.L3 - 2.54, vm.Shape!.L3, 6);
        vm.PressureText = "60000";   // psi box after a switch is now bar
        Assert.Equal(60000, vm.Pressure!.Value, 6);
    }

    [Fact]
    public void Wildcat_opens_from_the_search_box_and_closes_with_Escape()
    {
        var shell = TestHome.Shell();
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Wildcat.Title");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Wildcat.Title"));
        item.Run();
        Assert.True(shell.Wildcat.IsOpen);
        Assert.False(shell.Wildcat.HasParent);
        Assert.Equal(Loc.T("Wildcat.PickAParent"), shell.Wildcat.Problem);
        Assert.True(shell.Escape());
        Assert.False(shell.Wildcat.IsOpen);

        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.OpenWildcat();
        Assert.True(shell.Wildcat.IsOpen);
        Assert.True(shell.Wildcat.HasParent);   // the load's own caliber
        Assert.True(shell.Escape());
        Assert.False(shell.Wildcat.IsOpen);
    }

    static readonly Regex Banned = new(@"\b(safe|best|recommend\w*|optimal|ideal|better|good|CUP|GRT)\b", RegexOptions.IgnoreCase);

    [Fact]
    public void Every_language_has_every_wildcat_key_with_its_placeholders_and_English_says_no_banned_word()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        var en = Read(Path.Combine(dir, "en.json"));
        var keys = en.Keys.Where(k => k.StartsWith("Wildcat.", StringComparison.Ordinal)).ToList();
        Assert.True(keys.Count >= 60);
        foreach (var k in keys) Assert.DoesNotMatch(Banned, en[k]);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = Read(file);
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(en[k].Contains("{0}"), v!.Contains("{0}"));
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
            }
        }
    }

    static Dictionary<string, string> Read(string path) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
