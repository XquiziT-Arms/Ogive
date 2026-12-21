using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Ogive.Core;

/// <summary>Ogive's text in the language in use. Every language is one flat JSON file of key and text in Lang/,
/// built into the program; English (en.json) is the source and the fallback for a key a language lacks. The
/// language follows the system until one is picked (<see cref="Prefs.Language"/>), and changes while Ogive runs:
/// views bind through <c>{l:T Key}</c> and view models are told by <see cref="Changed"/>.
/// Until <see cref="Use"/> is called the language is English, so tests read the same text everywhere.</summary>
public static class Loc
{
    /// <summary>The languages Ogive ships, sorted by code: the ones GMP ships, with each one's own name.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Languages =
    [
        ("af", "Afrikaans"), ("cs", "Čeština"), ("da", "Dansk"), ("de", "Deutsch"), ("el", "Ελληνικά"), ("en", "English"),
        ("es", "Español (España)"), ("es-419", "Español (Latinoamérica)"), ("fi", "Suomi"), ("fr", "Français"),
        ("hr", "Hrvatski"), ("hu", "Magyar"), ("it", "Italiano"), ("ja", "日本語"), ("ko", "한국어"), ("nb", "Norsk bokmål"),
        ("nl", "Nederlands"), ("pl", "Polski"), ("pt", "Português (Portugal)"), ("pt-br", "Português (Brasil)"),
        ("ro", "Română"), ("ru", "Русский"), ("sk", "Slovenčina"), ("sl", "Slovenščina"), ("sv", "Svenska"),
        ("uk", "Українська"), ("zh", "中文（简体）"),
    ];

    const string Source = "en";
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    static readonly CultureInfo SystemUi = CultureInfo.CurrentUICulture, SystemFormats = CultureInfo.CurrentCulture;
    static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Loaded = new(StringComparer.Ordinal);
    static readonly IReadOnlyDictionary<string, string> Fallback = Read(Source);
    static IReadOnlyDictionary<string, string> _texts = Fallback;

    /// <summary>The code of the language in use.</summary>
    public static string Language { get; private set; } = Source;

    /// <summary>How numbers and dates are written: the system's own formats when it speaks the language in use,
    /// else that language's.</summary>
    public static CultureInfo Culture { get; private set; } = English;

    /// <summary>The language changed (never raised for the same language again).</summary>
    public static event Action? Changed;

    /// <summary>Switches to <paramref name="code"/>; empty or unknown follows the system's language.</summary>
    public static void Use(string? code)
    {
        bool picked = code is { Length: > 0 } && Languages.Any(l => l.Code == code);
        string lang = picked ? code! : Match(SystemUi);
        var culture = CultureFor(lang, picked);
        if (lang == Language && culture.Equals(Culture)) return;
        (Language, Culture, _texts) = (lang, culture, lang == Source ? Fallback : Read(lang));
        Changed?.Invoke();
        foreach (var o in Observers.ToArray()) o.Tell();
    }

    /// <summary>The shipped language closest to a system language: es-MX is Latin American Spanish, pt-BR is
    /// Brazilian, Norwegian of either kind is bokmål, anything not shipped is English.</summary>
    public static string Match(CultureInfo system)
    {
        string name = system.Name.ToLowerInvariant(), two = system.TwoLetterISOLanguageName.ToLowerInvariant();
        if (two == "es") return name is "es" or "es-es" ? "es" : "es-419";
        if (two == "pt") return name == "pt-br" ? "pt-br" : "pt";
        if (two is "no" or "nn") return "nb";
        return Languages.Any(l => l.Code == two) ? two : Source;
    }

    static CultureInfo CultureFor(string lang, bool picked)
    {
        // the system's regional formats belong with the system's language (de-CH writes 1’234.5)
        if (Match(SystemFormats) == lang && (!picked || Match(SystemUi) == lang)) return SystemFormats;
        try { return CultureInfo.GetCultureInfo(lang switch { "pt-br" => "pt-BR", "pt" => "pt-PT", "es" => "es-ES", "zh" => "zh-CN", _ => lang }); }
        catch (CultureNotFoundException) { return English; }
    }

    /// <summary>The text for <paramref name="key"/>. A key that isn't Ogive's is a programming mistake: it comes back
    /// as itself, which the language test catches.</summary>
    public static string T(string key) =>
        _texts.TryGetValue(key, out var s) || Fallback.TryGetValue(key, out s) ? s : key;

    /// <summary>The text for <paramref name="key"/> with its {0}, {1} … filled in, numbers by <see cref="Culture"/>.</summary>
    public static string F(string key, params object?[] args)
    {
        try { return string.Format(Culture, T(key), args); }
        catch (FormatException) { return string.Format(Culture, Fallback.GetValueOrDefault(key, key), args); }
    }

    /// <summary>Whether Ogive has <paramref name="key"/>.</summary>
    public static bool Has(string key) => Fallback.ContainsKey(key);

    /// <summary>Every key with its text in <paramref name="code"/> (as written: no English fallback).</summary>
    public static IReadOnlyDictionary<string, string> Texts(string code)
    {
        lock (Loaded) return Loaded.TryGetValue(code, out var t) ? t : Read(code);
    }

    static IReadOnlyDictionary<string, string> Read(string code)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(code, out var known)) return known;
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            using var stream = typeof(Loc).Assembly.GetManifestResourceStream($"Ogive.Lang.{code}.json");
            if (stream != null)
                using (var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
                    foreach (var p in doc.RootElement.EnumerateObject())
                        if (p.Value.ValueKind == JsonValueKind.String) texts[p.Name] = p.Value.GetString()!;
            return Loaded[code] = texts;
        }
    }

    // ---- live text for views ----

    static readonly List<Live> Observers = [];

    /// <summary>How many live texts are held (tests: the count stays flat as views come and go).</summary>
    internal static int Observing => Observers.Count;

    /// <summary>How many live texts of one key are held: a test's own count, which views of other tests coming and
    /// going on the same UI thread do not move.</summary>
    internal static int ObservingKey(string key) => Observers.Count(o => o.Key == key);

    /// <summary>The text for <paramref name="key"/> now and after every change of language.</summary>
    public static IObservable<string> Observe(string key) => new Text(key);

    sealed class Text(string key) : IObservable<string>
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            var live = new Live(key, observer);
            Observers.Add(live);
            live.Tell();
            return live;
        }
    }

    sealed class Live(string key, IObserver<string> observer) : IDisposable
    {
        public string Key => key;
        public void Tell() => observer.OnNext(T(key));
        public void Dispose() => Observers.Remove(this);
    }
}
