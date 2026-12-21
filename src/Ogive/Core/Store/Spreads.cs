using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Spreads.json. The spreads the user entered for each load on the Spreads sheet, with the sample count,
/// the seed and the range day the powder temperature is centred on. A load is named by its link (<see cref="LoadLink"/>),
/// never in its own file. No result is kept: the seed gives the same one again.</summary>
public sealed class SpreadsFile : SideDoc
{
    public List<LoadSpreads> Loads { get; set; } = [];
}

/// <summary>One input's spread as kept: on or off, and its SD in GMP's base unit of the input (kg, m³, kg, m, °C).</summary>
public sealed class SpreadInput : SideRecord
{
    public bool On { get; set; }
    public double Sd { get; set; }
}

/// <summary>A load's spreads.</summary>
public sealed class LoadSpreads : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public SpreadInput Charge { get; set; } = new();
    public SpreadInput CaseVolume { get; set; } = new();
    public SpreadInput BulletWeight { get; set; } = new();
    public SpreadInput Seating { get; set; } = new();
    public SpreadInput Temperature { get; set; } = new();
    public int Samples { get; set; } = MonteCarlo.DefaultSamples;
    public int Seed { get; set; } = 1;
    /// <summary>The id of the range day whose powder temperature the spread is centred on; "" for the load's own.</summary>
    public string Day { get; set; } = "";
    /// <summary>The pressure ceiling the user typed for the distribution, in bar; 0 for the cartridge's
    /// own pressure limit from the load (GMP's pMaxZul), or none when the load has none.</summary>
    public double Ceiling { get; set; }
}

public static class Spreads
{
    public const string Name = "spreads";
    public const int Schema = 1;

    /// <summary>The highest pressure ceiling kept, in bar: far past any cartridge, so a slip is held without overflowing.</summary>
    public const double MaxCeilingBar = 100_000;

    /// <summary>The largest SD kept for each input, in its base unit: far past anything a load could take (10 g of charge or
    /// bullet, 10 cm³ of case, 10 mm of seating depth, 50 °C), so a typing slip is held without overflowing anything.</summary>
    public static double MaxSd(McInput input) => input switch
    {
        McInput.Charge or McInput.BulletWeight => 0.01,
        McInput.CaseVolume => 10e-6,
        McInput.Seating => 0.01,
        _ => 50,
    };

    public static readonly SideKind<SpreadsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<SpreadsFile> Open(SideStore store) => new(store, Kind);

    /// <summary>A load's spreads as the core takes them.</summary>
    public static McSpreads ToCore(LoadSpreads s) => new(Of(s.Charge), Of(s.CaseVolume), Of(s.BulletWeight), Of(s.Seating), Of(s.Temperature));

    static McSpread Of(SpreadInput i) => new(i.On, i.Sd);

    public static SpreadInput Input(LoadSpreads s, McInput input) => input switch
    {
        McInput.Charge => s.Charge,
        McInput.CaseVolume => s.CaseVolume,
        McInput.BulletWeight => s.BulletWeight,
        McInput.Seating => s.Seating,
        _ => s.Temperature,
    };

    /// <summary>After every read: no nulls, every SD finite and in range (never below 0), the sample count in 100–10,000,
    /// the seed in range, one record per load path (the last).</summary>
    public static void Tidy(SpreadsFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
            l.Charge = TidyInput(l.Charge, McInput.Charge);
            l.CaseVolume = TidyInput(l.CaseVolume, McInput.CaseVolume);
            l.BulletWeight = TidyInput(l.BulletWeight, McInput.BulletWeight);
            l.Seating = TidyInput(l.Seating, McInput.Seating);
            l.Temperature = TidyInput(l.Temperature, McInput.Temperature);
            l.Samples = MonteCarlo.ClampSamples(l.Samples);
            l.Seed = RangePlans.TidySeed(l.Seed);
            l.Day ??= "";
            l.Ceiling = double.IsFinite(l.Ceiling) ? Math.Clamp(l.Ceiling, 0, MaxCeilingBar) : 0;
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
    }

    static SpreadInput TidyInput(SpreadInput? i, McInput input)
    {
        i ??= new();
        i.Sd = double.IsFinite(i.Sd) ? Math.Clamp(i.Sd, 0, MaxSd(input)) : 0;
        return i;
    }

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own (and of a record
    /// whose one part is broken, the parts that read).</summary>
    static SpreadsFile? Salvage(JsonElement root)
    {
        var f = new SpreadsFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static LoadSpreads? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadSpreads>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadSpreads();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "load": l.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "charge": l.Charge = p.Value.Deserialize<SpreadInput>(SideStore.Json) ?? new(); break;
                    case "caseVolume": l.CaseVolume = p.Value.Deserialize<SpreadInput>(SideStore.Json) ?? new(); break;
                    case "bulletWeight": l.BulletWeight = p.Value.Deserialize<SpreadInput>(SideStore.Json) ?? new(); break;
                    case "seating": l.Seating = p.Value.Deserialize<SpreadInput>(SideStore.Json) ?? new(); break;
                    case "temperature": l.Temperature = p.Value.Deserialize<SpreadInput>(SideStore.Json) ?? new(); break;
                    case "samples": l.Samples = p.Value.GetInt32(); break;
                    case "seed": l.Seed = p.Value.GetInt32(); break;
                    case "day": l.Day = p.Value.GetString() ?? ""; break;
                    case "ceiling": l.Ceiling = p.Value.GetDouble(); break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return l;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load's spreads: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadSpreads? LoadOf(SpreadsFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>The record to change for a load, made when there is none. Found by its identity at another path: when a
    /// load is still at that path (the open load is a copy of it), the copy gets a record of its own that starts with the
    /// same spreads, and the original keeps its own; when nothing is there any more (the load was moved), the record is
    /// pointed at where it is now (as <see cref="Stock.Pick(StockFile, LoadLink, StockPart, string)"/>).</summary>
    /// <param name="newSeed">The seed of a record made new (default: a random one).</param>
    public static LoadSpreads For(SpreadsFile f, LoadLink load, Func<int>? newSeed = null) => For(f, load, File.Exists, newSeed);

    internal static LoadSpreads For(SpreadsFile f, LoadLink load, Func<string, bool> exists, Func<int>? newSeed = null)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null) f.Loads.Add(l = new LoadSpreads { Load = LoadLinks.Relinked(load, load.Path, id), Seed = RangePlans.TidySeed((newSeed ?? RangePlans.NewSeed)()) });
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = Copy(l);
            copy.Load = LoadLinks.Relinked(load, load.Path, id);
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    static LoadSpreads Copy(LoadSpreads l)
    {
        static SpreadInput C(SpreadInput i) => new() { On = i.On, Sd = i.Sd };
        return new()
        {
            Charge = C(l.Charge), CaseVolume = C(l.CaseVolume), BulletWeight = C(l.BulletWeight), Seating = C(l.Seating),
            Temperature = C(l.Temperature), Samples = l.Samples, Seed = l.Seed, Day = l.Day, Ceiling = l.Ceiling,
        };
    }
}
