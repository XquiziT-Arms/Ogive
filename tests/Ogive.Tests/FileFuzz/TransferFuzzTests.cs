using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Store;
using Ogive.Features.Transfer;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A move file that is too big, holds too many parts, leads out of its folder
/// (zip-slip), fails its check, is cut short or holds JSON that does not read is refused with a plain reason, and opening
/// it never writes anything: not beside it, not in the profile.</summary>
public class TransferFuzzTests
{
    static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0);

    static SideStore Store()
    {
        var store = new SideStore(TestHome.NewFolder("r76-fuzz-store"));
        Assert.True(OpticsStore.Open(store).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Fuzz scope" }), out _));
        Assert.True(Handguns.Open(store).Change(f => f.Guns.Add(new Handgun { Id = "h1", Name = "Fuzz pistol" }), out _));
        return store;
    }

    static byte[] Good(SideStore store)
    {
        string move = Path.Combine(TestHome.NewFolder("r76-fuzz-good"), "good" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(store, Path.Combine(store.Folder, "prefs.json"), "", move, false, null, Now));
        return File.ReadAllBytes(move);
    }

    /// <summary>A move file made by hand: the parts given, and a manifest listing them with their true checks unless
    /// <paramref name="manifest"/> is given.</summary>
    static byte[] Zip(IEnumerable<(string Name, byte[] Bytes)> parts, byte[]? manifest = null, CompressionLevel level = CompressionLevel.Optimal)
    {
        var list = parts.ToList();
        manifest ??= JsonSerializer.SerializeToUtf8Bytes(new MoveManifest
        {
            Made = "2026-12-08T09:00:00",
            Parts = list.Select(p => new MovePart { Name = p.Name, Sha256 = LoadHistory.HashOf(p.Bytes), Bytes = p.Bytes.LongLength }).ToList(),
        }, SideStore.Json);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var s = zip.CreateEntry(MoveFile.ManifestName, level).Open()) s.Write(manifest);
            foreach (var (name, bytes) in list)
                using (var s = zip.CreateEntry(name, level).Open()) s.Write(bytes);
        }
        return ms.ToArray();
    }

    static readonly byte[] Optics = Encoding.UTF8.GetBytes("""{"schema":1,"scopes":[{"id":"s9","name":"Hand made"}]}""");

    /// <summary>Opens the bytes from a file in a folder of their own, and through the sheet; both refuse with
    /// <paramref name="reason"/> (any reason when null), and neither the folder nor the profile changes.</summary>
    static void Refused(byte[] bytes, string? reason, string what)
    {
        string folder = TestHome.NewFolder("r76-fuzz-open");
        string path = Path.Combine(folder, "in" + MoveFile.Extension);
        File.WriteAllBytes(path, bytes);
        var store = Store();
        var before = Files(folder).Concat(Files(store.Folder)).ToList();

        Assert.Null(MoveFile.Open(path, null, out var problem));
        Assert.True(problem.Length > 0, what);
        if (reason != null) Assert.True(reason == problem, $"{what}: {problem}");
        Assert.True(Loc.Has(problem), what + ": " + problem);

        var vm = new TransferViewModel { Store = () => store, Prefs = () => new Prefs(), PrefsFile = () => Path.Combine(store.Folder, "prefs.json") };
        Assert.False(vm.OpenMoveFile(path));
        Assert.Contains(Loc.T(problem), vm.Status);
        Assert.False(vm.HasMerge);
        Assert.Equal(before, Files(folder).Concat(Files(store.Folder)).ToList());
    }

    static IEnumerable<string> Files(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => f + ":" + (File.Exists(f) ? LoadHistory.HashOf(File.ReadAllBytes(f)) : "dir"));

    [Fact]
    public void A_hand_made_good_file_opens_so_the_refusals_below_are_for_their_damage_alone()
    {
        Assert.NotNull(MoveFile.Open(Zip([("optics.json", Optics)]), null, out var problem));
        Assert.Equal("", problem);
    }

    [Fact]
    public void Too_big_a_part_or_manifest_or_too_many_parts_is_refused()
    {
        // a side file past the side store's cap: zeros pack small, so the file itself is small
        var huge = new byte[SideStore.MaxBytes + 1];
        Refused(Zip([("optics.json", huge)], level: CompressionLevel.SmallestSize), "Transfer.Bad.TooBig", "a part too big");
        Refused(Zip([("optics.json", Optics)], manifest: new byte[(1 << 20) + 1], level: CompressionLevel.SmallestSize), "Transfer.Bad.TooBig", "a manifest too big");
        // more parts than a move file may hold
        var many = Enumerable.Range(0, MoveFile.MaxParts + 2).Select(i => ($"loads/l{i}.grtload", new byte[] { (byte)'<' }));
        Refused(Zip(many, manifest: "{}"u8.ToArray(), level: CompressionLevel.NoCompression), "Transfer.Bad.TooMany", "too many parts");
    }

    [Fact]
    public void A_part_that_leads_out_of_its_folder_is_refused_and_nothing_lands_anywhere()
    {
        int tried = 0;
        foreach (var name in Corpus.HostileZipNames)
        {
            byte[] bytes;
            try { bytes = Zip([(name, Optics)]); }
            catch (ArgumentException) { continue; }   // a name the zip writer will not even make
            tried++;
            Refused(bytes, "Transfer.Bad.Path", "zip-slip " + name);
        }
        Assert.True(tried >= Corpus.HostileZipNames.Length - 3, tried.ToString(System.Globalization.CultureInfo.InvariantCulture));
        // the same name twice is not two files
        Refused(Zip([("optics.json", Optics), ("optics.json", Optics)]), "Transfer.Bad.Path", "a name twice");
        Refused(Zip([("optics.json", Optics), ("OPTICS.json", Optics)]), null, "a name twice in another case");
    }

    [Fact]
    public void A_part_that_fails_its_check_is_refused()
    {
        // a part changed after the manifest was written
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new MoveManifest { Parts = [new MovePart { Name = "optics.json", Sha256 = LoadHistory.HashOf(Optics), Bytes = Optics.Length }] }, SideStore.Json);
        var changed = (byte[])Optics.Clone();
        changed[^3] = (byte)'X';
        Refused(Zip([("optics.json", changed)], manifest), "Transfer.Bad.Hash", "a changed part");
        // a part the manifest does not list, and a listed part that is not there
        Refused(Zip([("optics.json", Optics), ("handguns.json", "{}"u8.ToArray())], manifest), "Transfer.Bad.Hash", "a part not listed");
        var two = JsonSerializer.SerializeToUtf8Bytes(new MoveManifest { Parts = [new MovePart { Name = "optics.json", Sha256 = LoadHistory.HashOf(Optics), Bytes = Optics.Length }, new MovePart { Name = "handguns.json", Sha256 = "00", Bytes = 2 }] }, SideStore.Json);
        Refused(Zip([("optics.json", Optics)], two), "Transfer.Bad.Hash", "a listed part missing");
        // the right check but the wrong length
        var length = JsonSerializer.SerializeToUtf8Bytes(new MoveManifest { Parts = [new MovePart { Name = "optics.json", Sha256 = LoadHistory.HashOf(Optics), Bytes = 3 }] }, SideStore.Json);
        Refused(Zip([("optics.json", Optics)], length), "Transfer.Bad.Hash", "the wrong length");
        // a manifest from a newer Ogive
        var newer = JsonSerializer.SerializeToUtf8Bytes(new MoveManifest { Schema = MoveFile.Schema + 1, Parts = [new MovePart { Name = "optics.json", Sha256 = LoadHistory.HashOf(Optics), Bytes = Optics.Length }] }, SideStore.Json);
        Refused(Zip([("optics.json", Optics)], newer), "Transfer.Bad.Newer", "a newer file");
    }

    [Fact]
    public void Wrong_JSON_in_the_manifest_or_a_part_is_refused()
    {
        foreach (var bad in new[] { "not json", "[]", "{\"parts\": 3}", "{\"parts\": [null]}", "{\"parts\": [{\"name\": 5}]}", "{\"schema\": \"one\", \"parts\": []}", "{" })
            Refused(Zip([("optics.json", Optics)], Encoding.UTF8.GetBytes(bad)), null, "manifest " + bad);
        Refused(Zip([("optics.json", Optics)], Encoding.UTF8.GetBytes("not json")), "Transfer.Bad.Json", "a manifest that is not JSON");
        // parts whose check is right but whose JSON is wrong for their kind
        foreach (var bad in new[] { "not json", "[1,2]", "\"text\"", "{\"scopes\": 5}", "{\"scopes\": [1, 2]}" })
            Refused(Zip([("optics.json", Encoding.UTF8.GetBytes(bad))]), "Transfer.Bad.Json", "optics " + bad);
        Refused(Zip([("range-journal/w1.jsonl", "not a journal"u8.ToArray())]), "Transfer.Bad.Json", "a journal that does not read");
        Refused(Zip([(MoveFile.SettingsName, "[]"u8.ToArray())]), "Transfer.Bad.Json", "settings that are not an object");
        // no manifest at all
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            using (var s = zip.CreateEntry("optics.json").Open()) s.Write(Optics);
        Refused(ms.ToArray(), "Transfer.Bad.Damaged", "no manifest");
    }

    [Fact]
    public void A_cut_short_or_damaged_file_never_throws_never_writes_and_opens_only_whole()
    {
        var store = Store();
        var good = Good(store);
        Assert.NotNull(MoveFile.Open(good, null, out _));
        string folder = TestHome.NewFolder("r76-fuzz-corpus");
        foreach (var (name, bytes) in Corpus.Bytes(good))
        {
            var content = MoveFile.Open(bytes, null, out var problem);
            if (content == null) { Assert.True(problem.Length > 0 && Loc.Has(problem), name + ": " + problem); continue; }
            // only damage the zip does not see opens (two BOMs ahead, a file twice): its parts are then the good ones
            Assert.Equal(MoveFile.Open(good, null, out _)!.Side.Select(p => LoadHistory.HashOf(p.Bytes)), content.Side.Select(p => LoadHistory.HashOf(p.Bytes)));
        }
        foreach (double f in new[] { 0.1, 0.5, 0.9, 0.999 })
            Refused(good[..(int)(good.Length * f)], null, $"cut at {f:P1}");
        Assert.Empty(Directory.GetFiles(folder));
    }
}
