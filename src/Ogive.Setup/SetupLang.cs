using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Ogive.Setup;

/// <summary>The words Setup and the Explorer preview show, read from Ogive's own language files
/// (embedded as Ogive.Lang.&lt;code&gt;.json, as in Ogive). The language is the one picked in Ogive (its prefs.json), else
/// the system's, matched as Ogive matches it (a parity test holds <see cref="Match"/> to Ogive's <c>Loc.Match</c>). Only
/// the "Win." keys are kept; a key missing in a language is English.</summary>
public sealed class SetupLang
{
    const string Prefix = "Win.";
    readonly Dictionary<string, string> _texts;
    readonly Dictionary<string, string> _english;

    public string Code { get; }
    public CultureInfo Culture { get; }

    SetupLang(string code, Dictionary<string, string> texts, Dictionary<string, string> english)
    {
        (Code, _texts, _english) = (code, texts, english);
        try { Culture = CultureInfo.GetCultureInfo(code switch { "pt-br" => "pt-BR", "pt" => "pt-PT", "es" => "es-ES", "zh" => "zh-CN", _ => code }); }
        catch (CultureNotFoundException) { Culture = CultureInfo.InvariantCulture; }
    }

    /// <summary>The language codes the assembly holds files for.</summary>
    public static IReadOnlyList<string> Codes(Assembly assembly) =>
        assembly.GetManifestResourceNames().Where(n => n.StartsWith("Ogive.Lang.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n["Ogive.Lang.".Length..^".json".Length]).OrderBy(c => c, StringComparer.Ordinal).ToList();

    /// <summary>The shipped language closest to a system language, by Ogive's rule: es-MX is Latin American Spanish,
    /// pt-BR is Brazilian, Norwegian of either kind is bokmål, anything not shipped is English.</summary>
    public static string Match(CultureInfo system, IReadOnlyCollection<string> codes)
    {
        string name = system.Name.ToLowerInvariant(), two = system.TwoLetterISOLanguageName.ToLowerInvariant();
        if (two == "es") return name is "es" or "es-es" ? "es" : "es-419";
        if (two == "pt") return name == "pt-br" ? "pt-br" : "pt";
        if (two is "no" or "nn") return "nb";
        return codes.Contains(two) ? two : "en";
    }

    /// <summary>The words in <paramref name="picked"/> (Ogive's setting; empty follows <paramref name="system"/>).</summary>
    public static SetupLang Load(Assembly assembly, string? picked, CultureInfo system)
    {
        var codes = Codes(assembly);
        string code = picked is { Length: > 0 } && codes.Contains(picked) ? picked : Match(system, codes);
        var english = Read(assembly, "en");
        return new(code, code == "en" ? english : Read(assembly, code), english);
    }

    static Dictionary<string, string> Read(Assembly assembly, string code)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = assembly.GetManifestResourceStream("Ogive.Lang." + code + ".json");
        if (stream == null) return texts;
        try
        {
            using var doc = JsonDocument.Parse(stream);
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.StartsWith(Prefix, StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.String) texts[p.Name] = p.Value.GetString()!;
        }
        catch (JsonException) { }
        return texts;
    }

    public string T(string key) => _texts.TryGetValue(key, out var s) || _english.TryGetValue(key, out s) ? s : key;

    public string F(string key, params object?[] args) => string.Format(Culture, T(key), args);

    /// <summary>What Ogive's prefs.json says about the language and the units; defaults when it is missing or damaged.
    /// Read bounded: the file is the user's.</summary>
    public static (string Language, bool Imperial) ReadPrefs(string? path)
    {
        try
        {
            if (path == null || !File.Exists(path) || new FileInfo(path).Length > 1 << 20) return ("", true);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 });
            string lang = doc.RootElement.TryGetProperty("Language", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() ?? "" : "";
            bool imperial = !doc.RootElement.TryGetProperty("Imperial", out var i) || i.ValueKind != JsonValueKind.False;
            return (lang.Length <= 35 ? lang : "", imperial);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { return ("", true); }
    }

    /// <summary>Where Ogive keeps prefs.json on Windows (<c>AppPaths.DataFolder</c>, without the OGIVE_DATA override,
    /// which is for tests and must never steer what an uninstall removes).</summary>
    public static string DataFolder(string appData) => Path.Combine(appData, "Ogive");
}
