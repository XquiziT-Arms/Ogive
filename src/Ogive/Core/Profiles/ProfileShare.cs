using System.Security.Cryptography;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core.Profiles;

/// <summary>What can be copied from one profile to another.</summary>
public enum ShareKind { Load, Rifle, Lot, Checklist }

/// <summary>A thing to copy: a load (<see cref="Key"/> its path) or a record of a side file (<see cref="Key"/> its id).</summary>
public sealed record ShareItem(ShareKind Kind, string Key, string Title, string Detail);

/// <summary>What a copy did: how many were copied and how many were already there (a record of the same id, never written
/// over), and the undo of it.</summary>
public sealed record ShareResult(int Copied, int Skipped, ShareUndo Undo);

/// <summary>Copies chosen loads, rifles, powder and primer lots and checklists from one profile's
/// folder to another's. A copy only: the two never share a file, and nothing in the source changes. A load travels as a
/// bundle does (the <see cref="Bundles"/>: its range days, strings and other records come along, their links pointed
/// at the copy); a name taken in the other profile gets GMP's "name (1)". A rifle travels without the loads it was used
/// with, a lot without its stock item or the loads it was tagged in, a checklist without its runs: those links name the
/// other profile's files.</summary>
public static class ProfileShare
{
    public const int MaxLoads = 2000;

    /// <summary>The things a profile has that can be copied.</summary>
    public static IReadOnlyList<ShareItem> Items(string folder, string loadsFolder)
    {
        var items = new List<ShareItem>();
        try
        {
            if (Directory.Exists(loadsFolder))
                foreach (var f in Directory.EnumerateFiles(loadsFolder, "*", SearchOption.AllDirectories).Where(GrtLoadFile.IsLoadPath)
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(MaxLoads))
                {
                    string where = Path.GetRelativePath(loadsFolder, Path.GetDirectoryName(f) ?? loadsFolder);
                    items.Add(new(ShareKind.Load, f, Path.GetFileNameWithoutExtension(f), where == "." ? "" : where));
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("profile share", e); }
        var store = new SideStore(folder);
        if (store.PeekGood(Rifles.Kind) is { } rifles)
            items.AddRange(rifles.Rifles.Select(r => new ShareItem(ShareKind.Rifle, r.Id, r.Name, "")));
        if (store.PeekGood(LotsData.Kind) is { } lots)
            items.AddRange(lots.Lots.Select(l => new ShareItem(ShareKind.Lot, l.Id, l.Product, l.Number)));
        if (store.PeekGood(Store.Checklists.Kind) is { } lists)
            items.AddRange(lists.Lists.Select(l => new ShareItem(ShareKind.Checklist, l.Id, l.Name, "")));
        return items;
    }

    /// <summary>Copies <paramref name="items"/> from one profile's folder (and loads folder) to another's. Every side file of
    /// the target is kept as it was first, so the whole copy is one undo step. A failure part way puts the target back as
    /// it was and throws.</summary>
    public static ShareResult Copy(string fromFolder, string fromLoads, string toFolder, string toLoads, IReadOnlyCollection<ShareItem> items)
    {
        if (SameFolder(fromFolder, toFolder)) throw new ArgumentException("The same profile.");
        var undo = ShareUndo.Before(toFolder);
        var to = new SideStore(toFolder);
        var from = new SideStore(fromFolder);
        int copied = 0, skipped = 0;
        try
        {
            foreach (var item in items.Where(i => i.Kind == ShareKind.Load))
            {
                if (!Inside(fromLoads, item.Key) || !File.Exists(item.Key)) { skipped++; continue; }
                byte[] bytes = BoundedFile.ReadAllBytes(item.Key, LoadHistory.MaxLoadBytes);
                string ext = GrtLoadFile.ExtensionOf(item.Key);
                var doc = LoadHistory.OpenBytes(fromFolder, bytes, ext);
                if (doc == null) { skipped++; continue; }
                var content = OnlyTheLoads(Bundles.Gather(from, bytes, item.Key, LoadLinks.IdentityOf(doc, item.Key)));
                Directory.CreateDirectory(toLoads);
                string dest = Path.Combine(toLoads, Path.GetFileName(item.Key));
                if (Bundles.Taken(to, dest)) dest = Path.Combine(toLoads, Bundles.KeepBothName(to, toLoads, Path.GetFileName(item.Key)));
                Bundles.Import(to, content, dest);
                undo.Made(dest);
                copied++;
            }
            var ids = items.Where(i => i.Kind != ShareKind.Load).Select(i => (i.Kind, i.Key)).ToHashSet();
            bool Wanted(ShareKind k, string id) => ids.Contains((k, id));

            if (ids.Any(i => i.Kind == ShareKind.Rifle) && from.PeekGood(Rifles.Kind) is { } rifles)
                Merge(Rifles.Open(to), f =>
                {
                    foreach (var r in rifles.Rifles.Where(r => Wanted(ShareKind.Rifle, r.Id)))
                        if (f.Rifles.Any(x => x.Id == r.Id)) skipped++;
                        else { f.Rifles.Add(Clone(r)); copied++; }
                });
            if (ids.Any(i => i.Kind == ShareKind.Lot) && from.PeekGood(LotsData.Kind) is { } lots)
                Merge(LotsData.Open(to), f =>
                {
                    foreach (var l in lots.Lots.Where(l => Wanted(ShareKind.Lot, l.Id)))
                        if (f.Lots.Any(x => x.Id == l.Id)) skipped++;
                        else
                        {
                            var c = Clone(l);
                            c.Stock = "";   // a stock item of the other profile
                            f.Lots.Add(c);
                            copied++;
                        }
                    foreach (var check in f.Lots.SelectMany(l => l.Checks).Where(k => k.Against.Length > 0 && !f.Lots.Any(l => l.Id == k.Against)))
                        check.Against = "";   // its number is kept as it was
                });
            if (ids.Any(i => i.Kind == ShareKind.Checklist) && from.PeekGood(Store.Checklists.Kind) is { } lists)
                Merge(Store.Checklists.Open(to), f =>
                {
                    foreach (var l in lists.Lists.Where(l => Wanted(ShareKind.Checklist, l.Id)))
                        if (f.Lists.Any(x => x.Id == l.Id)) skipped++;
                        else { f.Lists.Add(Clone(l)); copied++; }
                });
        }
        catch (Exception)
        {
            undo.Run(out _);
            throw;
        }
        undo.Done();
        return new(copied, skipped, undo);
    }

    /// <summary>A bundle holds the bench's things too (equipment, hands-free settings, recipes, handguns, every checklist
    /// and suppressor); a copy between profiles takes only what is the load's own and what its records name, so nothing
    /// the user did not choose crosses over.</summary>
    internal static BundleContent OnlyTheLoads(BundleContent c)
    {
        var listIds = c.Checklists.Runs.Select(r => r.List).ToHashSet(StringComparer.Ordinal);
        var canIds = c.Suppressors.Loads.SelectMany(l => l.Strings.Select(t => t.Can).Concat(l.Groups.Select(t => t.Can))).ToHashSet(StringComparer.Ordinal);
        return new BundleContent
        {
            Load = c.Load, FileName = c.FileName, Made = c.Made, Brass = c.Brass, Plans = c.Plans, Days = c.Days, Strings = c.Strings,
            Spreads = c.Spreads, Explorer = c.Explorer, Waits = c.Waits, Groups = c.Groups,
            Handguns = new HandgunFile { Loads = c.Handguns.Loads },
            Cast = c.Cast, Equipment = new EquipmentFile(), Hands = null,
            Conditions = c.Conditions, Weather = c.Weather, Optics = c.Optics,
            Checklists = new ChecklistFile { Lists = c.Checklists.Lists.Where(l => listIds.Contains(l.Id)).ToList(), Runs = c.Checklists.Runs },
            Cases = c.Cases, Recipes = new BatchRecipesFile(),
            Suppressors = new SuppressorFile { Cans = c.Suppressors.Cans.Where(x => canIds.Contains(x.Id)).ToList(), Loads = c.Suppressors.Loads },
            Matches = c.Matches,
        };
    }

    static void Merge<T>(SideBook<T> book, Action<T> edit) where T : SideDoc, new()
    {
        if (book.ReadOnly) throw new IOException("A side file could not be read: " + book.File);
        if (!book.Change(edit, out var problem)) throw problem ?? new IOException("A side file could not be written: " + book.File);
    }

    static T Clone<T>(T record) where T : class =>
        System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(record, SideStore.Json), SideStore.Json)!;

    internal static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    static bool Inside(string folder, string path)
    {
        string f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(f, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The undo of one copy into a profile: its side files as they were, and the loads the copy wrote (deleted on
/// undo only while they are as the copy wrote them; a load changed since is kept).</summary>
public sealed class ShareUndo
{
    readonly string _folder;
    readonly Dictionary<string, byte[]?> _was = new(StringComparer.Ordinal);
    readonly List<(string Path, byte[] Hash)> _made = [];
    readonly List<string> _madePending = [];
    public bool Used { get; private set; }

    ShareUndo(string folder) => _folder = folder;

    internal static ShareUndo Before(string folder)
    {
        var u = new ShareUndo(folder);
        foreach (var file in SideFiles(folder)) u._was[file] = File.ReadAllBytes(file);
        return u;
    }

    /// <summary>The folder's side files and their .bak copies (a .bak the copy wrote would keep what was copied).</summary>
    static IEnumerable<string> SideFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json*").Where(p => Backups.IsSideName(SideName(Path.GetFileName(p)))).ToList()
            : [];

    static string SideName(string file) => file.EndsWith(".json.bak", StringComparison.Ordinal) ? file[..^4] : file.EndsWith(".json", StringComparison.Ordinal) ? file : "";

    internal void Made(string load) => _madePending.Add(load);

    internal void Done()
    {
        foreach (var p in _madePending.Where(File.Exists)) _made.Add((p, SHA256.HashData(File.ReadAllBytes(p))));
        _madePending.Clear();
        // a sheet open on a side file the copy wrote reads it again
        foreach (var file in SideFiles(_folder).Where(f => f.EndsWith(".json", StringComparison.Ordinal)))
            if (!_was.TryGetValue(file, out var before) || before == null || !File.ReadAllBytes(file).AsSpan().SequenceEqual(before))
                SideStore.Replaced(file);
    }

    /// <summary>The loads the copy wrote.</summary>
    public IReadOnlyList<string> Loads => _made.Select(m => m.Path).Concat(_madePending).ToList();

    /// <summary>Puts the target back as it was before the copy (once). Every side file put back is marked replaced, so a
    /// sheet open on it reads it again.</summary>
    public bool Run(out Exception? problem)
    {
        problem = null;
        if (Used) return false;
        Used = true;
        try
        {
            foreach (var file in SideFiles(_folder).Where(f => !_was.ContainsKey(f)))
            {
                File.Delete(file);
                SideStore.Replaced(file);
            }
            foreach (var (file, bytes) in _was)
            {
                if (bytes == null) continue;
                if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) continue;
                AtomicFile.WriteAllBytes(file, bytes);
                SideStore.Replaced(file);
            }
            foreach (var p in _madePending.Where(File.Exists)) File.Delete(p);
            foreach (var (p, hash) in _made)
                if (File.Exists(p) && SHA256.HashData(File.ReadAllBytes(p)).AsSpan().SequenceEqual(hash)) File.Delete(p);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = e;
            return false;
        }
    }
}
