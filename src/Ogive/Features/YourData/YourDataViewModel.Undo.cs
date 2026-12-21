namespace Ogive.Features.YourData;

/// <summary>The backup settings' steps, taken back and put back from the Edit history.</summary>
public sealed partial class YourDataViewModel
{
    internal void UndoSettings() => StepSettings(undo: true);
    internal void RedoSettings() => StepSettings(undo: false);

    void StepSettings(bool undo)
    {
        if (_prefs == null) return;
        Exception? problem = null;
        bool moved = undo ? _prefs.Undo(out problem) : _prefs.Redo(out problem);
        if (!moved && problem != null) SayProblem?.Invoke(Loc.T("Editing.NotWritten"), problem);
        if (IsOpen) ShowBackups();
    }
}
