using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Paper;
using Ogive.Features.Profiles;
using Xunit;
using CL = Ogive.Core.Store.Checklists;

namespace Ogive.Tests;

/// <summary>Profiles on one computer. The default profile is the data Ogive always had, untouched
/// (an upgrade sees no change); every other profile is a folder of its own, so nothing crosses between them; a copy is the
/// only way anything moves, and it is one undo step; a profile with a password is sealed at rest (the locked
/// format) and opens only with the password, a one-time ticket or not at all.</summary>
[Collection("Seal")]
public sealed class Round67ProfilesTests
{
    internal const string Password = "correct horse battery";

    internal static string SaveLoad(string folder, string name, string caliber = "6.5 Test")
    {
        Directory.CreateDirectory(folder);
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", caliber);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    /// <summary>Every file under a folder with its bytes (for "nothing changed").</summary>
    internal static Dictionary<string, string> Snapshot(string folder, bool ownOnly = false) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !ownOnly || !Path.GetRelativePath(folder, f).StartsWith("profiles" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => Convert.ToHexString(File.ReadAllBytes(f)));

    /// <summary>An existing user's data folder: settings, a rifle, a lot, a checklist and a load.</summary>
    internal static (string Root, string Loads) ExistingUser(string name = "w66-user")
    {
        string root = TestHome.NewFolder(name), loads = Path.Combine(root, "Loads");
        new Prefs { Imperial = false, Language = "de", Theme = "light", Recent = [new RecentLoad("/somewhere/old.grtload", "Old", "6.5", "", "", 0, 0, 0, 0, [], DateTime.Today)] }.Save(Path.Combine(root, "prefs.json"));
        var store = new SideStore(root);
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle { Id = "r1", Name = "Tikka of the main profile" }), out _));
        Assert.True(LotsData.Open(store).Change(f => f.Lots.Add(new Lot { Id = "l1", Product = "H4350", Number = "1234", Stock = "s9" }), out _));
        Assert.True(CL.Open(store).Change(f => f.Lists.Add(new Checklist { Id = "c1", Name = "Loading", Steps = [CL.NewStep("Powder")] }), out _));
        SaveLoad(loads, "main load");
        return (root, loads);
    }

    // ── an upgrade sees no change ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void An_upgrade_with_no_profiles_file_changes_nothing_and_writes_nothing()
    {
        var (root, loads) = ExistingUser("w66-upgrade");
        var before = Snapshot(root);
        var svc = new ProfileService(root);
        foreach (bool owner in new[] { true, false })
        {
            var start = svc.Start(null, owner);
            Assert.Equal("", start.Id);
            Assert.Null(start.Folder);   // AppPaths.DataFolder stays the folder it always was
            Assert.Equal("", start.AskUnlock);
        }
        Assert.False(svc.Any);
        Assert.Single(svc.List(""));
        Assert.Equal("", ProfileSession.StampFor(svc, ""));   // prints as they always were
        Assert.Equal(loads, svc.LoadsOf("", loads));
        Assert.Equal(root, svc.FolderOf(""));
        Assert.Equal(before, Snapshot(root));
        Assert.False(File.Exists(svc.RegistryFile));
        // the app as it runs the tests: no profile, its data folder is the one it always used
        Assert.Null(AppPaths.Profile);
        Assert.Equal(AppPaths.Root, AppPaths.DataFolder);
        // the list of profiles is never one profile's data: not backed up, not restored, not copied
        Assert.False(Backups.IsSideName("profiles.json"));
    }

    [Fact]
    public void Making_profiles_never_touches_the_default_profiles_files()
    {
        var (root, _) = ExistingUser("w66-default");
        var before = Snapshot(root);
        var svc = new ProfileService(root);
        var ann = svc.Create("Ann", Prefs.Load(Path.Combine(root, "prefs.json")), new DateTime(2026, 12, 7));
        var bob = svc.Create("Bob", new Prefs(), new DateTime(2026, 12, 7));
        svc.Rename(ann.Id, "Ann B");
        svc.Rename("", "Dad");
        svc.SetActive(bob.Id);
        svc.Delete(ann.Id, bob.Id, null, out _);
        var after = Snapshot(root);
        foreach (var (file, bytes) in before) Assert.Equal(bytes, after[file]);   // prefs.json's keys and every side file as they were
        Assert.All(after.Keys.Except(before.Keys), f => Assert.True(f is "profiles.json" or "profiles.json.bak" || f.StartsWith("profiles" + Path.DirectorySeparatorChar), f));
    }

    // ── each profile its own ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_profile_is_a_folder_of_its_own_with_the_look_and_units_but_none_of_the_data()
    {
        var (root, loads) = ExistingUser("w66-own");
        var svc = new ProfileService(root);
        var from = Prefs.Load(Path.Combine(root, "prefs.json"));
        from.LoadsFolder = loads;
        var ann = svc.Create("  Ann\u0000\n ", from, new DateTime(2026, 12, 7));
        Assert.Equal("Ann", ann.Name);
        Assert.True(ProfileBook.GoodId(ann.Id));
        string folder = svc.FolderOf(ann.Id);
        Assert.Equal(Path.Combine(root, "profiles", ann.Id), folder);
        var prefs = Prefs.Load(Path.Combine(folder, "prefs.json"));
        Assert.False(prefs.Imperial);
        Assert.Equal("de", prefs.Language);
        Assert.Equal("light", prefs.Theme);
        Assert.Equal("", prefs.LoadsFolder);   // never the other profile's loads
        Assert.Empty(prefs.Recent);
        Assert.True(prefs.TourDone);
        // nothing of the default profile is there
        Assert.Empty(ProfileShare.Items(folder, svc.LoadsOf(ann.Id, loads)));
        Assert.Equal(Path.Combine(folder, "Loads"), svc.LoadsOf(ann.Id, loads));
        // what Ann writes stays Ann's
        Assert.True(Rifles.Open(new SideStore(folder)).Change(f => f.Rifles.Add(new Rifle { Id = "ra", Name = "Ann's rifle" }), out _));
        Assert.DoesNotContain(new SideStore(root).PeekGood(Rifles.Kind)!.Rifles, r => r.Id == "ra");
        Assert.DoesNotContain(new SideStore(folder).PeekGood(Rifles.Kind)!.Rifles, r => r.Id == "r1");
        // the next start uses Ann's folder; prints name her
        svc.SetActive(ann.Id);
        var start = svc.Start(null);
        Assert.Equal(ann.Id, start.Id);
        Assert.Equal(folder, start.Folder);
        Assert.Equal("Ann", ProfileSession.StampFor(svc, ann.Id));
        Assert.NotEqual("", ProfileSession.StampFor(svc, ""));
        svc.Rename("", "Dad");
        Assert.Equal("Dad", ProfileSession.StampFor(svc, ""));
        Assert.Equal(new[] { "", ann.Id }, svc.List(ann.Id).Select(p => p.Id));
        Assert.True(svc.List(ann.Id)[1].Active);
    }

    [Fact]
    public void The_default_profile_and_the_one_in_use_are_never_deleted()
    {
        var (root, _) = ExistingUser("w66-delete");
        var svc = new ProfileService(root);
        var ann = svc.Create("Ann", new Prefs(), DateTime.Today);
        Assert.False(svc.Delete("", ann.Id, null, out var p1));
        Assert.Equal("Profiles.Problem.NotThis", p1);
        Assert.False(svc.Delete(ann.Id, ann.Id, null, out _));
        Assert.True(Directory.Exists(svc.FolderOf(ann.Id)));
        Assert.True(svc.Delete(ann.Id, "", null, out _));
        Assert.False(Directory.Exists(svc.FolderOf(ann.Id)));
        Assert.Empty(svc.Read().Profiles);
        Assert.Throws<ArgumentException>(() => svc.FolderOf("../escape"));
        Assert.Throws<ArgumentException>(() => svc.SetActive("0123456789abcdef0123456789abcdef"));
    }

    // ── locked profiles stay locked ──────────────────────────────────────────────────────────────────────────

    const string Secret = "Bob's secret rifle 7mm";

    static (ProfileService Svc, ProfileEntry Bob, string Folder) LockedBob(string name)
    {
        var (root, _) = ExistingUser(name);
        var svc = new ProfileService(root);
        var bob = svc.Create("Bob", new Prefs(), DateTime.Today);
        string folder = svc.FolderOf(bob.Id);
        Assert.True(Rifles.Open(new SideStore(folder)).Change(f => f.Rifles.Add(new Rifle { Id = "rb", Name = Secret }), out _));
        SaveLoad(Path.Combine(folder, "Loads"), "bob load", "Secret caliber");
        Assert.False(svc.SetPassword(bob.Id, "", null, "short", out var p));
        Assert.Equal("Profiles.Problem.Short", p);
        Assert.True(svc.SetPassword(bob.Id, "", null, Password, out p), p);
        return (svc, svc.Read().Profiles.Single(), folder);
    }

    static void AssertSealed(ProfileService svc, string id, string folder)
    {
        Assert.False(Directory.Exists(folder));
        byte[] pack = File.ReadAllBytes(svc.PackOf(id));
        foreach (var plain in new[] { Secret, "rifles.json", "Secret caliber", "prefs" })
            Assert.Equal(-1, pack.AsSpan().IndexOf(Encoding.UTF8.GetBytes(plain)));
        Assert.Empty(Directory.GetDirectories(svc.ProfilesFolder, "*.opening-*"));
    }

    [Fact]
    public void A_profile_given_a_password_is_sealed_at_once_and_opens_only_with_it()
    {
        var (svc, bob, folder) = LockedBob("w66-lock");
        Assert.True(bob.Locked);
        AssertSealed(svc, bob.Id, folder);
        string registry = File.ReadAllText(svc.RegistryFile);
        Assert.DoesNotContain(Password, registry);
        Assert.DoesNotContain(Secret, registry);
        // a wrong password opens nothing, deletes nothing
        Assert.False(svc.CheckPassword(bob.Id, "wrong horse battery", out _));
        Assert.False(svc.Unseal(bob.Id, "wrong horse battery", out var problem));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        Assert.False(svc.Delete(bob.Id, "", "wrong horse battery", out _));
        Assert.False(svc.Delete(bob.Id, "", null, out _));
        Assert.False(svc.RemovePassword(bob.Id, "wrong horse battery", out _));
        Assert.False(svc.SetPassword(bob.Id, "", "wrong horse battery", "another password", out _));
        AssertSealed(svc, bob.Id, folder);
        // the right one opens it as it was
        Assert.True(svc.Unseal(bob.Id, Password, out problem), problem);
        Assert.Equal(Secret, new SideStore(folder).PeekGood(Rifles.Kind)!.Rifles.Single().Name);
        Assert.Single(ProfileShare.Items(folder, Path.Combine(folder, "Loads")), i => i.Kind == ShareKind.Load);
        // a start without a ticket (a crash, a switch elsewhere) seals it again
        svc.Start(null);
        AssertSealed(svc, bob.Id, folder);
    }

    [Fact]
    public void A_locked_profile_in_use_opens_at_start_only_with_its_one_time_ticket()
    {
        var (svc, bob, folder) = LockedBob("w66-ticket");
        // chosen but not opened: the start uses the default profile and asks; nothing of Bob's is opened
        svc.SetActive(bob.Id);
        var start = svc.Start(null);
        Assert.Equal(("", (string?)null, bob.Id), (start.Id, start.Folder, start.AskUnlock));
        Assert.Equal("", svc.Read().Active);
        AssertSealed(svc, bob.Id, folder);

        // the switch: opened with the password, a ticket for the next start
        Assert.True(svc.Unseal(bob.Id, Password, out _));
        string ticket = svc.IssueTicket(bob.Id);
        svc.SetActive(bob.Id);
        Assert.Equal(64, ticket.Length);
        start = svc.Start(ticket);
        Assert.Equal((bob.Id, folder, ""), (start.Id, start.Folder, start.AskUnlock));
        Assert.True(Directory.Exists(folder));
        Assert.False(File.Exists(Path.Combine(folder, ProfileService.TicketFile)));   // used up

        // the same ticket again (a copied environment) opens nothing
        start = svc.Start(ticket);
        Assert.Equal(bob.Id, start.AskUnlock);
        AssertSealed(svc, bob.Id, folder);

        // a wrong ticket, and an old one, open nothing
        foreach (bool old in new[] { false, true })
        {
            Assert.True(svc.Unseal(bob.Id, Password, out _));
            string good = svc.IssueTicket(bob.Id);
            svc.SetActive(bob.Id);
            if (old) File.SetLastWriteTimeUtc(Path.Combine(folder, ProfileService.TicketFile), DateTime.UtcNow - ProfileService.TicketLife - TimeSpan.FromMinutes(1));
            start = svc.Start(old ? good : new string('0', 64));
            Assert.Equal(bob.Id, start.AskUnlock);
            AssertSealed(svc, bob.Id, folder);
        }
    }

    [Fact]
    public void A_second_Ogive_that_does_not_own_the_data_seals_nothing_writes_nothing_and_opens_no_locked_profile()
    {
        var (svc, bob, folder) = LockedBob("w66-second");
        Assert.True(svc.Unseal(bob.Id, Password, out _));
        string ticket = svc.IssueTicket(bob.Id);
        svc.SetActive(bob.Id);
        var registry = File.ReadAllBytes(svc.RegistryFile);
        var start = svc.Start(ticket, owner: false);
        Assert.Equal(("", (string?)null, bob.Id), (start.Id, start.Folder, start.AskUnlock));
        Assert.True(Directory.Exists(folder));   // the running Ogive's, left alone
        Assert.Equal(registry, File.ReadAllBytes(svc.RegistryFile));
    }

    [Fact]
    public void A_password_is_changed_with_the_current_one_and_taken_away_with_it()
    {
        var (svc, bob, folder) = LockedBob("w66-change");
        Assert.True(svc.SetPassword(bob.Id, "", Password, "a brand new password", out var p), p);
        Assert.False(svc.CheckPassword(bob.Id, Password, out _));
        Assert.True(svc.CheckPassword(bob.Id, "a brand new password", out _));
        AssertSealed(svc, bob.Id, folder);   // the data stays sealed with the same key
        Assert.True(svc.RemovePassword(bob.Id, "a brand new password", out p), p);
        Assert.False(svc.Read().Profiles.Single().Locked);
        Assert.True(Directory.Exists(folder));
        Assert.False(File.Exists(svc.PackOf(bob.Id)));
        Assert.False(File.Exists(Path.Combine(folder, ProfileService.KeyFile)));
        Assert.Equal(Secret, new SideStore(folder).PeekGood(Rifles.Kind)!.Rifles.Single().Name);
        // the default profile never takes a password
        Assert.False(svc.SetPassword("", "", null, Password, out p));
        Assert.Equal("Profiles.Problem.NotThis", p);
    }

    [Fact]
    public void A_locked_profile_is_deleted_only_with_its_password_and_only_its_sealed_copy_is_kept()
    {
        // A deleted profile is kept 30 days to bring back; a locked one stays sealed as one file
        var (svc, bob, folder) = LockedBob("w66-delete-locked");
        Assert.True(svc.Delete(bob.Id, "", Password, out var p), p);
        Assert.False(Directory.Exists(folder));
        Assert.False(File.Exists(svc.PackOf(bob.Id)));
        string kept = Assert.Single(Directory.GetFileSystemEntries(svc.ProfilesFolder));
        Assert.Equal($"{bob.Id}.deleted-{DateTime.Now:yyyy-MM-dd}.locked", Path.GetFileName(kept));
        byte[] sealedCopy = File.ReadAllBytes(kept);
        foreach (var plain in new[] { Secret, "rifles.json", "Secret caliber" })
            Assert.Equal(-1, sealedCopy.AsSpan().IndexOf(Encoding.UTF8.GetBytes(plain)));
    }

    [Fact]
    public void A_sealed_file_with_a_name_that_leaves_its_folder_never_writes_outside_it()
    {
        var (svc, bob, folder) = LockedBob("w66-hostile");
        string key = ProfileService.UnwrapKey(bob, Password, out _)!;
        foreach (string evil in new[] { "../evil.txt", "../../evil.txt", "/evil.txt", "a/../../evil.txt", "C:/evil.txt", "a\\..\\..\\evil.txt" })
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("rifles.json").Open())) w.Write("{}");
                using (var w = new StreamWriter(zip.CreateEntry(evil).Open())) w.Write("evil");
            }
            File.WriteAllBytes(svc.PackOf(bob.Id), LockedFile.Lock(ms.ToArray(), key, LockedFile.MinIterations));
            Assert.False(svc.Unseal(bob.Id, Password, out _), evil);
            Assert.False(Directory.Exists(folder), evil);
            Assert.Empty(Directory.GetDirectories(svc.ProfilesFolder, "*.opening-*"));
            Assert.Empty(Directory.GetFiles(svc.Root, "evil.txt", SearchOption.AllDirectories));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(svc.Root)!, "evil.txt")));
        }
        // a sealed file swapped for another profile's (or damaged) does not open with this key
        File.WriteAllBytes(svc.PackOf(bob.Id), LockedFile.Lock([1, 2, 3], "some other key entirely", LockedFile.MinIterations));
        Assert.False(svc.Unseal(bob.Id, Password, out var problem));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
    }

    [Fact]
    public void A_crash_leftover_is_sealed_again_at_the_next_start_and_half_done_folders_are_cleared()
    {
        var (svc, bob, folder) = LockedBob("w66-crash");
        Assert.True(svc.Unseal(bob.Id, Password, out _));   // in use when the computer lost power
        File.WriteAllText(Path.Combine(folder, "new.json"), "{}");
        Directory.CreateDirectory(folder + ".opening-12345678");
        Directory.CreateDirectory(folder + ".trash-12345678");
        svc.Start(null);
        AssertSealed(svc, bob.Id, folder);
        Assert.Empty(Directory.GetDirectories(svc.ProfilesFolder, "*.trash-*"));
        Assert.True(svc.Unseal(bob.Id, Password, out _));
        Assert.True(File.Exists(Path.Combine(folder, "new.json")));   // what it wrote was kept, sealed
    }

    // ── a copy between profiles ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Chosen_things_are_copied_never_shared_and_the_copy_is_one_undo_step()
    {
        var (root, loads) = ExistingUser("w66-share");
        var svc = new ProfileService(root);
        var ann = svc.Create("Ann", new Prefs(), DateTime.Today);
        string annFolder = svc.FolderOf(ann.Id), annLoads = svc.LoadsOf(ann.Id, loads);
        SaveLoad(annLoads, "main load");   // a name already there: a second file beside it
        Assert.True(LotsData.Open(new SideStore(annFolder)).Change(f => f.Lots.Add(new Lot { Id = "la", Product = "N150", Checks = [new LotCheck { Id = "k", Against = "l1" }] }), out _));
        var sourceBefore = Snapshot(root, ownOnly: true);
        var targetBefore = Snapshot(annFolder);

        var items = ProfileShare.Items(root, loads);
        Assert.Equal(new[] { ShareKind.Load, ShareKind.Rifle, ShareKind.Lot, ShareKind.Checklist }, items.Select(i => i.Kind));
        var result = ProfileShare.Copy(root, loads, annFolder, annLoads, items);
        Assert.Equal((4, 0), (result.Copied, result.Skipped));
        Assert.Equal(2, Directory.GetFiles(annLoads, "*.grtload").Length);
        var target = new SideStore(annFolder);
        Assert.Equal("Tikka of the main profile", target.PeekGood(Rifles.Kind)!.Rifles.Single().Name);
        var lot = target.PeekGood(LotsData.Kind)!.Lots.Single(l => l.Id == "l1");
        Assert.Equal("", lot.Stock);   // the other profile's stock is not this one's
        Assert.Single(target.PeekGood(CL.Kind)!.Lists);
        Assert.Equal(sourceBefore, Snapshot(root, ownOnly: true));   // the source is never changed

        // a copy, not a share: a change on one side stays there
        Assert.True(Rifles.Open(target).Change(f => f.Rifles[0].Name = "Ann renamed it", out _));
        Assert.Equal("Tikka of the main profile", new SideStore(root).PeekGood(Rifles.Kind)!.Rifles.Single().Name);
        Assert.True(Rifles.Open(target).Change(f => f.Rifles[0].Name = "Tikka of the main profile", out _));

        // the same things again: the records already there are left as they are
        var again = ProfileShare.Copy(root, loads, annFolder, annLoads, items.Where(i => i.Kind != ShareKind.Load).ToList());
        Assert.Equal((0, 3), (again.Copied, again.Skipped));
        Assert.True(again.Undo.Run(out _));

        // undo: Ann's profile as it was before the copy
        Assert.True(result.Undo.Run(out var problem), problem?.Message);
        Assert.Equal(targetBefore, Snapshot(annFolder));
        Assert.False(result.Undo.Run(out _));   // once
        Assert.Throws<ArgumentException>(() => ProfileShare.Copy(root, loads, root, loads, items));
    }

    [Fact]
    public void A_copy_takes_only_loads_inside_the_source_profile_and_an_undo_keeps_a_load_changed_since()
    {
        var (root, loads) = ExistingUser("w66-share-out");
        var svc = new ProfileService(root);
        var ann = svc.Create("Ann", new Prefs(), DateTime.Today);
        string annFolder = svc.FolderOf(ann.Id), annLoads = svc.LoadsOf(ann.Id, loads);
        string outside = SaveLoad(TestHome.NewFolder("w66-elsewhere"), "not in the profile");
        var result = ProfileShare.Copy(root, loads, annFolder, annLoads, [new ShareItem(ShareKind.Load, outside, "x", "")]);
        Assert.Equal((0, 1), (result.Copied, result.Skipped));
        Assert.False(Directory.Exists(annLoads) && Directory.GetFiles(annLoads).Length > 0);

        // the bench's equipment and every checklist ride along in a bundle; a copy of a load takes only the load's own
        Assert.True(Equipment.Open(new SideStore(root)).Change(f => f.Scales.Add(new ScaleRecord { Id = "sc", Name = "Main bench scale" }), out _));
        var item = ProfileShare.Items(root, loads).First(i => i.Kind == ShareKind.Load);
        result = ProfileShare.Copy(root, loads, annFolder, annLoads, [item]);
        Assert.Equal((1, 0), (result.Copied, result.Skipped));
        var annStore = new SideStore(annFolder);
        Assert.Null(annStore.PeekGood(CL.Kind));
        Assert.Null(annStore.PeekGood(Equipment.Kind));
        Assert.Null(annStore.PeekGood(Rifles.Kind));
        string copied = result.Undo.Loads.Single();
        File.AppendAllText(copied, " ");   // Ann changed it since
        Assert.True(result.Undo.Run(out _));
        Assert.True(File.Exists(copied));
    }
}

/// <summary>The profile's name on every print, the sheet, and its words.</summary>
[Collection("Language")]
public sealed class Round67ProfilesPrintTests
{
    [Fact]
    public void With_no_profiles_every_print_is_as_it_was_and_with_one_every_print_names_it()
    {
        Loc.Use("en");
        Assert.Equal("", ProfileStamp.Name);
        Assert.Equal("", ProfileStamp.Line);
        Assert.Equal("p", ProfileStamp.Page("p"));
        Assert.Equal("t", ProfileStamp.After("t"));

        // the footer every Paper page, workup report and binder page draws
        static List<string> Footer()
        {
            var texts = new List<string>();
            PaperPages.Footer(new PaperInk(null) { Seen = texts.Add }, "foot", 0, 2, 800);
            return texts;
        }
        // a label
        var label = new LabelSheet("t", LabelFormats.Find("a4-21")!, new LabelContent("6.5 Test load", ["Powder 41.5 gr"], [], false), 1, 0);
        var before = (Footer(), LabelsPdf.PageTexts(label, 0).Texts);
        int plainLines = LabelsPdf.FitOf(label).Lines;
        Assert.DoesNotContain(before.Item1.Concat(before.Texts), t => t.Contains("Ann"));

        using (ProfileStamp.Scope("Ann"))
        {
            Assert.Equal("Profile: Ann", ProfileStamp.Line);
            Assert.Contains(Footer(), t => t.Contains("Profile: Ann"));
            Assert.Contains("Profile: Ann", LabelsPdf.PageTexts(label, 0).Texts);
            Assert.Equal(LabelsPdf.FitOf(label).Lines, plainLines + 1);   // a line of its own, after the label's lines (the one that gives way first)
            Assert.EndsWith("\nProfile: Ann", ProfileStamp.After(Loc.T("Canvas.SimulationNotLoadDataStart")));
        }
        Assert.Equal(before.Item1, Footer());
        Assert.Equal(before.Texts, LabelsPdf.PageTexts(label, 0).Texts);
        Loc.Use("de");
        using (ProfileStamp.Scope("Ann")) Assert.Equal("Profil: Ann", ProfileStamp.Line);
        Loc.Use("en");
    }

    [Fact]
    public void The_card_PDF_names_the_profile_at_its_foot()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Canvas.Show(shell.Session!.RunNow());
        var card = shell.LoadCard()!;
        Assert.DoesNotContain(CardPdf.PdfTexts(card, CardPaper.A4), t => t.Contains("Profile:"));
        using (ProfileStamp.Scope("Ann"))
            Assert.Contains(CardPdf.PdfTexts(card, CardPaper.A4), t => t.Contains("Profile: Ann"));
    }

    [Fact]
    public async Task The_sheet_makes_names_locks_and_copies_through_the_service_and_never_shows_a_locked_profiles_things()
    {
        Loc.Use("en");
        var (root, loads) = Round67ProfilesTests.ExistingUser("w66-vm");
        var svc = new ProfileService(root);
        string inUse = "";
        string? restarted = "none";
        var vm = new ProfilesViewModel
        {
            Service = () => svc, InUse = () => inUse, LoadsOf = id => svc.LoadsOf(id, loads),
            Settings = () => new Prefs(), Restart = t => restarted = t, Today = () => new DateTime(2026, 12, 7),
        };
        vm.Open();
        Assert.Single(vm.Rows);
        Assert.True(vm.SelIsDefault && vm.SelInUse && !vm.CanDelete && !vm.CanLock && !vm.CanSwitch);
        Assert.True(vm.NoOthers);
        Assert.False(File.Exists(svc.RegistryFile));   // opening the sheet writes nothing

        vm.NewName = "   ";
        vm.MakeProfileCommand.Execute(null);
        Assert.Equal(Loc.T("Profiles.NameNeeded"), vm.Notice);
        vm.NewName = "Ann";
        vm.MakeProfileCommand.Execute(null);
        Assert.Equal(2, vm.Rows.Count);
        var ann = vm.Rows[1];
        Assert.Same(ann, vm.Selected);
        Assert.True(vm.CanSwitch && vm.CanDelete && vm.CanLock);
        Assert.Equal("Ann", vm.ShareWith!.Title);

        // a push to Ann: this profile's things are offered
        vm.PushToCommand.Execute(null);
        Assert.Equal(4, vm.ShareItems.Count);
        vm.ChooseAllCommand.Execute(null);
        Assert.Equal("Chosen: 4", vm.ChosenText);
        await vm.CopyCommand.ExecuteAsync(null);
        Assert.Equal("Copied: 4", vm.ShareText);
        Assert.True(vm.CanUndoCopy);
        Assert.Single(new SideStore(svc.FolderOf(ann.Id)).PeekGood(Rifles.Kind)!.Rifles);
        vm.UndoCopyCommand.Execute(null);
        Assert.False(vm.CanUndoCopy);
        Assert.Null(new SideStore(svc.FolderOf(ann.Id)).PeekGood(Rifles.Kind));

        // Ann takes a password: she is no longer offered for a copy, and her things are not listed
        vm.Select(vm.Rows[1]);
        vm.NewPassword = vm.NewPasswordAgain = Round67ProfilesTests.Password;
        await vm.SetPasswordCommand.ExecuteAsync(null);
        Assert.True(svc.Read().Profiles.Single().Locked);
        Assert.True(vm.Rows[1].Locked);
        Assert.True(vm.NoOthers);
        Assert.Empty(vm.ShareItems);

        // a switch to her checks the password before anything closes
        vm.Select(vm.Rows[1]);
        await vm.SwitchCommand.ExecuteAsync(null);
        Assert.Equal(Loc.T("Profiles.PasswordNeeded"), vm.Notice);
        vm.Password = "wrong horse battery";
        await vm.SwitchCommand.ExecuteAsync(null);
        Assert.Equal(Loc.T("Profiles.Wrong"), vm.Notice);
        Assert.Equal("none", restarted);
        Assert.Equal("", svc.Read().Active);
        vm.Password = Round67ProfilesTests.Password;
        await vm.SwitchCommand.ExecuteAsync(null);
        Assert.Equal(64, restarted!.Length);
        Assert.Equal(ann.Id, svc.Read().Active);
        Assert.Equal("", vm.Password);
        vm.Close();
    }

    [Fact]
    public void The_profile_words_are_in_every_language_and_give_no_advice()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var ours = en.Keys.Where(k => k.StartsWith("Profiles.")).ToList();
        Assert.True(ours.Count >= 76);
        foreach (var k in ours)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
            Assert.DoesNotContain("GRT", en[k]);
        }
        Assert.Equal("Profile: {0}", en["Profiles.Print"]);
        Assert.Equal("Chosen: {0}", en["Profiles.ChosenCount"]);
        Assert.Equal("Copied: {0}", en["Profiles.Copied"]);
        var holes = new Regex(@"\{\d+\}");
        Assert.Equal(27, Directory.GetFiles(dir, "*.json").Length);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            int same = 0;
            foreach (var k in ours)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                Assert.Equal(holes.Matches(en[k]).Select(m => m.Value).Order(), holes.Matches(v!).Select(m => m.Value).Order());
                if (v == en[k]) same++;
            }
            if (!file.EndsWith("en.json")) Assert.True(same < 8, $"{Path.GetFileName(file)}: {same} keys left in English");
            // each round's words are one block: and (B2, the deleted profiles) appended later
            var keys = t.Keys.ToList();
            foreach (var block in ours.GroupBy(k => Round76Keys.Contains(k)).Select(g => g.ToList()))
            {
                int first = keys.IndexOf(block[0]);
                Assert.Equal(block, keys.Skip(first).Take(block.Count));
            }
        }
    }

    static readonly HashSet<string> Round76Keys = new[] { "BinCaps", "BinName", "BinIntro", "BinDetail", "BringBack", "BringBackOne",
        "BroughtBack", "BringBackTaken", "BringBackName", "BringBackFull", "DeleteKeptText", "DeletedKept", "SealSlowNote" }
        .Select(k => "Profiles." + k).ToHashSet();

    static Dictionary<string, string> Lang(string file) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));
}
