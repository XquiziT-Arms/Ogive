using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;
using Ogive.Core;
using TestSupport;

namespace Ogive.Tests;

/// <summary>Import Labradar folder finds a Labradar LX's series file and reads it with the
/// Shot&lt;n&gt;.csv tracks beside it, through GMP's own readers; the LX's summary file is not taken as a series, and the series keeps its metre distances.</summary>
public sealed class LabradarLxImportTests
{
    const string Series = """
        Device ID,LLXA0000000

        Series Number,9
        Shot Count,2

        Mode,Rifle

        Caliber,0.308,in
        Projectile Weight,155.000,gr

        Shot Number,V0.00m,V9.14m,KE9.14m,PF9.14m,BC G1,BC G7,Date,Time
        ,ft/s,ft/s,J,,,,
        1,2825.28,2807.79,3678.14,435.21,0.545,0.272,2026-11-18,10:01:25
        2,2832.04,2811.05,3686.68,435.71,0.455,0.227,2026-11-18,10:01:56
        """;

    const string Shot1 = """
        Device ID,LLXA0000000
        Series Number,9
        Shot Number,1
        Date,2026-11-18
        Time,10:01:25.838

        Time (s),Velocity (ft/s),Distance (m),SNR (dB)
        0.000000,2825.28,0.00,0.00
        0.001396,2823.34,1.20,25.92
        """;

    [Fact]
    public void An_LX_folder_reads_its_series_with_the_shot_tracks()
    {
        string dir = TestHome.NewFolder("import-lx");
        string lx = Path.Combine(dir, "LX");
        Directory.CreateDirectory(lx);
        File.WriteAllText(Path.Combine(lx, "Series9.csv"), Series);
        File.WriteAllText(Path.Combine(lx, "Shot1.csv"), Shot1);
        File.WriteAllText(Path.Combine(lx, "Series9Shots.csv"), "Series,Shot Number\n9,1\n");

        var files = MeasureImport.FolderFiles(dir, out var problem);
        Assert.Null(problem);
        Assert.Equal([Path.Combine(lx, "Series9.csv")], files);

        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var plan = MeasureImport.Read(doc, ImportDevice.LabradarFolder, files);
        var file = Assert.Single(plan.Files);
        Assert.Null(file.Problem);
        Assert.Equal((1, 2), (file.Charges, file.Shots));
        var charge = Assert.Single(plan.Charges);
        // the LX writes its distances in metres (9.14 m is 10 yd), so the series stays in metres as written
        Assert.Equal(("V0;V9.14", "m"), (Uri.UnescapeDataString((string?)charge.Attribute("menu") ?? ""), (string?)charge.Attribute("menuunit")));
        var shots = charge.Elements().Where(e => e.Name.LocalName == "shot").ToList();
        Assert.Equal(["true", ""], shots.Select(s => (string?)s.Attribute("showtrackdiagraminreport") ?? ""));
    }

    // the LX multiple-series export: "sep=;", a "Shot ID" table and V-columns with their unit (made-up values)
    const string SepSeries = """
        sep=;
        Device ID;LLXA0000000;;

        Series No;002;;
        Total number of shots;0002;;

        Projectile Weight;150.00;grain;

        Shot ID;V0;V9.15m;Ke0;Ke9.15m;PF9.15m;BC G1;BC G7;Date;Time
        ;fps;fps;j;j;
        0001;2701.50;2690.25;3300.00;3270.00;405.00;0.500;0.250;2026-04-22;09:29;
        0002;2698.75;2688.00;3290.00;3260.00;404.00;0.510;0.255;2026-04-22;09:29;

        """;

    [Fact]
    public void An_LX_multiple_series_file_imports_in_metres_and_its_shots_file_is_left_out()
    {
        string dir = TestHome.NewFolder("import-lx-sep");
        string lx = Path.Combine(dir, "LX");
        Directory.CreateDirectory(lx);
        File.WriteAllText(Path.Combine(lx, "series2.csv"), SepSeries);
        File.WriteAllText(Path.Combine(lx, "series2Shots.csv"), "Series;Shot ID\n2;1\n");

        var files = MeasureImport.FolderFiles(dir, out var problem);
        Assert.Null(problem);
        Assert.Equal([Path.Combine(lx, "series2.csv")], files);

        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var plan = MeasureImport.Read(doc, ImportDevice.LabradarFile, [Path.Combine(lx, "series2.csv")]);
        var file = Assert.Single(plan.Files);
        Assert.Null(file.Problem);
        Assert.Equal((1, 2), (file.Charges, file.Shots));
        var charge = Assert.Single(plan.Charges);
        Assert.Equal(("V0;V9.15", "m"), (Uri.UnescapeDataString((string?)charge.Attribute("menu") ?? ""), (string?)charge.Attribute("menuunit")));
    }

    // an LX set to French writes its headings in French (made-up values)
    const string FrenchSeries = """
        Identifiant d'appareil,LLXA0000000

        Numéro de la série,4
        Nombre de coups,2

        Mode,Carabine

        Numéro du coup,V0.00m,V25.00m,EC25.00m,FP25.00m,BC G1,BC G7,Date,Heure
        ,m/s,m/s,J,,,,
        1,901.00,884.00,3550.00,406.00,0.450,0.220,2026-12-15,14:55:51
        2,900.00,883.00,3540.00,405.00,0.500,0.250,2026-12-15,14:56:18
        """;

    const string FrenchShot1 = """
        Identifiant d'appareil,LLXA0000000
        Numéro de la série,4
        Numéro du coup,1
        Date,2026-12-15
        Heure,14:55:51.574

        Temps (s),Vélocité (m/s),Distance (m),RSB (dB)
        0.000000,901.00,0.00,0.00
        0.001928,900.10,1.74,25.62
        """;

    [Fact]
    public void An_LX_file_with_French_headings_imports_with_its_shot_track()
    {
        string dir = TestHome.NewFolder("import-lx-fr");
        File.WriteAllText(Path.Combine(dir, "Series4.csv"), FrenchSeries);
        File.WriteAllText(Path.Combine(dir, "Shot1.csv"), FrenchShot1);

        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var plan = MeasureImport.Read(doc, ImportDevice.LabradarFile, [Path.Combine(dir, "Series4.csv")]);
        var file = Assert.Single(plan.Files);
        Assert.Null(file.Problem);
        Assert.Equal((1, 2), (file.Charges, file.Shots));
        var charge = Assert.Single(plan.Charges);
        Assert.Equal(("V0;V25", "m"), (Uri.UnescapeDataString((string?)charge.Attribute("menu") ?? ""), (string?)charge.Attribute("menuunit")));
        var shots = charge.Elements().Where(e => e.Name.LocalName == "shot").ToList();
        Assert.Equal(["true", ""], shots.Select(s => (string?)s.Attribute("showtrackdiagraminreport") ?? ""));
    }

    // a newer LX firmware's series file: no units row under the header, V-columns with decimals and no unit, spare
    // -1.00 columns; the velocity unit is on the Stats lines above the table (made-up values)
    const string NoUnitsRowSeries = """
        sep=;
        Device ID;LLXA0000000;;

        Series No;005;;
        Total number of shots;0002;;

        Stats - Average;901.50;m/s;
        Stats - Max;902.00;m/s;

        Shot ID;V0;V10.00;V-1.00;V-1.00;Ke0;Ke10.00;Ke-1.00;Ke-1.00;PF10.00;Proj. Weight;Date;Time
        0001;901.00;890.50;-1.00;-1.00;3550.00;3470.00;0.00;0.00;400.00;140.00;2026-12-20;11:02;
        0002;902.00;891.25;-1.00;-1.00;3560.00;3480.00;0.00;0.00;401.00;140.00;2026-12-20;11:03;
        """;

    [Fact]
    public void An_LX_series_file_without_a_units_row_imports_in_metres_per_second()
    {
        string dir = TestHome.NewFolder("import-lx-nounits");
        string lx = Path.Combine(dir, "LX");
        Directory.CreateDirectory(lx);
        File.WriteAllText(Path.Combine(lx, "series5.csv"), NoUnitsRowSeries);

        var files = MeasureImport.FolderFiles(dir, out var problem);
        Assert.Null(problem);
        Assert.Equal([Path.Combine(lx, "series5.csv")], files);

        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var plan = MeasureImport.Read(doc, ImportDevice.LabradarFile, files);
        var file = Assert.Single(plan.Files);
        Assert.Null(file.Problem);
        Assert.Equal((1, 2), (file.Charges, file.Shots));
        var charge = Assert.Single(plan.Charges);
        Assert.Equal(("V0;V10", "m"), (Uri.UnescapeDataString((string?)charge.Attribute("menu") ?? ""), (string?)charge.Attribute("menuunit")));
        var v = charge.Elements().Where(e => e.Name.LocalName == "shot")
            .Select(s => double.Parse(Uri.UnescapeDataString((string?)s.Attribute("velocity") ?? "0"), System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(2, v.Count);
        Assert.InRange(v[0], 900.9, 901.1);   // stored in m/s as the Stats lines say
    }
}
