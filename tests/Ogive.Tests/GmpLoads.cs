using System.Reflection;
using Xunit;

namespace Ogive.Tests;

/// <summary>GMP's own example loads, read in place from its checkout (GmpRoot).</summary>
static class GmpLoads
{
    public static string Root { get; } = typeof(GmpLoads).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .First(a => a.Key == "GmpRoot").Value!;

    /// <summary>Whether GMP's checkout carries its validation loads (GMP's public repository does not).</summary>
    public static bool Present => Directory.Exists(Path.Combine(Root, "validation", "loads"));

    /// <summary>GMP's validation loads. GMP's public repository does not carry them, so a test that reads one skips
    /// (Assert.Skip) in a checkout without them instead of failing.</summary>
    public static string Folder
    {
        get
        {
            string folder = Path.Combine(Root, "validation", "loads");
            if (!Directory.Exists(folder)) Assert.Skip("GMP's validation loads are not in this GMP checkout (" + folder + ")");
            return folder;
        }
    }

    public static string Path_(string name) => Path.Combine(Folder, name);

    /// <summary>Three loads of different cartridges, bullets and powders.</summary>
    public static readonly string[] Examples =
    [
        "000 6.5 CM 144 H4350.grtload",
        "000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload",
        "003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload",
    ];

    public static IEnumerable<TheoryDataRow<string>> ExampleRows() => Examples.Select(e => new TheoryDataRow<string>(e));
}
