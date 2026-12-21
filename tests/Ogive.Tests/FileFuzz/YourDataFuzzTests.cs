using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>Every file the Your data sheet reads, damaged every way the corpus knows. The load
/// history's index and the sheet's settings read as something usable and are kept beside it; a damaged kept copy of a
/// version is refused calmly; a damaged bundle or backup is refused whole, never changed, and writes nothing.</summary>
public class YourDataFuzzTests
{
    static HistoryFile GoodHistory()
    {
        var f = new HistoryFile { Schema = LoadHistory.Schema };
        for (int i = 0; i < 3; i++)
        {
            var r = new LoadVersions { Load = LoadLinks.Of($"/loads/load {i} ünïcode.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) };
            for (int v = 0; v < 3; v++)
                r.Versions.Add(new LoadVersion
                {
                    Id = $"v{i}{v}", Saved = $"2026-12-0{v + 1}T10:00:00.0000000Z", Hash = LoadHistory.HashOf([(byte)i, (byte)v]),
                    Bytes = 2, How = v == 2 ? LoadHistory.HowRestored : LoadHistory.HowSaved, From = v == 2 ? $"v{i}0" : "",
                });
            f.Loads.Add(r);
        }
        return f;
    }

    static void AssertUsable(HistoryFile f, string what)
    {
        Assert.NotNull(f.Loads);
        foreach (var r in f.Loads)
        {
            Assert.NotNull(r.Load);
            Assert.False(string.IsNullOrEmpty(r.Load.Path), what);
            _ = LoadLinks.FingerprintOf(r.Load);
            Assert.NotNull(r.Versions);
            Assert.InRange(r.Versions.Count, 0, LoadHistory.MaxVersions);
            Assert.Equal(r.Versions.Count, r.Versions.Select(v => v.Id).Distinct().Count());
            foreach (var v in r.Versions)
            {
                Assert.False(string.IsNullOrEmpty(v.Id), what);
                Assert.NotNull(v.Saved); Assert.NotNull(v.Hash); Assert.NotNull(v.How); Assert.NotNull(v.From);
                Assert.True(v.Bytes >= 0, what);
                _ = v.When;
            }
        }
    }

    /// <summary>Opens a side file written as <paramref name="bytes"/>, checks the store's promise (usable, damaged copy kept
    /// beside it, what is written next reads back good), and returns the book.</summary>
    static void Fuzz<T>(SideKind<T> kind, Func<SideStore, SideBook<T>> open, byte[] good, Action<T, string> usable, Action<T> change, string tag)
        where T : SideDoc, new()
    {
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder(tag));
            File.WriteAllBytes(store.PathOf(kind.Name), bytes);
            SideBook<T> book;
            try { book = open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            usable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            // A file past the size limit is set aside as too big, not damaged
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None) { fine++; Assert.Empty(kept); }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
            }
            Assert.True(book.Change(change, out var problem), $"{name}: {problem}");
            var back = store.Read(kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            usable(back.Data, name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void Every_damaged_load_history_reads_as_something_usable_and_is_kept_beside_it() =>
        Fuzz(LoadHistory.Kind, LoadHistory.Open, JsonSerializer.SerializeToUtf8Bytes(GoodHistory(), SideStore.Json), AssertUsable,
            f => f.Loads.Add(new LoadVersions { Load = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("c", "b", "p", "after")) }), "history-fuzz");

    [Fact]
    public void Every_damaged_your_data_settings_file_reads_as_something_usable_and_is_kept_beside_it() =>
        Fuzz(Backups.Kind, Backups.Open, JsonSerializer.SerializeToUtf8Bytes(new YourDataFile { Schema = Backups.Schema, KeepBackups = 7, AutoBackup = false }, SideStore.Json),
            (f, what) => Assert.InRange(f.KeepBackups, Backups.MinKeep, Backups.MaxKeep), f => f.KeepBackups = 3, "yourdata-fuzz");

    [Fact]
    public void A_damaged_kept_copy_of_a_version_is_refused_without_a_throw()
    {
        string path = Path.Combine(GmpLoads.Folder, GmpLoads.Examples[0]);
        byte[] load = File.ReadAllBytes(path);
        var store = new SideStore(TestHome.NewFolder("blob-fuzz"));
        string hash = LoadHistory.Put(store, load);
        string blob = LoadHistory.BlobPath(store, hash);
        byte[] good = File.ReadAllBytes(blob);
        var version = new LoadVersion { Id = "v", Hash = hash, Bytes = load.LongLength };
        int refused = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Append(("a gzip of other bytes", Gzip(Encoding.UTF8.GetBytes("<x/>"))))
                     .Append(("a gzip bomb", Gzip(new byte[LoadHistory.MaxLoadBytes + 1]))))
        {
            File.WriteAllBytes(blob, bytes);
            byte[]? back;
            try { back = LoadHistory.Get(store, hash); _ = LoadHistory.OpenVersion(store, version); }
            catch (Exception e) { Assert.Fail($"{name}: threw {e.GetType().Name}: {e.Message}"); return; }
            if (back == null) refused++;
            else Assert.Equal(load, back);   // damage only in the gzip header leaves the same bytes
            Assert.Equal(bytes, File.ReadAllBytes(blob));
            Assert.Empty(Directory.GetFiles(store.Folder, ".ogive-open-*"));
        }
        Assert.True(refused > 20, $"{refused} refused");
        // a hash that names no file, or is not a hash at all
        Assert.Null(LoadHistory.Get(store, new string('0', 64)));
        Assert.Null(LoadHistory.Get(store, "../../etc/passwd"));
        Assert.Null(LoadHistory.OpenVersion(store, new LoadVersion { Hash = "" }));
    }

    static byte[] Gzip(byte[] bytes)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(bytes);
        return ms.ToArray();
    }

    static byte[] Zip(params (string Name, byte[] Bytes)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries) Backups.Add(zip, name, bytes);
        return ms.ToArray();
    }

    static Dictionary<string, byte[]> Entries(byte[] zipBytes)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); });
    }

    static (string Name, byte[] Bytes)[] With(Dictionary<string, byte[]> entries, string name, byte[]? bytes) =>
        [.. entries.Where(e => e.Key != name).Select(e => (e.Key, e.Value)), .. bytes == null ? Array.Empty<(string, byte[])>() : [(name, bytes)]];

    /// <summary>Damaged zips of a good one: byte damage, then entries changed inside a zip that still reads.</summary>
    static IEnumerable<(string Name, byte[] Bytes)> ZipCorpus(byte[] good, string manifest, string part)
    {
        foreach (var c in Corpus.Bytes(good)) yield return ("bytes: " + c.Name, c.Bytes);
        var e = Entries(good);
        yield return ("no manifest", Zip(With(e, manifest, null)));
        yield return ("manifest not JSON", Zip(With(e, manifest, Encoding.UTF8.GetBytes("{nope"))));
        yield return ("manifest null", Zip(With(e, manifest, Encoding.UTF8.GetBytes("null"))));
        yield return ("manifest an array", Zip(With(e, manifest, Encoding.UTF8.GetBytes("[]"))));
        yield return ("a part changed after its hash", Zip(With(e, part, [.. e[part], (byte)' '])));
        yield return ("a part missing", Zip(With(e, part, null)));
        yield return ("an extra file", Zip([.. e.Select(x => (x.Key, x.Value)), ("evil.exe", [1, 2, 3])]));
        yield return ("a path out of the folder", Zip([.. e.Select(x => (x.Key, x.Value)), ("../brass-lots.json", Encoding.UTF8.GetBytes("{}"))]));
        yield return ("an absolute path", Zip([.. e.Select(x => (x.Key, x.Value)), ("/tmp/brass-lots.json", Encoding.UTF8.GetBytes("{}"))]));
        yield return ("a part twice", Zip([.. e.Select(x => (x.Key, x.Value)), (part, e[part])]));
        yield return ("a part far too large", Zip(With(e, part, new byte[SideStore.MaxBytes + 1])));
        yield return ("too many entries", Zip([.. e.Select(x => (x.Key, x.Value)), .. Enumerable.Range(0, 300).Select(i => ($"x{i}.json", new byte[] { (byte)'{', (byte)'}' }))]));
        if (part.EndsWith(".json", StringComparison.Ordinal))
            foreach (var c in Corpus.Json(e[part]).Take(30)) yield return ("part JSON: " + c.Name, Zip(With(e, part, c.Bytes)));
        else
        {
            // a damaged load whose manifest names its bytes truly: it passes the hash and must fail GMP's own reader
            foreach (var c in Corpus.Xml(e[part]).Take(30))
            {
                var m = JsonSerializer.Deserialize<BundleManifest>(e[manifest], SideStore.Json)!;
                m.Sha256 = LoadHistory.HashOf(c.Bytes);
                m.Bytes = c.Bytes.LongLength;
                yield return ("load XML: " + c.Name, Zip([.. With(e, part, c.Bytes).Where(x => x.Name != manifest), (manifest, JsonSerializer.SerializeToUtf8Bytes(m, SideStore.Json))]));
            }
        }
        foreach (var c in Corpus.Json(e[manifest]).Take(30)) yield return ("manifest JSON: " + c.Name, Zip(With(e, manifest, c.Bytes)));
    }

    static string SampleLoad(string folder)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        s.SetBase(Fields.Charge, 0.0028);
        string path = Path.Combine(folder, "Fuzz.grtload");
        s.Save(path);
        return path;
    }

    [Fact]
    public void Every_damaged_bundle_is_refused_or_reads_whole_and_is_never_changed()
    {
        var src = new SideStore(TestHome.NewFolder("bundle-fuzz-src"));
        string load = SampleLoad(TestHome.NewFolder("loads"));
        var link = LoadLinks.Of(load, LoadLinks.Read(load)!);
        Assert.True(BrassLots.Open(src).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lotA", Name = "Lot A", Cartridge = "6.5 Test", Count = 50 });
            f.Uses.Add(new BrassUse { Lot = "lotA", Load = link });
        }, out _));
        string goodPath = Path.Combine(TestHome.NewFolder("bundles"), "good" + Bundles.Extension);
        Bundles.Write(Bundles.Gather(src, File.ReadAllBytes(load), load, LoadLinks.Read(load)!), goodPath);
        byte[] good = File.ReadAllBytes(goodPath);
        Assert.NotNull(Bundles.Read(goodPath, TestHome.NewFolder("scratch"), out _));

        string dir = TestHome.NewFolder("bundle-fuzz");
        string scratch = TestHome.NewFolder("bundle-fuzz-scratch");
        int refused = 0, read = 0;
        foreach (var (name, bytes) in ZipCorpus(good, "manifest.json", "brass-lots.json")
                     .Concat(ZipCorpus(good, "manifest.json", "load.grtload").Where(c => !c.Name.StartsWith("bytes: ", StringComparison.Ordinal))))
        {
            string path = Path.Combine(dir, "b" + Bundles.Extension);
            File.WriteAllBytes(path, bytes);
            BundleContent? c;
            string problem;
            try { c = Bundles.Read(path, scratch, out problem); }
            catch (Exception e) { Assert.Fail($"{name}: read threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
            Assert.Empty(Directory.GetFileSystemEntries(scratch));
            if (c == null) { refused++; Assert.True(Loc.Has(problem), $"{name}: {problem}"); continue; }
            read++;
            if (!name.StartsWith("load XML: ", StringComparison.Ordinal)) Assert.Equal(File.ReadAllBytes(load), c.Load);
            Assert.NotNull(LoadHistory.OpenBytes(TestHome.NewFolder("bundle-fuzz-open"), c.Load));
            Assert.Equal(c.FileName, Bundles.SafeName(c.FileName));
            // what reads imports cleanly into an empty store
            var dst = new SideStore(TestHome.NewFolder("bundle-fuzz-dst"));
            string dest = Path.Combine(TestHome.NewFolder("bundle-fuzz-out"), c.FileName);
            Bundles.Import(dst, c, dest);
            Assert.Equal(c.Load, File.ReadAllBytes(dest));
            Assert.Equal(SideProblem.None, dst.Read(BrassLots.Kind).Problem);
        }
        Assert.True(refused > 40 && read > 0, $"{refused} refused, {read} read");
    }

    [Fact]
    public void Every_damaged_backup_is_refused_and_restores_nothing()
    {
        var store = new SideStore(TestHome.NewFolder("backup-fuzz"));
        Assert.True(BrassLots.Open(store).Change(f => f.Lots.Add(new BrassLot { Id = "lotA", Name = "Lot A", Count = 5 }), out _));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "p", Name = "Plan" }), out _));
        string goodPath = Backups.Make(store, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))!;
        byte[] good = File.ReadAllBytes(goodPath);
        Assert.NotNull(Backups.Check(goodPath, out _));
        File.Delete(goodPath);
        var sides = Backups.SideFiles(store).ToDictionary(p => p, File.ReadAllBytes);

        string dir = TestHome.NewFolder("backup-fuzz-files");
        int refused = 0, passed = 0;
        foreach (var (name, bytes) in ZipCorpus(good, "manifest.json", "brass-lots.json"))
        {
            string path = Path.Combine(dir, Backups.Prefix + "2026-12-01-000000.zip");
            File.WriteAllBytes(path, bytes);
            RestoreResult? r;
            try { r = Backups.Restore(store, path, out var problem); if (r == null) Assert.True(Loc.Has(problem), $"{name}: {problem}"); }
            catch (Exception e) { Assert.Fail($"{name}: restore threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.Equal(bytes, File.ReadAllBytes(path));
            if (r == null)
            {
                refused++;
                foreach (var (p, b) in sides) Assert.Equal(b, File.ReadAllBytes(p));
                Assert.False(Directory.Exists(Backups.Folder(store)) && Backups.List(store).Count > 0, $"{name}: a refused backup made a backup");
            }
            else
            {
                passed++;   // byte damage that left a zip with the same files (its header only)
                foreach (var (p, b) in sides) Assert.Equal(b, File.ReadAllBytes(p));
                foreach (var b in Backups.List(store)) File.Delete(b.Path);
            }
        }
        Assert.True(refused > 40, $"{refused} refused, {passed} passed");
    }
}
