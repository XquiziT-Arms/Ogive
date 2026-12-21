using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Typo;

/// <summary>A "checked, it's right" mark is a write to the typo-checks side file, so it can be taken
/// back and put back like every other sheet's steps (header buttons and the edit history). Only the mark moves; the load
/// is never touched.</summary>
public sealed partial class TypoViewModel
{
    public bool CanUndo => _book?.CanUndo ?? false;
    public bool CanRedo => _book?.CanRedo ?? false;

    [RelayCommand]
    public void Undo() => StepMarks(undo: true);

    [RelayCommand]
    public void Redo() => StepMarks(undo: false);

    void StepMarks(bool undo)
    {
        if (_book == null) return;
        Exception? problem = null;
        bool moved = undo ? _book.Undo(out problem) : _book.Redo(out problem);
        if (!moved && problem != null) SayProblem?.Invoke(Loc.T("Typo.NotWritten"), problem);
        Rebuild();
        if (moved) Say?.Invoke(Loc.T(undo ? "Editing.Undone" : "Editing.Redone"));
    }

    /// <summary>The header's Undo and Redo follow the marks' steps.</summary>
    void ShowSteps()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }
}
