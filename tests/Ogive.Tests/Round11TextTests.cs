using System.Xml.Linq;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>One input or result has one name, and it is GMP's. Read from GMP's own
/// English strings and locale files, for every language.</summary>
public sealed class Round11TextTests
{
    public static TheoryData<string> Codes => new(Loc.Languages.Select(l => l.Code));

    static string Gmp(string code, string name)
    {
        string app = Path.Combine(GmpLoads.Root, "src", "Grt.App");
        if (code == "en")
            return XDocument.Load(Path.Combine(app, "Strings.resx")).Root!.Elements("data")
                .First(d => (string?)d.Attribute("name") == name).Element("value")!.Value;
        int cut = name.IndexOf('_');
        string id = $"GMP_{name[..cut]}.k{name[(cut + 1)..]}";
        string value = XDocument.Load(Path.Combine(app, "Translations", $"gmp.{code}.locale")).Descendants("constant")
            .First(c => (string?)c.Attribute("name") == id).Attribute("value")!.Value;
        return value.Contains('%') ? Uri.UnescapeDataString(value) : value;
    }

    /// <summary>A text in capitals without accents: Greek capitals drop them.</summary>
    static string Plain(string s) => new string(s.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
        .ToArray()).ToUpperInvariant();

    [Theory]
    [MemberData(nameof(Codes))]
    public void Names_are_GMPs(string code)
    {
        var t = Loc.Texts(code);
        // U23: the inspector's names are the assistant's and GMP's
        Assert.Equal(Gmp(code, "Field_caliber_ps"), t["Fields.StartPressure"]);
        // the coefficients: the 30 px inspector row keeps a short name with GMP's symbol (the full name is in its tip)
        Assert.EndsWith("(tcc)", t["Fields.ColdCoefficientTcc"]);
        Assert.EndsWith("(tch)", t["Fields.HotCoefficientTch"]);
        Assert.Equal(t["Fields.StartPressure"], t["Tips.Name.caliber.ps"]);
        // U7: the barrel time (BT) and the bullet lead time (BLT) each under GMP's name
        // the canvas tile keeps its short heading (the tile is narrow) and names it in full in its tip: GMP's BT
        Assert.Contains("(BT)", t["Assist.McBarrelTime"]);
        Assert.Equal(Gmp(code, "Synth_Bt"), t["Canvas.BarrelTimeBt"]);
        Assert.Equal(Gmp(code, "Synth_Bt"), t["Ladder.BarrelTime"]);
        // words audit: fr and it name it more plainly on the canvas than GMP does
        if (code == "fr") Assert.Equal("Temps de parcours de la balle (BLT)", t["Canvas.BulletLeadTime"]);
        else if (code == "it") Assert.Equal("Tempo di percorrenza del proiettile (BLT)", t["Canvas.BulletLeadTime"]);
        else Assert.Equal(Gmp(code, "Synth_Blt"), t["Canvas.BulletLeadTime"]);
        Assert.StartsWith(Gmp(code, "Synth_Blt"), t["Ladder.NearestNode"]);
        Assert.Contains("(BLT)", t["Ladder.BarrelNodesTip"]);
        // U15: GMP's lowest-SD line, with the charge
        Assert.Equal(Gmp(code, "ChronoVsSim_Best"), t["ChronoSim.Best"]);
        foreach (var hole in new[] { "{0}", "{1}", "{2}", "{3}" }) Assert.Contains(hole, t["ChronoSim.BestCharge"]);
        // U9: the percentage says what it is of
        Assert.Contains(t["Canvas.Pressure"], t["Canvas.PercentOfLimit"], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void German_says_Pulvermasse_for_the_charge_as_GMP_does()
    {
        var de = Loc.Texts("de");
        Assert.StartsWith(Gmp("de", "Field_propellant_mc").Split(" (")[0], de["Ladder.Charge"]);
        foreach (var key in new[] { "Ladder.Charge", "Ladder.TheLoadsCharge", "Ladder.StepThePowderCharge", "Canvas.ChargeSpoken",
                     "Canvas.LeftAndRightArrowsChange", "Ladder.Title.GridSeatingDepth", "Ladder.Title.GridOal",
                     "Ladder.Title.GridTemperature", "Ladder.Title.GridBarrelLength" })
            Assert.DoesNotContain("Pulverladung", de[key]);
    }
}

/// <summary>A pin made with the other model says so on its chip; with the same model it says nothing.</summary>
public sealed class Round11PinTests
{
    [Fact]
    public void A_pin_from_the_other_model_carries_its_models_name()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var canvas = shell.Canvas;
        canvas.Post = a => a();
        canvas.Show(shell.Session!.RunNow());
        Assert.True(canvas.PinCurrent());
        var pin = canvas.Pins[0];
        Assert.False(pin.HasModelTag);

        shell.Bnp1 = true;   // the load now runs with BNP1; the pin was Gordon's model
        canvas.Show(shell.Session!.RunNow());
        Assert.True(pin.HasModelTag);
        Assert.Equal(Loc.T("Canvas.PinTagGordons"), pin.ModelTag);
        Assert.Equal(Loc.T("Canvas.PinMadeWithGordons"), pin.ModelTagTip);

        Assert.True(canvas.PinCurrent());   // a BNP1 pin beside it: the same model, no tag
        Assert.False(canvas.Pins[1].HasModelTag);

        shell.Bnp1 = false;
        canvas.Show(shell.Session!.RunNow());
        Assert.False(pin.HasModelTag);
        Assert.Equal(Loc.T("Canvas.PinTagBnp1"), canvas.Pins[1].ModelTag);
    }
}
