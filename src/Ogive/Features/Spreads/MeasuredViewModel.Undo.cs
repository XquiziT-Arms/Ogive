namespace Ogive.Features.Spreads;

/// <summary>A measured string's steps, taken back and put back from the Edit history.</summary>
public sealed partial class MeasuredViewModel
{
    internal void Undo() => Step(undo: true);
    internal void Redo() => Step(undo: false);

    void Step(bool undo)
    {
        if (_book == null) return;
        Exception? problem = null;
        bool moved = undo ? _book.Undo(out problem) : _book.Redo(out problem);
        if (!moved && problem != null) _sheet.SayProblem?.Invoke(Loc.T("Editing.NotWritten"), problem);
        Refresh();
    }
}
