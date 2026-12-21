using System.Globalization;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One row of the Kolbe powders list: GMP's own row (<see cref="Grt.Core.Bnp1ListRow"/>: a powder's Kolbe default,
/// or one of its User lines, the base and where it comes from) and the database entry "Use this powder" applies, when Ogive's
/// lists have one for it (a powder only GMP's store still names has none and cannot be picked).</summary>
public sealed record Bnp1ListPowder(Grt.Core.Bnp1ListRow Row, DbItem? Item)
{
    public string Maker => Row.Powder.Maker;
    public string Name => Row.Powder.Name;
    public bool Double => Row.Base == Bnp1Base.Double;
    /// <summary>The entry Kolbe's model uses for a load without its own Ba; null = seeded per load.</summary>
    public Bnp1Entry? Entry => Row.Shown;
    /// <summary>A User line (the user's own Ba under this powder, typed or fitted).</summary>
    public bool IsOwn => Row.Own is not null;
    /// <summary>GMP's lock: a Kolbe default is read-only (Ogive has no Edit database mode).</summary>
    public bool IsLocked => Row.IsDefault;
    /// <summary>A Kolbe default an imported check file (or GMP's Edit database) changed: Back to starting value undoes that.</summary>
    public bool IsEditedDefault => Row is { Own: null, Starting.Source: Bnp1Entry.EditedSource };
    /// <summary>The row's name: the User line's, "Kolbe default", or nothing for a powder seeded per load.</summary>
    public string LineText => Row.Own is { } own ? Bnp1Powders.LineName(own) : Row.Starting is not null ? Loc.T("KolbeList.DefaultLine") : "";
}

/// <summary>What the list is read from, once per opening: GMP's powder list (the database's propellants and the user's
/// own, with Qex), the database's own powders (Kolbe defaults) and Ogive's database entries by GMP's store key.</summary>
public sealed record Bnp1ListSource(IReadOnlyList<(PowderName Powder, double Qex)> Powders,
    IReadOnlyList<(PowderName Powder, double Qex)> DbPowders, IReadOnlyDictionary<string, DbItem> Items)
{
    public IReadOnlySet<PowderName> InDb { get; } = DbPowders.Select(x => x.Powder).ToHashSet();
}

/// <summary>The Kolbe powders list, as GMP's list window builds it. Every
/// database powder is listed (<see cref="Bnp1PowderList"/>; the user's own propellants come in through
/// <see cref="Bnp1PowderList.Rows"/> only once they have a Kolbe store line), each with the Ba Kolbe's
/// model uses and where it comes from (<see cref="Bnp1PowderStore.BaseFor"/>, <see cref="Bnp1Book"/>), the user's own
/// beside the starting value. The Kolbe default is one row and each of the user's own Ba values a
/// named User line under it; a load takes the one picked and keeps it. Every write goes through GMP's store, base table and check file, with the
/// same calls GMP's window makes; nothing here computes a value of its own.</summary>
public static class Bnp1Powders
{
    /// <summary>Reads the powders (every database propellant: the shell does it off the UI thread).</summary>
    public static Bnp1ListSource Read(ReloadingDb db, UserDb? user, IEnumerable<DbItem> userItems, IEnumerable<DbItem> library)
    {
        var powders = Bnp1PowderList.Powders(db);
        return new(powders, powders, ItemsOf(userItems, library));
    }

    /// <summary>Ogive's database entries by GMP's store key, the user's own first (as the palette picks them).</summary>
    internal static IReadOnlyDictionary<string, DbItem> ItemsOf(IEnumerable<DbItem> userItems, IEnumerable<DbItem> library)
    {
        var items = new Dictionary<string, DbItem>(StringComparer.Ordinal);
        foreach (var item in userItems.Concat(library))
        {
            if (string.IsNullOrWhiteSpace(item.Name)) continue;
            items.TryAdd(KeyOf(new PowderName(item.Maker ?? "", item.Name)), item);
        }
        return items;
    }

    /// <summary>The rows from the store as it is now: GMP's <see cref="Bnp1PowderList.Rows"/>, by maker then name.</summary>
    public static IReadOnlyList<Bnp1ListPowder> Rows(Bnp1ListSource source, Bnp1PowderStore store, UserDb? user) =>
        Bnp1PowderList.Rows(source.Powders, store, source.InDb, Bnp1PowderList.UserPropellants(user))
            .Select(r => new Bnp1ListPowder(r, source.Items.GetValueOrDefault(r.Key))).ToList();

    public static IReadOnlyList<Bnp1ListPowder> Of(ReloadingDb db, UserDb? user, Bnp1PowderStore store, IEnumerable<DbItem> userItems, IEnumerable<DbItem> library) =>
        Rows(Read(db, user, userItems, library), store, user);

    /// <summary>The key GMP's store files a powder under. GMP's <c>Bnp1PowderStore.KeyOf</c> is internal (its list rows
    /// show it as <see cref="Grt.Core.Bnp1ListRow.Key"/>); Ogive needs it for its own database entries, which are not
    /// rows. Bnp1ListTests checks it equals the row's key for awkward names.</summary>
    internal static string KeyOf(PowderName p) => (p.Maker + "|" + p.Name).ToLowerInvariant();

    /// <summary>GMP's filter: every word in the maker, the name or the User line's name (any case); Only mine keeps the User
    /// lines and the user's own propellants, Kolbe defaults the shipped rows.</summary>
    public static IReadOnlyList<Bnp1ListPowder> Filter(IReadOnlyList<Bnp1ListPowder> all, string query, bool onlyMine = false, bool defaults = false)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 && !onlyMine && !defaults) return all;
        return all.Where(p => (!onlyMine || p.IsOwn || p.Row.IsUserPropellant) && (!defaults || p.Row.IsDefault)
            && words.All(w => p.Maker.Contains(w, StringComparison.CurrentCultureIgnoreCase) || p.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)
                || p.IsOwn && p.LineText.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
    }

    // ── words ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A stored Ba (per at) in Kolbe's book unit, 1/(s·bar), 5 decimals, as GMP's list shows it.</summary>
    public static string Show(double ba) => Bnp1BaseCheck.ShowBa(Bnp1Book.ToBookBa(ba));

    /// <summary>Where an entry comes from, in words (GMP's <c>SourceWords</c>).</summary>
    public static string SourceWords(Bnp1Entry e) => e.Source switch
    {
        "user" => Loc.T("KolbeList.Yours"),
        "fitted" => Loc.T("KolbeList.SourceFitted"),
        Bnp1Entry.BookSource => Loc.T("KolbeList.SourceBook"),
        Bnp1Entry.BookLessSource => Loc.T("KolbeList.SourceBookLess"),
        Bnp1Entry.HodgdonSource => Loc.T("KolbeList.SourceHodgdon"),
        Bnp1Entry.VihtavuoriSource => Loc.T("KolbeList.SourceVihtavuori"),
        Bnp1Entry.LymanSource => Loc.T("KolbeList.SourceLyman"),
        Bnp1Entry.AlliantSource => Loc.T("KolbeList.SourceAlliant"),
        Bnp1Entry.WesternSource => Loc.T("KolbeList.SourceWestern"),
        Bnp1Entry.ExplosiaSource => Loc.T("KolbeList.SourceExplosia"),
        Bnp1Entry.AdiSource => Loc.T("KolbeList.SourceAdi"),
        Bnp1Entry.ReloadSwissSource => Loc.T("KolbeList.SourceReloadSwiss"),
        Bnp1Entry.VectanSource => Loc.T("KolbeList.SourceVectan"),
        Bnp1Entry.SomchemSource => Loc.T("KolbeList.SourceSomchem"),
        Bnp1Entry.RwsSource => Loc.T("KolbeList.SourceRws"),
        Bnp1Entry.ShootersWorldSource => Loc.T("KolbeList.SourceShootersWorld"),
        Bnp1Entry.EditedSource => Loc.T("KolbeList.SourceEdited"),
        Bnp1Entry.SeededSource => Loc.T("KolbeList.SeededLine"),
        _ => Loc.T("KolbeList.Yours"),   // any other own entry the user saved
    };

    /// <summary>A User line's name: its own, else the loads it was fitted to, else "User" (GMP's <c>LineName</c>).</summary>
    public static string LineName(Bnp1Entry line) =>
        line.Name is { Length: > 0 } name ? name : line.FittedFrom is { Length: > 0 } from ? from : Loc.T("KolbeList.LineUnnamed");

    /// <summary>The Kolbe settings a line was calibrated with: "heat loss 90%, covolume on" (GMP's <c>SettingsText</c>).</summary>
    public static string SettingsText(double heatLoss, bool covolume) =>
        Loc.F(covolume ? "KolbeList.SettingsOn" : "KolbeList.SettingsOff", (heatLoss * 100).ToString("0.##", Loc.Culture));

    /// <summary>The line was calibrated with another heat loss or covolume setting than the one in use (GMP's <c>Differs</c>).</summary>
    public static bool Differs(Bnp1Entry line, double heatLoss, bool covolume) =>
        line.HeatLoss is { } h && Math.Abs(h - heatLoss) > 1e-6 || line.Covolume is { } c && c != covolume;

    /// <summary>Where a row's base comes from, in words, and its tip with the table's note (GMP's <c>BaseWords</c>).</summary>
    public static (string Text, string Tip) BaseWords(Grt.Core.Bnp1ListRow row)
    {
        if (row.Own is not null) return (Loc.T("KolbeList.Yours"), Loc.T("KolbeList.Yours"));
        var c = row.BaseChoice;
        string text = c switch
        {
            null when row.Shown is not null => SourceWords(row.Shown),
            null or { From: Bnp1BaseFrom.Guess } => Loc.T("KolbeList.BaseGuessed"),
            { From: Bnp1BaseFrom.Unverified } => Loc.T("KolbeList.BaseUnverified"),
            { From: Bnp1BaseFrom.Parent, Parent: { } p } => Loc.F("KolbeList.BaseParent", p.Name),
            { Row: { Note: Bnp1BaseTable.UnverifiedNote } } => Loc.T("KolbeList.BaseUnverified"),
            { Row: { Source: Bnp1BaseTable.BookSource } } => Loc.T("KolbeList.SourceBook"),
            { Row: { } r } => r.Source,
            _ => "",
        };
        var note = PowderNote(row);
        return (text, note.Length > 0 ? text + ": " + note : text);
    }

    /// <summary>The note a row shows: the User line's own, else the powder's.</summary>
    public static string NoteOf(Grt.Core.Bnp1ListRow row) => row.Own?.Note ?? PowderNote(row);

    /// <summary>The base table's grain-type note of a row ("Extruded type" …); empty without one or for "unverified".</summary>
    static string PowderNote(Grt.Core.Bnp1ListRow row) =>
        row.BaseChoice?.Row?.Note is { Length: > 0 } n && n != Bnp1BaseTable.UnverifiedNote ? n : "";

    /// <summary>"Single base" or "Double base", written in full.</summary>
    public static string BaseName(Bnp1Base b) => Loc.T(b == Bnp1Base.Double ? "BurnRate.DoubleBase" : "BurnRate.SingleBase");

    // ── what the list changes ─────────────────────────────────────────────────────────────────────

    /// <summary>A typed Ba (book unit) saved in the row's User line, as GMP's list saves it (Source "user", stored per at;
    /// the line keeps its name, not the settings it was calibrated with). On a powder seeded per load it is that powder's
    /// first User line. Returns what is wrong, or null; <paramref name="changed"/> is false when the shown value was typed
    /// back. An empty box and the lock are the caller's (they put back). Loads keep the Ba they were given.</summary>
    public static string? SetBa(Bnp1PowderStore store, Grt.Core.Bnp1ListRow row, string text, out bool changed)
    {
        changed = false;
        if (!Format.TryParse(text, out double bookBa)) return Format.NotANumberHint(text);
        if (!(bookBa > 0) || !double.IsFinite(bookBa)) return Loc.T("KolbeList.BaPositive");
        if (row.Shown is { } old && (Bnp1Book.ToBookBa(old.Ba) == bookBa
            || double.TryParse(Show(old.Ba), NumberStyles.Float, CultureInfo.InvariantCulture, out var back) && back == bookBa))
            return null;
        store.SetLine(row.Powder, new Bnp1Entry(row.Base, Bnp1Book.FromBookBa(bookBa), "user", null, DateTime.UtcNow)
            { Id = row.Own?.Id, Name = row.Own?.Name, Note = row.Own?.Note });
        changed = true;
        return null;
    }

    /// <summary>A new base for a User line: its Ba kept, saved as typed by the user. Anything else changes nothing (the Kolbe
    /// defaults' bases are the read-only base table).</summary>
    public static bool SetBase(Bnp1PowderStore store, Grt.Core.Bnp1ListRow row, Bnp1Base value)
    {
        if (row.Own is not { } own || own.Base == value) return false;
        store.SetLine(row.Powder, own with { Base = value, Source = "user", Covolume = null, HeatLoss = null, Date = DateTime.UtcNow });
        return true;
    }

    /// <summary>A User line's new name (made free under its powder). False, and nothing written, for a Kolbe default, an
    /// empty name or the one it has.</summary>
    public static bool SetName(Bnp1PowderStore store, Grt.Core.Bnp1ListRow row, string text)
    {
        var name = (text ?? "").Trim();
        if (row.Own is not { } own || name.Length == 0 || name == LineName(own)) return false;
        store.SetLine(row.Powder, own with { Name = store.FreeName(row.Powder, name, own.Id), NameDate = DateTime.UtcNow });
        return true;
    }

    /// <summary>A User line's own note (GMP's CommitNote): emptied, or the powder's note typed, the line has none of its
    /// own and shows the powder's. The Ba, its date and the settings stay. False, and nothing written, for a Kolbe default or
    /// the note it has.</summary>
    public static bool SetNote(Bnp1PowderStore store, Grt.Core.Bnp1ListRow row, string text)
    {
        var note = (text ?? "").Trim();
        if (row.Own is not { } own || note == NoteOf(row)) return false;
        var mine = note.Length == 0 || note == PowderNote(row) ? null : note;
        if (mine == own.Note) return false;   // emptied while it showed the powder's note
        store.SetLine(row.Powder, own with { Note = mine, NameDate = DateTime.UtcNow });
        return true;
    }

    /// <summary>Add User line…, as GMP's list adds one: a new named line under the powder, starting from
    /// <paramref name="from"/> (the row's entry, or the load's own Ba). With its shown Ba left as it is the exact value, its
    /// source and its settings are copied; a typed Ba is the user's. Returns what is wrong, or null with the line as saved.</summary>
    public static string? AddLine(Bnp1PowderStore store, Grt.Core.Bnp1ListRow row, Bnp1Entry? from, string name, string baText, out Bnp1Entry? line)
    {
        line = null;
        var text = (baText ?? "").Trim();
        Bnp1Entry entry;
        if (from is not null && text == Show(from.Ba))
            entry = new(from.Base, from.Ba, from.Source == "fitted" ? "fitted" : "user", from.Source == "fitted" ? from.FittedFrom : null, DateTime.UtcNow)
                { Covolume = from.Covolume, HeatLoss = from.HeatLoss, Note = from.Note };
        else
        {
            if (!Format.TryParse(text, out double bookBa)) return Format.NotANumberHint(text);
            if (!(bookBa > 0) || !double.IsFinite(bookBa)) return Loc.T("KolbeList.BaPositive");
            entry = new(from?.Base ?? row.Base, Bnp1Book.FromBookBa(bookBa), "user", null, DateTime.UtcNow);
        }
        line = store.SetLine(row.Powder, entry with { Name = store.FreeName(row.Powder, name.Trim()) });
        return null;
    }

    /// <summary>Back to starting value: the edited Kolbe defaults among <paramref name="rows"/> go back to the values they
    /// came with, in one save (GMP's <see cref="Bnp1PowderStore.SetDefaults"/> without a Ba). User lines and loads are not
    /// touched. Returns how many.</summary>
    public static int ResetDefaults(Bnp1PowderStore store, IEnumerable<Bnp1ListPowder> rows)
    {
        var edited = rows.Where(r => r.IsEditedDefault).Select(r => (r.Row.Powder, r.Row.Base, (double?)null)).ToList();
        return edited.Count == 0 ? 0 : store.SetDefaults(edited);
    }

    /// <summary>Delete User line…: the User lines among <paramref name="rows"/>, in one save. Kolbe defaults are never
    /// deleted, and loads keep the Ba they were given. Returns how many.</summary>
    public static int DeleteLines(Bnp1PowderStore store, IEnumerable<Bnp1ListPowder> rows)
    {
        var lines = rows.Where(r => r.Row.Own?.Id is not null).Select(r => (r.Row.Powder, r.Row.Own!.Id!)).ToList();
        return lines.Count == 0 ? 0 : store.RemoveLines(lines);
    }

    /// <summary>Puts a row into the open load (GMP's list does the same): a User line is kept in the load with its name, the
    /// Kolbe default takes the load's own Ba out, so it runs on the default. One undo step; nothing in a locked load.</summary>
    public static void UseInLoad(LoadDocument doc, Grt.Core.Bnp1ListRow row)
    {
        if (row.Own is { } line) Bnp1LoadBa.Set(doc, line); else Bnp1LoadBa.Remove(doc);
    }

    /// <summary>Delete propellant…: the user's own propellants named <paramref name="powders"/> (every lot) and all
    /// their User lines. Database powders are never deleted. All or nothing: the store's entries go first
    /// (one save), and when the user database can't be written they are put back, so a failure leaves both files as they
    /// were and throws.</summary>
    public static int DeletePropellants(UserDb user, Bnp1PowderStore store, IReadOnlyList<PowderName> powders)
    {
        var entries = Bnp1PowderList.UserEntriesOf(user, powders).ToList();
        var kept = powders.Distinct().SelectMany(p => store.Lines(p).Select(l => (KeyOf(p), l))).ToList();
        store.Remove(powders);
        try { return user.DeleteMany("propellant", entries); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (kept.Count > 0) store.BringIn(kept);   // a second failure here is thrown instead, with its own message
            throw;
        }
    }

    /// <summary>The check file's rows: every database powder with its shipped base and starting Ba.</summary>
    public static IReadOnlyList<Bnp1CheckRow> CheckRows(Bnp1ListSource source, Bnp1PowderStore store)
    {
        return Bnp1BaseCheck.RowsOf(Bnp1PowderList.Rows(source.DbPowders, store, source.InDb));
    }

    /// <summary>The check file's name: "Kolbe powder bases yyyy-MM-dd.csv", as GMP names it.</summary>
    public static string ExportName(DateTime now) => "Kolbe powder bases " + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv";

    /// <summary>Export for checking…: GMP's check file (UTF-8 with a BOM).</summary>
    public static void Export(string path, Bnp1ListSource source, Bnp1PowderStore store) => Bnp1BaseCheck.Write(path, CheckRows(source, store));

    /// <summary>Import checked file…: the changes a check file makes (GMP's <see cref="Bnp1BaseCheck.Changes"/>, read with
    /// GMP's size cap). Throws <see cref="FormatException"/> for a file that is not one, and the file's own errors.</summary>
    public static IReadOnlyList<Bnp1CheckChange> ReadImport(string path, Bnp1ListSource source, Bnp1PowderStore store) =>
        Bnp1BaseCheck.Changes(BoundedFile.ReadAllText(path), CheckRows(source, store));

    // ── the user's own lines in a file of their own ───────────────────────

    /// <summary>The User lines' file: "User powder bases yyyy-MM-dd.csv", as GMP names it.</summary>
    public static string ExportUserName(DateTime now) => "User powder bases " + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv";

    /// <summary>Export User lines…: every User line among the rows in GMP's file of its own (the Kolbe defaults are never in
    /// it). Returns how many.</summary>
    public static int ExportUser(string path, IEnumerable<Bnp1ListPowder> rows)
    {
        var lines = rows.Where(r => r.Row.Own is not null).Select(r => new Bnp1UserLine(r.Row.Powder, r.Row.Own!)).ToList();
        Bnp1UserLinesFile.Write(path, lines);
        return lines.Count;
    }

    /// <summary>Import…: the file read once, and what kind it is: a User lines file's changes in <c>User</c>, or a check
    /// file's in <c>Defaults</c> (the other is null). Throws as <see cref="ReadImport"/> does.</summary>
    public static (IReadOnlyList<Bnp1UserLineChange>? User, IReadOnlyList<Bnp1CheckChange>? Defaults) ReadAny(string path, Bnp1ListSource source, Bnp1PowderStore store)
    {
        string text = BoundedFile.ReadAllText(path);
        return Bnp1UserLinesFile.Is(text)
            ? (Bnp1UserLinesFile.Changes(Bnp1UserLinesFile.Read(text), store), null)
            : (null, Bnp1BaseCheck.Changes(text, CheckRows(source, store)));
    }

    /// <summary>One line per change, as GMP lists them before asking.</summary>
    public static string Describe(Bnp1CheckChange c) => Bnp1BaseCheck.Describe(c, BaseName);

    /// <summary>An import's changes, as GMP applies them: the base rows in one save of the store's base table (the user's
    /// copy), each Ba as that powder's Kolbe default, edited (the User lines stay); the store forgets its seeds when a base changed. All or nothing:
    /// the Ba values go in one save of the store, and when that fails the base table's file is
    /// put back as it was and read again, so a failure leaves both files as they were and throws.</summary>
    public static void Apply(Bnp1PowderStore store, IReadOnlyList<Bnp1CheckChange> changes)
    {
        var rows = changes.Where(c => c.Row is not null).Select(c => c.Row!).ToList();
        var bas = changes.Where(c => c.NewBa is not null)
            .Select(c => (c.Powder, Base: c.Row?.Base ?? store.Default(c.Powder)?.Base ?? c.OldBase, Ba: c.NewBa))
            .ToList();
        if (bas.Any(x => !(x.Ba > 0) || !double.IsFinite(x.Ba!.Value) || !Enum.IsDefined(x.Base)))
            throw new ArgumentOutOfRangeException(nameof(changes), "Ba must be a positive number.");   // as GMP's store says, before anything is written
        var table = store.BaseTable;
        string? file = rows.Count > 0 ? table.UserFile : null;
        byte[]? before = file is not null && File.Exists(file) ? File.ReadAllBytes(file) : null;
        if (rows.Count > 0) table.Save(rows);   // throws with the table as it was
        try { if (bas.Count > 0) store.SetDefaults(bas); }
        catch (Exception e) when (file is not null && e is IOException or UnauthorizedAccessException)
        {
            if (before is null) File.Delete(file); else AtomicFile.WriteAllBytes(file, before);
            store.BaseTable = Bnp1BaseTable.Load(file);
            throw;
        }
        if (rows.Count > 0) store.BaseTableChanged();
    }
}
