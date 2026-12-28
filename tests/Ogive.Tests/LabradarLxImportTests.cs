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
}
