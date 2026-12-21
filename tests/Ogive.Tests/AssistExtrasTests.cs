using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Assist;
using Ogive.Features.Canvas;
using Xunit;

namespace Ogive.Tests;

/// <summary>The propellant-mass slider, the tail drawing, the text-field tooltips (what a screen reader
/// is told by the drag numbers and the slider is in Ogive.UiTests, which makes real controls).</summary>
public sealed class AssistExtrasTests
{
    const string Load = "000 6.5 CM 144 H4350.grtload";
    static LoadSession Open() => LoadSession.Open(GmpLoads.Path_(Load));

    // ── propellant mass slider ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_slider_is_on_the_load_ratio_row_only_and_follows_the_box_like_GMPs()
    {
        using var session = Open();
        var vm = new ChargeViewModel();
        vm.Open(session, UnitSet.Imperial, session.Settings);
        var ratio = vm.Rows.Single(r => r.Limit == ChargeLimit.LoadRatio);
        Assert.All(vm.Rows.Where(r => r != ratio), r => Assert.False(r.HasSlider));
        Assert.True(ratio.HasSlider);
        Assert.Equal(0, ratio.SliderValue);                          // no target: thumb at 0
        ratio.RequestSliderCommand.Execute(87.46);
        Assert.Equal("87.5", ratio.Text);                            // one decimal, like GMP's setter
        Assert.Equal(0.875, ratio.EngineValue!.Value, 12);
        ratio.RequestSliderCommand.Execute(87.5);                    // the thumb already shows it: the box is left alone
        Assert.Equal("87.5", ratio.Text);
        ratio.Text = "200";                                          // typed beyond the track: held to 150 on the thumb only
        Assert.Equal(150, ratio.SliderValue);
        ratio.RequestSliderCommand.Execute(150);
        Assert.Equal("200", ratio.Text);                             // not rewritten
        ratio.RequestSliderCommand.Execute(-5);
        Assert.Equal("0.0", ratio.Text);
        Assert.Null(ratio.EngineValue);                              // 0 = no target
        Assert.Equal(0, ratio.SliderValue);
    }

    [Fact]
    public async Task The_slider_target_gives_the_same_charge_as_GMPs_search_and_applies_in_one_undo_step()
    {
        using var session = Open();
        session.RunNow();
        double mc0 = session.GetBase(Fields.Charge);
        var vm = new ChargeViewModel();
        vm.Open(session, UnitSet.Imperial, session.Settings);
        var ratio = vm.Rows.Single(r => r.Limit == ChargeLimit.LoadRatio);
        ratio.RequestSliderCommand.Execute(95);
        await vm.CalculateAsync();
        Assert.Equal("", vm.Error);
        // GMP's own search at the same target (PowderMassViewModel: slider % / 100 → ChargeTargets.LoadRatio)
        var direct = ChargeSearch.Find(session.Doc.Snapshot(), session.Settings, new ChargeTargets(LoadRatio: 0.95), CancellationToken.None);
        Assert.False(direct.Failed);
        Assert.Equal(direct.ChargeKg, vm.ChargeKg!.Value, 15);
        Assert.True(vm.Apply());
        Assert.Equal(direct.ChargeKg, session.GetBase(Fields.Charge), 12);
        session.Undo();
        Assert.Equal(mc0, session.GetBase(Fields.Charge));
    }

    // ── tail drawing ─────────────────────────────────────────────────────────────────────────────────────────

    static double WidthAt(IReadOnlyList<TailPoint> poly, double y) =>
        poly.Where(p => Math.Abs(p.Y - y) < 1e-9).Select(p => p.X).DefaultIfEmpty(0).Max() * 2;

    [Fact]
    public void The_boattail_drawing_has_the_sizes_typed_and_follows_an_edit()
    {
        var d = TailShape.Build(TailCard.Boattail, 6.72, 4, 6.72, 5.0);
        Assert.Equal(5.0, WidthAt(d.Body, 0), 9);                    // B across the base
        Assert.Equal(6.72, WidthAt(d.Body, 4), 9);                   // A where the taper starts, L above the base
        Assert.Null(d.Cavity);
        Assert.Equal(["A", "B", "L"], d.Marks.Select(m => m.Letter).Order());
        var d2 = TailShape.Build(TailCard.Boattail, 6.72, 4, 6.72, 4.2);
        Assert.Equal(4.2, WidthAt(d2.Body, 0), 9);
    }

    [Fact]
    public void The_hollowbase_drawings_show_the_cavity_with_its_sizes()
    {
        var cone = TailShape.Build(TailCard.Hollowbase, 6.72, 3, 4.0, 2.0);
        Assert.NotNull(cone.Cavity);
        Assert.Equal(4.0, WidthAt(cone.Cavity!, 0), 9);              // A, the mouth at the base
        Assert.Equal(2.0, WidthAt(cone.Cavity!, 3), 9);              // B at the top, L deep
        var round = TailShape.Build(TailCard.HollowbaseRound, 6.72, 2, 4.0, null);
        Assert.Equal(4.0, round.Cavity!.Max(p => p.X) * 2, 9);       // A across
        Assert.Equal(2.0, round.Cavity!.Max(p => p.Y), 9);           // L high
    }

    [Fact]
    public void The_drawing_leaves_out_what_is_not_usable_and_never_throws()
    {
        Assert.Null(TailShape.Build(TailCard.Flatbase, 6.72, null, null, null).Cavity);
        Assert.Empty(TailShape.Build(TailCard.Flatbase, 6.72, 3, 4, 2).Marks);
        foreach (var card in Enum.GetValues<TailCard>())
            foreach (double? v in new double?[] { null, 0, -1, double.NaN, double.PositiveInfinity, 1.7e308, 1e300, 3 })
            foreach (var d in new[] { TailShape.Build(card, v, v, v, v), TailShape.Build(card, 6.72, 4, v, v > 3 ? 2 : v) })
            {
                Assert.True(d.Width > 0 && d.Height > 0 && double.IsFinite(d.Width + d.Height));
                Assert.All(d.Body, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
            }
        Assert.Null(TailShape.Build(TailCard.Boattail, 6.72, 4, 5.0, 6.0).Marks.FirstOrDefault());   // B not below A: only the plain body
    }

    [Fact]
    public void The_tail_sheet_hands_the_drawing_the_live_boxes_and_the_bullets_diameter()
    {
        using var session = Open();
        var vm = new TailViewModel();
        vm.Open(session, UnitSet.Metric);
        Assert.True(vm.Picture.D > 0);
        vm.Card = TailCard.Boattail;
        vm.LText = "4.5"; vm.AText = "6.5"; vm.BText = "5.1";
        Assert.Equal(new TailPicture(TailCard.Boattail, vm.Picture.D, 4.5, 6.5, 5.1), vm.Picture);
        vm.BText = "x";
        Assert.Null(vm.Picture.B);
        Assert.Contains(Loc.T("Assist.TailBoattail"), vm.PictureSpoken);
    }

    // ── text-field tooltips ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_text_field_has_a_tip_that_starts_with_its_name()
    {
        using var session = Open();
        foreach (var def in new[] { Fields.RifleName, Fields.Primer, Fields.Brass })
        {
            var tip = new TextFieldViewModel(def, session).Hint;
            string[] lines = tip.Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.NotEqual("", lines[0]);
            Assert.NotEqual("", lines[1]);
            Assert.DoesNotContain("Tips.", tip);
            Assert.DoesNotContain("GRT", tip);
        }
        Assert.StartsWith("Brass / Type", new TextFieldViewModel(Fields.Brass, session).Hint);
    }
}
