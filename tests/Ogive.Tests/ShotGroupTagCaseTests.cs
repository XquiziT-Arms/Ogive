using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Some Gordon's files name a shot group sheet &lt;ShotGroup&gt; (capital S and G). Ogive reads a load's sheets
/// through GMP's appendix reader, which matches the name in any case, so such a sheet shows on the Shot groups page
/// with its groups and its picture, as a &lt;shotgroup&gt; one does. Made-up sheet on the plain target.</summary>
[Collection("Language")]
public class ShotGroupTagCaseTests
{
    [Fact]
    public void A_load_whose_sheet_is_named_ShotGroup_shows_it_with_its_groups()
    {
        string folder = TestHome.NewFolder("shotgroup-case");
        string path = Path.Combine(folder, "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);

        var s = LoadSession.Open(path);
        int before = ShotGroups.Sheets(s.Doc).Count;
        var sheet = ShotGroups.NewSheet("Caps sheet", "A");
        var g = sheet.Groups[0];
        foreach (var (r, u) in new[] { (0.0, 0.0), (4.0, 0.0), (0.0, 3.0) })
            g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
        ShotGroups.Add(s.Doc, sheet with { Groups = [g] });
        s.Save(path);

        string text = File.ReadAllText(path);
        Assert.Contains("<shotgroup ", text);
        text = text.Replace("<shotgroup ", "<ShotGroup ").Replace("</shotgroup>", "</ShotGroup>");
        Assert.DoesNotContain("<shotgroup", text);
        File.WriteAllText(path, text);

        var reopened = LoadSession.Open(path);
        var sheets = ShotGroups.Sheets(reopened.Doc);
        Assert.Equal(before + 1, sheets.Count);
        var caps = sheets[^1].Sheet;
        Assert.Equal("Caps sheet", caps.Title);
        Assert.NotNull(caps.Picture);
        Assert.Equal(3, Assert.Single(caps.Groups).Points.Count);
    }
}
