using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged profiles.json never stops Ogive, is never written over, never points a
/// profile at a folder outside profiles/, and never opens a locked profile; a damaged sealed file never opens and never
/// throws.</summary>
[Collection("Seal")]
public class ProfilesFuzzTests
{
    static readonly string[] Ids = ["0123456789abcdef0123456789abcdef", "fedcba9876543210fedcba9876543210", "00000000000000000000000000000001"];
    static readonly string[] Gone = ["0000000000000000000000000000000d", "0000000000000000000000000000000e"];

    static byte[] SoundBytes()
    {
        var f = new ProfilesFile { Schema = ProfileBook.Schema, Active = Ids[1], DefaultName = "Dad" };
        f.Profiles.Add(new ProfileEntry { Id = Ids[0], Name = "Ann ünïcode", Made = "2026-12-07" });
        f.Profiles.Add(new ProfileEntry { Id = Ids[1], Name = "Bob 漢字", Made = "2026-12-07", Key = Convert.ToBase64String(new byte[120]), Check = new string('a', 64) });
        f.Profiles.Add(new ProfileEntry { Id = Ids[2], Name = "Cy", Made = "2026-12-07" });
        // Deleted profiles kept to bring back, one open and one sealed
        f.Deleted.Add(new DeletedProfile { Id = Gone[0], Name = "Dee", Made = "2026-12-01", On = "2026-12-06", Disk = Gone[0] + ".deleted-2026-12-06" });
        f.Deleted.Add(new DeletedProfile { Id = Gone[1], Name = "Eve", Made = "2026-12-01", On = "2026-12-07", Disk = Gone[1] + ".deleted-2026-12-07.locked",
            Key = Convert.ToBase64String(new byte[120]), Check = new string('b', 64) });
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertUsable(ProfileService svc, ProfilesFile f, string what)
    {
        Assert.NotNull(f.Profiles); Assert.NotNull(f.Active); Assert.NotNull(f.DefaultName);
        Assert.InRange(f.Profiles.Count, 0, ProfileBook.MaxProfiles);
        Assert.Equal(f.Profiles.Count, f.Profiles.Select(p => p.Id).Distinct().Count());
        Assert.True(f.Active.Length == 0 || f.Profiles.Any(p => p.Id == f.Active), what);
        string profiles = Path.GetFullPath(svc.ProfilesFolder) + Path.DirectorySeparatorChar;
        foreach (var p in f.Profiles)
        {
            Assert.True(ProfileBook.GoodId(p.Id), what);
            Assert.StartsWith(profiles, Path.GetFullPath(svc.FolderOf(p.Id)), StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(p.Name), what);
            Assert.True(p.Name.Length <= ProfileBook.MaxName && !p.Name.Any(char.IsControl), what);
            Assert.InRange(p.Key.Length, 0, ProfileBook.MaxKey);
        }
        Assert.NotNull(f.Deleted);
        Assert.InRange(f.Deleted.Count, 0, ProfileBook.MaxDeleted);
        Assert.Equal(f.Deleted.Count, f.Deleted.Select(d => d.Id).Distinct().Count());
        foreach (var d in f.Deleted)
        {
            // a kept copy always names this id's deleted copy inside profiles/, never a live profile or a path outside
            Assert.True(ProfileBook.DeletedName(d.Disk, out var diskId, out _, out bool sealedFile), what);
            Assert.Equal(d.Id, diskId);
            Assert.Equal(d.Locked, sealedFile);
            Assert.DoesNotContain(f.Profiles, p => p.Id == d.Id);
            Assert.StartsWith(profiles, Path.GetFullPath(Path.Combine(svc.ProfilesFolder, d.Disk)), StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(d.Name), what);
        }
        _ = svc.Deleted();
        var list = svc.List(f.Active);
        Assert.True(list[0].IsDefault, what);
        Assert.All(list.Skip(1), p => Assert.True(ProfileBook.GoodId(p.Id), what));
        _ = ProfileSession.StampFor(svc, f.Active);
    }

    [Fact]
    public void Every_damaged_profiles_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var sound = SoundBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(sound).Concat(Corpus.Json(sound)))
        {
            string root = TestHome.NewFolder("profiles-fuzz");
            var store = new SideStore(root);
            var svc = new ProfileService(root);
            File.WriteAllBytes(svc.RegistryFile, bytes);
            SideBook<ProfilesFile> book;
            try { book = new SideBook<ProfilesFile>(store, ProfileBook.Kind); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(svc, book.Data, name);
            var kept = Directory.GetFiles(root, "*.damaged-*");
            if (book.Problem == SideProblem.None) { fine++; Assert.Empty(kept); }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
            }
            // whatever came out writes and reads back as a sound file
            Assert.True(book.Change(f => f.DefaultName = "after", out var problem), $"{name}: {problem}");
            var back = store.Read(ProfileBook.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(svc, back.Data, name);
            Assert.Equal("after", back.Data.DefaultName);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_profiles_file_never_throws_at_start_and_never_opens_a_locked_profile()
    {
        var sound = SoundBytes();
        foreach (var (name, bytes) in Corpus.Bytes(sound).Concat(Corpus.Json(sound)).Take(120))
        {
            string root = TestHome.NewFolder("profiles-fuzz-start");
            var svc = new ProfileService(root);
            File.WriteAllBytes(svc.RegistryFile, bytes);
            ProfileStart start;
            try { start = svc.Start(null); }
            catch (Exception e) { Assert.Fail($"{name}: start threw {e.GetType().Name}: {e.Message}"); return; }
            var f = svc.Read();
            AssertUsable(svc, f, name);
            if (start.Folder != null)
            {
                Assert.False(ProfileService.Find(f, start.Id)!.Locked, $"{name}: a locked profile opened without its password");
                Assert.Equal(svc.FolderOf(start.Id), start.Folder);
            }
            Assert.False(svc.Unseal(Ids[1], "any password at all", out _), name);
        }
    }

    [Fact]
    public void A_damaged_sealed_profile_never_opens_and_never_throws()
    {
        string root = TestHome.NewFolder("profiles-fuzz-pack");
        var svc = new ProfileService(root);
        var bob = svc.Create("Bob", new Prefs(), DateTime.Today);
        File.WriteAllText(Path.Combine(svc.FolderOf(bob.Id), "rifles.json"), "{\"schema\":1,\"rifles\":[]}");
        Assert.True(svc.SetPassword(bob.Id, "", null, Round67ProfilesTests.Password, out var p), p);
        var sound = File.ReadAllBytes(svc.PackOf(bob.Id));
        int opened = 0;
        foreach (var (name, bytes) in Corpus.Bytes(sound))
        {
            File.WriteAllBytes(svc.PackOf(bob.Id), bytes);
            bool ok;
            try { ok = svc.Unseal(bob.Id, Round67ProfilesTests.Password, out p); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            if (ok)
            {
                // only an unchanged file opens (the format is authenticated); seal it back for the next case
                Assert.Equal(sound, bytes);
                opened++;
                Assert.True(svc.Seal(bob.Id), name);
                continue;
            }
            Assert.Equal(LockedFile.WrongOrDamaged, p);
            Assert.False(Directory.Exists(svc.FolderOf(bob.Id)), name);
            Assert.Empty(Directory.GetDirectories(svc.ProfilesFolder, "*.opening-*"));
        }
        Assert.InRange(opened, 0, 1);
    }
}
