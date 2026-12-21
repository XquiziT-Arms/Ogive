using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Typo;
using Xunit;

namespace Ogive.Tests;

/// <summary>The typo check. A slipped decimal point, inches for millimetres, grains for grams or
/// grains of water for cm³ is found and says what the value would be; the usual values are the cartridge's database row
/// (else GMP's copy of it in the load) put through GMP's own database code; the case fill is GMP's load ratio and a
/// charge's slip is GMP's engine run at that charge; the magazine and the lands come from the Bullets sheet and the barrel
/// log; the pressure is held against the cartridge's maximum. The check never changes the load, never blocks a run, and a
/// "checked, it's right" mark holds until the value changes. Its words never give load advice and never say CUP.</summary>
[Collection("Language")]
public class Round37TypoTests
{
    static int _copies;

    static string CopyOf(string example = "")
    {
        string path = Path.Combine(TestHome.NewFolder("typo-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0]), path);
        return path;
    }

    /// <summary>An example load, edited by <paramref name="edit"/> as the canvas writes a value.</summary>
    static XDocument Edited(Action<LoadDocument> edit, string example = "")
    {
        var doc = new LoadDocument(GrtLoadFile.Open(GmpLoads.Path_(example.Length > 0 ? example : GmpLoads.Examples[0])).Snapshot());
        edit(doc);
        return doc.Snapshot();
    }

    static double Get(string example, FieldDef f) => LoadEdit.GetBase(GrtLoadFile.Open(GmpLoads.Path_(example)), f);

    static IReadOnlyList<TypoFlag> Check(XDocument load, TypoContext? ctx = null, bool run = true) =>
        TypoCheck.Run(load, run ? Simulation.Run(load, new Settings()) : null, ctx ?? new TypoContext(Settings: new Settings()));

    static void Near(double expected, double actual, double share = 1e-9) => Assert.InRange(actual, expected * (1 - share), expected * (1 + share));

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void GMPs_example_loads_have_no_flags(string example)
    {
        var load = GrtLoadFile.Open(GmpLoads.Path_(example)).Snapshot();
        Assert.Empty(Check(load));
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void A_slipped_decimal_point_in_the_case_length_is_found_and_says_what_it_would_be(string example)
    {
        double len = Get(example, Fields.CaseLength);
        var flags = Check(Edited(d => LoadEdit.SetBase(d, Fields.CaseLength, len / 10), example), run: false);
        var f = Assert.Single(flags);
        Assert.Equal(TypoKinds.Decimal, f.Kind);
        Assert.Same(Fields.CaseLength, f.Field);
        Near(len, f.Meant!.Value, 1e-6);
        Assert.True(f.IsSlip);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Inches_typed_into_millimetres_are_found(string example)
    {
        double oal = Get(example, Fields.Oal);
        // the length in inches, typed where millimetres go
        var flags = Check(Edited(d => LoadEdit.SetBase(d, Fields.Oal, oal / TypoCheck.InchFactor), example), run: false);
        var f = Assert.Single(flags);
        Assert.Equal(TypoKinds.Inch, f.Kind);
        Assert.Same(Fields.Oal, f.Field);
        Near(oal, f.Meant!.Value, 1e-6);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Grains_of_water_typed_into_cubic_centimetres_are_found(string example)
    {
        double v = Get(example, Fields.CaseVolume);
        var flags = Check(Edited(d => LoadEdit.SetBase(d, Fields.CaseVolume, v * TypoCheck.WaterFactor), example), run: false);
        var f = Assert.Single(flags);
        Assert.Equal(TypoKinds.Water, f.Kind);
        Near(v, f.Meant!.Value, 1e-6);
    }

    [Fact]
    public void The_factors_are_GMPs_own_unit_factors()
    {
        Assert.Equal(UnitCatalog.Inch.Factor / UnitCatalog.Millimetre.Factor, TypoCheck.InchFactor);
        Assert.Equal(UnitCatalog.Gram.Factor / UnitCatalog.Grain.Factor, TypoCheck.GrainFactor);
        Assert.Equal(UnitCatalog.CubicCentimetre.Factor / UnitCatalog.GrainH2O.Factor, TypoCheck.WaterFactor);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void A_charge_in_grains_typed_as_grams_is_found_and_its_fill_is_GMPs_load_ratio(string example)
    {
        double kg = Get(example, Fields.Charge);
        var load = Edited(d => LoadEdit.SetBase(d, Fields.Charge, kg * TypoCheck.GrainFactor), example);
        var sim = Simulation.Run(load, new Settings());
        Assert.True(sim.Result.PropellantChargeTooHigh);
        var f = Assert.Single(TypoCheck.Run(load, sim, new TypoContext(Settings: new Settings())));
        Assert.Equal(TypoKinds.Grain, f.Kind);
        Assert.Same(Fields.Charge, f.Field);
        Near(kg, f.Meant!.Value, 1e-9);
        // parity: the fill shown is GMP's own load ratio, at the charge typed and at the charge it would be
        Assert.Equal(sim.Result.LoadRatio, f.Fill);
        Assert.Equal(Simulation.RunAt(load, new Settings(), f.Meant.Value).Result.LoadRatio, f.MeantFill);
    }

    [Fact]
    public void A_charge_ten_times_over_reads_as_a_decimal_point()
    {
        double kg = Get(GmpLoads.Examples[0], Fields.Charge);
        var f = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.Charge, kg * 10))));
        Assert.Equal(TypoKinds.Decimal, f.Kind);
        Near(kg, f.Meant!.Value, 1e-9);
    }

    [Fact]
    public void A_charge_that_cant_fit_and_one_far_too_small_are_flagged_without_a_reading()
    {
        double kg = Get(GmpLoads.Examples[0], Fields.Charge);
        var fit = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.Charge, kg * 100))));
        Assert.Equal(TypoKinds.Fit, fit.Kind);
        Assert.Null(fit.Meant);
        var low = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.Charge, kg / 100))));
        Assert.Equal(TypoKinds.Low, low.Kind);
        Assert.True(low.Fill < TypoCheck.LowFill);
    }

    [Fact]
    public void A_pressure_limit_above_the_cartridges_maximum_is_flagged()
    {
        double limit = Get(GmpLoads.Examples[0], Fields.MaxPressure);
        var f = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.MaxPressure, limit * 1.2)), run: false));
        Assert.Equal(TypoKinds.Limit, f.Kind);
        Assert.Same(Fields.MaxPressure, f.Field);
        Assert.Null(f.Meant);
        var slip = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.MaxPressure, limit * 10)), run: false));
        Assert.Equal(TypoKinds.Decimal, slip.Kind);
    }

    [Fact]
    public void The_model_estimates_peak_above_the_cartridges_maximum_is_flagged_on_the_charge()
    {
        // the database's maximum (here GMP's copy of the row in the load) set below this load's peak
        var plain = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        double peak = Simulation.Run(plain, new Settings()).Result.MaxPressure;
        var load = Edited(d => d.SetVar("caliberfile", "Pmax", (peak * 0.9).ToString("R", CultureInfo.InvariantCulture)));
        var sim = Simulation.Run(load, new Settings());
        var flags = TypoCheck.Run(load, sim, new TypoContext(Settings: new Settings()));
        var p = Assert.Single(flags, f => f.Kind == TypoKinds.Pressure);
        Assert.Same(Fields.Charge, p.Field);
        Assert.Equal(sim.Result.MaxPressure, p.Value);
        Near(peak * 0.9, p.Reference!.Value, 1e-9);
    }

    [Fact]
    public void The_database_row_comes_first_and_holds_the_bullet_too()
    {
        string example = GmpLoads.Examples[0];
        var doc = GrtLoadFile.Open(GmpLoads.Path_(example));
        var cols = DbEntry.Columns["caliber"];
        // the cartridge's row: GMP's copy in the load, with a case length 20 % longer, so the row is seen to be the one used
        // (a row GMP lists: not deleted, not hidden, not a cached user file)
        var row = cols.Where(c => c is not ("geloescht" or "mode")).Select(c => (c, v: doc.GetVar("caliberfile", c) ?? "")).Append((c: "geloescht", v: "0")).ToList();
        int at = row.FindIndex(r => r.c == "L3");
        double l3 = double.Parse(row[at].v, CultureInfo.InvariantCulture);
        row[at] = ("L3", (l3 * 1.2).ToString("R", CultureInfo.InvariantCulture));
        string maker = doc.Get("projectile", "mname") ?? "", name = doc.Get("projectile", "pname") ?? "";
        double grains = LoadEdit.GetBase(doc, Fields.BulletWeight) / UnitCatalog.Grain.Factor;
        var bullet = new List<(string, string)>
        {
            ("mname", maker), ("pname", name), ("caliber", doc.Get("caliber", "CaliberName") ?? ""), ("geloescht", "0"),
            ("gmass", (grains * 1.5).ToString("R", CultureInfo.InvariantCulture)),
            ("gdia", (LoadEdit.GetBase(doc, Fields.BulletDiameter) * 1000).ToString("R", CultureInfo.InvariantCulture)),
            ("glen", (LoadEdit.GetBase(doc, Fields.BulletLength) * 1000).ToString("R", CultureInfo.InvariantCulture)),
        };
        var folder = TestHome.NewFolder("typo-db");
        UserDb.WriteFile("caliber", [UserEntry.FromValues(row.Select(r => (r.c, r.v)).Prepend(("id", "1")))], Path.Combine(folder, "caliber.xml"));
        UserDb.WriteFile("projectile", [UserEntry.FromValues(bullet.Prepend(("id", "1")))], Path.Combine(folder, "projectile.xml"));
        UserDb.WriteFile("propellant", [], Path.Combine(folder, "propellant.xml"));
        using var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);

        var flags = TypoCheck.Run(doc.Snapshot(), null, new TypoContext(db, new Settings()));
        var len = Assert.Single(flags, f => f.Field == Fields.CaseLength);
        Assert.Equal(TypoKinds.Range, len.Kind);
        var w = Assert.Single(flags, f => f.Field == Fields.BulletWeight);
        Assert.Equal(TypoKinds.Range, w.Kind);
        Near(grains * 1.5 * UnitCatalog.Grain.Factor, w.Reference!.Value, 1e-9);
        Assert.Contains(name, w.Source, StringComparison.Ordinal);

        // a bullet weight in grams typed where grains go reads as grains against the database's bullet
        var asGrams = new LoadDocument(doc.Snapshot());
        LoadEdit.SetBase(asGrams, Fields.BulletWeight, grains * 1.5 * UnitCatalog.Grain.Factor / TypoCheck.GrainFactor);
        var g = Assert.Single(TypoCheck.Run(asGrams.Snapshot(), null, new TypoContext(db, new Settings())), f => f.Field == Fields.BulletWeight);
        Assert.Equal(TypoKinds.Grain, g.Kind);
    }

    [Fact]
    public void A_round_longer_than_the_magazine_or_into_the_lands_is_flagged_on_the_overall_length()
    {
        var load = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        var len = Seating.Read(load);
        var tools = new SeatingTools { MagazineM = len.OalM - 0.0005, LandsAs = SeatingTools.Overall };
        var lands = new LandsSource("Test barrel", "2026-12-01", 100, len.OalM - 0.0003);
        var flags = TypoCheck.Run(load, null, new TypoContext(null, new Settings(), tools, lands));
        var mag = Assert.Single(flags, f => f.Kind == TypoKinds.Magazine);
        Assert.Same(Fields.Oal, mag.Field);
        Near(len.OalM - 0.0005, mag.Reference!.Value);
        var l = Assert.Single(flags, f => f.Kind == TypoKinds.Lands);
        Near(0.0003, l.Value, 1e-6);
        Assert.Equal("Test barrel", l.Source);
        // a magazine that takes it and lands beyond it: nothing
        Assert.Empty(TypoCheck.Run(load, null, new TypoContext(null, new Settings(),
            new SeatingTools { MagazineM = len.OalM + 0.001 }, lands with { LengthM = len.OalM + 0.0003 })));
    }

    [Fact]
    public void The_sheet_reads_the_magazine_from_its_file_and_only_looks_at_the_other_files()
    {
        var doc = new LoadDocument(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot());
        using var s = new LoadSession(doc, live: false);
        var store = new SideStore(TestHome.NewFolder("typo-store"));
        var vm = new TypoViewModel { CurrentLoad = () => s, Store = () => store };
        vm.Refresh();
        Assert.Equal(0, vm.Count);

        // the Bullets sheet's file gets a magazine shorter than the round: the next run sees it
        var bullets = BulletLots.Open(store);
        bullets.Change(f => f.Tools = new SeatingTools { MagazineM = Seating.Read(doc.Snapshot()).OalM - 0.0005 });
        vm.Refresh();
        Assert.Equal(TypoKinds.Magazine, Assert.Single(vm.Open).Flag.Kind);

        // a damaged rifles file is left as it is (its own sheet deals with it), and nothing is written
        File.WriteAllText(store.PathOf(Rifles.Name), "{ \"rifles\": [ damaged");
        var files = Directory.GetFiles(store.Folder).Order().ToList();
        byte[] damaged = File.ReadAllBytes(store.PathOf(Rifles.Name));
        vm.Refresh();
        Assert.Equal(files, Directory.GetFiles(store.Folder).Order().ToList());
        Assert.Equal(damaged, File.ReadAllBytes(store.PathOf(Rifles.Name)));
        Assert.Equal(1, vm.Count);
    }

    [Fact]
    public void The_check_never_changes_the_load_and_marking_writes_only_the_side_file()
    {
        string path = CopyOf();
        byte[] before = File.ReadAllBytes(path);
        using var s = LoadSession.Open(path);
        double kg = s.GetBase(Fields.Charge);
        s.SetBase(Fields.Charge, kg * 10);
        string snap = s.Doc.Snapshot().ToString();
        var store = new SideStore(TestHome.NewFolder("typo-store"));
        var vm = new TypoViewModel { CurrentLoad = () => s, Store = () => store, Today = () => new DateOnly(2026, 12, 6) };
        vm.Refresh(s.RunNow());
        vm.OpenSheet(UnitSet.Metric);
        var item = Assert.Single(vm.Open);
        item.MarkCommand.Execute(null);
        item.ShowCommand.Execute(null);
        Assert.Equal(snap, s.Doc.Snapshot().ToString());
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(File.Exists(store.PathOf(TypoChecks.Name)));
        Assert.DoesNotContain(".grtload", Directory.GetFiles(store.Folder).Select(Path.GetExtension));
    }

    [Fact]
    public void A_mark_holds_while_the_value_is_the_same_and_the_flag_comes_back_when_it_changes()
    {
        string path = CopyOf();
        var store = new SideStore(TestHome.NewFolder("typo-store"));
        double kg;
        using (var s = LoadSession.Open(path))
        {
            kg = s.GetBase(Fields.Charge);
            s.SetBase(Fields.Charge, kg * 10);
            s.Save(path);
        }
        using var again = LoadSession.Open(path);
        var vm = new TypoViewModel { CurrentLoad = () => again, Store = () => store, Today = () => new DateOnly(2026, 12, 6) };
        vm.Refresh(again.RunNow());
        Assert.Equal(1, vm.Count);
        Assert.True(vm.HasChip);
        vm.Mark(vm.Open[0], true);
        Assert.Equal(0, vm.Count);
        Assert.False(vm.HasChip);
        Assert.Single(vm.Checked);

        // another start: the mark is read back from the side file
        var later = new TypoViewModel { CurrentLoad = () => again, Store = () => store };
        later.Refresh(again.RunNow());
        Assert.Equal(0, later.Count);
        Assert.Single(later.Checked);

        // the value changes: the flag is back
        again.SetBase(Fields.Charge, kg * 10.5);
        later.Refresh(again.RunNow());
        Assert.Equal(1, later.Count);
        Assert.Empty(later.Checked);

        // taking a mark off
        again.SetBase(Fields.Charge, kg * 10);
        later.Refresh(again.RunNow());
        later.Mark(later.Checked[0], false);
        Assert.Equal(1, later.Count);
    }

    [Fact]
    public void An_unsaved_loads_marks_stay_in_memory()
    {
        var doc = new LoadDocument(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot());
        LoadEdit.SetBase(doc, Fields.CaseLength, LoadEdit.GetBase(doc, Fields.CaseLength) / 10);
        using var s = new LoadSession(doc, live: false);
        var store = new SideStore(TestHome.NewFolder("typo-store"));
        var vm = new TypoViewModel { CurrentLoad = () => s, Store = () => store };
        vm.Refresh();
        Assert.True(vm.Unsaved);
        vm.Mark(Assert.Single(vm.Open), true);
        Assert.Single(vm.Checked);
        Assert.False(File.Exists(store.PathOf(TypoChecks.Name)));
    }

    [Fact]
    public void The_words_say_why_in_the_users_units_and_pressure_never_in_CUP()
    {
        Loc.Use("en");
        double len = Get(GmpLoads.Examples[0], Fields.CaseLength);
        var f = Assert.Single(Check(Edited(d => LoadEdit.SetBase(d, Fields.CaseLength, len / 10)), run: false));
        string metric = TypoWords.Why(f, UnitSet.Metric), imperial = TypoWords.Why(f, UnitSet.Imperial);
        Assert.Contains("decimal point", metric, StringComparison.Ordinal);
        Assert.Contains(" mm", metric, StringComparison.Ordinal);
        Assert.Contains(" in", imperial, StringComparison.Ordinal);

        var plain = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot();
        double peak = Simulation.Run(plain, new Settings()).Result.MaxPressure;
        var load = Edited(d => d.SetVar("caliberfile", "Pmax", (peak * 0.9).ToString("R", CultureInfo.InvariantCulture)));
        var p = Assert.Single(Check(load), x => x.Kind == TypoKinds.Pressure);
        string pm = TypoWords.Why(p, UnitSet.Metric), pi = TypoWords.Why(p, UnitSet.Imperial);
        Assert.Contains("model estimate", pm, StringComparison.Ordinal);
        Assert.Contains("bar", pm, StringComparison.Ordinal);
        Assert.Contains("psi", pi, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\bCUP\b", pm + pi);
    }

    static string LangDir()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_language_has_the_typo_checks_words_in_one_block_with_the_same_placeholders_and_no_CUP_or_GRT_and_en_has_no_advice_words()
    {
        string dir = LangDir();
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        var keys = en.Keys.Where(k => k.StartsWith("Typo.", StringComparison.Ordinal)).Append("Store.Kind.typo-checks").ToList();
        Assert.True(keys.Count > 50);
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|best|recommend\w*|optimal|ideal|should)\b", RegexOptions.IgnoreCase));
        foreach (var kind in TypoKinds.All) Assert.Contains("Typo.Kind." + kind, keys);
        Assert.Equal("Typo check: {0}", en["Typo.Chip"]);
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            var order = lang.Keys.ToList();
            int at = order.IndexOf(keys[0]);
            Assert.True(at >= 0, Path.GetFileName(file));
            Assert.Equal(keys, order.Skip(at).Take(keys.Count));
            foreach (var k in keys)
            {
                Assert.True(lang.TryGetValue(k, out var v) && v.Length > 0, $"{Path.GetFileName(file)} {k}");
                Assert.Equal(Regex.Matches(en[k], @"\{\d+\}").Select(m => m.Value).Order(), Regex.Matches(v!, @"\{\d+\}").Select(m => m.Value).Order());
                Assert.DoesNotMatch(@"\bCUP\b|\bGRT\b", v!);
            }
            if (!file.EndsWith("en.json", StringComparison.Ordinal))
                Assert.NotEqual(en["Typo.Intro"], lang["Typo.Intro"]);
        }
    }

    [Fact]
    public void The_typo_check_opens_from_the_search_box_closes_with_Escape_and_the_store_names_its_file()
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        shell.Typo.Store = () => new SideStore(TestHome.NewFolder("shell-typo"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Typo.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Typo.Title")).Run();
        Assert.True(shell.Typo.IsOpen);
        Assert.False(shell.Typo.HasLoad);
        Assert.False(shell.Typo.HasChip);
        Assert.Equal(Loc.T("Typo.NoLoad"), shell.Typo.Status);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.Escape());
        Assert.False(shell.Typo.IsOpen);
        Assert.True(Loc.Has("Store.Kind." + TypoChecks.Name));
        foreach (var kind in TypoKinds.All) Assert.True(Loc.Has("Typo.Kind." + kind), kind);
        foreach (var kind in new[] { TypoKinds.Decimal, TypoKinds.Inch, TypoKinds.Grain, TypoKinds.Water }) Assert.True(Loc.Has("Typo.Reason." + kind), kind);
    }
}
