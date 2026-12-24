using Grt.Core.Import;
using Ogive.Core;
using Ogive.Core.Portable;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Import sheet opens on the chronograph chosen last time, not always on Caldwell.</summary>
[Collection("Language")]
public sealed class Review1322ImportTests
{
    [Fact]
    public void The_import_sheet_opens_on_the_device_chosen_last_time()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        string load = Path.Combine(TestHome.NewFolder("rv1322-import"), "Import load.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        Assert.True(shell.OpenPath(load, quiet: true));

        // the first time: Caldwell, the first, as before
        shell.OpenImport();
        Assert.Equal(ImportDevice.Caldwell, shell.Imports.Device?.Kind.Device);
        Assert.Equal("", shell.Prefs.ImportDevice);

        // the user picks another; closed and opened again, it is the one shown
        shell.Imports.Device = shell.Imports.Devices.Single(d => d.Kind.Device == ImportDevice.MagnetoSpeed);
        Assert.Equal(nameof(ImportDevice.MagnetoSpeed), shell.Prefs.ImportDevice);
        shell.Imports.Close();
        shell.OpenImport();
        Assert.Equal(ImportDevice.MagnetoSpeed, shell.Imports.Device?.Kind.Device);
        shell.Imports.Close();

        // files dropped from another device still open on that device
        shell.OpenImport(ImportDevice.ProChrono, []);
        Assert.Equal(ImportDevice.ProChrono, shell.Imports.Device?.Kind.Device);
        shell.Imports.Close();

        // a name this Ogive does not know (or a number) falls back to Caldwell
        foreach (var odd in new[] { "Chronotron 9000", "42" })
        {
            shell.Prefs.ImportDevice = odd;
            shell.OpenImport();
            Assert.Equal(ImportDevice.Caldwell, shell.Imports.Device?.Kind.Device);
            shell.Imports.Close();
        }

        // the choice travels with the other settings of how Ogive works
        Assert.Contains(nameof(Prefs.ImportDevice), MoveFile.TravellingSettings);
    }
}
