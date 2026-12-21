using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Entries;

/// <summary>Several entries at once: Ctrl (⌘ on a Mac)+click adds or drops one, Shift+click and
/// Shift+arrows take a stretch of the list. The editor closes while two or more are selected; they can be deleted or
/// duplicated, each in one write.</summary>
public sealed partial class EntriesViewModel
{
    /// <summary>Where a stretch starts (the row selected last on its own) and the row it reaches.</summary>
    EntryRow? _anchor, _lead;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoneSelected))] bool _hasSeveral;
    [ObservableProperty] string _severalText = "";

    /// <summary>The row the last Shift+arrow or click reached: the keys stay on it.</summary>
    internal EntryRow? Lead => _lead;

    List<UserEntry> SelectedEntries => [.. Rows.Where(r => r.IsSelected).Select(r => r.Entry)];

    /// <summary>Adds the row to the selection, or takes it out. The last one selected stays.</summary>
    public async Task Toggle(EntryRow row)
    {
        if (SubOpen || row.IsSelected && Rows.Count(r => r.IsSelected) == 1) return;
        if (!await MayLeaveAsync() || !Rows.Contains(row)) return;
        var marked = Rows.Where(r => r.IsSelected).ToHashSet();
        if (!marked.Remove(row)) marked.Add(row);
        Mark(marked, row, row);
    }

    /// <summary>Selects from the row a stretch starts at to this one.</summary>
    public async Task ExtendTo(EntryRow row)
    {
        if (SubOpen || !await MayLeaveAsync() || Rows.IndexOf(row) is not (>= 0 and var to)) return;
        var start = _anchor != null && Rows.Contains(_anchor) ? _anchor : Rows.FirstOrDefault(r => r.IsSelected) ?? row;
        int from = Rows.IndexOf(start);
        Mark([.. Rows.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1)], start, row);
    }

    /// <summary>Shift+Up (-1) and Shift+Down (+1).</summary>
    public async Task ExtendBy(int step)
    {
        int at = _lead == null ? -1 : Rows.IndexOf(_lead);
        if (at >= 0 && at + step >= 0 && at + step < Rows.Count) await ExtendTo(Rows[at + step]);
    }

    /// <summary>Every entry the list shows.</summary>
    public async Task SelectAll()
    {
        if (SubOpen || Rows.Count == 0 || !await MayLeaveAsync() || Rows.Count == 0) return;
        Mark([.. Rows], Rows[0], Rows[^1]);
    }

    void Mark(HashSet<EntryRow> marked, EntryRow anchor, EntryRow lead)
    {
        if (marked.Count < 2) { Edit(marked.FirstOrDefault()); return; }
        Edit(null);
        foreach (var r in Rows) r.IsSelected = marked.Contains(r);
        (_anchor, _lead) = (anchor, lead);
        HasSeveral = true;
        ShowSeveralText();
    }

    void ShowSeveralText() => SeveralText = HasSeveral ? Loc.F("Entries.Several.Selected", Rows.Count(r => r.IsSelected).ToString(Loc.Culture)) : "";

    /// <summary>A copy of each selected entry under a free name; the copies are selected then.</summary>
    [RelayCommand]
    public void DuplicateSeveral()
    {
        if (SubOpen || !HasSeveral || _user == null) return;
        var entries = SelectedEntries;
        if (UserEntries.DuplicateProblem(_user, Table, entries) is { } problem) { Say(problem); return; }
        try
        {
            var copies = UserEntries.Duplicate(_user, Table, entries);
            Say(Loc.F("Entries.Several.Copied", copies.Count.ToString(Loc.Culture)));
            Show(Table, DbEntry.RowKey(Table, copies[0]));
            var keys = copies.Select(c => DbEntry.RowKey(Table, c)).ToHashSet();
            if (Rows.Where(r => keys.Contains(DbEntry.RowKey(Table, r.Entry))).ToList() is { Count: > 1 } rows) Mark([.. rows], rows[0], rows[^1]);
            Changed();
        }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntSaveToYourDatabase", Trouble.Reason(e)), e); }
    }

    /// <summary>Asks once, then deletes every selected entry in one write.</summary>
    [RelayCommand]
    public async Task DeleteSeveral()
    {
        if (SubOpen || !HasSeveral || _user is not { } user) return;
        string table = Table;
        var entries = SelectedEntries;
        if (!await Ask(Loc.F("Entries.Several.Delete", entries.Count.ToString(Loc.Culture)), Loc.T("Entries.Several.DeleteNote"),
                Loc.T("Entries.Delete"), Loc.T("Shell.KeepIt"))) return;
        // the question can outlive the sheet, or the database it was asked about
        if (!IsOpen || _user != user || Table != table) return;
        int count;
        try { count = user.DeleteMany(table, entries); }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntChangeYourDatabase0", Trouble.Reason(e)), e); return; }
        Say(Loc.F("Entries.Several.Deleted", count.ToString(Loc.Culture)));
        Show(table, null);
        Changed();
    }
}
