extern alias shellex;
using System.Text;
using Ogive.Setup;
using shellex::Ogive.ShellEx;

namespace Ogive.Tests.FileFuzz;

/// <summary>The files the Windows pieces read that a user or another program can change. The
/// install list (install-list.json, in a folder the user can write to) decides what an uninstall deletes; a damaged one
/// must never name a file outside the install folder. The load bytes Explorer hands the thumbnail and preview handlers
/// must never throw inside Explorer's process.</summary>
public class WindowsFilesFuzzTests
{
    static byte[] GoodList() => Encoding.UTF8.GetBytes(new InstallList("1.4.0",
        ["Ogive.exe", "Ogive.dll", "Lang/en.json", "Explorer/" + ShellExIds.ComHost, Registration.UninstallerName], true,
        @"C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Ogive.lnk").ToJson());

    [Fact]
    public void A_good_install_list_reads_back_as_it_was_written()
    {
        var list = InstallList.Parse(GoodList())!;
        Assert.Equal("1.4.0", list.Version);
        Assert.Equal(5, list.Files.Count);
        Assert.True(list.ShellEx);
        Assert.EndsWith("Ogive.lnk", list.Shortcut);
    }

    [Fact]
    public void Every_damaged_install_list_is_refused_or_names_only_files_inside_the_folder()
    {
        int refused = 0, read = 0;
        foreach (var (name, bytes) in Corpus.Bytes(GoodList()).Concat(Corpus.Json(GoodList())).Concat(Hostile()))
        {
            InstallList? list;
            try { list = InstallList.Parse(bytes); }
            catch (Exception e) { throw new Xunit.Sdk.XunitException($"{name}: {e.GetType().Name} {e.Message}"); }
            if (list == null) { refused++; continue; }
            read++;
            Assert.True(list.Files.Count <= InstallList.MaxFiles, name);
            foreach (var f in list.Files)
            {
                Assert.Equal(f, Installer.Relative(f));
                Assert.DoesNotContain("..", f.Split('/'));
                Assert.False(Path.IsPathRooted(f), name);
            }
            Assert.NotNull(list.Version);
            Assert.NotNull(list.Shortcut);
        }
        Assert.True(refused > 10 && read > 0, $"{refused} refused, {read} read");
    }

    static IEnumerable<(string, byte[])> Hostile()
    {
        static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
        yield return ("parent folder", B("""{"Files":["../../Windows/system.ini"]}"""));
        yield return ("rooted", B("""{"Files":["C:\\Windows\\win.ini"]}"""));
        yield return ("unc", B("""{"Files":["\\\\server\\share\\x"]}"""));
        yield return ("number file", B("""{"Files":[1]}"""));
        yield return ("files not array", B("""{"Files":"Ogive.exe"}"""));
        yield return ("array root", B("""["Ogive.exe"]"""));
        yield return ("deep", B(new string('[', 100) + new string(']', 100)));
        yield return ("too many files", B("{\"Files\":[" + string.Join(",", Enumerable.Repeat("\"a.dll\"", InstallList.MaxFiles + 1)) + "]}"));
        yield return ("too large", new byte[InstallList.MaxBytes + 1]);
        yield return ("no files", B("""{"Version":"1"}"""));
        yield return ("nul in name", B("""{"Files":["a\u0000b"]}"""));
    }

    [Fact]
    public void Every_damaged_load_Explorer_hands_over_gives_a_curve_or_nothing_and_leaves_no_file()
    {
        string dir = TestHome.NewFolder("thumb-fuzz");
        var good = File.ReadAllBytes(GmpLoads.Path_(GmpLoads.Examples[0]));
        Assert.NotNull(LoadPreview.Read(new MemoryStream(good), dir));
        int none = 0, drawn = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good, 12).Concat(Corpus.Xml(good).Take(24)))
        {
            PreviewData? data;
            try { data = LoadPreview.Read(new MemoryStream(bytes), dir); }
            catch (Exception e) { throw new Xunit.Sdk.XunitException($"{name}: {e.GetType().Name} {e.Message}"); }
            if (data == null) { none++; continue; }
            drawn++;
            Assert.True(data.TimeMs.Length == data.PressureBar.Length && data.TimeMs.Length > 1, name);
            // whatever came back draws without throwing
            Assert.Equal(64 * 48 * 4, CurveRaster.Draw(data, 64, 48, ThumbLook.Light).Length);
            _ = PreviewText.Of(data, name, shellex::Ogive.Setup.SetupLang.Load(typeof(LoadPreview).Assembly, "en", System.Globalization.CultureInfo.InvariantCulture), true);
        }
        Assert.True(none > 10, $"{none} without a curve, {drawn} drawn");
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));   // every private copy deleted
        // larger than GMP reads: refused before it is read whole
        Assert.Null(LoadPreview.Read(new MemoryStream(new byte[Grt.Core.BoundedFile.MaxBytes + 1]), dir));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
    }
}
