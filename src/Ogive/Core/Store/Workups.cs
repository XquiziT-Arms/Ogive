using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Workups.json. The user's workups, each linked to a load: the charges of a test plan,
/// the shots fired at each with the pressure signs the user saw, the stop rules the user set, the charge the user picked
/// and the confirmation string. Only what the user typed or tapped is kept: Ogive never suggests, ranks or judges a
/// charge. Range mode writes its strings here too.</summary>
public sealed class WorkupFile : SideDoc
{
    public List<Workup> Workups { get; set; } = [];
}

/// <summary>One workup of a load. Ids are stable strings (32 hex digits).</summary>
public sealed class Workup : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The day it was started, "yyyy-MM-dd".</summary>
    public string Created { get; set; } = "";
    public LoadLink Load { get; set; } = new();
    /// <summary>The test plan its charges came from ("" for none): the plan file owns the plan.</summary>
    public string Plan { get; set; } = "";
    /// <summary>The barrel it is shot in ("" for none): the rifles file owns the barrel.</summary>
    public string Barrel { get; set; } = "";
    public StopRules Rules { get; set; } = new();
    /// <summary>The charge steps and the confirmation string, each with its shots.</summary>
    public List<WorkupString> Strings { get; set; } = [];
    /// <summary>The charge the user picked (kg); null until the user picks one. Ogive never fills it.</summary>
    public double? PickedKg { get; set; }
    /// <summary>The user ticked "I checked this charge against published load data".</summary>
    public bool Checked { get; set; }
}

/// <summary>The user's stop rules. A shot that shows a sign at or past a rule flags its step: "stop and check". Every
/// rule can be off. The defaults flag every sign, and the model estimate at GMP's pressure limit.</summary>
public sealed class StopRules : SideRecord
{
    /// <summary>The primer look that flags (<see cref="Signs.Flattened"/>, <see cref="Signs.Cratered"/>,
    /// <see cref="Signs.Pierced"/>), or <see cref="Signs.Off"/>.</summary>
    public string Primer { get; set; } = Signs.Flattened;
    /// <summary>Any ejector mark flags.</summary>
    public bool Ejector { get; set; } = true;
    /// <summary>The bolt lift that flags (<see cref="Signs.Sticky"/>, <see cref="Signs.Hard"/>), or <see cref="Signs.Off"/>.</summary>
    public string Bolt { get; set; } = Signs.Sticky;
    /// <summary>A measured case-head expansion over this (m) flags; null: off.</summary>
    public double? ExpansionMaxM { get; set; }
    /// <summary>A shot faster than this (m/s) flags; null: off.</summary>
    public double? VelocityMaxMs { get; set; }
    /// <summary>The model estimate at or over GMP's pressure limit for the cartridge flags the step.</summary>
    public bool ModelLimit { get; set; } = true;
}

/// <summary>A string: the shots fired at one charge.</summary>
public sealed class WorkupString : SideRecord
{
    public string Id { get; set; } = "";
    public double MassKg { get; set; }
    /// <summary>The confirmation string, shot at the picked charge.</summary>
    public bool Confirm { get; set; }
    /// <summary>The range day it was shot on ("" for none).</summary>
    public string Day { get; set; } = "";
    public string Note { get; set; } = "";
    public List<WorkupShot> Shots { get; set; } = [];
}

/// <summary>One shot: its velocity if the chronograph caught it, and the pressure signs the user saw.</summary>
public sealed class WorkupShot : SideRecord
{
    public double? VelocityMs { get; set; }
    /// <summary><see cref="Signs.Normal"/>, <see cref="Signs.Flattened"/>, <see cref="Signs.Cratered"/> or <see cref="Signs.Pierced"/>.</summary>
    public string Primer { get; set; } = Signs.Normal;
    public bool Ejector { get; set; }
    /// <summary><see cref="Signs.Normal"/>, <see cref="Signs.Sticky"/> or <see cref="Signs.Hard"/>.</summary>
    public string Bolt { get; set; } = Signs.Normal;
    /// <summary>Measured case-head expansion (m); null when not measured.</summary>
    public double? ExpansionM { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>The pressure signs' words as the file keeps them, in order of how far they go.</summary>
public static class Signs
{
    public const string Off = "off", Normal = "normal";
    public const string Flattened = "flattened", Cratered = "cratered", Pierced = "pierced";
    public const string Sticky = "sticky", Hard = "hard";

    public static readonly IReadOnlyList<string> PrimerLooks = [Normal, Flattened, Cratered, Pierced];
    public static readonly IReadOnlyList<string> BoltLifts = [Normal, Sticky, Hard];

    /// <summary>How far a primer look goes: 0 (normal) to 3 (pierced); a word not known is normal.</summary>
    public static int PrimerLevel(string? look) => Math.Max(0, IndexOf(PrimerLooks, look));
    public static int BoltLevel(string? lift) => Math.Max(0, IndexOf(BoltLifts, lift));

    static int IndexOf(IReadOnlyList<string> list, string? word)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == word) return i;
        return -1;
    }
}

public static class Workups
{
    public const string Name = "workups";
    public const int Schema = 1;
    /// <summary>The most strings in a workup (a plan's charges and confirmation strings) and shots in a string.</summary>
    public const int MaxStrings = 128, MaxShots = 200;
    /// <summary>A velocity above 0 and up to this (m/s), as a chronograph gives one.</summary>
    public const double MaxVelocityMs = 3000;
    /// <summary>A case-head expansion from 0 up to this (m): 1 mm is far past any case that holds.</summary>
    public const double MaxExpansionM = 0.001;

    public static readonly SideKind<WorkupFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<WorkupFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    public static bool VelocityOk(double ms) => double.IsFinite(ms) && ms > 0 && ms <= MaxVelocityMs;
    public static bool ExpansionOk(double m) => double.IsFinite(m) && m >= 0 && m <= MaxExpansionM;
    /// <summary>A rule's expansion limit: above 0.</summary>
    public static bool ExpansionLimitOk(double m) => ExpansionOk(m) && m > 0;

    /// <summary>After every read: no nulls, unique ids (workups, and strings within one), every number in range or not
    /// there, the sign words known ones, at most <see cref="MaxStrings"/> strings of at most <see cref="MaxShots"/> shots,
    /// a pick that is not a real mass dropped, workups with no load path dropped.</summary>
    public static void Tidy(WorkupFile f)
    {
        f.Workups = (f.Workups ?? []).Where(w => w != null).ToList();
        var ids = new HashSet<string>();
        foreach (var w in f.Workups)
        {
            w.Name ??= ""; w.Created ??= ""; w.Plan ??= ""; w.Barrel ??= "";
            if (string.IsNullOrWhiteSpace(w.Id) || !ids.Add(w.Id)) { w.Id = NewId(); ids.Add(w.Id); }
            w.Load ??= new();
            w.Load.Path ??= ""; w.Load.Caliber ??= ""; w.Load.Bullet ??= ""; w.Load.Powder ??= ""; w.Load.FileName ??= ""; w.Load.Fingerprint ??= "";
            w.Rules ??= new();
            var r = w.Rules;
            if (r.Primer is not (Signs.Off or Signs.Flattened or Signs.Cratered or Signs.Pierced)) r.Primer = Signs.Flattened;
            if (r.Bolt is not (Signs.Off or Signs.Sticky or Signs.Hard)) r.Bolt = Signs.Sticky;
            r.ExpansionMaxM = Keep(r.ExpansionMaxM, ExpansionLimitOk);
            r.VelocityMaxMs = Keep(r.VelocityMaxMs, VelocityOk);
            if (w.PickedKg is { } kg && !RangePlans.GoodMass(kg)) w.PickedKg = null;
            w.Strings = (w.Strings ?? []).Where(s => s != null && RangePlans.GoodMass(s.MassKg)).Take(MaxStrings).ToList();
            var sids = new HashSet<string>();
            foreach (var s in w.Strings)
            {
                s.Day ??= ""; s.Note ??= "";
                if (string.IsNullOrWhiteSpace(s.Id) || !sids.Add(s.Id)) { s.Id = NewId(); sids.Add(s.Id); }
                s.Shots = (s.Shots ?? []).Where(x => x != null).Take(MaxShots).ToList();
                foreach (var x in s.Shots) TidyShot(x);
            }
        }
        f.Workups = f.Workups.Where(w => w.Load.Path.Length > 0).ToList();
    }

    public static void TidyShot(WorkupShot x)
    {
        x.Note ??= "";
        if (!Signs.PrimerLooks.Contains(x.Primer)) x.Primer = Signs.Normal;
        if (!Signs.BoltLifts.Contains(x.Bolt)) x.Bolt = Signs.Normal;
        x.VelocityMs = Keep(x.VelocityMs, VelocityOk);
        x.ExpansionM = Keep(x.ExpansionM, ExpansionOk);
    }

    static double? Keep(double? v, Func<double, bool> ok) => v is { } x && ok(x) ? x : null;

    /// <summary>A file that does not read as a whole: keeps every workup that reads on its own, and of a workup whose
    /// one part is broken, the parts (and the strings, and their shots) that read.</summary>
    static WorkupFile? Salvage(JsonElement root)
    {
        var f = new WorkupFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("workups", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageWorkup(item) is { } one) f.Workups.Add(one);
        return f.Workups.Count > 0 ? f : null;
    }

    static bool Broken(Exception e) => e is JsonException or InvalidOperationException or FormatException or OverflowException;

    static T? One<T>(JsonElement e) where T : class
    {
        try { return e.Deserialize<T>(SideStore.Json); }
        catch (Exception x) when (Broken(x)) { return null; }
    }

    static Workup? SalvageWorkup(JsonElement item)
    {
        if (One<Workup>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var w = new Workup();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": w.Id = p.Value.GetString() ?? ""; break;
                    case "name": w.Name = p.Value.GetString() ?? ""; break;
                    case "created": w.Created = p.Value.GetString() ?? ""; break;
                    case "plan": w.Plan = p.Value.GetString() ?? ""; break;
                    case "barrel": w.Barrel = p.Value.GetString() ?? ""; break;
                    case "load": w.Load = p.Value.Deserialize<LoadLink>(SideStore.Json) ?? new(); break;
                    case "rules": w.Rules = One<StopRules>(p.Value) ?? new(); break;
                    case "pickedKg": w.PickedKg = p.Value.GetDouble(); break;
                    case "checked": w.Checked = p.Value.GetBoolean(); break;
                    case "strings" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var one in p.Value.EnumerateArray())
                            if (SalvageString(one) is { } str) w.Strings.Add(str);
                        break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return w;
    }

    static WorkupString? SalvageString(JsonElement item)
    {
        if (One<WorkupString>(item) is { } whole) return whole;
        if (item.ValueKind != JsonValueKind.Object) return null;
        var s = new WorkupString();
        foreach (var p in item.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "id": s.Id = p.Value.GetString() ?? ""; break;
                    case "massKg": s.MassKg = p.Value.GetDouble(); break;
                    case "confirm": s.Confirm = p.Value.GetBoolean(); break;
                    case "day": s.Day = p.Value.GetString() ?? ""; break;
                    case "note": s.Note = p.Value.GetString() ?? ""; break;
                    case "shots" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var one in p.Value.EnumerateArray())
                            if (One<WorkupShot>(one) is { } shot) s.Shots.Add(shot);
                        break;
                }
            }
            catch (Exception e) when (Broken(e)) { }
        }
        return s;
    }

    // ── finding ──────────────────────────────────────────────────────────────────────────────────────────────

    public static Workup? Find(WorkupFile f, string id) => f.Workups.FirstOrDefault(w => w.Id == id);

    /// <summary>A load's workups, oldest first: those linked by its path, else (the load was moved) those linked by its
    /// identity.</summary>
    public static IReadOnlyList<Workup> For(WorkupFile f, LoadLink load)
    {
        var byPath = f.Workups.Where(w => BrassLots.PathComparer.Equals(w.Load.Path, load.Path)).ToList();
        if (byPath.Count > 0) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        return f.Workups.Where(w => LoadLinks.FingerprintOf(w.Load) == fp).ToList();
    }

    public static WorkupString? StringOf(Workup w, string id) => w.Strings.FirstOrDefault(s => s.Id == id);

    /// <summary>The charge steps (not the confirmation strings), lowest charge first.</summary>
    public static IReadOnlyList<WorkupString> Steps(Workup w) => w.Strings.Where(s => !s.Confirm).OrderBy(s => s.MassKg).ToList();

    /// <summary>The confirmation strings at a charge.</summary>
    public static IReadOnlyList<WorkupString> ConfirmStrings(Workup w, double kg) =>
        w.Strings.Where(s => s.Confirm && Same(s.MassKg, kg)).ToList();

    public static bool Same(double a, double b) => Math.Abs(a - b) <= MeasuredSpread.SameMassKg;

    // ── changes (made inside SideBook.Change) ────────────────────────────────────────────────────────────────

    /// <summary>A new workup for a load, with one step per charge (each a real mass, once, in the order given).</summary>
    public static Workup Add(WorkupFile f, LoadLink load, string name, string created, string plan, IEnumerable<double> chargesKg)
    {
        var w = new Workup { Id = NewId(), Name = name ?? "", Created = created ?? "", Load = load, Plan = plan ?? "" };
        SetCharges(w, chargesKg);
        f.Workups.Add(w);
        return w;
    }

    /// <summary>Takes a plan's charges as the steps: a step at a charge already there keeps its shots; a step with shots
    /// is never dropped; empty steps at charges the plan no longer has go.</summary>
    public static void SetCharges(Workup w, IEnumerable<double> chargesKg)
    {
        var masses = chargesKg.Where(RangePlans.GoodMass).Distinct().Take(MaxStrings).ToList();
        w.Strings.RemoveAll(s => !s.Confirm && s.Shots.Count == 0 && !masses.Any(m => Same(m, s.MassKg)));
        foreach (var m in masses)
            if (!w.Strings.Any(s => !s.Confirm && Same(s.MassKg, m)) && w.Strings.Count < MaxStrings)
                w.Strings.Add(new WorkupString { Id = NewId(), MassKg = m });
    }

    /// <summary>A confirmation string at the picked charge (the one there, or a new one); null when nothing is picked.</summary>
    public static WorkupString? ConfirmString(Workup w)
    {
        if (w.PickedKg is not { } kg) return null;
        if (ConfirmStrings(w, kg).LastOrDefault() is { } s) return s;
        if (w.Strings.Count >= MaxStrings) return null;
        var made = new WorkupString { Id = NewId(), MassKg = kg, Confirm = true };
        w.Strings.Add(made);
        return made;
    }

    public static void Delete(WorkupFile f, string id) => f.Workups.RemoveAll(w => w.Id == id);

    /// <summary>Points a workup's load at where it is now.</summary>
    public static void Relink(WorkupFile f, string id, string newPath, LoadIdentity identity)
    {
        if (Find(f, id) is { } w) w.Load = LoadLinks.Relinked(w.Load, newPath, identity);
    }
}
