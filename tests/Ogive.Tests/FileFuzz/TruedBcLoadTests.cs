using Grt.Core;
using Ogive.Core;

namespace Ogive.Tests.FileFuzz;

/// <summary>A load trued in GMP keeps its trued BC through Ogive: the projectile's truedbc, truedbcmodel, truedbcmethod,
/// truedbcdate and truedbcbullet inputs (GMP's LoadTruedBc, listed in the "GMP fields" note) come back from an open and a
/// save unchanged, and an edit elsewhere leaves them as they were.</summary>
public class TruedBcLoadTests
{
    static readonly string[] Names =
        [LoadTruedBc.BcName, LoadTruedBc.ModelName, LoadTruedBc.MethodName, LoadTruedBc.DateName, LoadTruedBc.BulletName];

    /// <summary>An example load trued the way GMP trues one, saved by GMP's own writer.</summary>
    static string TruedInGmp(string example, string dir, bool g7, string method)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(example));
        Assert.Null(LoadTruedBc.Read(doc));
        Assert.True(LoadTruedBc.Set(doc, new TruedBc(g7 ? 0.2871 : 0.5634, g7, method, "2027-01-01")));
        string file = Path.Combine(dir, "trued-in-gmp.grtload");
        GrtLoadFile.Save(doc, file);
        return file;
    }

    static Dictionary<string, string?> Kept(LoadDocument doc) =>
        Names.ToDictionary(n => n, n => doc.Get(LoadTruedBc.Section, n));

    [Theory]
    [MemberData(nameof(Examples))]
    public void A_load_trued_in_GMP_opens_and_saves_in_Ogive_to_the_same_bytes(string example)
    {
        string dir = TestHome.NewFolder("trued-bc");
        string gmp = TruedInGmp(example, dir, g7: true, LoadTruedBc.Speeds), ogive = Path.Combine(dir, "saved-by-ogive.grtload");
        var was = GrtLoadFile.Open(gmp);
        Assert.All(Names, n => Assert.False(string.IsNullOrEmpty(was.Get(LoadTruedBc.Section, n))));
        // GMP's writer lists them in its "GMP fields" note (kept escaped in the file), so Gordon's carries them too
        string text = File.ReadAllText(gmp);
        Assert.Contains(Uri.EscapeDataString(GmpFields.NoteTitle), text);
        Assert.Contains(Uri.EscapeDataString("Trued BC: 0.2871"), text);

        using (var s = LoadSession.Open(gmp)) s.Save(ogive);

        Assert.Equal(File.ReadAllBytes(gmp), File.ReadAllBytes(ogive));
        var now = GrtLoadFile.Open(ogive);
        Assert.Equal(Kept(was), Kept(now));
        Assert.Equal(LoadTruedBc.Read(was), LoadTruedBc.Read(now));
        Assert.Equal(new TruedBc(0.2871, true, LoadTruedBc.Speeds, "2027-01-01"), LoadTruedBc.Read(now));
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void An_edit_in_Ogive_leaves_the_trued_BC_as_GMP_kept_it(string example)
    {
        string dir = TestHome.NewFolder("trued-bc-edit");
        string gmp = TruedInGmp(example, dir, g7: false, LoadTruedBc.Drops), ogive = Path.Combine(dir, "edited.grtload");
        var was = GrtLoadFile.Open(gmp);

        using (var s = LoadSession.Open(gmp))
        {
            s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.97);
            s.Save(ogive);
        }

        var now = GrtLoadFile.Open(ogive);
        Assert.Equal(Kept(was), Kept(now));
        Assert.Equal(new TruedBc(0.5634, false, LoadTruedBc.Drops, "2027-01-01"), LoadTruedBc.Read(now));
        // the file Ogive wrote is one GMP would write again unchanged
        string again = Path.Combine(dir, "again.grtload");
        GrtLoadFile.Save(now, again);
        Assert.Equal(File.ReadAllBytes(ogive), File.ReadAllBytes(again));
    }

    public static IEnumerable<TheoryDataRow<string>> Examples() => GmpLoads.ExampleRows();
}
