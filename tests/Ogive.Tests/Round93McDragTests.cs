using Grt.Engine.Exterior;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Tests;

/// <summary>McCoy's MC DRAG gives the report's own three published tables (ARBRL-TR-02293, figures
/// 26 to 28) at every Mach number, every column to the printed three decimals; the BC by Mach and the bullet's shape note
/// behave.</summary>
public sealed class Round93McDragTests
{
    // Mach, CD0, head, skin, band, boattail, base, PB/PINF, as printed
    const string Brl1 = """
.500 .112 0.000 .069 0.000 0.000 .043 .987
.600 .111 0.000 .065 0.000 0.000 .046 .980
.700 .111 0.000 .062 0.000 0.000 .049 .970
.800 .112 0.000 .059 0.000 0.000 .053 .958
.850 .113 0.000 .058 0.000 0.000 .055 .951
.900 .118 0.000 .057 0.000 .004 .056 .944
.925 .135 .013 .057 0.000 .008 .057 .940
.950 .158 .027 .056 0.000 .016 .058 .935
.975 .198 .039 .056 0.000 .044 .059 .931
1.000 .281 .051 .055 0.000 .090 .084 .896
1.100 .313 .119 .053 0.000 .056 .084 .875
1.200 .316 .106 .052 0.000 .075 .083 .853
1.300 .308 .099 .050 0.000 .077 .082 .829
1.400 .297 .093 .049 0.000 .074 .081 .804
1.500 .286 .090 .047 0.000 .070 .080 .779
1.600 .276 .086 .046 0.000 .066 .078 .754
1.700 .267 .084 .045 0.000 .062 .077 .728
1.800 .258 .081 .044 0.000 .058 .075 .702
2.000 .242 .078 .042 0.000 .052 .071 .652
2.200 .228 .075 .040 0.000 .047 .066 .604
2.500 .209 .071 .037 0.000 .041 .060 .538
3.000 .183 .066 .033 0.000 .034 .050 .449
3.500 .162 .063 .030 0.000 .028 .041 .383
4.000 .145 .060 .028 0.000 .023 .034 .334
""";
    const string Minuteman = """
.500 1.058 0.000 .043 0.000 0.000 1.014 .933
.600 1.059 0.000 .042 0.000 0.000 1.017 .904
.700 1.059 0.000 .040 0.000 0.000 1.019 .869
.800 1.057 0.000 .039 0.000 0.000 1.018 .828
.850 1.106 .050 .039 0.000 0.000 1.017 .806
.900 1.207 .132 .038 0.000 .021 1.016 .783
.925 1.262 .171 .038 0.000 .040 1.014 .771
.950 1.344 .207 .037 0.000 .087 1.013 .759
.975 1.523 .241 .037 0.000 .234 1.011 .747
1.000 1.885 .272 .037 0.000 .476 1.100 .710
1.100 1.948 .543 .036 0.000 .296 1.073 .658
1.200 2.565 .551 .035 0.000 .936 1.043 .604
1.300 2.291 .544 .034 0.000 .702 1.011 .550
1.400 2.131 .523 .033 0.000 .596 .978 .495
1.500 2.016 .505 .032 0.000 .535 .944 .441
1.600 1.925 .490 .032 0.000 .495 .909 .387
1.700 1.846 .477 .031 0.000 .466 .873 .335
1.800 1.776 .466 .030 0.000 .443 .837 .285
2.000 1.652 .448 .029 0.000 .410 .766 .193
2.200 1.544 .433 .028 0.000 .386 .698 .110
2.500 1.404 .415 .026 0.000 .360 .604 .006
3.000 1.217 .392 .023 0.000 .330 .472 -.120
3.500 1.075 .374 .021 0.000 .308 .372 -.201
4.000 .967 .360 .020 0.000 .291 .297 -.253
""";
    const string M549 = """
.500 .129 0.000 .052 .000 0.000 .077 .981
.600 .131 0.000 .050 .000 0.000 .080 .972
.700 .133 0.000 .049 .000 0.000 .084 .960
.800 .137 0.000 .047 .001 0.000 .088 .945
.850 .139 0.000 .047 .003 0.000 .090 .937
.900 .147 0.000 .046 .005 .004 .092 .927
.925 .162 .009 .046 .008 .007 .093 .922
.950 .187 .022 .045 .010 .015 .094 .917
.975 .225 .034 .045 .010 .041 .095 .912
1.000 .309 .045 .045 .010 .084 .126 .877
1.100 .336 .107 .044 .009 .052 .125 .853
1.200 .327 .097 .042 .008 .056 .123 .827
1.300 .319 .092 .041 .008 .057 .121 .801
1.400 .309 .088 .040 .007 .054 .119 .773
1.500 .298 .085 .039 .007 .050 .117 .745
1.600 .288 .083 .039 .006 .047 .114 .716
1.700 .279 .080 .038 .006 .043 .111 .688
1.800 .270 .079 .037 .006 .041 .108 .659
2.000 .254 .075 .035 .006 .036 .102 .605
2.200 .239 .073 .034 .005 .032 .095 .553
2.500 .220 .070 .032 .005 .028 .085 .484
3.000 .192 .066 .029 .005 .023 .070 .390
3.500 .169 .063 .026 .005 .019 .057 .322
4.000 .152 .061 .024 .005 .016 .047 .272
""";

    static void Same(McDragInput input, string table)
    {
        int n = 0;
        foreach (var line in table.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var r = McDrag.Row(input, v[0]);
            double[] got = [r.Cd0, r.Head, r.Skin, r.Band, r.BoatTail, r.Base, r.BasePressure];
            for (int k = 0; k < 7; k++)
                Assert.True(Math.Abs(got[k] - v[k + 1]) <= 0.0005 + 1e-9, $"Mach {v[0]} column {k + 1}: {got[k]:0.0000} against {v[k + 1]}");
            n++;
        }
        Assert.Equal(McDrag.Machs.Length, n);
    }

    [Fact]
    public void Brl1Table() => Same(new(5.7, 5.48, 3.0, 0.5, 1.0, 0.754, 0, 1, BoundaryLayer.LaminarTurbulent), Brl1);

    /// <summary>A flare and a cone with a meplat; its base pressure goes below zero, as the report prints it.</summary>
    [Fact]
    public void MinutemanTable() => Same(new(55.6, 3.25, 0.967, 0, 1.18, 1.63, 0.2, 1, BoundaryLayer.TurbulentTurbulent), Minuteman);

    [Fact]
    public void M549Table() => Same(new(155, 5.65, 3.01, 0.5, 0.58, 0.848, 0.09, 1.02, BoundaryLayer.TurbulentTurbulent), M549);

    [Fact]
    public void TableUsesTheReportsMachs()
    {
        var t = McDrag.Table(new(5.7, 5.48, 3.0, 0.5, 1.0, 0.754, 0, 1, BoundaryLayer.LaminarTurbulent));
        Assert.NotNull(t);
        Assert.Equal(24, t!.Count);
        Assert.Equal(0.5, t[0].Mach);
        Assert.Equal(4.0, t[^1].Mach);
    }

    /// <summary>All laminar has less skin friction than laminar nose, which has less than all turbulent.</summary>
    [Fact]
    public void BoundaryLayersOrder()
    {
        McDragInput With(BoundaryLayer b) => new(7.82, 4.5, 2.6, 0.9, 0.7, 0.8, 0.07, 1, b);
        double ll = McDrag.Row(With(BoundaryLayer.LaminarLaminar), 2).Skin, lt = McDrag.Row(With(BoundaryLayer.LaminarTurbulent), 2).Skin,
            tt = McDrag.Row(With(BoundaryLayer.TurbulentTurbulent), 2).Skin;
        Assert.True(ll < lt && lt < tt);
    }

    [Theory]
    [InlineData(0, 5, 3, 1, 0.5, 0.8, 0.1, 1)]       // no diameter
    [InlineData(7.8, 5, 5, 1, 0.5, 0.8, 0.1, 1)]     // the nose is the whole bullet
    [InlineData(7.8, 5, 3, 1, 2.5, 0.8, 0.1, 1)]     // the boattail leaves no body
    [InlineData(7.8, 5, 3, 1.2, 0.5, 0.8, 0.1, 1)]   // the head shape is not 0..1
    [InlineData(7.8, 5, 3, 1, 0, 0.8, 0.1, 1)]       // a narrower base with no boattail
    [InlineData(7.8, 5, 3, 1, 0.5, 0.8, 1.0, 1)]     // the meplat is the whole bullet
    [InlineData(7.8, 5, 3, double.NaN, 0.5, 0.8, 0.1, 1)]
    public void RefusesShapesThatCantBe(double d, double lt, double ln, double rtr, double lbt, double db, double dm, double band) =>
        Assert.Null(McDrag.Table(new(d, lt, ln, rtr, lbt, db, dm, band, BoundaryLayer.LaminarTurbulent)));

    /// <summary>The BC against a standard: the sectional density over the form factor. A bullet with the standard's own
    /// drag has its sectional density as BC.</summary>
    [Fact]
    public void BcIsSectionalDensityOverFormFactor()
    {
        double mass = 175 * 0.00006479891, d = 0.308 * 0.0254;
        double sd = 175 / 7000.0 / (0.308 * 0.308);
        double cdG7 = StandardDrag.G7Table.Cd(2.0);
        Assert.Equal(sd, McDrag.Bc(cdG7, 2.0, StandardDrag.G7Table, mass, d)!.Value, 6);
        Assert.Equal(sd / 2, McDrag.Bc(cdG7 * 2, 2.0, StandardDrag.G7Table, mass, d)!.Value, 6);
        Assert.Null(McDrag.Bc(0, 2.0, StandardDrag.G7Table, mass, d));
    }

    /// <summary>The drawing's ogive: a tangent ogive run out to a point has McCoy's radius (L² + ¼); cut at a meplat it
    /// leaves the nose length asked for, and it meets the body at full radius and the meplat at its radius.</summary>
    [Theory]
    [InlineData(3.0, 0.0, 1.0)]
    [InlineData(3.0, 0.1, 1.0)]
    [InlineData(2.6, 0.07, 0.5)]
    [InlineData(1.0, 0.2, 0.0)]
    public void OgiveMeetsBodyAndMeplat(double nose, double meplat, double rtr)
    {
        var (radius, pointed) = McDrag.Ogive(nose, meplat, rtr);
        Assert.True(pointed >= nose - 1e-9);
        if (meplat == 0) Assert.Equal(nose, pointed, 6);
        if (rtr == 1 && meplat == 0) Assert.Equal(nose * nose + 0.25, radius, 6);
        Assert.Equal(0.5, McDrag.OgiveRadiusAt(0, pointed, rtr), 6);
        Assert.Equal(meplat / 2, McDrag.OgiveRadiusAt(nose, pointed, rtr), 4);
    }

    /// <summary>The shape note keeps the three typed values for a bullet and its diameter; clearing all three drops it; a
    /// bad value read from a file goes, the others stay.</summary>
    [Fact]
    public void ShapeNoteRoundTrips()
    {
        var f = new BulletFile();
        BulletLots.SetShape(f, " Sierra 175 MK ", 0.00782, 0.0125, 0.0018, 0.9, "2026-12-24");
        var n = BulletLots.ShapeOf(f, "sierra 175 mk", 0.00782);
        Assert.NotNull(n);
        Assert.Equal(0.0125, n!.NoseM);
        Assert.Equal(0.9, n.RtR);
        Assert.Null(BulletLots.ShapeOf(f, "Sierra 175 MK", 0.00671));
        BulletLots.SetShape(f, "Sierra 175 MK", 0.00782, null, null, null, "2026-12-24");
        Assert.Empty(f.Shapes);
    }
}
