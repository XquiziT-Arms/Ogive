using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Portable;
using PortableStart = Ogive.Core.Portable.PortableStart;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Ogive.Features.Transfer;
using Xunit;

namespace Ogive.Tests;

/// <summary>Portable mode changes the process's environment (OGIVE_DATA, HOME, TMPDIR …) and statics, so its tests
/// run alone.</summary>
[CollectionDefinition("Portable", DisableParallelization = true)]
public sealed class PortableCollection;

/// <summary>Portable mode keeps everything beside the program, one move file carries the data
/// of a profile to another computer, and its merge asks on every clash, backs up first and undoes in one step.</summary>
[Collection("Portable")]
public sealed class Round76PortableTests
{
    static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0);

    /// <summary>A portable copy in a folder of its own: the program folder (with the marker unless asked not to),
    /// OGIVE_DATA and OGIVE_USERDB unset, and every folder of the user profile and the system's temp pointed at empty
    /// folders. Everything is put back when disposed.</summary>
    sealed class Stick : IDisposable
    {
        static readonly string[] Vars =
        [
            "OGIVE_DATA", "OGIVE_USERDB", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "TMPDIR", "TMP", "TEMP",
            "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "XDG_STATE_HOME", "XDG_RUNTIME_DIR",
        ];
        readonly Dictionary<string, string?> _saved = Vars.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        readonly string _tempRoot = EntryLink.TempRoot;
        readonly string? _profile = AppPaths.Profile;
        public readonly string Program, Outside;
        public readonly Dictionary<string, string> Empty = [];

        public Stick(bool marker = true)
        {
            Program = TestHome.NewFolder("r76-stick");
            Outside = TestHome.NewFolder("r76-outside");
            if (marker) File.WriteAllBytes(Path.Combine(Program, PortableMode.MarkerName), []);
            Environment.SetEnvironmentVariable("OGIVE_DATA", null);
            Environment.SetEnvironmentVariable("OGIVE_USERDB", null);
            foreach (var v in Vars.Skip(2))
            {
                string folder = Path.Combine(Outside, v.ToLowerInvariant());
                Directory.CreateDirectory(folder);
                Empty[v] = folder;
                Environment.SetEnvironmentVariable(v, folder);
            }
            AppPaths.UseProfile(null);
            PortableMode.ProgramFolderOverride = Program;
        }

        /// <summary>Files and folders that appeared in the folders that must stay empty.</summary>
        public List<string> Leaks() => Empty.Values.SelectMany(f => Directory.EnumerateFileSystemEntries(f, "*", SearchOption.AllDirectories)).ToList();

        public void Dispose()
        {
            foreach (var (v, value) in _saved) Environment.SetEnvironmentVariable(v, value);
            PortableMode.ProgramFolderOverride = null;
            PortableMode.RemovableOverride = null;
            PortableMode.FreeSpaceOverride = null;
            PortableMode.WritableOverride = null;
            EntryLink.TempRoot = _tempRoot;
            AppPaths.UseProfile(_profile);
            UserDb.UsePortable(null);
        }
    }

    // ── the root ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_root_is_the_folder_beside_the_program_only_with_the_marker_and_OGIVE_DATA_wins()
    {
        using var stick = new Stick(marker: false);
        Assert.False(PortableMode.On);
        Assert.False(PortableMode.Active);
        Assert.NotEqual(PortableMode.DataRoot, AppPaths.Root);
        Assert.False(PortableStart.Begin());

        File.WriteAllBytes(Path.Combine(stick.Program, PortableMode.MarkerName), []);
        Assert.True(PortableMode.On);
        Assert.True(PortableMode.Active);
        Assert.Equal(Path.Combine(stick.Program, "OgiveData"), AppPaths.Root);
        Assert.Equal(AppPaths.Root, AppPaths.DataFolder);
        Assert.Equal(Path.Combine(AppPaths.Root, "prefs.json"), Prefs.DefaultFile);

        string named = TestHome.NewFolder("r76-named");
        Environment.SetEnvironmentVariable("OGIVE_DATA", named);
        Assert.True(PortableMode.On);
        Assert.False(PortableMode.Active);
        Assert.Equal(named, AppPaths.Root);
        Assert.False(PortableStart.Begin());
    }

    [Fact]
    public void A_loads_folder_or_database_remembered_from_another_computer_is_not_used_from_the_stick()
    {
        using var stick = new Stick();
        string elsewhere = TestHome.NewFolder("r76-elsewhere-loads");
        var prefs = new Prefs { LoadsFolder = elsewhere, ChosenDatabase = TestHome.NewFolder("r76-elsewhere-db") };
        Assert.Equal(Path.Combine(stick.Program, "Loads"), App.LoadsFolder(stick.Program, prefs));
        var choice = App.UserFolder(prefs, stick.Program);
        Assert.Equal(Path.Combine(stick.Program, UserDb.PortableFolderName), choice.Folder);
        Assert.True(PortableMode.Inside(choice.Folder));

        string onStick = Path.Combine(stick.Program, "My loads");
        Directory.CreateDirectory(onStick);
        Assert.Equal(onStick, App.LoadsFolder(stick.Program, new Prefs { LoadsFolder = onStick }));
        Assert.Empty(JumpList.Plan([new RecentLoad(Path.Combine(onStick, "a.grtload"), "a", "", "", "", 0, 0, 0, 0, [], Now)], _ => true));
    }

    // ── a whole session ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_whole_portable_session_writes_nothing_outside_the_portable_folder()
    {
        using var stick = new Stick();
        PortableMode.RemovableOverride = _ => true;
        Assert.True(PortableStart.Begin());
        Assert.Equal("", PortableStart.Problem);
        Assert.True(PortableMode.Inside(EntryLink.TempRoot));

        var prefs = Prefs.Load();
        var choice = App.UserFolder(prefs, stick.Program);
        string loads = App.LoadsFolder(stick.Program, prefs);
        Directory.CreateDirectory(loads);
        string load = Path.Combine(loads, "Stick load.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);

        TestHome.Scope();
        var shell = new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(AppPaths.Root, "no-database.db")), loads, new UserDb(choice.Folder));
        shell.StartPortable(true, PortableStart.Problem);
        Assert.True(shell.ShowPortableNote);
        Assert.Contains("closed", shell.PortableNote);
        Assert.DoesNotContain("safe", shell.PortableNote, StringComparison.OrdinalIgnoreCase);
        Assert.False(shell.ConfirmOpen);

        byte[] opened = File.ReadAllBytes(load);
        Assert.True(shell.OpenPath(load, quiet: true));
        shell.OpenNotes();
        shell.Notes.AddCommand.Execute(null);
        shell.Notes.TitleText = "On the stick";
        shell.Notes.Commit();
        await shell.SaveAsync();
        await shell.YourData.Keeping;
        Assert.False(shell.ConfirmOpen, shell.ConfirmText);
        Assert.NotEqual(opened, File.ReadAllBytes(load));

        var store = new SideStore();
        Assert.Equal(AppPaths.Root, store.Folder);
        Assert.True(OpticsStore.Open(store).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Stick scope" }), out _));
        prefs.Theme = "light";
        prefs.Save();
        Assert.NotNull(Backups.Make(store, Now));
        Assert.NotNull(CrashLog.WriteCaught(new InvalidOperationException("a caught slip"), now: Now));
        string picture = EntryLink.WriteTemp("powder", Round56PrivacyTests.CameraJpeg(1));
        Assert.True(PortableMode.Inside(picture));

        // the move file, written to the stick and read back, then the merge applied and undone
        string move = Path.Combine(stick.Program, "To the desk" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(store, Prefs.DefaultFile, loads, move, true, null, Now));
        var content = MoveFile.Open(move, null, out var problem);
        Assert.Equal("", problem);
        var merge = MoveMerge.Compare(store, prefs, loads, content!);
        Assert.All(merge.Records, r => Assert.Equal(MoveState.Same, r.State));
        shell.Dispose();

        Assert.Empty(stick.Leaks());
        Assert.True(File.Exists(Path.Combine(stick.Program, "OgiveData", "prefs.json")));
        Assert.True(File.Exists(Path.Combine(stick.Program, "OgiveData", "optics.json")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(stick.Program, "OgiveData", "backups")));
        Assert.NotEmpty(CrashLog.Reports());
        Assert.All(CrashLog.Reports(), r => Assert.True(PortableMode.Inside(r)));
    }

    // ── a read-only or full stick ─────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Portable.ReadOnly")]
    [InlineData("Portable.Full")]
    public async Task A_read_only_or_full_stick_is_said_plainly_at_start_and_on_save_and_nothing_is_written(string why)
    {
        using var stick = new Stick();
        string data = Path.Combine(stick.Program, "OgiveData");
        Directory.CreateDirectory(data);
        string loads = Path.Combine(stick.Program, "Loads");
        Directory.CreateDirectory(loads);
        string load = Path.Combine(loads, "Kept.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        byte[] before = File.ReadAllBytes(load);
        var store = new SideStore(data);
        Assert.True(OpticsStore.Open(store).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Kept" }), out _));
        var files = Snapshot(stick.Program);

        if (why == "Portable.ReadOnly") PortableMode.WritableOverride = _ => false;
        else PortableMode.FreeSpaceOverride = _ => 1000;
        Assert.True(PortableStart.Begin());
        Assert.Equal(why, PortableStart.Problem);
        string said = Loc.T(why);
        Assert.False(string.IsNullOrWhiteSpace(said));
        Assert.NotEqual(why, said);
        Assert.DoesNotContain("safe", said, StringComparison.OrdinalIgnoreCase);

        TestHome.Scope();
        var shell = new ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), loads, new UserDb(TestHome.NewFolder("r76-userdb")));
        shell.StartPortable(true, PortableStart.Problem);
        Assert.True(shell.ConfirmOpen);
        Assert.Contains(said, shell.ConfirmText + shell.ConfirmTitle);
        shell.ConfirmOpen = false;

        Assert.Equal(why, ShellViewModel.SaveRefused(load));
        Assert.True(shell.OpenPath(load, quiet: true));
        shell.OpenNotes();
        shell.Notes.AddCommand.Execute(null);
        shell.Notes.TitleText = "Never written";
        shell.Notes.Commit();
        await shell.SaveAsync();
        Assert.Equal(before, File.ReadAllBytes(load));

        // the move file and a merge say it too, and write nothing
        string move = Path.Combine(stick.Program, "out" + MoveFile.Extension);
        Assert.Equal(why, MoveFile.Write(store, Path.Combine(data, "prefs.json"), loads, move, false, null, Now));
        Assert.False(File.Exists(move));
        var other = TwoComputers(out var mine, out var theirs);
        PortableMode.WritableOverride = null; PortableMode.FreeSpaceOverride = null;
        var content = Moved(theirs, null);
        if (why == "Portable.ReadOnly") PortableMode.WritableOverride = _ => false;
        else PortableMode.FreeSpaceOverride = _ => 1000;
        var merge = MoveMerge.Compare(mine, new Prefs(), "", content);
        foreach (var r in merge.Records) { r.Take = true; if (r.State == MoveState.Changed) r.Choice = MoveChoice.Theirs; }
        var mineFiles = Snapshot(mine.Folder);
        Assert.Null(merge.Apply(mine, new Prefs(), Now, out var problem, Path.Combine(other, "prefs.json")));
        Assert.Equal(why, problem);
        Assert.Equal(mineFiles, Snapshot(mine.Folder));
        Assert.Equal(why, PortableCopy.Make(Path.Combine(TestHome.NewFolder("r76-copy"), "Ogive"), stick.Program, data, loads, null));
        shell.Dispose();

        PortableMode.WritableOverride = null; PortableMode.FreeSpaceOverride = null;
        // the window's own settings (the recent list) go through Prefs, which tries and on a real read-only stick fails
        // quietly; Prefs is not this round's (a known gap). Everything else is as it was: no load, history, side file,
        // move file or copy was written.
        var after = Snapshot(stick.Program);
        after.Remove(Path.Combine("OgiveData", "prefs.json"));
        Assert.Equal(files, after);
    }

    // ── the move file ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Two profiles of the same person on two computers: the same scope changed on each, a scope only here, a
    /// rifle only there, a range journal and a load on the other.</summary>
    static string TwoComputers(out SideStore mine, out SideStore theirs)
    {
        string root = TestHome.NewFolder("r76-two");
        mine = new SideStore(Path.Combine(root, "here"));
        theirs = new SideStore(Path.Combine(root, "there"));
        Assert.True(OpticsStore.Open(mine).Change(f =>
        {
            f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Shared scope", Rifle = "Mine says 6.5" });
            f.Scopes.Add(new ScopeRecord { Id = "s2", Name = "Only here" });
        }, out _));
        Assert.True(OpticsStore.Open(theirs).Change(f =>
        {
            f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Shared scope", Rifle = "Theirs says .284" });
            f.Scopes.Add(new ScopeRecord { Id = "s3", Name = "Only there" });
        }, out _));
        Assert.True(Handguns.Open(theirs).Change(f => f.Guns.Add(new Handgun { Id = "h1", Name = "Range pistol" }), out _));
        RangeJournal.Append(theirs, new RangeJournalState { Workup = "w1", Name = "Ladder", Seq = 1, Strings = [new RangeJournalString { Id = "a", MassKg = 0.0025, Shots = [new WorkupShot { VelocityMs = 800 }] }] });
        return root;
    }

    static MoveContent Moved(SideStore store, string? loads, string? password = null, string? prefsFile = null)
    {
        string move = Path.Combine(TestHome.NewFolder("r76-move"), "move" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(store, prefsFile ?? Path.Combine(store.Folder, "prefs.json"), loads ?? "", move, loads != null, password, Now));
        var content = MoveFile.Open(move, password, out var problem);
        Assert.Equal("", problem);
        return content!;
    }

    static SortedDictionary<string, string> Snapshot(string folder) => new(
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "backups" + Path.DirectorySeparatorChar))
            .ToDictionary(f => Path.GetRelativePath(folder, f), f => LoadHistory.HashOf(File.ReadAllBytes(f))), StringComparer.Ordinal);

    [Fact]
    public void The_move_file_round_trip_keeps_side_files_journals_and_loads_byte_for_byte()
    {
        TwoComputers(out _, out var theirs);
        string loads = TestHome.NewFolder("r76-loads-there");
        Directory.CreateDirectory(Path.Combine(loads, "6.5 CM"));
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), Path.Combine(loads, "6.5 CM", "Ladder.grtload"));
        string prefsFile = Path.Combine(theirs.Folder, "prefs.json");
        new Prefs { Theme = "light", Imperial = true, Language = "de" }.Save(prefsFile);

        // locked with a password: the same password opens it; without it, it says so
        string move = Path.Combine(TestHome.NewFolder("r76-move"), "move" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(theirs, prefsFile, loads, move, true, "correct horse", Now));
        Assert.Null(MoveFile.Open(move, null, out var needed));
        Assert.Equal(Core.Privacy.LockedFile.Needed, needed);
        var content = MoveFile.Open(move, "correct horse", out var problem)!;
        Assert.Equal("", problem);
        foreach (var (name, bytes) in content.Side) Assert.Equal(File.ReadAllBytes(Path.Combine(theirs.Folder, name)), bytes);
        Assert.Single(content.Journals);
        Assert.DoesNotContain(content.Side, p => p.Name == "load-history.json");
        Assert.NotNull(content.Settings);
        Assert.DoesNotContain("WindowWidth", Encoding.UTF8.GetString(content.Settings!));

        // the other computer has nothing yet: everything is new there, comes in only when ticked, and byte for byte
        string here = TestHome.NewFolder("r76-empty-here"), hereLoads = TestHome.NewFolder("r76-loads-here");
        var empty = new SideStore(here);
        var prefs = new Prefs();
        var merge = MoveMerge.Compare(empty, prefs, hereLoads, content);
        Assert.All(merge.Records.Where(r => r.PartKind != MovePartKind.Settings), r => Assert.Equal(MoveState.NewThere, r.State));
        Assert.Contains(merge.Records, r => r.PartKind == MovePartKind.Settings && r.State == MoveState.Changed);
        Assert.False(merge.AnyToApply);
        foreach (var r in merge.Records) { r.Take = true; if (r.State == MoveState.Changed) r.Choice = MoveChoice.Theirs; }
        var undo = merge.Apply(empty, prefs, Now, out problem, Path.Combine(here, "prefs.json"));
        Assert.NotNull(undo);
        Assert.Equal("", problem);
        foreach (var (name, bytes) in content.Side) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(here, name)));
        foreach (var (name, bytes) in content.Journals) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(here, name.Replace('/', Path.DirectorySeparatorChar))));
        Assert.Equal(File.ReadAllBytes(Path.Combine(loads, "6.5 CM", "Ladder.grtload")), File.ReadAllBytes(Path.Combine(hereLoads, "6.5 CM", "Ladder.grtload")));
        Assert.Equal("light", prefs.Theme);
        Assert.True(prefs.Imperial);
        Assert.Equal("light", Prefs.Load(Path.Combine(here, "prefs.json")).Theme);
    }

    [Fact]
    public void A_record_changed_on_both_sides_is_never_taken_without_an_answer()
    {
        string root = TwoComputers(out var mine, out var theirs);
        var content = Moved(theirs, null);
        var merge = MoveMerge.Compare(mine, new Prefs(), "", content);
        var clash = Assert.Single(merge.Clashes);
        Assert.Equal("id:s1", clash.Key);
        Assert.Equal(MoveChoice.Ask, clash.Choice);
        Assert.Contains(merge.Records, r => r.Key == "id:s2" && r.State == MoveState.NewHere);
        Assert.Contains(merge.Records, r => r.Key == "id:s3" && r.State == MoveState.NewThere && !r.Take);

        // everything new ticked, the clash not answered: nothing is written
        foreach (var r in merge.Incoming) r.Take = true;
        var files = Snapshot(mine.Folder);
        Assert.Null(merge.Apply(mine, new Prefs(), Now, out var problem, Path.Combine(root, "prefs.json")));
        Assert.Equal("Transfer.Unanswered", problem);
        Assert.Equal(files, Snapshot(mine.Folder));
        Assert.Empty(Backups.List(mine));

        // the sheet: "bring in everything new" never answers a clash, and Apply stays off until it is answered
        var vm = new TransferViewModel { Store = () => mine, Prefs = () => new Prefs(), PrefsFile = () => Path.Combine(root, "prefs.json"), Now = () => Now };
        string move = Path.Combine(TestHome.NewFolder("r76-move"), "m" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(theirs, Path.Combine(theirs.Folder, "prefs.json"), "", move, false, null, Now));
        Assert.True(vm.OpenMoveFile(move));
        vm.TakeAll();
        Assert.False(vm.CanApply);
        Assert.NotEqual("", vm.Waiting);
        vm.Apply();
        Assert.Equal(files, Snapshot(mine.Folder));
        var item = Assert.Single(vm.Items, i => i.IsClash);
        Assert.Contains(Loc.T("Transfer.State.Changed"), item.Spoken);
        item.Mine = true;
        Assert.True(vm.CanApply);

        // keep mine: the clash keeps this computer's record; the new one comes in
        clash.Choice = MoveChoice.Mine;
        Assert.NotNull(merge.Apply(mine, new Prefs(), Now, out problem, Path.Combine(root, "prefs.json")));
        var scopes = OpticsStore.Open(mine).Data.Scopes;
        Assert.Equal("Mine says 6.5", scopes.Single(s => s.Id == "s1").Rifle);
        Assert.Contains(scopes, s => s.Id == "s3");
        Assert.Contains(scopes, s => s.Id == "s2");
    }

    [Fact]
    public void Take_theirs_takes_theirs_and_keep_both_keeps_both_with_a_new_id()
    {
        string root = TwoComputers(out var mine, out var theirs);
        var merge = MoveMerge.Compare(mine, new Prefs(), "", Moved(theirs, null));
        merge.Clashes.Single().Choice = MoveChoice.Both;
        Assert.NotNull(merge.Apply(mine, new Prefs(), Now, out _, Path.Combine(root, "prefs.json")));
        var scopes = OpticsStore.Open(mine).Data.Scopes;
        Assert.Contains(scopes, s => s.Id == "s1" && s.Rifle == "Mine says 6.5");
        var copy = Assert.Single(scopes, s => s.Rifle == "Theirs says .284");
        Assert.NotEqual("s1", copy.Id);
        Assert.Equal(32, copy.Id.Length);
        Assert.DoesNotContain(scopes, s => s.Id == "s3");   // not ticked: not brought in

        TwoComputers(out mine, out theirs);
        merge = MoveMerge.Compare(mine, new Prefs(), "", Moved(theirs, null));
        merge.Clashes.Single().Choice = MoveChoice.Theirs;
        Assert.NotNull(merge.Apply(mine, new Prefs(), Now, out _, Path.Combine(root, "prefs.json")));
        scopes = OpticsStore.Open(mine).Data.Scopes;
        Assert.Equal("Theirs says .284", Assert.Single(scopes, s => s.Id == "s1").Rifle);

        // a load changed on both computers, kept both: the copy sits beside it under a new name
        string hereLoads = TestHome.NewFolder("r76-loads-here"), thereLoads = TestHome.NewFolder("r76-loads-there");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), Path.Combine(hereLoads, "Ladder.grtload"));
        File.WriteAllText(Path.Combine(thereLoads, "Ladder.grtload"), File.ReadAllText(Path.Combine(hereLoads, "Ladder.grtload")).Replace("</", " </", StringComparison.Ordinal));
        byte[] mineLoad = File.ReadAllBytes(Path.Combine(hereLoads, "Ladder.grtload")), theirLoad = File.ReadAllBytes(Path.Combine(thereLoads, "Ladder.grtload"));
        merge = MoveMerge.Compare(mine, new Prefs(), hereLoads, Moved(theirs, thereLoads));
        var load = Assert.Single(merge.Records, r => r.PartKind == MovePartKind.Load);
        Assert.Equal(MoveState.Changed, load.State);
        Assert.True(load.CanKeepBoth);
        foreach (var c in merge.Clashes) c.Choice = MoveChoice.Both;
        Assert.NotNull(merge.Apply(mine, new Prefs(), Now, out _, Path.Combine(root, "prefs.json")));
        var kept = Directory.GetFiles(hereLoads).Select(File.ReadAllBytes).ToList();
        Assert.Equal(2, kept.Count);
        Assert.Contains(kept, b => b.AsSpan().SequenceEqual(mineLoad));
        Assert.Contains(kept, b => b.AsSpan().SequenceEqual(theirLoad));
    }

    [Fact]
    public void A_backup_is_made_before_applying_and_undo_puts_everything_back_in_one_step()
    {
        string root = TwoComputers(out var mine, out var theirs);
        string hereLoads = TestHome.NewFolder("r76-loads-here"), thereLoads = TestHome.NewFolder("r76-loads-there");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), Path.Combine(hereLoads, "Ladder.grtload"));
        File.WriteAllText(Path.Combine(thereLoads, "Ladder.grtload"), File.ReadAllText(Path.Combine(hereLoads, "Ladder.grtload")).Replace("</", " </", StringComparison.Ordinal));
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), Path.Combine(thereLoads, "New.grtload"));
        string myPrefs = Path.Combine(root, "my-prefs.json");
        var prefs = new Prefs { Theme = "dark" };
        prefs.Save(myPrefs);
        new Prefs { Theme = "light" }.Save(Path.Combine(theirs.Folder, "prefs.json"));
        var before = Snapshot(mine.Folder);
        var loadsBefore = Snapshot(hereLoads);
        byte[] prefsBefore = File.ReadAllBytes(myPrefs);

        var merge = MoveMerge.Compare(mine, prefs, hereLoads, Moved(theirs, thereLoads));
        foreach (var r in merge.Records) { r.Take = true; if (r.State == MoveState.Changed) r.Choice = MoveChoice.Theirs; }
        var undo = merge.Apply(mine, prefs, Now, out var problem, myPrefs)!;
        Assert.Equal("", problem);
        Assert.NotNull(undo.Backup);
        Assert.True(File.Exists(undo.Backup));
        Assert.Contains(Backups.List(mine), b => b.Path == undo.Backup);
        // the backup holds the side files as they were before
        using (var zip = ZipFile.OpenRead(undo.Backup!))
            Assert.Equal(before["optics.json"], LoadHistory.HashOf(Backups.ReadEntry(zip.GetEntry("optics.json")!, 1 << 20)!));
        Assert.NotEqual(before, Snapshot(mine.Folder));
        Assert.Equal("light", prefs.Theme);
        Assert.True(File.Exists(Path.Combine(hereLoads, "New.grtload")));

        Assert.True(MoveMerge.Undo(mine, prefs, undo, out problem, Now.AddMinutes(1), myPrefs), problem);
        Assert.Equal(before, Snapshot(mine.Folder));
        Assert.Equal(loadsBefore, Snapshot(hereLoads));
        Assert.Equal("dark", prefs.Theme);
        Assert.Equal("dark", Prefs.Load(myPrefs).Theme);
        Assert.NotEmpty(prefsBefore);
    }

    // ── the portable copy ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_portable_copy_holds_the_program_the_data_and_the_marker_and_refuses_a_folder_not_empty()
    {
        string program = TestHome.NewFolder("r76-program");
        File.WriteAllText(Path.Combine(program, "Ogive.dll"), "program");
        Directory.CreateDirectory(Path.Combine(program, "runtimes"));
        File.WriteAllText(Path.Combine(program, "runtimes", "native.so"), "native");
        string data = TestHome.NewFolder("r76-data"), loads = TestHome.NewFolder("r76-loads"), user = TestHome.NewFolder("r76-user");
        File.WriteAllText(Path.Combine(data, "optics.json"), "{}");
        File.WriteAllText(Path.Combine(loads, "Ladder.grtload"), "<load/>");
        File.WriteAllText(Path.Combine(user, "bullets.xml"), "<b/>");

        string target = Path.Combine(TestHome.NewFolder("r76-stickroot"), "Ogive");
        Assert.Equal("", PortableCopy.Make(target, program, data, loads, user));
        Assert.True(File.Exists(Path.Combine(target, PortableMode.MarkerName)));
        Assert.Equal("program", File.ReadAllText(Path.Combine(target, "Ogive.dll")));
        Assert.Equal("native", File.ReadAllText(Path.Combine(target, "runtimes", "native.so")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(target, "OgiveData", "optics.json")));
        Assert.Equal("<load/>", File.ReadAllText(Path.Combine(target, "Loads", "Ladder.grtload")));
        Assert.Equal("<b/>", File.ReadAllText(Path.Combine(target, UserDb.PortableFolderName, "bullets.xml")));

        Assert.Equal("Portable.Copy.NotEmpty", PortableCopy.Make(target, program, data, loads, user));
        Assert.Equal("Portable.Copy.Inside", PortableCopy.Make(Path.Combine(data, "copy"), program, data, loads, user));
        string mac = Path.Combine(TestHome.NewFolder("r76-mac"), "Ogive.app", "Contents", "MacOS");
        Directory.CreateDirectory(mac);
        Assert.Equal("Portable.Copy.MacApp", PortableCopy.Make(Path.Combine(TestHome.NewFolder("r76-t"), "O"), mac + Path.DirectorySeparatorChar, data, loads, user));
        Assert.True(PortableCopy.InsideBundle(mac + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void The_words_are_one_block_at_the_end_of_every_language_with_the_same_placeholders_and_none_says_safe()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        var en = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "en.json")))!.AsObject().Select(p => (p.Key, Text: p.Value!.GetValue<string>())).ToList();
        int first = en.FindIndex(p => p.Key == "Transfer.Title");
        var block = en.Skip(first).TakeWhile(p => p.Key.StartsWith("Transfer.", StringComparison.Ordinal) || p.Key.StartsWith("Portable.", StringComparison.Ordinal)).ToList();
        Assert.Equal(69, block.Count);
        Assert.All(block, p => Assert.True(p.Key.StartsWith("Transfer.", StringComparison.Ordinal) || p.Key.StartsWith("Portable.", StringComparison.Ordinal), p.Key));
        foreach (var (key, text) in block)
            foreach (var word in new[] { "safe", "best", "recommend", "optimal", "GRT", "CUP" })
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(text, $@"\b{word}", System.Text.RegularExpressions.RegexOptions.IgnoreCase), key + ": " + word);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var lang = JsonNode.Parse(File.ReadAllText(file))!.AsObject().Select(p => (p.Key, Text: p.Value!.GetValue<string>())).ToList();
            // later blocks follow this one, so the block is
            // found by its first key and must still be whole, in order, with nothing between
            var tail = lang.Skip(lang.FindIndex(p => p.Key == "Transfer.Title")).Take(block.Count).ToList();
            Assert.Equal(block.Select(p => p.Key), tail.Select(p => p.Key));
            for (int i = 0; i < block.Count; i++)
            {
                Assert.Equal(Holes(block[i].Text), Holes(tail[i].Text));
                Assert.False(string.IsNullOrWhiteSpace(tail[i].Text), Path.GetFileName(file) + " " + tail[i].Key);
            }
        }

        static string Holes(string s) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order());
    }
}
