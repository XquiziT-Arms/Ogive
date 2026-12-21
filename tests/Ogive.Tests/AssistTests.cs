using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Assist;
using Xunit;

namespace Ogive.Tests;

/// <summary>GMP's five ★ assistants (Pcd, propellant mass, initial pressure, temperature coefficients,
/// tail) give GMP's numbers and write back through the session in one undo step; every canvas field has a full
/// tooltip in every language.</summary>
public sealed class AssistTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string Load = "000 6.5 CM 144 H4350.grtload";
    static LoadSession Open() => LoadSession.Open(GmpLoads.Path_(Load));
    const double Grain = 6.479891e-5;

    // ── tooltips ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_canvas_field_has_a_full_name_and_help_in_every_language()
    {
        foreach (var code in Loc.Languages.Select(l => l.Code).Prepend("en"))
        {
            var texts = Loc.Texts(code);
            foreach (var f in Fields.All)
            {
                Assert.True(texts.TryGetValue(FieldTips.NameKey(f), out var name) && name.Trim().Length > 0, $"{code}: {FieldTips.NameKey(f)}");
                Assert.True(texts.TryGetValue(FieldTips.HelpKey(f), out var help) && help.Trim().Length > 0, $"{code}: {FieldTips.HelpKey(f)}");
            }
            Assert.Contains("{0}", texts["Tips.Unit"]);
        }
    }

    [Fact]
    public void A_fields_tip_says_its_full_name_its_help_and_its_unit()
    {
        using var session = Open();
        foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
            foreach (var f in Fields.All)
            {
                var vm = new Ogive.Features.Canvas.FieldViewModel(f, session, units);
                string tip = vm.Hint!;
                Assert.StartsWith(FieldTips.Name(f), tip);
                Assert.Contains(FieldTips.Help(f), tip);
                if (f.Quantity != null) Assert.EndsWith(Loc.F("Tips.Unit", Format.Label(Format.UnitOf(f, units))), tip);
            }
    }

    [Fact]
    public void The_start_pressure_lists_have_a_text_for_every_choice_in_every_language()
    {
        foreach (var code in Loc.Languages.Select(l => l.Code).Prepend("en"))
        {
            var texts = Loc.Texts(code);
            foreach (var kind in new[] { CaliberKind.Pistol, CaliberKind.Rifle, CaliberKind.Shotgun })
            {
                Assert.True(texts.ContainsKey($"Assist.Ps{kind}"), $"{code}: Assist.Ps{kind}");
                for (int i = 0; i < InitialPressureAssist.Projectiles(kind).Count; i++)
                    Assert.True(texts.ContainsKey($"Assist.Ps{kind}{i}"), $"{code}: Assist.Ps{kind}{i}");
            }
            foreach (var failure in new[] { "NoTarget", "NotReached", "ReachedAtSmallest", "Cancelled" })
                Assert.True(texts.ContainsKey("Assist.Mc" + failure), $"{code}: Assist.Mc{failure}");
            foreach (var failure in new[] { "NoValidResult", "NoCold", "NoHot" })
                Assert.True(texts.ContainsKey("Assist.Pt" + failure), $"{code}: Assist.Pt{failure}");
        }
        Assert.Equal(Enum.GetNames<ChargeSearchFailure>().Where(n => n != "None").Order(), new[] { "Cancelled", "NoTarget", "NotReached", "ReachedAtSmallest" });
        Assert.Equal(Enum.GetNames<TempCoeffFailure>().Where(n => n != "None").Order(), new[] { "NoCold", "NoHot", "NoValidResult" });
    }

    [Fact]
    public void The_five_fields_carry_a_star_and_the_search_box_offers_each_assistant()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var fields = shell.Canvas.Groups.SelectMany(g => g.Fields).Concat(shell.Canvas.MoreGroups.SelectMany(g => g.Fields)).ToList();
        var starred = fields.Where(f => f.HasAssist && f.AssistIcon == "star").Select(f => f.Def).ToHashSet();
        Assert.Superset(new HashSet<FieldDef> { Fields.Charge, Fields.Temperature, Fields.StartPressure, Fields.BulkDensity, Fields.TailType }, starred);
        Assert.Equal("ruler", fields.Single(f => f.Def == Fields.BoreArea).AssistIcon);
        Assert.All(fields.Where(f => f.HasAssist), f => Assert.NotEqual("", f.AssistTip));

        foreach (var title in new[] { "Assist.McTitle", "Assist.PsTitle", "Assist.PtTitle", "Assist.PcdTitle", "Assist.TailTitle" })
        {
            shell.ShowPalette();
            shell.Palette.Query = Loc.T(title);
            var item = shell.Palette.Items.First(i => i.Title == Loc.T(title));
            item.Run();
            Assert.True(shell.AnyOverlay);
            Assert.True(shell.Escape());
            Assert.False(shell.AnyOverlay);
        }

        fields.Single(f => f.Def == Fields.TailType).OpenAssistCommand.Execute(null);
        Assert.True(shell.AssistTail.IsOpen);
        shell.AssistTail.Close();
    }

    // ── Pcd (GMP's PcdViewModel tests) ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Pcd_gives_GMPs_numbers()
    {
        using var session = Open();
        var vm = new PcdViewModel();
        vm.Open(session, UnitSet.Imperial);
        Assert.Equal("gr", vm.MassUnit);
        (vm.Cases[0].EmptyText, vm.Cases[0].PowderFilledText, vm.Cases[0].WaterFilledText) = ("180", "225", "232");
        Assert.Equal(45.0 / 52 * 998, vm.Result!.Value, 9);
        (vm.Cases[1].EmptyText, vm.Cases[1].PowderFilledText, vm.Cases[1].WaterFilledText) = ("181.5", "226.5", "231.5");
        Assert.Equal(45.0 / 51 * 998, vm.Result!.Value, 9);
        Assert.Equal(51 * Grain * BulkDensity.WaterVolumePerKg, vm.CaseVolume!.Value, 15);

        vm.Open(session, UnitSet.Metric);
        (vm.Cases[0].EmptyText, vm.Cases[0].PowderFilledText, vm.Cases[0].WaterFilledText) = ("11.66", "14.58", "15.03");
        Assert.Equal(2.92 / 3.37 * 998, vm.Result!.Value, 6);

        // two cases holding 52 and 53 grains of water hold 52.5 grains H2O
        var two = BulkDensity.Of([new(100 * Grain, 140 * Grain, 152 * Grain), new(100 * Grain, 140 * Grain, 153 * Grain)], false)!.Value;
        Assert.Equal(52.5, UnitCatalog.GrainH2O.FromBase(two.CaseVolume!.Value), 9);
    }

    [Fact]
    public void Pcd_blocks_a_half_weighed_case_and_applies_the_ticked_results_in_one_undo_step()
    {
        using var session = Open();
        double pcd0 = session.GetBase(Fields.BulkDensity), cv0 = session.GetBase(Fields.CaseVolume);
        var vm = new PcdViewModel();
        vm.Open(session, UnitSet.Imperial);
        Assert.False(vm.ApplyCaseVolume);                           // off at first
        (vm.Cases[0].EmptyText, vm.Cases[0].PowderFilledText, vm.Cases[0].WaterFilledText) = ("180", "225", "232");
        vm.Cases[1].EmptyText = "181";
        Assert.True(vm.AnyBad && vm.Cases[1].PowderBad);
        Assert.Null(vm.Result);
        Assert.False(vm.CanApply);
        Assert.Equal(Loc.T("Assist.PcdIncomplete"), vm.Problem);
        vm.Cases[1].EmptyText = "";
        Assert.True(vm.CanApply);
        double expected = vm.Result!.Value;
        Assert.True(vm.Apply());
        Assert.False(vm.IsOpen);
        Assert.Equal(expected, session.GetBase(Fields.BulkDensity), 9);
        Assert.Equal(cv0, session.GetBase(Fields.CaseVolume));      // not ticked: kept
        session.Undo();
        Assert.Equal(pcd0, session.GetBase(Fields.BulkDensity));
    }

    // ── initial pressure ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Initial_pressure_adds_GMPs_projectile_and_primer_values_and_writes_them_in_one_step()
    {
        using var session = Open();
        double ps0 = session.GetBase(Fields.StartPressure);
        var vm = new StartPressureViewModel();
        vm.Open(session, UnitSet.Metric);
        Assert.Equal("", vm.ResultText);
        Assert.False(vm.CanApply);
        vm.PickCaliber(1);                                          // rifle
        Assert.Equal(InitialPressureAssist.Projectiles(CaliberKind.Rifle).Count, vm.Projectiles.Count);
        Assert.Equal(Loc.T("Assist.PsRifle0"), vm.Projectiles[0].Label);
        vm.PickProjectile(2);
        vm.PickPrimer(1);                                           // magnum
        double a = Math.Round(InitialPressureAssist.Projectiles(CaliberKind.Rifle)[2].Bar, MidpointRounding.AwayFromZero);
        double b = Math.Round(InitialPressureAssist.PrimerBar(CaliberKind.Rifle, true), MidpointRounding.AwayFromZero);
        Assert.Equal(a.ToString("0", Inv), vm.ProjectileText);
        Assert.Equal(b.ToString("0", Inv), vm.PrimerText);
        Assert.Equal((a + b).ToString("0", Inv), vm.ResultText);
        vm.ProjectileText = "x";
        Assert.Equal("", vm.ResultText);
        Assert.False(vm.CanApply);
        vm.PickProjectile(2);
        Assert.True(vm.Apply());
        Assert.Equal(a + b, session.GetBase(Fields.StartPressure), 9);
        Assert.Equal(a + b, session.Doc.GetNumber("projectile", "gpressure"), 9);   // the bullet's own too, as LoadEdit does
        session.Undo();
        Assert.Equal(ps0, session.GetBase(Fields.StartPressure));
    }

    // ── tail ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Tail_writes_the_cards_code_and_sizes_with_the_unused_ones_as_zero()
    {
        using var session = Open();
        double t0 = session.GetBase(Fields.TailType), l0 = session.GetBase(Fields.TailLength);
        var vm = new TailViewModel();
        vm.Open(session, UnitSet.Metric);
        Assert.Equal(TailAssist.CardFor((int)t0, session.GetBase(Fields.TailDiameterA), session.GetBase(Fields.TailDiameterB)), vm.Card);
        vm.UseBoattailCommand.Execute(null);
        (vm.LText, vm.AText, vm.BText) = ("3.2", "6.0", "6.4");      // B above A
        Assert.True(vm.ABad && vm.BBad);
        Assert.Equal(Loc.T("Assist.TailBBelowA"), vm.Problem);
        Assert.False(vm.Apply());
        vm.BText = "5.1";
        Assert.True(vm.Apply());
        Assert.Equal(2, session.GetBase(Fields.TailType));
        Assert.Equal(3.2e-3, session.GetBase(Fields.TailLength), 9);
        Assert.Equal(6.0e-3, session.GetBase(Fields.TailDiameterA), 9);
        Assert.Equal(5.1e-3, session.GetBase(Fields.TailDiameterB), 9);

        vm.Open(session, UnitSet.Metric);
        Assert.Equal(TailCard.Boattail, vm.Card);
        vm.UseHollowbaseRoundCommand.Execute(null);
        Assert.False(vm.UsesB);
        Assert.True(vm.Apply());
        Assert.Equal(1, session.GetBase(Fields.TailType));
        Assert.Equal(0, session.GetBase(Fields.TailDiameterB));
        vm.Open(session, UnitSet.Metric);
        vm.UseFlatbaseCommand.Execute(null);
        Assert.True(vm.Apply());
        Assert.Equal(0, session.GetBase(Fields.TailLength));

        session.Undo();
        session.Undo();
        session.Undo();
        Assert.Equal(t0, session.GetBase(Fields.TailType));
        Assert.Equal(l0, session.GetBase(Fields.TailLength));
    }

    [Fact]
    public void Tail_boxes_are_in_inches_with_four_places_as_GMPs()
    {
        using var session = Open();
        var vm = new TailViewModel();
        vm.Open(session, UnitSet.Imperial);
        Assert.Equal("in", vm.UnitLabel);
        Assert.Matches(@"^\d+\.\d{4}$", vm.LText);
    }

    // ── propellant mass ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Propellant_mass_finds_the_charge_for_the_loads_own_pressure_and_writes_it_in_one_step()
    {
        using var session = Open();
        var sim = session.RunNow();
        Assert.True(sim.HasNumbers);
        double mc0 = session.GetBase(Fields.Charge);
        var vm = new ChargeViewModel();
        vm.Open(session, UnitSet.Imperial, session.Settings);
        Assert.False(vm.CanCalculate);
        Assert.Equal(Loc.T("Assist.McNoTarget"), vm.Problem);
        var row = vm.Rows.Single(r => r.Limit == ChargeLimit.MaxPressure);
        row.TakeCurrentCommand.Execute(null);
        Assert.NotEqual("", row.Text);
        Assert.True(vm.CanCalculate);
        await vm.CalculateAsync();
        Assert.Equal("", vm.Error);
        Assert.NotNull(vm.ChargeKg);
        Assert.Equal(mc0, vm.ChargeKg!.Value, 0.05 * Grain * 10);      // the load's own charge, to about half a grain
        Assert.True(row.IsReached);
        double found = vm.ChargeKg.Value;
        row.Text = row.Text + "0";                                     // any change clears the result
        Assert.Null(vm.ChargeKg);
        row.TakeCurrentCommand.Execute(null);
        await vm.CalculateAsync();
        Assert.True(vm.Apply());
        Assert.Equal(found, session.GetBase(Fields.Charge), 12);
        session.Undo();
        Assert.Equal(mc0, session.GetBase(Fields.Charge));
    }

    [Fact]
    public void Propellant_mass_offers_Pmax_minus_15_and_25_percent_of_the_cartridges_limit()
    {
        using var session = Open();
        var sim = session.RunNow();
        var vm = new ChargeViewModel();
        vm.Open(session, UnitSet.Metric, session.Settings);
        Assert.True(vm.HasPmax);
        vm.Pmax15Command.Execute(null);
        var row = vm.Rows.Single(r => r.Limit == ChargeLimit.MaxPressure);
        Assert.Equal((sim.MaxAllowedBar * 0.85).ToString("#,##0", Inv), row.Text);
        vm.Pmax25Command.Execute(null);
        Assert.Equal((sim.MaxAllowedBar * 0.75).ToString("#,##0", Inv), row.Text);
        row.Text = "abc";
        Assert.True(row.IsInvalid);
        Assert.False(vm.CanCalculate);
    }

    // ── temperature coefficients ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Temperature_coefficients_check_GMPs_ranges()
    {
        using var session = Open();
        var vm = new TempCoeffViewModel();
        vm.Open(session, UnitSet.Metric, session.Settings);
        Assert.Equal(Loc.T("Assist.PtNeedResult"), vm.Problem);        // no result yet
        session.RunNow();
        vm.Open(session, UnitSet.Metric, session.Settings);
        Assert.Equal(("-20", "21", "60"), (vm.ColdTempText, vm.NormalTempText, vm.HotTempText));
        Assert.Equal(Loc.T("Assist.PtNeedValues"), vm.Problem);
        (vm.ColdVText, vm.NormalVText, vm.HotVText) = ("800", "820", "840");
        Assert.True(vm.CanCalculate);
        vm.ColdTempText = "21";
        Assert.True(vm.ColdTempBad);
        vm.ColdTempText = "-20";
        vm.HotTempText = "61";
        Assert.True(vm.HotTempBad);
        vm.HotTempText = "60";
        vm.HotVText = "3000";
        Assert.True(vm.HotVBad);
        Assert.False(vm.CanCalculate);

        vm.Open(session, UnitSet.Imperial, session.Settings);
        Assert.Equal(("-4", "70", "140"), (vm.ColdTempText, vm.NormalTempText, vm.HotTempText));
    }

    [Fact]
    public async Task Temperature_coefficients_are_fitted_and_written_in_one_step()
    {
        using var session = Open();
        var sim = session.RunNow();
        double v = sim.Result.MuzzleVelocity, tcc0 = session.GetBase(Fields.ColdCoefficient), tch0 = session.GetBase(Fields.HotCoefficient);
        var vm = new TempCoeffViewModel();
        vm.Open(session, UnitSet.Metric, session.Settings);
        (vm.ColdVText, vm.NormalVText, vm.HotVText) = ((v - 25).ToString("0.0", Inv), v.ToString("0.0", Inv), (v + 20).ToString("0.0", Inv));
        await vm.CalculateAsync();
        Assert.Equal("", vm.Error);
        Assert.Matches(@"^-?\d+\.\d{4}$", vm.TccText);
        Assert.Matches(@"^-?\d+\.\d{4}$", vm.TchText);
        Assert.True(vm.CanApply);
        double tcc = double.Parse(vm.TccText, Inv), tch = double.Parse(vm.TchText, Inv);
        vm.ColdVText = (v - 26).ToString("0.0", Inv);                  // an edit clears the results
        Assert.Equal("", vm.TccText);
        vm.ColdVText = (v - 25).ToString("0.0", Inv);
        await vm.CalculateAsync();
        Assert.True(vm.Apply());
        Assert.Equal(tcc, session.GetBase(Fields.ColdCoefficient), 9);
        Assert.Equal(tch, session.GetBase(Fields.HotCoefficient), 9);
        session.Undo();
        Assert.Equal(tcc0, session.GetBase(Fields.ColdCoefficient));
        Assert.Equal(tch0, session.GetBase(Fields.HotCoefficient));
    }
}
