using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Explorer.json. The pressure ceiling the user typed for each load on the Explorer sheet. A load is named
/// by its link (<see cref="LoadLink"/>), never in its own file; nothing is ever written into a .grtload. No result is kept:
/// the finder runs again from the load.</summary>
public sealed class ExplorerFile : SideDoc
{
    public List<LoadExplorer> Loads { get; set; } = [];
}

/// <summary>A load's explorer settings.</summary>
public sealed class LoadExplorer : SideRecord
{
    public LoadLink Load { get; set; } = new();
    /// <summary>The pressure ceiling the user typed, in bar; 0 for the cartridge's own maximum allowed pressure from the load
    /// (GMP's pMaxZul).</summary>
    public double Ceiling { get; set; }
    /// <summary>Goal seek's inputs; null when none was set.</summary>
    public ExplorerSeek? Seek { get; set; }
}

public static class Explorer
{
    public const string Name = "explorer";
    public const int Schema = 1;

    /// <summary>The highest ceiling kept, in bar (as the Spreads sheet's): a slip is held without overflowing anything.</summary>
    public const double MaxCeilingBar = Spreads.MaxCeilingBar;

    public static readonly SideKind<ExplorerFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<ExplorerFile> Open(SideStore store) => new(store, Kind);

    /// <summary>After every read: no nulls, every ceiling finite and in 0 … <see cref="MaxCeilingBar"/>, one record per load
    /// path (the last).</summary>
    public static void Tidy(ExplorerFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Ceiling = double.IsFinite(l.Ceiling) ? Math.Clamp(l.Ceiling, 0, MaxCeilingBar) : 0;
            if (l.Seek != null) ExplorerSeeks.Tidy(l.Seek);
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own (and of a record whose
    /// one part is broken, the parts that read).</summary>
    static ExplorerFile? Salvage(JsonElement root)
    {
        var f = new ExplorerFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static LoadExplorer? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadExplorer>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadExplorer();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "ceiling": l.Ceiling = p.Value.GetDouble(); break;
                    case "seek": l.Seek = ExplorerSeeks.Salvage(p.Value); break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return l;
    }

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadExplorer? LoadOf(ExplorerFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The record to change for a load (inside SideBook.Change), made when there is none; a copy of a load still at
    /// its old path gets its own record, a moved load's record is pointed at where it is now (as <see cref="Spreads.For(SpreadsFile, LoadLink, Func{int}?)"/>).</summary>
    public static LoadExplorer For(ExplorerFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadExplorer For(ExplorerFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new LoadExplorer { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadExplorer { Load = LoadLinks.Relinked(load, load.Path, id), Ceiling = l.Ceiling, Seek = ExplorerSeeks.Copy(l.Seek) };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }
}
