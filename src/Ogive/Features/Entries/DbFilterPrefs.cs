using CommunityToolkit.Mvvm.ComponentModel;

namespace Ogive.Features.Entries;

/// <summary>13.18: the filters of Your entries as the user left them, for the run of
/// Ogive. The sheet closed and opened again (from the Library, the search box, New entry, another database chosen) starts
/// with the same groups unticked; a new start has every filter at All, unless "Remember my settings"
/// (<see cref="Remember"/>, one tick for every filter, off at first) is ticked: then prefs.json keeps them for the next
/// start (<see cref="Core.Prefs.DbFilters"/>).</summary>
/// <remarks>Kept per kind and column ("projectile.mname") as the unticked groups, not the ticked ones, so a group new to
/// the list (an entry added, another database chosen) comes in ticked, as in GMP's <c>DbFilterPrefs</c>. One for the app
/// (the shell's). Ogive changes language without a restart, so nothing is needed for GMP's "own restart" case; a profile
/// switch starts another person's Ogive, with that profile's own prefs file and its own tick.</remarks>
public sealed partial class DbFilterPrefs : ObservableObject
{
    readonly Dictionary<string, HashSet<string>> _off = new(StringComparer.Ordinal);

    /// <summary>"Remember my settings": the next start gets the filters back. Unticked, the next start is All again; this
    /// run keeps its filters.</summary>
    [ObservableProperty]
    bool _remember;

    partial void OnRememberChanged(bool value) => Changed?.Invoke();

    /// <summary>Something prefs.json keeps changed: the tick, or a filter while it is ticked.</summary>
    public event Action? Changed;

    /// <summary>The filter's unticked groups; empty for one at All.</summary>
    public IReadOnlyCollection<string> Get(string key) => _off.TryGetValue(key, out var off) ? off.ToList() : [];

    public void Set(string key, IEnumerable<string> off)
    {
        var now = off.ToHashSet(StringComparer.Ordinal);
        if (_off.TryGetValue(key, out var was) ? was.SetEquals(now) : now.Count == 0) return;
        if (now.Count == 0) _off.Remove(key);
        else _off[key] = now;
        if (Remember) Changed?.Invoke();
    }

    /// <summary>The start: the filters prefs.json kept (only with Remember); none → every filter at All. A key or group
    /// that makes no sense is left out.</summary>
    public void Load(bool remember, IReadOnlyDictionary<string, List<string>>? saved)
    {
        _off.Clear();
        if (remember)
            foreach (var (key, off) in Core.Prefs.CleanFilters(saved) ?? new Dictionary<string, List<string>>()) _off[key] = off.ToHashSet(StringComparer.Ordinal);
        Remember = remember;
    }

    /// <summary>For prefs.json: the unticked groups, sorted; null at All, or when they are not to be kept
    /// (<paramref name="keep"/>: Remember).</summary>
    public Dictionary<string, List<string>>? Saved(bool keep) =>
        !keep || _off.Count == 0 ? null
        : _off.OrderBy(p => p.Key, StringComparer.Ordinal)
            .ToDictionary(p => p.Key, p => p.Value.Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
}
