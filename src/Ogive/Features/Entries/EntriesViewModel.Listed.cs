using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Features.Entries;

/// <summary>The filters over the list, as in GMP's database lists, and what can be done to every cartridge they list at
/// once, as in GMP's caliber database: one datasheet link for all, and "(SAAMI)" off the ends of the names.</summary>
public sealed partial class EntriesViewModel
{
    readonly Dictionary<string, IReadOnlyList<ColumnFilterViewModel>> _filters;

    /// <summary>The filters of the kind shown: a cartridge's standard, type and origin; a bullet's maker, caliber and
    /// weight; a powder's maker (13.15). Each kind keeps its own while the sheet is open.</summary>
    public IReadOnlyList<ColumnFilterViewModel> Filters => _filters.TryGetValue(Table, out var f) ? f : [];
    public bool HasFilters => Filters.Count > 0;

    /// <summary>13.18: the app's kept filters (null: none kept, every opening starts at All). Kept
    /// per kind and column, so each kind starts as it was left.</summary>
    public DbFilterPrefs? FilterPrefs { get; private set; }

    /// <summary>The "Remember my settings" tick under the filters, where the filters are kept.</summary>
    public bool HasRememberFilters => FilterPrefs != null && HasFilters;

    /// <summary>Keeps every filter in <paramref name="prefs"/> ("caliber.standard", "projectile.mname", …) and takes what
    /// is kept there now. The shell calls it once, with its own store.</summary>
    public void KeepFilters(DbFilterPrefs prefs)
    {
        FilterPrefs = prefs;
        foreach (var (table, filters) in _filters)
            foreach (var f in filters) f.Keep(prefs, table + "." + f.Column);
        OnPropertyChanged(nameof(FilterPrefs));
        OnPropertyChanged(nameof(HasRememberFilters));
    }
    /// <summary>Cartridges are shown: the changes for all listed are theirs.</summary>
    public bool IsCartridges => Table == "caliber";
    /// <summary>How many the list shows.</summary>
    public string ListedText => Loc.F("Entries.Filter.Listed", Rows.Count.ToString(Loc.Culture));
    bool Filtered => HasFilters && Filters.Any(f => f.IsActive);

    /// <summary>A bullet's filter changed: the ones after it offer only what it lets through (the
    /// calibers of the makers ticked, the weights of those makers and calibers), then the list follows.</summary>
    void FilterChanged(int from)
    {
        if (IsOpen && Read(Table) is { } all) LoadFilters(all, from);
        FilterChanged();
    }

    /// <summary>The filters' groups, from the <paramref name="from"/>th on. A bullet's filters narrow each other in turn;
    /// the others each offer every value of the list.</summary>
    void LoadFilters(IReadOnlyList<UserEntry> all, int from, UserEntry? shown = null)
    {
        var filters = Filters;
        for (int i = 0; i < filters.Count; i++)
        {
            if (i >= from) filters[i].Load(all, shown);
            if (Table == "projectile" && filters[i].IsActive) all = [.. all.Where(filters[i].Accepts)];
        }
    }

    /// <summary>A bullet's caliber group: its caliber in inches to three places (GMP's caliber level, #.000), else its
    /// diameter in inches; blank without either.</summary>
    static string CaliberKey(UserEntry e)
    {
        double inch = GrtLoad.Val(e.Get("caliber").Trim());
        if (inch <= 0 && ProjectileInfo.From(e.Get) is { Diameter: > 0 } b) inch = b.Diameter / 25.4;
        return inch > 0 ? inch.ToString("0.000", CultureInfo.InvariantCulture) : "";
    }

    /// <summary>A bullet's weight group: its grains to 0.1 gr, as GMP's list shows it; blank without a weight.</summary>
    static string WeightKey(UserEntry e) => ProjectileInfo.From(e.Get) is { Grain: > 0 } b ? b.GrainText : "";

    /// <summary>A caliber group in the user's caliber unit, as GMP: "0.308 in" or "7.82 mm".</summary>
    string CaliberText(string inch)
    {
        var unit = _units["caliber", Quantity.Length];
        double m = GrtLoad.Val(inch) * UnitCatalog.Inch.Factor;
        return unit.FromBase(m).ToString(unit == UnitCatalog.Inch ? "0.000" : "0.00", Loc.Culture) + " " + Format.Label(unit);
    }

    /// <summary>A weight group in the user's bullet weight unit, as GMP: "168 gr" or "10.89 g".</summary>
    string WeightText(string grain)
    {
        var unit = _units["mp", Quantity.Mass];
        double kg = GrtLoad.Val(grain) * UnitCatalog.Grain.Factor;
        return unit.FromBase(kg).ToString(unit == UnitCatalog.Grain ? "0.#" : "0.00", Loc.Culture) + " " + Format.Label(unit);
    }

    /// <summary>As the name filter: while an entry has unsaved changes the list stays as it is.</summary>
    void FilterChanged()
    {
        if (!IsOpen || Dirty) return;
        Fill(_edit is { IsNew: false } e ? DbEntry.RowKey(Table, e.Entry) : null);
    }

    /// <summary>Puts the entry in hand back as stored, and the list as the name and the filters ask for it now.</summary>
    void DropEdits()
    {
        if (!Dirty) return;
        Revert();
        FilterChanged();
    }

    string NoneText(int all)
    {
        string q = Query.Trim();
        return q.Length > 0 && all > 0 ? Loc.F("Shell.NothingMatches0", q)
            : all > 0 && Filtered ? Loc.F("Entries.Filter.Listed", 0.ToString(Loc.Culture)) : Loc.T("Entries.Empty." + Table);
    }

    // ---- one link for all listed

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SubOpen)), NotifyPropertyChangedFor(nameof(MainEnabled))] bool _linkOpen;
    [ObservableProperty] string _linkText = "";
    [ObservableProperty] string _linkPrompt = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLinkProblem))] string _linkProblem = "";
    public bool HasLinkProblem => LinkProblem.Length > 0;
    partial void OnLinkTextChanged(string value) => LinkProblem = "";

    [RelayCommand]
    public async Task LinkListed()
    {
        if (SubOpen || _user == null || !IsCartridges || Rows.Count == 0 || !await MayLeaveAsync()) return;
        DropEdits();
        LinkText = "";
        LinkProblem = "";
        LinkPrompt = Loc.F("Entries.Filter.LinkAsk", Rows.Count.ToString(Loc.Culture));
        LinkOpen = true;
    }

    [RelayCommand] void CloseLink() => LinkOpen = false;

    [RelayCommand]
    public async Task UseLink()
    {
        if (!LinkOpen) return;
        string link = LinkText.Trim();
        // GMP's own rule: a web address, or the bare name of a file in the datasheet folder
        if (Datasheet.Resolve(link) is not { } source || source.Url == null && link.AsSpan().ContainsAny('/', '\\'))
        {
            LinkProblem = Loc.T("Entries.Filter.LinkBad");
            return;
        }
        var items = Rows.Select(r => r.Entry).Where(e => e.Get("cippdf").Trim() != link).ToList();
        int replaced = items.Count(e => e.Get("cippdf").Trim().Length > 0);
        string text = $"{LinkPrompt}\n{link}" + (replaced > 0 ? "\n\n" + Loc.F("Entries.Filter.LinkReplaces", replaced.ToString(Loc.Culture)) : "");
        LinkOpen = false;
        await ChangeListed(items, Loc.T("Entries.Filter.Link"), text, Loc.T("Shell.Save"), e => e.With("cippdf", link));
    }

    // ---- "(SAAMI)" off the names

    [RelayCommand]
    public async Task RemoveSuffixListed()
    {
        if (SubOpen || _user == null || !IsCartridges || Rows.Count == 0 || !await MayLeaveAsync()) return;
        DropEdits();
        if (Read(Table) is not { } all) return;
        // the standard of a name still tells two cartridges apart; a name its own standard already has is left alone
        var taken = all.Select(e => DbEntry.RowKey(Table, e)).ToHashSet();
        if (_library != null) taken.UnionWith(UserEntries.LibraryKeys(_library, Table, "", "SAAMI"));
        var items = new List<UserEntry>();
        int clashes = 0;
        foreach (var e in Rows.Select(r => r.Entry))
        {
            if (DbEntry.WithoutSaami(e.Get("standard"), e.Get("cipname")) is not { } bare) continue;
            if (taken.Add(DbEntry.RowKey(Table, e.With("cipname", bare)))) items.Add(e);
            else clashes++;
        }
        string left = clashes > 0 ? Loc.F("Entries.Filter.SuffixTaken", clashes.ToString(Loc.Culture)) : "";
        if (items.Count == 0 && clashes > 0) { Say(left); return; }
        string text = Loc.F("Entries.Filter.SuffixConfirm", items.Count.ToString(Loc.Culture)) + (clashes > 0 ? "\n\n" + left : "");
        await ChangeListed(items, Loc.T("Entries.Filter.Suffix"), text, Loc.T("Shell.Remove"),
            e => DbEntry.WithoutSaami(e.Get("standard"), e.Get("cipname")) is { } bare ? e.With("cipname", bare) : e);
    }

    /// <summary>Asks, then changes these entries in one write; the entry that was open stays open.</summary>
    async Task ChangeListed(List<UserEntry> items, string title, string text, string yes, Func<UserEntry, UserEntry> change)
    {
        if (_user is not { } user) return;
        if (items.Count == 0) { Say(Loc.T("Entries.Filter.Nothing")); return; }
        if (!await Ask(title.TrimEnd('…'), text, yes, Loc.T("Bore.Cancel"))) return;
        // the question can outlive the sheet, or the database it was asked about
        if (!IsOpen || _user != user || Table != "caliber") return;
        int count;
        try { count = user.UpdateMany(Table, items, change); }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntChangeYourDatabase0", Trouble.Reason(e)), e); return; }
        Say(Loc.F("Entries.Filter.Done", count.ToString(Loc.Culture)));
        string? key = _edit is { IsNew: false } open ? DbEntry.RowKey(Table, items.Any(open.Entry.SameAs) ? change(open.Entry) : open.Entry) : null;
        Show(Table, key);
        Changed();
    }
}
