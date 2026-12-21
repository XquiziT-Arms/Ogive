using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Bnp1List;

/// <summary>One User line a file brings: ticked = it comes in.</summary>
public sealed partial class ImportLineRow : ObservableObject
{
    internal ImportLineRow(Bnp1UserLineChange change)
    {
        Item = change;
        _bring = change.Suggested;
        Powder = change.Powder.ToString();
        Name = Bnp1Powders.LineName(change.Entry);
        Value = Words(change.Entry);
        Change = change.Old is { } old ? Loc.F("KolbeList.ImportReplaces", Words(old)) : Loc.T("Entry.New");
        Spoken = $"{Powder}, {Name}, {Value}, {Change}";
    }

    static string Words(Bnp1Entry e) => Bnp1Powders.BaseName(e.Base) + ", Ba " + Bnp1Powders.Show(e.Ba)
        + (e.Note is { } note ? ", " + note : "");   // a line that differs only in its note shows what changes

    public Bnp1UserLineChange Item { get; }
    public string Powder { get; }
    public string Name { get; }
    public string Value { get; }
    /// <summary>"New", or the user's own line it takes the place of.</summary>
    public string Change { get; }
    public string Spoken { get; }
    [ObservableProperty] bool _bring;
    public override string ToString() => Spoken;
}

/// <summary>The tick list of a User lines file, over the Kolbe powders list.
/// Each new or different line can be taken or left, or all at once; nothing is written before Import is pressed.</summary>
public sealed partial class ImportLinesModel : ObservableObject
{
    TaskCompletionSource<IReadOnlyList<Bnp1UserLineChange>?>? _ask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _from = "";
    [ObservableProperty] IReadOnlyList<ImportLineRow> _rows = [];
    public bool CanImport => Rows.Any(r => r.Bring);

    /// <summary>The lines ticked when Import is pressed; null when the user goes back.</summary>
    public async Task<IReadOnlyList<Bnp1UserLineChange>?> Ask(string file, IReadOnlyList<Bnp1UserLineChange> changes)
    {
        _ask?.TrySetResult(null);
        var ask = _ask = new TaskCompletionSource<IReadOnlyList<Bnp1UserLineChange>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        From = Loc.F("KolbeList.From", file);
        Rows = changes.Select(c => new ImportLineRow(c)).ToList();
        foreach (var row in Rows) row.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(CanImport));
        IsOpen = true;
        try { return await ask.Task; }
        finally
        {
            if (ReferenceEquals(_ask, ask)) { _ask = null; IsOpen = false; Rows = []; }
        }
    }

    [RelayCommand] public void All() { foreach (var r in Rows) r.Bring = true; }
    [RelayCommand] public void None() { foreach (var r in Rows) r.Bring = false; }
    [RelayCommand] public void Import() { if (CanImport) _ask?.TrySetResult(Rows.Where(r => r.Bring).Select(r => r.Item).ToList()); }
    [RelayCommand] public void Back() => _ask?.TrySetResult(null);
}
