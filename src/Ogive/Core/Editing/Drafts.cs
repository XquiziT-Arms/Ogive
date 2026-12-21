using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core.Editing;

/// <summary>What a load's draft says about itself. <see cref="Path"/> is the load's file ("" for
/// a load never saved); <see cref="Hash"/> the file's hash when Ogive last read or wrote it; <see cref="WhatIf"/> marks a
/// "what if" copy (its <see cref="Path"/> is then the load it is a copy of).</summary>
public sealed record DraftInfo(string Id, string Path, string Title, string Hash, DateTime Saved, bool WhatIf)
{
    public int Schema { get; init; } = 1;
}

/// <summary>What was typed in a sheet's boxes and not written yet, by box (a property's name), with the record
/// it was typed for (<see cref="Selection"/>, "" when the sheet has no picked record).</summary>
public sealed record SheetDraft(string Sheet, string Selection, Dictionary<string, string> Values);

/// <summary>The crash-recovery drafts. Every few seconds each load with unsaved changes is written as a draft
/// (GMP's own .grtload writer, which leaves the load's path and Changed alone) beside a small JSON that says what it is,
/// and the sheets' boxes typed and not written are kept in one more JSON. A save, a close, a discard or a clean quit
/// takes the draft away, so what is found on the next start is only what a crash (or a power cut) left behind.
/// The drafts live in Ogive's own data folder, never beside the load. Nothing here reads a file bigger than
/// <see cref="MaxBytes"/>; a draft that does not read is skipped, never shown half.</summary>
public static class Drafts
{
    public const long MaxBytes = 8 << 20;
    public const int MaxSheets = 64, MaxValues = 64, MaxValueLength = 100_000;
    const string SheetsFile = "sheets.json";
    static readonly Regex IdShape = new("^[0-9a-f]{32}$", RegexOptions.CultureInvariant);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where the drafts are (tests set OGIVE_DATA).</summary>
    public static string Folder => System.IO.Path.Combine(AppPaths.DataFolder, "drafts");

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool IsId(string? id) => id != null && IdShape.IsMatch(id);

    static string LoadFile(string folder, string id) => System.IO.Path.Combine(folder, id + GrtLoadFile.Extension);
    static string InfoFile(string folder, string id) => System.IO.Path.Combine(folder, id + ".json");

    /// <summary>Writes a load's draft (the load's XML and what it is). Throws the file system's errors.</summary>
    public static void Write(DraftInfo info, XDocument load, string? folder = null)
    {
        folder ??= Folder;
        if (!IsId(info.Id)) throw new ArgumentException("not a draft id", nameof(info));
        Directory.CreateDirectory(folder);
        GrtLoadFile.Write(load, LoadFile(folder, info.Id));
        AtomicFile.WriteAllText(InfoFile(folder, info.Id), JsonSerializer.Serialize(info, Json), new UTF8Encoding(false));
    }

    /// <summary>Takes a draft away (no error when it is gone already).</summary>
    public static void Remove(string id, string? folder = null)
    {
        folder ??= Folder;
        if (!IsId(id)) return;
        foreach (var f in new[] { LoadFile(folder, id), InfoFile(folder, id) })
            try { if (File.Exists(f)) File.Delete(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("draft remove", e); }
    }

    /// <summary>The drafts found, newest first; one whose JSON or load does not read is left out.</summary>
    public static IReadOnlyList<DraftInfo> List(string? folder = null)
    {
        folder ??= Folder;
        var found = new List<DraftInfo>();
        if (!Directory.Exists(folder)) return found;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder, "*.json").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return found; }
        foreach (var file in files)
        {
            string id = System.IO.Path.GetFileNameWithoutExtension(file);
            if (!IsId(id)) continue;
            if (ReadInfo(file) is { } info && info.Id == id && File.Exists(LoadFile(folder, id))) found.Add(info);
        }
        return found.OrderByDescending(d => d.Saved).ToList();
    }

    /// <summary>A draft's JSON, or null when it is not one (too big, not JSON, wrong shape, a newer schema).</summary>
    public static DraftInfo? ReadInfo(string file)
    {
        try { return ParseInfo(BoundedFile.ReadAllBytes(file, MaxBytes)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { return null; }
    }

    /// <summary>Reads a draft's JSON from its bytes; null for anything that is not a draft this Ogive can use.</summary>
    public static DraftInfo? ParseInfo(byte[] bytes)
    {
        try
        {
            var info = JsonSerializer.Deserialize<DraftInfo>(bytes, Json);
            if (info == null || !IsId(info.Id) || info.Schema is < 1 or > 1) return null;
            return info with
            {
                Path = Clip(info.Path ?? "", 4096),
                Title = Clip(info.Title ?? "", 400),
                Hash = Clip(info.Hash ?? "", 128),
            };
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>The draft's load (GMP's reader, so a bad file says so as any load does). Throws what <see cref="GrtLoadFile.Open"/> throws.</summary>
    public static LoadDocument OpenLoad(DraftInfo info, string? folder = null)
    {
        folder ??= Folder;
        string file = LoadFile(folder, info.Id);
        if (new FileInfo(file).Length > MaxBytes) throw new FileTooLargeException(file, MaxBytes);
        return GrtLoadFile.Open(file);
    }

    // ── the sheets' boxes ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Keeps the sheets' boxes typed and not written (none: the file goes).</summary>
    public static void WriteSheets(IReadOnlyList<SheetDraft> sheets, string? folder = null)
    {
        folder ??= Folder;
        string file = System.IO.Path.Combine(folder, SheetsFile);
        if (sheets.Count == 0)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("draft sheets remove", e); }
            return;
        }
        Directory.CreateDirectory(folder);
        AtomicFile.WriteAllText(file, JsonSerializer.Serialize(new SheetsDoc(1, sheets.Take(MaxSheets).ToList()), Json), new UTF8Encoding(false));
    }

    /// <summary>The sheets' boxes kept by the last run (empty when none, or when the file does not read).</summary>
    public static IReadOnlyList<SheetDraft> ReadSheets(string? folder = null)
    {
        folder ??= Folder;
        string file = System.IO.Path.Combine(folder, SheetsFile);
        try { return File.Exists(file) ? ParseSheets(BoundedFile.ReadAllBytes(file, MaxBytes)) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { return []; }
    }

    /// <summary>Reads the sheets' boxes from their bytes: anything odd is dropped, never thrown.</summary>
    public static IReadOnlyList<SheetDraft> ParseSheets(byte[] bytes)
    {
        try
        {
            var doc = JsonSerializer.Deserialize<SheetsDoc>(bytes, Json);
            if (doc?.Sheets == null || doc.Schema != 1) return [];
            var list = new List<SheetDraft>();
            foreach (var s in doc.Sheets.Take(MaxSheets))
            {
                if (s?.Sheet is not { Length: > 0 and <= 64 } name || s.Values == null) continue;
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (k, v) in s.Values.Take(MaxValues))
                    if (k is { Length: > 0 and <= 64 } && v != null) values[k] = Clip(v, MaxValueLength);
                if (values.Count > 0) list.Add(new SheetDraft(name, Clip(s.Selection ?? "", 400), values));
            }
            return list;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or InvalidOperationException) { return []; }
    }

    /// <summary>Takes away every draft and the sheets' file (the user threw them away).</summary>
    public static void RemoveAll(string? folder = null)
    {
        folder ??= Folder;
        foreach (var d in List(folder)) Remove(d.Id, folder);
        WriteSheets([], folder);
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    sealed record SheetsDoc(int Schema, List<SheetDraft>? Sheets);
}
