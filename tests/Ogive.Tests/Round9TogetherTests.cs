using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.Group;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>Where the shot-group parts meet.</summary>
public sealed class Round9TogetherTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>A JPEG of noise (it does not pack small), the way a camera's photo is.</summary>
    static string NoisePhoto(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        var rnd = new Random(7);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)));
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        string path = Path.Combine(TestHome.NewFolder("photo"), "target.jpg");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>The card's picks (groups's further pages) and the groups' photo budget: a sheet's photo is drawn in each
    /// box of its groups, but the PDF holds it once. Kept per box, a load at its photo budget (60 MiB) picked with all its
    /// groups made a PDF many times that size.</summary>
    [Fact]
    public async Task A_photo_drawn_in_every_box_of_the_card_is_in_the_PDF_once()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.Pick(0.5, 0.5, remove: false);
        for (int g = 1; g < 13; g++)                 // thirteen groups: five boxes, on two pages
        {
            vm.AddGroupCommand.Execute(null);
            vm.Pick(0.2 + g * 0.04, 0.5, remove: false);
        }
        string path = NoisePhoto(600, 400);
        vm.PickPhoto = () => Task.FromResult<string?>(path);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal("jpeg", vm.Sheet!.Picture!.Type);
        var doc = session.Doc;
        ShotGroups.SetShowInReport(doc, ShotGroups.Sheets(doc)[0].Id, true);
        shell.Canvas.Show(session.RunNow());

        var choices = CardExtras.GroupChoices(doc);
        Assert.Equal(13, choices.Count);
        var card = shell.LoadCard(false, true, new(null, new HashSet<string>(choices.Select(c => c.Key))))!;
        Assert.Equal(4, card.ShotGroup!.Continued.Count);
        var onePage = shell.LoadCard(false, true)!;   // the default: one box, the photo once
        long photo = new FileInfo(path).Length;
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            byte[] pdf = CardPdf.ToBytes(card, paper);
            string raw = Encoding.Latin1.GetString(pdf);
            Assert.Equal(2, Regex.Matches(raw, @"/Type\s*/Page\b").Count);
            Assert.Single(Regex.Matches(raw, @"/Subtype\s*/Image\b"));
            long one = CardPdf.ToBytes(onePage, paper).Length;
            Assert.True(pdf.Length < one + photo / 2, $"{pdf.Length} bytes for five boxes, {one} for one");
        }
    }
}
