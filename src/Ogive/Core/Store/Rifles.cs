using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Rifles.json. The user's rifles, each with its barrels (length, twist, throat, a round count and a
/// dated log), and which barrel a load is shot in. A load names its barrel here, never in its own file
/// (<see cref="LoadLink"/>).</summary>
public sealed class RifleFile : SideDoc
{
    public List<Rifle> Rifles { get; set; } = [];
    public List<BarrelUse> Uses { get; set; } = [];
}

/// <summary>A barrel offered to the sheets that run a load copy (Batch, Manual check): its title (rifle, barrel) and the
/// inputs it sets on the copy, length and twist, each only when the barrel log has it. Id "" is the load's own barrel.</summary>
public sealed record BarrelSetup(string Id, string Title, double? LengthM, double? TwistM)
{
    public override string ToString() => Title;
}

/// <summary>A rifle: its name and notes, and the barrels it has had.</summary>
public sealed class Rifle : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<Barrel> Barrels { get; set; } = [];
}

/// <summary>A barrel. Lengths in metres (GMP's base unit of length); the twist is the length of one full turn, as GMP's
/// own twist input (gun/twistlen) is.</summary>
public sealed class Barrel : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The maker or a name ("Krieger 26 in").</summary>
    public string Name { get; set; } = "";
    public double? LengthM { get; set; }
    /// <summary>The length of one full turn of the rifling.</summary>
    public double? TwistM { get; set; }
    /// <summary>The throat (freebore) length as cut by the reamer.</summary>
    public double? ThroatM { get; set; }
    /// <summary>The date fitted, "yyyy-MM-dd" (as GMP stores a date), or "" when not known.</summary>
    public string Fitted { get; set; } = "";
    /// <summary>Rounds fired through the barrel before its log starts (a used barrel).</summary>
    public int RoundsBefore { get; set; }
    public string Notes { get; set; } = "";
    public List<BarrelEvent> Events { get; set; } = [];
}

/// <summary>One dated entry in a barrel's log.</summary>
public sealed class BarrelEvent : SideRecord
{
    public const string Fired = "fired", Cleaned = "cleaned", Lands = "lands";
    public static readonly IReadOnlyList<string> Kinds = [Fired, Cleaned, Lands];

    public string Id { get; set; } = "";
    public string Kind { get; set; } = Fired;
    public string Date { get; set; } = "";
    /// <summary>A firing: how many rounds.</summary>
    public int? Rounds { get; set; }
    /// <summary>A lands check: the measured distance to the lands, in metres (the length the user measures to, the
    /// same way each time: base to ogive, or overall length, touching the lands).</summary>
    public double? LengthM { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>A load shot in a barrel.</summary>
public sealed class BarrelUse : SideRecord
{
    public string Barrel { get; set; } = "";
    public LoadLink Load { get; set; } = new();
}

public static class Rifles
{
    public const string Name = "rifles";
    public const int Schema = 1;
    /// <summary>The largest round count kept (a typo of many digits is held here).</summary>
    public const int MaxRounds = 1_000_000;
    /// <summary>The longest length kept: a barrel, twist, throat or lands distance of more than this (m) is a typo.</summary>
    public const double MaxLengthM = 5;

    public static readonly SideKind<RifleFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<RifleFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool LengthOk(double m) => double.IsFinite(m) && m > 0 && m <= MaxLengthM;

    static double? Keep(double? v) => v is { } x && LengthOk(x) ? x : null;

    /// <summary>After every read: no nulls, every record an id (unique), counts held in range, lengths that are numbers.</summary>
    public static void Tidy(RifleFile f)
    {
        f.Rifles = (f.Rifles ?? []).Where(r => r != null).ToList();
        f.Uses = (f.Uses ?? []).Where(u => u != null).ToList();
        var rifleIds = new HashSet<string>();
        var barrelIds = new HashSet<string>();
        foreach (var r in f.Rifles)
        {
            r.Name ??= ""; r.Notes ??= "";
            if (string.IsNullOrWhiteSpace(r.Id) || !rifleIds.Add(r.Id)) { r.Id = NewId(); rifleIds.Add(r.Id); }
            r.Barrels = (r.Barrels ?? []).Where(b => b != null).ToList();
            foreach (var b in r.Barrels)
            {
                b.Name ??= ""; b.Fitted ??= ""; b.Notes ??= "";
                // a barrel id is unique across rifles: a load's use names the barrel alone
                if (string.IsNullOrWhiteSpace(b.Id) || !barrelIds.Add(b.Id)) { b.Id = NewId(); barrelIds.Add(b.Id); }
                (b.LengthM, b.TwistM, b.ThroatM) = (Keep(b.LengthM), Keep(b.TwistM), Keep(b.ThroatM));
                b.RoundsBefore = Math.Clamp(b.RoundsBefore, 0, MaxRounds);
                b.Events = (b.Events ?? []).Where(e => e != null).ToList();
                var eventIds = new HashSet<string>();
                foreach (var e in b.Events)
                {
                    e.Kind ??= BarrelEvent.Fired; e.Date ??= ""; e.Note ??= "";
                    if (string.IsNullOrWhiteSpace(e.Id) || !eventIds.Add(e.Id)) { e.Id = NewId(); eventIds.Add(e.Id); }
                    if (e.Rounds is { } n) e.Rounds = Math.Clamp(n, 0, MaxRounds);
                    e.LengthM = Keep(e.LengthM);
                }
            }
        }
        foreach (var u in f.Uses)
        {
            u.Barrel ??= "";
            u.Load ??= new();
            u.Load.Path ??= ""; u.Load.Caliber ??= ""; u.Load.Bullet ??= ""; u.Load.Powder ??= ""; u.Load.FileName ??= ""; u.Load.Fingerprint ??= "";
        }
        // a use whose barrel is gone is dropped; one load, one barrel
        f.Uses = f.Uses.Where(u => barrelIds.Contains(u.Barrel) && u.Load.Path.Length > 0)
            .GroupBy(u => u.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every rifle (and in it every barrel and log entry) and every
    /// use that reads on its own.</summary>
    static RifleFile? Salvage(JsonElement root)
    {
        var f = new RifleFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("rifles", out var rifles) && rifles.ValueKind == JsonValueKind.Array)
            foreach (var item in rifles.EnumerateArray())
                if (SalvageRifle(item) is { } r) f.Rifles.Add(r);
        if (root.TryGetProperty("uses", out var uses) && uses.ValueKind == JsonValueKind.Array)
            foreach (var item in uses.EnumerateArray())
                try { if (item.Deserialize<BarrelUse>(SideStore.Json) is { } u) f.Uses.Add(u); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        return f.Rifles.Count > 0 ? f : null;
    }

    static Rifle? SalvageRifle(JsonElement item)
    {
        try { return item.Deserialize<Rifle>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var r = new Rifle();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": r.Id = p.Value.GetString() ?? ""; break;
                    case "name": r.Name = p.Value.GetString() ?? ""; break;
                    case "notes": r.Notes = p.Value.GetString() ?? ""; break;
                    case "barrels" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var b in p.Value.EnumerateArray())
                            if (SalvageBarrel(b) is { } barrel) r.Barrels.Add(barrel);
                        break;
                }
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { }
        }
        return r;
    }

    // a barrel whose log has one bad entry keeps the barrel and the entries that read
    static Barrel? SalvageBarrel(JsonElement item)
    {
        try { return item.Deserialize<Barrel>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var b = new Barrel();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": b.Id = p.Value.GetString() ?? ""; break;
                    case "name": b.Name = p.Value.GetString() ?? ""; break;
                    case "lengthM": b.LengthM = p.Value.GetDouble(); break;
                    case "twistM": b.TwistM = p.Value.GetDouble(); break;
                    case "throatM": b.ThroatM = p.Value.GetDouble(); break;
                    case "fitted": b.Fitted = p.Value.GetString() ?? ""; break;
                    case "roundsBefore": b.RoundsBefore = p.Value.GetInt32(); break;
                    case "notes": b.Notes = p.Value.GetString() ?? ""; break;
                    case "events" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var e in p.Value.EnumerateArray())
                            try { if (e.Deserialize<BarrelEvent>(SideStore.Json) is { } ev) b.Events.Add(ev); }
                            catch (Exception x) when (x is JsonException or InvalidOperationException or FormatException) { }
                        break;
                }
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { }
        }
        return b;
    }

    // ── what a barrel shows ──────────────────────────────────────────────────────────────────────────────────

    static DateTime DateOf(BarrelEvent e) => EntryDates.Parse(e.Date) ?? DateTime.MinValue;

    /// <summary>The rounds fired through the barrel: the rounds before its log, and every firing in it. Held at
    /// <see cref="MaxRounds"/>.</summary>
    public static int Rounds(Barrel b) => Held(b.RoundsBefore + b.Events.Where(e => e.Kind == BarrelEvent.Fired).Sum(e => (long)(e.Rounds ?? 0)));

    /// <summary>The rounds fired by the end of a day (yyyy-MM-dd): the rounds before the log, and the firings dated that
    /// day or before. An entry whose date does not read counts as before every day.</summary>
    public static int RoundsAt(Barrel b, DateTime day) =>
        Held(b.RoundsBefore + b.Events.Where(e => e.Kind == BarrelEvent.Fired && DateOf(e) <= day.Date).Sum(e => (long)(e.Rounds ?? 0)));

    static int Held(long n) => n > MaxRounds ? MaxRounds : n < 0 ? 0 : (int)n;

    public static int Cleanings(Barrel b) => b.Events.Count(e => e.Kind == BarrelEvent.Cleaned);

    /// <summary>The newest cleaning, or null.</summary>
    public static BarrelEvent? LastCleaning(Barrel b) => LastCleaningAt(b)?.e;

    static (BarrelEvent e, int i)? LastCleaningAt(Barrel b) =>
        b.Events.Select((e, i) => (e, i)).Where(x => x.e.Kind == BarrelEvent.Cleaned).OrderBy(x => DateOf(x.e)).ThenBy(x => x.i)
            .Select(x => ((BarrelEvent e, int i)?)x).LastOrDefault();

    /// <summary>The rounds fired after the newest cleaning, in the order <see cref="Log"/> shows: firings dated after its
    /// day, and firings on its day entered after it (fouling shots logged after a cleaning count); null
    /// when it was never cleaned.</summary>
    public static int? RoundsSinceCleaning(Barrel b)
    {
        if (LastCleaningAt(b) is not { } last) return null;
        var (c, ci) = last;
        var day = DateOf(c);
        return Held(b.Events.Select((e, i) => (e, i))
            .Where(x => x.e.Kind == BarrelEvent.Fired && (DateOf(x.e) > day || DateOf(x.e) == day && x.i > ci))
            .Sum(x => (long)(x.e.Rounds ?? 0)));
    }

    /// <summary>The log, newest first (by date, then as entered).</summary>
    public static IReadOnlyList<BarrelEvent> Log(Barrel b) =>
        b.Events.Select((e, i) => (e, i)).OrderByDescending(x => DateOf(x.e)).ThenByDescending(x => x.i).Select(x => x.e).ToList();

    /// <summary>A lands check on the round count: when, the rounds by the end of that day, and the distance (m).</summary>
    public sealed record LandsPoint(string Date, int Rounds, double LengthM);

    /// <summary>The lands checks, oldest first, each at the rounds fired by the end of its day.</summary>
    public static IReadOnlyList<LandsPoint> LandsLog(Barrel b) =>
        b.Events.Select((e, i) => (e, i)).Where(x => x.e.Kind == BarrelEvent.Lands && x.e.LengthM is { } m && LengthOk(m))
            .OrderBy(x => DateOf(x.e)).ThenBy(x => x.i)
            .Select(x => new LandsPoint(x.e.Date, RoundsAt(b, DateOf(x.e)), x.e.LengthM!.Value)).ToList();

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    public static Rifle? Find(RifleFile f, string id) => f.Rifles.FirstOrDefault(r => r.Id == id);

    public static Barrel? FindBarrel(RifleFile f, string id) => f.Rifles.SelectMany(r => r.Barrels).FirstOrDefault(b => b.Id == id);

    /// <summary>The rifle a barrel is in.</summary>
    public static Rifle? RifleOf(RifleFile f, string barrelId) => f.Rifles.FirstOrDefault(r => r.Barrels.Any(b => b.Id == barrelId));

    /// <summary>The barrel a load is shot in: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static BarrelUse? UseOf(RifleFile f, LoadLink load)
    {
        var byPath = f.Uses.FirstOrDefault(u => BrassLots.PathComparer.Equals(u.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Uses.Where(u => LoadLinks.FingerprintOf(u.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The loads shot in a barrel.</summary>
    public static IReadOnlyList<BarrelUse> UsesOf(RifleFile f, string barrelId) => f.Uses.Where(u => u.Barrel == barrelId).ToList();

    /// <summary>Names the barrel a load is shot in (one barrel per load: an earlier choice is replaced).</summary>
    public static void Use(RifleFile f, string barrelId, LoadLink load)
    {
        f.Uses.RemoveAll(u => BrassLots.PathComparer.Equals(u.Load.Path, load.Path));
        f.Uses.Add(new BarrelUse { Barrel = barrelId, Load = load });
    }

    public static void StopUsing(RifleFile f, string path) => f.Uses.RemoveAll(u => BrassLots.PathComparer.Equals(u.Load.Path, path));

    /// <summary>Points a use at where its load is now (found again, or kept after its identity changed).</summary>
    public static void Relink(RifleFile f, string oldPath, string newPath, LoadIdentity id)
    {
        var use = f.Uses.FirstOrDefault(u => BrassLots.PathComparer.Equals(u.Load.Path, oldPath));
        if (use == null) return;
        f.Uses.RemoveAll(u => !ReferenceEquals(u, use) && BrassLots.PathComparer.Equals(u.Load.Path, newPath));
        use.Load = LoadLinks.Relinked(use.Load, newPath, id);
    }

    public static void Delete(RifleFile f, string rifleId)
    {
        var barrels = Find(f, rifleId)?.Barrels.Select(b => b.Id).ToHashSet() ?? [];
        f.Rifles.RemoveAll(r => r.Id == rifleId);
        f.Uses.RemoveAll(u => barrels.Contains(u.Barrel));
    }

    public static void DeleteBarrel(RifleFile f, string barrelId)
    {
        foreach (var r in f.Rifles) r.Barrels.RemoveAll(b => b.Id == barrelId);
        f.Uses.RemoveAll(u => u.Barrel == barrelId);
    }
}
