using System.Text.RegularExpressions;
using Grt.Core;

namespace Ogive.Core;

/// <summary>Gordon's Reloading Tool's own settings file, <c>GordonsReloadingTool.cfg</c>, only
/// read. GMP has no reader for it (GMP keeps its own session.json and never touches the cfg), so this small one is
/// Ogive's and is fuzzed (tests/Ogive.Tests/FileFuzz/MoveInFuzzTests). The format: UTF-8
/// text, a header line <c>[GordonsReloadingTool][version][CFG]</c>, then <c>Key = value</c> lines with untyped values;
/// junk lines are skipped. The values are only text: <see cref="UnitSet.Parse"/> (GMP's) reads ValueUnits.</summary>
public sealed partial class GordonsCfg
{
    public const string FileName = "GordonsReloadingTool.cfg";

    /// <summary>Far more than the real file (about 250 lines, 30 KB); a bigger file is not a cfg.</summary>
    public const long MaxBytes = 4L << 20;

    /// <summary>A value longer than this is cut (ColorPreset lines are the longest, under 2 KB).</summary>
    public const int MaxValue = 64 * 1024;

    readonly Dictionary<string, string> _values;

    GordonsCfg(string version, Dictionary<string, string> values) => (Version, _values) = (version, values);

    /// <summary>The version in the header (text, as written).</summary>
    public string Version { get; }

    /// <summary>How many keys were read.</summary>
    public int Count => _values.Count;

    /// <summary>The first value written under <paramref name="key"/> (case ignored), or null.</summary>
    public string? Get(string key) => _values.TryGetValue(key, out var v) ? v : null;

    [GeneratedRegex(@"^\[GordonsReloadingTool\]\[([^\]\r\n]{0,64})\]\[CFG\]", RegexOptions.CultureInvariant)]
    private static partial Regex Header();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyRx();

    /// <summary>The file at <paramref name="path"/>, or null when it is missing or is not a cfg of Gordon's Reloading
    /// Tool (no header). Reads only. Throws IOException and UnauthorizedAccessException when it can't be read.</summary>
    public static GordonsCfg? Read(string path)
    {
        if (!File.Exists(path)) return null;
        return Parse(BoundedFile.ReadAllText(path, MaxBytes));
    }

    /// <summary>The text of a cfg, or null when it has no header. Never throws.</summary>
    public static GordonsCfg? Parse(string text)
    {
        var lines = text.TrimStart('\uFEFF').Split('\n');
        int first = 0;
        while (first < lines.Length && lines[first].Trim().Length == 0) first++;
        if (first == lines.Length) return null;
        var m = Header().Match(lines[first].TrimStart('﻿', ' ', '\t'));
        if (!m.Success) return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = first + 1; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            int eq = line.IndexOf('=');
            if (eq <= 0 || line.Contains('\0')) continue;
            string key = line[..eq].Trim();
            if (!KeyRx().IsMatch(key)) continue;   // a junk line ("UnitConvWinHeigh  t = " in the real sample)
            string value = line[(eq + 1)..].Trim();
            if (value.Length > MaxValue) value = value[..MaxValue];
            values.TryAdd(key, value);
        }
        return new GordonsCfg(m.Groups[1].Value, values);
    }
}
