using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Ogive.Core.Store;

namespace Ogive.Tests;

/// <summary>Side files made from their C# types' JSON contracts, so a new field is in every sample
/// without a test being changed: every field set (text with quotes, line breaks, non-ASCII letters and spreadsheet
/// formulas; numbers; lists of two), and an unknown field in every record that keeps them. Made in the test, never a copy
/// of anyone's data. Also the field tables of docs/formats/, written from the same contracts.</summary>
static class Round61Samples
{
    public static readonly JsonSerializerOptions Write = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The side files' options, with the default contract resolver so their contracts can be read in any order.</summary>
    public static readonly JsonSerializerOptions SideJson = new(SideStore.Json) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>The options prefs.json is written with (PascalCase, the default contract).</summary>
    public static readonly JsonSerializerOptions PrefsJson = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    /// <summary>A rich sample of a side file's kind, as UTF-8 bytes.</summary>
    public static byte[] Rich(SideKindInfo kind, params string[] without)
    {
        var obj = new Maker(SideJson).Object(kind.Doc, 0);
        obj["schema"] = kind.Schema;
        foreach (var name in without) Strip(obj, name);
        return Encoding.UTF8.GetBytes(obj.ToJsonString(Write));
    }

    /// <summary>Removes a field wherever it is (a field a later round added).</summary>
    public static void Strip(JsonNode? node, string name)
    {
        if (node is JsonObject o)
        {
            o.Remove(name);
            foreach (var (_, v) in o.ToList()) Strip(v, name);
        }
        else if (node is JsonArray a)
            foreach (var v in a) Strip(v, name);
    }

    sealed class Maker(JsonSerializerOptions o)
    {
        int _n;

        static readonly string[] Texts =
        [
            "lot {0} ünïcödé, \"quoted\"",
            "=HYPERLINK(\"x\";\"{0}\")",
            "line one\nline two {0}",
            "+1 {0}",
            "  spaced {0} ",
            "@sum {0}",
        ];

        public JsonObject Object(Type t, int depth)
        {
            var info = o.GetTypeInfo(t);
            var obj = new JsonObject();
            foreach (var p in info.Properties)
            {
                if (p.IsExtensionData || p.Set == null || Ignored(p)) continue;
                if (Value(p.PropertyType, depth) is { } v) obj[p.Name] = v;
            }
            if (info.Properties.Any(p => p.IsExtensionData))
                obj["fieldFromANewerOgive" + depth] = new JsonObject { ["kept"] = new JsonArray("as it is", 1.5, true, null) };
            return obj;
        }

        JsonNode? Value(Type t, int depth)
        {
            var u = Nullable.GetUnderlyingType(t) ?? t;
            int n = ++_n;
            if (u == typeof(string)) return string.Format(Texts[n % Texts.Length], n);
            if (u == typeof(bool)) return true;
            if (u.IsEnum)
            {
                var values = Enum.GetValues(u);
                return Convert.ToInt64(values.GetValue(values.Length - 1));
            }
            if (u == typeof(int) || u == typeof(long) || u == typeof(short) || u == typeof(byte)) return n % 7 + 2;
            if (u == typeof(double) || u == typeof(float)) return n % 5 + 0.125;
            if (u == typeof(decimal)) return n % 5 + 0.25m;
            if (u == typeof(DateTime) || u == typeof(DateTimeOffset)) return "2026-12-07T10:00:00Z";
            if (u == typeof(DateOnly)) return "2026-12-07";
            if (u == typeof(Guid)) return new Guid(n, 1, 2, [3, 4, 5, 6, 7, 8, 9, 10]).ToString();
            if (u == typeof(JsonElement) || u == typeof(object) || typeof(JsonNode).IsAssignableFrom(u))
                return new JsonObject { ["any"] = new JsonArray(1, "two") };
            if (DictionaryValue(u) is { } dv) return depth > 4 ? new JsonObject() : new JsonObject { ["key " + n] = Value(dv, depth + 1) };
            if (Element(u) is { } ev) return depth > 4 ? new JsonArray() : new JsonArray(Value(ev, depth + 1), Value(ev, depth + 1));
            return depth > 5 ? null : Object(u, depth + 1);
        }
    }

    static Type? DictionaryValue(Type t) =>
        t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() is var g
            && (g == typeof(IDictionary<,>) || g == typeof(IReadOnlyDictionary<,>)))?.GetGenericArguments()[1];

    static Type? Element(Type t) =>
        t == typeof(string) ? null : t.IsArray ? t.GetElementType()
        : t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    // ── the field tables ──────────────────────────────────────────────────────────────────────────────────────────

    public const string Begin = "<!-- fields:begin -->", End = "<!-- fields:end -->";

    /// <summary>The Markdown field tables of a type and every record type inside it, from its JSON contract.</summary>
    public static string Tables(Type root, JsonSerializerOptions o, string rootNote)
    {
        var sb = new StringBuilder();
        var queue = new Queue<Type>([root]);
        var seen = new HashSet<Type> { root };
        while (queue.TryDequeue(out var t))
        {
            var info = o.GetTypeInfo(t);
            sb.Append("\n### `").Append(NameOf(t)).Append('`').Append(t == root ? " (" + rootNote + ")" : "").Append("\n\n");
            sb.Append("| Field | Type |\n|---|---|\n");
            foreach (var p in info.Properties.Where(p => !p.IsExtensionData && !Ignored(p)))
                sb.Append("| `").Append(p.Name).Append("` | ").Append(TypeText(p.PropertyType, o, queue, seen))
                  .Append(p.Set == null ? " (written, not read)" : "").Append(" |\n");
            if (info.Properties.Any(p => p.IsExtensionData)) sb.Append("\nA field not listed here is kept as it is.\n");
        }
        return sb.ToString();
    }

    /// <summary>A field marked [JsonIgnore]: never written (its contract still lists it).</summary>
    static bool Ignored(JsonPropertyInfo p) =>
        p.AttributeProvider?.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true)
            .Cast<System.Text.Json.Serialization.JsonIgnoreAttribute>().Any(a => a.Condition == System.Text.Json.Serialization.JsonIgnoreCondition.Always) == true;

    static string NameOf(Type t) => t.IsNested ? NameOf(t.DeclaringType!) + "." + t.Name : t.Name;

    static string TypeText(Type t, JsonSerializerOptions o, Queue<Type> queue, HashSet<Type> seen)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return TypeText(inner, o, queue, seen) + " or null";
        if (t == typeof(string)) return "text";
        if (t == typeof(bool)) return "true or false";
        if (t.IsEnum)
            return "whole number (" + string.Join(", ", Enum.GetValues(t).Cast<object>().Select(v => Convert.ToInt64(v) + " = " + v)) + ")";
        if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)) return "whole number";
        if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return "number";
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return "date and time (ISO 8601)";
        if (t == typeof(DateOnly)) return "day (yyyy-MM-dd)";
        if (t == typeof(Guid)) return "text (a GUID)";
        if (t == typeof(JsonElement) || t == typeof(object) || typeof(JsonNode).IsAssignableFrom(t)) return "any JSON";
        if (DictionaryValue(t) is { } dv) return "map of text to " + TypeText(dv, o, queue, seen);
        if (Element(t) is { } ev) return "list of " + TypeText(ev, o, queue, seen);
        if (seen.Add(t)) queue.Enqueue(t);
        return "`" + NameOf(t) + "`";
    }

    /// <summary>A format doc with its field tables written in.</summary>
    public static string WithTables(string doc, string tables)
    {
        int a = doc.IndexOf(Begin, StringComparison.Ordinal), b = doc.IndexOf(End, StringComparison.Ordinal);
        if (a < 0 || b < a) throw new InvalidOperationException("no field markers");
        return doc[..(a + Begin.Length)] + "\n" + tables + "\n" + doc[b..];
    }

    /// <summary>A side file's <c>SideKind&lt;T&gt;</c>, found by its name.</summary>
    public static object KindObject(string name) =>
        typeof(SideStore).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(SideKind<>))
            .Select(f => f.GetValue(null)!)
            .First(k => (string)k.GetType().GetProperty("Name")!.GetValue(k)! == name);
}
