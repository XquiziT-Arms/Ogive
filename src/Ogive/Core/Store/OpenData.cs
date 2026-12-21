using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>The open-data folder's manifest: its format, when and by which Ogive it was made, and every file in it with
/// its part, size and SHA-256 (docs/formats).</summary>
public sealed class OpenDataManifest
{
    public int Format { get; set; } = OpenData.Format;
    public string Made { get; set; } = "";
    public string Ogive { get; set; } = "";
    public List<OpenDataFile> Files { get; set; } = [];
    /// <summary>Fields a newer Ogive wrote: kept, never dropped.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>One file of the open-data folder.</summary>
public sealed class OpenDataFile
{
    /// <summary>Where it is in the folder, with forward slashes ("data/brass-lots.json").</summary>
    public string Path { get; set; } = "";
    /// <summary>What it is: one of the <c>OpenData.Part*</c> names.</summary>
    public string Part { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
    /// <summary>For a linked load: the full path it was at when exported ("" otherwise).</summary>
    public string From { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Where the data to export is, and where an import puts it.</summary>
public sealed record OpenDataPlaces(SideStore Store, string? PrefsFile, string? LoadsFolder, string? UserDbFolder);

/// <summary>What an export made.</summary>
public sealed record OpenDataExported(string Folder, int Files, long Bytes);

/// <summary>An open-data folder that passed <see cref="OpenData.Check"/>: the side files (read, checked) and the files an
/// import adds.</summary>
public sealed record OpenDataChecked(string Folder, OpenDataManifest Manifest, IReadOnlyList<(string Name, byte[] Bytes)> SideFiles,
    IReadOnlyList<OpenDataFile> Adds)
{
    public int Loads => Adds.Count(a => a.Part is OpenData.PartLoad or OpenData.PartLinkedLoad);
    public int HistoryCopies => Adds.Count(a => a.Part == OpenData.PartHistoryCopy);
    public int UserDatabase => Adds.Count(a => a.Part == OpenData.PartUserDatabase && !OpenData.IsLinesCopy(a.Path));
    public int Journals => Adds.Count(a => a.Part == OpenData.PartJournal);
}

/// <summary>What an import did.</summary>
public sealed record OpenDataImported(IReadOnlyList<string> SideFiles, int LoadsAdded, int LoadsSame, int LoadsKeptBoth,
    int HistoryAdded, int UserDbAdded, int UserDbKept, int JournalsAdded, int JournalsKept, string? Before);

/// <summary>All of Ogive's data in one plain folder anyone can read, and back. An export writes
/// <list type="bullet">
/// <item><c>data/</c>: every side file byte for byte (the JSON an import reads; docs/formats/ says what is in each);</item>
/// <item><c>tables/</c>: the same records as CSV, one table per list, for a spreadsheet (read only: an import never reads them);</item>
/// <item><c>loads/</c> and <c>linked-loads/</c>: the Loads folder's load files and the loads side records link to elsewhere,
/// byte for byte (GMP's own format, which GMP opens);</item>
/// <item><c>load-extras/</c>: what GMP's appendix holds in each load, through GMP's <see cref="LoadAppendix"/>: notes as
/// text, measured shots as CSV, gallery photos and PDFs as files;</item>
/// <item><c>load-history/</c>: every kept version of a load, unpacked, named by its SHA-256;</item>
/// <item><c>range-journal/</c>, <c>gmp-user-database/</c> (GMP's user tables, byte for byte), <c>settings/prefs.json</c>;</item>
/// <item><c>formats/</c>: the format docs, a READ ME and <c>manifest.json</c> with every file's SHA-256.</item>
/// </list>
/// The folder is written under a ".part" name and renamed when it is whole. An import checks every path, size and hash
/// and reads every side file through its kind before it writes anything; then, as a restore does, it makes a backup of
/// the side files as they are, writes each atomically (the load history's index merged), and puts them back when a write
/// fails. Loads, kept copies, journals and GMP's user tables are only ever added: a file already there is left alone
/// (a different load beside it gets GMP's "Keep both" name). Settings are not imported. Nothing leaves the PC.</summary>
public static class OpenData
{
    /// <summary>The folder format this Ogive writes; a folder of a newer format is refused (docs/formats).</summary>
    public const int Format = 1;
    public const string ManifestName = "manifest.json", ReadMeName = "READ ME.txt";
    public const string PartSide = "side", PartSettings = "settings", PartTable = "table", PartLoad = "load", PartLinkedLoad = "linked-load",
        PartNotes = "load-notes", PartShots = "load-shots", PartGallery = "load-gallery", PartHistoryCopy = "history-copy",
        PartJournal = "journal", PartUserDatabase = "user-database", PartFormat = "format", PartReadMe = "read-me";
    /// <summary>The most files a folder may list, and its manifest's largest size: a hand-made one cannot run an import
    /// without end.</summary>
    public const int MaxFiles = 200_000;
    public const long MaxManifestBytes = 64L << 20;
    /// <summary>The bnp1 powder file GMP keeps beside its user tables.</summary>
    public const string Bnp1File = "bnp1-powders.json";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly UTF8Encoding Utf8Bom = new(true);

    public static string FolderName(DateTime when) => "Ogive data " + when.ToString("yyyy-MM-dd HHmmss", Inv);

    // ── export ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes everything into a new folder under <paramref name="parent"/>. Throws the file problem when it could not
    /// be written (the half-written ".part" folder is removed).</summary>
    public static OpenDataExported Export(OpenDataPlaces places, string parent, DateTime? now = null, string? version = null)
    {
        var when = now ?? DateTime.Now;
        string name = FolderName(when);
        string final = Path.Combine(parent, name);
        for (int i = 2; (Directory.Exists(final) || File.Exists(final)) && i < 1000; i++) final = Path.Combine(parent, $"{name} ({i})");
        string part = final + ".part";
        if (Directory.Exists(part)) Directory.Delete(part, true);
        Directory.CreateDirectory(part);
        var manifest = new OpenDataManifest { Made = when.ToString("o", Inv), Ogive = version ?? "" };
        try
        {
            void Put(string rel, string what, byte[] bytes, string from = "")
            {
                string full = Path.Combine(part, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
                manifest.Files.Add(new OpenDataFile { Path = rel, Part = what, Sha256 = LoadHistory.HashOf(bytes), Bytes = bytes.LongLength, From = from });
            }

            // the side files, byte for byte, and their tables
            var sides = new List<(string File, byte[] Bytes)>();
            foreach (var file in SideFileNames(places.Store))
            {
                byte[] bytes;
                try { bytes = Backups.ReadShared(places.Store.PathOf(file[..^5]), SideStore.MaxBytes); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("exporting " + file, e); throw; }
                sides.Add((file, bytes));
                Put("data/" + file, PartSide, bytes);
                foreach (var (table, csv) in Tables(file[..^5], bytes)) Put($"tables/{file[..^5]}/{table}.csv", PartTable, csv);
            }
            if (places.PrefsFile is { } prefs && File.Exists(prefs)) Put("settings/prefs.json", PartSettings, Backups.ReadShared(prefs, SideStore.MaxBytes));

            // the loads, byte for byte, and what GMP's appendix holds in each
            var loadsRoot = places.LoadsFolder is { Length: > 0 } lf && Directory.Exists(lf) ? Path.GetFullPath(lf) : null;
            if (loadsRoot != null)
                foreach (var file in LoadFiles(loadsRoot, Path.GetFullPath(part)))
                {
                    string rel = Path.GetRelativePath(loadsRoot, file).Replace(Path.DirectorySeparatorChar, '/');
                    if (!TryRead(file, out var bytes)) continue;
                    Put("loads/" + rel, PartLoad, bytes);
                    Extras(file, "load-extras/loads/" + rel[..^Path.GetExtension(rel).Length], Put);
                }
            int n = 0;
            foreach (var file in LinkedLoads(sides, loadsRoot))
            {
                if (!TryRead(file, out var bytes)) continue;
                string rel = $"{++n:000} {Bundles.SafeName(Path.GetFileName(file))}";
                Put("linked-loads/" + rel, PartLinkedLoad, bytes, file);
                Extras(file, "load-extras/linked-loads/" + rel[..^Path.GetExtension(rel).Length], Put);
            }

            // every kept version, unpacked, named by its hash
            var history = sides.FirstOrDefault(s => s.File == LoadHistory.Name + ".json").Bytes;
            foreach (var hash in HistoryHashes(history))
                if (LoadHistory.Get(places.Store, hash) is { } kept) Put($"load-history/{hash}{GrtLoadFile.Extension}", PartHistoryCopy, kept);

            // the range journals and GMP's user tables, byte for byte
            string journals = RangeJournal.FolderOf(places.Store);
            if (Directory.Exists(journals))
                foreach (var file in Directory.EnumerateFiles(journals, "*" + RangeJournal.Extension).Order(StringComparer.Ordinal))
                    if (TryRead(file, out var bytes, RangeJournal.MaxBytes)) Put($"{RangeJournal.Folder}/{Path.GetFileName(file)}", PartJournal, bytes);
            foreach (var file in UserDbFiles(places.UserDbFolder))
                if (TryRead(file, out var bytes)) Put("gmp-user-database/" + Path.GetFileName(file), PartUserDatabase, bytes);

            // what each file holds, and how to read the folder
            foreach (var (doc, bytes) in FormatDocs()) Put("formats/" + doc, PartFormat, bytes);
            Put(ReadMeName, PartReadMe, Utf8Bom.GetPreamble().Concat(Encoding.UTF8.GetBytes(ReadMe(when, version ?? ""))).ToArray());
            File.WriteAllBytes(Path.Combine(part, ManifestName), JsonSerializer.SerializeToUtf8Bytes(manifest, SideStore.Json));
            Directory.Move(part, final);
        }
        catch
        {
            try { Directory.Delete(part, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("removing a half export", e); }
            throw;
        }
        return new(final, manifest.Files.Count + 1, manifest.Files.Sum(f => f.Bytes));
    }

    /// <summary>The side files there are now, by name: every backed-up one (a newer Ogive's too), and the Your data
    /// sheet's own settings.</summary>
    static IEnumerable<string> SideFileNames(SideStore store)
    {
        var names = Backups.SideFiles(store).Select(p => Path.GetFileName(p)!).ToList();
        if (File.Exists(store.PathOf(Backups.Name))) names.Add(Backups.Name + ".json");
        return names.Order(StringComparer.Ordinal);
    }

    static bool TryRead(string file, out byte[] bytes, long max = BoundedFile.MaxBytes)
    {
        try { bytes = Backups.ReadShared(file, max); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException)
        {
            Trouble.Log("exporting " + Path.GetFileName(file), e);
            bytes = [];
            return false;
        }
    }

    static readonly EnumerationOptions Walk = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        MatchType = MatchType.Simple,
    };

    /// <summary>The load files in the Loads folder and its folders (never inside the export itself, nor through a link).</summary>
    static IEnumerable<string> LoadFiles(string root, string skip)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, "*", Walk).Where(GrtLoadFile.IsLoadPath).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("listing loads", e); files = []; }
        return files.Where(f => !Under(f, skip)).Order(StringComparer.Ordinal).Take(MaxFiles);
    }

    static bool Under(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>The load files the side records link to ("path" of a load) that are outside the Loads folder and there.</summary>
    static IEnumerable<string> LinkedLoads(IEnumerable<(string File, byte[] Bytes)> sides, string? loadsRoot)
    {
        var seen = new HashSet<string>(BrassLots.PathComparer);
        foreach (var (_, bytes) in sides)
            foreach (var p in LoadPaths(bytes))
            {
                string full;
                try { full = Path.GetFullPath(p); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
                if ((loadsRoot != null && Under(full, loadsRoot)) || !seen.Add(full) || !File.Exists(full)) continue;
                yield return full;
            }
    }

    /// <summary>Every string named "path" that names a load, anywhere in a side file.</summary>
    internal static IEnumerable<string> LoadPaths(byte[] json)
    {
        var found = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            void Visit(JsonElement e)
            {
                if (e.ValueKind == JsonValueKind.Object)
                    foreach (var p in e.EnumerateObject())
                    {
                        if (p.Value.ValueKind == JsonValueKind.String && string.Equals(p.Name, "path", StringComparison.OrdinalIgnoreCase)
                            && p.Value.GetString() is { Length: > 0 } s && Path.IsPathRooted(s) && GrtLoadFile.IsLoadPath(s))
                            found.Add(s);
                        else Visit(p.Value);
                    }
                else if (e.ValueKind == JsonValueKind.Array)
                    foreach (var x in e.EnumerateArray()) Visit(x);
            }
            Visit(doc.RootElement);
        }
        catch (JsonException) { }
        return found;
    }

    static IEnumerable<string> HistoryHashes(byte[]? history)
    {
        if (history == null) return [];
        try
        {
            var f = JsonSerializer.Deserialize<HistoryFile>(history, SideStore.Json);
            return f?.Loads.SelectMany(l => l.Versions).Select(v => v.Hash).Where(LoadHistory.IsHash).Distinct().Order(StringComparer.Ordinal).ToList() ?? [];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { return []; }
    }

    /// <summary>GMP's copy of the Kolbe User lines: it belongs to the powder file beside it and is never a table of its own.</summary>
    internal static bool IsLinesCopy(string path) => path.EndsWith("/" + MoveIn.Bnp1Copy, StringComparison.Ordinal);

    /// <summary>GMP's user tables (<see cref="UserDb.Tables"/>) and the bnp1 powder file with GMP's copy of its User lines
    /// (read when an older GMP saved the file last), where there are any.</summary>
    static IEnumerable<string> UserDbFiles(string? folder)
    {
        if (folder is not { Length: > 0 } || !Directory.Exists(folder)) yield break;
        foreach (var name in UserDb.Tables.Select(t => t + ".xml").Append(Bnp1File).Append(MoveIn.Bnp1Copy))
        {
            string file = Path.Combine(folder, name);
            if (File.Exists(file)) yield return file;
        }
    }

    /// <summary>What GMP's appendix holds in a load (read by GMP's <see cref="LoadAppendix"/>): notes as text, measured shots
    /// as CSV, gallery photos and files as they are. A load that does not open is copied without them.</summary>
    static void Extras(string file, string folder, Action<string, string, byte[], string> put)
    {
        IReadOnlyList<AppendixTab> tabs;
        try { tabs = LoadAppendix.Read(GrtLoadFile.Open(file)); }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is System.Xml.XmlException or FileTooLargeException or InvalidDataException
            or FormatException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Trouble.Log("reading the appendix of " + Path.GetFileName(file), e);
            return;
        }
        var notes = tabs.OfType<NoteTab>().Where(t => t.Text.Length > 0).ToList();
        if (notes.Count > 0)
            put(folder + "/notes.txt", PartNotes, Utf8Bom.GetPreamble().Concat(Encoding.UTF8.GetBytes(
                string.Join("\r\n\r\n", notes.Select(t => (t.Title.Length > 0 ? t.Title + "\r\n" : "") + t.Text.Replace("\r\n", "\n").Replace("\n", "\r\n"))))).ToArray(), "");
        var shots = tabs.OfType<MeasurementTab>().SelectMany(t => t.Charges.SelectMany(c => c.Shots.Select(s => (Tab: t, Charge: c, Shot: s)))).ToList();
        if (shots.Count > 0)
        {
            var sb = new StringBuilder();
            sb.Append("tab,charge,charge_kg,shot,velocity_m_s,pressure_bar,excluded,note\r\n");
            foreach (var (t, c, s) in shots)
                sb.Append(Cell(t.Title)).Append(',').Append(Cell(c.Name)).Append(',').Append(c.MassKg.ToString("R", Inv)).Append(',')
                  .Append(Cell(s.Name)).Append(',').Append(s.VelocityMs.ToString("R", Inv)).Append(',').Append(s.PressureBar.ToString("R", Inv)).Append(',')
                  .Append(s.Excluded ? "true" : "false").Append(',').Append(Cell(s.Note)).Append("\r\n");
            put(folder + "/shots.csv", PartShots, Utf8Bom.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "");
        }
        int k = 0;
        foreach (var item in tabs.OfType<GalleryTab>().SelectMany(t => t.Items))
        {
            byte[] data;
            try { data = item.Data; }
            catch (FormatException) { continue; }
            if (data.Length == 0) continue;
            string ext = SafePart(item.Type).ToLowerInvariant();
            string stem = SafePart(Path.GetFileNameWithoutExtension(item.Name));
            put($"{folder}/gallery/{++k:000} {(stem.Length > 0 ? stem : "item")}{(ext.Length > 0 ? "." + ext : "")}", PartGallery, data, "");
        }
    }

    /// <summary>A piece of a file name: letters, digits, spaces and a few marks only, at most 80 characters.</summary>
    internal static string SafePart(string? s)
    {
        var sb = new StringBuilder();
        foreach (char c in (s ?? "").Take(80)) sb.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '(' or ')' or ',' ? c : '_');
        return sb.ToString().Trim().TrimEnd('.');
    }

    // ── tables ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A side file's records as CSV tables, for a spreadsheet: the file's own fields as one row
    /// (<c>&lt;name&gt;.csv</c>), each list of records its own table (<c>loads.csv</c>, <c>loads.versions.csv</c> …) with a
    /// <c>row</c> number and, below the top, the <c>parent_row</c> it belongs to. A record inside a record is spread into
    /// columns ("load.path"); a list of plain values is one cell, as JSON. Text that a spreadsheet would run as a formula
    /// starts with "'". UTF-8 with a byte-order mark, CRLF lines. A file that does not read as JSON has no tables.</summary>
    public static IReadOnlyList<(string Table, byte[] Csv)> Tables(string name, byte[] json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return []; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
            var tables = new Dictionary<string, TableRows>(StringComparer.Ordinal);
            AddRow(tables, name, null, 0, doc.RootElement, rootName: name);
            return tables.Select(t => (t.Key, t.Value.Csv())).ToList();
        }
    }

    sealed class TableRows(bool child)
    {
        public readonly List<string> Columns = child ? ["row", "parent_row"] : ["row"];
        public readonly List<Dictionary<string, string>> Rows = [];

        public byte[] Csv()
        {
            var sb = new StringBuilder();
            sb.Append(string.Join(",", Columns.Select(Cell))).Append("\r\n");
            foreach (var r in Rows)
                sb.Append(string.Join(",", Columns.Select(c => r.TryGetValue(c, out var v) ? v : ""))).Append("\r\n");
            return Utf8Bom.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        }
    }

    static void AddRow(Dictionary<string, TableRows> tables, string table, int? parentRow, int depth, JsonElement obj, string? rootName = null)
    {
        if (!tables.TryGetValue(table, out var t)) tables[table] = t = new TableRows(parentRow != null);
        var row = new Dictionary<string, string>(StringComparer.Ordinal) { ["row"] = (t.Rows.Count + 1).ToString(Inv) };
        if (parentRow is { } p) row["parent_row"] = p.ToString(Inv);
        t.Rows.Add(row);
        int rowNo = t.Rows.Count;
        void Set(string col, string value)
        {
            if (!t.Columns.Contains(col)) t.Columns.Add(col);
            row[col] = value;
        }
        void Spread(string prefix, JsonElement o, int d)
        {
            foreach (var prop in o.EnumerateObject())
            {
                string col = prefix + prop.Name;
                var v = prop.Value;
                if (v.ValueKind == JsonValueKind.Object && d < 8) Spread(col + ".", v, d + 1);
                else if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Object) && depth < 8)
                {
                    string child = rootName != null ? col : table + "." + col;
                    foreach (var x in v.EnumerateArray()) AddRow(tables, child, rowNo, depth + 1, x);
                }
                else Set(col, Value(v));
            }
        }
        Spread("", obj, 0);
    }

    static string Value(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => Cell(v.GetString() ?? ""),
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => Cell(v.GetRawText()),
    };

    /// <summary>A text cell: formula-safe (<see cref="LadderExport.Safe"/>), quoted when it holds a comma, a quote, a line
    /// break or a space at either end.</summary>
    internal static string Cell(string text)
    {
        string s = LadderExport.Safe(text);
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 || (s.Length > 0 && (s[0] == ' ' || s[^1] == ' '))
            ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    // ── the docs and the READ ME ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The format docs (docs/formats/*.md, built into Ogive), by file name.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> FormatDocs()
    {
        var asm = typeof(OpenData).Assembly;
        const string prefix = "Ogive.Formats.";
        var list = new List<(string, byte[])>();
        foreach (var res in asm.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(res)!;
            using var m = new MemoryStream();
            s.CopyTo(m);
            list.Add((res[prefix.Length..], m.ToArray()));
        }
        return list;
    }

    static string ReadMe(DateTime when, string version) =>
        Loc.F("OpenData.ReadMe", when.ToString("yyyy-MM-dd HH:mm", Inv), version).Replace("\r\n", "\n").Replace("\n", "\r\n");

    // ── check ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Checks an open-data folder before anything is written: its manifest reads, its format is not newer than
    /// <see cref="Format"/>, every path stays inside the folder, every file is there with the size and SHA-256 the manifest
    /// gives, and every side file reads as its kind (a side file Ogive does not know must be a JSON object). Null with the
    /// language key of the problem otherwise.</summary>
    public static OpenDataChecked? Check(string folder, out string problem)
    {
        problem = "YourData.Open.NotAFolder";
        try
        {
            string root = Path.GetFullPath(folder);
            string manifestFile = Path.Combine(root, ManifestName);
            if (!File.Exists(manifestFile)) return null;
            problem = "YourData.Open.Damaged";
            OpenDataManifest? m;
            try { m = JsonSerializer.Deserialize<OpenDataManifest>(BoundedFile.ReadAllBytes(manifestFile, MaxManifestBytes), SideStore.Json); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException or FileTooLargeException) { return null; }
            if (m == null || m.Format < 1 || m.Files == null || m.Files.Count > MaxFiles) return null;
            if (m.Format > Format) { problem = "YourData.Open.Newer"; return null; }
            var sides = new List<(string, byte[])>();
            var adds = new List<OpenDataFile>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in m.Files)
            {
                if (f == null || Inside(root, f.Path) is not { } full || !paths.Add(f.Path) || !LoadHistory.IsHash(f.Sha256 ?? "") || f.Bytes < 0) return null;
                switch (f.Part)
                {
                    case PartSide:
                        if (!f.Path.StartsWith("data/", StringComparison.Ordinal)) return null;
                        string name = f.Path["data/".Length..];
                        if (!(Backups.IsSideName(name) || name == Backups.Name + ".json") || f.Bytes > SideStore.MaxBytes) return null;
                        var bytes = Read(full, f, SideStore.MaxBytes);
                        if (bytes == null || !SideReads(name, bytes)) return null;
                        sides.Add((name, bytes));
                        break;
                    case PartLoad or PartLinkedLoad:
                        if (!f.Path.StartsWith(f.Part == PartLoad ? "loads/" : "linked-loads/", StringComparison.Ordinal)
                            || !GrtLoadFile.IsLoadPath(f.Path) || !Hashes(full, f, BoundedFile.MaxBytes)) return null;
                        adds.Add(f);
                        break;
                    case PartHistoryCopy:
                        if (!(f.Path.StartsWith("load-history/", StringComparison.Ordinal) && Path.GetFileNameWithoutExtension(f.Path) == f.Sha256)
                            || !Hashes(full, f, LoadHistory.MaxLoadBytes)) return null;
                        adds.Add(f);
                        break;
                    case PartJournal:
                        if (!f.Path.StartsWith(RangeJournal.Folder + "/", StringComparison.Ordinal) || f.Path.Count(c => c == '/') != 1
                            || !f.Path.EndsWith(RangeJournal.Extension, StringComparison.Ordinal) || !Hashes(full, f, RangeJournal.MaxBytes)) return null;
                        adds.Add(f);
                        break;
                    case PartUserDatabase:
                        if (!f.Path.StartsWith("gmp-user-database/", StringComparison.Ordinal)) return null;
                        string table = f.Path["gmp-user-database/".Length..];
                        if (!(UserDb.Tables.Any(t => t + ".xml" == table) || table == Bnp1File || table == MoveIn.Bnp1Copy) || !Hashes(full, f, BoundedFile.MaxBytes)) return null;
                        adds.Add(f);
                        break;
                    // tables, extras, settings, docs and the READ ME are for reading: an import does not use them
                }
            }
            problem = "";
            return new(root, m, sides, adds);
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is ArgumentException or NotSupportedException)
        {
            Trouble.Log("checking an open-data folder", e);
            problem = "YourData.Open.Unreadable";
            return null;
        }
    }

    static bool SideReads(string name, byte[] bytes)
    {
        if (SideKinds.ByFile(name) is { } kind) return kind.Reads(bytes);
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The full path of a folder entry, or null when its path is not a plain relative one inside the folder.</summary>
    internal static string? Inside(string root, string? rel)
    {
        if (rel is not { Length: > 0 and < 1024 } || rel.Contains('\\') || rel.Contains(':') || rel.StartsWith('/')) return null;
        foreach (var seg in rel.Split('/'))
            if (seg.Length == 0 || seg == "." || seg == ".." || seg.Any(char.IsControl) || seg.TrimEnd(' ', '.').Length == 0) return null;
        string full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? full : null;
    }

    static byte[]? Read(string full, OpenDataFile f, long max)
    {
        if (!File.Exists(full) || f.Bytes > max) return null;
        byte[] bytes;
        try { bytes = BoundedFile.ReadAllBytes(full, max); }
        catch (FileTooLargeException) { return null; }
        return bytes.LongLength == f.Bytes && LoadHistory.HashOf(bytes) == f.Sha256 ? bytes : null;
    }

    static bool Hashes(string full, OpenDataFile f, long max) => Read(full, f, max) != null;

    // ── import ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Brings a checked folder in. The side files are written as a restore writes them: a backup of how they are
    /// now first (its path is returned), each atomically, the load history's index merged, the Your data sheet's own
    /// settings only when there are none; when a write fails, everything written is put back or removed and the problem
    /// is thrown. Loads, kept copies, journals and GMP's user tables are added only where missing (a load that differs from
    /// the one there gets a "Keep both" name). Each file is read and hashed again just before it is written.</summary>
    public static OpenDataImported Import(OpenDataPlaces places, OpenDataChecked c, DateTime? now = null)
    {
        var store = places.Store;
        var writes = new List<(string File, byte[] Bytes)>();
        foreach (var (name, bytes) in c.SideFiles)
        {
            string file = Path.Combine(store.Folder, name);
            byte[]? current = File.Exists(file) ? Backups.ReadShared(file, BoundedFile.MaxBytes) : null;
            if (name == Backups.Name + ".json" && current != null) continue;   // the sheet's own settings stay as they are
            writes.Add((file, name == LoadHistory.Name + ".json" ? Backups.MergeHistory(current, bytes) : bytes));
        }
        var was = writes.Select(w => (w.File, Bytes: File.Exists(w.File) ? Backups.ReadShared(w.File, BoundedFile.MaxBytes) : null)).ToList();
        string? before = writes.Count > 0 ? Backups.Make(store, now) : null;
        var written = new List<int>();
        var added = new List<string>();
        int loadsAdded = 0, loadsSame = 0, keptBoth = 0, historyAdded = 0, dbAdded = 0, dbKept = 0, jAdded = 0, jKept = 0;
        try
        {
            Directory.CreateDirectory(store.Folder);
            for (int i = 0; i < writes.Count; i++)
            {
                AtomicFile.WriteAllBytes(writes[i].File, writes[i].Bytes);
                written.Add(i);
            }
            void Add(string dest, byte[] bytes)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                AtomicFile.WriteAllBytes(dest, bytes);
                added.Add(dest);
            }
            foreach (var f in c.Adds)
            {
                string src = Inside(c.Folder, f.Path)!;
                long max = f.Part == PartJournal ? RangeJournal.MaxBytes : BoundedFile.MaxBytes;
                byte[] bytes = Read(src, f, max) ?? throw new InvalidDataException("changed since it was checked: " + f.Path);
                switch (f.Part)
                {
                    case PartLoad or PartLinkedLoad:
                        if (places.LoadsFolder is not { Length: > 0 } loads) continue;
                        string rel = f.Part == PartLoad ? f.Path["loads/".Length..] : "Linked loads/" + f.Path["linked-loads/".Length..];
                        string dest = Path.Combine(loads, rel.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(dest))
                        {
                            if (LoadHistory.HashOf(BoundedFile.ReadAllBytes(dest)) == f.Sha256) { loadsSame++; continue; }
                            string dir = Path.GetDirectoryName(dest)!;
                            dest = Path.Combine(dir, Bundles.KeepBothName(store, dir, Path.GetFileName(dest)));
                            keptBoth++;
                        }
                        else loadsAdded++;
                        Add(dest, bytes);
                        break;
                    case PartHistoryCopy:
                        if (LoadHistory.Get(store, f.Sha256) != null) continue;
                        LoadHistory.Put(store, bytes);
                        added.Add(LoadHistory.BlobPath(store, f.Sha256));
                        historyAdded++;
                        break;
                    case PartJournal:
                        string journal = Path.Combine(RangeJournal.FolderOf(store), Path.GetFileName(f.Path));
                        if (File.Exists(journal)) { jKept++; continue; }
                        Add(journal, bytes);
                        jAdded++;
                        break;
                    case PartUserDatabase:
                        if (places.UserDbFolder is not { Length: > 0 } db) continue;
                        string table = Path.Combine(db, Path.GetFileName(f.Path));
                        if (IsLinesCopy(f.Path))
                        {
                            // only beside the powder file it belongs to: never beside one that was here already
                            if (added.Contains(Path.Combine(db, Bnp1File)) && !File.Exists(table)) Add(table, bytes);
                            continue;
                        }
                        if (File.Exists(table)) { dbKept++; continue; }
                        Add(table, bytes);
                        dbAdded++;
                        break;
                }
            }
        }
        catch (Exception)
        {
            foreach (var file in added)
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("removing " + Path.GetFileName(file), e); }
            }
            for (int k = written.Count - 1; k >= 0; k--)
            {
                var (file, bytes) = was[written[k]];
                try
                {
                    if (bytes == null) File.Delete(file);
                    else AtomicFile.WriteAllBytes(file, bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("putting back " + Path.GetFileName(file), e); }
                SideStore.Replaced(file);
            }
            throw;
        }
        foreach (var i in written) SideStore.Replaced(writes[i].File);
        return new(written.Select(i => Path.GetFileName(writes[i].File)).ToList(), loadsAdded, loadsSame, keptBoth, historyAdded, dbAdded, dbKept, jAdded, jKept, before);
    }
}
