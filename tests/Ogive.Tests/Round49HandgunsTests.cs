using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using TestSupport;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Handguns;
using Xunit;
using H = Ogive.Core.Store.Handguns;

namespace Ogive.Tests;

/// <summary>The Handguns sheet. The power factor is GMP's own IPSC factor arithmetic (its engine's
/// Solver.Summarize) to the last bit, on the speed the user measured; the speed at the coldest temperature is the measured
/// speed moved by the change GMP's calculator's powder-temperature step gives, to the last bit, in both models; the threshold
/// is only the user's; crimps, guns, plunk tests and feed notes are kept in handguns.json (one undo step each), a revolver's
/// cylinder gap is a note only, and the load is never changed.</summary>
[Collection("Language")]
public class Round49HandgunsTests
{
    static int _copies;

    static LoadSession OpenCopy(string? example = null)
    {
        string path = Path.Combine(TestHome.NewFolder("handguns-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example ?? GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    static Settings Bnp1()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("handguns-bnp1"), "bnp1-powders.json"));
        return new Settings { Model = InteriorModel.Bnp1, Bnp1Powder = store.Resolve, Bnp1HeatLoss = 1, Bnp1Covolume = true };
    }

    static void Bits(double expected, double actual) =>
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));

    // ── GMP first: the power factor and the speed in the cold are GMP's own ─────────────────────────────────────

    [Fact]
    public void The_power_factor_is_GMPs_IPSC_factor_to_the_last_bit()
    {
        string solver = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.Engine", "Solver.cs"));
        Assert.Contains("double grains = W.mp / Units.Grain, fps = R.MuzzleVelocity / Units.Foot;", solver);
        Assert.Contains("R.IPSCFaktor = grains * fps / 1000;", solver);
        int ran = 0;
        foreach (var name in GmpLoads.Examples)
            foreach (var s in new[] { new Settings(), Bnp1() })
            {
                var snapshot = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
                var run = Simulation.Run(snapshot, s);
                if (!RangeRun.Valid(run)) continue;
                double mass = Core.Downrange.MassKg(snapshot);
                Bits(Grt.Engine.GrtLoad.Parse(snapshot).Item1.mp, mass);
                Bits(run.Result.IPSCFaktor, PowerFactor.Of(mass, run.Result.MuzzleVelocity));
                ran++;
            }
        Assert.True(ran >= GmpLoads.Examples.Count(), $"{ran} runs");
        // grains × ft/s ÷ 1000: 165 gr at 1000 ft/s is 165
        Assert.Equal(165, PowerFactor.Of(165 * Grt.Engine.Units.Grain, 1000 * Grt.Engine.Units.Foot), 9);
    }

    public static IEnumerable<TheoryDataRow<string, bool>> ColdCases()
    {
        foreach (var name in GmpLoads.Examples)
            foreach (bool bnp1 in new[] { false, true })
                yield return new(name, bnp1);
    }

    /// <summary>Measured at the load's own temperature: the change is GMP's PowderTempDelta(cold) itself; measured at another
    /// temperature: the difference of GMP's own speeds at the two temperatures. Bit for bit, both models, and the no-result,
    /// same-temperature and no-change cases as GMP's calculator has them.</summary>
    [Theory, MemberData(nameof(ColdCases))]
    public void The_speed_in_the_cold_is_GMPs_calculator_step_to_the_last_bit(string name, bool bnp1)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name));
        var s = bnp1 ? Bnp1() : new Settings();
        var snapshot = doc.Snapshot();
        var gmp = GmpCalculator.Open(doc, s);
        var raw = GmpCalculator.Open(doc, s, rawSpeed: true);
        double pt = gmp.LoadPtC, cold = pt - 31.5, at = pt + 6.25;
        const double measured = 330.0;

        // measured at the load's own temperature (the box left empty)
        var own = PowerFactor.Cold(snapshot, s, measured, null, cold);
        Bits(pt, own.MeasuredAtC);
        Bits(pt, own.OwnTempC);
        double? delta = gmp.SimMs == null ? null : gmp.Delta(cold);
        if (delta is not { } d)
        {
            Assert.Equal(RangeOutcome.NoResult, own.Outcome);
            Assert.Null(own.VelocityMs);
        }
        else
        {
            Bits(d, own.Change!.Value);
            Bits(measured + d, own.VelocityMs!.Value);
            Bits(gmp.SimMs!.Value, own.ModelAtMeasuredMs!.Value);
            Bits(raw.Delta(cold)!.Value, own.ModelAtColdMs!.Value);
            Assert.Equal(d == 0 ? RangeOutcome.NoChange : RangeOutcome.Ran, own.Outcome);
        }

        // measured at another temperature
        var other = PowerFactor.Cold(snapshot, s, measured, at, cold);
        double? vCold = gmp.SimMs == null ? null : raw.Delta(cold), vAt = gmp.SimMs == null ? null : raw.Delta(at);
        if (vCold is not { } c || vAt is not { } m) Assert.Equal(RangeOutcome.NoResult, other.Outcome);
        else
        {
            Bits(c - m, other.Change!.Value);
            Bits(measured + (c - m), other.VelocityMs!.Value);
        }

        // measured at the coldest temperature itself: GMP runs nothing, the speed is the one measured
        var same = PowerFactor.Cold(snapshot, s, measured, cold, cold);
        if (same.Outcome != RangeOutcome.NoResult)
        {
            Assert.Equal(RangeOutcome.SameTemperature, same.Outcome);
            Assert.Equal(measured, same.VelocityMs);
        }
        else Assert.Null(vCold);
        if (!bnp1) Assert.Equal(RangeOutcome.Ran, own.Outcome);   // the examples run in GMP's own model
        Assert.Equal(snapshot.ToString(), doc.Snapshot().ToString());   // the load is never changed
    }

    [Fact]
    public void The_margin_is_the_users_threshold_only()
    {
        Assert.Equal(170.4 - 165, PowerFactor.Margin(170.4, 165));
        Assert.True(PowerFactor.Margin(120, 125) < 0);
        Assert.False(PowerFactor.ThresholdOk(0));
        Assert.False(PowerFactor.ThresholdOk(double.NaN));
        Assert.False(PowerFactor.ThresholdOk(PowerFactor.MaxThreshold * 2));
        Assert.True(PowerFactor.ThresholdOk(165));
        Assert.False(PowerFactor.VelocityOk(-1));
        // no match's rules are in Ogive: no division, class or minimum is named anywhere in its code or words
        string core = File.ReadAllText(Path.Combine(SourceRoot(), "Core", "PowerFactor.cs")) + File.ReadAllText(Path.Combine(SourceRoot(), "Core", "Store", "Handguns.cs"));
        foreach (var rule in new[] { "IPSC", "USPSA", "IDPA", "Major", "Minor", "125", "165" })
            Assert.DoesNotContain(rule, core.Replace("IPSC factor", "").Replace("IPSCFaktor", ""));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly HandgunsViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(LoadSession? load, UnitSet? units = null, SideStore? store = null)
        {
            Loc.Use("en");
            Load = load;
            Store = store ?? new SideStore(TestHome.NewFolder("handguns-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Today = () => new DateOnly(2026, 12, 6);
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public HandgunFile? OnDisk => File.Exists(Store.PathOf(H.Name)) ? SideStore.ReadOne(H.Kind, Store.PathOf(H.Name)) : null;
        public LoadHandgun? Stored => OnDisk is { } f && Load != null && LoadLinks.For(Load) is { } link ? H.LoadOf(f, link) : null;
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    [Fact]
    public void A_typed_velocity_and_threshold_give_the_power_factor_in_one_undo_step_and_the_load_is_never_changed()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        Assert.True(vm.HasLoad);
        Assert.Equal(Loc.T("Handguns.NoVelocity"), vm.PfText);
        Assert.Null(sheet.Stored);   // nothing is written until a box is changed
        Assert.Equal("ft/s", vm.Velocity.Unit);
        Assert.StartsWith("Bullet weight in the load: ", vm.WeightText);
        vm.Velocity.Text = "1050";
        vm.Threshold.Text = "165";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var kept = sheet.Stored!;
        Assert.Equal(1050 * Grt.Engine.Units.Foot, kept.VelocityMs!.Value, 12);
        Assert.Equal(165, kept.Threshold);
        double mass = Core.Downrange.MassKg(sheet.Load.Doc.Snapshot());
        Assert.Equal(PowerFactor.Of(mass, kept.VelocityMs.Value), vm.Pf);
        Assert.Equal(Loc.F("Handguns.PfLine", Format.Number(vm.Pf!.Value, 0)), vm.PfText);
        double m = vm.Pf.Value - 165;   // The exact factor against the exact threshold
        string by = Format.Number(Math.Abs(m), Math.Round(Math.Abs(m), 1, MidpointRounding.AwayFromZero) > 0 ? 1 : 2);
        Assert.Equal(m > 0 ? Loc.F("Handguns.Above", by, "165") : Loc.F("Handguns.Below", by, "165"), vm.MarginText);
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        vm.SetUnits(UnitSet.Metric);
        Assert.Equal("m/s", vm.Velocity.Unit);
        Assert.Equal(vm.Velocity.Show(kept.VelocityMs.Value), vm.Velocity.Text);
        Assert.Equal("320.0", vm.Velocity.Text);   // 1050 ft/s in m/s, one decimal
        Assert.True(vm.CanUndo);
        vm.Undo();   // both boxes were one step
        Assert.Equal("", vm.Velocity.Text);
        Assert.Equal("", vm.Threshold.Text);
        Assert.Null(vm.Pf);
        vm.Redo();
        Assert.Equal(165, sheet.Stored!.Threshold);
        // a box emptied takes the value away
        vm.Threshold.Text = "";
        Assert.True(vm.Commit());
        Assert.Null(sheet.Stored!.Threshold);
        Assert.False(vm.HasMargin);
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
    }

    [Fact]
    public void The_coldest_temperature_shows_the_model_estimate_GMPs_engine_gives()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.Velocity.Text = "850";
        vm.Threshold.Text = "300";
        Assert.True(vm.Commit());
        Assert.False(vm.HasCold);
        Assert.Equal(Loc.T("Handguns.NoCold"), vm.ColdNote);
        Assert.NotEqual("", vm.MeasuredAt.Placeholder);   // the load's own powder temperature
        vm.Cold.Text = "-15";
        Assert.True(vm.Commit());
        Assert.True(vm.HasCold);
        var snapshot = sheet.Load!.Doc.Snapshot();
        var direct = PowerFactor.Cold(snapshot, sheet.Load.Settings, 850, null, -15);
        Assert.Equal(direct, vm.Estimate);
        Assert.Equal(RangeOutcome.Ran, direct.Outcome);
        Assert.True(direct.VelocityMs < 850, "colder is slower for the examples' standard coefficients");
        double coldPf = PowerFactor.Of(Core.Downrange.MassKg(snapshot), direct.VelocityMs!.Value);
        Assert.Contains(Format.Number(coldPf, 0), vm.ColdText);
        Assert.StartsWith("At -15.0 °C: ", vm.ColdText.Replace('−', '-'));
        Assert.Contains("−", vm.ColdNote);   // the change, with a real minus sign
        Assert.NotEqual("", vm.ColdMarginText);
        // measured at another temperature: the change between the two
        vm.MeasuredAt.Text = "5";
        Assert.True(vm.Commit());
        Assert.Equal(PowerFactor.Cold(snapshot, sheet.Load.Settings, 850, 5, -15), vm.Estimate);
        vm.MeasuredAt.Text = "-15";
        Assert.True(vm.Commit());
        Assert.Equal(RangeOutcome.SameTemperature, vm.Estimate!.Outcome);
        Assert.Equal(Loc.T("Handguns.ColdSame"), vm.ColdNote);
        Assert.Equal(snapshot.ToString(), sheet.Load.Doc.Snapshot().ToString());
    }

    [Fact]
    public void A_box_that_does_not_read_keeps_the_sheet_open_and_is_not_written()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.Velocity.Text = "fast";
        Assert.True(vm.Velocity.Bad);
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Null(sheet.Stored);
        vm.Velocity.Text = "-3";
        Assert.True(vm.Velocity.Bad);
        vm.Velocity.Text = "400";
        vm.Cold.Text = "-400";   // colder than any powder
        Assert.True(vm.Cold.Bad);
        Assert.False(vm.Commit());
        vm.Cold.Text = "";
        Assert.True(vm.Commit());
        Assert.Equal(400, sheet.Stored!.VelocityMs);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void An_unsaved_load_keeps_its_inputs_in_memory_only_and_has_no_crimp_log()
    {
        using var sheet = new Sheet(LoadSession.New());
        var vm = sheet.Vm;
        Assert.Equal(Loc.T("Handguns.NotSaved"), vm.LoadNote);
        Assert.Equal(Loc.T("Handguns.Unsaved"), vm.LoadTitle);
        vm.Velocity.Text = "350";
        Assert.True(vm.Commit());
        Assert.Equal("350.0", vm.Velocity.Text);
        Assert.Equal("350.0", vm.Velocity.Stored);
        Assert.False(File.Exists(sheet.Store.PathOf(H.Name)));
        Assert.False(vm.CanUndo);
        Assert.False(vm.CanLog);
        vm.AddCrimp();
        Assert.False(File.Exists(sheet.Store.PathOf(H.Name)));
    }

    [Fact]
    public void With_no_load_the_sheet_says_so_and_the_guns_still_work()
    {
        using var sheet = new Sheet(null);
        var vm = sheet.Vm;
        Assert.False(vm.HasLoad);
        Assert.Equal(Loc.T("Handguns.NoLoad"), vm.LoadNote);
        vm.Velocity.Text = "300";
        Assert.True(vm.Commit());
        Assert.Equal(vm.Velocity.Stored, vm.Velocity.Text);
        Assert.True(vm.NoGuns);
        vm.NewGun();
        Assert.True(vm.HasSelected);
        Assert.Single(vm.Guns);
        Assert.Equal(Loc.T("Handguns.NewGunName"), vm.GunName);
        vm.AddCheck();   // no load: the entry has no load name
        Assert.Equal("", sheet.OnDisk!.Guns[0].Checks.Single().Load);
    }

    [Fact]
    public void A_revolver_keeps_its_cylinder_gap_as_a_note_and_a_pistol_has_none()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewGun();
        Assert.False(vm.IsRevolver);
        vm.GunName = "Six-gun";
        vm.ChooseKindCommand.Execute(vm.Kinds.Single(k => k.Id == H.Revolver));   // writes the typed name first
        Assert.True(vm.IsRevolver);
        vm.Barrel.Text = "6";
        vm.Gap.Text = "0.006";
        Assert.True(vm.Commit());
        var g = sheet.OnDisk!.Guns.Single();
        Assert.Equal(("Six-gun", H.Revolver), (g.Name, g.Kind));
        Assert.Equal(6 * 0.0254, g.BarrelM!.Value, 12);
        Assert.Equal(0.006 * 0.0254, g.GapM!.Value, 12);
        Assert.Contains("no gas-loss model of its own", Loc.T("Handguns.GapNote"));
        // the engine is not told about the gap or the gun's barrel: the load stays as it is, the barrel is compared in a note
        double loadBarrel = sheet.Load!.GetBase(Fields.BarrelLength);
        Assert.Equal(Loc.F("Handguns.BarrelDiffers", Format.In(loadBarrel, UnitCatalog.Inch, 2) + " in", "6.00 in"), vm.BarrelNote);
        Assert.Single(vm.Guns);
        Assert.Equal("Six-gun", vm.Guns[0].Title);
        Assert.Contains("Revolver", vm.Guns[0].Detail);
        vm.Gap.Text = "1";   // an inch: wider than any gap kept
        Assert.True(vm.Gap.Bad);
        Assert.False(vm.Commit());
        vm.Gap.Text = "0.006";
        vm.ChooseKindCommand.Execute(vm.Kinds.Single(k => k.Id == H.Pistol));
        Assert.Null(sheet.OnDisk!.Guns.Single().GapM);
        Assert.False(vm.IsRevolver);
        vm.Undo();
        Assert.Equal(0.006 * 0.0254, sheet.OnDisk!.Guns.Single().GapM!.Value, 12);
    }

    [Fact]
    public void A_deleted_gun_comes_back_with_undo_and_the_list_follows_the_choice()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.NewGun();
        vm.GunName = "First";
        vm.NewGun();   // writes the first's name, then chooses the new one
        vm.GunName = "Second";
        Assert.True(vm.Commit());
        Assert.Equal(new[] { "First", "Second" }, vm.Guns.Select(r => r.Title));
        Assert.True(vm.Guns[1].On);
        vm.SelectCommand.Execute(vm.Guns[0]);
        Assert.Equal("First", vm.GunName);
        vm.DeleteGun();
        Assert.Contains(Loc.T("Handguns.Deleted"), sheet.Said);
        Assert.Equal(new[] { "Second" }, vm.Guns.Select(r => r.Title));
        Assert.Equal("Second", vm.GunName);
        vm.Undo();
        Assert.Equal(new[] { "First", "Second" }, vm.Guns.Select(r => r.Title));
    }

    [Fact]
    public void Crimps_are_logged_for_the_saved_load_newest_first_and_a_bad_date_is_not_taken()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.CanLog);
        Assert.False(vm.HasCrimps);
        Assert.Equal(EntryDates.Show("2026-12-06", Loc.Culture), vm.NewCrimpDate);
        vm.PickCrimpType(H.Roll);
        vm.NewDiameter = "9.55";
        vm.NewCrimpNote = "  into the cannelure ";
        vm.NewCrimpDate = EntryDates.Show("2026-11-01", Loc.Culture);
        vm.AddCrimp();
        vm.PickCrimpType(H.Taper);
        vm.NewCrimpDate = EntryDates.Show("2026-12-01", Loc.Culture);
        vm.AddCrimp();
        Assert.Equal(2, vm.Crimps.Count);
        Assert.Equal(new[] { "Taper", "Roll" }, vm.Crimps.Select(c => c.Type));   // newest first
        Assert.Equal("9.55 mm", vm.Crimps[1].Detail);
        Assert.Equal("into the cannelure", vm.Crimps[1].Note);
        var kept = sheet.Stored!.Crimps;
        Assert.Equal(0.00955, kept.Single(c => c.Type == H.Roll).DiameterM!.Value, 12);
        Assert.Null(kept.Single(c => c.Type == H.Taper).DiameterM);
        vm.NewCrimpDate = "soon";
        Assert.True(vm.NewCrimpDateBad);
        vm.AddCrimp();
        Assert.Equal(2, sheet.Stored!.Crimps.Count);
        Assert.Contains(sheet.Said, s => s.StartsWith("The date was not read."));
        vm.NewCrimpDate = EntryDates.Show("2026-12-02", Loc.Culture);
        vm.NewDiameter = "80";   // 80 mm: no case mouth
        Assert.True(vm.NewDiameterBad);
        vm.AddCrimp();
        Assert.Equal(2, sheet.Stored!.Crimps.Count);
        vm.DeleteCrimp(vm.Crimps[0]);
        Assert.Equal(new[] { "Roll" }, vm.Crimps.Select(c => c.Type));
        vm.Undo();
        Assert.Equal(2, vm.Crimps.Count);
    }

    [Fact]
    public void A_plunk_test_and_a_feed_note_are_kept_with_the_gun_and_the_open_loads_name()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        vm.NewGun();
        vm.PickCheckKind(H.Plunk);
        vm.PickCheckResult(H.Failed);
        vm.NewCheckNote = "Chamber 3 tight";
        vm.AddCheck();
        vm.PickCheckKind(H.Feed);
        vm.PickCheckResult("");
        vm.NewCheckNote = "Feeds from all magazines";
        vm.AddCheck();
        Assert.Equal(2, vm.Checks.Count);
        var plunk = vm.Checks.Single(c => c.Kind == "Plunk test");
        Assert.True(plunk.Failed);
        Assert.Equal("Failed", plunk.Result);
        Assert.Equal(Path.GetFileNameWithoutExtension(sheet.Load!.Path!), plunk.Load);
        var feed = vm.Checks.Single(c => c.Kind == "Feed note");
        Assert.False(feed.HasResult);
        Assert.Equal("", vm.NewCheckNote);
        var g = sheet.OnDisk!.Guns.Single();
        Assert.Equal(2, g.Checks.Count);
        vm.DeleteCheck(plunk);
        Assert.Single(sheet.OnDisk!.Guns.Single().Checks);
        Assert.False(vm.HasDraft);
    }

    [Fact]
    public void The_shell_opens_the_sheet_from_the_search_box_and_escape_closes_it()
    {
        using var shell = TestHome.Shell();
        var folder = new SideStore(TestHome.NewFolder("handguns-shell"));
        shell.Handguns.Store = () => folder;
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var actions = typeof(Ogive.Features.Shell.ShellViewModel).GetMethod("Actions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var items = ((IEnumerable<Ogive.Features.Palette.PaletteItem>)actions.Invoke(shell, null)!).ToList();
        Assert.Contains(items, i => i.Title == Loc.T("Handguns.Title"));
        shell.OpenHandguns();
        Assert.True(shell.Handguns.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.SheetHoldsLoad);
        shell.Handguns.Velocity.Text = "fast";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.True(shell.Handguns.IsOpen);   // a box that does not read keeps it open
        shell.Handguns.Velocity.Text = "";
        Assert.True(shell.Escape());
        Assert.False(shell.Handguns.IsOpen);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_handguns_words_give_no_advice_name_no_rules_and_say_model_estimate_in_every_language()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var mine = en.Where(e => e.Key.StartsWith("Handguns.")).ToList();
        Assert.True(mine.Count > 80);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.DoesNotContain("Major", v);
            Assert.DoesNotContain("Minor", v);
            if (k != "Handguns.ModelEstimate") Assert.DoesNotContain("model estimate", v, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("not load data", en["Handguns.NotAdvice"]);
        Assert.Contains("No match rules", en["Handguns.Intro"]);
        // the keys sit together as one block, after the files before this round (later rounds append their own blocks after it)
        var keys = en.Keys.ToList();
        int first = keys.FindIndex(k => k.StartsWith("Handguns."));
        var block = keys.Skip(first).TakeWhile(k => k.StartsWith("Handguns.") || k == "Store.Kind.handguns").ToList();
        Assert.True(block.Count > 80);
        Assert.All(keys.Skip(first + block.Count), k => Assert.False(k.StartsWith("Handguns.") || k == "Store.Kind.handguns", k));
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, v) in t.Where(e => e.Key.StartsWith("Handguns.")))
            {
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                if (en[k].Contains("GMP")) Assert.True(v.Contains("GMP"), $"{Path.GetFileName(file)} {k}: GMP");
            }
            Assert.Equal(t["Downrange.ModelEstimate"], t["Handguns.ModelEstimate"]);
            Assert.True(t.ContainsKey("Store.Kind.handguns"), file);
            if (!file.EndsWith("en.json")) Assert.NotEqual(en["Handguns.Intro"], t["Handguns.Intro"]);
        }
    }

    static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive"));

    static string SourceLang() => Path.Combine(SourceRoot(), "Lang");

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
