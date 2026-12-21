using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Profiles;
using Xunit;

namespace Ogive.Tests;

/// <summary>A deleted profile is kept 30 days and can be brought back (B2); a switch or restart
/// that fails after a locked profile was opened seals it again; a seal holds one copy of the profile, not four
/// or five, in the same format.</summary>
[Collection("Seal")]
public sealed class Round76ProfilesTests
{
    const string Password = Round67ProfilesTests.Password;
    const string Secret = "Bob's secret rifle 7mm";
    static readonly DateTime Day = new(2026, 12, 8);

    static string Stamp(DateTime d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    static ProfileService Service(string name, out string root)
    {
        (root, _) = Round67ProfilesTests.ExistingUser(name);
        return new ProfileService(root) { Today = () => Day };
    }

    static ProfileEntry WithRifle(ProfileService svc, string name, string rifle)
    {
        var p = svc.Create(name, new Prefs(), Day);
        Assert.True(Rifles.Open(new SideStore(svc.FolderOf(p.Id))).Change(f => f.Rifles.Add(new Rifle { Id = "r", Name = rifle }), out _));
        return p;
    }

    static ProfileEntry LockedBob(ProfileService svc)
    {
        var bob = WithRifle(svc, "Bob", Secret);
        Round67ProfilesTests.SaveLoad(Path.Combine(svc.FolderOf(bob.Id), "Loads"), "bob load", "Secret caliber");
        Assert.True(svc.SetPassword(bob.Id, "", null, Password, out var p), p);
        return svc.Read().Profiles.Single(e => e.Id == bob.Id);
    }

    static void AssertSealedFile(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        Assert.True(LockedFile.IsLocked(bytes));
        foreach (var plain in new[] { Secret, "rifles.json", "Secret caliber", "prefs" })
            Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(plain)));
    }

    static void AssertSealed(ProfileService svc, string id)
    {
        Assert.False(Directory.Exists(svc.FolderOf(id)), "a plain folder was left");
        AssertSealedFile(svc.PackOf(id));
        Assert.Empty(Directory.GetDirectories(svc.ProfilesFolder, "*.opening-*"));
        Assert.Empty(Directory.GetFiles(svc.ProfilesFolder, "*" + ProfileService.SealingMark + "*"));
    }

    static string RifleOf(string folder) => new SideStore(folder).PeekGood(Rifles.Kind)!.Rifles.Single().Name;

    // ── B2: a deleted profile is kept 30 days ────────────────────────────────────────────────────────────────

    [Fact]
    public void A_deleted_profile_is_kept_as_a_dated_folder_with_its_data_and_listed_to_bring_back()
    {
        var svc = Service("r76-del", out _);
        var ann = WithRifle(svc, "Ann", "Ann's Tikka");
        Assert.True(svc.Delete(ann.Id, "", null, out var p), p);
        Assert.False(Directory.Exists(svc.FolderOf(ann.Id)));
        Assert.Empty(svc.Read().Profiles);
        string kept = Path.Combine(svc.ProfilesFolder, $"{ann.Id}.deleted-{Stamp(Day)}");
        Assert.Equal("Ann's Tikka", RifleOf(kept));
        var gone = Assert.Single(svc.Deleted());
        Assert.Equal((ann.Id, "Ann", false), (gone.Id, gone.Name, gone.Locked));
        Assert.Equal(Day.AddDays(30), ProfileService.KeptUntil(gone.Disk));
        // deleted again the same day after a bring back: a second copy name, nothing overwritten
        Assert.True(svc.BringBack(ann.Id, null, "Default", out p), p);
        Assert.True(svc.Delete(ann.Id, "", null, out p), p);
        Assert.True(Directory.Exists(kept + "-2") || Directory.Exists(kept));
        Assert.Single(svc.Deleted());
    }

    [Fact]
    public void A_deleted_locked_profile_stays_sealed_even_when_it_was_left_open()
    {
        var svc = Service("r76-del-locked", out _);
        var bob = LockedBob(svc);
        Assert.False(svc.Delete(bob.Id, "", "wrong horse battery", out _));
        Assert.True(svc.Unseal(bob.Id, Password, out var p), p);   // left open by a crash or a failed switch
        File.WriteAllText(Path.Combine(svc.FolderOf(bob.Id), "late.json"), "{\"written\":\"after opening\"}");
        Assert.True(svc.Delete(bob.Id, "", Password, out p), p);
        Assert.False(Directory.Exists(svc.FolderOf(bob.Id)));
        Assert.False(File.Exists(svc.PackOf(bob.Id)));
        string kept = Assert.Single(Directory.GetFileSystemEntries(svc.ProfilesFolder));
        Assert.Equal($"{bob.Id}.deleted-{Stamp(Day)}.locked", Path.GetFileName(kept));
        AssertSealedFile(kept);
        Assert.DoesNotContain(Password, File.ReadAllText(svc.RegistryFile));
        Assert.True(Assert.Single(svc.Deleted()).Locked);
    }

    [Fact]
    public void Bring_back_returns_a_profile_with_its_data_and_a_locked_one_still_sealed_with_its_password()
    {
        var svc = Service("r76-back", out _);
        var ann = WithRifle(svc, "Ann", "Ann's Tikka");
        var bob = LockedBob(svc);
        Assert.True(svc.Delete(ann.Id, "", null, out var p), p);
        Assert.True(svc.Delete(bob.Id, "", Password, out p), p);
        Assert.Equal(2, svc.Deleted().Count);

        Assert.True(svc.BringBack(ann.Id, null, "Default", out p), p);
        Assert.Equal("Ann's Tikka", RifleOf(svc.FolderOf(ann.Id)));
        Assert.Equal("Ann", ProfileService.Find(svc.Read(), ann.Id)!.Name);

        Assert.True(svc.BringBack(bob.Id, null, "Default", out p), p);
        var back = ProfileService.Find(svc.Read(), bob.Id)!;
        Assert.True(back.Locked);
        AssertSealed(svc, bob.Id);
        Assert.False(svc.Unseal(bob.Id, "wrong horse battery", out _));
        Assert.True(svc.Unseal(bob.Id, Password, out p), p);
        Assert.Equal(Secret, RifleOf(svc.FolderOf(bob.Id)));
        Assert.True(svc.Seal(bob.Id));

        Assert.Empty(svc.Deleted());
        Assert.Empty(svc.Read().Deleted);
        Assert.Empty(Directory.GetFileSystemEntries(svc.ProfilesFolder, "*.deleted-*"));
        // nothing to bring back twice
        Assert.False(svc.BringBack(ann.Id, null, "Default", out p));
        Assert.Equal("Profiles.Problem.NotThis", p);
    }

    [Fact]
    public void Bringing_back_a_name_that_is_taken_asks_for_a_new_one_and_overwrites_nothing()
    {
        var svc = Service("r76-taken", out _);
        var ann = WithRifle(svc, "Ann", "Old Ann's Tikka");
        Assert.True(svc.Delete(ann.Id, "", null, out var p), p);
        var ann2 = WithRifle(svc, "ann", "New Ann's Sako");
        var before = Round67ProfilesTests.Snapshot(svc.ProfilesFolder);
        string registry = File.ReadAllText(svc.RegistryFile);

        Assert.False(svc.BringBack(ann.Id, null, "Default", out p));
        Assert.Equal("Profiles.BringBackTaken", p);
        Assert.False(svc.BringBack(ann.Id, "Default", "Default", out p));   // the default profile's name as shown
        Assert.Equal("Profiles.BringBackTaken", p);
        Assert.False(svc.BringBack(ann.Id, "   ", "Default", out p));
        Assert.Equal("Profiles.NameNeeded", p);
        Assert.Equal(before, Round67ProfilesTests.Snapshot(svc.ProfilesFolder));
        Assert.Equal(registry, File.ReadAllText(svc.RegistryFile));

        Assert.True(svc.BringBack(ann.Id, "Ann (old)", "Default", out p), p);
        Assert.Equal("Ann (old)", ProfileService.Find(svc.Read(), ann.Id)!.Name);
        Assert.Equal("Old Ann's Tikka", RifleOf(svc.FolderOf(ann.Id)));
        Assert.Equal("New Ann's Sako", RifleOf(svc.FolderOf(ann2.Id)));
    }

    [Fact]
    public async Task The_sheet_lists_deleted_profiles_and_asks_for_a_new_name_when_one_is_taken()
    {
        Loc.Use("en");
        var svc = Service("r76-sheet", out string root);
        var ann = WithRifle(svc, "Ann", "Old Ann's Tikka");
        var vm = new ProfilesViewModel
        {
            Service = () => svc, InUse = () => "", LoadsOf = id => svc.LoadsOf(id, Path.Combine(root, "Loads")),
            Settings = () => new Prefs(), Today = () => Day,
        };
        vm.Open();
        Assert.False(vm.HasBin);
        vm.Select(vm.Rows.Single(r => r.Id == ann.Id));
        await vm.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(Loc.F("Profiles.DeletedKept", "Ann"), vm.Notice);
        var row = Assert.Single(vm.Bin);
        Assert.True(vm.HasBin);
        Assert.Contains("Ann", row.Spoken);

        vm.NewName = "Ann";
        vm.MakeProfileCommand.Execute(null);
        vm.BringBackCommand.Execute(vm.Bin.Single());
        Assert.True(vm.HasRestoring);
        Assert.Equal("Ann", vm.RestoreName);
        Assert.Equal(Loc.F("Profiles.BringBackTaken", "Ann"), vm.RestoreText);
        Assert.Single(vm.Bin);
        vm.RestoreName = "Ann (old)";
        vm.BringBackRenamedCommand.Execute(null);
        Assert.False(vm.HasRestoring);
        Assert.False(vm.HasBin);
        Assert.Equal(Loc.F("Profiles.BroughtBack", "Ann (old)"), vm.Notice);
        Assert.Equal(ann.Id, vm.Selected!.Id);
        vm.Close();
    }

    [Fact]
    public void A_start_removes_only_deleted_copies_older_than_30_days_and_never_a_live_profile()
    {
        var svc = Service("r76-age", out _);
        var live = WithRifle(svc, "Live", "Live rifle");
        var bob = LockedBob(svc);
        var ann = WithRifle(svc, "Ann", "Ann's Tikka");
        Assert.True(svc.Delete(ann.Id, "", null, out var p), p);
        string pf = svc.ProfilesFolder;
        string Id(int n) => n.ToString("x32");
        string old = Path.Combine(pf, $"{Id(1)}.deleted-{Stamp(Day.AddDays(-31))}");
        string oldLocked = Path.Combine(pf, $"{Id(2)}.deleted-{Stamp(Day.AddDays(-40))}.locked");
        string edge = Path.Combine(pf, $"{Id(3)}.deleted-{Stamp(Day.AddDays(-30))}");
        string edgeLocked = Path.Combine(pf, $"{Id(4)}.deleted-{Stamp(Day.AddDays(-30))}-2.locked");
        string future = Path.Combine(pf, $"{Id(5)}.deleted-{Stamp(Day.AddDays(3))}");
        string odd = Path.Combine(pf, $"{Id(6)}.deleted-someday");
        foreach (var dir in new[] { old, edge, future, odd }) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "a.json"), "{}"); }
        File.WriteAllBytes(oldLocked, [1, 2, 3]);
        File.WriteAllBytes(edgeLocked, [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(pf, $"{Id(7)}{ProfileService.SealingMark}12345678.zip"), [9]);   // a seal cut short

        svc.Start(null);
        Assert.False(Directory.Exists(old));
        Assert.False(File.Exists(oldLocked));
        Assert.True(Directory.Exists(edge) && File.Exists(edgeLocked) && Directory.Exists(future) && Directory.Exists(odd));
        Assert.Empty(Directory.GetFiles(pf, "*" + ProfileService.SealingMark + "*"));
        Assert.Equal("Live rifle", RifleOf(svc.FolderOf(live.Id)));
        AssertSealed(svc, bob.Id);
        Assert.Single(svc.Deleted());   // Ann's, from today

        // 31 days on, Ann's copy goes and profiles.json forgets it; the live ones stay
        svc.Today = () => Day.AddDays(31);
        Assert.Empty(svc.Deleted());
        svc.Start(null);
        Assert.False(Directory.Exists(Path.Combine(pf, $"{ann.Id}.deleted-{Stamp(Day)}")));
        Assert.Empty(svc.Read().Deleted);
        Assert.Equal("Live rifle", RifleOf(svc.FolderOf(live.Id)));
        AssertSealed(svc, bob.Id);
        Assert.Equal(2, svc.Read().Profiles.Count);
    }

    [Fact]
    public void The_default_profile_and_the_one_in_use_cannot_be_deleted()
    {
        var svc = Service("r76-default", out string root);
        var ann = WithRifle(svc, "Ann", "Ann's Tikka");
        var before = Round67ProfilesTests.Snapshot(root);
        Assert.False(svc.Delete("", ann.Id, null, out var p));
        Assert.Equal("Profiles.Problem.NotThis", p);
        Assert.False(svc.Delete(ann.Id, ann.Id, null, out p));
        Assert.Equal("Profiles.Problem.NotThis", p);
        Assert.Equal(before, Round67ProfilesTests.Snapshot(root));
        Assert.Empty(svc.Deleted());
    }

    // ── A failed switch or restart seals again ──────────────────────────────────────────────────────

    [Fact]
    public async Task A_switch_that_fails_after_opening_a_locked_profile_seals_it_again_before_saying_so()
    {
        Loc.Use("en");
        var svc = Service("r76-switch-fail", out string root);
        var bob = LockedBob(svc);
        var vm = new ProfilesViewModel
        {
            Service = () => svc, InUse = () => "", LoadsOf = id => svc.LoadsOf(id, Path.Combine(root, "Loads")),
            Settings = () => new Prefs(), Today = () => Day,
            Restart = _ =>
            {
                Assert.True(Directory.Exists(svc.FolderOf(bob.Id)));   // it was opened for the restart
                throw new InvalidOperationException("the restart could not begin");
            },
        };
        vm.Open();
        vm.Select(vm.Rows.Single(r => r.Id == bob.Id));
        vm.Password = Password;
        bool sealedWhenSaid = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Notice) && vm.Notice == Loc.T("Profiles.Problem.Write"))
                sealedWhenSaid = !Directory.Exists(svc.FolderOf(bob.Id));
        };
        await vm.SwitchCommand.ExecuteAsync(null);
        Assert.True(sealedWhenSaid, "the problem was said before the profile was sealed again");
        AssertSealed(svc, bob.Id);
        Assert.Equal("", svc.Read().Active);
        Assert.Equal("", vm.Password);
        Assert.True(vm.PasswordFocusWanted);
        vm.Close();
    }

    [Fact]
    public void A_restart_that_does_not_start_seals_the_profile_chosen_next()
    {
        var svc = Service("r76-relaunch-fail", out string root);
        var bob = LockedBob(svc);
        foreach (string? exe in new[] { Path.Combine(root, "no such program here"), null, "" })
        {
            Assert.True(svc.Unseal(bob.Id, Password, out var p), p);
            svc.SetActive(bob.Id);
            Assert.True(Directory.Exists(svc.FolderOf(bob.Id)));
            Assert.False(ProfileSession.Relaunch(null, exe, svc));
            AssertSealed(svc, bob.Id);
            Assert.True(svc.Unseal(bob.Id, Password, out p), p);   // still opens with its password, as it was
            Assert.Equal(Secret, RifleOf(svc.FolderOf(bob.Id)));
            Assert.True(svc.Seal(bob.Id));
        }
    }

    // ── One copy, same format ───────────────────────────────────────────────────────────────────────

    /// <summary>ddaa7ff7's seal, as it was: the folder zipped in memory, locked with <see cref="LockedFile.Lock"/>.</summary>
    static byte[] OldSeal(string folder, string key)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(folder, file.FullName).Replace('\\', '/');
                if (rel is ProfileService.KeyFile or ProfileService.TicketFile) continue;
                var entry = zip.CreateEntry(rel, CompressionLevel.Fastest);
                entry.LastWriteTime = file.LastWriteTime;
                using var to = entry.Open();
                using var from = file.OpenRead();
                from.CopyTo(to);
            }
        return LockedFile.Lock(ms.ToArray(), key, LockedFile.MinIterations);
    }

    [Fact]
    public void A_profile_sealed_by_the_old_code_still_opens_and_a_new_seal_opens_with_the_old_reader()
    {
        var svc = Service("r76-old-format", out _);
        var bob = LockedBob(svc);
        string key = ProfileService.UnwrapKey(bob, Password, out _)!;
        Assert.True(svc.Unseal(bob.Id, Password, out var p), p);
        File.WriteAllBytes(svc.PackOf(bob.Id), OldSeal(svc.FolderOf(bob.Id), key));
        Directory.Delete(svc.FolderOf(bob.Id), recursive: true);
        Assert.True(svc.Unseal(bob.Id, Password, out p), p);
        Assert.Equal(Secret, RifleOf(svc.FolderOf(bob.Id)));
        Assert.True(File.Exists(Path.Combine(svc.FolderOf(bob.Id), "Loads", "bob load.grtload")));
        // the new seal writes the same format: the old one-shot reader opens it to a zip of the same files
        Assert.True(svc.Seal(bob.Id));
        var zip = LockedFile.Unlock(File.ReadAllBytes(svc.PackOf(bob.Id)), key, out p);
        Assert.NotNull(zip);
        using var archive = new ZipArchive(new MemoryStream(zip!), ZipArchiveMode.Read);
        Assert.Contains(archive.Entries, e => e.FullName == "rifles.json");
        Assert.DoesNotContain(archive.Entries, e => e.FullName is ProfileService.KeyFile or ProfileService.TicketFile);
    }

    [Fact]
    public void A_seal_round_trips_every_file_and_leaves_no_working_file()
    {
        var svc = Service("r76-round-trip", out _);
        var bob = LockedBob(svc);
        Assert.True(svc.Unseal(bob.Id, Password, out var p), p);
        string folder = svc.FolderOf(bob.Id);
        var noise = RandomNumberGenerator.GetBytes(300_000);
        Directory.CreateDirectory(Path.Combine(folder, "deep", "ünï 漢字"));
        File.WriteAllBytes(Path.Combine(folder, "deep", "ünï 漢字", "noise.bin"), noise);
        File.WriteAllBytes(Path.Combine(folder, "empty.bin"), []);
        var before = Round67ProfilesTests.Snapshot(folder);
        string[] tempBefore = Directory.GetFiles(Path.GetTempPath(), "*" + bob.Id + "*");
        Assert.True(svc.Seal(bob.Id));
        AssertSealed(svc, bob.Id);
        Assert.Equal(tempBefore, Directory.GetFiles(Path.GetTempPath(), "*" + bob.Id + "*"));   // nothing in the system temp folder
        Assert.True(svc.Unseal(bob.Id, Password, out p), p);
        Assert.Equal(before, Round67ProfilesTests.Snapshot(folder));
        Assert.True(svc.Seal(bob.Id));
        AssertSealed(svc, bob.Id);
    }

    [Fact]
    public void A_seal_holds_about_one_copy_of_the_profile_not_four()
    {
        var svc = Service("r76-seal-memory", out _);
        var bob = LockedBob(svc);
        Assert.True(svc.Unseal(bob.Id, Password, out var p), p);
        const int size = 6 << 20;   // incompressible, so the zip is as big as the data
        File.WriteAllBytes(Path.Combine(svc.FolderOf(bob.Id), "big.bin"), RandomNumberGenerator.GetBytes(size));
        long at = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(svc.Seal(bob.Id));
        long sealBytes = GC.GetAllocatedBytesForCurrentThread() - at;
        // ddaa7ff7's seal allocated the zip's growing memory stream, its copy, the locked copy and the read-back copy (> 4x)
        Assert.True(sealBytes < size * 1.6, $"a seal allocated {sealBytes / (1 << 20)} MB for {size / (1 << 20)} MB");
        at = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(svc.Unseal(bob.Id, Password, out p), p);
        long openBytes = GC.GetAllocatedBytesForCurrentThread() - at;
        Assert.True(openBytes < size * 1.6, $"an open allocated {openBytes / (1 << 20)} MB for {size / (1 << 20)} MB");
    }

    [Fact]
    public void Sealing_another_profile_leaves_this_runs_prints_and_the_run_in_uses_seal_clears_them()
    {
        // Lock or Delete of a profile not in use must not take the prints open from the one in use
        var svc = Service("r76-seal-prints", out _);
        var bob = LockedBob(svc);
        string root = TestHome.NewFolder("r76-seal-prints-temp");
        string print = Ogive.Features.Card.CardPdf.PrintPath("card.pdf", root);
        File.WriteAllText(print, "%PDF");
        var ended = Directory.CreateDirectory(Path.Combine(root, TempFiles.PrintPrefix + int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-gone"));

        Assert.True(svc.Unseal(bob.Id, Password, out var p), p);
        Assert.True(svc.Seal(bob.Id));   // another profile: Lock, Delete, a failed switch
        AssertSealed(svc, bob.Id);
        Assert.True(File.Exists(print), "sealing another profile took this run's print");
        Assert.False(Directory.Exists(ended.FullName), "a copy of a run that has ended was left");

        Assert.True(svc.Unseal(bob.Id, Password, out p), p);
        Assert.True(svc.Seal(bob.Id, clearThisRun: true));   // the run ends with the profile in use
        AssertSealed(svc, bob.Id);
        Assert.False(Directory.Exists(Path.GetDirectoryName(print)), "the run's own print was left beside a sealed profile");
    }
}
