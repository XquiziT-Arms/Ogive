using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core.Portable;

/// <summary>The move file's table of contents: when it was made, the loads folder it came from (so a record's link to a
/// load there is pointed at the loads folder of the computer it opens on), and every part with its size and hash.</summary>
public sealed class MoveManifest
{
    public int Schema { get; set; } = MoveFile.Schema;
    public string Made { get; set; } = "";
    public string LoadsFolder { get; set; } = "";
    public List<MovePart> Parts { get; set; } = [];
}

public sealed class MovePart
{
    public string Name { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
}

/// <summary>What a move file holds once it has passed every check: the side files and range journals (named as a backup
/// names them), the settings that travel, and the load files (by their place in the loads folder) when they were ticked.</summary>
public sealed class MoveContent
{
    public required MoveManifest Manifest { get; init; }
    public IReadOnlyList<(string Name, byte[] Bytes)> Side { get; init; } = [];
    public IReadOnlyList<(string Name, byte[] Bytes)> Journals { get; init; } = [];
    public byte[]? Settings { get; init; }
    public IReadOnlyList<(string Name, byte[] Bytes)> Loads { get; init; } = [];
}

/// <summary>One file that carries the data of the profile in use from one computer to
/// another on a stick: no cloud, no network. A zip (locked with a password when the user gives one, through
/// <see cref="Privacy.LockedFile"/>) with a manifest and a SHA-256 per part, built from the same pieces a backup is
/// (<see cref="Backups.SideFiles"/>, <see cref="Backups.JournalFiles"/>, the store's caps). Opening one is guarded:
/// too big, too many parts, a name that leaves its folder, a hash or size that does not match, or a part that is not
/// JSON is refused with a plain reason, and nothing is written. Nothing is applied here: <see cref="MoveMerge"/> shows
/// what differs and asks.</summary>
public static class MoveFile
{
    public const string Extension = ".ogivemove";
    public const int Schema = 1;
    public const string ManifestName = "manifest.json";
    public const string SettingsName = "settings/prefs.json";
    public const string LoadsPrefix = "loads/";

    /// <summary>The largest move file opened (a backup's cap).</summary>
    public const long MaxFileBytes = Backups.MaxBackupBytes;
    /// <summary>The most it may unpack to.</summary>
    public const long MaxTotalBytes = Backups.MaxBackupBytes;
    /// <summary>The most load files one carries.</summary>
    public const int MaxLoads = 1000;
    /// <summary>The most parts: a backup's files, the loads, the settings.</summary>
    public const int MaxParts = Backups.MaxFiles + MaxLoads + 1;
    /// <summary>The deepest a load may sit in its loads folder.</summary>
    public const int MaxDepth = 8;

    /// <summary>The side files a move leaves out: the load history's index lists kept copies on the computer it was made
    /// on, which the other one does not have.</summary>
    public static readonly string[] LeftOut = [LoadHistory.Name + ".json"];

    /// <summary>The settings that travel: how Ogive looks and works for the user. Where windows sit, recent files, the
    /// loads folder, the chosen database and other things of one computer stay where they are.</summary>
    public static readonly string[] TravellingSettings =
    [
        nameof(Prefs.Theme), nameof(Prefs.Imperial), nameof(Prefs.UnitChoices), nameof(Prefs.UnitFields), nameof(Prefs.Bnp1HeatLoss), nameof(Prefs.Bnp1Covolume),
        nameof(Prefs.HalfNodes), nameof(Prefs.Language), nameof(Prefs.ReduceMotion),
        nameof(Prefs.ChronoDistanceM), nameof(Prefs.GroupRings), nameof(Prefs.GroupRingMm), nameof(Prefs.CardPaper),
        nameof(Prefs.MoneyRegion), nameof(Prefs.EasyRead), nameof(Prefs.WideSpacing), nameof(Prefs.BigTargets),
        nameof(Prefs.ChartTables), nameof(Prefs.TextScale), nameof(Prefs.KeyOverrides), nameof(Prefs.FavPowders),
        nameof(Prefs.FavBullets), nameof(Prefs.Layouts), nameof(Prefs.ResultTiles), nameof(Prefs.PanelOrder),
        nameof(Prefs.HiddenPanels), nameof(Prefs.InspectorRight), nameof(Prefs.WallTiles),
        nameof(Prefs.ModelAllTabs),
        nameof(Prefs.VerifyNotice),
        nameof(Prefs.ImportDevice),
    ];

    /// <summary>A part's name is one this file may hold: a side file or range journal (as a backup names them), the
    /// settings, or a load file under <see cref="LoadsPrefix"/> whose every folder is a plain name (never "..", a drive,
    /// a leading slash or a backslash), at most <see cref="MaxDepth"/> deep.</summary>
    public static bool IsPartName(string name) =>
        name == SettingsName || (Backups.IsSideName(name) && !LeftOut.Contains(name)) || Backups.IsJournalName(name) || IsLoadName(name);

    public static bool IsLoadName(string name)
    {
        if (!name.StartsWith(LoadsPrefix, StringComparison.Ordinal) || name.Contains('\\') || name.Contains(':')) return false;
        var segments = name[LoadsPrefix.Length..].Split('/');
        if (segments.Length == 0 || segments.Length > MaxDepth) return false;
        foreach (var s in segments)
            if (s.Length == 0 || s is "." or ".." || s.Trim() != s || s.EndsWith('.') || s.Any(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c) || c is '<' or '>' or '"' or '|' or '?' or '*'))
                return false;
        return GrtLoadFile.IsLoadPath(segments[^1]) && Bundles.SafeName(segments[^1]) == segments[^1];
    }

    /// <summary>The settings that travel, taken from the settings file as JSON (only those names); null when there is no
    /// settings file or it does not read.</summary>
    public static byte[]? TravellingPart(string prefsFile)
    {
        try
        {
            if (!File.Exists(prefsFile)) return null;
            if (JsonNode.Parse(BoundedFile.ReadAllBytes(prefsFile, Prefs.MaxBytes), documentOptions: Lenient) is not JsonObject all) return null;
            var kept = new JsonObject();
            foreach (var name in TravellingSettings)
                if (all.TryGetPropertyValue(name, out var v)) kept[name] = v?.DeepClone();
            return JsonSerializer.SerializeToUtf8Bytes(kept, Indented);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FileTooLargeException) { return null; }
    }

    internal static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 };
    internal static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The load files in the loads folder, as (part name, path): at most <see cref="MaxLoads"/>, each a plain
    /// name at most <see cref="MaxDepth"/> deep. Folders Ogive keeps of its own (backups) are not looked in.</summary>
    public static IReadOnlyList<(string Name, string Path)> LoadFiles(string loadsFolder)
    {
        var list = new List<(string, string)>();
        if (!Directory.Exists(loadsFolder)) return list;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = MaxDepth - 1, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(loadsFolder, "*", options).Order(StringComparer.Ordinal))
            {
                if (!GrtLoadFile.IsLoadPath(path)) continue;
                string name = LoadsPrefix + Path.GetRelativePath(loadsFolder, path).Replace(Path.DirectorySeparatorChar, '/');
                if (!IsLoadName(name)) continue;
                list.Add((name, path));
                if (list.Count >= MaxLoads) break;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("move file loads", e); }
        return list;
    }

    /// <summary>Where a load part lands in a loads folder.</summary>
    public static string LoadPath(string loadsFolder, string name) =>
        Path.Combine(loadsFolder, name[LoadsPrefix.Length..].Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The parts a move file made now would hold.</summary>
    public static List<(string Name, byte[] Bytes)> Gather(SideStore store, string prefsFile, string loadsFolder, bool loads)
    {
        var parts = new List<(string Name, byte[] Bytes)>();
        foreach (var p in Backups.SideFiles(store))
        {
            string name = Path.GetFileName(p);
            if (LeftOut.Contains(name)) continue;
            try { parts.Add((name, Backups.ReadShared(p, SideStore.MaxBytes))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("move file " + name, e); }
        }
        foreach (var (name, p) in Backups.JournalFiles(store))
        {
            try
            {
                var bytes = Backups.ReadShared(p, SideStore.MaxBytes);
                if (RangeJournal.Count(RangeJournal.Parse(bytes)) > 0) parts.Add((name, bytes));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("move file " + name, e); }
        }
        if (TravellingPart(prefsFile) is { } settings) parts.Add((SettingsName, settings));
        if (loads)
            foreach (var (name, p) in LoadFiles(loadsFolder))
            {
                try { parts.Add((name, Backups.ReadShared(p, BoundedFile.MaxBytes))); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { Trouble.Log("move file " + name, e); }
            }
        return parts;
    }

    /// <summary>Writes a move file of the profile in use to <paramref name="target"/>. Returns "" when written, else the
    /// plain reason as a language key: nothing to move, too much, or no room or no writing where it goes (checked before
    /// anything is written). The file is written whole or not at all.</summary>
    public static string Write(SideStore store, string prefsFile, string loadsFolder, string target, bool loads, string? password, DateTime now)
    {
        var parts = Gather(store, prefsFile, loadsFolder, loads);
        if (parts.Count == 0) return "Transfer.Nothing";
        long total = parts.Sum(p => p.Bytes.LongLength);
        if (total > MaxTotalBytes || parts.Count > MaxParts) return "Transfer.Bad.TooBig";
        string folder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? ".";
        if (PortableMode.WhyNot(folder, total + (64 << 10)) is { Length: > 0 } why) return why;
        var manifest = new MoveManifest
        {
            Made = now.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            LoadsFolder = loadsFolder,
            Parts = parts.Select(p => new MovePart { Name = p.Name, Sha256 = LoadHistory.HashOf(p.Bytes), Bytes = p.Bytes.LongLength }).ToList(),
        };
        using var plain = new MemoryStream();
        using (var zip = new ZipArchive(plain, ZipArchiveMode.Create, leaveOpen: true))
        {
            Backups.Add(zip, ManifestName, JsonSerializer.SerializeToUtf8Bytes(manifest, SideStore.Json));
            foreach (var (name, bytes) in parts) Backups.Add(zip, name, bytes);
        }
        var data = plain.ToArray();
        if (!string.IsNullOrEmpty(password)) data = Privacy.LockedFile.Lock(data, password);
        AtomicFile.WriteAllBytes(target, data);
        return "";
    }

    /// <summary>Opens and checks a move file. Null with <paramref name="problem"/> the plain reason (a language key) when it
    /// is refused; nothing is ever written here.</summary>
    public static MoveContent? Open(string path, string? password, out string problem)
    {
        problem = "Transfer.Bad.Damaged";
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (info.Length > MaxFileBytes) { problem = "Transfer.Bad.TooBig"; return null; }
            byte[] all = BoundedFile.ReadAllBytes(path, MaxFileBytes);
            return Open(all, password, out problem);
        }
        catch (FileTooLargeException) { problem = "Transfer.Bad.TooBig"; return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = "Transfer.Bad.Unreadable"; return null; }
    }

    /// <summary><see cref="Open(string, string?, out string)"/> on the file's bytes.</summary>
    public static MoveContent? Open(byte[] all, string? password, out string problem)
    {
        problem = "Transfer.Bad.Damaged";
        try
        {
            if (all.LongLength > MaxFileBytes) { problem = "Transfer.Bad.TooBig"; return null; }
            if (!Privacy.LockedFile.Open(ref all, password, out problem)) return null;
            problem = "Transfer.Bad.Damaged";
            if (Backups.TooManyEntries(all, MaxParts + 1)) { problem = "Transfer.Bad.TooMany"; return null; }
            using var zip = new ZipArchive(new MemoryStream(all), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxParts + 1) { problem = "Transfer.Bad.TooMany"; return null; }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            byte[]? manifestBytes = null;
            var parts = new List<(string Name, byte[] Bytes)>();
            long total = 0;
            foreach (var e in zip.Entries)
            {
                string name = e.FullName;
                if (!seen.Add(name)) { problem = "Transfer.Bad.Path"; return null; }
                if (name == ManifestName)
                {
                    manifestBytes = Backups.ReadEntry(e, 1 << 20);
                    if (manifestBytes == null) { problem = "Transfer.Bad.TooBig"; return null; }
                    continue;
                }
                if (!IsPartName(name)) { problem = "Transfer.Bad.Path"; return null; }
                long cap = IsLoadName(name) ? BoundedFile.MaxBytes : SideStore.MaxBytes;
                if (e.Length > cap || e.Length > MaxTotalBytes - total) { problem = "Transfer.Bad.TooBig"; return null; }
                var bytes = Backups.ReadEntry(e, Math.Min(cap, MaxTotalBytes - total));
                if (bytes == null) { problem = "Transfer.Bad.TooBig"; return null; }
                total += bytes.LongLength;
                parts.Add((name, bytes));
            }
            if (manifestBytes == null) return null;
            MoveManifest? manifest;
            try { manifest = JsonSerializer.Deserialize<MoveManifest>(manifestBytes, SideStore.Json); }
            catch (JsonException) { problem = "Transfer.Bad.Json"; return null; }
            if (manifest?.Parts is not { } listed || listed.Any(p => p == null)) { problem = "Transfer.Bad.Json"; return null; }
            if (manifest.Schema > Schema) { problem = "Transfer.Bad.Newer"; return null; }
            if (manifest.Schema < 1 || listed.Count != parts.Count) { problem = "Transfer.Bad.Hash"; return null; }
            foreach (var (name, bytes) in parts)
            {
                var entry = listed.FirstOrDefault(f => f.Name == name);
                if (entry == null || entry.Bytes != bytes.LongLength || !string.Equals(entry.Sha256, LoadHistory.HashOf(bytes), StringComparison.Ordinal))
                { problem = "Transfer.Bad.Hash"; return null; }
            }
            // every part that is JSON must read as such: a side file and the settings as one object, a journal line by line
            foreach (var (name, bytes) in parts)
            {
                bool ok = Backups.IsJournalName(name) ? RangeJournal.Parse(bytes) != null
                    : IsLoadName(name) || IsObject(bytes);
                if (!ok) { problem = "Transfer.Bad.Json"; return null; }
                if (Backups.IsSideName(name) && SideKinds.ByFile(name) is { } kind && !kind.Reads(bytes)) { problem = "Transfer.Bad.Json"; return null; }
            }
            problem = "";
            return new MoveContent
            {
                Manifest = manifest,
                Side = parts.Where(p => Backups.IsSideName(p.Name)).ToList(),
                Journals = parts.Where(p => Backups.IsJournalName(p.Name)).ToList(),
                Settings = parts.FirstOrDefault(p => p.Name == SettingsName).Bytes,
                Loads = parts.Where(p => IsLoadName(p.Name)).ToList(),
            };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            problem = "Transfer.Bad.Damaged";
            return null;
        }
    }

    internal static bool IsObject(byte[] bytes)
    {
        try { return JsonNode.Parse(bytes, documentOptions: Lenient) is JsonObject; }
        catch (JsonException) { return false; }
    }
}
