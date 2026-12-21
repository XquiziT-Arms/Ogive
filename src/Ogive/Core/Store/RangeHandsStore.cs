using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>range-hands.json, how range mode is worked hands-free: the voice (on or off, what it
/// says, how fast), the keys of a number pad or foot pedal, and the cool-down lengths. One file for the computer, not per
/// load.</summary>
public sealed class RangeHandsFile : SideDoc
{
    /// <summary>The voice speaks (off until turned on; it speaks only where Windows has a voice for the language).</summary>
    public bool Voice { get; set; }
    public bool SayShots { get; set; } = true;
    public bool SayStats { get; set; } = true;
    /// <summary>The voice's rate: <see cref="RangeHandsStore.Slow"/>, 0 (normal) or <see cref="RangeHandsStore.Fast"/>.</summary>
    public int Rate { get; set; }
    /// <summary>The keys were set by the user (false: the number-pad defaults, <see cref="RangeKeys.Defaults"/>).</summary>
    public bool KeysSet { get; set; }
    public List<HandsKey> Keys { get; set; } = [];
    /// <summary>Cool-down after each shot and after each string, in seconds (0 = none).</summary>
    public int CoolShotS { get; set; }
    public int CoolStringS { get; set; }
    /// <summary>The voice says when a cool-down has run out.</summary>
    public bool SayCoolDone { get; set; } = true;
}

/// <summary>One key given to an action (<see cref="HandsBinding"/>).</summary>
public sealed class HandsKey : SideRecord
{
    public string Action { get; set; } = "";
    public string Key { get; set; } = "";
    public HandsMods Mods { get; set; }
}

public static class RangeHandsStore
{
    public const string Name = "range-hands";
    public const int Schema = 1;
    public const int Slow = -3, Fast = 3;

    public static readonly SideKind<RangeHandsFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<RangeHandsFile> Open(SideStore store) => new(store, Kind);

    /// <summary>The keys in use: the user's, or the defaults when none were set.</summary>
    public static IReadOnlyList<HandsBinding> Bindings(RangeHandsFile f) =>
        f.KeysSet ? f.Keys.Select(k => new HandsBinding(k.Action, k.Key, k.Mods)).ToList() : RangeKeys.Defaults;

    public static void SetBindings(RangeHandsFile f, IReadOnlyList<HandsBinding> bindings)
    {
        f.KeysSet = true;
        f.Keys = bindings.Select(b => new HandsKey { Action = b.Action, Key = b.Key, Mods = b.Mods }).ToList();
    }

    /// <summary>After every read: no nulls; a rate of slow, normal or fast; cool-downs within 0 … an hour (two between
    /// strings); keys only for known actions, each a key an action may have (<see cref="RangeKeys.Refusal(string, HandsMods)"/>),
    /// one per action and never one key for two actions (the first kept).</summary>
    public static void Tidy(RangeHandsFile f)
    {
        f.Rate = f.Rate < 0 ? Slow : f.Rate > 0 ? Fast : 0;
        f.CoolShotS = Math.Clamp(f.CoolShotS, 0, CoolDown.MaxShotS);
        f.CoolStringS = Math.Clamp(f.CoolStringS, 0, CoolDown.MaxStringS);
        var kept = new List<HandsKey>();
        foreach (var k in f.Keys ?? [])
        {
            if (k == null || !HandsActions.Known(k.Action)) continue;
            k.Key = RangeKeys.Canonical(k.Key);
            if (RangeKeys.Refusal(k.Key, k.Mods) != KeyRefusal.None) continue;
            k.Mods = RangeKeys.Held(k.Mods);
            if (kept.Any(o => o.Action == k.Action || o.Key == k.Key && o.Mods == k.Mods)) continue;
            kept.Add(k);
        }
        f.Keys = kept.OrderBy(k => HandsActions.All.ToList().IndexOf(k.Action)).ToList();
    }

    /// <summary>A file that does not read as a whole: keeps every setting and key that reads on its own.</summary>
    static RangeHandsFile? Salvage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var f = new RangeHandsFile();
        bool any = false;
        foreach (var p in root.EnumerateObject())
        {
            try
            {
                switch (p.Name)
                {
                    case "schema": f.Schema = p.Value.GetInt32(); break;
                    case "voice": f.Voice = p.Value.GetBoolean(); any = true; break;
                    case "sayShots": f.SayShots = p.Value.GetBoolean(); any = true; break;
                    case "sayStats": f.SayStats = p.Value.GetBoolean(); any = true; break;
                    case "rate": f.Rate = p.Value.GetInt32(); any = true; break;
                    case "keysSet": f.KeysSet = p.Value.GetBoolean(); any = true; break;
                    case "coolShotS": f.CoolShotS = p.Value.GetInt32(); any = true; break;
                    case "coolStringS": f.CoolStringS = p.Value.GetInt32(); any = true; break;
                    case "sayCoolDone": f.SayCoolDone = p.Value.GetBoolean(); any = true; break;
                    case "keys" when p.Value.ValueKind == JsonValueKind.Array:
                        foreach (var item in p.Value.EnumerateArray())
                            try { if (item.Deserialize<HandsKey>(SideStore.Json) is { } k) { f.Keys.Add(k); any = true; } }
                            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
                        break;
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        }
        return any ? f : null;
    }
}
