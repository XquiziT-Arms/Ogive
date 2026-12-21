using Ogive.Core.Editing;

namespace Ogive.Core.Store;

/// <summary>The words of each undo step, for the Edit history sheet, and the check that the file
/// on disk is still the one this book last read or wrote before it writes again.</summary>
public sealed partial class SideBook<T>
{
    readonly List<EditStep> _doneSteps = [], _undoneSteps = [];   // in step with _undo and _redo (newest last)
    string? _onDisk;   // the hash of the file as last read or written here; null when there was none

    public string KindName => _kind.Name;

    /// <summary>The steps that can be undone, oldest first.</summary>
    public IReadOnlyList<EditStep> DoneSteps
    {
        get { lock (_gate) { Fresh(); return ReadOnly ? [] : Pad(_doneSteps, _undo.Count).ToList(); } }
    }

    /// <summary>The steps that can be redone, the next one first.</summary>
    public IReadOnlyList<EditStep> UndoneSteps
    {
        get { lock (_gate) { Fresh(); return ReadOnly ? [] : Pad(_undoneSteps, _redo.Count).AsEnumerable().Reverse().ToList(); } }
    }

    /// <summary>The copy kept of the file another program changed, the last time one was kept ("" when none was).</summary>
    public string OutsideCopy { get; private set; } = "";

    // the words always match the snapshots one for one; a step without words (none should be) reads as "Changed"
    static List<EditStep> Pad(List<EditStep> steps, int count)
    {
        while (steps.Count > count) steps.RemoveAt(0);
        while (steps.Count < count) steps.Insert(0, new EditStep(Loc.T("Editing.Changed"), DateTime.Now));
        return steps;
    }

    void Stepped(byte[] before, byte[] after)
    {
        _doneSteps.Add(new EditStep(StepWords.OfSide(before, after), DateTime.Now));
        while (_doneSteps.Count > MaxSteps) _doneSteps.RemoveAt(0);
        _undoneSteps.Clear();
    }

    void MoveStep(bool undoing)
    {
        var (from, to) = undoing ? (_doneSteps, _undoneSteps) : (_undoneSteps, _doneSteps);
        var step = from.Count > 0 ? from[^1] : new EditStep(Loc.T("Editing.Changed"), DateTime.Now);
        if (from.Count > 0) from.RemoveAt(from.Count - 1);
        to.Add(step);
    }

    void ClearSteps()
    {
        _doneSteps.Clear();
        _undoneSteps.Clear();
    }

    void NoteOnDisk() => _onDisk = OutsideCopies.Hash(File, SideStore.MaxBytes);

    /// <summary>Before a write: when the file is not the one last read or written here (another program, or a sync tool,
    /// changed or made it), a copy of it is kept beside it ("&lt;name&gt;.json.outside-&lt;time&gt;") and the shell is told
    /// (<see cref="OutsideCopies.Kept"/>; the book's <see cref="Notice"/> says it too). The write then goes ahead, so what
    /// is shown is what is on disk, and nothing is lost.</summary>
    /// Review, N3: a file that is there but cannot be hashed counts as changed and is kept too (a copy that fails
    /// stops the write), except one past <see cref="SideStore.MaxBytes"/>, which the store's own write sets aside as too big.
    void KeepOutsideCopy()
    {
        string file = File;
        if (!System.IO.File.Exists(file)) return;
        if (!OutsideCopies.Changed(file, _onDisk, SideStore.MaxBytes, out var now)) return;
        if (now == null && TooBig(file)) return;
        string copy = OutsideCopies.Keep(file);
        OutsideCopy = copy;
        Notice = Loc.F("Editing.OutsideKept", Loc.T("Store.Kind." + _kind.Name), Path.GetFileName(copy));
        OutsideCopies.Tell(Notice);
    }

    static bool TooBig(string file)
    {
        try { return new FileInfo(file).Length > SideStore.MaxBytes; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
