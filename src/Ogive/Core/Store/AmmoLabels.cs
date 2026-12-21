using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>ammo-labels.json. What the Paper sheet's ammo box labels print besides the load: the
/// label size chosen, whether a QR code goes on, and for each load the loading date, lot, rifle and note the user typed
/// and how many labels to print. A load is named by its link (<see cref="LoadLink"/>), never in its own file; nothing is
/// ever written into a .grtload.</summary>
public sealed class AmmoLabelFile : SideDoc
{
    /// <summary>The label size (<see cref="LabelFormats"/>' id); "" for the first one.</summary>
    public string Format { get; set; } = "";
    /// <summary>Each label carries a QR code of the load summary (plain text, never a link).</summary>
    public bool Qr { get; set; } = true;
    public List<LoadLabel> Loads { get; set; } = [];
}

/// <summary>A load's label texts, as typed.</summary>
public sealed class LoadLabel : SideRecord
{
    public LoadLink Load { get; set; } = new();
    /// <summary>When the rounds were loaded (yyyy-MM-dd, as Ogive keeps dates); "" for today.</summary>
    public string Date { get; set; } = "";
    public string Lot { get; set; } = "";
    public string Rifle { get; set; } = "";
    public string Note { get; set; } = "";
    public int Copies { get; set; } = 1;
}

public static class AmmoLabels
{
    public const string Name = "ammo-labels";
    public const int Schema = 1;
    /// <summary>At most this many labels of a load in one print, and this many characters in a typed text.</summary>
    public const int MaxCopies = 500, MaxText = 60;

    public static readonly SideKind<AmmoLabelFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<AmmoLabelFile> Open(SideStore store) => new(store, Kind);

    static string Cut(string? s)
    {
        s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        s = new string(s.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (s.Length <= MaxText) return s;
        int n = MaxText;
        if (char.IsHighSurrogate(s[n - 1])) n--;
        return s[..n];
    }

    /// <summary>A date as kept (yyyy-MM-dd) or "" when it is not one.</summary>
    public static string TidyDate(string? d) =>
        DateOnly.TryParseExact((d ?? "").Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var v)
            ? v.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>After every read: no nulls, a known label size, texts on one line and not too long, a copy count in range,
    /// one record per load path (the last).</summary>
    public static void Tidy(AmmoLabelFile f)
    {
        f.Format = LabelFormats.Find(f.Format)?.Id ?? "";
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Date = TidyDate(l.Date);
            l.Lot = Cut(l.Lot);
            l.Rifle = Cut(l.Rifle);
            l.Note = Cut(l.Note);
            l.Copies = Math.Clamp(l.Copies, 1, MaxCopies);
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps the settings and every load's record that reads on its own
    /// (and of a record whose one part is broken, the parts that read).</summary>
    static AmmoLabelFile? Salvage(JsonElement root)
    {
        var f = new AmmoLabelFile();
        bool any = false;
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("format", out var fm) && fm.ValueKind == JsonValueKind.String) { f.Format = fm.GetString() ?? ""; any = true; }
        if (root.TryGetProperty("qr", out var qr) && qr.ValueKind is JsonValueKind.True or JsonValueKind.False) { f.Qr = qr.GetBoolean(); any = true; }
        if (root.TryGetProperty("loads", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
                if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return any || f.Loads.Count > 0 ? f : null;
    }

    static LoadLabel? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadLabel>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadLabel();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "date": l.Date = p.Value.GetString() ?? ""; break;
                    case "lot": l.Lot = p.Value.GetString() ?? ""; break;
                    case "rifle": l.Rifle = p.Value.GetString() ?? ""; break;
                    case "note": l.Note = p.Value.GetString() ?? ""; break;
                    case "copies": l.Copies = p.Value.GetInt32(); break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return l;
    }

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadLabel? LoadOf(AmmoLabelFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The record to change for a load (inside SideBook.Change), a new one when there is none; a moved load's
    /// record is pointed at where it is now, a copy of a load still at its old path gets its own.</summary>
    public static LoadLabel For(AmmoLabelFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadLabel For(AmmoLabelFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = new LoadLabel { Load = LoadLinks.Relinked(load, load.Path, id) };
            f.Loads.Add(l);
        }
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadLabel { Load = LoadLinks.Relinked(load, load.Path, id), Date = l.Date, Lot = l.Lot, Rifle = l.Rifle, Note = l.Note, Copies = l.Copies };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    /// <summary>A typed text as the file keeps it.</summary>
    public static string Text(string? s) => Cut(s);
}
