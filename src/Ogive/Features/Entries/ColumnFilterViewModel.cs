using CommunityToolkit.Mvvm.ComponentModel;
using Grt.Core;
using Ogive.Design;

namespace Ogive.Features.Entries;

/// <summary>One value of a column in a filter's list: ticked, the entries that hold it are listed.</summary>
public sealed class FilterChoice(ColumnFilterViewModel owner, string key, string name, int count) : ObservableObject
{
    internal string Key { get; } = key;
    public string Name { get; } = name;
    public string Text { get; } = $"{name} ({count.ToString(Loc.Culture)})";
    public bool IsOn { get => owner.IsOn(Key); set => owner.Set(Key, value); }
    internal void Changed() => OnPropertyChanged(nameof(IsOn));
    public override string ToString() => Text;
}

/// <summary>A filter on one column of the list of entries, as GMP's database lists have it: a tick per value the entries
/// hold, all on at first. The values left out are kept, so one that turns up later is listed (see
/// <see cref="NewGroupsTicked"/>). The cartridges' columns name themselves (<c>Entries.Col.*</c>); 13.15
/// adds the bullets' maker, caliber and weight and the powders' maker, each with its own heading, the value it groups by,
/// the words a group shows (a number in the user's unit) and the order of the groups (by size).</summary>
/// <param name="column">The entry's column (a cartridge's standard, type, origin), or a name for a worked-out group.</param>
/// <param name="header">The heading's key; null: <c>Entries.Col.</c> and the column.</param>
/// <param name="value">What an entry is grouped by; null: the column's text.</param>
/// <param name="name">The words a group shows, from its key; null: its commonest spelling.</param>
/// <param name="order">The groups by this number (calibers, weights); null: by name.</param>
public sealed class ColumnFilterViewModel(string column, Action changed, string? header = null, Func<UserEntry, string>? value = null,
    Func<string, string>? name = null, Func<string, double>? order = null) : ObservableObject
{
    /// <summary>A group the list did not show before (a caliber that comes back when another maker is
    /// ticked) comes in ticked, as everything not unticked does. A tester may ask for new groups to come in unticked while
    /// the filter leaves something out: then make this false (each filter can also be built with its own value).</summary>
    public const bool NewGroupsTickedAtFirst = true;

    readonly HashSet<string> _off = [];
    DbFilterPrefs? _prefs;
    string _key = "";

    /// <summary>13.18: the filter's groups left out are kept in <paramref name="prefs"/> under
    /// <paramref name="key"/> ("projectile.mname"), so the sheet opened again starts as the user left it in this run (or
    /// the last one, with "Remember my settings"). Takes what is kept there now.</summary>
    internal void Keep(DbFilterPrefs prefs, string key)
    {
        (_prefs, _key) = (prefs, key);
        Restore();
    }

    /// <summary>The sheet opens: the groups left out as kept (<see cref="Keep"/>); without a store, everything listed
    /// again (before 13.18, every opening).</summary>
    internal void Restore()
    {
        if (_prefs == null) { Reset(); return; }
        _off.Clear();
        _off.UnionWith(_prefs.Get(_key));
        foreach (var c in Choices) c.Changed();
        Show();
    }

    public string Column { get; } = column;
    /// <summary>A group the list did not show before comes in ticked (true), or unticked while this filter leaves something
    /// out (false).</summary>
    public bool NewGroupsTicked { get; init; } = NewGroupsTickedAtFirst;
    public string Header => Loc.T(header ?? "Entries.Col." + Column);
    public IReadOnlyList<FilterChoice> Choices { get; private set; } = [];
    /// <summary>Some entries are left out.</summary>
    public bool IsActive => Choices.Any(c => _off.Contains(c.Key));
    /// <summary>All ticked, none, or (null) some.</summary>
    public bool? All
    {
        get => !IsActive ? true : Choices.Any(c => IsOn(c.Key)) ? null : false;
        set
        {
            // the box goes from "some" to all; it never sets "some" itself. As GMP, only the groups shown change: one the
            // other filters hide now keeps its tick for when it comes back
            foreach (var c in Choices)
                if (value == false) _off.Add(c.Key);
                else _off.Remove(c.Key);
            Notify();
        }
    }
    /// <summary>What the button says beside the column: "All", the one value listed, or how many of them.</summary>
    public string Summary
    {
        get
        {
            if (!IsActive) return Loc.T("Entries.Filter.All");
            var on = Choices.Where(c => IsOn(c.Key)).ToList();
            return on.Count == 1 ? on[0].Name : $"{on.Count.ToString(Loc.Culture)} / {Choices.Count.ToString(Loc.Culture)}";
        }
    }
    /// <summary>What a screen reader hears: the column and what is listed.</summary>
    public string Spoken => $"{Header}: {Summary}";
    /// <summary>The hover tip, the column's whole heading on its own line (the button trims it: Russian
    /// "Происхождение" ran 38 past a third of the column) and what is listed under it.</summary>
    public string Tip => $"{Header}\n{Summary}";

    public bool Accepts(UserEntry entry) => _off.Count == 0 || IsOn(KeyOf(entry));
    internal bool IsOn(string key) => !_off.Contains(key);
    internal void Set(string key, bool on) { if (on ? _off.Remove(key) : _off.Add(key)) Notify(); }

    string ValueOf(UserEntry entry) => (value != null ? value(entry) : entry.Get(Column)).Trim();
    string KeyOf(UserEntry entry) => ValueOf(entry).ToUpperInvariant();

    /// <summary>The values these entries hold, by name or by size, the blank one last; what was left out stays so, but for
    /// the value of <paramref name="shown"/>.</summary>
    internal void Load(IReadOnlyList<UserEntry> all, UserEntry? shown = null)
    {
        var before = Choices.Select(c => c.Key).ToHashSet();
        bool narrowed = IsActive;
        var groups = all.GroupBy(KeyOf)
            .Select(g => (g.Key, Name: g.Key.Length == 0 ? Loc.T("Entries.Filter.Blank")
                : name != null ? name(g.Key) : g.GroupBy(ValueOf).MaxBy(n => n.Count())!.Key, Count: g.Count()))
            .OrderBy(c => c.Key.Length == 0);
        var sorted = (order != null ? groups.ThenBy(c => c.Key.Length == 0 ? 0 : order(c.Key))
            : groups.ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (!NewGroupsTicked && narrowed)
            foreach (var c in sorted) if (!before.Contains(c.Key)) _off.Add(c.Key);
        // the entry just saved or copied is listed, and the kept filter follows (13.18)
        if (shown != null && _off.Remove(KeyOf(shown))) _prefs?.Set(_key, _off);
        Choices = [.. sorted.Select(c => new FilterChoice(this, c.Key, c.Name, c.Count))];
        OnPropertyChanged(nameof(Choices));
        Show();
    }

    /// <summary>Everything listed again, without telling the list (it is about to be filled) or the kept filters.</summary>
    internal void Reset() { _off.Clear(); foreach (var c in Choices) c.Changed(); Show(); }

    void Notify()
    {
        _prefs?.Set(_key, _off);
        foreach (var c in Choices) c.Changed();
        Show();
        changed();
    }

    void Show()
    {
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(All));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Spoken));
        OnPropertyChanged(nameof(Tip));
    }
}
