using System.Diagnostics;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Ogive's program zips carry the Database folder GMP ships, copied from GMP's
/// bundled-database at package time, and Ogive finds it at the place GMP gives its own: after the plain files the user
/// imported in GMP. The source zip and the repository never hold any of it.</summary>
public sealed class ShippedDatabaseTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "package.sh"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/package.sh");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), .. parts]));

    static void Plain(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "propellant.xml"), "<x/>");
    }

    [Fact]
    public void The_shipped_folder_comes_after_the_one_imported_in_GMP_and_before_GMP_folders_near_Ogive()
    {
        string root = TestHome.NewFolder("shipped");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Downloads", "Ogive-13.13.0-win-x64", "Ogive")).FullName;
        string appData = Directory.CreateDirectory(Path.Combine(root, "AppData", "GRTMultiPlatform")).FullName;
        string shipped = Database.ShippedFolder(ogive);
        Assert.Equal(Path.Combine(ogive, "Database"), shipped);
        Assert.Equal(Path.Combine(ogive, ReloadingDb.PlainFolderName), shipped);

        // no Database folder beside Ogive (a build from source): it is not named
        Assert.DoesNotContain(shipped, Database.Candidates(null, ogive, appData));

        Plain(shipped);
        string gmp = Directory.CreateDirectory(Path.Combine(root, "Downloads", "GMP")).FullName;
        File.WriteAllText(Path.Combine(gmp, "GRTMultiPlatform.exe"), "");
        var found = Database.Candidates(null, ogive, appData).ToList();
        // the user's own file beside Ogive first, then the shipped folder, then the GMP folders around
        Assert.Equal(Path.Combine(ogive, Database.FileName), found[0]);
        Assert.Equal(shipped, found[1]);
        Assert.True(found.IndexOf(shipped) < found.IndexOf(Path.Combine(gmp, Database.FileName)));

        // An old import in GMP (no Edit database marker) is skipped now that the shipped folder is there
        string imported = ReloadingDb.PlainFolder(appData);
        Plain(imported);
        found = Database.Candidates(null, ogive, appData).ToList();
        Assert.DoesNotContain(imported, found);
        Assert.Equal([Path.Combine(ogive, Database.FileName), shipped], found.Take(2));

        // a chosen GMP folder and an explicit path still go first; an explicit path is the only place
        Assert.Equal(["/somewhere/else.db"], Database.Candidates("/somewhere/else.db", ogive, appData));
    }

    [Fact]
    public void On_a_Mac_the_shipped_folder_is_inside_the_bundle()
    {
        string root = TestHome.NewFolder("shipped-mac");
        string macOs = Directory.CreateDirectory(Path.Combine(root, "Ogive", "Ogive.app", "Contents", "MacOS")).FullName;
        Plain(Path.Combine(macOs, "Database"));
        var found = Database.Candidates(null, macOs + Path.DirectorySeparatorChar, Path.Combine(root, "none")).ToList();
        Assert.Contains(Path.Combine(macOs + Path.DirectorySeparatorChar, "Database"), found);
        // and not beside Ogive.app, where the READ MEs are
        Assert.DoesNotContain(Path.Combine(root, "Ogive", "Database"), found);
    }

    [Fact]
    public void Package_sh_copies_GMPs_bundled_database_before_the_Mac_bundle_is_made_and_signed()
    {
        string package = Read("packaging", "package.sh");
        Assert.Contains("shipped_db=\"${GmpRoot}bundled-database\"", package);
        int copy = package.IndexOf("cp -R \"$shipped_db\" \"$stage/Ogive/Database\"", StringComparison.Ordinal);
        Assert.True(copy > 0);
        // before the program moves into Ogive.app (so it moves with it) and before any codesign
        Assert.True(copy < package.IndexOf("mkdir -p \"$stage/MacOS\"", StringComparison.Ordinal));
        Assert.True(copy < package.IndexOf("codesign --force", StringComparison.Ordinal));
        // nothing else rides along: only the four tables and pictures/*.jpg, and the zip holds exactly that list
        Assert.Contains("grep -v -E '^((caliber|image|projectile|propellant)\\.xml|pictures/[^/]+\\.jpg)$'", package);
        Assert.Contains("[ \"$db_have\" = \"$db_want\" ]", package);
        Assert.Contains("db_in=Ogive/Ogive.app/Contents/MacOS/Database/", package);
        Assert.Contains("db_in=Ogive/Database/", package);
        // setup.sh lets it through only where package.sh's Windows line does
        string setup = Read("packaging", "setup.sh");
        Assert.Contains("allowed=$(sed -n", setup);
        Assert.Contains("grep -v -E \"$allowed\" | grep -i -E \"$must_not\"", setup);
    }

    [Fact]
    public void The_repository_holds_none_of_the_database()
    {
        if (!File.Exists("/usr/bin/git") && !File.Exists("/opt/homebrew/bin/git")) { Assert.Skip("no git"); return; }
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, WorkingDirectory = Root() };
        start.ArgumentList.Add("ls-files");
        using var run = Process.Start(start)!;
        var files = run.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        run.WaitForExit();
        if (run.ExitCode != 0) { Assert.Skip("not a git checkout"); return; }
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, f => f.Contains("Database/", StringComparison.OrdinalIgnoreCase)
            || f.Contains("bundled-database", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith("/caliber.xml", StringComparison.Ordinal) || f.EndsWith("/projectile.xml", StringComparison.Ordinal)
            || f.EndsWith("/propellant.xml", StringComparison.Ordinal) || f.EndsWith("/image.xml", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_language_credits_John_Perry_with_his_caution_and_says_the_database_comes_with_Ogive()
    {
        var view = XDocument.Parse(Read("src", "Ogive", "Features", "About", "AboutView.axaml"));
        Assert.Contains(view.Descendants(), e => (string?)e.Attribute("Text") == "{l:T About.PowderPictures}");
        var en = Loc.Texts("en");
        Assert.Contains("Never use them to identify an unknown powder", en["About.PowderPictures"]);
        foreach (var (code, _) in Loc.Languages)
        {
            var t = Loc.Texts(code);
            foreach (var key in new[] { "About.PowderPictures", "Guide.database.Body", "Readme.DbIntro" })
                Assert.True(t[key].Contains("John Perry", StringComparison.Ordinal), $"{code} {key}");
            foreach (var key in new[] { "Guide.database.Body", "Readme.DbIntro" })
                Assert.True(t[key].Contains("Charlie", StringComparison.Ordinal), $"{code} {key}");
            if (code == "en") continue;
            foreach (var key in new[] { "About.PowderPictures", "Guide.database.Body", "Readme.DbIntro", "Readme.Db3", "Readme.DbNone",
                         "Library.NoDatabaseFoundPutYour", "Shell.TheDatabaseOfGordonsReloading", "About.XquizitArmsOgiveIsNot" })
                Assert.True(t[key] != en[key], $"{code} {key} is still English");
        }
    }

    // The old import in GMP's folder, marked or not, with and without a shipped folder
    [Fact]
    public void An_unmarked_import_in_GMP_is_skipped_when_Ogive_has_its_own_Database_folder()
    {
        string root = TestHome.NewFolder("shipped-old-import");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Ogive")).FullName;
        string appData = Directory.CreateDirectory(Path.Combine(root, "AppData", "GRTMultiPlatform")).FullName;
        string shipped = Database.ShippedFolder(ogive);
        string imported = ReloadingDb.PlainFolder(appData);
        Plain(shipped);
        Plain(imported);
        var found = Database.Candidates(null, ogive, appData).ToList();
        Assert.DoesNotContain(imported, found);
        Assert.Equal(shipped, found[1]);
        // Ogive renames nothing in GMP's folder
        Assert.True(File.Exists(Path.Combine(imported, "propellant.xml")));
        Assert.False(Directory.Exists(Path.Combine(appData, "Database imported before 0.1.439")));
        // a folder GMP moved aside is never a candidate
        Plain(Path.Combine(appData, "Database imported before 0.1.439"));
        Assert.DoesNotContain(Database.Candidates(null, ogive, appData), p => p.Contains("imported before"));
        // the user's own file beside Ogive still goes first
        Assert.Equal(Path.Combine(ogive, Database.FileName), found[0]);
    }

    [Fact]
    public void A_copy_made_with_Edit_database_in_GMP_stays_first()
    {
        string root = TestHome.NewFolder("shipped-edited");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Ogive")).FullName;
        string appData = Directory.CreateDirectory(Path.Combine(root, "AppData", "GRTMultiPlatform")).FullName;
        string shipped = Database.ShippedFolder(ogive);
        string edited = ReloadingDb.PlainFolder(appData);
        Plain(shipped);
        Plain(edited);
        File.WriteAllText(Path.Combine(edited, GordonsSide.EditedMarker), "2026-12-15");
        Assert.Equal([Path.Combine(ogive, Database.FileName), edited, shipped],
            Database.Candidates(null, ogive, appData).Take(3));
    }

    [Fact]
    public void An_unmarked_import_in_GMP_is_used_when_Ogive_has_no_Database_folder()
    {
        string root = TestHome.NewFolder("shipped-none");
        string ogive = Directory.CreateDirectory(Path.Combine(root, "Ogive")).FullName;
        string appData = Directory.CreateDirectory(Path.Combine(root, "AppData", "GRTMultiPlatform")).FullName;
        string imported = ReloadingDb.PlainFolder(appData);
        Plain(imported);
        Assert.Equal([Path.Combine(ogive, Database.FileName), imported], Database.Candidates(null, ogive, appData).Take(2));
    }
}
