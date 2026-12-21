using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Editing;

namespace Ogive.Features.Editing;

/// <summary>One line of an edit history: the start, a step done, or a step undone (shown faint, it can be redone).
/// Clicking it goes to the state right after that step.</summary>
public sealed partial class EditRow(EditGroup group, int doneCount, string text, string whenText, bool done, bool current) : ObservableObject
{
    public EditGroup Group { get; } = group;
    /// <summary>How many steps are done at this line (0: the start).</summary>
    public int DoneCount { get; } = doneCount;
    public string Text { get; } = text;
    public string WhenText { get; } = whenText;
    public bool Done { get; } = done;
    public bool Undone => !Done;
    public bool Current { get; } = current;
    public bool HasWhen => WhenText.Length > 0;
    public string Spoken => Current ? Loc.F("Editing.RowNow", Text) : Done ? Text : Loc.F("Editing.RowUndone", Text);
    public override string ToString() => Spoken;
}

/// <summary>The history of one thing with its own undo: an open load, a sheet's file, Make it yours, the barrel planner.</summary>
public sealed partial class EditGroup(EditHistoryViewModel owner, EditOwner source) : ObservableObject
{
    public EditOwner Source { get; } = source;
    public string Name => Source.Name;
    public ObservableCollection<EditRow> Rows { get; } = [];
    [ObservableProperty] bool _canUndo;
    [ObservableProperty] bool _canRedo;
    [ObservableProperty] string _countText = "";
    public string UndoName => Loc.F("Editing.UndoIn", Name);
    public string RedoName => Loc.F("Editing.RedoIn", Name);

    [RelayCommand] void Undo() => owner.Step(this, -1);
    [RelayCommand] void Redo() => owner.Step(this, 1);
}

/// <summary>The Edit history sheet. Every open load and every sheet with steps to take back is a
/// group, newest step last, with the start of its history at the top; clicking a line undoes or redoes to it (through
/// the owner's own undo, so its sheet shows the change). The "what if" copy's choices are here too when one is shown.
/// The sheet changes nothing by itself: each click is the same as that many presses of Undo or Redo.</summary>
public sealed partial class EditHistoryViewModel : ObservableObject
{
    /// <summary>What has a history now (the shell lists them).</summary>
    public Func<IReadOnlyList<EditOwner>> Owners { get; set; } = () => [];
    public Action<string>? Say { get; set; }
    /// <summary>The "what if" choices (the shell's).</summary>
    public Action? StartWhatIf { get; set; }
    public Action? KeepWhatIf { get; set; }
    public Action? ThrowAwayWhatIf { get; set; }
    public Action? CompareWhatIf { get; set; }
    /// <summary>The shown load is a "what if" copy (null: not one): the name of the load it is a copy of.</summary>
    public Func<string?> WhatIfOf { get; set; } = () => null;
    public Func<bool> HasLoad { get; set; } = () => false;

    public ObservableCollection<EditGroup> Groups { get; } = [];
    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _isEmpty = true;
    [ObservableProperty] bool _isWhatIf;
    [ObservableProperty] bool _canStartWhatIf;
    [ObservableProperty] string _whatIfText = "";

    public bool HasGroups => !IsEmpty;
    partial void OnIsEmptyChanged(bool value) => OnPropertyChanged(nameof(HasGroups));

    public void Open()
    {
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void Relocalize() { if (IsOpen) Refresh(); }

    /// <summary>Reads every history again (a step was taken here or anywhere else).</summary>
    public void Refresh()
    {
        Groups.Clear();
        foreach (var o in Owners())
        {
            var done = o.Done;
            var undone = o.Undone;
            var g = new EditGroup(this, o) { CanUndo = done.Count > 0, CanRedo = undone.Count > 0 };
            g.CountText = Loc.F("Editing.Steps", Format.Number(done.Count, 0), Format.Number(undone.Count, 0));
            g.Rows.Add(new EditRow(g, 0, Loc.T("Editing.Start"), "", true, done.Count == 0));
            for (int i = 0; i < done.Count; i++)
                g.Rows.Add(new EditRow(g, i + 1, done[i].What, When(done[i].When), true, i == done.Count - 1));
            for (int j = 0; j < undone.Count; j++)
                g.Rows.Add(new EditRow(g, done.Count + j + 1, undone[j].What, When(undone[j].When), false, false));
            Groups.Add(g);
        }
        IsEmpty = Groups.Count == 0;
        string? of = WhatIfOf();
        IsWhatIf = of != null;
        WhatIfText = of != null ? Loc.F("WhatIf.Banner", of) : "";
        CanStartWhatIf = of == null && HasLoad();
    }

    static string When(DateTime t) => t.ToString("T", Loc.Culture);

    /// <summary>Goes to the state right after the row's step (the start: before every step).</summary>
    [RelayCommand]
    public void Go(EditRow? row)
    {
        if (row == null) return;
        row.Group.Source.GoTo(row.DoneCount);
        Say?.Invoke(row.DoneCount == 0 ? Loc.F("Editing.BackToStart", row.Group.Name) : Loc.F("Editing.NowAt", row.Text));
        Refresh();
    }

    internal void Step(EditGroup group, int by)
    {
        if (by < 0) group.Source.Undo(); else group.Source.Redo();
        Refresh();
    }

    [RelayCommand] void WhatIf() { StartWhatIf?.Invoke(); Refresh(); }
    [RelayCommand] void Keep() { KeepWhatIf?.Invoke(); Refresh(); }
    [RelayCommand] void ThrowAway() { ThrowAwayWhatIf?.Invoke(); Refresh(); }
    [RelayCommand] void Compare() => CompareWhatIf?.Invoke();
}
