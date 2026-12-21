using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ogive.Features.Palette;

/// <summary>One line of the palette. Header is set on the first line of each group.</summary>
public sealed record PaletteItem(string Icon, string Title, string Subtitle, string Hint, string Group, Action Run)
{
    public string? Header { get; init; }
    /// <summary>The command's id in the command registry (kept in the recent commands); null for lines that
    /// are not commands (database lines, loads, tabs).</summary>
    public string? Id { get; init; }
    /// <summary>The command's keys ("Ctrl+N", "⌘N"), shown on every line; empty when it has none.</summary>
    public string Shortcut { get; init; } = "";
    /// <summary>English words a feature line is also found by ("switch profile"), as a
    /// registered command's aliases are.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];
    public bool HasHeader => Header != null;
    public bool HasSubtitle => Subtitle.Length > 0;
    public bool HasHint => Hint.Length > 0;
    public bool HasShortcut => Shortcut.Length > 0;
    /// <summary>A picker line's star, which adds the powder or bullet to the favourites or takes it away.</summary>
    public Action? Star { get; init; }
    public bool Starred { get; init; }
    public bool HasStar => Star != null;
    public void ToggleStar() => Star?.Invoke();
    /// <summary>A list row with no name of its own is read by its ToString: its title and subtitle, never a record
    /// dump, and its shortcut.</summary>
    public override string ToString() =>
        (HasSubtitle ? Title + ", " + Subtitle : Title) + (HasShortcut ? ", " + Loc.F("Commands.Shortcut", Shortcut) : "");
}

/// <summary>The command palette: one box that finds actions and, from the database, cartridges, bullets and powders.
/// Opened with a scope it becomes the picker for that one kind. Where its lines come from is the shell's business
/// (<see cref="Source"/>); this class only keeps the query, the list and the selection.</summary>
public sealed partial class PaletteViewModel : ObservableObject
{
    public ObservableCollection<PaletteItem> Items { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _query = "";
    [ObservableProperty] string _scope = "";
    [ObservableProperty] string _placeholder = "";
    [ObservableProperty] string _scopeLabel = "";
    [ObservableProperty] bool _hasScope;
    [ObservableProperty] int _selectedIndex;
    [ObservableProperty] bool _isEmpty;
    [ObservableProperty] string _emptyText = "";
    /// <summary>"Results: 12", read out by a screen reader as the list changes (a polite live region).</summary>
    [ObservableProperty] string _countText = "";
    /// <summary>The line the arrows moved to, by its name, read out politely by a screen reader; set
    /// only when the line changed, so a press that moves nothing says nothing.</summary>
    [ObservableProperty] string _movedText = "";
    /// <summary>The chosen line has a star, so the star key (<see cref="StarKey"/>) works on it.</summary>
    [ObservableProperty] bool _selectedHasStar;

    /// <summary>The star key in the box ("Ctrl+D", "⌘D" on the Mac): the window's pin key, which stars
    /// the chosen line while the box is open and does not pin.</summary>
    public static CommandChord StarChord { get; } = new(Avalonia.Input.Key.D);
    public string StarKey { get; } = StarChord.Text(OperatingSystem.IsMacOS());

    /// <summary>Gives the lines for a query and scope.</summary>
    public Func<string, string, IReadOnlyList<PaletteItem>> Source { get; set; } = (_, _) => [];
    /// <summary>What to say when a scope has no lines (no database).</summary>
    public Func<string, string, string> EmptyReason { get; set; } = (_, _) => Loc.T("Palette.NothingFound");

    public void Open(string scope = "")
    {
        Scope = scope;
        HasScope = scope.Length > 0;
        ScopeLabel = scope switch { "caliber" => Loc.T("Kinds.One.caliber"), "projectile" => Loc.T("Kinds.One.projectile"), "propellant" => Loc.T("Kinds.One.propellant"), "language" => Loc.T("Palette.Language"), _ => "" };
        Placeholder = scope switch
        {
            "caliber" => Loc.T("Palette.SearchCartridges"), "projectile" => Loc.T("Palette.SearchBullets"), "propellant" => Loc.T("Palette.SearchPowders"), "language" => Loc.T("Palette.SearchLanguages"),
            _ => Loc.T("Palette.SearchPowdersBulletsCartridgesAnd"),
        };
        Query = "";
        Rebuild();
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    /// <summary>The lines again for the same query (the database arrived while the box was open).</summary>
    public void Refresh()
    {
        // the line chosen with the arrows stays chosen when the list is read again (the database landing)
        string? chosen = SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex].Title : null;
        Rebuild();
        if (chosen != null && Items.Select((item, i) => (item, i)).FirstOrDefault(x => x.item.Title == chosen) is { item: not null } kept)
            SelectedIndex = kept.i;
    }

    /// <summary>Closed by the user without choosing (Escape, a click outside).</summary>
    public void Dismiss() { IsOpen = false; Dismissed(); }
    public Action Dismissed { get; set; } = () => { };

    partial void OnQueryChanged(string value) => Rebuild();

    void Rebuild()
    {
        Items.Clear();
        string? group = null;
        foreach (var item in Source(Query.Trim(), Scope))
        {
            Items.Add(item.Group != group ? item with { Header = item.Group } : item);
            group = item.Group;
        }
        SelectedIndex = Items.Count > 0 ? 0 : -1;
        OnSelectedIndexChanged(SelectedIndex);   // the same index on new lines: the star may differ
        MovedText = "";                          // new lines: the count is said; the next move says its line
        IsEmpty = Items.Count == 0;
        EmptyText = IsEmpty ? EmptyReason(Query.Trim(), Scope) : "";
        CountText = Loc.F("Commands.Count", Items.Count);
    }

    public void Move(int by)
    {
        if (Items.Count == 0) return;
        int was = SelectedIndex;
        SelectedIndex = ((SelectedIndex + by) % Items.Count + Items.Count) % Items.Count;
        if (SelectedIndex != was) MovedText = Items[SelectedIndex].ToString();
    }

    partial void OnSelectedIndexChanged(int value) => SelectedHasStar = value >= 0 && value < Items.Count && Items[value].HasStar;

    /// <summary>The star key stars the chosen line, or takes its star away; false when it has none.</summary>
    public bool StarSelected()
    {
        if (SelectedIndex < 0 || SelectedIndex >= Items.Count || !Items[SelectedIndex].HasStar) return false;
        Items[SelectedIndex].ToggleStar();
        return true;
    }

    public void RunSelected()
    {
        if (SelectedIndex < 0 || SelectedIndex >= Items.Count) return;
        Run(Items[SelectedIndex]);
    }

    public void Run(PaletteItem item)
    {
        Close();
        item.Run();
    }

    /// <summary>A line scored on its title first; when the title does not match, every word of the query
    /// found in its detail still finds it ("text size" finds Make it yours), ranked below every title match. Accents and
    /// case do not count. -1: no match.</summary>
    public static int Score(string title, string detail, string query)
    {
        int score = Score(title, query);
        if (score >= 0 || query.Trim().Length < 3 || detail.Length == 0) return score;
        var compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
        const System.Globalization.CompareOptions loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        string text = title + " " + detail;
        score = 1000;   // past any title match's score
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = compare.IndexOf(text, word, loose);
            if (at < 0) return -1;
            score += Math.Min(at, 50);
        }
        return score;
    }

    /// <summary>How well a query matches a title: every word must be found; earlier and word-start matches rank
    /// higher. Negative = no match.</summary>
    public static int Score(string title, string query)
    {
        if (query.Length == 0) return 0;
        int score = 0;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = title.IndexOf(word, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                // letters in order ("svas" finds "Save as")
                int i = 0;
                foreach (char c in title) if (i < word.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(word[i])) i++;
                if (i < word.Length) return -1;
                score += 40;
                continue;
            }
            score += at == 0 || title[at - 1] == ' ' ? at : at + 10;
        }
        return score;
    }
}
