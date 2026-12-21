using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ogive.Tests.FileFuzz;

/// <summary>The damaged-file corpus, made in memory from a good file with a fixed seed, so a failure
/// repeats and no junk file is checked in. Every variant has a name that says what was done to the file.</summary>
static class Corpus
{
    public const int Seed = 20261205;

    /// <summary>Names a zip entry may carry that lead out of the folder it is opened into (zip-slip), name a
    /// drive or a root, or are not plain names.</summary>
    public static readonly string[] HostileZipNames =
    [
        "../evil.json", "..\\evil.json", "/etc/evil.json", "\\server\\share\\evil.json", "C:/evil.json", "C:evil.json",
        "loads/../../evil.grtload", "loads/./a.grtload", "loads/a/../../../b.grtload", "loads/C:/b.grtload", "loads/a\\..\\b.grtload",
        "loads/ a.grtload", "loads/a.grtload.", "loads/a<b.grtload", "loads//a.grtload", "loads/a.exe", "optics.json/../../x.json",
        "range-journals/../../x.json", "settings/../prefs.json", "", "/", "loads/" + "a/b/c/d/e/f/g/h/i/j.grtload",
    ];

    /// <summary>Byte-level damage, for any kind of file.</summary>
    public static IEnumerable<(string Name, byte[] Bytes)> Bytes(byte[] good, int count = 24)
    {
        var rng = new Random(Seed);
        yield return ("empty", []);
        yield return ("one byte", [0x3C]);
        yield return ("one NUL", [0]);
        yield return ("only a BOM", [0xEF, 0xBB, 0xBF]);
        yield return ("only whitespace", Encoding.UTF8.GetBytes(" \r\n\t \r\n"));
        foreach (double f in new[] { 0.01, 0.1, 0.33, 0.5, 0.75, 0.9, 0.99 })
            yield return ($"cut at {f:P0}", good[..(int)(good.Length * f)]);
        yield return ("cut one byte short", good[..^1]);
        yield return ("cut inside a multi-byte character", Cut(good, rng));
        yield return ("random bytes 1 KB", Random(rng, 1024));
        yield return ("random bytes 200 KB", Random(rng, 200_000));
        yield return ("all zero bytes", new byte[good.Length]);
        yield return ("all 0xFF bytes", Enumerable.Repeat((byte)0xFF, good.Length).ToArray());
        yield return ("file twice", [.. good, .. good]);
        yield return ("UTF-8 BOM added", [0xEF, 0xBB, 0xBF, .. good]);
        yield return ("two BOMs", [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, .. good]);
        string text = Encoding.UTF8.GetString(good);
        yield return ("UTF-16 LE with BOM", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)]);
        yield return ("UTF-16 BE with BOM", [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(text)]);
        yield return ("UTF-16 LE no BOM", Encoding.Unicode.GetBytes(text));
        yield return ("UTF-32 with BOM", [.. Encoding.UTF32.GetPreamble(), .. Encoding.UTF32.GetBytes(text)]);
        yield return ("Latin-1", Encoding.Latin1.GetBytes(text));
        yield return ("high bytes in the middle", Splice(good, good.Length / 2, [0xC3, 0x28, 0xA0, 0xA1, 0xE2, 0x28, 0xA1, 0xF0, 0x28, 0x8C, 0xBC]));
        for (int i = 0; i < count; i++)
        {
            var copy = (byte[])good.Clone();
            int flips = 1 + rng.Next(8);
            for (int k = 0; k < flips; k++) copy[rng.Next(copy.Length)] = (byte)rng.Next(256);
            yield return ($"flipped bytes #{i}", copy);
        }
        for (int i = 0; i < count / 2; i++)
        {
            var copy = good.ToList();
            int at = rng.Next(copy.Count), n = Math.Min(copy.Count - at, 1 + rng.Next(400));
            copy.RemoveRange(at, n);
            yield return ($"removed a stretch #{i}", copy.ToArray());
        }
    }

    /// <summary>Damage to an XML file's text: attribute values that are not numbers, huge, empty, or missing parts.</summary>
    public static IEnumerable<(string Name, byte[] Bytes)> Xml(byte[] good)
    {
        string text = Encoding.UTF8.GetString(good);
        var rng = new Random(Seed + 1);
        var values = new Regex("value=\"([^\"]*)\"");
        string[] bad = ["NaN", "Infinity", "-Infinity", "-1", "-1e300", "1e999", "1e308", "0", "", " ", "abc", "1,5", "1.5.2", "0x10", "٣٫٥", "+", "-", ".", "1e", "９９"];
        foreach (string b in bad)
            yield return ($"every value = '{b}'", Encoding.UTF8.GetBytes(values.Replace(text, $"value=\"{b}\"")));
        foreach (string b in bad)
        {
            // one value at a time, a few places in the file
            var all = values.Matches(text);
            for (int k = 0; k < 6 && all.Count > 0; k++)
            {
                var m = all[rng.Next(all.Count)];
                yield return ($"value #{m.Index} = '{b}'", Encoding.UTF8.GetBytes(text[..m.Index] + $"value=\"{b}\"" + text[(m.Index + m.Length)..]));
            }
        }
        yield return ("one value 3 MB long", Encoding.UTF8.GetBytes(values.Replace(text, "value=\"" + new string('9', 3_000_000) + "\"", 1)));
        yield return ("every value 5000 chars", Encoding.UTF8.GetBytes(values.Replace(text, "value=\"" + new string('7', 5000) + "\"")));
        yield return ("every name attribute 5000 chars", Encoding.UTF8.GetBytes(Regex.Replace(text, "name=\"[^\"]*\"", "name=\"" + new string('n', 5000) + "\"")));
        yield return ("every unit unknown", Encoding.UTF8.GetBytes(Regex.Replace(text, "unit=\"[^\"]*\"", "unit=\"furlong\"")));
        yield return ("every type unknown", Encoding.UTF8.GetBytes(Regex.Replace(text, "type=\"[^\"]*\"", "type=\"quaternion\"")));
        yield return ("no attributes at all", Encoding.UTF8.GetBytes(Regex.Replace(text, "<(\\w+)\\s[^>]*?(/?)>", "<$1$2>")));
        yield return ("no input elements", Encoding.UTF8.GetBytes(Regex.Replace(text, "<input\\b[^>]*?/>", "")));
        yield return ("root only", Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\" ?><GRT/>"));
        yield return ("not XML, plain text", Encoding.UTF8.GetBytes("This is not a load.\r\n"));
        yield return ("HTML instead", Encoding.UTF8.GetBytes("<html><body><p>hello</body>"));
        yield return ("JSON instead", Encoding.UTF8.GetBytes("{\"a\":1}"));
        yield return ("DOCTYPE with an entity", Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;\">]><x>&b;</x>"));
        yield return ("DOCTYPE naming a file", Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a SYSTEM \"file:///etc/hosts\">]><x>&a;</x>"));
        yield return ("nested 20000 deep", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("<a>", 20000)) + string.Concat(Enumerable.Repeat("</a>", 20000))));
        yield return ("extra unknown elements and attributes", Encoding.UTF8.GetBytes(text.Replace("<input ", "<input zzz=\"1\" ").Replace("</", "<extra q=\"1\"/></")));
        yield return ("control characters in values", Encoding.UTF8.GetBytes(values.Replace(text, "value=\"&#1;&#2;\u0003\"")));
        yield return ("every value an entity", Encoding.UTF8.GetBytes(values.Replace(text, "value=\"&lt;&amp;&#x41;\"")));
        yield return ("invalid entity", Encoding.UTF8.GetBytes(values.Replace(text, "value=\"&nosuch;\"", 1)));
        yield return ("duplicate sections", Encoding.UTF8.GetBytes(DuplicateFirstSection(text)));
    }

    /// <summary>Damage to a JSON file: wrong types, missing and extra fields, odd numbers, long strings.</summary>
    public static IEnumerable<(string Name, byte[] Bytes)> Json(byte[] good)
    {
        var rng = new Random(Seed + 2);
        JsonNode? root = JsonNode.Parse(Encoding.UTF8.GetString(good));
        var paths = new List<string>();
        Walk(root, "", paths);
        yield return ("JSON array instead", Encoding.UTF8.GetBytes("[1,2,3]"));
        yield return ("JSON null", Encoding.UTF8.GetBytes("null"));
        yield return ("JSON number", Encoding.UTF8.GetBytes("42"));
        yield return ("JSON string", Encoding.UTF8.GetBytes("\"hello\""));
        yield return ("empty object", Encoding.UTF8.GetBytes("{}"));
        yield return ("literal NaN", Encoding.UTF8.GetBytes(Regex.Replace(Encoding.UTF8.GetString(good), @"(?<=:\s*)-?\d+(\.\d+)?", "NaN")));
        yield return ("literal Infinity", Encoding.UTF8.GetBytes(Regex.Replace(Encoding.UTF8.GetString(good), @"(?<=:\s*)-?\d+(\.\d+)?", "Infinity")));
        yield return ("comments and trailing commas", Encoding.UTF8.GetBytes("// hi\n" + Encoding.UTF8.GetString(good).Replace("}", ",}")));
        yield return ("nested 5000 deep", Encoding.UTF8.GetBytes(new string('[', 5000) + new string(']', 5000)));
        yield return ("one key 2 MB long", Encoding.UTF8.GetBytes("{\"" + new string('k', 2_000_000) + "\":1}"));
        object?[] replacements =
        [
            "text", "", new string('x', 300_000), 1, -1, 0, 1e308, -1e308, 1e-320, long.MaxValue, long.MinValue, 3.5, true, false,
            null, new JsonArray(1, 2), new JsonObject { ["a"] = 1 }, "NaN", "Infinity", "-Infinity", "1e999",
        ];
        foreach (string p in paths.OrderBy(_ => rng.Next()).Take(60))
        {
            var r = replacements[rng.Next(replacements.Length)];
            yield return ($"{p} = {Brief(r)}", Edit(good, p, n => Replace(n, p, r)));
            yield return ($"{p} removed", Edit(good, p, n => Replace(n, p, Removed)));
        }
        foreach (var r in replacements)
            yield return ($"every leaf = {Brief(r)}", EditAll(good, r));
        var extra = JsonNode.Parse(Encoding.UTF8.GetString(good))!.AsObject();
        extra["unknownField"] = new JsonObject { ["x"] = new JsonArray(1, "a", null) };
        extra["Recent"] ??= new JsonArray();
        yield return ("extra fields", Encoding.UTF8.GetBytes(extra.ToJsonString()));
    }

    static readonly object Removed = new();

    static string Brief(object? r) => r switch { null => "null", string s when s.Length > 20 => $"string of {s.Length}", JsonNode n => n.ToJsonString(), _ => r.ToString()! };

    static void Walk(JsonNode? n, string path, List<string> into)
    {
        switch (n)
        {
            case JsonObject o: foreach (var (k, v) in o) { into.Add(path + "/" + k); Walk(v, path + "/" + k, into); } break;
            case JsonArray a: for (int i = 0; i < a.Count; i++) { into.Add(path + "/" + i); Walk(a[i], path + "/" + i, into); } break;
        }
    }

    static byte[] Edit(byte[] good, string path, Action<JsonNode> change)
    {
        var root = JsonNode.Parse(Encoding.UTF8.GetString(good))!;
        change(root);
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    static void Replace(JsonNode root, string path, object? to)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        JsonNode? n = root;
        for (int i = 0; i < parts.Length - 1; i++) n = n is JsonArray a ? a[int.Parse(parts[i])] : n![parts[i]];
        string last = parts[^1];
        if (to == Removed) { if (n is JsonObject o) o.Remove(last); else if (n is JsonArray a) a.RemoveAt(int.Parse(last)); return; }
        JsonNode? value = to switch
        {
            null => null, JsonNode j => JsonNode.Parse(j.ToJsonString()), string s => JsonValue.Create(s), int i => JsonValue.Create(i),
            long l => JsonValue.Create(l), double d => JsonValue.Create(d), bool b => JsonValue.Create(b), _ => null,
        };
        if (n is JsonObject obj) obj[last] = value; else if (n is JsonArray arr) arr[int.Parse(last)] = value;
    }

    static byte[] EditAll(byte[] good, object? r)
    {
        var root = JsonNode.Parse(Encoding.UTF8.GetString(good))!;
        var paths = new List<string>();
        Walk(root, "", paths);
        foreach (var p in paths.Where(p => Leaf(root, p))) Replace(root, p, r);
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    static bool Leaf(JsonNode root, string path)
    {
        JsonNode? n = root;
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) n = n is JsonArray a ? a[int.Parse(part)] : n?[part];
        return n is not JsonObject and not JsonArray;
    }

    static byte[] Cut(byte[] good, Random rng)
    {
        // cut right after the lead byte of a multi-byte character (0xC2-0xF4), looking from a random place round the
        // whole file; a file of plain ASCII is ended with a lead byte, as a cut inside such a character would end it
        int start = rng.Next(good.Length);
        for (int k = 0; k < good.Length; k++)
        {
            int i = (start + k) % good.Length;
            if (good[i] is >= 0xC2 and <= 0xF4) return good[..(i + 1)];
        }
        return [.. good[..(good.Length / 2)], 0xC3];
    }

    static byte[] Random(Random rng, int n) { var b = new byte[n]; rng.NextBytes(b); return b; }

    static byte[] Splice(byte[] good, int at, byte[] insert) => [.. good[..at], .. insert, .. good[at..]];

    static string DuplicateFirstSection(string text)
    {
        int open = text.IndexOf("<caliber", StringComparison.OrdinalIgnoreCase);
        int close = text.IndexOf("</caliber>", StringComparison.OrdinalIgnoreCase);
        return open < 0 || close < 0 ? text + text : text.Insert(close + "</caliber>".Length, text[open..(close + "</caliber>".Length)]);
    }
}
