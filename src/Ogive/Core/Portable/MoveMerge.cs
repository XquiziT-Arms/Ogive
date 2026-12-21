using System.Text.Json;
using System.Text.Json.Nodes;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core.Portable;

/// <summary>Where a record stands between this computer and the move file.</summary>
public enum MoveState { NewHere, NewThere, Same, Changed }

/// <summary>The answer to a record changed on both sides; <see cref="Ask"/> until the user gives one.</summary>
public enum MoveChoice { Ask, Mine, Theirs, Both }

public enum MovePartKind { Side, Journal, Settings, Load }

/// <summary>One record of the merge: a record of a side file (by its id, or its load, or its contents), the rest of a
/// side file, a whole range journal or load file, or one setting.</summary>
public sealed class MoveRecord
{
    public required string Part { get; init; }
    public required MovePartKind PartKind { get; init; }
    /// <summary>The language key of the group it is shown under (the kind of file, or the settings or loads).</summary>
    public required string Group { get; init; }
    /// <summary>The array of the side file it is in; "" for the file's rest, a whole file or a setting.</summary>
    public string Array { get; init; } = "";
    public required string Key { get; init; }
    public string Title { get; init; } = "";
    public required MoveState State { get; init; }
    public JsonNode? Mine { get; init; }
    public JsonNode? Theirs { get; init; }
    public byte[]? MineBytes { get; init; }
    public byte[]? TheirBytes { get; init; }
    /// <summary>"Keep both" can be given: a record in a list, or a load file (the copy gets a new id or name).</summary>
    public bool CanKeepBoth { get; init; }
    public MoveChoice Choice { get; set; }
    /// <summary>A record new there comes in only when this is ticked.</summary>
    public bool Take { get; set; }
    public bool Answered => State != MoveState.Changed || Choice != MoveChoice.Ask;
}

/// <summary>What applying a merge changed, to put it all back in one step: the backup made first (side files), the files it
/// made, the journals and loads it wrote over (their bytes before) and the settings as they were.</summary>
public sealed class MoveUndo
{
    public string? Backup { get; init; }
    public List<string> Created { get; } = [];
    public List<(string Path, byte[] Bytes)> Overwritten { get; } = [];
    public Dictionary<string, JsonNode?> SettingsBefore { get; } = [];
    public List<string> Written { get; } = [];
}

/// <summary>Compares a checked move file with this computer's data of the profile in use,
/// record by record, and applies only what the user accepted. A record new there comes in only when ticked; a record
/// changed on both sides is never taken without an answer (keep mine, take theirs, keep both); nothing is overwritten
/// silently. Applying makes a backup first (<see cref="Backups.Make"/>), so <see cref="Undo"/> brings everything back.</summary>
public sealed class MoveMerge
{
    public required MoveContent Content { get; init; }
    public List<MoveRecord> Records { get; } = [];
    public string LoadsFolder { get; init; } = "";

    public IEnumerable<MoveRecord> Clashes => Records.Where(r => r.State == MoveState.Changed);
    public IEnumerable<MoveRecord> Incoming => Records.Where(r => r.State == MoveState.NewThere);
    public bool AllAnswered => Records.All(r => r.Answered);
    /// <summary>Applying would change something.</summary>
    public bool AnyToApply => Records.Any(r => (r.State == MoveState.NewThere && r.Take)
        || (r.State == MoveState.Changed && r.Choice is MoveChoice.Theirs or MoveChoice.Both));

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The settings as JSON (as the settings file writes them), only those that travel.</summary>
    public static JsonObject SettingsOf(Prefs prefs)
    {
        var all = JsonSerializer.SerializeToNode(prefs) as JsonObject ?? new JsonObject();
        var kept = new JsonObject();
        foreach (var name in MoveFile.TravellingSettings)
            if (all.TryGetPropertyValue(name, out var v)) kept[name] = v?.DeepClone();
        return kept;
    }

    /// <summary>Compares <paramref name="content"/> with the data here: the side files of <paramref name="store"/>, the
    /// settings in <paramref name="prefs"/> and the load files in <paramref name="loadsFolder"/>.</summary>
    public static MoveMerge Compare(SideStore store, Prefs prefs, string loadsFolder, MoveContent content)
    {
        var m = new MoveMerge { Content = content, LoadsFolder = loadsFolder };
        string from = content.Manifest.LoadsFolder ?? "";
        foreach (var (name, theirBytes) in content.Side)
        {
            string group = GroupOf(name);
            byte[]? mineBytes = ReadHere(store.PathOf(Path.GetFileNameWithoutExtension(name)));
            var theirs = Parse(theirBytes);
            if (theirs == null) continue;   // checked when opened: never reached
            Remap(theirs, from, loadsFolder);
            var mine = mineBytes == null ? null : Parse(mineBytes);
            if (mineBytes != null && mine == null)
            {
                // the file here does not read: the whole file is one record, never merged into
                m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Key = name, State = MoveState.Changed, MineBytes = mineBytes, TheirBytes = theirBytes, Theirs = theirs });
                continue;
            }
            CompareSide(m, name, group, mine, theirs);
        }
        foreach (var (name, theirBytes) in content.Journals)
        {
            var mineBytes = ReadHere(Path.Combine(store.Folder, name.Replace('/', Path.DirectorySeparatorChar)));
            m.Records.Add(new MoveRecord
            {
                Part = name, PartKind = MovePartKind.Journal, Group = "Transfer.Group.Journals", Key = name, Title = Path.GetFileNameWithoutExtension(name),
                State = mineBytes == null ? MoveState.NewThere : mineBytes.AsSpan().SequenceEqual(theirBytes) ? MoveState.Same : MoveState.Changed,
                MineBytes = mineBytes, TheirBytes = theirBytes,
            });
        }
        if (content.Settings is { } settingBytes && Parse(settingBytes) is { } theirSettings)
        {
            var mine = SettingsOf(prefs);
            foreach (var name in MoveFile.TravellingSettings)
            {
                if (!theirSettings.TryGetPropertyValue(name, out var t)) continue;
                mine.TryGetPropertyValue(name, out var mv);
                m.Records.Add(new MoveRecord
                {
                    Part = MoveFile.SettingsName, PartKind = MovePartKind.Settings, Group = "Transfer.Group.Settings", Key = name, Title = name,
                    State = JsonNode.DeepEquals(mv, t) ? MoveState.Same : MoveState.Changed, Mine = mv?.DeepClone(), Theirs = t?.DeepClone(),
                });
            }
        }
        if (content.Loads.Count > 0)
        {
            var there = new HashSet<string>(content.Loads.Select(l => l.Name), StringComparer.Ordinal);
            foreach (var (name, theirBytes) in content.Loads)
            {
                var mineBytes = ReadHere(MoveFile.LoadPath(loadsFolder, name), BoundedFile.MaxBytes);
                m.Records.Add(new MoveRecord
                {
                    Part = name, PartKind = MovePartKind.Load, Group = "Transfer.Group.Loads", Key = name, Title = name[MoveFile.LoadsPrefix.Length..],
                    State = mineBytes == null ? MoveState.NewThere : mineBytes.AsSpan().SequenceEqual(theirBytes) ? MoveState.Same : MoveState.Changed,
                    MineBytes = mineBytes, TheirBytes = theirBytes, CanKeepBoth = true,
                });
            }
            foreach (var (name, _) in MoveFile.LoadFiles(loadsFolder))
                if (!there.Contains(name))
                    m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Load, Group = "Transfer.Group.Loads", Key = name, Title = name[MoveFile.LoadsPrefix.Length..], State = MoveState.NewHere });
        }
        return m;
    }

    static string GroupOf(string fileName)
    {
        string kind = Path.GetFileNameWithoutExtension(fileName);
        return Loc.Has("Store.Kind." + kind) ? "Store.Kind." + kind : "Transfer.Group.Other";
    }

    static byte[]? ReadHere(string path, long max = SideStore.MaxBytes)
    {
        try { return File.Exists(path) ? Backups.ReadShared(path, max) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileTooLargeException) { Trouble.Log("move compare", e); return null; }
    }

    static JsonObject? Parse(byte[] bytes)
    {
        try { return JsonNode.Parse(bytes, documentOptions: MoveFile.Lenient) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>Points every load link at the loads folder of the computer it was made on to the same place in this one's.</summary>
    internal static void Remap(JsonNode? node, string from, string to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) return;
        string f = from.TrimEnd('/', '\\');
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o.ToList())
                {
                    if (k == "path" && v is JsonValue jv && jv.TryGetValue<string>(out var s) && s.Length > f.Length
                        && s.StartsWith(f, StringComparison.OrdinalIgnoreCase) && s[f.Length] is '/' or '\\')
                    {
                        string rest = s[(f.Length + 1)..].Replace('\\', '/');
                        o[k] = Path.Combine(to, rest.Replace('/', Path.DirectorySeparatorChar));
                    }
                    else Remap(v, from, to);
                }
                break;
            case JsonArray a:
                foreach (var v in a) Remap(v, from, to);
                break;
        }
    }

    static bool IsRecordList(JsonNode? n) => n is JsonArray a && a.Count > 0 && a.All(x => x is JsonObject);

    static void CompareSide(MoveMerge m, string name, string group, JsonObject? mine, JsonObject theirs)
    {
        var lists = theirs.Where(p => IsRecordList(p.Value)).Select(p => p.Key)
            .Concat(mine?.Where(p => IsRecordList(p.Value)).Select(p => p.Key) ?? []).Distinct().ToList();
        // the rest of the file: what is not a list of records
        var restMine = mine == null ? null : Rest(mine, lists);
        var restTheirs = Rest(theirs, lists);
        if (restMine == null)
        {
            // a file new there: its rest comes with the first record taken; a file of no records is one record
            if (lists.Count == 0)
                m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Key = "", State = MoveState.NewThere, Theirs = restTheirs });
        }
        else
            m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Key = "", State = JsonNode.DeepEquals(restMine, restTheirs) ? MoveState.Same : MoveState.Changed, Mine = restMine, Theirs = restTheirs });
        foreach (var list in lists)
        {
            var mineItems = Keyed(mine?[list] as JsonArray);
            var theirItems = Keyed(theirs[list] as JsonArray);
            foreach (var (key, item) in theirItems)
            {
                if (!mineItems.TryGetValue(key, out var here))
                    m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Array = list, Key = key, Title = TitleOf(item), State = MoveState.NewThere, Theirs = item, CanKeepBoth = true });
                else
                    m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Array = list, Key = key, Title = TitleOf(item), State = JsonNode.DeepEquals(here, item) ? MoveState.Same : MoveState.Changed, Mine = here, Theirs = item, CanKeepBoth = true });
            }
            foreach (var (key, item) in mineItems)
                if (!theirItems.ContainsKey(key))
                    m.Records.Add(new MoveRecord { Part = name, PartKind = MovePartKind.Side, Group = group, Array = list, Key = key, Title = TitleOf(item), State = MoveState.NewHere, Mine = item });
        }
    }

    static JsonObject Rest(JsonObject o, List<string> lists)
    {
        var rest = new JsonObject();
        foreach (var (k, v) in o) if (!lists.Contains(k) && !(v is JsonArray a && a.Count == 0)) rest[k] = v?.DeepClone();
        return rest;
    }

    /// <summary>A record's key: its id, else its load (by file name and fingerprint), else its contents; a key seen
    /// before in the same list is counted on ("#2").</summary>
    internal static string KeyOf(JsonObject item)
    {
        if (item["id"] is JsonValue id && id.TryGetValue<string>(out var s) && s.Length > 0) return "id:" + s;
        if (item["load"] is JsonObject load)
        {
            string fp = load["fingerprint"] is JsonValue f && f.TryGetValue<string>(out var fs) ? fs : "";
            string fn = load["fileName"] is JsonValue n && n.TryGetValue<string>(out var ns) ? ns : "";
            if (fp.Length > 0 || fn.Length > 0) return "load:" + fn + "|" + fp;
        }
        return "hash:" + LoadHistory.HashOf(System.Text.Encoding.UTF8.GetBytes(item.ToJsonString()))[..16];
    }

    static Dictionary<string, JsonObject> Keyed(JsonArray? a)
    {
        var d = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (a == null) return d;
        foreach (var x in a.OfType<JsonObject>())
        {
            string k = KeyOf(x), key = k;
            for (int i = 2; d.ContainsKey(key); i++) key = k + "#" + i;
            d[key] = x;
        }
        return d;
    }

    static List<string> Keys(JsonArray a)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new List<string>();
        foreach (var x in a)
        {
            string k = x is JsonObject o ? KeyOf(o) : "", key = k;
            for (int i = 2; !seen.Add(key); i++) key = k + "#" + i;
            keys.Add(key);
        }
        return keys;
    }

    static string TitleOf(JsonObject item)
    {
        foreach (var p in new[] { "name", "title", "label", "caliber" })
            if (item[p] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)) return s.Trim();
        if (item["load"] is JsonObject load && load["fileName"] is JsonValue n && n.TryGetValue<string>(out var fn) && fn.Length > 0) return fn;
        if (item["date"] is JsonValue d && d.TryGetValue<string>(out var ds) && ds.Length > 0) return ds;
        return "";
    }

    /// <summary>Applies what was accepted. Every side file it changes is built and checked first (it must read as its kind),
    /// and there must be room; then a backup is made, then each file is written atomically and marked replaced. Returns
    /// what <see cref="Undo"/> needs; null with <paramref name="problem"/> (a language key) when nothing was written:
    /// a clash not answered, a file that would not read, no room. A write that fails puts back what was written and
    /// throws.</summary>
    public MoveUndo? Apply(SideStore store, Prefs prefs, DateTime now, out string problem, string? prefsFile = null)
    {
        problem = "Transfer.Unanswered";
        if (!AllAnswered) return null;
        problem = "";
        var writes = new List<(string Path, byte[] Bytes, MovePartKind Kind)>();
        foreach (var part in Records.Where(r => r.PartKind == MovePartKind.Side).GroupBy(r => r.Part))
        {
            var bytes = BuildSide(store, part.Key, part.ToList());
            if (bytes == null) continue;
            if (SideKinds.ByFile(part.Key) is { } kind && !kind.Reads(bytes)) { problem = "Transfer.Bad.Json"; return null; }
            writes.Add((store.PathOf(Path.GetFileNameWithoutExtension(part.Key)), bytes, MovePartKind.Side));
        }
        foreach (var r in Records.Where(r => r.PartKind == MovePartKind.Journal))
            if (Takes(r)) writes.Add((Path.Combine(store.Folder, r.Part.Replace('/', Path.DirectorySeparatorChar)), r.TheirBytes!, MovePartKind.Journal));
        foreach (var r in Records.Where(r => r.PartKind == MovePartKind.Load))
        {
            string at = MoveFile.LoadPath(LoadsFolder, r.Part);
            if (r.State == MoveState.Changed && r.Choice == MoveChoice.Both)
                writes.Add((Path.Combine(Path.GetDirectoryName(at)!, Bundles.KeepBothName(store, Path.GetDirectoryName(at)!, Path.GetFileName(at))), r.TheirBytes!, MovePartKind.Load));
            else if (Takes(r)) writes.Add((at, r.TheirBytes!, MovePartKind.Load));
        }
        var settings = Records.Where(r => r.PartKind == MovePartKind.Settings && Takes(r)).ToList();

        long need = writes.Sum(w => w.Bytes.LongLength);
        foreach (var folder in writes.Select(w => Path.GetDirectoryName(w.Path)!).Append(store.Folder).Distinct())
            if (PortableMode.WhyNot(folder, need) is { Length: > 0 } why) { problem = why; return null; }

        var undo = new MoveUndo { Backup = Backups.Make(store, now) };
        var done = new List<(string Path, byte[]? Before)>();
        try
        {
            foreach (var (path, bytes, kind) in writes)
            {
                byte[]? before = File.Exists(path) ? Backups.ReadShared(path, BoundedFile.MaxBytes) : null;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllBytes(path, bytes);
                done.Add((path, before));
                if (before == null) undo.Created.Add(path);
                else if (kind != MovePartKind.Side) undo.Overwritten.Add((path, before));
                undo.Written.Add(path);
            }
        }
        catch (Exception)
        {
            for (int i = done.Count - 1; i >= 0; i--)
            {
                try { if (done[i].Before == null) File.Delete(done[i].Path); else AtomicFile.WriteAllBytes(done[i].Path, done[i].Before!); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("putting back " + Path.GetFileName(done[i].Path), e); }
                SideStore.Replaced(done[i].Path);
            }
            throw;
        }
        foreach (var (path, _, kind) in writes) if (kind != MovePartKind.Load) SideStore.Replaced(path);
        if (settings.Count > 0)
        {
            var mine = SettingsOf(prefs);
            foreach (var r in settings) undo.SettingsBefore[r.Key] = mine[r.Key]?.DeepClone();
            SetSettings(prefs, settings.ToDictionary(r => r.Key, r => r.Theirs), prefsFile);
        }
        return undo;
    }

    static bool Takes(MoveRecord r) => (r.State == MoveState.NewThere && r.Take) || (r.State == MoveState.Changed && r.Choice == MoveChoice.Theirs);

    /// <summary>The side file as applying writes it; null when nothing in it changes.</summary>
    byte[]? BuildSide(SideStore store, string name, List<MoveRecord> recs)
    {
        if (!recs.Any(r => Takes(r) || (r.State == MoveState.Changed && r.Choice == MoveChoice.Both))) return null;
        // a file here that does not read: one record for the whole file
        if (recs.Count == 1 && recs[0].MineBytes != null && recs[0].Mine == null && recs[0].Array == "" && recs[0].Key == name)
            return recs[0].Choice == MoveChoice.Theirs ? recs[0].TheirBytes : null;
        var mineBytes = ReadHere(store.PathOf(Path.GetFileNameWithoutExtension(name)));
        var result = (mineBytes == null ? null : Parse(mineBytes)) ?? new JsonObject();
        var theirBytes = Content.Side.First(s => s.Name == name).Bytes;
        var theirsFile = Parse(theirBytes)!;
        Remap(theirsFile, Content.Manifest.LoadsFolder ?? "", LoadsFolder);
        // a file new here taken whole, with no load link to point elsewhere, comes in byte for byte
        if (mineBytes == null && recs.All(r => r.State == MoveState.NewThere && r.Take) && JsonNode.DeepEquals(theirsFile, Parse(theirBytes)))
            return theirBytes;
        var lists = theirsFile.Where(p => IsRecordList(p.Value)).Select(p => p.Key)
            .Concat(result.Where(p => IsRecordList(p.Value)).Select(p => p.Key)).ToHashSet(StringComparer.Ordinal);
        var rest = recs.FirstOrDefault(r => r.Array == "");
        if (mineBytes == null || (rest != null && Takes(rest)))
        {
            foreach (var (k, _) in result.ToList()) if (!lists.Contains(k) && !theirsFile.ContainsKey(k)) result.Remove(k);
            foreach (var (k, v) in theirsFile) if (!lists.Contains(k)) result[k] = v?.DeepClone();
        }
        foreach (var list in recs.Where(r => r.Array != "").GroupBy(r => r.Array))
        {
            if (result[list.Key] is not JsonArray arr) { arr = []; result[list.Key] = arr; }
            var keys = Keys(arr);
            foreach (var r in list)
            {
                if (r.Theirs is not JsonObject t) continue;
                if (r.State == MoveState.Changed && r.Choice == MoveChoice.Theirs)
                {
                    int i = keys.IndexOf(r.Key);
                    if (i >= 0) arr[i] = t.DeepClone();
                }
                else if (r.State == MoveState.Changed && r.Choice == MoveChoice.Both)
                {
                    var copy = (JsonObject)t.DeepClone();
                    if (copy.ContainsKey("id")) copy["id"] = Guid.NewGuid().ToString("N");
                    arr.Add(copy);
                }
                else if (r.State == MoveState.NewThere && r.Take) arr.Add(t.DeepClone());
            }
        }
        return System.Text.Encoding.UTF8.GetBytes(result.ToJsonString(Indented));
    }

    /// <summary>Sets settings on <paramref name="prefs"/> from their JSON (a value that does not read is left as it is)
    /// and saves them (to <paramref name="prefsFile"/>, else the settings file of the profile in use).</summary>
    public static void SetSettings(Prefs prefs, IReadOnlyDictionary<string, JsonNode?> values, string? prefsFile = null)
    {
        foreach (var (name, node) in values)
        {
            var prop = typeof(Prefs).GetProperty(name);
            if (prop == null || !prop.CanWrite || !MoveFile.TravellingSettings.Contains(name)) continue;
            try { prop.SetValue(prefs, node == null ? null : node.Deserialize(prop.PropertyType)); }
            catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or InvalidOperationException) { Trouble.Log("move setting " + name, e); }
        }
        try { prefs.Save(prefsFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("move settings", e); }
    }

    /// <summary>Puts back everything an apply changed: the side files from the backup made first, the journals and loads
    /// it wrote over, the settings; the files it made are taken away. False with <paramref name="problem"/> when the
    /// backup does not restore (the rest is still put back).</summary>
    public static bool Undo(SideStore store, Prefs prefs, MoveUndo undo, out string problem, DateTime? now = null, string? prefsFile = null)
    {
        problem = "";
        bool ok = true;
        if (undo.Backup != null && Backups.Restore(store, undo.Backup, out problem, now) == null) ok = false;
        foreach (var path in undo.Created)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("undo " + Path.GetFileName(path), e); ok = false; }
            SideStore.Replaced(path);
        }
        foreach (var (path, bytes) in undo.Overwritten)
        {
            try { AtomicFile.WriteAllBytes(path, bytes); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("undo " + Path.GetFileName(path), e); ok = false; }
            SideStore.Replaced(path);
        }
        if (undo.SettingsBefore.Count > 0) SetSettings(prefs, undo.SettingsBefore, prefsFile);
        if (!ok && problem.Length == 0) problem = "Transfer.UndoPartly";
        return ok;
    }
}
