using System.Reflection;
using Avalonia.Media;

namespace Ogive.Core;

/// <summary>The fonts behind Inter, by name. Inter has no Japanese, Korean or Chinese, and what a system picks for
/// them by itself differs from one PC to the next (a missing glyph is drawn as a box). So the fonts every Windows,
/// macOS and common Linux install carries are named here, for the window and the load card alike, and the system's
/// own choice is only what is left when none of them has the glyph.</summary>
public static class Fonts
{
    static readonly string[] Japanese = ["Yu Gothic UI", "Meiryo UI", "Hiragino Sans", "Noto Sans CJK JP", "Noto Sans JP"];
    static readonly string[] Chinese = ["Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC"];
    static readonly string[] Korean = ["Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Noto Sans KR"];

    /// <summary>The families tried, in order, for a character Inter does not have. Japanese and Chinese share most
    /// of their characters and draw some of them differently, so the language in use goes first (Japanese when it
    /// is neither); Korean's own letters are in no other set, so its place does not matter.</summary>
    public static IReadOnlyList<string> Fallbacks(string? language)
    {
        string code = (language ?? "").ToLowerInvariant();
        var order = code.StartsWith("zh") ? new[] { Chinese, Japanese, Korean }
            : code.StartsWith("ko") ? [Korean, Japanese, Chinese]
            : [Japanese, Chinese, Korean];
        return [.. order.SelectMany(f => f), "Segoe UI", "Segoe UI Symbol"];
    }

    /// <summary>The language's own families (the first group of <see cref="Fallbacks"/>): Japanese for every
    /// language but Chinese and Korean.</summary>
    public static IReadOnlyList<string> Own(string? language)
    {
        string code = (language ?? "").ToLowerInvariant();
        return code.StartsWith("zh") ? Chinese : code.StartsWith("ko") ? Korean : Japanese;
    }

    public static FontManagerOptions Options(string? language) => new()
    {
        FontFallbacks = Of(language),
    };

    static FontFallback[] Of(string? language) =>
        [.. Fallbacks(language).Select(name => new FontFallback { FontFamily = new FontFamily(name) })];

    /// <summary>Avalonia reads the fallbacks once, when the app is built (<see cref="Options"/>), and has no way to
    /// change them later; Ogive changes language without a restart and the self-test and the shots tool measure every
    /// language in one run, so the font manager's list is replaced here for <paramref name="language"/>. False when
    /// there is no font manager yet or this Avalonia keeps the list elsewhere (the start language's list stays).</summary>
    public static bool Use(string? language)
    {
        try
        {
            var field = typeof(FontManager).GetField("_fontFallbacks", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || !field.FieldType.IsAssignableFrom(typeof(FontFallback[]))) return false;
            field.SetValue(FontManager.Current, Of(language));
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or TargetInvocationException or FieldAccessException or ArgumentException)
        {
            return false;   // no platform (plain unit tests) or a field that cannot be set
        }
    }

    static int _warned;
    /// <summary><see cref="Use"/> for the window's language switch: a false result (a future Avalonia that renames the
    /// field it sets) goes to the trace once, so it is not silent. Headless runs without
    /// fonts reach it too, which is why it is a trace line and nothing more.</summary>
    public static bool UseLogged(string? language)
    {
        bool ok = Use(language);
        if (!ok && Interlocked.Exchange(ref _warned, 1) == 0)
            System.Diagnostics.Trace.TraceWarning("Ogive fonts: the language's font fallback list could not be set on the font manager; the start language's list stays.");
        return ok;
    }

    /// <summary>The families the font manager tries now, in order (empty when they cannot be read).</summary>
    public static IReadOnlyList<string> InUse()
    {
        try
        {
            var field = typeof(FontManager).GetField("_fontFallbacks", BindingFlags.Instance | BindingFlags.NonPublic);
            return field?.GetValue(FontManager.Current) is IReadOnlyList<FontFallback> list ? [.. list.Select(f => f.FontFamily.Name)] : [];
        }
        catch (Exception e) when (e is InvalidOperationException or TargetInvocationException or FieldAccessException or ArgumentException)
        {
            return [];
        }
    }
}
