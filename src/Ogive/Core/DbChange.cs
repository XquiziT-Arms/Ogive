using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Grt.Apply;
using Grt.Core;
using Grt.Delta;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>An older database to compare the one in use with: a copy GMP's updater kept beside the database before it
/// applied an update (<c>&lt;db&gt;.bak-&lt;time&gt;-&lt;hex&gt;</c>, its data version in <c>&lt;copy&gt;.version</c>), or a
/// database file or folder the user picked. <see cref="Version"/> is 0 when no version is known.</summary>
public sealed record OldDatabase(string Path, int Version, DateTime When, bool Backup);

/// <summary>What a GMP update file (.grtupd) touches, read with GMP's own reader: per table the ids it writes and the ids it
/// deletes, and the data version it brings. Its signature is not checked: Ogive only lists, it never applies.</summary>
public sealed record UpdateTouch(string Path, int? FromVersion, int ToVersion,
    IReadOnlyDictionary<string, HashSet<long>> Written, IReadOnlyDictionary<string, HashSet<long>> Deleted);

/// <summary>One entry of a load that the database changed: the table (caliber, projectile, propellant), its identity
/// (GMP's <see cref="DbEntry.Key(string,string,string,string)"/>), its name, its row in the database in use (0 when
/// removed), whether it is <see cref="Removed"/>, a hash of the new row's values (a choice holds until the row changes
/// again), the columns whose values changed, and whether the load still held the old database's values.
/// <see cref="CantTell"/>: checked against an update file, which holds no row as it was before, so Ogive
/// cannot tell whether the load held the database's values or the user's own (<see cref="LoadHeldOld"/> is then false).</summary>
public sealed record DbPart(string Table, string Key, string Name, long NewId, bool Removed, string NewHash,
    IReadOnlyList<string> Columns, bool LoadHeldOld, bool CantTell = false);

/// <summary>A load that uses changed entries: its file, its name, its identity, the entries, and the SHA-256 of the file's
/// bytes when it was checked (a choice is refused when the file changed since).</summary>
public sealed record DbChangeItem(string Path, string Title, LoadIdentity Id, IReadOnlyList<DbPart> Parts, string FileHash)
{
    /// <summary>Only removed entries: the load can keep its own data, there is nothing new to use.</summary>
    public bool OnlyRemoved => Parts.All(p => p.Removed);
}

/// <summary>A check of the user's loads: the loads with changes, how many load files were read, and how many could not be.</summary>
public sealed record DbChangeScan(IReadOnlyList<DbChangeItem> Items, int Checked, int Unreadable);

/// <summary>After a GMP database update, which powders, bullets and cartridges used in the user's
/// loads changed, and each such load run with the old and the new data. Everything about the database is GMP's code:
/// rows are found with its search and its identity rule (<see cref="DbEntry.Key(string,UserEntry)"/>), compared with its
/// <see cref="DbEntry.SameValues"/>, written into a load with its <see cref="ReloadingDb.Apply"/> (then the seating depth
/// linked to the cartridge length as a pick from the database does), and update files and data versions are read with its
/// Grt.Delta and <see cref="VersionState"/>. Nothing here writes a file or goes on the network.</summary>
public static class DbChange
{
    public static readonly IReadOnlyList<string> Tables = ["caliber", "projectile", "propellant"];

    /// <summary>The columns not compared for the list of what changed: the dates GMP stamps on a row and its pictures.</summary>
    static bool Compared(string column) =>
        column is not ("cdate" or "mdate") && !column.StartsWith("image", StringComparison.OrdinalIgnoreCase);

    // ── the older database ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The copies GMP's updater kept beside <paramref name="dbPath"/> before each update, newest first (by name, as
    /// GMP's own pruner orders them), each with its data version (0 when it has none). Empty for a folder or no file.</summary>
    public static IReadOnlyList<OldDatabase> Backups(string? dbPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dbPath) || Directory.Exists(dbPath) || !File.Exists(dbPath)) return [];
            string dir = Path.GetDirectoryName(Path.GetFullPath(dbPath))!;
            return Directory.GetFiles(dir, Path.GetFileName(dbPath) + ".bak-*")
                .Where(f => !f.EndsWith(".version", StringComparison.Ordinal) && !f.EndsWith(".tmp", StringComparison.Ordinal)
                    && !f.Contains(".version.tmp", StringComparison.Ordinal))
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Select(f => new OldDatabase(f, VersionOf(f), WhenOf(f), true))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>The data version GMP keeps beside a database (<see cref="VersionState"/>); 0 when there is none or it does
    /// not read.</summary>
    public static int VersionOf(string dbPath)
    {
        try { return new VersionState(dbPath).Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { return 0; }
    }

    /// <summary>When an updater copy was made: the UTC time in its name (<c>.bak-yyyyMMddHHmmssfff-</c>), else the file's.</summary>
    static DateTime WhenOf(string path)
    {
        string name = Path.GetFileName(path);
        int at = name.LastIndexOf(".bak-", StringComparison.Ordinal);
        if (at >= 0 && name.Length >= at + 5 + 17
            && DateTime.TryParseExact(name.Substring(at + 5, 17), "yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t))
            return t;
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return DateTime.MinValue; }
    }

    /// <summary>An older database the user picked (a file or GMP's plain folder), with its data version when it has one.</summary>
    public static OldDatabase Picked(string path)
    {
        DateTime when;
        try { when = Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { when = DateTime.MinValue; }
        return new(path, Directory.Exists(path) ? 0 : VersionOf(path), when, false);
    }

    /// <summary>Reads what a GMP update file touches with GMP's own package and payload readers. Throws as they do
    /// (<see cref="InvalidDataException"/> and the file problems) for a file that is not one.</summary>
    public static UpdateTouch ReadUpdate(string path)
    {
        var file = BoundedFile.ReadAllBytes(path, GrtUpdPackage.MaxPayloadBytes + GrtUpdPackage.MaxManifestBytes + 4096);
        var package = GrtUpdPackage.Read(file);
        var set = PayloadSerializer.Deserialize(package.Payload);
        var written = Tables.ToDictionary(t => t, _ => new HashSet<long>());
        var deleted = Tables.ToDictionary(t => t, _ => new HashSet<long>());
        foreach (var t in set.Tables)
        {
            if (!written.TryGetValue(t.Table, out var w)) continue;
            foreach (var row in t.Upserts)
                if (row.TryGetValue("id", out var id) && id != null && long.TryParse(Convert.ToString(id, System.Globalization.CultureInfo.InvariantCulture),
                        System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long n))
                    w.Add(n);
            foreach (var id in t.SoftDeletes) deleted[t.Table].Add(id);
        }
        return new(path, package.Manifest.FromVersion, package.Manifest.ToVersion, written, deleted);
    }

    // ── the check ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Checks each load file against the database in use: with an older database, the entries whose row there
    /// and here differ (or that are gone here); with an update file instead, the entries it wrote whose values here are
    /// not the load's (or that it deleted). A path given twice, a file that is not a load and a load with no database
    /// entry are passed over; a load that does not open is counted in <see cref="DbChangeScan.Unreadable"/>.</summary>
    public static DbChangeScan Scan(IEnumerable<string> paths, ReloadingDb now, ReloadingDb? old, UpdateTouch? touch, CancellationToken token = default)
    {
        var items = new List<DbChangeItem>();
        int read = 0, bad = 0;
        var seen = new HashSet<string>(BrassLots.PathComparer);
        foreach (var raw in paths)
        {
            token.ThrowIfCancellationRequested();
            string path;
            try { path = Path.GetFullPath(raw); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!GrtLoadFile.IsLoadPath(path) || !seen.Add(path) || !File.Exists(path)) continue;
            byte[] bytes;
            LoadDocument doc;
            try
            {
                bytes = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
                doc = GrtLoadFile.Open(path);
            }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
            {
                bad++;
                continue;
            }
            read++;
            var parts = Parts(doc, now, old, touch);
            if (parts.Count > 0)
                items.Add(new(path, Path.GetFileNameWithoutExtension(path), LoadLinks.IdentityOf(doc, path), parts, LoadHistory.HashOf(bytes)));
        }
        return new(items, read, bad);
    }

    /// <summary>The changed entries of one load (an empty list when none).</summary>
    public static IReadOnlyList<DbPart> Parts(LoadDocument doc, ReloadingDb now, ReloadingDb? old, UpdateTouch? touch)
    {
        var parts = new List<DbPart>();
        if (!now.Available) return parts;
        foreach (var table in Tables)
        {
            var held = DbEntry.FromLoad(table, doc).ToDictionary(c => c.Column, c => c.Value, StringComparer.OrdinalIgnoreCase);
            string Get(string c) => held.TryGetValue(c, out var v) ? v : "";
            string name = Get(DbEntry.NameColumn(table)).Trim();
            if (name.Length == 0) continue;
            string key = DbEntry.Key(table, Get("mname"), name, Get("lotid"));
            if (old is { Available: true })
            {
                var was = Find(old, table, name, key, doc, preferId: null);
                if (was == null) continue;   // not an entry of the older database: nothing to compare with
                var (oldItem, oldEntry) = was.Value;
                bool loadHeld = DbEntry.SameValues(table, doc, oldEntry);
                var isNow = Find(now, table, name, key, doc, preferId: oldItem.Id);
                if (isNow == null) { parts.Add(new(table, key, name, 0, true, "removed", [], loadHeld)); continue; }
                var (newItem, newEntry) = isNow.Value;
                // the old row's values as the load would hold them, against the new row: GMP's own comparison
                var withOld = new LoadDocument(doc.Snapshot());
                old.Apply(table, oldItem.Id, withOld);
                if (DbEntry.SameValues(table, withOld, newEntry)) continue;
                parts.Add(new(table, key, name, newItem.Id, false, HashOf(newEntry), Differences(oldEntry, newEntry), loadHeld));
            }
            else if (touch != null)
            {
                var isNow = Find(now, table, name, key, doc, preferId: null);
                if (isNow == null)
                {
                    if (touch.Deleted.TryGetValue(table, out var gone) && gone.Any(id => KeyOf(now, table, id) == key))
                        parts.Add(new(table, key, name, 0, true, "removed", [], LoadHeldOld: false, CantTell: true));
                    continue;
                }
                var (newItem, newEntry) = isNow.Value;
                if (!touch.Written.TryGetValue(table, out var wrote) || !wrote.Contains(newItem.Id)) continue;
                if (DbEntry.SameValues(table, doc, newEntry)) continue;
                parts.Add(new(table, key, name, newItem.Id, false, HashOf(newEntry), Differences(DbEntry.EntryFromLoad(table, doc), newEntry),
                    LoadHeldOld: false, CantTell: true));
            }
        }
        return parts;
    }

    /// <summary>The database row with the load's identity: searched by name with GMP's search (deleted, hidden and cached
    /// user-file rows are not listed), kept when GMP's identity rule says it is the same entry; of several, the one with
    /// <paramref name="preferId"/>, else the one holding the load's values, else a cartridge of the
    /// load's own Org., else the first.</summary>
    static (DbItem Item, UserEntry Entry)? Find(ReloadingDb db, string table, string name, string key, LoadDocument doc, long? preferId)
    {
        IReadOnlyList<DbItem> found;
        try { found = db.Search(table, name, 500); }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException) { return null; }
        var hits = found.Where(i => DbEntry.Key(table, i.Maker, i.Name, i.LotId) == key).ToList();
        if (hits.Count == 0) return null;
        var entries = new List<(DbItem, UserEntry)>();
        foreach (var hit in hits)
        {
            try { entries.Add((hit, db.Entry(table, hit.Id))); }
            catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException) { }
        }
        if (entries.Count == 0) return null;
        if (preferId is long id && entries.FirstOrDefault(e => e.Item1.Id == id) is { Item1: not null } same) return same;
        return entries.FirstOrDefault(e => DbEntry.SameValues(table, doc, e.Item2)) is { Item1: not null } held ? held
            : table == "caliber" && entries.FirstOrDefault(e => UserEntries.SameOrg(e.Item1.Maker, UserEntries.Org(table, doc))) is { Item1: not null } org ? org : entries[0];
    }

    /// <summary>A row's identity by its id, deleted or not; "" when there is no such row.</summary>
    static string KeyOf(ReloadingDb db, string table, long id)
    {
        try { return DbEntry.Key(table, db.Entry(table, id)); }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException) { return ""; }
    }

    /// <summary>The columns whose values differ (numbers within GMP's 0.01 %, text ignoring case), in the table's order.</summary>
    public static IReadOnlyList<string> Differences(UserEntry a, UserEntry b)
    {
        var names = a.Names.Concat(b.Names).Where(Compared).Distinct(StringComparer.OrdinalIgnoreCase);
        return names.Where(c => !SameText(a.Has(c) ? a.Get(c) : "", b.Has(c) ? b.Get(c) : "")).ToList();
    }

    static bool SameText(string x, string y)
    {
        x = x.Trim(); y = y.Trim();
        if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase)) return true;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return double.TryParse(x, System.Globalization.NumberStyles.Float, inv, out double p) && double.TryParse(y, System.Globalization.NumberStyles.Float, inv, out double q)
            && Math.Abs(p - q) <= 1e-4 * Math.Max(1e-12, Math.Max(Math.Abs(p), Math.Abs(q)));
    }

    /// <summary>The SHA-256 of a row's compared values, lower-case hex: a choice made on it holds until the row changes.</summary>
    public static string HashOf(UserEntry e)
    {
        var sb = new StringBuilder();
        foreach (var (name, raw) in e.Fields.Where(f => Compared(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            sb.Append(name.ToLowerInvariant()).Append('=').Append(raw.Trim()).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    // ── the load with the new data ───────────────────────────────────────────────────────────────────────────────

    /// <summary>The load file opened again with GMP's reader and each changed (not removed) entry written into it from the
    /// database in use with GMP's <see cref="ReloadingDb.Apply"/>, then the seating depth linked to CBTO or the cartridge length,
    /// as a pick from the database does. The file is not written. Throws as GMP's reader does.</summary>
    public static LoadDocument WithNewData(string path, ReloadingDb now, IReadOnlyList<DbPart> parts)
    {
        var doc = GrtLoadFile.Open(path);
        // the cartridge first, then the bullet and the powder, as the canvas picks them
        foreach (var part in parts.Where(p => !p.Removed).OrderBy(p => Tables.ToList().IndexOf(p.Table)))
            using (doc.UndoStep())
            {
                now.Apply(part.Table, part.NewId, doc);
                LoadEdit.KeepLengths(doc);
            }
        return doc;
    }

    /// <summary>The load as saved and with the new data, each run once with GMP's engine (null for one that does not run).</summary>
    public static (Simulation? Old, Simulation? New) Run(LoadDocument saved, LoadDocument updated, Grt.Engine.Settings settings) =>
        (RunOne(saved.Snapshot(), settings), RunOne(updated.Snapshot(), settings));

    /// <summary>The load as saved, run once (a load whose entries were only removed has no "new data" run).</summary>
    public static Simulation? RunSaved(LoadDocument saved, Grt.Engine.Settings settings) => RunOne(saved.Snapshot(), settings);

    /// <summary>Through the run memory, so a load already run on the canvas, or checked again
    /// with the same database, is not run twice; the result is the engine's own run, the same to the bit.</summary>
    static Simulation? RunOne(XDocument x, Grt.Engine.Settings settings)
    {
        try { return RunCache.Shared.Run(x, settings); }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("database change run", e); return null; }
    }
}
