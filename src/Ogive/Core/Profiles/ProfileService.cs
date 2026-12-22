using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Grt.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;

namespace Ogive.Core.Profiles;

/// <summary>A profile as the sheet lists it: the default one has the id "".</summary>
/// <para><paramref name="NotSealed"/> a locked profile whose files are open on disk when they should not
/// be, so the sheet must not call it locked: <paramref name="TooBig"/> its plain folder is over the size a seal can take
/// (<see cref="ProfileService.Cap"/>, left open at every quit); or it is not in use and its plain folder
/// is still there, because a seal failed for another reason (no key beside it, a file problem, a read-back that did not
/// match).</para>
public sealed record ProfileInfo(string Id, string Name, bool Locked, bool Active, bool IsDefault, string Made, bool NotSealed = false,
    bool TooBig = false);

/// <summary>What a start found: the profile in use (its id, "" for the default one, and its folder, null for the default
/// one) and a locked profile that was to be in use but was not opened (the start asks for its password).</summary>
/// <para><paramref name="NotSealed"/> the locked profiles a start could not seal (or opened while their
/// folder is over <see cref="ProfileService.Cap"/>): their files stay open on disk. A seal that failed
/// for any reason is named, not only one that was too big.</para>
public sealed record ProfileStart(string Id, string? Folder, string AskUnlock, IReadOnlyList<string>? NotSealed = null);

/// <summary>The profiles on this computer, in Ogive's data folder (<see cref="Root"/>). The one
/// place a profile's folder is made, chosen, locked, opened and removed; every sheet follows
/// <see cref="AppPaths.DataFolder"/>, which a start points at the profile in use.
/// <para>A password locks a profile at rest with the locked format (<see cref="LockedFile"/>): while it is not in
/// use its folder is one sealed file, profiles/&lt;id&gt;.locked, and no plain copy is left. The profile's data key (random)
/// is sealed with the password in profiles.json; the folder in use holds the key, so a crash leaves nothing open: the next
/// start seals it again before anything else. Only a start handed a one-time ticket by the switch that opened it opens a
/// locked profile.</para></summary>
public sealed class ProfileService(string root)
{
    public const string KeyFile = ".profile-key", TicketFile = ".profile-ticket";
    /// <summary>The most a locked profile's folder may hold (it is sealed in memory).</summary>
    public const long MaxPack = 1L << 30;
    /// <summary>The most a locked profile's folder may hold to be sealed; <see cref="MaxPack"/> but for the
    /// tests, which make a small one rather than a folder of a gigabyte.</summary>
    public long Cap { get; init; } = MaxPack;
    /// <summary>A ticket older than this is not taken.</summary>
    public static readonly TimeSpan TicketLife = TimeSpan.FromMinutes(10);
    /// <summary>A deleted profile is kept this many days (profiles/&lt;id&gt;.deleted-&lt;day&gt), then the next
    /// start removes it.</summary>
    public const int KeepDays = 30;
    /// <summary>The name a seal's own working files carry in profiles/ while it runs; a start removes
    /// any left by a crash.</summary>
    public const string SealingMark = ".sealing-";

    /// <summary>Today, for the day a profile is deleted and for its ageing (tests set it).</summary>
    public Func<DateTime> Today { get; set; } = () => DateTime.Now;

    public string Root { get; } = root;
    public string ProfilesFolder => Path.Combine(Root, "profiles");
    public string RegistryFile => Path.Combine(Root, ProfileBook.Name + ".json");
    SideStore Store => new(Root);

    /// <summary>Whether a profile was ever made here (profiles.json is there).</summary>
    public bool Any => File.Exists(RegistryFile);

    public string FolderOf(string id) => id.Length == 0 ? Root
        : ProfileBook.GoodId(id) ? Path.Combine(ProfilesFolder, id) : throw new ArgumentException("not a profile id", nameof(id));
    public string PackOf(string id) => Path.Combine(ProfilesFolder, id + ".locked");

    /// <summary>A profile's loads folder: the one its settings moved in "in place" while it is there, else its own (the
    /// default profile's is <paramref name="appLoads"/>, beside the app, as it always was; another's is in its folder).</summary>
    public string LoadsOf(string id, string appLoads)
    {
        string folder = FolderOf(id);
        try
        {
            string prefs = Path.Combine(folder, "prefs.json");
            if (File.Exists(prefs) && Prefs.Load(prefs).LoadsFolder is { Length: > 0 } kept && Directory.Exists(kept)) return kept;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return id.Length == 0 ? appLoads : Path.Combine(folder, "Loads");
    }

    /// <summary>The file as it reads now (a fresh one when there is none; nothing is written).</summary>
    public ProfilesFile Read()
    {
        if (!Any) { var f = new ProfilesFile { Schema = ProfileBook.Schema }; ProfileBook.Tidy(f); return f; }
        return Store.Read(ProfileBook.Kind).Data;
    }

    void Write(ProfilesFile f) => Store.Write(ProfileBook.Kind, f);

    public static ProfileEntry? Find(ProfilesFile f, string id) => f.Profiles.FirstOrDefault(p => p.Id == id);

    /// <summary>Every profile, the default one first.</summary>
    public IReadOnlyList<ProfileInfo> List(string inUse)
    {
        var f = Read();
        var list = new List<ProfileInfo> { new("", f.DefaultName, false, inUse.Length == 0, true, "") };
        foreach (var p in f.Profiles)
        {
            bool big = OverCap(p);
            // A locked profile not in use has no plain folder once it is sealed; one that is there is open
            bool open = p.Locked && (big || (p.Id != inUse && Directory.Exists(FolderOf(p.Id))));
            list.Add(new ProfileInfo(p.Id, p.Name, p.Locked, p.Id == inUse, false, p.Made, open, big));
        }
        return list;
    }

    // ── making, naming, choosing, removing ───────────────────────────────────────────────────────────────────

    /// <summary>A new profile with its own empty folder; its settings start as <paramref name="from"/>'s look and units
    /// (theme, units, language, paper, the database chosen), with no recent loads, no loads folder of another profile and
    /// no tour. Not chosen: <see cref="SetActive"/> does that.</summary>
    public ProfileEntry Create(string name, Prefs from, DateTime today)
    {
        var f = Read();
        if (f.Profiles.Count >= ProfileBook.MaxProfiles) throw new InvalidOperationException("Too many profiles.");
        var entry = new ProfileEntry { Id = ProfileBook.NewId(), Name = ProfileBook.CleanName(name), Made = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) };
        if (entry.Name.Length == 0) entry.Name = "Profile";
        string folder = FolderOf(entry.Id);
        Directory.CreateDirectory(folder);
        StartPrefs(from).Save(Path.Combine(folder, "prefs.json"));
        f.Profiles.Add(entry);
        Write(f);
        return entry;
    }

    /// <summary>A new profile's settings: the look and units of the one it was made from, nothing of its data.</summary>
    public static Prefs StartPrefs(Prefs from) => new()
    {
        Theme = from.Theme, Imperial = from.Imperial, UnitChoices = new(from.UnitChoices), UnitFields = new(from.UnitFields, StringComparer.OrdinalIgnoreCase), Language = from.Language, ReduceMotion = from.ReduceMotion,
        ChosenDatabase = from.ChosenDatabase, CardPaper = from.CardPaper, MoneyRegion = from.MoneyRegion,
        Bnp1HeatLoss = from.Bnp1HeatLoss, Bnp1Covolume = from.Bnp1Covolume,
        ModelPerTab = from.ModelPerTab,
        VerifyNotice = from.VerifyNotice,
        UpdateAuto = from.UpdateAuto, UpdateAsked = from.UpdateAsked,   // The computer's answer, not asked again
        TourDone = true, MoveInDone = true,
    };

    /// <summary>Names a profile ("" the default one; an empty name gives the default one its language's name back).</summary>
    public bool Rename(string id, string name)
    {
        string clean = ProfileBook.CleanName(name);
        var f = Read();
        if (id.Length == 0) f.DefaultName = clean;
        else if (Find(f, id) is { } p && clean.Length > 0) p.Name = clean;
        else return false;
        Write(f);
        return true;
    }

    /// <summary>The profile the next start uses.</summary>
    public void SetActive(string id)
    {
        var f = Read();
        if (id.Length > 0 && Find(f, id) == null) throw new ArgumentException("no such profile", nameof(id));
        if (f.Active == id && Any) return;
        f.Active = id;
        Write(f);
    }

    /// <summary>Deletes a profile that is not in use and not the default one; a locked one only with its password. Nothing is
    /// removed at once. Its folder is kept as profiles/&lt;id&gt;.deleted-&lt;day&gt; (a locked one as its sealed file,
    /// profiles/&lt;id&gt;.deleted-&lt;day&gt;.locked, sealed first if it was open), listed in profiles.json for
    /// <see cref="BringBack"/>, and a start removes it after <see cref="KeepDays"/> days. False with
    /// <paramref name="problem"/> a language key when it was not deleted (then nothing was changed).</summary>
    public bool Delete(string id, string inUse, string? password, out string problem)
    {
        problem = "";
        var f = Read();
        if (id.Length == 0 || id == inUse || Find(f, id) is not { } p) { problem = "Profiles.Problem.NotThis"; return false; }
        string? key = null;
        if (p.Locked && (key = UnwrapKey(p, password ?? "", out problem)) == null) return false;
        string folder = FolderOf(id), pack = PackOf(id);
        // A locked profile over the cap cannot be sealed, so it cannot be kept as a sealed copy; say so
        // (the files were not the problem), and nothing is changed
        if (p.Locked && Directory.Exists(folder) && OverCap(p)) { problem = "Profiles.Problem.TooBig"; return false; }
        if (p.Locked && Directory.Exists(folder))
        {
            // a locked profile is kept sealed: an open folder (a crash or a failed switch left it) is sealed first
            try { WriteKey(folder, key!); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile delete", e); }
            if (!Seal(id)) { problem = "Profiles.Problem.Write"; return false; }
        }
        string day = Today().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string? disk = null;
        try
        {
            if (p.Locked && File.Exists(pack))
            {
                disk = FreeDeletedName(id, day, locked: true);
                File.Move(pack, Path.Combine(ProfilesFolder, disk));
            }
            else if (!p.Locked && Directory.Exists(folder))
            {
                disk = FreeDeletedName(id, day, locked: false);
                Directory.Move(folder, Path.Combine(ProfilesFolder, disk));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile delete", e);
            problem = "Profiles.Problem.Write";
            return false;
        }
        f.Profiles.Remove(p);
        if (f.Active == id) f.Active = "";
        f.Deleted.RemoveAll(d => d.Id == id);
        if (disk != null)
        {
            f.Deleted.Add(new DeletedProfile { Id = id, Name = p.Name, Made = p.Made, Key = p.Key, Check = p.Check, On = day, Disk = disk });
            if (f.Deleted.Count > ProfileBook.MaxDeleted) f.Deleted.RemoveRange(0, f.Deleted.Count - ProfileBook.MaxDeleted);
        }
        try { Write(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile delete", e);
            if (disk != null) MoveBack(disk, p.Locked ? pack : folder, p.Locked);
            problem = "Profiles.Problem.Write";
            return false;
        }
        // an open profile has no use for a sealed file left from a password that was taken away (it cannot be opened)
        if (!p.Locked) TryDelete(pack);
        return true;
    }

    /// <summary>The deleted profiles that can still be brought back (their copy is there and not older than
    /// <see cref="KeepDays"/> days), the last deleted first.</summary>
    public IReadOnlyList<DeletedProfile> Deleted()
    {
        var today = Today().Date;
        return Read().Deleted.Where(d => DeletedCopyThere(d) && ProfileBook.DeletedName(d.Disk, out _, out var day, out _)
                && (today - day.Date).TotalDays <= KeepDays)
            .Reverse().ToList();
    }

    /// <summary>The last day a deleted copy named <paramref name="disk"/> is kept.</summary>
    public static DateTime KeptUntil(string disk) =>
        ProfileBook.DeletedName(disk, out _, out var day, out _) ? day.Date.AddDays(KeepDays) : DateTime.MinValue;

    /// <summary>Brings a deleted profile back with all its data, a locked one still sealed with its
    /// password. Under its own name, or <paramref name="newName"/> when given: a name another profile has
    /// (<paramref name="defaultName"/> is the default one's as shown) gives "Profiles.BringBackTaken" and nothing is
    /// changed, so the sheet asks for a new one. Nothing is ever overwritten.</summary>
    public bool BringBack(string id, string? newName, string defaultName, out string problem)
    {
        problem = "";
        var f = Read();
        if (f.Deleted.FirstOrDefault(d => d.Id == id) is not { } d || Find(f, id) != null || !DeletedCopyThere(d))
        { problem = "Profiles.Problem.NotThis"; return false; }
        string name = ProfileBook.CleanName(newName ?? d.Name);
        if (name.Length == 0) { problem = "Profiles.NameNeeded"; return false; }
        if (NameTaken(f, name, defaultName)) { problem = "Profiles.BringBackTaken"; return false; }
        if (f.Profiles.Count >= ProfileBook.MaxProfiles) { problem = "Profiles.BringBackFull"; return false; }
        string from = Path.Combine(ProfilesFolder, d.Disk), to = d.Locked ? PackOf(id) : FolderOf(id);
        if (File.Exists(to) || Directory.Exists(to)) { problem = "Profiles.Problem.Write"; return false; }
        try
        {
            if (d.Locked) File.Move(from, to);
            else Directory.Move(from, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile bring back", e);
            problem = "Profiles.Problem.Write";
            return false;
        }
        f.Deleted.Remove(d);
        f.Profiles.Add(new ProfileEntry { Id = id, Name = name, Made = d.Made, Key = d.Key, Check = d.Check });
        try { Write(f); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile bring back", e);
            MoveBack(Path.GetFileName(to), from, d.Locked, fromFolder: Path.GetDirectoryName(to)!);
            problem = "Profiles.Problem.Write";
            return false;
        }
        return true;
    }

    /// <summary>Whether another profile already goes by <paramref name="name"/> (case and accents as typed, letter case ignored).</summary>
    public static bool NameTaken(ProfilesFile f, string name, string defaultName) =>
        f.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase))
        || string.Equals(f.DefaultName.Length > 0 ? f.DefaultName : defaultName, name, StringComparison.CurrentCultureIgnoreCase);

    bool DeletedCopyThere(DeletedProfile d)
    {
        string path = Path.Combine(ProfilesFolder, d.Disk);
        return d.Locked ? File.Exists(path) : Directory.Exists(path);
    }

    /// <summary>The first free deleted-copy name for <paramref name="id"/> on <paramref name="day"/>.</summary>
    string FreeDeletedName(string id, string day, bool locked)
    {
        Directory.CreateDirectory(ProfilesFolder);
        for (int n = 1; n < 1000; n++)
        {
            string name = id + ".deleted-" + day + (n > 1 ? "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + (locked ? ".locked" : "");
            string path = Path.Combine(ProfilesFolder, name);
            if (!File.Exists(path) && !Directory.Exists(path)) return name;
        }
        throw new IOException("No free name for a deleted profile.");
    }

    /// <summary>Puts a moved folder or file back where it was, after the registry could not be written.</summary>
    void MoveBack(string name, string to, bool file, string? fromFolder = null)
    {
        string from = Path.Combine(fromFolder ?? ProfilesFolder, name);
        try
        {
            if (file) File.Move(from, to);
            else Directory.Move(from, to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile move back", e); }
    }

    // ── passwords ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The profile's data key, opened with <paramref name="password"/>; null (with the locked format's problem key)
    /// when the password is wrong or the key is damaged.</summary>
    public static string? UnwrapKey(ProfileEntry p, string password, out string problem)
    {
        problem = LockedFile.WrongOrDamaged;
        if (!p.Locked || string.IsNullOrEmpty(password)) return null;
        byte[] wrapped;
        try { wrapped = Convert.FromBase64String(p.Key); }
        catch (FormatException) { return null; }
        var plain = LockedFile.Unlock(wrapped, password, out problem);
        if (plain == null) return null;
        string key = Encoding.ASCII.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(CheckOf(key)), Encoding.ASCII.GetBytes(p.Check)))
        { problem = LockedFile.WrongOrDamaged; return null; }
        problem = "";
        return key;
    }

    public bool CheckPassword(string id, string password, out string problem) =>
        Find(Read(), id) is { Locked: true } p ? UnwrapKey(p, password, out problem) != null : (problem = "Profiles.Problem.NotThis") == "";

    static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    static string CheckOf(string key) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("ogive-profile:" + key))).ToLowerInvariant();
    static string Wrap(string key, string password) => Convert.ToBase64String(LockedFile.Lock(Encoding.ASCII.GetBytes(key), password));

    /// <summary>Sets or changes a profile's password (not the default one's). A new password on a locked profile needs the
    /// current one (its data key stays, sealed with the new password). A profile given its first password and not in use
    /// is sealed at once; the one in use is sealed when Ogive closes or switches.</summary>
    public bool SetPassword(string id, string inUse, string? current, string next, out string problem)
    {
        problem = "";
        var f = Read();
        if (id.Length == 0 || Find(f, id) is not { } p) { problem = "Profiles.Problem.NotThis"; return false; }
        if (string.IsNullOrEmpty(next) || next.Length < LockedFile.MinPassword) { problem = "Profiles.Problem.Short"; return false; }
        if (!LockedFile.Supported) { problem = LockedFile.NoAes; return false; }
        if (p.Locked)
        {
            var key = UnwrapKey(p, current ?? "", out problem);
            if (key == null) return false;
            p.Key = Wrap(key, next);
            Write(f);
            return true;
        }
        string folder = FolderOf(id);
        if (FolderBytes(folder) > Cap) { problem = "Profiles.Problem.TooBig"; return false; }
        string fresh = NewKey();
        Directory.CreateDirectory(folder);
        WriteKey(folder, fresh);   // the key first: a profile marked locked always has its key beside its plain folder
        p.Key = Wrap(fresh, next);
        p.Check = CheckOf(fresh);
        Write(f);
        if (id != inUse) Seal(id);
        return true;
    }

    /// <summary>Takes a profile's password away (the current one needed): its folder is plain again and its sealed file
    /// is deleted.</summary>
    public bool RemovePassword(string id, string current, out string problem)
    {
        var f = Read();
        if (id.Length == 0 || Find(f, id) is not { Locked: true } p) { problem = "Profiles.Problem.NotThis"; return false; }
        if (!Unseal(id, current, out problem)) return false;
        p.Key = ""; p.Check = "";
        Write(f);
        TryDelete(Path.Combine(FolderOf(id), KeyFile));
        TryDelete(PackOf(id));
        return true;
    }

    // ── sealing and opening ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Seals a locked profile's plain folder into its sealed file and removes the folder. True when it is sealed
    /// (or was already); false when it could not be (no right key beside it, too big, or a file problem): the folder is
    /// then left as it was.
    /// <para>The format is the same, the copies are not: the folder is zipped to a working file inside
    /// profiles/ (never the system's temp folder), read once into the one buffer the sealed file needs and sealed there;
    /// the sealed file is written beside, read back into that same buffer and opened in place, and checked against the zip
    /// file a piece at a time. Only then does it take the old sealed file's place and the plain folder go. One copy of the
    /// profile is held instead of four or five.</para>
    /// <para>Prints and browser copies go before the folder is packed. This run's own
    /// go only when <paramref name="clearThisRun"/> (the run ends and seals the profile in use, or a start seals what a
    /// crash left, before this run has made any); sealing another profile (Lock, Delete, a failed switch) clears only the copies of runs that have ended, so
    /// the prints the user has open from the profile in use stay.</para></summary>
    public bool Seal(string id, bool clearThisRun = false)
    {
        string folder = FolderOf(id);
        if (!Directory.Exists(folder)) return true;
        if (Find(Read(), id) is not { Locked: true } p) return false;
        if (clearThisRun) Ogive.Core.Privacy.TempFiles.Clear();
        else Ogive.Core.Privacy.TempFiles.ClearEnded();
        string mark = SealingMark + Guid.NewGuid().ToString("N")[..8];
        string zipFile = Path.Combine(ProfilesFolder, id + mark + ".zip"), sealedFile = Path.Combine(ProfilesFolder, id + mark + ".locked");
        byte[]? buffer = null;
        try
        {
            string? key = KeyBeside(folder, p);
            if (key == null) return false;
            if (FolderBytes(folder) > Cap) return false;
            Directory.CreateDirectory(ProfilesFolder);
            using (var zipOut = new FileStream(zipFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                Pack(folder, zipOut);
            long zipBytes = new FileInfo(zipFile).Length;
            const int extra = LockedFile.HeaderBytes + LockedFile.TagBytes;
            if (zipBytes > Array.MaxLength - extra) return false;
            buffer = GC.AllocateUninitializedArray<byte>(extra + (int)zipBytes);
            using (var zipIn = new FileStream(zipFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                zipIn.ReadExactly(buffer, extra, (int)zipBytes);
            LockedFile.LockInPlace(buffer, key, LockedFile.MinIterations);
            using (var sealedOut = new FileStream(sealedFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                sealedOut.Write(buffer);
                sealedOut.Flush(flushToDisk: true);
            }
            // read back before the plain folder goes: what is kept on disk must open with the key and give the zip
            using (var sealedIn = new FileStream(sealedFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (sealedIn.Length != buffer.Length) return false;
                sealedIn.ReadExactly(buffer);
            }
            if (!LockedFile.UnlockInPlace(buffer, key, out _) || !SameAs(buffer.AsSpan(extra), zipFile)) return false;
            File.Move(sealedFile, PackOf(id), overwrite: true);
            RemoveFolder(folder);
            return !Directory.Exists(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException
            or OutOfMemoryException)
        {
            Trouble.Log("profile seal", e);
            return false;
        }
        finally
        {
            if (buffer != null) CryptographicOperations.ZeroMemory(buffer);
            TryDelete(zipFile);
            TryDelete(sealedFile);
        }
    }

    /// <summary>Whether <paramref name="bytes"/> are the file's bytes, read a piece at a time.</summary>
    static bool SameAs(ReadOnlySpan<byte> bytes, string file)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (f.Length != bytes.Length) return false;
        var piece = new byte[1 << 16];
        int at = 0;
        while (at < bytes.Length)
        {
            int n = f.Read(piece, 0, Math.Min(piece.Length, bytes.Length - at));
            if (n <= 0 || !bytes.Slice(at, n).SequenceEqual(piece.AsSpan(0, n))) return false;
            at += n;
        }
        return true;
    }

    /// <summary>Opens a locked profile with its password: its sealed file unpacked to its folder (a plain folder already
    /// there is kept as it is: it is the newer), its key beside it. False with a problem key when the password is wrong
    /// or the file does not open.</summary>
    public bool Unseal(string id, string password, out string problem)
    {
        var f = Read();
        if (Find(f, id) is not { Locked: true } p) { problem = "Profiles.Problem.NotThis"; return false; }
        string? key = UnwrapKey(p, password, out problem);
        if (key == null) return false;
        string folder = FolderOf(id), pack = PackOf(id);
        try
        {
            if (!Directory.Exists(folder))
            {
                if (File.Exists(pack))
                {
                    // Opened in place, one copy held
                    var data = BoundedFile.ReadAllBytes(pack, MaxPack + 4096);
                    try
                    {
                        if (!LockedFile.UnlockInPlace(data, key, out problem)) { problem = LockedFile.WrongOrDamaged; return false; }
                        const int extra = LockedFile.HeaderBytes + LockedFile.TagBytes;
                        Unpack(new MemoryStream(data, extra, data.Length - extra, writable: false), folder);
                    }
                    finally { CryptographicOperations.ZeroMemory(data); }
                }
                else Directory.CreateDirectory(folder);
            }
            WriteKey(folder, key);
            problem = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FileTooLargeException)
        {
            Trouble.Log("profile open", e);
            problem = LockedFile.WrongOrDamaged;
            return false;
        }
    }

    /// <summary>A one-time ticket for the start that follows a switch to an opened locked profile.</summary>
    public string IssueTicket(string id)
    {
        string ticket = NewKey();
        AtomicFile.WriteAllText(Path.Combine(FolderOf(id), TicketFile), ticket, new UTF8Encoding(false));
        return ticket;
    }

    /// <summary>Whether <paramref name="ticket"/> is the folder's ticket and still fresh; the ticket file is used up either way.</summary>
    bool TakeTicket(string folder, string? ticket)
    {
        string file = Path.Combine(folder, TicketFile);
        if (!File.Exists(file)) return false;
        try
        {
            bool fresh = DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TicketLife;
            string kept = File.ReadAllText(file).Trim();
            return fresh && !string.IsNullOrEmpty(ticket) && kept.Length == 64
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(kept), Encoding.ASCII.GetBytes(ticket.Trim()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally { TryDelete(file); }
    }

    /// <summary>A start: leftovers of a sealing cleared, every locked profile's plain folder sealed again (a crash or a
    /// switch left it), except the one in use when the start was handed its ticket. A locked profile in use without one
    /// is not opened: the default one is used and <see cref="ProfileStart.AskUnlock"/> names it. <paramref name="owner"/>
    /// false (another Ogive may be running): nothing is sealed or written, and no locked profile is opened.</summary>
    public ProfileStart Start(string? ticket, bool owner = true)
    {
        if (!Any) return new("", null, "");
        if (owner) ClearLeftovers();
        var f = Read();
        string active = f.Active;
        bool activeOpen = false;
        var notSealed = new List<string>();   // What is left open (for any reason)
        foreach (var p in f.Profiles.Where(p => p.Locked))
        {
            string folder = FolderOf(p.Id);
            if (!Directory.Exists(folder)) continue;
            if (owner && p.Id == active && TakeTicket(folder, ticket) && KeyBeside(folder, p) != null)
            {
                activeOpen = true;
                if (OverCap(p)) notSealed.Add(p.Id);
                continue;
            }
            // a start: this run has made no copy yet, so every copy left goes, as before
            if (owner && !Seal(p.Id, clearThisRun: true)) notSealed.Add(p.Id);
        }
        if (active.Length == 0) return new("", null, "", notSealed);
        var entry = Find(f, active)!;
        if (entry.Locked && !activeOpen)
        {
            if (owner) { f.Active = ""; Write(f); }
            return new("", null, active, notSealed);
        }
        string mine = FolderOf(active);
        if (owner) Directory.CreateDirectory(mine);
        return new(active, mine, "", notSealed);
    }

    // ── files ────────────────────────────────────────────────────────────────────────────────────────────────

    static void WriteKey(string folder, string key) => AtomicFile.WriteAllText(Path.Combine(folder, KeyFile), key, new UTF8Encoding(false));

    /// <summary>The key kept beside a plain folder, when it is this profile's (its hash matches).</summary>
    static string? KeyBeside(string folder, ProfileEntry p)
    {
        try
        {
            string file = Path.Combine(folder, KeyFile);
            if (!File.Exists(file)) return null;
            string key = File.ReadAllText(file).Trim();
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(CheckOf(key)), Encoding.ASCII.GetBytes(p.Check)) ? key : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static bool Skipped(string rel) => rel is KeyFile or TicketFile;

    static IEnumerable<FileInfo> FilesOf(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false });

    /// <summary>A locked profile whose plain folder is on disk and over <see cref="Cap"/>: no seal can take
    /// it (the sealed format is one piece held in memory; a chunked one is a known gap), so it stays open.</summary>
    public bool OverCap(string id) => Find(Read(), id) is { } p && OverCap(p);

    bool OverCap(ProfileEntry p)
    {
        if (!p.Locked) return false;
        try { return FolderBytes(FolderOf(p.Id)) > Cap; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static long FolderBytes(string folder) => Directory.Exists(folder) ? FilesOf(folder).Sum(f => f.Length) : 0;

    /// <summary>The folder as a zip (the key and ticket left out), written to <paramref name="to"/>.</summary>
    static void Pack(string folder, Stream to)
    {
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in FilesOf(folder))
            {
                string rel = Path.GetRelativePath(folder, file.FullName).Replace('\\', '/');
                if (Skipped(rel)) continue;
                var entry = zip.CreateEntry(rel, CompressionLevel.Fastest);
                entry.LastWriteTime = file.LastWriteTime;
                using var into = entry.Open();
                using var from = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                from.CopyTo(into);
            }
    }

    /// <summary>Unpacks into a new folder beside <paramref name="folder"/>, then moves it into place: every name stays inside
    /// the folder, sizes within <see cref="MaxPack"/>; a bad pack throws with nothing left.</summary>
    static void Unpack(Stream zipBytes, string folder)
    {
        string opening = folder + ".opening-" + Guid.NewGuid().ToString("N")[..8];
        string full = Path.GetFullPath(opening) + Path.DirectorySeparatorChar;
        try
        {
            Directory.CreateDirectory(opening);
            using var zip = new ZipArchive(zipBytes, ZipArchiveMode.Read);
            long total = 0;
            foreach (var e in zip.Entries)
            {
                string name = e.FullName;
                if (name.Length == 0 || name.Contains('\\') || name.Contains(':') || name.StartsWith('/') || name.Split('/').Any(s => s is ".." or "."))
                    throw new InvalidDataException("A name in the profile's file is not allowed.");
                string dest = Path.GetFullPath(Path.Combine(opening, name));
                if (!dest.StartsWith(full, StringComparison.Ordinal)) throw new InvalidDataException("A name in the profile's file is not allowed.");
                if (name.EndsWith('/')) { Directory.CreateDirectory(dest); continue; }
                total += e.Length;
                if (total > MaxPack) throw new InvalidDataException("The profile's file is too big.");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var from = e.Open();
                using var to = new FileStream(dest, FileMode.CreateNew, FileAccess.Write);
                from.CopyTo(to);
            }
            Directory.Move(opening, folder);
        }
        catch
        {
            RemoveFolder(opening);
            throw;
        }
    }

    /// <summary>Removes a folder: renamed aside first (so a half-removed folder is never taken for the profile), then deleted;
    /// what cannot be deleted now is cleared at the next start.</summary>
    static void RemoveFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        string aside = folder + ".trash-" + Guid.NewGuid().ToString("N")[..8];
        try { Directory.Move(folder, aside); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { aside = folder; }
        try { Directory.Delete(aside, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile folder", e); }
    }

    /// <summary>A start's tidy-up of profiles/: a removal's, an opening's and a seal's leftovers go; a deleted
    /// profile's copy goes only once it is older than <see cref="KeepDays"/> days (a name that does not read as one, or a
    /// day still to come, is kept), and profiles.json forgets copies that are gone. A live profile's folder or sealed file
    /// never matches a deleted copy's name.</summary>
    internal void ClearLeftovers()
    {
        if (!Directory.Exists(ProfilesFolder)) return;
        var today = Today().Date;
        bool Old(DateTime day) => (today - day.Date).TotalDays > KeepDays;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(ProfilesFolder).ToList())
            {
                string name = Path.GetFileName(dir);
                if (name.Contains(".trash-", StringComparison.Ordinal) || name.Contains(".opening-", StringComparison.Ordinal)) RemoveFolder(dir);
                else if (ProfileBook.DeletedName(name, out _, out var day, out bool locked) && !locked && Old(day)) RemoveFolder(dir);
            }
            foreach (var file in Directory.EnumerateFiles(ProfilesFolder).ToList())
            {
                string name = Path.GetFileName(file);
                if (name.Contains(SealingMark, StringComparison.Ordinal)) TryDelete(file);
                else if (ProfileBook.DeletedName(name, out _, out var day, out bool locked) && locked && Old(day)) TryDelete(file);
            }
            if (Any)
            {
                var f = Read();
                if (f.Deleted.RemoveAll(d => !DeletedCopyThere(d)) > 0) Write(f);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile leftovers", e); }
    }

    static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile file", e); }
    }
}
