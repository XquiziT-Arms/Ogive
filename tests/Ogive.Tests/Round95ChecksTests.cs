using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>Gordon's checks as GMP has them: a charge too small or too high gives no result (blank, never a zero
/// or a pick), the five notes under a valid result in GMP's order, Gordon's input limits on typed values, and a run that
/// does not carry anything over from the powder run before it.</summary>
public sealed class Round95ChecksTests
{
    const string Cm = "000 6.5 CM 144 H4350.grtload";
    const string Shotshell = "100 shotshell 6.5CM Berger 144.grtload";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static XDocument Xml(string name = Cm) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    static XElement Input(XDocument doc, string section, string name) =>
        doc.Descendants(section).Elements("input").Single(e => (string?)e.Attribute("name") == name);

    static double Number(XDocument doc, string section, string name) =>
        double.Parse((string)Input(doc, section, name).Attribute("value")!, Inv);

    static void Set(XDocument doc, string section, string name, double value) =>
        Input(doc, section, name).SetAttributeValue("value", value.ToString("R", Inv));

    static XDocument Scaled(double factor)
    {
        var doc = Xml();
        Set(doc, "propellant", "mc", Number(doc, "propellant", "mc") * factor);
        return doc;
    }

    static Simulation Run(XDocument doc) => Simulation.Run(doc, new Settings());

    static string Copy(XDocument doc, string folder)
    {
        string path = Path.Combine(TestHome.NewFolder(folder), "load.grtload");
        doc.Save(path);
        return path;
    }

    /// <summary>The 6.5 CM load with its charge scaled to the given load ratio (GMP's own test does the same).</summary>
    static Simulation AtLoadRatio(double lv) => Run(Scaled(lv / Run(Xml()).Result.LoadRatio));

    static List<string> Texts(Simulation s) => s.Notices().Select(n => n.Text).ToList();

    // ── a charge too small or too high gives no result

    [Fact]
    public void Half_the_charge_is_too_small_and_gives_no_numbers_with_its_own_reason_first()
    {
        var sim = Run(Scaled(0.5));
        Assert.True(sim.Result.PropellantChargeTooSmall);
        Assert.False(sim.HasNumbers);
        Assert.Equal(-1, sim.Result.PointIdxPmax);
        Assert.Equal(PressureLevel.Unknown, sim.Level);
        Assert.Equal(0, sim.PressureRatio);
        var notes = sim.Notices();
        Assert.Equal(new Notice(true, Loc.T("Sim.ChargeTooSmallNoResult")), notes[0]);
        Assert.DoesNotContain(notes, n => n.Text == Loc.T("Sim.SomeInputsAreMissingOr"));
        Assert.DoesNotContain(notes, n => n.Text == Loc.T("Sim.UnderPartBurnt"));   // Gordon's notes are for a valid result only
    }

    [Fact]
    public void A_load_ratio_of_125_percent_does_not_fit_and_says_only_that()
    {
        var sim = AtLoadRatio(1.25);
        Assert.True(sim.Result.PropellantChargeTooHigh);
        Assert.False(sim.HasNumbers);
        var texts = Texts(sim);
        Assert.Equal(Loc.T("Sim.TheChargeDoesNotFit"), texts[0]);
        Assert.DoesNotContain(Loc.T("Sim.SomeInputsAreMissingOr"), texts);
        Assert.DoesNotContain(Loc.T("Sim.HardlyFits"), texts);
        Assert.DoesNotContain(Loc.T("Sim.ChargeTooSmallNoResult"), texts);
    }

    [Fact]
    public void The_canvas_shows_the_too_small_reason_and_no_numbers()
    {
        var doc = Scaled(0.5);
        var canvas = new CanvasViewModel();
        using var s = LoadSession.Open(Copy(doc, "r95-small"));
        canvas.Attach(s, UnitSet.Metric);
        canvas.Show(Run(doc));
        Assert.False(canvas.HasResult);
        Assert.Equal(Loc.T("Sim.ChargeTooSmallNoResult"), canvas.EmptyText);
    }

    // ── the five notes under a valid result

    [Theory]
    [InlineData(1.02, false, false)]
    [InlineData(1.05, true, false)]
    [InlineData(1.16, true, true)]
    public void Load_ratio_notes_follow_GMPs_103_and_115_percent(double lv, bool compressed, bool hardlyFits)
    {
        var sim = AtLoadRatio(lv);
        Assert.True(sim.HasNumbers);
        var texts = Texts(sim);
        Assert.Equal(compressed, texts.Contains(Loc.T("Sim.CompressedOver103")));
        Assert.Equal(hardlyFits, texts.Contains(Loc.T("Sim.HardlyFits")));
        if (compressed && hardlyFits)
            Assert.True(texts.IndexOf(Loc.T("Sim.CompressedOver103")) < texts.IndexOf(Loc.T("Sim.HardlyFits")));
        Assert.All(sim.Notices().Where(n => n.Text == Loc.T("Sim.CompressedOver103") || n.Text == Loc.T("Sim.HardlyFits")), n => Assert.False(n.Serious));

        // the canvas's fill note says compressed from the same 103 %, not from 100 %
        using var session = LoadSession.Open(Copy(Xml(), "r95-fill"));
        var canvas = new CanvasViewModel();
        canvas.Attach(session, UnitSet.Metric);
        canvas.Show(sim);
        Assert.Equal(compressed, canvas.FillCompressed);
        Assert.Equal(compressed ? Loc.T("Canvas.LoadRatioCompressed103") : Loc.T("Canvas.LoadRatioMeans"), canvas.FillNote);
    }

    [Fact]
    public void The_compressed_line_is_GMPs_103_percent()
    {
        Assert.Equal(1.03, Simulation.CompressedLoadRatio);
        Assert.False(AtLoadRatio(1.025).Result.CompressedCharge);
        Assert.True(AtLoadRatio(1.035).Result.CompressedCharge);
    }

    [Fact]
    public void A_shot_shell_load_is_marked_experimental_without_the_burn_note()
    {
        var sim = Run(Xml(Shotshell));
        Assert.True(sim.Result.ShotShell);
        var texts = Texts(sim);
        Assert.Contains(Loc.T("Sim.ShotShellExperimental"), texts);
        Assert.DoesNotContain(Loc.T("Sim.UnderPartBurnt"), texts);
    }

    [Fact]
    public void The_load_as_shipped_has_none_of_the_new_notes()
    {
        var texts = Texts(Run(Xml()));
        foreach (var key in new[] { "Sim.FrictionBelowZero", "Sim.UnderPartBurnt", "Sim.CompressedOver103", "Sim.HardlyFits", "Sim.ShotShellExperimental", "Sim.ChargeTooSmallNoResult" })
            Assert.DoesNotContain(Loc.T(key), texts);
    }

    /// <summary>GMP's order (its ResultView.Messages): friction with the errors (serious, numbers stay), then the
    /// pressure, the burnout line, under 85 % burnt, compressed, hardly fits, shot shell, then the seating note.</summary>
    [Fact]
    public void The_notes_come_in_GMPs_order_and_weight()
    {
        var sim = Run(Xml());
        var r = sim.Result;
        r.FrictionTooLow = r.PoorBurn = r.CompressedCharge = r.ImpossibleFill = r.ShotShell = r.GuidedSeatingDepthTooSmall = true;
        r.BurnoutInBarrel = false;
        Assert.True(sim.HasNumbers);
        var notes = sim.Notices().Where(n => !n.RepeatsBadge && n.Text != Loc.T("Sim.PeakPressureIsAtOr")).ToList();
        string[] order = ["Sim.FrictionBelowZero", "Sim.ThePowderIsStillBurning", "Sim.UnderPartBurnt", "Sim.CompressedOver103",
            "Sim.HardlyFits", "Sim.ShotShellExperimental", "Sim.TheBulletIsSeatedVery"];
        Assert.Equal(order.Select(k => Loc.T(k)), notes.Select(n => n.Text));
        Assert.Equal(new[] { true, false, false, false, false, false, false }, notes.Select(n => n.Serious));
    }

    [Fact]
    public void The_new_notes_are_in_every_language_and_say_Gordons_not_GRT()
    {
        string[] keys = ["Sim.ChargeTooSmallNoResult", "Sim.FrictionBelowZero", "Sim.UnderPartBurnt", "Sim.CompressedOver103",
            "Sim.HardlyFits", "Sim.ShotShellExperimental", "Canvas.LoadRatioCompressed103", "Fields.TypedRange", "Fields.TypedAtLeast"];
        var folder = Path.Combine(Round76PrivacyTests.Root(), "src", "Ogive", "Lang");
        var files = Directory.GetFiles(folder, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            foreach (var key in keys)
            {
                Assert.True(json.TryGetProperty(key, out var v), $"{Path.GetFileName(file)}: {key}");
                string text = v.GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(text), $"{Path.GetFileName(file)}: {key}");
                Assert.DoesNotContain("GRT", text);
                if (key.StartsWith("Fields.")) Assert.Contains("{1}", text);
            }
        }
    }

    // ── Gordon's input limits on typed values

    static (FieldViewModel Field, LoadSession Session, List<string> Said) Field(FieldDef def, UnitSet units)
    {
        var session = LoadSession.Open(Copy(Xml(), "r95-limits"));
        var said = new List<string>();
        var f = new FieldViewModel(def, session, units) { Refused = said.Add };
        return (f, session, said);
    }

    /// <summary>GMP's own cases (its FieldViewModelTests, GrtInputLimits), typed in the file's units.</summary>
    [Theory]
    [InlineData("xe", "2001", false)]
    [InlineData("xe", "2000", true)]
    [InlineData("twistlen", "-1", false)]
    [InlineData("twistlen", "0", true)]
    [InlineData("Ba", "0.09", false)]
    [InlineData("Ba", "15.1", false)]
    [InlineData("Ba", "0.5", true)]
    [InlineData("k", "1", false)]
    [InlineData("k", "1.6", false)]
    [InlineData("k", "1.23", true)]
    [InlineData("pt", "-21", false)]
    [InlineData("pt", "61", false)]
    [InlineData("pt", "-20", true)]
    public void Typed_values_outside_Gordons_limits_are_refused_and_the_load_keeps_its_own(string name, string typed, bool taken)
    {
        var def = Fields.All.Single(d => d.Name == name && d.Section is "gun" or "propellant");
        var (f, s, said) = Field(def, UnitSet.Metric);
        using var _ = s;
        // the metric unit of the barrel and twist is mm here; the test types in the unit the row shows
        if (def.Quantity != null) Assert.Contains(Format.Label(Format.UnitOf(def, UnitSet.Metric)), new[] { "mm", "°C" });
        double before = s.GetBase(def);
        string text = double.Parse(typed, Inv).ToString(Loc.Culture);
        Assert.Equal(taken, f.Commit(text));
        if (taken) Assert.Empty(said);
        else
        {
            Assert.Equal(before, s.GetBase(def));
            var m = Assert.Single(said);
            Assert.StartsWith(def.Label + ":", m);
        }
    }

    [Fact]
    public void The_refusal_says_the_range_in_the_unit_shown()
    {
        var (f, s, said) = Field(Fields.Temperature, UnitSet.Imperial);
        using var _ = s;
        Assert.False(f.Commit(150.ToString(Loc.Culture)));
        var fahrenheit = Format.UnitOf(Fields.Temperature, UnitSet.Imperial);
        string F(double v) => Format.Number(v, fahrenheit.Decimals) + " " + Format.Label(fahrenheit);
        Assert.Equal(Loc.F("Fields.TypedRange", Fields.Temperature.Label, F(-4), F(140)), said.Single());
        Assert.True(f.Commit(140.ToString(Loc.Culture)));   // the limit itself, through °F and back, is taken
        Assert.Equal(60, s.GetBase(Fields.Temperature), 6);

        var (k, sk, saidK) = Field(Fields.K, UnitSet.Metric);
        using var __ = sk;
        Assert.False(k.Commit("1"));
        Assert.Contains(1.0001.ToString(Loc.Culture), saidK.Single());   // all of k's digits, not "1"

        var (t, st, saidT) = Field(Fields.Twist, UnitSet.Metric);
        using var ___ = st;
        Assert.False(t.Commit("-1"));
        var mm = Format.UnitOf(Fields.Twist, UnitSet.Metric);
        Assert.Equal(Loc.F("Fields.TypedAtLeast", Fields.Twist.Label, Format.Number(0, mm.Decimals) + " " + Format.Label(mm)), saidT.Single());
    }

    [Fact]
    public void A_value_from_a_file_outside_the_limits_is_kept_and_a_step_goes_no_further_out()
    {
        var doc = Xml();
        Set(doc, "propellant", "pt", 70);
        Set(doc, "gun", "xe", 2500);
        using var s = LoadSession.Open(Copy(doc, "r95-file"));
        Assert.Equal(70, s.GetBase(Fields.Temperature), 6);   // opened as it is: no clamp, no refusal
        Assert.Equal(2.5, s.GetBase(Fields.BarrelLength), 6);
        Assert.False(Fields.Temperature.TypedInRange(70));

        var pt = new FieldViewModel(Fields.Temperature, s, UnitSet.Metric);
        pt.Nudge(1);
        Assert.Equal(70, s.GetBase(Fields.Temperature), 6);   // up stays where the file had it
        pt.Nudge(-1);
        Assert.True(s.GetBase(Fields.Temperature) < 70);       // down moves back toward the limits

        var xe = new FieldViewModel(Fields.BarrelLength, s, UnitSet.Metric);
        xe.Nudge(5);
        Assert.Equal(2.5, s.GetBase(Fields.BarrelLength), 6);

        // inside the limits a step stops at the limit
        s.SetBase(Fields.Temperature, 59.9);
        pt.Nudge(10);
        Assert.Equal(60, s.GetBase(Fields.Temperature), 6);
        Assert.Equal(60, pt.Maximum!.Value, 6);
        Assert.Equal(-20, pt.Minimum!.Value, 6);
    }

    /// <summary>Ogive's limits are GMP's FieldCatalog values (base units here: its 2000 mm is 2 m).</summary>
    [Fact]
    public void The_limits_are_GMPs_FieldCatalog()
    {
        var gmp = Grt.App.Fields.FieldCatalog.Groups.SelectMany(g => g.Fields).ToList();
        double? Gmp(string name, bool max)
        {
            var f = gmp.Single(x => x.Name == name && x.Section is "gun" or "propellant");
            return max ? f.Max : f.Min;
        }

        Assert.Equal(Gmp("xe", true) / 1000, Fields.BarrelLength.TypedMax);
        Assert.Equal(Gmp("twistlen", false), Fields.Twist.TypedMin);
        Assert.Equal(Gmp("Ba", false), Fields.Ba.TypedMin);
        Assert.Equal(Gmp("Ba", true), Fields.Ba.TypedMax);
        Assert.Equal(Gmp("k", false), Fields.K.TypedMin);
        Assert.Equal(Gmp("k", true), Fields.K.TypedMax);
        Assert.Equal(Gmp("pt", false), Fields.Temperature.TypedMin);
        Assert.Equal(Gmp("pt", true), Fields.Temperature.TypedMax);
    }

    // ── a light-charge ladder: blank steps, never a zero or a pick

    [Fact]
    public void A_light_charge_ladder_has_blank_steps_that_are_never_plotted_or_picked()
    {
        var xml = Xml();
        double charge = GrtLoad.Parse(xml).P.mc;   // kg
        var charges = new[] { 0.4, 0.45, 0.5, 0.7, 0.85, 1.0 }.Select(f => charge * f).ToList();
        var sweep = LadderSweep.Run(xml, new Settings(), charges, TestContext.Current.CancellationToken);
        Assert.Contains(sweep.Points, p => !p.Valid);
        Assert.Contains(sweep.Points, p => p.Valid);
        Assert.All(sweep.Points.Where(p => p.Sim.Result.PropellantChargeTooSmall), p => Assert.False(p.Valid));
        Assert.All(sweep.Points.Where(p => p.Valid), p => Assert.True(p.VelocityMs > 0 && p.PressureBar > 0));

        // the page: the light steps read "–", the chart draws only the steps with numbers, a step without is never picked
        using var session = LoadSession.Open(Copy(Xml(), "r95-ladder"));
        var ladder = new LadderViewModel { Post = a => a() };
        ladder.Attach(session, UnitSet.Metric);
        var unit = Format.ChargeUnit(UnitSet.Metric);
        ladder.From.Commit(Format.Number(unit.FromBase(charge * 0.4), 3));
        ladder.To.Commit(Format.Number(unit.FromBase(charge), 3));
        ladder.RefreshNow();
        Assert.NotNull(ladder.Sweep);
        var blank = ladder.Rows.Where(r => !r.Valid).ToList();
        Assert.NotEmpty(blank);
        Assert.All(blank, r => Assert.Equal("–", r.Velocity));
        Assert.All(blank, r => Assert.Equal("–", r.Pressure));
        Assert.All(ladder.Chart.Points.Where(p => p.Valid), p => Assert.True(p.Velocity > 0 && p.Pressure > 0));
        Assert.Equal(ladder.Rows.Count(r => !r.Valid), ladder.Chart.Points.Count(p => !p.Valid));
        ladder.Select(blank[0].Index);
        Assert.False(ladder.HasSelection);
        Assert.False(ladder.ApplySelected());
    }

    // ── zb: a run does not carry anything over from the run before

    /// <summary>GMP starts the burn-up point zb from 0 on each run. Ogive runs GMP's Interior.Run itself, so a load
    /// run with one powder and then another gives, to the bit, what a fresh run with the second powder gives.</summary>
    [Fact]
    public void A_load_run_with_two_powders_in_turn_equals_GMPs_fresh_run()
    {
        var rl16 = Xml("003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload");
        var h4831 = Xml("006 Brux-01 284 Shehane 180 H4831sc-Lapua 8.5T.grtload");
        var swapped = new XDocument(rl16);
        swapped.Descendants("propellant").First().ReplaceWith(new XElement(h4831.Descendants("propellant").First()));
        Assert.NotEqual((string?)Input(rl16, "propellant", "pname").Attribute("value"), (string?)Input(swapped, "propellant", "pname").Attribute("value"));

        var settings = new Settings();
        foreach (var (first, second) in new[] { (rl16, swapped), (swapped, rl16) })
        {
            var a = Simulation.Run(first, settings);
            var b = Simulation.Run(second, settings);
            Assert.True(a.HasNumbers && b.HasNumbers);
            Assert.Equal("", RunBits.Difference(Interior.Run(new XDocument(second), settings), b.Result));
            Assert.Equal("", RunBits.Difference(Interior.Run(new XDocument(first), settings), Simulation.Run(first, settings).Result));
        }
    }
}
