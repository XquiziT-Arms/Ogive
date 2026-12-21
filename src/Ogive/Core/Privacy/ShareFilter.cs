using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core.Privacy;

/// <summary>What a bundle made for sharing keeps; everything not ticked is left out.</summary>
public sealed record ShareKeep(bool Serials, bool Names, bool Notes, bool Places)
{
    /// <summary>Nothing personal kept (every box unticked: the start of a bundle made for sharing).</summary>
    public static readonly ShareKeep Nothing = new(false, false, false, false);
    /// <summary>Everything kept (a bundle not made for sharing).</summary>
    public static readonly ShareKeep Everything = new(true, true, true, true);
}

/// <summary>What leaves the PC in a bundle. Every bundle's load has its photos' details taken out
/// (<see cref="PhotoPrivacy"/>); a bundle made for sharing also leaves out, unless ticked:
/// <list type="bullet">
/// <item>serial numbers: any field whose name holds "serial";</item>
/// <item>names: the rifle's name in the load (gun/GunName), and in the side records the rifle a record names and the names
/// of the guns, suppressors and scopes (things a person owns, so the file could be tied to them), and any owner or
/// shooter;</item>
/// <item>notes: the load's note tabs (not GMP's own "GMP fields" note, which holds no text of the user's), the notes on
/// its charges, shots and groups, and every note or comment field in the side records;</item>
/// <item>places: every place, location, position (latitude, longitude, GPS) or address field.</item>
/// </list>
/// Side records are matched by field name, so a field added by a later round (a rifle's serial number) is left out too
/// when its name says what it is. The load's file name stays (the user names the bundle and can rename the load first);
/// its links hold only file names already (<see cref="Bundles.Gather"/>).</summary>
public static class ShareFilter
{
    static readonly HashSet<string> NoteFields = new(StringComparer.OrdinalIgnoreCase)
        { "note", "notes", "comment", "comments", "conditionsNote", "remark", "remarks", "memo" };
    static readonly HashSet<string> PlaceFields = new(StringComparer.OrdinalIgnoreCase)
        { "place", "places", "location", "locations", "latitude", "longitude", "lat", "lon", "lng", "gps", "address", "venue", "city", "club" };
    static readonly HashSet<string> NameFields = new(StringComparer.OrdinalIgnoreCase)
        { "rifle", "rifleName", "gunName", "owner", "shooter", "person", "contact" };
    /// <summary>Lists whose records are things a person owns: their "name" is a name the user gave them.</summary>
    static readonly HashSet<string> OwnedLists = new(StringComparer.OrdinalIgnoreCase) { "guns", "cans", "scopes", "rifles", "barrels" };

    /// <summary>Which of the four a field is (null: none, it stays).</summary>
    internal static string? KindOf(string field, string? list)
    {
        if (field.Contains("serial", StringComparison.OrdinalIgnoreCase)) return "serials";
        if (NoteFields.Contains(field)) return "notes";
        if (PlaceFields.Contains(field)) return "places";
        if (NameFields.Contains(field)) return "names";
        if (list != null && OwnedLists.Contains(list) && field.Equals("name", StringComparison.OrdinalIgnoreCase)) return "names";
        return null;
    }

    static bool Leave(string? kind, ShareKeep keep) => kind switch
    {
        "serials" => !keep.Serials,
        "notes" => !keep.Notes,
        "places" => !keep.Places,
        "names" => !keep.Names,
        _ => false,
    };

    /// <summary>The bundle as it leaves: photos stripped always; with <paramref name="keep"/>, made for sharing.
    /// <paramref name="scratch"/> is a folder the load may be written in for a moment (removed at once).</summary>
    public static BundleContent Out(BundleContent c, ShareKeep? keep, string scratch)
    {
        var load = LoadOut(c.Load, keep, scratch);
        if (keep == null || keep == ShareKeep.Everything)
            return ReferenceEquals(load, c.Load) ? c : With(c, load, null);
        return With(c, load, keep);
    }

    static BundleContent With(BundleContent c, byte[] load, ShareKeep? keep)
    {
        // the gaps found when the bundle was gathered stay with it
        var copy = new BundleContent { Load = load, FileName = c.FileName, Made = c.Made, Gaps = c.Gaps, UnreadJournals = c.UnreadJournals };
        foreach (var p in typeof(BundleContent).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanWrite || !typeof(SideDoc).IsAssignableFrom(p.PropertyType)) continue;
            var value = p.GetValue(c);
            if (value != null && keep != null) value = Side(value, p.PropertyType, keep);
            p.SetValue(copy, value);
        }
        return copy;
    }

    /// <summary>A side part with the fields left out (through JSON, so unknown fields kept from a newer file go too).</summary>
    static object Side(object part, Type type, ShareKeep keep)
    {
        var node = JsonSerializer.SerializeToNode(part, type, SideStore.Json);
        if (node == null) return part;
        Walk(node, null, keep);
        return node.Deserialize(type, SideStore.Json) ?? part;
    }

    /// <summary>Leaves the fields out of a side file's JSON (tests and the self-test read the result).</summary>
    public static JsonNode? SideJson(JsonNode? node, ShareKeep keep)
    {
        if (node != null) Walk(node, null, keep);
        return node;
    }

    static void Walk(JsonNode node, string? list, ShareKeep keep)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o.ToList())
                {
                    if (Leave(KindOf(name, list), keep))
                    {
                        if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String) o[name] = "";
                        else o.Remove(name);
                        continue;
                    }
                    if (value is JsonArray) Walk(value, name, keep);
                    else if (value != null) Walk(value, null, keep);
                }
                break;
            case JsonArray a:
                foreach (var item in a) if (item != null) Walk(item, list, keep);
                break;
        }
    }

    // ── the load ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>GMP reads a load with no DTD (its <c>GrtLoadFile</c>); the same here.</summary>
    static readonly XmlReaderSettings ReadSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <summary>The load's bytes as they leave: every photo in it (shot groups, galleries) through <see cref="PhotoPrivacy"/>,
    /// and with <paramref name="keep"/> the fields above left out. Written back with GMP's own writer
    /// (<see cref="GrtLoadFile.Write"/>) only when something changed; otherwise the same array, byte for byte.</summary>
    public static byte[] LoadOut(byte[] load, ShareKeep? keep, string scratch)
    {
        XDocument xml;
        try
        {
            using var stream = new MemoryStream(load);
            using var reader = XmlReader.Create(stream, ReadSettings);
            xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (Exception e) when (e is XmlException or InvalidOperationException) { return load; }   // Bundles.Read refuses it later
        bool changed = Photos(xml);
        if (keep != null && keep != ShareKeep.Everything) changed |= Personal(xml, keep);
        if (!changed) return load;
        Directory.CreateDirectory(scratch);
        string path = Path.Combine(scratch, ".ogive-share-" + Guid.NewGuid().ToString("N")[..8] + GrtLoadFile.Extension);
        try
        {
            GrtLoadFile.Write(xml, path);
            return File.ReadAllBytes(path);
        }
        finally
        {
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static XElement? Appendix(XDocument x) => x.Root?.Element("InnerBallistikInput")?.Element("appendix");

    static bool Is(XElement e, string name) => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Every picture's data in the load's shot-group and gallery tabs through <see cref="PhotoPrivacy.Strip"/>.</summary>
    public static bool Photos(XDocument xml)
    {
        bool changed = false;
        foreach (var tab in Appendix(xml)?.Elements() ?? [])
        {
            IEnumerable<XElement> items = Is(tab, "shotgroup") ? tab.Elements().Where(e => Is(e, "picture"))
                : Is(tab, "gallery") ? tab.Elements() : [];
            foreach (var item in items)
            {
                if (item.Attribute("data") is not { } attr || attr.Value.Length == 0) continue;
                string text = Uri.UnescapeDataString(attr.Value);
                if (!System.Buffers.Text.Base64.IsValid(text)) continue;
                var bytes = Convert.FromBase64String(text);
                var clean = PhotoPrivacy.Strip(bytes);
                if (ReferenceEquals(clean, bytes)) continue;
                attr.Value = Convert.ToBase64String(clean);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>The load's own personal fields: the rifle's name, the note tabs (not GMP's), and notes on charges, shots and
    /// groups. A load holds no serial number or place fields of its own (any typed in a note goes with the note).</summary>
    static bool Personal(XDocument xml, ShareKeep keep)
    {
        bool changed = false;
        void Clear(XAttribute? a)
        {
            if (a == null || a.Value.Length == 0) return;
            a.Value = "";
            changed = true;
        }
        if (!keep.Names)
            foreach (var input in xml.Root?.Element("InnerBallistikInput")?.Elements().Where(e => Is(e, "gun")).SelectMany(g => g.Elements("input")) ?? [])
                if (string.Equals((string?)input.Attribute("name"), "GunName", StringComparison.OrdinalIgnoreCase)) Clear(input.Attribute("value"));
        if (!keep.Notes)
            foreach (var tab in Appendix(xml)?.Elements() ?? [])
            {
                if (Is(tab, "note"))
                {
                    if (Uri.UnescapeDataString((string?)tab.Attribute("title") ?? "") != GmpFields.NoteTitle) Clear(tab.Attribute("text"));
                    continue;
                }
                foreach (var e in tab.DescendantsAndSelf())
                    foreach (var a in e.Attributes().ToList())
                        if (NoteFields.Contains(a.Name.LocalName)) Clear(a);
            }
        return changed;
    }
}
