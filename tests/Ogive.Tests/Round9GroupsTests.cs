using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Assist;
using Ogive.Features.Card;
using Ogive.Features.CardExtra;
using Ogive.Features.Group;
using Xunit;

namespace Ogive.Tests;

/// <summary>Shot group figures as GMP writes them, what a screen reader is told by a shot row,
/// the card's choice of charges and groups with its further pages, and the assistants' units.</summary>
public sealed class Round9GroupsTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    static GroupViewModel Sheet(LoadSession session, bool imperial = false)
    {
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, imperial);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.56, 0.47, remove: false);
        vm.Pick(0.46, 0.55, remove: false);
        return vm;
    }

    // ── 1. figures ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Group_figures_use_GMPs_decimals_and_GMPs_own_angle_text()
    {
        using var session = LoadSession.Open(Example);
        var vm = Sheet(session);
        var st = ShotGroupStats.Of(vm.Sheet!, vm.Group!)!;
        var es = vm.Figures.Single(f => f.Label == Loc.T("Group.Es"));
        // GMP: millimetres with two decimals, MOA and MIL with three (ShotGroupViewModel.Length, ShotGroupUnits)
        Assert.Equal(st.EsMm.ToString("0.00", Loc.Culture) + " mm", es.Value);
        double d = vm.Sheet!.ShootDistanceM;
        // GMP's text (invariant culture) with the user's decimal mark: Ogive copies the format and suffix, in the user's culture
        static string Mine(string gmp) => gmp.Replace(".", Loc.Culture.NumberFormat.NumberDecimalSeparator);
        Assert.Equal(Mine(ShotGroupUnits.MoaText(st.EsMm, d)) + "  ·  " + Mine(ShotGroupUnits.MilText(st.EsMm, d)), es.Angle);
        Assert.Equal(Mine(ShotGroupUnits.MoaText(st.EsMm, d)), ShotGroupText.Moa(st.EsMm, d));
        Assert.Equal(Mine(ShotGroupUnits.MilText(st.EsMm, d)), ShotGroupText.Mil(st.EsMm, d));

        var inch = Sheet(session, imperial: true);
        var esIn = inch.Figures.Single(f => f.Label == Loc.T("Group.Es"));
        Assert.Equal((st.EsMm / 25.4).ToString("0.000", Loc.Culture) + " in", esIn.Value);
        Assert.Equal("12.70 mm", ShotGroupText.Length(12.7, false));
        Assert.Equal("0.500 in", ShotGroupText.Length(12.7, true));
        Assert.Equal("0.500", ShotGroupText.Length(12.7, true, unit: false));
    }

    [Fact]
    public async Task Without_a_scale_the_figures_give_the_ES_in_pixels_as_GMP_does()
    {
        using var session = LoadSession.Open(Example);
        var vm = Sheet(session);
        // a photo starts the scale over
        using var bmp = new SkiaSharp.SKBitmap(300, 200);
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        string path = Path.Combine(TestHome.NewFolder("noscale"), "t.png");
        File.WriteAllBytes(path, image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray());
        vm.PickPhoto = () => Task.FromResult<string?>(path);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.False(vm.HasScale);
        var st = ShotGroupStats.Of(vm.Sheet!, vm.Group!)!;
        Assert.Equal(0, st.MmPerPixel);
        var f = ShotGroups.Figures(vm.Sheet!, vm.Group!)!;
        Assert.Equal(st.EsPx, f.EsPx, 9);
        Assert.True(f.EsPx > 0);
        var es = vm.Figures.Single(x => x.Label == Loc.T("Group.Es"));
        Assert.Equal(st.EsPx.ToString("0.0", Loc.Culture) + " px", es.Value);   // GMP: "n px", and nothing in mm
        Assert.Equal("", es.Angle);
        Assert.DoesNotContain(vm.Figures, x => x.Label == Loc.T("Group.Sd"));
    }

    // ── 3. the card's choice and its further pages ───────────────────────────────────────────────────────────────

    static LoadDocument TenCharges(out long id)
    {
        var doc = GrtLoadFile.Open(Example);
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < 10; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            for (int k = 0; k < 3; k++)
            {
                tab = MeasurementEdit.AddShot(tab, c);
                tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k);
            }
        }
        id = doc.AddAppendixTab(tab);
        Measurements.SetShowInReport(doc, id, true);
        return doc;
    }

    [Fact]
    public void The_card_keeps_its_one_page_look_by_default_and_offers_the_rest()
    {
        var doc = TenCharges(out _);
        var choices = CardExtras.ChargeChoices(doc, UnitSet.Metric);
        Assert.Equal(10, choices.Count);
        Assert.Equal(6, choices.Count(c => c.Default));
        Assert.All(choices.Take(6), c => Assert.True(c.Default));
        var m = CardExtras.Measurements(doc, UnitSet.Metric)!;
        Assert.Equal(6, m.Rows.Count);
        Assert.Equal(4, m.More);
        Assert.Empty(m.Continued);
    }

    [Fact]
    public void A_picked_charge_can_be_any_and_more_than_six_flow_onto_further_pages()
    {
        var doc = TenCharges(out _);
        var choices = CardExtras.ChargeChoices(doc, UnitSet.Metric);
        // the last two only
        var some = CardExtras.Measurements(doc, UnitSet.Metric, new(new HashSet<string>(choices.Skip(8).Select(c => c.Key))))!;
        Assert.Equal(2, some.Rows.Count);
        Assert.Equal(0, some.More);              // a pick is shown whole: no "and 8 more" (that means "did not fit")
        Assert.Empty(some.Continued);
        var first = CardExtras.Measurements(doc, UnitSet.Metric)!.Rows[0];
        Assert.NotEqual(first.Charge, some.Rows[0].Charge);

        // all ten: six on the first page, four on the second; nothing is left unsaid
        var all = CardExtras.Measurements(doc, UnitSet.Metric, new(new HashSet<string>(choices.Select(c => c.Key))))!;
        Assert.Equal(6, all.Rows.Count);
        var next = Assert.Single(all.Continued);
        Assert.Equal(4, next.Rows.Count);
        Assert.Equal(0, all.More + next.More);
        Assert.Equal(10, all.Rows.Concat(next.Rows).Select(r => r.Charge).Distinct().Count());

        // nothing ticked: nothing on the card
        Assert.Null(CardExtras.Measurements(doc, UnitSet.Metric, new(new HashSet<string>())));
    }

    [Fact]
    public void The_card_pdf_gets_a_further_page_per_overflow_and_the_notice_is_on_every_page()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        // measurements through the load's own document
        var doc = session.Doc;
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < 10; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            for (int k = 0; k < 2; k++) { tab = MeasurementEdit.AddShot(tab, c); tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k); }
        }
        long id = doc.AddAppendixTab(tab);
        Measurements.SetShowInReport(doc, id, true);
        shell.Canvas.Show(session.RunNow());
        var choices = CardExtras.ChargeChoices(doc, shell.Units);
        var onePage = shell.LoadCard(true, false)!;
        var twoPages = shell.LoadCard(true, false, new(new HashSet<string>(choices.Select(c => c.Key))))!;
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            Assert.Single(Regex.Matches(Encoding.Latin1.GetString(CardPdf.ToBytes(onePage, paper)), @"/Type\s*/Page\b"));
            Assert.Equal(2, Regex.Matches(Encoding.Latin1.GetString(CardPdf.ToBytes(twoPages, paper)), @"/Type\s*/Page\b").Count);
        }
        Assert.Single(CardPdf.MorePages(twoPages));
        Assert.Empty(CardPdf.MorePages(onePage));
    }

    [Fact]
    public void Groups_of_any_sheet_can_be_picked_and_more_than_three_get_another_box()
    {
        using var session = LoadSession.Open(Example);
        var vm = Sheet(session);
        foreach (var name in new[] { 1, 2, 3, 4 })
        {
            vm.AddGroupCommand.Execute(null);
            vm.Pick(0.5 + name * 0.01, 0.5, remove: false);
        }
        var doc = session.Doc;
        var tab = ShotGroups.Sheets(doc)[0];
        ShotGroups.SetShowInReport(doc, tab.Id, true);
        var choices = CardExtras.GroupChoices(doc);
        Assert.Equal(5, choices.Count);
        Assert.Equal(3, choices.Count(c => c.Default));
        // default: the first sheet's first three
        var def = CardExtras.ShotGroup(doc, false)!;
        Assert.Equal(3, def.Lines.Count);
        Assert.Empty(def.Continued);
        // all five: three, then two in a box of their own
        var all = CardExtras.ShotGroup(doc, false, new(null, new HashSet<string>(choices.Select(c => c.Key))))!;
        Assert.Equal(3, all.Lines.Count);
        var more = Assert.Single(all.Continued);
        Assert.Equal(2, more.Lines.Count);
        Assert.Equal(all.Title, more.Title);
        // the last one only
        var last = CardExtras.ShotGroup(doc, false, new(null, new HashSet<string> { choices[4].Key }))!;
        Assert.Single(last.Lines);
        Assert.Equal(choices[4].Text.Split("  ·  ")[1], Loc.F("Group.GroupName", 5));
    }

    [Fact]
    public void The_save_sheet_hands_over_a_pick_only_when_the_defaults_were_changed()
    {
        var vm = new CardExtraViewModel();
        var charges = Enumerable.Range(0, 10).Select(i => new CardChargeChoice("0:" + i, "c" + i, i < 6)).ToList();
        var groups = Enumerable.Range(0, 2).Select(i => new CardGroupChoice("0:" + i, "g" + i, true)).ToList();
        CardPick? got = null; bool m = false, g = false;
        vm.Open(charges, groups, CardPaper.A4, (mm, gg, pick, _, _) => { m = mm; g = gg; got = pick; });
        Assert.False(vm.ShowsFlow);
        vm.SaveCommand.Execute(null);
        Assert.True(m && g);
        Assert.Null(got!.Charges);              // left alone: the one-page card
        Assert.Null(got.Groups);

        vm.Open(charges, groups, CardPaper.A4, (mm, gg, pick, _, _) => { m = mm; g = gg; got = pick; });
        foreach (int k in new[] { 6, 7, 8 }) vm.Charges[k].IsOn = true;   // nine: a second page
        Assert.True(vm.ShowsFlow);
        vm.Groups[0].IsOn = false;
        vm.SaveCommand.Execute(null);
        Assert.Equal(9, got!.Charges!.Count);
        Assert.Equal(["0:1"], got.Groups!);

        // every charge unticked is the same as the box unticked
        vm.Open(charges, groups, CardPaper.A4, (mm, gg, pick, _, _) => { m = mm; g = gg; got = pick; });
        foreach (var c in vm.Charges) c.IsOn = false;
        vm.SaveCommand.Execute(null);
        Assert.False(m);
        Assert.True(g);
    }

    // ── 2. what a screen reader hears from a shot row ────────────────────────────────────────────────────────────

    [Fact]
    public void A_shot_rows_buttons_name_the_shot()
    {
        using var session = LoadSession.Open(Example);
        var vm = Sheet(session);
        var shot = vm.Shots[1];
        Assert.Contains("2", shot.FlyerName);
        Assert.Contains("2", shot.DeleteName);
        Assert.Equal(Loc.F("Group.FlyerShot", shot.Number), shot.FlyerName);
        Assert.NotEqual(vm.Shots[0].DeleteName, shot.DeleteName);
        // the names exist in every language and keep the number's place
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var texts = Loc.Texts(code);
            Assert.Contains("{0}", texts["Group.FlyerShot"]);
            Assert.Contains("{0}", texts["Group.DeleteShot"]);
            Assert.Contains("{0}", texts["CardExtra.Continued"]);
        }
    }

    // ── 4. assistants ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Assistant_targets_read_in_the_system_unit_as_GMPs_do_whatever_the_result_unit_is()
    {
        using var session = LoadSession.Open(Example);
        // imperial system, results asked in bar and m/s
        var units = UnitSet.Imperial.With("pressure", UnitCatalog.Bar).With("velocity", UnitCatalog.MetrePerSecond);
        Assert.Equal("bar", units.Result(Quantity.Pressure).Symbol);
        var charge = new ChargeViewModel();
        charge.Open(session, units, session.Settings);
        Assert.Equal("psi", charge.Rows.Single(r => r.Limit == ChargeLimit.MaxPressure).Unit);
        Assert.Equal("ft/s", charge.Rows.Single(r => r.Limit == ChargeLimit.MuzzleVelocity).Unit);
        var temp = new TempCoeffViewModel();
        temp.Open(session, units, session.Settings);
        Assert.Equal("ft/s", temp.VelocityUnit);
        // and metric system with results in psi reads bar
        var metric = UnitSet.Metric.With("pressure", UnitCatalog.Psi);
        charge.Open(session, metric, session.Settings);
        Assert.Equal("bar", charge.Rows.Single(r => r.Limit == ChargeLimit.MaxPressure).Unit);
    }
}
