using System.Runtime.Versioning;
using System.Text.Json;

namespace Ogive.Setup;

/// <summary>The part of the user's registry (HKEY_CURRENT_USER) Setup reads and writes. Keys are paths below
/// HKCU (<c>Software\Classes\.grtload</c>), names "" for a key's default value; values are strings or 32-bit numbers.
/// Setup never touches HKEY_LOCAL_MACHINE, so it never needs admin.</summary>
public interface IRegistry
{
    object? Get(string key, string name);
    void Set(string key, string name, object value);
    void DeleteValue(string key, string name);
    void DeleteTree(string key);
    bool Exists(string key);
    /// <summary>True when the key is there with no values and no subkeys.</summary>
    bool IsEmpty(string key);
}

/// <summary>A registry in memory, for the tests and for <c>--simulate</c> (saved as JSON between runs). Names and keys
/// are compared without case, as Windows does.</summary>
public sealed class MemoryRegistry : IRegistry
{
    readonly SortedDictionary<string, SortedDictionary<string, object>> _keys = new(StringComparer.OrdinalIgnoreCase);

    static string Clean(string key) => key.Trim('\\');

    public IEnumerable<string> Keys => _keys.Keys;
    public IReadOnlyDictionary<string, object> Values(string key) =>
        _keys.TryGetValue(Clean(key), out var v) ? v : new SortedDictionary<string, object>();

    public object? Get(string key, string name) => _keys.TryGetValue(Clean(key), out var v) && v.TryGetValue(name, out var o) ? o : null;

    public void Set(string key, string name, object value)
    {
        if (value is not (string or int)) throw new ArgumentException("string or int", nameof(value));
        key = Clean(key);
        // every parent exists as well, as in the real registry
        for (int i = key.IndexOf('\\'); i > 0; i = key.IndexOf('\\', i + 1))
            if (!_keys.ContainsKey(key[..i])) _keys[key[..i]] = new(StringComparer.OrdinalIgnoreCase);
        if (!_keys.TryGetValue(key, out var values)) _keys[key] = values = new(StringComparer.OrdinalIgnoreCase);
        values[name] = value;
    }

    public void DeleteValue(string key, string name) { if (_keys.TryGetValue(Clean(key), out var v)) v.Remove(name); }

    public void DeleteTree(string key)
    {
        key = Clean(key);
        foreach (var k in _keys.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            _keys.Remove(k);
    }

    public bool Exists(string key) => _keys.ContainsKey(Clean(key));

    public bool IsEmpty(string key)
    {
        key = Clean(key);
        return _keys.TryGetValue(key, out var v) && v.Count == 0 && !_keys.Keys.Any(k => k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public string ToJson() => JsonSerializer.Serialize(_keys.ToDictionary(k => k.Key, k => k.Value.ToDictionary(v => v.Key,
        v => v.Value is int n ? (object)new Dictionary<string, int> { ["dword"] = n } : v.Value)), new JsonSerializerOptions { WriteIndented = true });

    public static MemoryRegistry FromJson(string json)
    {
        var r = new MemoryRegistry();
        using var doc = JsonDocument.Parse(json);
        foreach (var key in doc.RootElement.EnumerateObject())
        {
            r._keys[key.Name] = new(StringComparer.OrdinalIgnoreCase);
            foreach (var v in key.Value.EnumerateObject())
                r._keys[key.Name][v.Name] = v.Value.ValueKind == JsonValueKind.Object ? v.Value.GetProperty("dword").GetInt32() : v.Value.GetString() ?? "";
        }
        return r;
    }
}

/// <summary>The real thing: HKEY_CURRENT_USER, 64-bit view.</summary>
[SupportedOSPlatform("windows")]
public sealed class WinRegistry : IRegistry
{
    static Microsoft.Win32.RegistryKey Root => Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Registry64);

    public object? Get(string key, string name)
    {
        using var root = Root;
        using var k = root.OpenSubKey(key);
        return k?.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            string s => s, int n => n, _ => null,
        };
    }

    public void Set(string key, string name, object value)
    {
        using var root = Root;
        using var k = root.CreateSubKey(key, true);
        k.SetValue(name, value, value is int ? Microsoft.Win32.RegistryValueKind.DWord : Microsoft.Win32.RegistryValueKind.String);
    }

    public void DeleteValue(string key, string name)
    {
        using var root = Root;
        using var k = root.OpenSubKey(key, true);
        k?.DeleteValue(name, false);
    }

    public void DeleteTree(string key)
    {
        using var root = Root;
        root.DeleteSubKeyTree(key, false);
    }

    public bool Exists(string key)
    {
        using var root = Root;
        using var k = root.OpenSubKey(key);
        return k != null;
    }

    public bool IsEmpty(string key)
    {
        using var root = Root;
        using var k = root.OpenSubKey(key);
        return k != null && k.ValueCount == 0 && k.SubKeyCount == 0;
    }
}
