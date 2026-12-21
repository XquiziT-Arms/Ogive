using Grt.Core;

namespace Ogive.Core;

/// <summary>How the load's cartridge, bullet or powder stands to the user's own database.</summary>
public enum EntryState
{
    /// <summary>No entry of that maker, name and lot.</summary>
    None,
    /// <summary>An entry of that name holding the load's values.</summary>
    Saved,
    /// <summary>An entry of that name, but the load's values differ from it.</summary>
    Differs,
}

/// <summary>The user's own cartridges, bullets and powders: GMP's user database (<see cref="UserDb"/>, the XML files
/// Gordon's Reloading Tool also reads), used through GMP's own code so the files stay GMP's format. Ogive adds only
/// the few questions its interface asks: is the load's entry in there, save it, remove it.</summary>
public static class UserEntries
{
    /// <summary>The tables Ogive picks from.</summary>
    public static readonly string[] Tables = ["caliber", "projectile", "propellant"];

    /// <summary>The folder of the user database: GMP's own, so both apps see the same entries (OGIVE_USERDB
    /// overrides it, for tests and screenshots).</summary>
    public static string Folder => Fixed ?? Choice?.Folder ?? UserDb.DefaultFolder();

    /// <summary>The folder OGIVE_USERDB names, or null. It wins over everything, a folder chosen in the app included
    /// (it keeps tests and screenshots off the user's own entries), so while it is set "Choose database…" says so
    /// and changes nothing.</summary>
    public static string? Fixed => Environment.GetEnvironmentVariable("OGIVE_USERDB") is { Length: > 0 } custom ? custom : null;

    /// <summary>The folder found at start (<see cref="UserFolders.Locate"/>), for the app; null in tests and shots.</summary>
    public static UserFolderChoice? Choice { get; private set; }

    /// <summary>Called once at start, before the shell is built.</summary>
    public static void Use(UserFolderChoice choice) => Choice = choice;

    /// <summary>Maker, name and lot as the load holds them (a cartridge has a name only).</summary>
    public static (string Maker, string Name, string Lot) Names(string table, LoadDocument doc) => table == "caliber"
        ? ("", doc.Get("caliber", "CaliberName") ?? "", "")
        : (doc.Get(table, "mname") ?? "", doc.Get(table, DbEntry.NameInput(table)!) ?? "", doc.Get(table, "lotid") ?? "");

    /// <summary>The Org. of the load's cartridge (CIP, SAAMI, …), "" when it names none and for a bullet or a powder.
    /// Two cartridges of one name can be in the user's database when their Org. differs, as in GMP.</summary>
    public static string Org(string table, LoadDocument doc) =>
        table == "caliber" ? (doc.GetVar("caliberfile", "standard") ?? "").Trim() : "";

    /// <summary>Of the entries with this maker, name and lot: a cartridge of the load's own <paramref name="org"/>, else
    /// the first; null when there is none.</summary>
    static UserEntry? Pick(IReadOnlyList<UserEntry> entries, string table, string maker, string name, string lot, string org)
    {
        if (name.Trim().Length == 0) return null;
        string key = DbEntry.Key(table, maker, name, lot);
        UserEntry? first = null;
        foreach (var e in entries)
        {
            if (DbEntry.Key(table, e) != key) continue;
            if (table != "caliber" || SameOrg(org, e.Get("standard"))) return e;
            first ??= e;
        }
        return first;
    }

    internal static bool SameOrg(string? a, string? b) => string.Equals(a?.Trim() ?? "", b?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);

    /// <summary>The user's entry with this maker, name and lot (of two cartridges, the one of <paramref name="org"/>), or null. A file that can't be read is an error the
    /// caller hears of (<see cref="IsFileError"/>): "not there" and "can't tell" are different answers, and a save
    /// that took one for the other would add a copy next to the entry it was meant to update.</summary>
    public static UserEntry? Find(UserDb user, string table, string maker, string name, string lot, string org = "") =>
        name.Trim().Length == 0 ? null : Pick(user.Entries(table), table, maker, name, lot, org);

    /// <summary>Whether the user has an entry of these names; false too when the file can't be read (for a hint on
    /// screen, never for deciding what a save does).</summary>
    public static bool Exists(UserDb user, string table, string maker, string name, string lot, string org = "")
    {
        try { return Find(user, table, maker, name, lot, org) != null; }
        catch (Exception e) when (IsFileError(e)) { return false; }
    }

    public static UserEntry? Find(UserDb user, string table, LoadDocument doc)
    {
        var (maker, name, lot) = Names(table, doc);
        return Find(user, table, maker, name, lot, Org(table, doc));
    }

    public static EntryState State(UserDb user, string table, LoadDocument doc)
    {
        UserEntry? entry;
        try { entry = Find(user, table, doc); }
        catch (Exception e) when (IsFileError(e)) { return EntryState.None; }
        return entry == null ? EntryState.None : DbEntry.SameValues(table, doc, entry) ? EntryState.Saved : EntryState.Differs;
    }

    /// <summary>The same question against entries already read (<see cref="UserEntryCache"/>), for the canvas, which
    /// asks on every edit.</summary>
    public static EntryState State(IReadOnlyList<UserEntry> entries, string table, LoadDocument doc)
    {
        var (maker, name, lot) = Names(table, doc);
        if (name.Trim().Length == 0 || entries.Count == 0) return EntryState.None;
        return Pick(entries, table, maker, name, lot, Org(table, doc)) is not { } entry ? EntryState.None
            : DbEntry.SameValues(table, doc, entry) ? EntryState.Saved : EntryState.Differs;
    }

    /// <summary>Saves the load's cartridge, bullet or powder under the given names. An entry of that maker, name and
    /// lot is updated; otherwise a new one is added, built by GMP's <c>DbEntry.EntryFromLoad</c>, and renamed
    /// "… Copy1" by GMP when the library already has that name. An update writes only the columns whose value in
    /// the load differs from the entry's (<see cref="Changes"/>), as GMP's entry editor does, so every other column
    /// keeps its text to the letter. The load takes the names it was saved under (one undo step), and only once the
    /// database took the entry: a database that can't be read or written throws (<see cref="IsFileError"/>) and
    /// leaves the load as it was. Returns the stored entry.</summary>
    public static UserEntry Save(UserDb user, ReloadingDb library, string table, LoadDocument doc, string maker, string name, string lot)
    {
        if (name.Trim().Length == 0) throw new ArgumentException("An entry needs a name.", nameof(name));
        var named = new LoadDocument(doc.Snapshot());   // the load under its new names, to build the entry from
        Rename(named, table, maker, name, lot);
        UserEntry stored = Find(user, table, named) is { } old
            ? user.Update(table, old, Changes(table, old, named))
            : user.Add(table, DbEntry.EntryFromLoad(table, named), LibraryKeys(library, table, name.Trim(), Org(table, named)));
        using var step = doc.UndoStep();
        Rename(doc, table, stored.Get("mname"), stored.Get(DbEntry.NameColumn(table)), stored.Get("lotid"));
        return stored;
    }

    static void Rename(LoadDocument doc, string table, string maker, string name, string lot)
    {
        if (table == "caliber") { doc.Set("caliber", "CaliberName", name.Trim()); return; }
        doc.Set(table, "mname", maker.Trim());
        doc.Set(table, DbEntry.NameInput(table)!, name.Trim());
        doc.Set(table, "lotid", lot.Trim());
    }

    /// <summary>The entry with the load's values, touching only the columns that differ. GMP's way of telling
    /// (its EntryEditorViewModel): the entry is put into an empty load and read back, which gives its values as a
    /// load writes them; a column is written only when the load's own reading differs from that.</summary>
    public static UserEntry Changes(string table, UserEntry entry, LoadDocument doc)
    {
        var scratch = LoadDocument.CreateEmpty();
        DbEntry.Apply(table, entry.Get, scratch);
        return DbEntry.Merge(entry, DbEntry.FromLoad(table, scratch), DbEntry.FromLoad(table, doc));
    }

    /// <summary>A copy of the entry in the user's database, GMP's own Copy (its DB picker's CopyAsync): added with
    /// <c>UserDb.Add</c>, which names it "… Copy1" (or the next free number) and stamps it as created today. A powder's
    /// own pictures are copied with it, so a copy that would push the file past what GMP's reader takes
    /// (<see cref="EntryPhotos.FileBudget"/>) is refused (<see cref="DuplicateProblem"/>, thrown as an ArgumentException):
    /// such a file would leave every one of the user's powders unreadable, in GMP too.</summary>
    public static UserEntry Duplicate(UserDb user, string table, UserEntry source)
    {
        if (DuplicateProblem(user, table, source) is { } problem) throw new ArgumentException(problem);
        return user.Add(table, source, [DbEntry.RowKey(table, source)]);
    }

    /// <summary>Why the entry can't be copied, or null.</summary>
    public static string? DuplicateProblem(UserDb user, string table, UserEntry source) =>
        DuplicateProblem(user, table, [source]);

    /// <summary>Why these entries can't be copied together, or null.</summary>
    public static string? DuplicateProblem(UserDb user, string table, IReadOnlyCollection<UserEntry> sources) =>
        EntryPhotos.Fits(user, table, sources.Sum(EntryPhotos.ChildrenSize)) ? null : Loc.T("Entries.Pic.NoRoomCopy");

    /// <summary>A copy of each entry, as <see cref="Duplicate(UserDb, string, UserEntry)"/> makes one, in one write.</summary>
    public static IReadOnlyList<UserEntry> Duplicate(UserDb user, string table, IReadOnlyCollection<UserEntry> sources)
    {
        if (DuplicateProblem(user, table, sources) is { } problem) throw new ArgumentException(problem);
        return user.AddCopies(table, sources);
    }

    /// <summary>Removes the user's entry of this maker, name and lot (of two cartridges, the one of <paramref name="org"/>). False when there is none.</summary>
    public static bool Delete(UserDb user, string table, string maker, string name, string lot, string org = "") =>
        Find(user, table, maker, name, lot, org) is { } entry && user.Delete(table, entry);

    /// <summary>The library holds an entry of this maker, name and lot (a new user entry of that name is stored as
    /// "… Copy1" by GMP, so it never hides the library's). A cartridge with an <paramref name="org"/> is another one than
    /// the library's of that name and another Org.; one without is held against the name alone.</summary>
    public static bool InLibrary(ReloadingDb library, string table, string maker, string name, string lot, string org = "") =>
        name.Trim().Length > 0 && LibraryKeys(library, table, name.Trim(), org).Contains(
            table == "caliber" && org.Trim().Length > 0 ? DbEntry.RowKey(table, org, name, lot) : DbEntry.Key(table, maker, name, lot));

    /// <summary>The keys of the library's entries found by this name, so a new user entry never hides one of them. For a
    /// cartridge with an <paramref name="org"/> they are name and Org. (GMP's <c>RowKey</c>), else the name alone.</summary>
    internal static HashSet<string> LibraryKeys(ReloadingDb library, string table, string name, string org = "")
    {
        var keys = new HashSet<string>();
        if (!library.Available) return keys;
        try
        {
            foreach (var i in library.Search(table, name, int.MaxValue))
                keys.Add(table == "caliber" && org.Trim().Length > 0 ? DbEntry.RowKey(table, i.Maker, i.Name, i.LotId)
                    : DbEntry.Key(table, table == "caliber" ? "" : i.Maker, i.Name, table == "caliber" ? "" : i.LotId));
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { }
        return keys;
    }

    public static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or InvalidOperationException;
}

/// <summary>The user's entries per table, re-read only when the table's file changed (GMP's UserDb reads the file on
/// every call, which is right for it and too much for a canvas that asks while a number is dragged). GMP writing the
/// file from its own window is seen too: the file's time and size are looked at on every ask.</summary>
public sealed class UserEntryCache(UserDb user)
{
    readonly Dictionary<string, (DateTime Time, long Size, IReadOnlyList<UserEntry> Entries)> _tables = [];

    public IReadOnlyList<UserEntry> Entries(string table)
    {
        var file = new FileInfo(user.PathOf(table));
        if (!file.Exists) return [];
        if (_tables.TryGetValue(table, out var held) && held.Time == file.LastWriteTimeUtc && held.Size == file.Length) return held.Entries;
        IReadOnlyList<UserEntry> entries;
        try { entries = user.Entries(table); }
        catch (Exception e) when (UserEntries.IsFileError(e)) { entries = []; }
        _tables[table] = (file.LastWriteTimeUtc, file.Length, entries);
        return entries;
    }
}
