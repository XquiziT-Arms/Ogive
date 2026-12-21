using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Lots.json. The user's powder and primer lots (a lot number for each jug or box, with its
/// dates, how much it held and the stock item it came from), each lot's kept checks against the model, and which
/// lot each measured string of a load was shot with. A string is named names one (its sheet's title, which
/// sheet of that title, its place on the sheet and its charge mass), as GMP's file gives no string an id of its own. A lot
/// is never written into a load: Ogive changes no load from a lot.</summary>
public sealed class LotsFile : SideDoc
{
    public List<Lot> Lots { get; set; } = [];
    public List<LoadLots> Loads { get; set; } = [];
}

/// <summary>One jug of powder or box of primers.</summary>
public sealed class Lot : SideRecord
{
    public const string Powder = "powder", Primer = "primer";
    public static readonly IReadOnlyList<string> Kinds = [Powder, Primer];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Powder;
    /// <summary>The powder or primer, as the user names it ("H4350", "CCI 200").</summary>
    public string Product { get; set; } = "";
    /// <summary>The maker's lot number, as printed on the jug or box.</summary>
    public string Number { get; set; } = "";
    /// <summary>The stock item it came from (an id of the same kind), or "".</summary>
    public string Stock { get; set; } = "";
    /// <summary>Dates as "yyyy-MM-dd" (as GMP stores a date); "" for none. A date that is not one is shown as it is.</summary>
    public string Bought { get; set; } = "";
    public string Opened { get; set; } = "";
    public string Finished { get; set; } = "";
    /// <summary>How much the jug or box held: kg for powder, a count for primers (0: not said).</summary>
    public double Amount { get; set; }
    public string Notes { get; set; } = "";
    public List<LotCheck> Checks { get; set; } = [];
}

/// <summary>A lot's reading kept by the user: the lot's strings in a load against the model on a day. Numbers are model
/// estimates in base units (m/s; the deviation in percent as Powder Calibration shows it); null where none was worked out.</summary>
public sealed class LotCheck : SideRecord
{
    public string Id { get; set; } = "";
    public string Date { get; set; } = "";
    /// <summary>The load's file name, as it was.</summary>
    public string Load { get; set; } = "";
    public int Strings { get; set; }
    public int Shots { get; set; }
    /// <summary>Measured less the model (GMP's Chrono vs Sim mean offset).</summary>
    public double? OffsetMs { get; set; }
    /// <summary>Powder Calibration's average velocity deviation, 1 − measured ÷ predicted, in percent.</summary>
    public double? DevPercent { get; set; }
    /// <summary>The lot it was checked against (an id), or "" for the model alone.</summary>
    public string Against { get; set; } = "";
    /// <summary>That lot's number as it was, so a deleted lot still reads.</summary>
    public string AgainstNumber { get; set; } = "";
    /// <summary>This lot's offset less the other lot's, in m/s.</summary>
    public double? DiffMs { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>The lots a load's strings were shot with.</summary>
public sealed class LoadLots : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<StringLot> Strings { get; set; } = [];
}

/// <summary>One string's lots: a powder lot's id and a primer lot's id ("" for none).</summary>
public sealed class StringLot : SideRecord
{
    public string Sheet { get; set; } = "";
    public int TitleIndex { get; set; }
    public int Charge { get; set; }
    public double MassKg { get; set; }
    public string Powder { get; set; } = "";
    public string Primer { get; set; } = "";
}

public static class LotsData
{
    public const string Name = "lots";
    public const int Schema = 1;
    /// <summary>The most strings kept for one load, and the highest place on a sheet (as the picks).</summary>
    public const int MaxStrings = StringDays.MaxStrings, MaxCharge = StringDays.MaxCharge;
    /// <summary>The most checks kept for one lot (the newest), and the most primers or shots counted.</summary>
    public const int MaxChecks = 2000, MaxCount = 10_000_000;
    /// <summary>The most powder a jug holds, kg (a typo of many digits is held here).</summary>
    public const double MaxKg = 10_000;
    /// <summary>An offset or difference past this (m/s) is no reading; a deviation past this (%) neither.</summary>
    public const double MaxOffsetMs = 2000, MaxDevPercent = 1000;

    public static readonly SideKind<LotsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<LotsFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>After every read: no nulls, every lot and check an id (unique), a kind Ogive knows, amounts held in range,
    /// readings that are numbers in range (else none), the newest <see cref="MaxChecks"/> checks; a string's lot that is
    /// gone or of the other kind is cleared, a string with neither lot or outside the places a string can have is dropped,
    /// one record per string (the last) and per load path (the last).</summary>
    public static void Tidy(LotsFile f)
    {
        f.Lots = (f.Lots ?? []).Where(l => l != null).ToList();
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        var ids = new HashSet<string>();
        foreach (var lot in f.Lots)
        {
            lot.Product ??= ""; lot.Number ??= ""; lot.Stock ??= ""; lot.Bought ??= ""; lot.Opened ??= ""; lot.Finished ??= ""; lot.Notes ??= "";
            if (!Lot.Kinds.Contains(lot.Kind ?? "")) lot.Kind = Lot.Powder;
            if (string.IsNullOrWhiteSpace(lot.Id) || !ids.Add(lot.Id)) { lot.Id = NewId(); ids.Add(lot.Id); }
            double max = lot.Kind == Lot.Powder ? MaxKg : MaxCount;
            lot.Amount = double.IsFinite(lot.Amount) ? Math.Clamp(lot.Amount, 0, max) : 0;
            if (lot.Kind == Lot.Primer) lot.Amount = Math.Round(lot.Amount);
            lot.Checks = (lot.Checks ?? []).Where(c => c != null).TakeLast(MaxChecks).ToList();
            var checkIds = new HashSet<string>();
            foreach (var c in lot.Checks)
            {
                c.Date ??= ""; c.Load ??= ""; c.Against ??= ""; c.AgainstNumber ??= ""; c.Note ??= "";
                if (string.IsNullOrWhiteSpace(c.Id) || !checkIds.Add(c.Id)) { c.Id = NewId(); checkIds.Add(c.Id); }
                c.Strings = Math.Clamp(c.Strings, 0, MaxCount);
                c.Shots = Math.Clamp(c.Shots, 0, MaxCount);
                c.OffsetMs = Within(c.OffsetMs, MaxOffsetMs);
                c.DiffMs = Within(c.DiffMs, MaxOffsetMs);
                c.DevPercent = Within(c.DevPercent, MaxDevPercent);
            }
        }
        var kindOf = f.Lots.ToDictionary(l => l.Id, l => l.Kind);
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Strings = (l.Strings ?? []).Where(s => s != null).ToList();
            foreach (var s in l.Strings)
            {
                s.Sheet ??= "";
                s.Powder = kindOf.GetValueOrDefault(s.Powder ?? "") == Lot.Powder ? s.Powder! : "";
                s.Primer = kindOf.GetValueOrDefault(s.Primer ?? "") == Lot.Primer ? s.Primer! : "";
            }
            l.Strings = l.Strings.Where(s => (s.Powder.Length > 0 || s.Primer.Length > 0) && InRange(s))
                .GroupBy(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Select(g => g.Last()).TakeLast(MaxStrings).ToList();
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0 && l.Strings.Count > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static double? Within(double? v, double max) => v is { } x && double.IsFinite(x) && Math.Abs(x) <= max ? x : null;

    static bool InRange(StringLot s) =>
        s.Charge is >= 0 and <= MaxCharge && s.TitleIndex is >= 0 and <= MaxCharge
        && double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg;

    /// <summary>A file that does not read as a whole: keeps every lot and load record that reads on its own, and of one
    /// whose one part is broken, the parts (and the checks and strings) that read.</summary>
    static LotsFile? Salvage(JsonElement root)
    {
        var f = new LotsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("lots", out var lots) && lots.ValueKind == JsonValueKind.Array)
            foreach (var item in lots.EnumerateArray())
                if (SalvageLot(item) is { } one) f.Lots.Add(one);
        if (root.TryGetProperty("loads", out var loads) && loads.ValueKind == JsonValueKind.Array)
            foreach (var item in loads.EnumerateArray())
                if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Lots.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static Lot? SalvageLot(JsonElement item)
    {
        try { return item.Deserialize<Lot>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var lot = new Lot();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": lot.Id = p.Value.GetString() ?? ""; break;
                    case "kind": lot.Kind = p.Value.GetString() ?? ""; break;
                    case "product": lot.Product = p.Value.GetString() ?? ""; break;
                    case "number": lot.Number = p.Value.GetString() ?? ""; break;
                    case "stock": lot.Stock = p.Value.GetString() ?? ""; break;
                    case "bought": lot.Bought = p.Value.GetString() ?? ""; break;
                    case "opened": lot.Opened = p.Value.GetString() ?? ""; break;
                    case "finished": lot.Finished = p.Value.GetString() ?? ""; break;
                    case "amount": lot.Amount = p.Value.GetDouble(); break;
                    case "notes": lot.Notes = p.Value.GetString() ?? ""; break;
                    case "checks" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var c in p.Value.EnumerateArray())
                            try { if (c.Deserialize<LotCheck>(SideStore.Json) is { } check) lot.Checks.Add(check); }
                            catch (Exception e) when (Broken(e)) { }
                        break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return lot;
    }

    static LoadLots? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadLots>(SideStore.Json); }
        catch (Exception e) when (Broken(e)) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadLots();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                if (p.Name == "load") l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new();
                else if (p.Name == "strings" && p.Value.ValueKind == JsonValueKind.Array)
                    foreach (var one in p.Value.EnumerateArray())
                    {
                        try { if (one.Deserialize<StringLot>(SideStore.Json) is { } s) l.Strings.Add(s); }
                        catch (Exception e) when (Broken(e)) { }
                    }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return l;
    }

    // ── what a lot shows ─────────────────────────────────────────────────────────────────────────────────────

    public static Lot? Find(LotsFile f, string id) => id.Length == 0 ? null : f.Lots.FirstOrDefault(l => l.Id == id);

    /// <summary>The lot's name as the sheet shows it: its product and lot number, whichever are there.</summary>
    public static string Title(Lot lot, string unnamed) =>
        string.Join(" · ", new[] { lot.Product.Trim(), lot.Number.Trim() }.Where(x => x.Length > 0)) is { Length: > 0 } t ? t : unnamed;

    /// <summary>Two lots are of one product: the same kind and the same product name, case and spaces round it aside.</summary>
    public static bool SameProduct(Lot a, Lot b) =>
        a.Kind == b.Kind && string.Equals(a.Product.Trim(), b.Product.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The checks, oldest first (by date, then as kept).</summary>
    public static IReadOnlyList<LotCheck> History(Lot lot) =>
        lot.Checks.Select((c, i) => (c, i)).OrderBy(x => EntryDates.Parse(x.c.Date) ?? DateTime.MaxValue).ThenBy(x => x.i).Select(x => x.c).ToList();

    /// <summary>A kept check was of this load: its file name is the load's (as a check keeps only the name, trimmed and
    /// without case). Only such a check is compared with the load's strings or carried in its bundle.</summary>
    public static bool SameLoad(LotCheck check, LoadLink load) =>
        load.FileName.Trim().Length > 0 && string.Equals(check.Load.Trim(), load.FileName.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>A load's record: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadLots? LoadOf(LotsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    static bool Same(StringLot s, string sheet, int titleIndex, int charge, double massKg) =>
        s.Sheet == sheet && s.TitleIndex == titleIndex && s.Charge == charge && s.MassKg == massKg;

    /// <summary>The lot of a kind a string was shot with ("" when none was said).</summary>
    public static string LotOf(LotsFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string kind) =>
        LoadOf(f, load)?.Strings.LastOrDefault(s => Same(s, sheet, titleIndex, charge, massKg)) is { } s ? kind == Lot.Primer ? s.Primer : s.Powder : "";

    /// <summary>The lot a measured string was shot with ("" when none).</summary>
    public static string LotOf(LotsFile f, LoadLink load, MeasuredString s, string kind) =>
        LotOf(f, load, s.Sheet, s.TitleIndex, s.Charge, s.MassKg, kind);

    /// <summary>The load's measured strings shot with a lot.</summary>
    public static IReadOnlyList<MeasuredString> StringsOf(LotsFile f, LoadLink load, IReadOnlyList<MeasuredString> strings, Lot lot) =>
        strings.Where(s => LotOf(f, load, s, lot.Kind) == lot.Id).ToList();

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>A lot taken away: the strings shot with it no longer name it. Other lots' checks against it keep its
    /// number, as kept.</summary>
    public static void Delete(LotsFile f, string id)
    {
        f.Lots.RemoveAll(l => l.Id == id);
        foreach (var l in f.Loads)
            foreach (var s in l.Strings)
            {
                if (s.Powder == id) s.Powder = "";
                if (s.Primer == id) s.Primer = "";
            }
        foreach (var l in f.Loads) l.Strings.RemoveAll(s => s.Powder.Length == 0 && s.Primer.Length == 0);
        f.Loads.RemoveAll(l => l.Strings.Count == 0);
    }

    /// <summary>Says which lot of a kind a string was shot with ("" takes it away). The load's record is found by path,
    /// else by identity; a copy of a load still at its old path gets a record of its own that starts with the same lots
    /// (as the picks). A string's record keeps any field a later Ogive wrote, and goes when it names no lot.</summary>
    public static void Tag(LotsFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string kind, string lotId) =>
        Tag(f, load, sheet, titleIndex, charge, massKg, kind, lotId, File.Exists);

    internal static void Tag(LotsFile f, LoadLink load, string sheet, int titleIndex, int charge, double massKg, string kind, string lotId,
        Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new LoadLots { Load = LoadLinks.Relinked(load, load.Path, id) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadLots
            {
                Load = LoadLinks.Relinked(load, load.Path, id),
                Strings = l.Strings.Select(s => new StringLot
                {
                    Sheet = s.Sheet, TitleIndex = s.TitleIndex, Charge = s.Charge, MassKg = s.MassKg, Powder = s.Powder, Primer = s.Primer,
                    Extra = s.Extra == null ? null : new(s.Extra),
                }).ToList(),
            };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        sheet ??= "";
        lotId ??= "";
        var mine = l.Strings.Where(s => Same(s, sheet, titleIndex, charge, massKg)).ToList();
        StringLot kept;
        if (mine.Count == 0)
        {
            if (lotId.Length == 0) return;
            l.Strings.Add(kept = new StringLot { Sheet = sheet, TitleIndex = titleIndex, Charge = charge, MassKg = massKg });
        }
        else
        {
            kept = mine[^1];
            l.Strings.RemoveAll(s => s != kept && Same(s, sheet, titleIndex, charge, massKg));
        }
        if (kind == Lot.Primer) kept.Primer = lotId; else kept.Powder = lotId;
        if (kept.Powder.Length == 0 && kept.Primer.Length == 0) l.Strings.Remove(kept);
        if (l.Strings.Count == 0) f.Loads.Remove(l);
    }
}
