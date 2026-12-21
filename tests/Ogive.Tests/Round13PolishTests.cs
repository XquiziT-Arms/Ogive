using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.CardExtra;
using Ogive.Features.Group;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>Polish: a card page is not wasted on one or two rows; a typed reference for a group; a caught bug's notice
/// points to its report.</summary>
[Collection("Language")]
public sealed class Round13PolishTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    static Ogive.Features.Shell.ShellViewModel LoadWithCharges(int n, out IReadOnlyList<CardChargeChoice> charges)
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < n; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            for (int k = 0; k < 2; k++) { tab = MeasurementEdit.AddShot(tab, c); tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k); }
        }
        Measurements.SetShowInReport(session.Doc, session.Doc.AddAppendixTab(tab), true);
        shell.Canvas.Show(session.RunNow());
        charges = CardExtras.ChargeChoices(session.Doc, shell.Units);
        return shell;
    }

    [Theory]
    [InlineData(6, 1)]
    [InlineData(7, 1)]
    [InlineData(8, 1)]    // two over: stays on the page, which is drawn a little smaller
    [InlineData(9, 2)]
    [InlineData(12, 2)]
    public void A_pick_that_runs_over_by_one_or_two_rows_stays_on_the_first_page(int charges, int pages)
    {
        Loc.Use("en");
        using var shell = LoadWithCharges(charges, out var choices);
        var card = shell.LoadCard(true, false, new(new HashSet<string>(choices.Select(c => c.Key))))!;
        Assert.Equal(pages, CardPdf.PageCount(card));
        Assert.Equal(charges, card.Measurements!.Rows.Count + card.Measurements.Continued.Sum(c => c.Rows.Count));
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            foreach (var (needed, height) in CardPdf.PageFits(card, paper))
                Assert.True(needed <= height + 0.01, $"{paper}: a page needs {needed:0} of {height:0}");
    }

    [Fact]
    public void The_default_card_and_the_save_sheet_still_say_six_rows_and_a_flow_only_past_the_stretch()
    {
        Assert.Equal(6, CardExtras.FirstPageRows(6));
        Assert.Equal(8, CardExtras.FirstPageRows(8));
        Assert.Equal(6, CardExtras.FirstPageRows(9));
        var vm = new CardExtraViewModel();
        var charges = Enumerable.Range(0, 10).Select(i => new CardChargeChoice("0:" + i, "c" + i, i < 6)).ToList();
        vm.Open(charges, [], CardPaper.A4, (_, _, _, _, _) => { });
        vm.Charges[6].IsOn = true; vm.Charges[7].IsOn = true;
        Assert.False(vm.ShowsFlow);   // eight: one page
        vm.Charges[8].IsOn = true;
        Assert.True(vm.ShowsFlow);
    }

    [Fact]
    public void Four_groups_of_a_sheet_share_one_box_and_five_split()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(shell.Session!, false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        for (int g = 1; g < 5; g++)
        {
            if (g == 4) { ShotGroups.SetShowInReport(shell.Session!.Doc, ShotGroups.Sheets(shell.Session.Doc)[0].Id, true); var four = CardExtras.GroupChoices(shell.Session.Doc); Assert.Equal(4, four.Count); Assert.Empty(CardExtras.ShotGroup(shell.Session.Doc, false, new(null, new HashSet<string>(four.Select(c => c.Key))))!.Continued); }
            vm.AddGroupCommand.Execute(null);
            vm.Pick(0.2 + g * 0.1, 0.5, remove: false);
        }
        var doc = shell.Session!.Doc;
        var five = CardExtras.GroupChoices(doc);
        Assert.Equal(5, five.Count);
        Assert.Single(CardExtras.ShotGroup(doc, false, new(null, new HashSet<string>(five.Select(c => c.Key))))!.Continued);
    }

    // ── N18: the reference typed ─────────────────────────────────────────────────────────────────────────────────

    static async Task<GroupViewModel> WithPhoto(LoadSession session)
    {
        using var bmp = new SKBitmap(300, 200);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(new SKColor(200, 190, 170));
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        string path = Path.Combine(TestHome.NewFolder("n18"), "t.png");
        File.WriteAllBytes(path, data.ToArray());
        var vm = new GroupViewModel { Prefs = new Prefs(), PickPhoto = () => Task.FromResult<string?>(path) };
        vm.Open(session, false);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.True(vm.ReferenceMode);
        return vm;
    }

    [Fact]
    public async Task Typed_points_and_a_typed_distance_set_the_scale_as_two_clicks_do()
    {
        Loc.Use("en");
        using var session = LoadSession.Open(Example);
        var vm = await WithPhoto(session);
        Assert.False(vm.RefReady);
        Assert.Equal("10", vm.RefX1Text);   // the boxes start at the sheet's own starting line
        Assert.Equal("90", vm.RefX2Text);

        (vm.RefX1Text, vm.RefY1Text, vm.RefX2Text, vm.RefY2Text) = ("20", "50", "80", "50");
        Assert.True(vm.RefReady);
        vm.RefDistanceText = "120";
        vm.SetScaleCommand.Execute(null);
        Assert.True(vm.HasScale);
        Assert.False(vm.ReferenceMode);
        Assert.Equal(120.0 / 180, vm.Sheet!.MmPerPixelOf(vm.Group), 9);   // the same as clicks at 0.2 and 0.8
    }

    [Theory]
    [InlineData("101")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("NaN")]
    public async Task A_typed_point_off_the_picture_or_not_a_number_is_not_a_reference(string bad)
    {
        using var session = LoadSession.Open(Example);
        var vm = await WithPhoto(session);
        vm.RefX1Text = "20"; vm.RefY1Text = "50"; vm.RefX2Text = "80"; vm.RefY2Text = "50";
        Assert.True(vm.RefReady);
        vm.RefX2Text = bad;
        Assert.False(vm.RefReady);
        Assert.Equal(bad == "" ? "" : Loc.T("Group.RefPointBad"), vm.Problem);   // said, unless the box is only empty
        vm.RefDistanceText = "120";
        vm.SetScaleCommand.Execute(null);
        Assert.False(vm.HasScale);
    }

    [Fact]
    public async Task Two_clicks_fill_the_boxes_and_two_equal_points_are_refused()
    {
        Loc.Use("en");
        using var session = LoadSession.Open(Example);
        var vm = await WithPhoto(session);
        vm.Pick(0.25, 0.4, remove: false);
        vm.Pick(0.75, 0.6, remove: false);
        Assert.Equal(("25", "40", "75", "60"), (vm.RefX1Text, vm.RefY1Text, vm.RefX2Text, vm.RefY2Text));
        Assert.True(vm.RefReady);
        (vm.RefX1Text, vm.RefY1Text, vm.RefX2Text, vm.RefY2Text) = ("50", "50", "50", "50");
        vm.RefDistanceText = "10";
        vm.SetScaleCommand.Execute(null);
        Assert.Equal(Loc.T("Group.RefClose"), vm.Problem);
        Assert.False(vm.HasScale);
    }

    // ── a caught bug's notice ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_notice_of_a_caught_bug_offers_the_report_folder_and_a_plain_bad_file_does_not()
    {
        Loc.Use("en");
        string loads = TestHome.NewFolder("r13-open");
        using var shell = TestHome.Shell();
        shell.CrashFolder = TestHome.NewFolder("r13-reports");
        string good = Path.Combine(loads, "a.grtload");
        File.Copy(Example, good);
        string bad = Path.Combine(loads, "b.grtload");
        File.WriteAllText(bad, "not a load");
        Assert.False(shell.OpenPath(bad));
        Assert.True(shell.ConfirmOpen);
        Assert.Equal("", shell.ConfirmPrimary);
        shell.Answer("cancel");

        shell.Loader = _ => throw new KeyNotFoundException("x");
        Assert.False(shell.OpenPath(good));
        Assert.Equal(Loc.T("Shell.OpenCrashFolder"), shell.ConfirmPrimary);
        shell.Answer("cancel");   // not "primary": the test must not open a folder
        Assert.False(shell.ConfirmOpen);
    }
}
