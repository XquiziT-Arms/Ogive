using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ogive.Features.Batch;

/// <summary>A recipe saved or deleted can be taken back and put back, as on every other sheet.</summary>
public sealed partial class BatchViewModel
{
    public bool CanUndo => _book?.CanUndo ?? false;
    public bool CanRedo => _book?.CanRedo ?? false;

    [RelayCommand]
    public void Undo() => StepRecipes(undo: true);

    [RelayCommand]
    public void Redo() => StepRecipes(undo: false);

    void StepRecipes(bool undo)
    {
        if (_book == null) return;
        Exception? problem = null;
        bool moved = undo ? _book.Undo(out problem) : _book.Redo(out problem);
        if (!moved && problem != null) SayProblem?.Invoke(Loc.T("Batch.CouldntSaveRecipe"), problem);
        FillRecipes();
        ShowSteps();
        if (moved) Say?.Invoke(Loc.T(undo ? "Editing.Undone" : "Editing.Redone"));
    }

    /// <summary>The header's Undo and Redo follow the recipes' steps.</summary>
    internal void ShowSteps()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }
}
