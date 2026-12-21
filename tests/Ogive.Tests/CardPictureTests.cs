using Grt.Core;
using Ogive.Core;
using Ogive.Controls;
using Ogive.Features.Card;
using Ogive.Features.Group;
using Ogive.Features.Shell;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>The card's PNG holds every row of its PDF (laid out from the content, never a fixed
/// height), a photo of many pixels is decoded aside, and the heading rules of the card.</summary>
[Collection("Language")]   // writes in Japanese: it must not run beside the others
public sealed class CardPictureTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    static LoadCardModel Rich(out ShellViewModel shell)
    {
        shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var doc = session.Doc;
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < 9; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            for (int k = 0; k < 4; k++)
            {
                tab = MeasurementEdit.AddShot(tab, c);
                tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k);
            }
        }
        long id = doc.AddAppendixTab(tab);
        Measurements.SetShowInReport(doc, id, true);
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        for (int g = 1; g < 8; g++) { vm.AddGroupCommand.Execute(null); vm.Pick(0.2 + g * 0.05, 0.5, remove: false); }
        ShotGroups.SetShowInReport(doc, ShotGroups.Sheets(doc)[0].Id, true);
        shell.Canvas.Show(session.RunNow());
        var charges = CardExtras.ChargeChoices(doc, UnitSet.Metric);
        var groups = CardExtras.GroupChoices(doc);
        return shell.LoadCard(true, true, new(new HashSet<string>(charges.Select(c => c.Key)), new HashSet<string>(groups.Select(c => c.Key))))!;
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ja")]
    public void Every_row_of_the_PDF_is_in_the_PNG_with_the_extras(string lang)
    {
        Loc.Use(lang);
        try
        {
            var card = Rich(out var shell);
            using var _ = shell;
            var inPng = new List<string>();
            var cut = new List<string>();
            // every line ends inside its page: the page height is measured, not guessed (U1), and a line past it is clipped
            var png = CardPdf.ToPng(card, CardPaper.A4, 1, (t, bottom, page) => { inPng.Add(t); if (bottom > page + 0.5) cut.Add($"{t} ends at {bottom:0.#} of {page:0.#}"); });
            Assert.True(cut.Count == 0, string.Join("\n", cut));
            Assert.True(CardPdf.PageCount(card) > 1);
            var inPdf = CardPdf.PdfTexts(card, CardPaper.A4);
            Assert.NotEmpty(inPdf);
            foreach (var row in card.Left.Concat(card.Right).SelectMany(g => g.Rows))
                Assert.Contains(inPng, t => t.Contains(row.Label));
            Assert.Equal(inPdf.Order(StringComparer.Ordinal), inPng.Order(StringComparer.Ordinal));
            using var bmp = SKBitmap.Decode(png);
            Assert.Equal(800, bmp.Width);
            Assert.True(bmp.Height >= 800 * 841.89 / 595.28 * CardPdf.PageCount(card) - 2);
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void A_content_taller_than_the_paper_makes_a_taller_page_not_a_cut_one()
    {
        var card = Rich(out var shell);
        using var _ = shell;
        var tall = card with { Title = string.Join(" ", Enumerable.Repeat("long", 400)) };
        var seen = new List<string>();
        var cut = new List<string>();
        CardPdf.ToPng(tall, CardPaper.Letter, 1, (t, bottom, page) => { seen.Add(t); if (bottom > page + 0.5) cut.Add(t); });
        Assert.Contains(seen, t => t.Contains(card.Left.First().Rows.First().Label));
        Assert.Empty(cut);
    }

    [Fact]
    public void The_card_file_is_written_off_the_screens_thread()
    {
        var card = Rich(out var shell);
        using var _ = shell;
        string dir = Path.Combine(Path.GetTempPath(), "ogive-card-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "c.png");
            Exception? failed = null;
            var t = new Thread(() => { try { LoadCard.Save(card, path, CardPaper.A4); } catch (Exception e) { failed = e; } });   // a bare thread: no window, no dispatcher
            t.Start();
            t.Join();
            Assert.Null(failed);
            Assert.True(File.Exists(path));
            Assert.Equal(0x89, File.ReadAllBytes(path)[0]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_small_file_with_a_huge_pixel_count_is_decoded_aside_and_a_small_picture_is_not()
    {
        Assert.True(ShotTargetView.DecodesAside(50_000, 20000, 20000));
        Assert.False(ShotTargetView.DecodesAside(50_000, 800, 600));
        Assert.True(ShotTargetView.DecodesAside(100_000_000, 10, 10));
    }

    [Fact]
    public void A_sheet_titled_as_the_heading_is_not_printed_twice()
    {
        Assert.True(CardPdf.SameAsHeading(Loc.T("CardExtra.ShotGroup")));
        Assert.True(CardPdf.SameAsHeading("  " + Loc.T("CardExtra.ShotGroupCaps").ToLowerInvariant() + " "));
        Assert.False(CardPdf.SameAsHeading("100 m zero"));
    }

    [Fact]
    public void The_card_sheet_title_has_no_ellipsis_in_any_language()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        var files = Directory.GetFiles(Path.Combine(d!.FullName, "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        foreach (var f in files)
            Assert.DoesNotContain("…", System.Text.Json.JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("CardExtra.Title").GetString());
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference OpenLoadPhotoClose(GroupViewModel vm, LoadSession session, string photo)
    {
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.PickPhoto = () => Task.FromResult<string?>(photo);
        vm.LoadPhotoCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        Assert.NotNull(vm.Picture);
        var weak = new WeakReference(vm.Picture);   // the document keeps its own copy of the photo; the sheet's view of it must go
        vm.Close();
        return weak;
    }

    [Fact]
    public void A_closed_group_sheet_holds_no_photo()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var vm = new GroupViewModel { Prefs = new Prefs() };
        string photo = Path.Combine(Path.GetTempPath(), "ogive-p5-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        File.WriteAllBytes(photo, ShotGroups.TargetPng());
        try
        {
            var weak = OpenLoadPhotoClose(vm, shell.Session!, photo);
            Assert.Null(vm.Picture);
            Assert.Null(vm.Sheet);
            Assert.False(vm.HasPicture);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Assert.False(weak.IsAlive);
            // and it opens again with the photo from the load
            vm.Open(shell.Session!, false);
            Assert.NotNull(vm.Picture);
        }
        finally { File.Delete(photo); }
    }
}
