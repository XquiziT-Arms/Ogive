using System.Globalization;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Palette;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The result screens against GMP's. Recoil and the rest of GMP's default result list
/// reachable, one name for the load ratio on GMP's percent scale, GMP's two flags instead of bands
/// of Ogive's own, GMP's decimals, the ladder's GMP columns, the Results help and a path
/// for GMP's tools Ogive leaves out.</summary>
[Collection("Language")]
public sealed class Round30ResultsTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    static ShellViewModel Shell(out Prefs prefs)
    {
        prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("r30"), "prefs.json"));
        return new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"),
            new UserDb(TestHome.NewFolder("userdb")));
    }

    static IReadOnlyList<PaletteItem> Actions(ShellViewModel shell) =>
        ((IEnumerable<PaletteItem>)typeof(ShellViewModel).GetMethod("Actions",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(shell, null)!).ToList();

    static int Decimals(string number)
    {
        int at = number.LastIndexOfAny(['.', ',']);
        return at < 0 ? 0 : number.Length - at - 1;
    }

    // ── The tiles ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_extra_tiles_are_offered_but_the_canvas_comes_as_today()
    {
        Assert.Equal(["efficiency", "outflow", "spin", "recoil", "factors"], ResultTiles.Extra);
        Assert.Equal([.. ResultTiles.All, .. ResultTiles.Extra], ResultTiles.Offered);
        Assert.Equal(ResultTiles.All, ResultTiles.Normalize(null));
        Assert.True(ResultTiles.IsDefault(ResultTiles.All));
        Assert.Equal(["velocity", "recoil", "spin"], ResultTiles.Normalize(["velocity", "recoil", "nonsense", "spin", "recoil"]));
        Assert.All(ResultTiles.Extra, t => Assert.True(ResultTiles.Small(t)));
        // the labels are GMP's own names
        Assert.Equal("Effective efficiency rate", ResultTiles.Label(ResultTiles.Efficiency));
        Assert.Equal("Gas outflow velocity", ResultTiles.Label(ResultTiles.Outflow));
        Assert.Equal("Projectile spin", ResultTiles.Label(ResultTiles.Spin));   // (was "Projectile speed")
        Assert.Equal("Recoil energy", ResultTiles.Label(ResultTiles.Recoil));
        Assert.Equal("IPSC/MIP factor", ResultTiles.Label(ResultTiles.Factors));
    }

    [Fact]
    public void Today_gives_todays_row_and_more_small_tiles_start_another_card_of_three()
    {
        var today = ResultTiles.Cards(ResultTiles.All);
        Assert.Equal([1, 1.45, 1.45], today.Select(c => c.Weight));
        Assert.Equal(3, today[2].Tiles.Count);

        var every = ResultTiles.Cards(ResultTiles.Offered);
        Assert.All(every.Where(c => c.IsSmall), c => Assert.InRange(c.Tiles.Count, 1, 3));
        Assert.Equal(ResultTiles.Offered, every.SelectMany(c => c.Tiles));
        Assert.Equal(2 + 3, every.Count);   // velocity, pressure, then eight small tiles as 3 + 3 + 2
    }

    [Fact]
    public void A_saved_extra_tile_survives_the_prefs_file()
    {
        string file = Path.Combine(TestHome.NewFolder("r30-prefs"), "prefs.json");
        var p = new Prefs { ResultTiles = ["velocity", "pressure", "recoil", "factors"] };
        p.Save(file);
        Assert.Equal(["velocity", "pressure", "recoil", "factors"], Prefs.Load(file).ResultTiles);
    }

    // ── The canvas ───────────────────────────────────────────────────────────────────

    /// <summary>The decimals of the first number in a text, in the language's own separator (the
    /// group separator is skipped).</summary>
    static int DecimalsIn(string text)
    {
        string n = System.Text.RegularExpressions.Regex.Match(text, @"\d[\d.,\u00a0\u202f' ]*\d|\d").Value.TrimEnd();
        Assert.NotEqual("", n);
        string sep = Loc.Culture.NumberFormat.NumberDecimalSeparator;
        int at = n.LastIndexOf(sep, StringComparison.Ordinal);
        return at < 0 ? 0 : n.Length - at - sep.Length;
    }

    [Fact]
    public void The_canvas_shows_GMPs_values_with_GMPs_decimals()
    {
        Loc.Use("en");
        using var shell = Shell(out _);
        Assert.True(shell.OpenPath(Load(0)));
        var sim = shell.Session!.RunNow();
        shell.Canvas.Show(sim);
        var r = sim.Result;
        var c = shell.Canvas;
        var u = shell.Units;

        Assert.Equal(Format.In(r.MuzzleVelocity, u.Result(Quantity.Velocity), 1), c.VelocityText);   // GMP: "0.0"
        Assert.Equal(1, Decimals(c.VelocityText));
        Assert.Equal(r.MuzzleTime.ToString("0.0000", Loc.Culture), c.BarrelTimeText);              // GMP: "0.0000"
        Assert.Equal(Format.Percent(r.LoadRatio, 1), c.FillText);                                   // GMP: "0.0 %"
        Assert.Equal(Format.Percent(r.Efficiency, 1), c.EfficiencyText);
        Assert.Equal(Format.In(r.OutflowVelocity, u.Result(Quantity.Velocity), 1), c.OutflowText);
        // The load has a twist and a rifle weight, so spin and recoil are numbers, not "–"
        Assert.True(r.MuzzleRPM > 0, "the example load has no twist");
        Assert.True(r.RecoilEnergy > 0, "the example load has no rifle weight");
        Assert.Equal((r.MuzzleRPM / 1000).ToString("N1", Loc.Culture), c.SpinText);
        Assert.Equal(Format.In(r.RecoilEnergy, u.Result(Quantity.Energy), 2), c.RecoilText);
        Assert.Equal(r.IPSCFaktor.ToString("N0", Loc.Culture) + ", " + r.MIPFaktor.ToString("N0", Loc.Culture), c.FactorsText);
        // GMP's masks (ResultView.cs): velocity "0.0", barrel time "0.0000", load ratio and efficiency "0.0 %", outflow
        // "0.0", spin "0.0" krpm, recoil "0.00", the factors "0, 0"
        Assert.Equal(1, DecimalsIn(c.VelocityText));
        Assert.Equal(4, DecimalsIn(c.BarrelTimeText));
        Assert.Equal(1, DecimalsIn(c.FillText));
        Assert.Equal(1, DecimalsIn(c.EfficiencyText));
        Assert.Equal(1, DecimalsIn(c.OutflowText));
        Assert.Equal(1, DecimalsIn(c.SpinText));
        Assert.Equal(2, DecimalsIn(c.RecoilText));
        Assert.All(c.FactorsText.Split(", "), f => Assert.Equal(0, DecimalsIn(f)));
        Assert.Contains(Loc.T("Result.Efficiency"), c.EfficiencySpoken);
        Assert.Contains(c.RecoilText, c.RecoilSpoken);
    }

    [Fact]
    public void Spin_and_recoil_say_what_they_need_when_the_load_has_none()
    {
        using var shell = Shell(out _);
        Assert.True(shell.OpenPath(Load(0)));
        LoadEdit.SetBase(shell.Session!.Doc, Fields.Twist, 0);
        LoadEdit.SetBase(shell.Session!.Doc, Fields.RifleWeight, 0);
        var sim = shell.Session!.RunNow();
        Assert.True(sim.Result.MuzzleRPM <= 0);
        Assert.True(sim.Result.RecoilEnergy <= 0);
        shell.Canvas.Show(sim);
        Assert.Equal("–", shell.Canvas.SpinText);
        Assert.Equal("–", shell.Canvas.RecoilText);
        Assert.Equal(Loc.T("Canvas.SpinNeedsTwist"), shell.Canvas.SpinNote);
        Assert.Equal(Loc.T("Canvas.RecoilNeedsWeight"), shell.Canvas.RecoilNote);
    }

    /// <summary>The note under the load ratio is GMP's flag (Grt.Engine Solver: load ratio over 1.2, or a peak too small
    /// for the case) or what the number is; Ogive's own bands (good, loose, compressed) are gone. A charge over 1.2, or one
    /// too small, has no numbers in GMP either: the canvas then says why in its notice, as GMP's flag list does.</summary>
    [Fact]
    public void The_load_ratio_note_is_GMPs_flag_or_what_the_number_is()
    {
        using var shell = Shell(out _);
        Assert.True(shell.OpenPath(Load(0)));
        var doc = shell.Session!.Doc;
        double kg = LoadEdit.GetBase(doc, Fields.Charge);
        var seen = new HashSet<string>();
        foreach (double times in new[] { 1.0, 0.8, 0.7, 0.6, 0.55, 0.5, 0.45, 0.4, 0.35, 3.0 })
        {
            LoadEdit.SetBase(doc, Fields.Charge, kg * times);
            var sim = shell.Session!.RunNow();
            var r = sim.Result;
            shell.Canvas.Show(sim);
            if (!sim.HasNumbers)
            {
                Assert.Equal("", shell.Canvas.FillNote);
                if (r.PropellantChargeTooHigh) Assert.Contains(shell.Canvas.Notices, n => n.Text == Loc.T("Sim.TheChargeDoesNotFit"));
                if (r.PropellantChargeTooSmall) Assert.Contains(shell.Canvas.Notices, n => n.Text == Loc.T("Sim.ChargeTooSmallNoResult"));
                seen.Add(r.PropellantChargeTooHigh ? "high" : r.PropellantChargeTooSmall ? "small" : "none");
                continue;
            }
            // a charge too small has no numbers since the engine follows Gordon's there, so it never reaches a fill note
            Assert.False(r.PropellantChargeTooSmall);
            string want = r.PropellantChargeTooHigh ? "Canvas.LoadRatioTooHigh" : "Canvas.LoadRatioMeans";
            Assert.Equal(Loc.T(want), shell.Canvas.FillNote);
            seen.Add(want);
        }
        Assert.Contains("Canvas.LoadRatioMeans", seen);
        Assert.Contains("small", seen);
        Assert.Contains("high", seen);
        Assert.True(seen.Count >= 3, string.Join(", ", seen));
    }

    [Fact]
    public void GMPs_two_flags_are_its_words_and_no_band_of_Ogives_own_is_left()
    {
        var en = Loc.Texts("en");
        Assert.Equal("Propellant charge too high for the case volume.", en["Canvas.LoadRatioTooHigh"]);
        Assert.Equal("Propellant charge too small.", en["Canvas.LoadRatioTooSmall"]);
        foreach (string gone in new[] { "Canvas.GoodFill", "Canvas.LooseInTheCase", "Canvas.CompressedCharge", "Gloss.fill.Term", "Gloss.fill.Text" })
            Assert.False(en.ContainsKey(gone), gone);
    }

    // ── The formats ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Muzzle_velocity_has_one_decimal_and_barrel_time_four_as_in_GMP()
    {
        Loc.Use("en");
        Assert.Equal("823.6", Format.MuzzleVelocity(823.56, UnitSet.Metric));
        Assert.Equal("824", Format.Velocity(823.56, UnitSet.Metric));   // measured and planning screens keep whole numbers
        Assert.Equal("1.2346", Format.Milliseconds(1.234567));
        Assert.Equal("0.9000", Format.Milliseconds(0.9));
    }

    // ── The ladder ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_ladder_table_has_GMPs_load_ratio_energy_and_burnt()
    {
        using var shell = Shell(out _);
        Assert.True(shell.OpenPath(Load(0)));
        shell.Page = Page.Ladder;
        shell.Ladder.Axis = LadderAxis.Charge;
        shell.Ladder.RefreshNow();
        var rows = shell.Ladder.Rows.Where(r => r.Valid).ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal(1, Decimals(row.Velocity));
            Assert.EndsWith(" %", row.Fill);
            Assert.Equal(1, Decimals(row.Fill.Replace(" %", "")));
            Assert.EndsWith(" %", row.Burnt);
            Assert.Equal(1, Decimals(row.Burnt.Replace(" %", "")));
            Assert.NotEqual("–", row.Energy);
            Assert.Equal(0, Decimals(row.Energy.Replace(",", "")));
            Assert.Contains(Loc.F("Canvas.Spoken.Fill", row.Fill.Replace(" %", "")), row.Spoken);
            Assert.Contains(row.Energy, row.Spoken);
        }
    }

    [Fact]
    public void The_ladder_CSV_keeps_its_columns_and_writes_barrel_time_to_four_decimals()
    {
        var xml = GrtLoadFile.Open(Load(0)).Snapshot();
        double own = LadderSweep.OwnValue(xml, LadderAxis.BarrelLength);
        var sweep = LadderSweep.Run(LadderAxis.BarrelLength, xml, new Settings(), own - 0.05, own + 0.05, 3, TestContext.Current.CancellationToken);
        var lines = LadderExport.Csv(sweep, UnitSet.Metric, "Load", Inv).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var head = lines[1].Split(',');
        Assert.Equal("Load ratio (%)", head[4]);   // the old "Case fill (%)" column, renamed in place: same position
        Assert.Equal(Loc.T("Ladder.BarrelTimeMs"), head[6]);
        var p = sweep.Points.First(x => x.Valid);
        var cells = lines[2].Split(',');
        Assert.Equal(Math.Round(p.Sim.Result.MuzzleTime, 4), double.Parse(cells[6], Inv));
        Assert.Equal(Math.Round(p.Sim.Result.MuzzleVelocity, 1), double.Parse(cells[1], Inv));
    }

    // ── One name ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_load_ratio_has_one_name_and_GMPs_percent_scale()
    {
        Assert.Null(Glossary.ById("fill"));
        Assert.NotNull(Glossary.ById("loadratio"));
        var en = Loc.Texts("en");
        Assert.Equal("Load ratio", en["Gloss.loadratio.Term"]);
        Assert.Contains("case fill", en["Gloss.loadratio.Text"]);   // the other name, said once where it is explained
        Assert.Contains("120 %", en["Gloss.loadratio.Text"]);
        Assert.Equal("LOAD RATIO", en["Canvas.CaseFillCaps"]);
        Assert.Equal("Load ratio", en["Yours.TileFill"]);
        // GMP's own strings (the Pcd assistant's report) and Gordon's help keep their words; everything else says load ratio
        var left = en.Where(kv => !kv.Key.StartsWith("Synth.") && !kv.Key.StartsWith("Assist.Pcd") && !kv.Key.StartsWith("Tips.Help.") && kv.Key != "Gloss.loadratio.Text"
                && kv.Value.Contains("case fill", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key).ToList();
        Assert.Empty(left);
        foreach (string key in new[] { "Ladder.Fill", "Ladder.CaseFill", "Explorer.Col.Fill", "Explorer.Trade.Axis.Fill", "Explorer.Seek.CaseFill",
            "Explorer.RowSpoken", "Explorer.Trade.Intro", "Gloss.tradeoff.Text", "Guide.explorer.Body", "Canvas.Spoken.Fill", "Ladder.StepSpoken" })
        {
            Assert.DoesNotMatch(@"\b[Ff]ill\b", en[key]);
            Assert.Contains("oad ratio", en[key]);
        }
        Assert.DoesNotContain(en, kv => kv.Value.Contains("load ratio of 1.2", StringComparison.Ordinal));
    }

    // ── The words ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_rifle_weight_tip_and_the_glossary_lead_to_the_recoil_tile()
    {
        var en = Loc.Texts("en");
        Assert.Contains(en["Result.RecoilEnergy"], en["Fields.UsedForTheRecoilFigures"]);
        Assert.Contains(en["Yours.Title"], en["Fields.UsedForTheRecoilFigures"]);
        Assert.Contains("Recoil energy is a result tile", en["Gloss.energy.Text"]);
    }

    [Fact]
    public void The_results_help_names_every_value_and_says_the_pressure_curve_is_over_time()
    {
        string body = Loc.Texts("en")["Guide.results.Body"];
        foreach (string word in new[] { "projectile energy", "muzzle pressure", "load ratio", "burnt propellant", "BT", "BLT", "pressure over time",
            "effective efficiency rate", "gas outflow velocity", "recoil energy", "IPSC/MIP factor", "model estimates" })
            Assert.Contains(word, body);
        Assert.DoesNotContain("pressure curve along the barrel", body);
    }

    // ── The search box ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_search_box_adds_an_extra_tile_and_names_GMPs_tools_Ogive_leaves_out()
    {
        using var shell = Shell(out var prefs);
        Assert.True(shell.OpenPath(Load(0)));
        var actions = Actions(shell);
        foreach (string id in ResultTiles.Extra)
            Assert.Contains(actions, a => a.Title == Loc.F("Yours.ShowTile", ResultTiles.Label(id)));
        foreach (string key in ShellViewModel.NotInOgive)
        {
            var hit = Assert.Single(actions, a => a.Title == Loc.T(key));
            Assert.Equal(Loc.T("Shell.NotInOgive.Detail"), hit.Subtitle);
            hit.Run();   // says why; does nothing else
        }
        Assert.Equal(["Unit converter", "Black Powder Calculator", "Gas leaks (pressure loss)", "Cartridge drawing"], ShellViewModel.NotInOgive.Select(Loc.T));

        actions.First(a => a.Title == Loc.F("Yours.ShowTile", ResultTiles.Label(ResultTiles.Recoil))).Run();
        Assert.Equal([.. ResultTiles.All, ResultTiles.Recoil], prefs.ResultTiles);
        Assert.Equal(Page.Canvas, shell.Page);
        Assert.DoesNotContain(Actions(shell), a => a.Title == Loc.F("Yours.ShowTile", ResultTiles.Label(ResultTiles.Recoil)));
        shell.ShowTile(ResultTiles.Recoil);   // once only
        shell.ShowTile("nonsense");
        Assert.Equal([.. ResultTiles.All, ResultTiles.Recoil], prefs.ResultTiles);
    }
}
