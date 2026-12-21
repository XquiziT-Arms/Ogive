using System.Text;
using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>The shots taken at the bench that are not in workups.json yet. One file per workup,
/// <c>range-journal/&lt;workup id&gt;.jsonl</c> in Ogive's data folder; every tap appends the whole pending state as one
/// line and flushes it to the disk before the tap returns, so a crash or a flat battery loses at most the tap that was
/// being written. Reading takes the last line that reads (a line torn by a crash is skipped). The file goes only after
/// its shots are in workups.json.</summary>
public sealed class RangeJournalState : SideRecord
{
    /// <summary>Counts the taps; the line with the highest count that reads wins.</summary>
    public long Seq { get; set; }
    public string Workup { get; set; } = "";
    /// <summary>The workup's name and load when the journal was started, so its shots find a home if the workup is gone.</summary>
    public string Name { get; set; } = "";
    public LoadLink Load { get; set; } = new();
    public List<RangeJournalString> Strings { get; set; } = [];
    /// <summary>The file it was read from (not written): a journal is removed by its own path, whatever id it holds.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string File { get; set; } = "";
}

/// <summary>The pending shots of one string: the workup's string (its id and charge) and the shots taken there.</summary>
public sealed class RangeJournalString : SideRecord
{
    public string Id { get; set; } = "";
    public double MassKg { get; set; }
    public bool Confirm { get; set; }
    public List<WorkupShot> Shots { get; set; } = [];
}

public static class RangeJournal
{
    public const string Folder = "range-journal", Extension = ".jsonl";
    /// <summary>Past this size the file is rewritten as its last line (atomically, through GMP's AtomicFile).</summary>
    public const long CompactBytes = 256 << 10;
    /// <summary>The most a journal is read: a range day's shots are a few kilobytes.</summary>
    public const long MaxBytes = 8 << 20;

    static readonly JsonSerializerOptions Line = new(SideStore.Json) { WriteIndented = false };

    public static string FolderOf(SideStore store) => Path.Combine(store.Folder, Folder);

    /// <summary>The journal of a workup (its id is a plain GUID; anything else maps to a safe name).</summary>
    public static string PathOf(SideStore store, string workupId) =>
        Path.Combine(FolderOf(store), SafeName(workupId) + Extension);

    static string SafeName(string id)
    {
        var sb = new StringBuilder();
        foreach (char c in id.Take(64)) sb.Append(char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_');
        return sb.Length > 0 ? sb.ToString() : "_";
    }

    /// <summary>The pending shots in all: how many shots the state holds.</summary>
    public static int Count(RangeJournalState? s) => s?.Strings.Sum(x => x.Shots.Count) ?? 0;

    /// <summary>Appends the state as one line and flushes it to the disk. Throws when it cannot write: the caller says so
    /// and keeps the shots on screen.</summary>
    public static void Append(SideStore store, RangeJournalState state) => AppendAt(PathOf(store, state.Workup), state);

    /// <summary><see cref="Append"/> to a journal named by its path (one read from the disk, whatever id it holds).</summary>
    public static void AppendAt(string path, RangeJournalState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] line = Encoding.UTF8.GetBytes("\n" + JsonSerializer.Serialize(state, Line) + "\n");
        using (var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            fs.Write(line);
            fs.Flush(true);
        }
        if (new FileInfo(path).Length > CompactBytes)
            AtomicFile.WriteAllBytes(path, line);
    }

    /// <summary>The newest state a journal holds that reads: null when there is no file or no line reads.</summary>
    public static RangeJournalState? Read(string path) => Read(path, out _);

    /// <summary><see cref="Read(string)"/>, telling "no journal" from "a journal that could not be read":
    /// <paramref name="unread"/> is the error when the file is there and its bytes could not be read. Such a journal may
    /// hold shots, so it is neither written over nor removed.</summary>
    public static RangeJournalState? Read(string path, out Exception? unread)
    {
        unread = null;
        byte[] bytes;
        try
        {
            if (!System.IO.File.Exists(path)) return null;
            bytes = BoundedFile.ReadAllBytes(path, MaxBytes);
        }
        catch (InvalidDataException) { return null; }   // past its size: torn, as Sweep takes it
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread = e; return null; }
        var s = Parse(bytes);
        if (s != null) s.File = path;
        return s;
    }

    /// <summary>The newest state in a journal's bytes (the line with the highest count among those that read).</summary>
    public static RangeJournalState? Parse(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.UTF8.GetString(bytes); }
        RangeJournalState? best = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] != '{') continue;
            RangeJournalState? s;
            try { s = JsonSerializer.Deserialize<RangeJournalState>(line, Line); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException) { continue; }
            if (s == null || !Tidy(s)) continue;
            if (best == null || s.Seq >= best.Seq) best = s;
        }
        return best;
    }

    /// <summary>Makes a state read as something usable; false when it cannot say whose shots they are.</summary>
    public static bool Tidy(RangeJournalState s)
    {
        s.Workup ??= "";
        s.Name ??= "";
        s.Load ??= new();
        s.Load.Path ??= "";
        if (string.IsNullOrWhiteSpace(s.Workup)) return false;
        s.Strings = (s.Strings ?? []).Where(x => x != null).ToList();
        foreach (var x in s.Strings)
        {
            x.Id ??= "";
            x.Shots = (x.Shots ?? []).Where(y => y != null).Take(Workups.MaxShots).ToList();
            foreach (var y in x.Shots) Workups.TidyShot(y);
        }
        s.Strings = s.Strings.Where(x => RangePlans.GoodMass(x.MassKg)).Take(Workups.MaxStrings).ToList();
        return true;
    }

    /// <summary>Every journal left in the data folder that still holds shots: the workup id and its state.</summary>
    public static IReadOnlyList<RangeJournalState> Pending(SideStore store) => Pending(store, out _);

    /// <summary><see cref="Pending(SideStore)"/>, with the journals that are there but could not be read:
    /// their paths and the first error.</summary>
    public static IReadOnlyList<RangeJournalState> Pending(SideStore store, out UnreadJournals unread)
    {
        var list = new List<RangeJournalState>();
        unread = new UnreadJournals();
        try
        {
            string dir = FolderOf(store);
            if (!Directory.Exists(dir)) return list;
            foreach (var p in Directory.EnumerateFiles(dir, "*" + Extension).Order(StringComparer.Ordinal))
            {
                if (!p.EndsWith(Extension, StringComparison.Ordinal)) continue;
                if (Read(p, out var e) is { } s && Count(s) > 0) list.Add(s);
                else if (e != null) unread.Add(p, e);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unread.Add(FolderOf(store), e); }
        return list;
    }

    /// <summary>Puts a journal's shots into workups.json, as one change of the side file (one undo step): each string's
    /// shots after the shots it has; a string that is gone comes back at its charge; a workup that is gone comes back as
    /// a new one with the journal's name and load. Nothing is dropped: a full string goes on in a new string at the same
    /// charge, and a workup with no room for one goes on in a new workup. Returns the workup the shots went to first.</summary>
    public static Workup Land(WorkupFile f, RangeJournalState s, string created)
    {
        var first = Workups.Find(f, s.Workup);
        if (first == null)
        {
            // a load path is what keeps a workup in the file (Workups.Tidy): a damaged one still keeps the shots
            var load = s.Load.Path.Length > 0 ? s.Load : new LoadLink { Path = Folder + ":" + s.Workup };
            first = new Workup { Id = s.Workup, Name = s.Name, Created = created, Load = load };
            f.Workups.Add(first);
        }
        var w = first;
        foreach (var js in s.Strings.Where(x => x.Shots.Count > 0))
        {
            var target = Workups.StringOf(w, js.Id)
                ?? w.Strings.FirstOrDefault(x => x.Confirm == js.Confirm && Workups.Same(x.MassKg, js.MassKg));
            foreach (var shot in js.Shots)
            {
                if (target == null || target.Shots.Count >= Workups.MaxShots)
                {
                    if (w.Strings.Count >= Workups.MaxStrings)
                    {
                        w = new Workup { Id = Workups.NewId(), Name = w.Name, Created = created, Load = w.Load, Plan = w.Plan, Barrel = w.Barrel,
                            Rules = new StopRules { Primer = w.Rules.Primer, Ejector = w.Rules.Ejector, Bolt = w.Rules.Bolt, ExpansionMaxM = w.Rules.ExpansionMaxM, VelocityMaxMs = w.Rules.VelocityMaxMs, ModelLimit = w.Rules.ModelLimit } };
                        f.Workups.Add(w);
                    }
                    target = new WorkupString
                    {
                        Id = target == null && js.Id.Length > 0 && Workups.StringOf(w, js.Id) == null ? js.Id : Workups.NewId(),
                        MassKg = js.MassKg, Confirm = js.Confirm,
                    };
                    w.Strings.Add(target);
                }
                target.Shots.Add(Copy(shot));
            }
        }
        return first;
    }

    public static WorkupShot Copy(WorkupShot x) =>
        new() { VelocityMs = x.VelocityMs, Primer = x.Primer, Ejector = x.Ejector, Bolt = x.Bolt, ExpansionM = x.ExpansionM, Note = x.Note };

    /// <summary>Lands every journal left in the data folder (a crash, a flat battery, a quit mid-string) into workups.json
    /// as one change, then removes the journals whose shots went in. Returns the shots landed; 0 when there were none,
    /// and when the file could not be written (the journals stay, to land the next time).</summary>
    public static int LandAll(SideBook<WorkupFile> book, SideStore store, string created, out Exception? problem, string? except = null)
    {
        int n = LandAll(book, store, created, out problem, out var unread, except);
        problem ??= unread.First;   // A journal that could not be read is never passed over in silence
        return n;
    }

    /// <summary><see cref="LandAll(SideBook{WorkupFile}, SideStore, string, out Exception?, string?)"/>, with the journals
    /// that are there but could not be read kept apart from <paramref name="problem"/> (workups.json not written), so the
    /// caller can say which it was. An unread journal is left where it is, to land once it reads.</summary>
    public static int LandAll(SideBook<WorkupFile> book, SideStore store, string created, out Exception? problem, out UnreadJournals unread, string? except = null)
    {
        problem = null;
        Sweep(store, except);
        var pending = Pending(store, out unread).Where(s => s.Workup != except).ToList();
        if (except != null) unread.Remove(PathOf(store, except));
        if (pending.Count == 0 || book.ReadOnly) return 0;
        if (!book.Change(f =>
        {
            foreach (var s in pending)
            {
                // a damaged line can hold another id: the file's name says whose journal it is
                if (Workups.Find(f, s.Workup) == null && f.Workups.FirstOrDefault(w => s.File.Length > 0 && PathOf(store, w.Id) == s.File) is { } owner)
                    s.Workup = owner.Id;
                Land(f, s, created);
            }
        }, out problem)) return 0;
        foreach (var s in pending)
        {
            string path = s.File.Length > 0 ? s.File : PathOf(store, s.Workup);
            try { System.IO.File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A journal left behind would land its shots again; a newer line with none says they
                // are in (the file goes the next time it can)
                try { AppendAt(path, new RangeJournalState { Seq = s.Seq + 1, Workup = s.Workup, Name = s.Name, Load = s.Load }); }
                catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException or NotSupportedException) { problem ??= e; }
            }
        }
        return pending.Sum(Count);
    }

    /// <summary>Tidies the journal folder before the journals are landed. A journal whose bytes read
    /// but hold no whole line (power lost during a session's first tap) or that is past <see cref="MaxBytes"/> is moved
    /// aside as <c>.jsonl.bad</c>, so it is neither carried into every backup nor read again; a journal left with no shots
    /// is removed. <paramref name="except"/> (range mode's own workup) is left alone. Nothing here throws.</summary>
    public static void Sweep(SideStore store, string? except = null)
    {
        try
        {
            string dir = FolderOf(store);
            if (!Directory.Exists(dir)) return;
            string? mine = except != null ? PathOf(store, except) : null;
            foreach (var p in Directory.EnumerateFiles(dir, "*" + Extension).ToList())
            {
                if (!p.EndsWith(Extension, StringComparison.Ordinal) || mine != null && BrassLots.PathComparer.Equals(p, mine)) continue;
                try
                {
                    bool torn;
                    RangeJournalState? s = null;
                    if (new FileInfo(p).Length > MaxBytes) torn = true;
                    else { s = Parse(BoundedFile.ReadAllBytes(p, MaxBytes)); torn = s == null; }
                    if (torn) { System.IO.File.Move(p, p + ".bad", overwrite: true); Trouble.Log("range journal moved aside", new InvalidDataException(Path.GetFileName(p))); }
                    else if (Count(s) == 0) System.IO.File.Delete(p);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes a workup's journal, once its shots are in workups.json.</summary>
    public static void Delete(SideStore store, string workupId)
    {
        string path = PathOf(store, workupId);
        if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
    }
}

/// <summary>Range journals that are in the data folder but could not be read (a permission, a lock held by
/// another program). They may hold shots, so they are reported and left alone.</summary>
public sealed class UnreadJournals
{
    readonly List<string> _paths = [];
    public IReadOnlyList<string> Paths => _paths;
    public Exception? First { get; private set; }
    public int Count => _paths.Count;
    internal void Add(string path, Exception e) { _paths.Add(path); First ??= e; }
    internal void Remove(string path)
    {
        _paths.RemoveAll(p => BrassLots.PathComparer.Equals(p, path));
        if (_paths.Count == 0) First = null;
    }
}
