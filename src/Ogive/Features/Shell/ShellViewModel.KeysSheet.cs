using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>The keyboard sheet's filter box, Copy and Print. Kept apart from the
/// shell's main file, which draws the sheet's columns from <see cref="ShortcutsShown"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The words the keyboard sheet's filter box holds; empty shows every line.</summary>
    [ObservableProperty] string _shortcutFilter = "";

    /// <summary>The sheet's groups with only the lines the filter keeps.</summary>
    public IReadOnlyList<ShortcutGroup> ShortcutsShown => Shortcuts.Filter(ShortcutGroups, ShortcutFilter);

    /// <summary>No line answers the filter (the sheet says so).</summary>
    public bool ShortcutsNone => ShortcutsShown.All(g => g.Lines.Count == 0);

    /// <summary>How many lines the filter keeps, said politely to a screen reader; empty while there is no filter.</summary>
    public string ShortcutCount
    {
        get
        {
            if (Shortcuts.Words(ShortcutFilter).Count == 0) return "";
            int n = ShortcutsShown.Sum(g => g.Lines.Count(l => l.Keys.Count > 0));
            return n == 0 ? Loc.T("KeysR79.None") : Loc.F("KeysR79.Count", n);
        }
    }

    /// <summary>The filter holds a word (its count line shows).</summary>
    public bool ShortcutFiltered => Shortcuts.Words(ShortcutFilter).Count > 0;

    /// <summary>What the filter box shows while it is empty.</summary>
    /// <summary>The example is the system's own Save (⌘S on the Mac).</summary>
    public string ShortcutFilterHint => Loc.T(Mac ? "KeysR79.FilterHintMac" : "KeysR79.FilterHint");

    partial void OnShortcutFilterChanged(string value) => RaiseShortcuts();

    partial void OnShortcutsOpenChanged(bool value) { if (!value && ShortcutFilter.Length > 0) ShortcutFilter = ""; }

    void RaiseShortcuts()
    {
        OnPropertyChanged(nameof(ShortcutsShown));
        OnPropertyChanged(nameof(ShortcutColumns));
        OnPropertyChanged(nameof(ShortcutsNone));
        OnPropertyChanged(nameof(ShortcutCount));
        OnPropertyChanged(nameof(ShortcutFiltered));
    }

    /// <summary>The filter box is to take the keys (Ctrl+F, ⌘F on the Mac, inside the sheet).</summary>
    public event Action? FocusShortcutFilter;

    public void StartShortcutFilter() { if (ShortcutsOpen) FocusShortcutFilter?.Invoke(); }

    /// <summary>Esc while the filter holds words empties it (true); an empty filter lets Esc close the sheet.</summary>
    public bool EscapeShortcutFilter()
    {
        if (ShortcutFilter.Length == 0) return false;
        ShortcutFilter = "";
        return true;
    }

    /// <summary>The lines shown, as text to paste (what each does, a tab, its keys).</summary>
    public string ShortcutsText() => Shortcuts.Text(Loc.T("Keys.Title"), ShortcutsShown);

    [RelayCommand]
    public async Task CopyShortcuts()
    {
        if (ShortcutsNone) { Say(Loc.T("Shell.NothingToCopyYet")); return; }
        if (Host == null) return;
        await Host.CopyTextAsync(ShortcutsText());
        Say(Loc.T("KeysR79.Copied"));
    }

    /// <summary>Prints the lines shown as the card prints: the PDF in a temp folder of its own, handed to the system.</summary>
    [RelayCommand]
    public async Task PrintShortcuts()
    {
        if (ShortcutsNone) { Say(Loc.T("KeysR79.NothingToPrint")); return; }
        var groups = ShortcutsShown;
        string title = Loc.T("Keys.Title");
        var paper = Features.Card.CardPapers.Parse(Prefs.CardPaper);
        try
        {
            string path = Features.Card.CardPdf.PrintPath(Format.FileName(title) + ".pdf");
            await Task.Run(() => ShortcutsPdf.Write(title, groups, path, paper));   // off the screen's thread
            switch (Features.Card.CardPrinter.Print(path))
            {
                case Features.Card.PrintResult.Printed: Say(Loc.T("Card.SentToPrinter")); break;
                case Features.Card.PrintResult.Opened: Say(Loc.T("Card.OpenedToPrint")); break;
                default: SayProblem(Loc.T("Card.CouldNotPrint")); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem(Loc.F("Card.CouldNotPrint0", Trouble.Reason(e)), e); }
    }
}
