using System.Text;
using System.Text.Json.Nodes;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged open-data folder never stops Ogive and never writes anything. Whatever its
/// manifest.json holds, the check gives back a problem or a folder whose every side file reads as its kind, throws
/// nothing and changes no file; a damaged side file that still matches its manifest entry is refused, or reads and comes
/// in byte for byte.</summary>
public class OpenDataFuzzTests
{
    static readonly DateTime When = new(2026, 12, 7, 10, 0, 0);

    static string Exported(string name)
    {
        var store = new SideStore(TestHome.NewFolder(name + "-store"));
        foreach (var kind in SideKinds.All.Take(6))
            File.WriteAllBytes(store.PathOf(kind.Name), Round61Samples.Rich(kind));
        return OpenData.Export(new(store, null, null, null), TestHome.NewFolder(name + "-out"), When, "test").Folder;
    }

    static Dictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != OpenData.ManifestName)
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => LoadHistory.HashOf(File.ReadAllBytes(f)));

    [Fact]
    public void A_damaged_manifest_is_refused_or_reads_and_nothing_is_written()
    {
        string folder = Exported("w61-fuzz-manifest");
        string manifest = Path.Combine(folder, OpenData.ManifestName);
        byte[] good = File.ReadAllBytes(manifest);
        var before = Snapshot(folder);
        int n = 0;
        foreach (var (what, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            File.WriteAllBytes(manifest, bytes);
            var c = OpenData.Check(folder, out string problem);
            if (c == null) Assert.False(string.IsNullOrEmpty(problem), what);
            else
            {
                Assert.Equal("", problem);
                foreach (var (name, side) in c.SideFiles)
                    Assert.True(SideKinds.ByFile(name) is not { } k || k.Reads(side), $"{what}: {name} reads");
            }
            n++;
        }
        Assert.True(n > 50);
        Assert.Equal(before, Snapshot(folder));
    }

    [Fact]
    public void A_damaged_side_file_that_matches_its_hash_is_refused_or_comes_in_byte_for_byte()
    {
        string folder = Exported("w61-fuzz-side");
        var kind = SideKinds.All[0];
        string manifest = Path.Combine(folder, OpenData.ManifestName);
        string goodManifest = File.ReadAllText(manifest);
        string side = Path.Combine(folder, "data", kind.FileName);
        byte[] good = File.ReadAllBytes(side);
        int n = 0, accepted = 0;
        foreach (var (what, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            if (bytes.LongLength > SideStore.MaxBytes) continue;
            File.WriteAllBytes(side, bytes);
            var m = JsonNode.Parse(goodManifest)!.AsObject();
            var entry = m["files"]!.AsArray().Single(f => (string?)f!["path"] == "data/" + kind.FileName)!;
            entry["sha256"] = LoadHistory.HashOf(bytes);
            entry["bytes"] = bytes.LongLength;
            File.WriteAllBytes(manifest, Encoding.UTF8.GetBytes(m.ToJsonString()));
            var c = OpenData.Check(folder, out string problem);
            if (c == null) { Assert.Equal("YourData.Open.Damaged", problem); n++; continue; }
            Assert.True(kind.Reads(bytes), what);
            var to = new SideStore(TestHome.NewFolder($"w61-fuzz-side-to-{n++}"));
            OpenData.Import(new(to, null, null, null), c, When);
            Assert.Equal(bytes, File.ReadAllBytes(to.PathOf(kind.Name)));
            accepted++;
        }
        Assert.True(n > 50);
        Assert.True(accepted > 0, "some damage still reads (an extra field, a removed one)");
    }
}
