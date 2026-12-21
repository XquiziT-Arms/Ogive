using CommunityToolkit.Mvvm.Input;

namespace Ogive.Features.Yours;

/// <summary>Every change made here can be taken back and put back. The shell keeps the steps (a
/// change is a prefs save that changed what this sheet shows); the header's buttons ask it.</summary>
public sealed partial class YoursViewModel
{
    public Func<bool> CanUndoStep { get; set; } = () => false;
    public Func<bool> CanRedoStep { get; set; } = () => false;
    public Action? UndoStep { get; set; }
    public Action? RedoStep { get; set; }

    public bool CanUndo => CanUndoStep();
    public bool CanRedo => CanRedoStep();

    [RelayCommand]
    public void Undo() { StopCapture(); UndoStep?.Invoke(); ShowSteps(); }

    [RelayCommand]
    public void Redo() { StopCapture(); RedoStep?.Invoke(); ShowSteps(); }

    /// <summary>The header's Undo and Redo follow the steps kept.</summary>
    public void ShowSteps()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }
}
