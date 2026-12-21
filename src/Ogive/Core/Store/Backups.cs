using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>your-data.json, the Your data sheet's own settings: how many backups to keep and whether one is made
/// by itself once a day.</summary>
public sealed class YourDataFile : SideDoc
{
    public int KeepBackups { get; set; } = Backups.DefaultKeep;
    public bool AutoBackup { get; set; } = true;
}

/// <summary>A backup on disk.</summary>
public sealed record BackupInfo(string Path, DateTime Made, long Bytes)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>What a restore did.</summary>
public sealed record RestoreResult(IReadOnlyList<string> Restored, string? Before);

/// <summary>Dated local backups of Ogive's own data, the side files (<c>*.json</c> in the data folder: brass lots,
/// range days, plans, stock, spreads, explorer, rifles, workups, the load history's index …) and range mode's journals
/// (<c>range-journal/*.jsonl</c>), never prefs.json or this sheet's own settings.
/// A backup is one zip, <c>backups/ogive-backup-yyyy-MM-dd-HHmmss.zip</c> beside the side files, with a manifest that holds
/// each file's SHA-256, written atomically (GMP's <see cref="AtomicFile"/>). One is made by itself once a day when Ogive
/// starts; the oldest beyond the keep-count the user sets are removed. A restore asks first, makes a backup of the files as
/// they are, checks every name, size and hash before it writes anything, writes each file atomically and leaves files made
/// since alone. The load history's kept copies (<c>load-history/</c>) are never removed by Ogive, so a restored index finds
/// them, and a restore merges the history index rather than writing it back (versions kept since the backup stay listed).
/// Two backups in one second are told apart by their suffix (<c>-2</c>, <c>-3</c> …); a backup named for a time after now
/// (a clock that was wrong) is listed but never counted by <see cref="Daily"/> or <see cref="Prune"/>. Nothing leaves the
/// PC.</summary>
public static partial class Backups
{
    public const string Name = "your-data";
    public const int Schema = 1;
    public const int DefaultKeep = 10, MinKeep = 1, MaxKeep = 100;
    public const string Prefix = "ogive-backup-";
    /// <summary>The most files one backup holds, and the largest backup read.</summary>
    public const int MaxFiles = 200;
    public const long MaxBackupBytes = 512L << 20;
    /// <summary>The most bytes all of a backup's files hold together, once read.</summary>
    public const long MaxTotalBytes = 256L << 20;
    const string Manifest = "manifest.json";

    public static readonly SideKind<YourDataFile> Kind = new(Name, Schema, Tidy);
    public static SideBook<YourDataFile> Open(SideStore store) => new(store, Kind);

    public static void Tidy(YourDataFile f) => f.KeepBackups = Math.Clamp(f.KeepBackups, MinKeep, MaxKeep);

    public static string Folder(SideStore store) => System.IO.Path.Combine(store.Folder, "backups");

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,63}\.json$")]
    private static partial Regex SideName();
    [GeneratedRegex(@"^range-journal/[A-Za-z0-9_-]{1,64}\.jsonl$")]
    private static partial Regex JournalName();
    [GeneratedRegex(@"^ogive-backup-(\d{4}-\d{2}-\d{2}-\d{6})(-\d{1,3})?\.zip$")]
    private static partial Regex BackupName();

    /// <summary>A side file a backup holds and a restore may write: a plain lower-case name, never prefs.json nor this
    /// sheet's own settings.</summary>
    public static bool IsSideName(string name) =>
        SideName().IsMatch(name) && name != "prefs.json" && name != Name + ".json"
        && name != Profiles.ProfileBook.Name + ".json";   // The list of profiles is not one profile's data

    /// <summary>the range mode journals a backup holds too (<c>range-journal/&lt;workup id&gt;.jsonl</c>, see
    /// <see cref="RangeJournal"/>): shots taken at the bench that are not in workups.json yet wait there until the Workup
    /// guide lands them, so a backup made in between still has them.</summary>
    public static bool IsJournalName(string name) =>
        JournalName().IsMatch(name) && name.StartsWith(RangeJournal.Folder + "/", StringComparison.Ordinal) && name.EndsWith(RangeJournal.Extension, StringComparison.Ordinal);

    /// <summary>The range mode journals there are now, as (entry name, path).</summary>
    public static IReadOnlyList<(string Name, string Path)> JournalFiles(SideStore store)
    {
        string dir = RangeJournal.FolderOf(store);
        if (!Directory.Exists(dir)) return [];
        try
        {
            return Directory.EnumerateFiles(dir, "*" + RangeJournal.Extension)
                .Select(p => (Name: RangeJournal.Folder + "/" + System.IO.Path.GetFileName(p), Path: p)).Where(j => IsJournalName(j.Name))
                .OrderBy(j => j.Name, StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Where an entry of a backup lives in the data folder.</summary>
    static string PathIn(SideStore store, string name) => System.IO.Path.Combine(store.Folder, name.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>The side files there are now.</summary>
    public static IReadOnlyList<string> SideFiles(SideStore store)
    {
        if (!Directory.Exists(store.Folder)) return [];
        try
        {
            return Directory.EnumerateFiles(store.Folder, "*.json").Where(p => IsSideName(System.IO.Path.GetFileName(p)))
                .OrderBy(p => p, StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The backups there are, newest first.</summary>
    public static IReadOnlyList<BackupInfo> List(SideStore store)
    {
        string folder = Folder(store);
        if (!Directory.Exists(folder)) return [];
        var list = new List<(BackupInfo Info, int Seq)>();
        try
        {
            foreach (var f in new DirectoryInfo(folder).EnumerateFiles(Prefix + "*.zip"))
                if (BackupName().Match(f.Name) is { Success: true } m
                    && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var made))
                    list.Add((new(f.FullName, made, f.Length), m.Groups[2].Success ? int.Parse(m.Groups[2].Value[1..], CultureInfo.InvariantCulture) : 1));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // Two backups of the same second are told apart by the suffix Make gave the later one (none
        // counts as 1), as a number: "-10" is newer than "-9", and both newer than the one with no suffix
        return list.OrderByDescending(b => b.Info.Made).ThenByDescending(b => b.Seq).Select(b => b.Info).ToList();
    }

    /// <summary>The backups made by now, newest first: one named for a later time (left by a clock that was wrong) is
    /// never counted as the newest, nor pruned.</summary>
    static IEnumerable<BackupInfo> MadeBy(SideStore store, DateTime now) => List(store).Where(b => b.Made <= now);

    /// <summary>Makes a backup of every side file now. Null when there is nothing to back up. Throws the file problem when
    /// it could not be written (no part of a backup is left behind: the zip is written atomically).</summary>
    public static string? Make(SideStore store, DateTime? now = null, string? password = null)
    {
        var files = SideFiles(store);
        var parts = new List<(string Name, byte[] Bytes)>();
        foreach (var p in files)
        {
            try { parts.Add((System.IO.Path.GetFileName(p), ReadShared(p, SideStore.MaxBytes))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("backing up " + System.IO.Path.GetFileName(p), e); }
        }
        foreach (var (name, p) in JournalFiles(store))
        {
            try
            {
                // A journal with no whole line (power lost during the first tap) holds no shots and
                // would only make the backup fail its check; it is left out, and so is one with no shots left
                var bytes = ReadShared(p, SideStore.MaxBytes);
                if (RangeJournal.Count(RangeJournal.Parse(bytes)) > 0) parts.Add((name, bytes));
                else Trouble.Log("backing up " + name, new InvalidDataException("no shots in the journal: left out"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("backing up " + name, e); }
        }
        if (parts.Count == 0) return null;
        var when = now ?? DateTime.Now;
        string folder = Folder(store);
        Directory.CreateDirectory(folder);
        string stem = Prefix + when.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        string path = System.IO.Path.Combine(folder, stem + ".zip");
        for (int i = 2; File.Exists(path) && i < 1000; i++) path = System.IO.Path.Combine(folder, $"{stem}-{i}.zip");
        var manifest = new BackupManifest
        {
            Made = when.ToString("o", CultureInfo.InvariantCulture),
            Files = parts.Select(p => new BackupEntry { Name = p.Name, Sha256 = LoadHistory.HashOf(p.Bytes), Bytes = p.Bytes.LongLength }).ToList(),
        };
        void Zip(Stream s)
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Create, leaveOpen: true);
            Add(zip, Manifest, JsonSerializer.SerializeToUtf8Bytes(manifest, SideStore.Json));
            foreach (var (name, bytes) in parts) Add(zip, name, bytes);
        }
        if (password == null) AtomicFile.Write(path, Zip);
        else
        {
            // A backup made by hand may be locked with a password (Privacy.LockedFile); the name stays
            using var plain = new MemoryStream();
            Zip(plain);
            AtomicFile.WriteAllBytes(path, Privacy.LockedFile.Lock(plain.ToArray(), password));
        }
        return path;
    }

    /// <summary>A side file's bytes, read while the window may write it: the daily backup runs off the
    /// screen's thread, and a reader that shares only Read would make a save's atomic rename fail on Windows.</summary>
    internal static byte[] ReadShared(string path, long max)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length > max) throw new FileTooLargeException(path, max);
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    internal static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);   // the same files make the same zip
        using var w = entry.Open();
        w.Write(bytes);
    }

    /// <summary>Removes the oldest backups beyond <paramref name="keep"/>; only files named as Ogive names its backups, and
    /// never one named for a time after <paramref name="now"/> (it is not counted either). Returns how many were removed.</summary>
    public static int Prune(SideStore store, int keep, DateTime? now = null)
    {
        keep = Math.Clamp(keep, MinKeep, MaxKeep);
        int removed = 0;
        foreach (var old in MadeBy(store, now ?? DateTime.Now).Skip(keep).ToList())
        {
            try { File.Delete(old.Path); removed++; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("removing an old backup", e); }
        }
        return removed;
    }

    /// <summary>Once a day, when Ogive starts: a backup when the setting is on and none was made today, then the oldest
    /// beyond the keep-count go. Never throws (a failure is logged; the next start tries again). Returns the backup made.</summary>
    public static string? Daily(SideStore store, DateTime? now = null)
    {
        try
        {
            var settings = SideStore.ReadOne(Kind, store.PathOf(Name)) ?? new YourDataFile();
            Tidy(settings);
            if (!settings.AutoBackup) return null;
            var when = now ?? DateTime.Now;
            if (MadeBy(store, when).FirstOrDefault() is { } last && last.Made.Date == when.Date) return null;
            string? made = Make(store, when);
            Prune(store, settings.KeepBackups, when);
            return made;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trouble.Log("daily backup", e);
            return null;
        }
    }

    /// <summary>Reads and checks a backup: every entry a side file named as <see cref="IsSideName"/> says, within
    /// <see cref="SideStore.MaxBytes"/>, a JSON object, with the size and SHA-256 its manifest gives; nothing else in it.
    /// Null (and <paramref name="problem"/> the reason key) when any check fails: nothing is then written.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)>? Check(string path, out string problem) => Check(path, out problem, MaxTotalBytes);

    /// <summary><see cref="Check(string, out string)"/> for a backup that may be locked.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)>? Check(string path, out string problem, string? password) =>
        Check(path, out problem, MaxTotalBytes, password);

    internal static IReadOnlyList<(string Name, byte[] Bytes)>? Check(string path, out string problem, long maxTotal, string? password = null)
    {
        problem = "YourData.Backup.Damaged";
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBackupBytes) return null;
            byte[] all = BoundedFile.ReadAllBytes(path, MaxBackupBytes);
            if (!Privacy.LockedFile.Open(ref all, password, out problem)) return null;
            problem = "YourData.Backup.Damaged";
            if (TooManyEntries(all, MaxFiles + 1)) return null;
            using var zip = new ZipArchive(new MemoryStream(all), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxFiles + 1) return null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            byte[]? manifestBytes = null;
            var parts = new List<(string Name, byte[] Bytes)>();
            var torn = new List<(string Name, byte[] Bytes)>();
            long total = 0;
            foreach (var e in zip.Entries)
            {
                if (!seen.Add(e.FullName)) return null;
                if (e.FullName == Manifest) { manifestBytes = ReadEntry(e, 1 << 20); if (manifestBytes == null) return null; continue; }
                bool journal = IsJournalName(e.FullName);
                if (!journal && !IsSideName(e.FullName)) return null;
                if (e.Length > SideStore.MaxBytes) { problem = "YourData.Backup.TooBig"; return null; }   // Too big, not damaged
                var bytes = ReadEntry(e, Math.Min(SideStore.MaxBytes, maxTotal - total));   // the running total caps what is read
                if (bytes == null) return null;
                total += bytes.LongLength;
                // A journal that does not read (a backup made in earlier versions could carry one torn
                // by a flat battery) holds no shots to put back: it is checked against the manifest below, then left out
                if (journal && RangeJournal.Parse(bytes) == null) { torn.Add((e.FullName, bytes)); continue; }
                if (!journal && !IsJsonObject(bytes)) return null;
                parts.Add((e.FullName, bytes));
            }
            if (manifestBytes == null) return null;
            var manifest = JsonSerializer.Deserialize<BackupManifest>(manifestBytes, SideStore.Json);
            if (manifest?.Files is not { } listed || listed.Count != parts.Count + torn.Count) return null;
            foreach (var (name, bytes) in parts.Concat(torn))
            {
                var entry = listed.FirstOrDefault(f => f?.Name == name);
                if (entry == null || entry.Bytes != bytes.LongLength || !string.Equals(entry.Sha256, LoadHistory.HashOf(bytes), StringComparison.Ordinal)) return null;
            }
            problem = "";
            return parts;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The zip's own count of its entries (its end-of-central-directory record) is over <paramref name="max"/>, or
    /// says it needs Zip64 (no file Ogive writes does): read before the zip reader lists every entry, which a planted file
    /// of many empty entries would make costly. A file with no such record is left to the zip reader.</summary>
    internal static bool TooManyEntries(byte[] zip, int max)
    {
        const int Eocd = 22;
        for (int i = zip.Length - Eocd; i >= Math.Max(0, zip.Length - Eocd - 0xFFFF); i--)
            if (zip[i] == 0x50 && zip[i + 1] == 0x4b && zip[i + 2] == 0x05 && zip[i + 3] == 0x06)
            {
                int count = zip[i + 10] | zip[i + 11] << 8;
                return count > max;   // 0xFFFF (Zip64) is over every cap Ogive has
            }
        return false;
    }

    /// <summary>An entry's bytes, read to at most <paramref name="max"/> (its stated size is not trusted); null past it.</summary>
    internal static byte[]? ReadEntry(ZipArchiveEntry e, long max)
    {
        if (e.Length > max) return null;
        using var s = e.Open();
        using var output = new MemoryStream();
        byte[] buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer)) > 0)
        {
            if (output.Length + n > max) return null;
            output.Write(buffer, 0, n);
        }
        return output.ToArray();
    }

    static bool IsJsonObject(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 });
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Puts a checked backup's files back. Reads every file it writes as it is now first (one that cannot be read
    /// stops the restore before anything is written), makes a backup of the files as they are (its path is returned with
    /// the names restored), then writes each file atomically; when one cannot be written, those already written are put
    /// back as they were and the problem is thrown. The load history's index is merged, not written
    /// back: every version in either index stays listed (S4). Files the backup does not hold (made since) are left alone;
    /// the .bak, the last good copy, is left as it is. Every book open on a restored file reads it again
    /// (<see cref="SideStore.Replaced"/>). Null when the backup did not pass <see cref="Check"/> (nothing written then).</summary>
    public static RestoreResult? Restore(SideStore store, string backup, out string problem, DateTime? now = null, string? password = null)
    {
        var all = Check(backup, out problem, password);
        if (all == null) return null;
        // a range mode journal there now holds shots taken since (each line is the whole pending state): it is kept, and
        // the backup made first holds it as well
        var parts = all.Where(p => !IsJournalName(p.Name) || !File.Exists(PathIn(store, p.Name))).ToList();
        var was = new List<(string File, byte[]? Bytes)>();
        foreach (var (name, _) in parts)
        {
            string file = PathIn(store, name);
            was.Add((file, File.Exists(file) ? ReadShared(file, BoundedFile.MaxBytes) : null));
        }
        string? before = Make(store, now);
        var restored = new List<string>();
        try
        {
            for (int i = 0; i < parts.Count; i++)
            {
                var (name, bytes) = parts[i];
                if (name == LoadHistory.Name + ".json") bytes = MergeHistory(was[i].Bytes, bytes);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(was[i].File)!);
                AtomicFile.WriteAllBytes(was[i].File, bytes);
                restored.Add(name);
            }
        }
        catch (Exception)
        {
            for (int i = restored.Count - 1; i >= 0; i--)
            {
                var (file, bytes) = was[i];
                try
                {
                    if (bytes == null) File.Delete(file);
                    else AtomicFile.WriteAllBytes(file, bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("putting back " + System.IO.Path.GetFileName(file), e); }
                SideStore.Replaced(file);
            }
            throw;
        }
        for (int i = 0; i < restored.Count; i++) SideStore.Replaced(was[i].File);
        return new(restored, before);
    }

    /// <summary>The load history's index as a restore writes it: every version of either index once (by id and hash), so
    /// versions kept since the backup stay listed and their kept copies stay found. A current index that does not read is
    /// replaced by the backup's (it is in the backup made first).</summary>
    internal static byte[] MergeHistory(byte[]? current, byte[] fromBackup)
    {
        var now = ReadHistory(current);
        var then = ReadHistory(fromBackup);
        if (now == null || then == null) return now == null ? fromBackup : current!;
        var merged = new HistoryFile { Schema = Math.Max(now.Schema, then.Schema), Extra = now.Extra };
        foreach (var g in then.Loads.Concat(now.Loads).GroupBy(l => l.Load.Path, BrassLots.PathComparer))
        {
            var last = g.Last();   // the link as it is now
            var seen = new HashSet<(string, string)>();
            last.Versions = g.SelectMany(l => l.Versions).Where(v => seen.Add((v.Id, v.Hash))).ToList();
            merged.Loads.Add(last);
        }
        LoadHistory.Tidy(merged);
        return JsonSerializer.SerializeToUtf8Bytes(merged, SideStore.Json);
    }

    static HistoryFile? ReadHistory(byte[]? bytes)
    {
        if (bytes == null) return null;
        try
        {
            var f = JsonSerializer.Deserialize<HistoryFile>(bytes, SideStore.Json);
            if (f != null) LoadHistory.Tidy(f);
            return f;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>A backup's manifest: when it was made and each file's size and SHA-256.</summary>
public sealed class BackupManifest
{
    public int Schema { get; set; } = 1;
    public string Made { get; set; } = "";
    public List<BackupEntry> Files { get; set; } = [];
}

public sealed class BackupEntry
{
    public string Name { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
}
