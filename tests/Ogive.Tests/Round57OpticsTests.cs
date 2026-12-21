using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Ogive.Features.Optics;
using Xunit;
using Ext = Grt.Engine.Exterior;

namespace Ogive.Tests;

/// <summary>The Optics &amp; zero sheet. The click factor and the sight height are plain maths with
/// reference cases worked by hand here; a scope's boxes, its tests and its zeros are kept in optics.json, one undo step each;
/// the zero-shift log names what changed and how far the turrets moved; and the Downrange sheet shows GMP's holds as clicks of
/// the scope's real click, on the screen and on the dope card.</summary>
[Collection("Language")]
public class Round57OpticsTests
{
    const double Yard = 0.9144, Inch = 0.0254;

    // ── the maths, worked by hand ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_quarter_MOA_turret_that_moves_25_inches_at_100_yards_for_100_clicks_has_factor_0_9549()
    {
        // 100 clicks × ¼ MOA = 25 MOA dialled; 25 in at 100 yd subtends atan(25 / 3600) = 0.0069443 rad = 23.8729 MOA
        var f = OpticsMath.Factor(100, 0.25, OpticsMath.Moa, 100 * Yard, 25 * Inch)!.Value;
        Assert.Equal(0.954914, f, 6);
        Assert.Equal(0.25 * f, OpticsMath.RealClick(0.25, f), 15);
        // the other way round: 25 MOA at 100 yd is 0.66498 m (26.18 in, the "1.047 in per MOA" of the trade)
        Assert.Equal(0.664982, OpticsMath.MoveOf(25, OpticsMath.Moa, 100 * Yard), 6);
        Assert.Equal(25, OpticsMath.AngleOf(OpticsMath.MoveOf(25, OpticsMath.Moa, 100 * Yard), 100 * Yard, OpticsMath.Moa), 9);
    }

    [Theory]
    [InlineData(1.000, 0.999967)]   // 1 m at 100 m: atan(0.01) = 9.99967 mrad for 10 mil dialled
    [InlineData(1.030, 1.029964)]   // a turret that moves 3 % more than it says
    public void A_tenth_mil_turret_dialled_100_clicks_at_100_metres(double measuredM, double factor)
    {
        Assert.Equal(factor, OpticsMath.Factor(100, 0.1, OpticsMath.Mil, 100, measuredM)!.Value, 6);
    }

    [Fact]
    public void The_angles_go_through_GMPs_own_conversions_and_a_factor_needs_every_number()
    {
        Assert.Equal(Ext.Units.RadToMil(0.0123), OpticsMath.FromRad(0.0123, OpticsMath.Mil));
        Assert.Equal(Ext.Units.RadToMoa(0.0123), OpticsMath.FromRad(0.0123, OpticsMath.Moa));
        Assert.Equal(0.0123, OpticsMath.ToRad(OpticsMath.FromRad(0.0123, OpticsMath.Moa), OpticsMath.Moa), 15);
        Assert.Null(OpticsMath.Factor(0, 0.25, OpticsMath.Moa, 100, 0.5));
        Assert.Null(OpticsMath.Factor(100, 0.25, OpticsMath.Moa, 0, 0.5));
        Assert.Null(OpticsMath.Factor(100, 0.25, OpticsMath.Moa, 100, 0));
        Assert.Null(OpticsMath.Factor(double.NaN, 0.25, OpticsMath.Moa, 100, 0.5));
        Assert.Equal(-12.5, OpticsMath.Clicks(-1.25, 0.1), 12);
    }

    [Fact]
    public void The_sight_height_is_half_the_bell_plus_the_gap_plus_half_the_barrel_or_the_overall_less_two_halves()
    {
        // a 50 mm objective bell, 3 mm above an 18 mm barrel: 25 + 3 + 9 = 37 mm
        Assert.Equal(0.037, OpticsMath.SightFromBell(0.050, 0.003, 0.018), 12);
        // 2.150 in from the top of a 30 mm (1.181 in) tube to the bottom of a 0.700 in bolt: 2.150 − 0.5905 − 0.350 = 1.2095 in
        Assert.Equal(1.2095 * Inch, OpticsMath.SightFromTube(2.150 * Inch, 1.181 * Inch, 0.700 * Inch), 12);
    }

    [Fact]
    public void The_zero_shift_log_names_what_changed_and_turns_clicks_into_the_angle_and_the_move()
    {
        var scope = new ScopeRecord { Id = "s", ClickValue = 0.1, ClickUnit = OpticsMath.Mil, Factor = 1.03 };
        var a = new ZeroRecord { Id = "a", Scope = "s", Date = "2026-10-01", RangeM = 100, AmmoLot = "L1", ElevationClicks = 10, WindageClicks = -2 };
        var b = new ZeroRecord { Id = "b", Scope = "s", Date = "2026-10-08", RangeM = 100, AmmoLot = "l1 ", ElevationClicks = 11, WindageClicks = -2 };   // same lot
        var c = new ZeroRecord { Id = "c", Scope = "s", Date = "2026-11-01", RangeM = 100, AmmoLot = "L2", ElevationClicks = 15, WindageClicks = -1 };
        var d = new ZeroRecord { Id = "d", Scope = "s", Date = "2026-11-02", RangeM = 200, AmmoLot = "L2", ElevationClicks = null,
            Load = new LoadLink { Path = "/loads/x.grtload" } };
        var shifts = OpticsMath.Shifts(scope, [a, b, c, d]);
        Assert.Equal(2, shifts.Count);
        var s1 = shifts[0];
        Assert.Equal(("b", "c", false, true), (s1.From.Id, s1.To.Id, s1.LoadChanged, s1.LotChanged));
        Assert.Equal(4, s1.ElevationClicks);
        Assert.Equal(1, s1.WindageClicks);
        Assert.Equal(4 * 0.103, s1.ElevationAngle!.Value, 12);   // 4 clicks of the real click (0.1 × 1.03 mil)
        Assert.Equal(0.0412, s1.ElevationMoveM!.Value, 6);       // 100 m × tan(0.412 mrad)
        var s2 = shifts[1];
        Assert.True(s2.LoadChanged);
        Assert.False(s2.LotChanged);
        Assert.Null(s2.ElevationClicks);   // not typed in the newer zero
        Assert.Null(s2.WindageClicks);     // nor this
        Assert.False(OpticsMath.LoadDiffers(new LoadLink { Path = "/a" }, new LoadLink { Path = "/a" }));
        Assert.True(OpticsMath.LoadDiffers(null, new LoadLink { Path = "/a" }));
        Assert.False(OpticsMath.LoadDiffers(null, null));
        // no click: clicks only
        var none = OpticsMath.Shifts(new ScopeRecord { Id = "s" }, [b, c]).Single();
        Assert.Equal(4, none.ElevationClicks);
        Assert.Null(none.ElevationAngle);
        Assert.Null(none.ElevationMoveM);
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly OpticsViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(UnitSet? units = null, SideStore? store = null, LoadSession? load = null)
        {
            Loc.Use("en");
            Store = store ?? new SideStore(TestHome.NewFolder("optics-sheet"));
            Load = load;
            Vm.Store = () => Store;
            Vm.Today = () => new DateOnly(2026, 12, 6);
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public OpticsFile? OnDisk => SideStore.ReadOne(OpticsStore.Kind, Store.PathOf(OpticsStore.Name));
        public ScopeRecord Scope => OpticsStore.Find(OnDisk!, Vm.SelectedId)!;
        public void Dispose() => Vm.Close();
    }

    static OpticsChoice Unit(OpticsViewModel vm, string unit) => vm.ClickUnits.Single(c => c.Value == unit);

    [Fact]
    public void A_new_scope_keeps_its_boxes_in_the_base_unit_with_one_undo_step_each()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.True(vm.NoScopes);
        Assert.Null(sheet.OnDisk);   // nothing is written until a scope is added
        vm.NewScope();
        Assert.True(vm.HasSelected);
        Assert.Equal("New scope", vm.NameText);
        Assert.Single(vm.Scopes);
        vm.NameText = "Test 5-25";
        vm.RifleText = "Bench rifle";
        vm.SightText = "38.5";
        vm.ClickText = "0.1";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        vm.ChooseClickUnit(Unit(vm, OpticsMath.Mil));
        var s = sheet.Scope;
        Assert.Equal(("Test 5-25", "Bench rifle", OpticsMath.Mil), (s.Name, s.Rifle, s.ClickUnit));
        Assert.Equal(0.0385, s.SightHeightM!.Value, 12);
        Assert.Equal(0.1, s.ClickValue);
        Assert.Equal("mil", vm.ClickUnit);
        Assert.Equal("Bench rifle · 0.1 mil per click", vm.Scopes[0].Detail);
        // the boxes are shown again in inches
        vm.SetUnits(UnitSet.Imperial);
        Assert.Equal("1.516", vm.SightText);
        Assert.Equal("in", vm.SmallUnit);
        vm.Undo();   // the unit
        Assert.Equal(OpticsMath.Moa, sheet.Scope.ClickUnit);
        vm.Undo();   // the four boxes were one step
        Assert.Equal("New scope", vm.NameText);
        Assert.Null(sheet.Scope.SightHeightM);
        vm.Redo();
        Assert.Equal("Test 5-25", vm.NameText);
        // a box that does not read keeps the sheet open and is not written
        vm.ClickText = "50";
        Assert.True(vm.ClickBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal(0.1, sheet.Scope.ClickValue);
        vm.ClickText = "";
        Assert.True(vm.Commit());
        Assert.Null(sheet.Scope.ClickValue);   // an emptied box clears
    }

    [Fact]
    public void A_kept_tall_target_test_gives_the_factor_and_using_it_changes_the_real_click()
    {
        using var sheet = new Sheet(UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewScope();
        vm.TestDistance = "100";
        vm.TestClicks = "100";
        vm.TestMeasured = "25";
        Assert.Equal(Loc.T("Optics.TestNeedsClick"), vm.TestResult);
        Assert.Null(vm.TestFactor);
        vm.ClickText = "0.25";
        Assert.True(vm.Commit());
        Assert.Equal(0.954914, vm.TestFactor!.Value, 6);
        Assert.Equal("Dialled 25 MOA, measured 23.873 MOA: factor 0.9549, real click 0.2387 MOA.", vm.TestResult);
        Assert.True(vm.CanKeepTest);
        vm.KeepTest();
        Assert.Equal(["Test kept"], sheet.Said);
        Assert.Equal("", vm.TestClicks);   // ready for the next
        var line = Assert.Single(vm.Tests);
        Assert.Contains("factor 0.9549", line.Detail);
        Assert.Contains("12/6/2026", line.Title);
        Assert.True(line.CanUse);
        var test = Assert.Single(sheet.OnDisk!.Tests);
        Assert.Equal((100 * Yard, 100.0, 25 * Inch, "2026-12-06"), (test.DistanceM!.Value, test.Clicks!.Value, test.MeasuredM!.Value, test.Date));
        vm.UseFactor(line);
        Assert.Equal(0.954914, sheet.Scope.Factor!.Value, 6);
        Assert.Equal("Tall-target factor 0.9549: each click moves 0.2387 MOA.", vm.FactorText);
        Assert.False(vm.Tests[0].CanUse);   // already the scope's
        vm.ClearFactor();
        Assert.Null(sheet.Scope.Factor);
        vm.Undo();
        Assert.NotNull(sheet.Scope.Factor);
        // a new click unit drops the factor: it was measured on the old click
        vm.ChooseClickUnit(Unit(vm, OpticsMath.Mil));
        Assert.Null(sheet.Scope.Factor);
        vm.DeleteTest(vm.Tests[0]);
        Assert.Empty(sheet.OnDisk!.Tests);
        // a factor outside 0.5 to 2 is shown, not used
        vm.ChooseClickUnit(Unit(vm, OpticsMath.Moa));
        vm.TestClicks = "100";
        vm.TestMeasured = "5";
        Assert.Contains("outside 0.5 to 2", vm.TestResult);
        vm.KeepTest();
        Assert.False(vm.Tests[0].CanUse);
        vm.UseFactor(vm.Tests[0]);
        Assert.Null(sheet.Scope.Factor);
    }

    [Fact]
    public void A_zero_keeps_its_date_lot_turrets_and_air_and_the_shift_log_reads_the_change_of_lot()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewScope();
        vm.ClickText = "0.1";
        vm.Commit();
        vm.ChooseClickUnit(Unit(vm, OpticsMath.Mil));
        Assert.False(vm.CanKeepZero);   // no distance
        vm.ZeroDate = "11/1/2026";
        vm.ZeroRange = "100";
        vm.ZeroLot = "Lot A";
        vm.ZeroElevation = "12";
        vm.ZeroWindage = "-3";
        vm.ZeroAir = "8";
        vm.ZeroPressure = "1013";
        vm.ZeroHumidity = "60";
        Assert.True(vm.CanKeepZero);
        Assert.False(vm.HasOpenLoad);
        vm.KeepZero();
        Assert.Equal(Loc.T("Optics.ShiftNeedsTwo"), vm.ShiftNote);
        var z = Assert.Single(sheet.OnDisk!.Zeros);
        Assert.Equal(("2026-11-01", 100.0, "Lot A", 12.0, -3.0), (z.Date, z.RangeM!.Value, z.AmmoLot, z.ElevationClicks!.Value, z.WindageClicks!.Value));
        Assert.Equal(8, z.AirTempC!.Value, 9);
        Assert.Equal(60, z.HumidityPct);
        Assert.NotNull(z.PressurePa);
        Assert.Null(z.Load);
        Assert.Contains("lot Lot A", vm.Zeros[0].Detail);
        Assert.Contains("elevation clicks: 12, windage clicks: \u22123", vm.Zeros[0].Detail);
        // the same lot again: no shift
        vm.ZeroDate = "11/8/2026";
        vm.ZeroElevation = "12";
        vm.ZeroWindage = "-3";
        vm.KeepZero();
        Assert.Equal(Loc.T("Optics.ShiftNone"), vm.ShiftNote);
        Assert.Empty(vm.Shifts);
        // a new lot, four clicks up
        vm.ZeroDate = "11/15/2026";
        vm.ZeroLot = "Lot B";
        vm.ZeroElevation = "16";
        vm.ZeroWindage = "-3";
        vm.KeepZero();
        var shift = Assert.Single(vm.Shifts);
        Assert.Equal("11/8/2026 → 11/15/2026: lot changed", shift.Title);
        Assert.Equal("lot Lot A → lot Lot B. elevation clicks: +4 (+0.40 mil, +40.0 mm at 100 m); windage clicks: 0 (0.00 mil, 0.0 mm at 100 m)", shift.Detail);
        Assert.Equal(3, vm.Zeros.Count);
        Assert.StartsWith("11/15/2026", vm.Zeros[0].Title);   // newest first
        vm.DeleteZero(vm.Zeros[0]);
        Assert.Empty(vm.Shifts);
        vm.Undo();
        Assert.Single(vm.Shifts);
        // a bad box is not kept
        vm.ZeroHumidity = "140";
        Assert.True(vm.ZeroHumidityBad);
        Assert.False(vm.CanKeepZero);
    }

    [Fact]
    public void The_helper_measures_the_sight_height_and_writes_it_into_the_scope()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewScope();
        vm.HelperA = "50";
        vm.HelperB = "3";
        vm.HelperC = "18";
        Assert.Equal(0.037, vm.HelperSight!.Value, 12);
        Assert.Equal("Sight height 37.0 mm", vm.HelperResult);
        Assert.True(vm.CanTakeSight);
        vm.TakeSight();
        Assert.Equal(0.037, sheet.Scope.SightHeightM!.Value, 12);
        Assert.Equal("37.0", vm.SightText);
        Assert.Equal(["Sight height set to 37.0 mm"], sheet.Said);
        vm.ChooseSightMethod(vm.SightMethods.Single(m => m.Value == OpticsViewModel.Tube));
        Assert.Equal(Loc.T("Optics.Overall"), vm.HelperALabel);
        vm.SetUnits(UnitSet.Imperial);
        vm.HelperA = "2.150";
        vm.HelperB = "1.181";
        vm.HelperC = "0.700";
        Assert.Equal(1.2095 * Inch, vm.HelperSight!.Value, 12);
        vm.HelperA = "0.9";   // less than the two halves: no sight height
        Assert.Null(vm.HelperSight);
        Assert.Equal(Loc.T("Optics.HelperNoSight"), vm.HelperResult);
        Assert.False(vm.CanTakeSight);
    }

    [Fact]
    public void A_deleted_scope_takes_its_tests_and_zeros_and_one_undo_brings_them_all_back()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewScope();
        vm.ClickText = "0.25";
        vm.Commit();
        vm.TestDistance = "100";
        vm.TestClicks = "40";
        vm.TestMeasured = "290";
        vm.KeepTest();
        vm.ZeroRange = "100";
        vm.KeepZero();
        vm.NewScope();
        Assert.Equal(2, vm.Scopes.Count);
        Assert.Empty(vm.Tests);   // the new scope's
        vm.SelectCommand.Execute(vm.Scopes.First(r => r.Id != vm.SelectedId));
        Assert.Single(vm.Tests);
        vm.DeleteScope();
        Assert.Single(vm.Scopes);
        Assert.Empty(sheet.OnDisk!.Tests);
        Assert.Empty(sheet.OnDisk!.Zeros);
        vm.Undo();
        Assert.Equal(2, vm.Scopes.Count);
        Assert.Single(sheet.OnDisk!.Tests);
        Assert.Single(sheet.OnDisk!.Zeros);
    }

    // ── the Downrange sheet ──────────────────────────────────────────────────────────────────────────────────────

    static int _copies;

    static LoadSession OpenCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("optics-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    [Fact]
    public void Downrange_shows_GMPs_holds_as_clicks_of_the_real_click_on_the_sheet_and_the_card()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("optics-downrange"));
        OpticsStore.Open(store).Change(f =>
        {
            f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Test scope", Rifle = "R", ClickValue = 0.1, ClickUnit = OpticsMath.Mil, Factor = 1.03, SightHeightM = 0.05 });
            f.Scopes.Add(new ScopeRecord { Id = "s2", Name = "No click", ClickUnit = OpticsMath.Moa });
        }, out _);
        using var load = OpenCopy();
        var vm = new DownrangeViewModel
        {
            Store = () => store, CurrentLoad = () => load, RunWork = work => Task.FromResult(work()),
        };
        var said = new List<string>();
        vm.Say = said.Add;
        vm.Open(UnitSet.Metric);
        try
        {
            Assert.True(vm.HasResult, vm.ResultNote);
            Assert.True(vm.HasScopes);
            Assert.Equal(["No scope", "Test scope · R", "No click"], vm.ScopeChoices.Select(c => c.Title));   // by rifle, a scope without one last
            Assert.False(vm.HasClicks);
            var card = vm.Sheet()!;
            Assert.Equal(11, card.Heads.Count);   // no scope: the card as it was
            vm.ChooseScope(vm.ScopeChoices.Single(c => c.Id == "s1"));
            Assert.Equal("s1", SideStore.ReadOne(DownrangeStore.Kind, store.PathOf(DownrangeStore.Name))!.Loads.Single().Scope);
            Assert.True(vm.HasClicks);
            Assert.Equal(vm.Lines.Count, vm.ClickLines.Count);
            Assert.Equal("Clicks of Test scope: 0.1 mil × factor 1.03 = 0.103 mil per click (model estimate)", vm.ScopeText);
            var rows = vm.Result!.Solution.Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                Assert.Equal(Format.Signed(DownrangeViewModel.F(rows[i].ElevationMil / 0.103, 1)), vm.ClickLines[i].Elevation);
                Assert.Equal(Format.Signed(DownrangeViewModel.F(rows[i].WindageMil / 0.103, 1)), vm.ClickLines[i].Windage);
            }
            card = vm.Sheet()!;
            Assert.Equal(13, card.Heads.Count);
            Assert.Equal(["Elev. clicks (mil)", "Wind clicks (mil)"], card.Heads.Skip(11));
            Assert.All(card.Rows, r => Assert.Equal(13, r.Length));
            Assert.Contains(vm.ScopeText, card.Conditions);
            foreach (var paper in new[] { Ogive.Features.Card.CardPaper.A4, Ogive.Features.Card.CardPaper.Letter })
            {
                var (bottoms, height) = DownrangePdf.PageFit(card, paper);
                foreach (var b in bottoms) Assert.True(b <= height - DownrangePdf.FooterRoom + 1e-6, $"{paper}: {b} of {height}");
                var texts = DownrangePdf.PageTexts(card, paper);
                Assert.Contains(texts, t => t.Contains("Elev."));
                Assert.Contains(texts, t => t.Contains(vm.ClickLines[^1].Elevation));
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(DownrangePdf.ToBytes(card, paper), 0, 4));
            }
            // the scope's sight height into the Sight box, one undo step
            Assert.True(vm.CanTakeScopeSight);
            vm.TakeScopeSight();
            Assert.Equal(0.05, vm.Result!.Shot.Conditions.SightHeightM, 12);
            Assert.False(vm.CanTakeScopeSight);
            Assert.Single(said);
            vm.Undo();
            Assert.NotEqual(0.05, vm.Result!.Shot.Conditions.SightHeightM, 12);
            // a scope without a click: a note and no clicks
            vm.ChooseScope(vm.ScopeChoices.Single(c => c.Id == "s2"));
            Assert.Equal(Loc.T("Downrange.ScopeNoClick"), vm.ScopeNote);
            Assert.False(vm.HasClicks);
            // a deleted scope: a note
            OpticsStore.Open(store).Change(f => OpticsStore.Delete(f, "s2"), out _);
            vm.Close();
            vm.Open(UnitSet.Metric);
            Assert.Equal(Loc.T("Downrange.ScopeGone"), vm.ScopeNote);
            Assert.False(vm.HasClicks);
        }
        finally { vm.Close(); }
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void The_optics_words_give_no_advice_in_English_and_every_language_has_them_all()
    {
        var all = Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f)!,
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);
        Assert.Equal(27, all.Count);
        var en = all["en"];
        var mine = en.Keys.Where(k => k.StartsWith("Optics.") || k is "Store.Kind.optics"
            || (k.StartsWith("Downrange.") && (k.Contains("Scope") || k.Contains("Click")))).ToList();
        Assert.True(mine.Count > 130, $"{mine.Count}");
        var advice = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        foreach (var k in mine)
        {
            Assert.DoesNotMatch(advice, en[k]);
            Assert.DoesNotContain("GRT", en[k]);
            Assert.DoesNotContain("CUP", en[k]);
        }
        Assert.Contains("model estimate", en["Downrange.ScopeFactor"]);
        Assert.Contains("model estimate", en["Downrange.ScopePlain"]);
        foreach (var (lang, s) in all)
        {
            foreach (var k in mine)
            {
                Assert.True(s.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{lang}: {k}");
                Assert.DoesNotContain("GRT", v);
            }
            // translated, not copied: only a word that is the same in the language ("factor", "lot", "distance") may match
            var same = mine.Where(k => lang != "en" && s[k] == en[k] && en[k].Length >= 6 && k is not ("Optics.Moa" or "Optics.Mil" or "Optics.ShiftTitle")).ToList();
            Assert.True(same.Count <= 3, $"{lang}: {string.Join(", ", same)}");
        }
    }
}
