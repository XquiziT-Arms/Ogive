using Grt.Core;

namespace Ogive.Tests;

/// <summary>An entry whose file lists a field twice (his Kriek bullets list the
/// maker first and an empty one later) keeps the first, as UserEntry.Get reads it. The fix is in GMP's Grt.Core, which
/// Ogive compiles; Ogive reads the plain Database folder with it. Ported from GMP's GordonsSideTests.</summary>
public class DuplicateFieldTests
{
    [Fact]
    public void A_projectile_with_the_maker_listed_twice_keeps_the_first_on_Gordons_side()
    {
        string folder = ReloadingDb.PlainFolder(TestHome.NewFolder("gordons283"));
        ReloadingDb.StartEmpty(folder);
        using var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        var side = new GordonsSide(folder);
        var bullet = UserEntry.FromRaw([("mname", "Kriek%20Bullets"), ("pname", "K140"), ("mode", "userfile"), ("mname", "")]);
        Assert.Equal("Kriek Bullets", bullet.Get("mname"));

        var added = Assert.Single(side.Add("projectile", [bullet]));

        Assert.True(db.ReloadFolder());
        Assert.Equal("Kriek Bullets", db.Entry("projectile", long.Parse(added.Get("id"))).Get("mname"));
        var row = Assert.Single(UserDbFile.Read(Path.Combine(folder, "projectile.xml")), e => e.Entry.Get("pname") == "K140").Entry;
        Assert.Single(row.Names, n => n.Equals("mname", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_plain_file_with_a_field_listed_twice_loads_its_first_value()
    {
        string folder = TestHome.NewFolder("plain283");
        ReloadingDb.StartEmpty(folder);
        var row = UserEntry.FromRaw([("id", "5"), ("mname", "Kriek"), ("pname", "K140"), ("MNAME", "")]);
        File.WriteAllBytes(Path.Combine(folder, "projectile.xml"), UserDbFile.Encode(UserDbFile.Write([("projectile", row)])));

        using var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        Assert.Equal("Kriek", db.Entry("projectile", 5).Get("mname"));
    }
}
