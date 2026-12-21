using System.Text;
using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>The moving-in wizard reads files it did not write. Ogive's own reader of Gordon's
/// Reloading Tool's cfg never throws on a damaged one, and a damaged table, BNP1 powders file, session or cfg in a
/// made-up setup is reported and skipped: looking and copying never throw for it and never change the originals.</summary>
public class MoveInFuzzTests
{
    static byte[] GoodCfg()
    {
        var sb = new StringBuilder("[GordonsReloadingTool][3.0.0][CFG]\r\n");
        sb.Append("WindowLeft = 10\r\nValueUnits = system=imperial;velocity=m/s\r\nGuiLanguage = de\r\n");
        for (int i = 0; i < 40; i++) sb.Append($"ColorPreset{i} = {i},{i * 3},{i * 7}\r\n");
        sb.Append("UnitConvWinHeigh  t = 9\r\n");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    static IEnumerable<(string Name, byte[] Bytes)> CfgVariants()
    {
        byte[] good = GoodCfg();
        foreach (var v in Corpus.Bytes(good)) yield return v;
        yield return ("header only", Encoding.UTF8.GetBytes("[GordonsReloadingTool][][CFG]"));
        yield return ("header with a long version", Encoding.UTF8.GetBytes("[GordonsReloadingTool][" + new string('9', 5000) + "][CFG]\nA = 1"));
        yield return ("a value of 1 MB", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\nA = " + new string('x', 1 << 20)));
        yield return ("100 000 keys", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\n" + string.Concat(Enumerable.Range(0, 100_000).Select(i => $"K{i} = {i}\n"))));
        yield return ("NUL in a line", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\nValueUnits = sys\0tem=imperial\n"));
        yield return ("only equals signs", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\n=\n==\n= =\n"));
        yield return ("CR only line ends", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\rValueUnits = system=imperial\r"));
        yield return ("units junk", Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\nValueUnits = ;;;=;system=;velocity=furlongs;" + new string(';', 10000) + "\n"));
    }

    [Fact]
    public void The_cfg_reader_never_throws_and_keeps_its_limits()
    {
        int read = 0;
        foreach (var (name, bytes) in CfgVariants())
        {
            var cfg = GordonsCfg.Parse(Encoding.UTF8.GetString(bytes));
            if (cfg == null) continue;
            read++;
            Assert.True(cfg.Version.Length <= 64, name);
            Assert.True(cfg.Count >= 0, name);
            if (cfg.Get("ValueUnits") is { } units)
            {
                Assert.True(units.Length <= GordonsCfg.MaxValue, name);
                Assert.DoesNotContain('\0', units);
                MoveIn.IsImperial(UnitSet.Parse(units));       // GMP's reader of the value: never throws either
            }
            foreach (var key in new[] { "A", "WindowLeft", "GuiLanguage", "UnitConvWinHeigh  t", "" }) cfg.Get(key);
        }
        Assert.True(read > 5);                                // some variants still carry the header
        Assert.Equal(new string('x', GordonsCfg.MaxValue), GordonsCfg.Parse("[GordonsReloadingTool][3][CFG]\nA = " + new string('x', 1 << 20))!.Get("A"));
    }

    [Fact]
    public void A_cfg_too_big_to_be_one_is_not_read_into_memory()
    {
        string path = Path.Combine(TestHome.NewFolder("movein-bigcfg"), GordonsCfg.FileName);
        using (var f = File.Create(path))
        {
            f.Write(Encoding.UTF8.GetBytes("[GordonsReloadingTool][3][CFG]\n"));
            f.SetLength(GordonsCfg.MaxBytes + 1);
        }
        Assert.ThrowsAny<IOException>(() => GordonsCfg.Read(path));
    }

    /// <summary>A made-up GMP user folder: a gun table, a BNP1 powder and a session.</summary>
    static string GmpFolder(string root)
    {
        string user = Path.Combine(root, "GRTMultiPlatform");
        Directory.CreateDirectory(user);
        UserDb.WriteFile("gun", [MadeUpSetups.Gun("Range rifle"), MadeUpSetups.Gun("Hunter")], Path.Combine(user, "gun.xml"));
        UserDb.WriteFile("projectile", [MadeUpSetups.Bullet("Maker", "B 140")], Path.Combine(user, "projectile.xml"));
        MadeUpSetups.Powder(user, "P 1");
        LastOpen.Write(Path.Combine(user, PortableStart.SessionFile), MadeUpSetups.Session());
        return user;
    }

    /// <summary>Every variant of one file, in a fresh copy of the setup: scan and copy never throw, the report has text,
    /// and the originals stay byte for byte and time for time as they were.</summary>
    static void Survives(Func<string, string> setup, string file, IEnumerable<(string Name, byte[] Bytes)> variants, MoveInKind kind)
    {
        string scratch = TestHome.NewFolder("movein-fuzz-scratch");
        int n = 0;
        foreach (var (name, bytes) in variants)
        {
            string root = TestHome.NewFolder("movein-fuzz");
            string folder = setup(root);
            File.WriteAllBytes(Path.Combine(folder, file), bytes);
            string before = MadeUpSetups.Fingerprint(root);
            MoveInSetup? s = null;
            try
            {
                s = MoveIn.Scan(new MoveInPlace(folder, kind), scratch, TestContext.Current.CancellationToken);
                if (s != null)
                {
                    Assert.All(s.Found.Concat(s.Skipped), note => Assert.False(string.IsNullOrWhiteSpace(note.Text), name));
                    Assert.True(s.Settings.ChronoDistanceM is null or > 0 and <= Prefs.MaxChronoDistanceM, name);
                    var r = MoveIn.Copy(s, new MoveInChoice(), Path.Combine(TestHome.NewFolder("movein-fuzz-to"), "c"), TestHome.NewFolder("movein-fuzz-loads"));
                    Assert.True(r.Entries >= 0 && r.Powders >= 0, name);
                }
            }
            catch (Exception e) { Assert.Fail($"{file}, {name}: {e.GetType().Name}: {e.Message}"); }
            finally { if (s != null) MoveIn.Forget([s]); }
            Assert.True(before == MadeUpSetups.Fingerprint(root), $"{file}, {name}: the original changed");
            try { Directory.Delete(root, true); } catch (IOException) { }
            n++;
        }
        Assert.True(n > 20);
    }

    static byte[] GoodBytes(string file)
    {
        string folder = GmpFolder(TestHome.NewFolder("movein-fuzz-good"));
        return File.ReadAllBytes(Path.Combine(folder, file));
    }

    [Fact]
    public void A_damaged_table_is_skipped_and_the_original_stays()
    {
        byte[] good = GoodBytes("gun.xml");
        Survives(GmpFolder, "gun.xml", Corpus.Bytes(good, 12).Concat(Corpus.Xml(good)), MoveInKind.Gmp);
    }

    [Fact]
    public void A_damaged_powders_file_is_skipped_and_the_original_stays()
    {
        byte[] good = GoodBytes("bnp1-powders.json");
        Survives(GmpFolder, "bnp1-powders.json", Corpus.Bytes(good, 12).Concat(Corpus.Json(good)), MoveInKind.Gmp);
    }

    [Fact]
    public void A_damaged_session_is_skipped_and_the_original_stays()
    {
        byte[] good = GoodBytes(PortableStart.SessionFile);
        Survives(GmpFolder, PortableStart.SessionFile, Corpus.Bytes(good, 12).Concat(Corpus.Json(good)), MoveInKind.Gmp);
    }

    [Fact]
    public void A_damaged_cfg_is_skipped_and_the_original_stays()
    {
        Survives(root => MadeUpSetups.Gordons(root), GordonsCfg.FileName, CfgVariants().Where(v => v.Bytes.Length < 2_000_000), MoveInKind.Gordons);
    }
}
