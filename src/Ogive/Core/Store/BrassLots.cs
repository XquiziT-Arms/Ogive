using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>brass-lots.json. The user's lots of cases, and which load uses which lot. A load names its lot
/// here, never in its own file (<see cref="LoadLink"/>).</summary>
public sealed class BrassFile : SideDoc
{
    public List<BrassLot> Lots { get; set; } = [];
    public List<BrassUse> Uses { get; set; } = [];
}

/// <summary>A lot of cases bought together.</summary>
public sealed class BrassLot : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The headstamp or maker.</summary>
    public string Maker { get; set; } = "";
    public string Cartridge { get; set; } = "";
    /// <summary>How many cases were bought.</summary>
    public int Count { get; set; }
    /// <summary>The date bought, "yyyy-MM-dd" (as GMP stores a date), or text as typed when it is not a date.</summary>
    public string Bought { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<BrassEvent> Events { get; set; } = [];
    /// <summary>The date the lot was retired ("yyyy-MM-dd", or text as typed); null while in use. A
    /// retired lot keeps its log, its loads and its measurements.</summary>
    public string? Retired { get; set; }
    public string? RetiredNote { get; set; }
    /// <summary>The user's own retire rules, shown as reminders only; null when none.</summary>
    public BrassRules? Rules { get; set; }
}

/// <summary>A lot's retire rules, the user's own numbers. Ogive suggests none and blocks nothing: a
/// rule that is reached shows a reminder.</summary>
public sealed class BrassRules : SideRecord
{
    /// <summary>Retire after this many firings.</summary>
    public int? RetireFirings { get; set; }
    /// <summary>Anneal every this many firings.</summary>
    public int? AnnealEvery { get; set; }
    /// <summary>Trim when a measured case length reaches this, in metres.</summary>
    public double? TrimAtM { get; set; }
    /// <summary>Remind when the newest primer-pocket note says loose.</summary>
    public bool? RemindLoose { get; set; }
}

/// <summary>One dated entry in a lot's log.</summary>
public sealed class BrassEvent : SideRecord
{
    public const string Fired = "fired", Trimmed = "trimmed", Annealed = "annealed", Lost = "lost";
    /// <summary>A case length measured (<see cref="LengthM"/>), and a primer-pocket feel note
    /// (<see cref="Feel"/>).</summary>
    public const string Measured = "measured", Pocket = "pocket";
    /// <summary>The kinds the lot's log row offers.</summary>
    public static readonly IReadOnlyList<string> Kinds = [Fired, Trimmed, Annealed, Lost];
    /// <summary>Every kind this Ogive knows (a kind not in it, from a later Ogive, is kept as written).</summary>
    public static readonly IReadOnlyList<string> AllKinds = [Fired, Trimmed, Annealed, Lost, Measured, Pocket];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Fired;
    public string Date { get; set; } = "";
    /// <summary>A loss: how many cases were lost.</summary>
    public int? Cases { get; set; }
    /// <summary>A trim: the length trimmed to, in metres (GMP's base unit of length). A measurement: the length
    /// measured.</summary>
    public double? LengthM { get; set; }
    public string Note { get; set; } = "";
    /// <summary>A primer-pocket note's feel (<see cref="BrassLife.Feels"/>); null when not said.</summary>
    public string? Feel { get; set; }
    /// <summary>A firing added from a range day: that day's id in range-days.json (so it is added once).</summary>
    public string? Day { get; set; }
}

/// <summary>A load that uses a lot.</summary>
public sealed class BrassUse : SideRecord
{
    public string Lot { get; set; } = "";
    public LoadLink Load { get; set; } = new();
}

public static class BrassLots
{
    public const string Name = "brass-lots";
    public const int Schema = 1;
    /// <summary>The largest case count kept (a typo of many digits is held here).</summary>
    public const int MaxCount = 1_000_000;
    /// <summary>The extension of an exported lot.</summary>
    public const string Extension = ".ogivebrass";

    public static readonly SideKind<BrassFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<BrassFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>After every read: no nulls, every record an id (unique), counts held in range, a length that is a number.</summary>
    public static void Tidy(BrassFile f)
    {
        f.Lots = (f.Lots ?? []).Where(l => l != null).ToList();
        f.Uses = (f.Uses ?? []).Where(u => u != null).ToList();
        var ids = new HashSet<string>();
        foreach (var lot in f.Lots)
        {
            lot.Name ??= ""; lot.Maker ??= ""; lot.Cartridge ??= ""; lot.Bought ??= ""; lot.Notes ??= "";
            if (string.IsNullOrWhiteSpace(lot.Id) || !ids.Add(lot.Id)) { lot.Id = NewId(); ids.Add(lot.Id); }
            lot.Count = Math.Clamp(lot.Count, 0, MaxCount);
            lot.Events = (lot.Events ?? []).Where(e => e != null).ToList();
            var eventIds = new HashSet<string>();
            foreach (var e in lot.Events)
            {
                e.Kind ??= BrassEvent.Fired; e.Date ??= ""; e.Note ??= "";
                if (string.IsNullOrWhiteSpace(e.Id) || !eventIds.Add(e.Id)) { e.Id = NewId(); eventIds.Add(e.Id); }
                if (e.Cases is { } c) e.Cases = Math.Clamp(c, 0, MaxCount);
                if (e.LengthM is { } m && (!double.IsFinite(m) || m <= 0 || m > 1)) e.LengthM = null;
                if (string.IsNullOrWhiteSpace(e.Feel)) e.Feel = null;
                if (string.IsNullOrWhiteSpace(e.Day)) e.Day = null;
            }
            BrassLife.Tidy(lot);
        }
        foreach (var u in f.Uses)
        {
            u.Lot ??= "";
            u.Load ??= new();
            u.Load.Path ??= ""; u.Load.Caliber ??= ""; u.Load.Bullet ??= ""; u.Load.Powder ??= ""; u.Load.FileName ??= ""; u.Load.Fingerprint ??= "";
        }
        // a use whose lot is gone is dropped; one load, one lot
        f.Uses = f.Uses.Where(u => ids.Contains(u.Lot) && u.Load.Path.Length > 0)
            .GroupBy(u => u.Load.Path, PathComparer).Select(g => g.Last()).ToList();
    }

    public static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>A file that does not read as a whole: keeps every lot and use that reads on its own.</summary>
    static BrassFile? Salvage(JsonElement root)
    {
        var f = new BrassFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        foreach (var (name, list) in new[] { ("lots", f.Lots as System.Collections.IList), ("uses", f.Uses) })
        {
            if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in arr.EnumerateArray())
            {
                try
                {
                    object? one = name == "lots" ? SalvageLot(item) : item.Deserialize<BrassUse>(SideStore.Json);
                    if (one != null) list.Add(one);
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
            }
        }
        return f.Lots.Count > 0 ? f : null;
    }

    // a lot whose log has one bad entry keeps the lot and the entries that read
    static BrassLot? SalvageLot(JsonElement item)
    {
        try { return item.Deserialize<BrassLot>(SideStore.Json); }
        catch (JsonException) when (item.ValueKind == JsonValueKind.Object) { }
        var lot = new BrassLot();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": lot.Id = p.Value.GetString() ?? ""; break;
                    case "name": lot.Name = p.Value.GetString() ?? ""; break;
                    case "maker": lot.Maker = p.Value.GetString() ?? ""; break;
                    case "cartridge": lot.Cartridge = p.Value.GetString() ?? ""; break;
                    case "count": lot.Count = p.Value.GetInt32(); break;
                    case "bought": lot.Bought = p.Value.GetString() ?? ""; break;
                    case "notes": lot.Notes = p.Value.GetString() ?? ""; break;
                    case "retired": lot.Retired = p.Value.GetString(); break;
                    case "retiredNote": lot.RetiredNote = p.Value.GetString(); break;
                    case "rules": lot.Rules = p.Value.Deserialize<BrassRules>(SideStore.Json); break;
                    case "events" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var e in p.Value.EnumerateArray())
                            try { if (e.Deserialize<BrassEvent>(SideStore.Json) is { } ev) lot.Events.Add(ev); }
                            catch (JsonException) { }
                        break;
                }
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException) { }
        }
        return lot;
    }

    // ── what a lot shows ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>How many times the lot has been fired: the firings in its log.</summary>
    public static int Firings(BrassLot lot) => lot.Events.Count(e => e.Kind == BrassEvent.Fired);
    public static int Trims(BrassLot lot) => lot.Events.Count(e => e.Kind == BrassEvent.Trimmed);
    public static int Anneals(BrassLot lot) => lot.Events.Count(e => e.Kind == BrassEvent.Annealed);
    public static int CasesLost(BrassLot lot) => lot.Events.Where(e => e.Kind == BrassEvent.Lost).Sum(e => (long)(e.Cases ?? 0)) is var n && n > MaxCount ? MaxCount : (int)n;
    /// <summary>The cases left: the count bought less the cases lost, never below nothing.</summary>
    public static int CasesLeft(BrassLot lot) => Math.Max(0, lot.Count - CasesLost(lot));

    /// <summary>The log, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<BrassEvent> Log(BrassLot lot) =>
        lot.Events.Select((e, i) => (e, i)).OrderByDescending(x => EntryDates.Parse(x.e.Date) ?? DateTime.MinValue).ThenByDescending(x => x.i).Select(x => x.e).ToList();

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    public static BrassLot? Find(BrassFile f, string id) => f.Lots.FirstOrDefault(l => l.Id == id);

    /// <summary>The lot a load uses: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static BrassUse? UseOf(BrassFile f, LoadLink load)
    {
        var byPath = f.Uses.FirstOrDefault(u => PathComparer.Equals(u.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Uses.Where(u => LoadLinks.FingerprintOf(u.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The loads that use a lot.</summary>
    public static IReadOnlyList<BrassUse> UsesOf(BrassFile f, string lotId) => f.Uses.Where(u => u.Lot == lotId).ToList();

    /// <summary>Names the lot a load uses (one lot per load: an earlier choice is replaced).</summary>
    public static void Use(BrassFile f, string lotId, LoadLink load)
    {
        f.Uses.RemoveAll(u => PathComparer.Equals(u.Load.Path, load.Path));
        f.Uses.Add(new BrassUse { Lot = lotId, Load = load });
    }

    public static void StopUsing(BrassFile f, string path) => f.Uses.RemoveAll(u => PathComparer.Equals(u.Load.Path, path));

    /// <summary>Points a use at where its load is now (found again, or kept after its identity changed).</summary>
    public static void Relink(BrassFile f, string oldPath, string newPath, LoadIdentity id)
    {
        var use = f.Uses.FirstOrDefault(u => PathComparer.Equals(u.Load.Path, oldPath));
        if (use == null) return;
        f.Uses.RemoveAll(u => !ReferenceEquals(u, use) && PathComparer.Equals(u.Load.Path, newPath));
        use.Load = LoadLinks.Relinked(use.Load, newPath, id);
    }

    public static void Delete(BrassFile f, string lotId)
    {
        f.Lots.RemoveAll(l => l.Id == lotId);
        f.Uses.RemoveAll(u => u.Lot == lotId);
    }

    // ── one lot as a file ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One lot in the side file's own shape: a brass-lots file with that lot alone and no loads (a load's path
    /// means nothing on another computer).</summary>
    public static BrassFile Export(BrassFile f, string lotId)
    {
        var copy = SideStore.Copy(f);
        return new BrassFile { Schema = copy.Schema, Lots = copy.Lots.Where(l => l.Id == lotId).ToList() };
    }

    /// <summary>The lot in an exported file, with a new id (so importing twice gives two lots); null when the file does not
    /// read or does not hold exactly one lot.</summary>
    public static BrassLot? ImportOne(string path)
    {
        var f = SideStore.ReadOne(Kind, path);
        if (f is not { Lots.Count: 1 }) return null;
        var lot = f.Lots[0];
        lot.Id = NewId();
        return lot;
    }
}
