using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Ogive.Core.Store;

namespace Ogive.Core.Profiles;

/// <summary>Profiles.json in Ogive's own data folder (never a profile's): the profiles on this
/// computer and the one in use. The default profile is that data folder itself, as it always was; every other profile is a
/// folder of its own, profiles/&lt;id&gt;. There is no file until the first profile is made (or the default one is named),
/// so a user who never makes one has exactly the files they had.</summary>
public sealed class ProfilesFile : SideDoc
{
    /// <summary>The profile in use: an id, or "" for the default profile.</summary>
    public string Active { get; set; } = "";
    /// <summary>The default profile's name ("" shows the language's "Default").</summary>
    public string DefaultName { get; set; } = "";
    public List<ProfileEntry> Profiles { get; set; } = [];
    /// <summary>Profiles deleted in the last <see cref="ProfileService.KeepDays"/> days, kept on disk as
    /// profiles/&lt;id&gt;.deleted-&lt;day&gt; (a folder, or the sealed file of a locked one) so they can be brought back.</summary>
    public List<DeletedProfile> Deleted { get; set; } = [];
}

/// <summary>A deleted profile kept for <see cref="ProfileService.KeepDays"/> days: its entry as it was (name, day
/// made, sealed key and check of a locked one) with the day it was deleted and its name on disk inside profiles/
/// (<see cref="Disk"/>, which must name this id's deleted copy and nothing else).</summary>
public sealed class DeletedProfile : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Made { get; set; } = "";
    public string Key { get; set; } = "";
    public string Check { get; set; } = "";
    /// <summary>The day it was deleted, "yyyy-MM-dd".</summary>
    public string On { get; set; } = "";
    /// <summary>Its folder's (or sealed file's) name inside profiles/.</summary>
    public string Disk { get; set; } = "";

    [JsonIgnore] public bool Locked => Key.Length > 0;
}

/// <summary>A profile other than the default one. <see cref="Id"/> is 32 hex digits and names its folder. With a
/// password, <see cref="Key"/> holds the profile's data key sealed with it (the locked format, base64); "" for
/// none. <see cref="Check"/>: a hash of the data key, so a key found on disk is known to be the right one.</summary>
public sealed class ProfileEntry : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The day it was made, "yyyy-MM-dd".</summary>
    public string Made { get; set; } = "";
    public string Key { get; set; } = "";
    public string Check { get; set; } = "";

    [JsonIgnore] public bool Locked => Key.Length > 0;
}

public static partial class ProfileBook
{
    public const string Name = "profiles";
    public const int Schema = 1;
    public const int MaxProfiles = 30, MaxName = 40, MaxKey = 512, MaxDeleted = 200;

    public static readonly SideKind<ProfilesFile> Kind = new(Name, Schema, Tidy, Salvage);

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    /// <summary>An id that can name a folder: 32 lower-case hex digits, nothing else (a planted file cannot point a
    /// profile at another folder).</summary>
    public static bool GoodId(string? id) => id != null && IdPattern().IsMatch(id);

    public static string NewId() => Guid.NewGuid().ToString("N");

    [GeneratedRegex(@"^(?<id>[0-9a-f]{32})\.deleted-(?<day>\d{4}-\d{2}-\d{2})(-\d{1,3})?(?<locked>\.locked)?$")]
    private static partial Regex DeletedPattern();

    /// <summary>A deleted copy's name inside profiles/ ("&lt;id&gt;.deleted-yyyy-MM-dd", "-2" and so on when that
    /// day's is taken, ".locked" for a sealed file): its id, the day it was deleted and whether it is a sealed file; false
    /// for every other name (a live profile's folder or sealed file never matches).</summary>
    public static bool DeletedName(string? name, out string id, out DateTime day, out bool locked)
    {
        id = ""; day = default; locked = false;
        if (name == null) return false;
        var m = DeletedPattern().Match(name);
        if (!m.Success || !DateTime.TryParseExact(m.Groups["day"].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out day)) return false;
        id = m.Groups["id"].Value;
        locked = m.Groups["locked"].Success;
        return true;
    }

    /// <summary>A name as kept: one line, trimmed, at most <see cref="MaxName"/> characters.</summary>
    public static string CleanName(string? name)
    {
        var s = new string((name ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        while (s.Contains("  ", StringComparison.Ordinal)) s = s.Replace("  ", " ", StringComparison.Ordinal);
        return s.Length <= MaxName ? s : s[..MaxName].TrimEnd();
    }

    /// <summary>After every read: no nulls; only entries with a good id, once each, within the limit; names one line and
    /// never empty; a key that is too long to be one is kept as it is cut (it then never opens: a locked profile stays
    /// locked); the active profile one that is listed, else the default.</summary>
    public static void Tidy(ProfilesFile f)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        f.Profiles = (f.Profiles ?? []).Where(p => p != null && GoodId(p.Id) && ids.Add(p.Id)).Take(MaxProfiles).ToList();
        foreach (var p in f.Profiles)
        {
            p.Name = CleanName(p.Name);
            if (p.Name.Length == 0) p.Name = "Profile";
            p.Made = (p.Made ?? "").Length > 40 ? p.Made![..40] : p.Made ?? "";
            p.Key ??= "";
            if (p.Key.Length > MaxKey) p.Key = p.Key[..MaxKey];
            p.Check = (p.Check ?? "").Length > 128 ? p.Check![..128] : p.Check ?? "";
        }
        var deletedIds = new HashSet<string>(StringComparer.Ordinal);
        f.Deleted = (f.Deleted ?? []).Where(d => d != null && GoodId(d.Id) && !ids.Contains(d.Id) && deletedIds.Add(d.Id)
            && DeletedName(d.Disk, out var diskId, out _, out bool sealedFile) && diskId == d.Id && sealedFile == ((d.Key ?? "").Length > 0))
            .Take(MaxDeleted).ToList();
        foreach (var d in f.Deleted)
        {
            d.Name = CleanName(d.Name);
            if (d.Name.Length == 0) d.Name = "Profile";
            d.Made = (d.Made ?? "").Length > 40 ? d.Made![..40] : d.Made ?? "";
            d.On = (d.On ?? "").Length > 40 ? d.On![..40] : d.On ?? "";
            d.Key ??= "";
            if (d.Key.Length > MaxKey) d.Key = d.Key[..MaxKey];
            d.Check = (d.Check ?? "").Length > 128 ? d.Check![..128] : d.Check ?? "";
        }
        f.DefaultName = CleanName(f.DefaultName);
        f.Active ??= "";
        if (f.Active.Length > 0 && !f.Profiles.Any(p => p.Id == f.Active)) f.Active = "";
    }

    /// <summary>A file that does not read as a whole: keeps every profile that reads on its own (the default one in use).</summary>
    static ProfilesFile? Salvage(JsonElement root)
    {
        var f = new ProfilesFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (root.TryGetProperty("defaultName", out var d) && d.ValueKind == JsonValueKind.String) f.DefaultName = d.GetString() ?? "";
        if (root.TryGetProperty("profiles", out var arr) && arr.ValueKind == JsonValueKind.Array)
            foreach (var item in arr.EnumerateArray())
            {
                try { if (item.Deserialize<ProfileEntry>(SideStore.Json) is { } p) f.Profiles.Add(p); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
            }
        if (root.TryGetProperty("deleted", out var gone) && gone.ValueKind == JsonValueKind.Array)
            foreach (var item in gone.EnumerateArray())
            {
                try { if (item.Deserialize<DeletedProfile>(SideStore.Json) is { } kept) f.Deleted.Add(kept); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
            }
        return f.Profiles.Count > 0 || f.Deleted.Count > 0 ? f : null;
    }
}
