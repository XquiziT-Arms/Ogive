using System.Collections;
using System.Reflection;
using Grt.Core;
using Ogive.Core.Editing;

namespace Ogive.Core;

/// <summary>The words of each of the load's undo steps, for the Edit history sheet, and the
/// "what if" scratch copy's link to its load. GMP's <see cref="LoadDocument"/> keeps the steps themselves (its own undo,
/// untouched); it does not say how many it holds, so the counts are read from its fields (a test pins their names) and the
/// words kept here follow them: a step GMP dropped at its limit drops here too.</summary>
public sealed partial class LoadSession
{
    readonly List<EditStep> _doneSteps = [], _undoneSteps = [];   // newest last, in step with GMP's undo and redo
    readonly Dictionary<long, List<(string, string)>> _pendingFields = [];
    long _seenVersion = -1;

    /// <summary>The load this one is a "what if" scratch copy of (null: an ordinary load). The scratch copy is never
    /// written over its load's file; keeping it puts its inputs into the load as one undo step.</summary>
    public LoadSession? WhatIfOf { get; set; }

    /// <summary>The load as it was when this "what if" copy began: Keep puts in only the sections the copy changed
    /// since.</summary>
    public System.Xml.Linq.XDocument? WhatIfBase { get; set; }

    /// <summary>The hash of the load's file as Ogive last read or wrote it (null: not known). A save asks before writing
    /// over a file whose hash is no longer this one.</summary>
    public string? DiskHash { get; private set; }

    /// <summary>Notes the file's hash now (or the one given, a recovered draft's).</summary>
    public void NoteDisk(string? hash = null)
    {
        if (Path is not { } p) return;
        DiskHash = hash ?? OutsideCopies.Hash(p, Store.LoadHistory.MaxLoadBytes);
    }

    /// <summary>The steps that can be undone, oldest first.</summary>
    public IReadOnlyList<EditStep> DoneSteps { get { SyncSteps(); return _doneSteps.ToList(); } }

    /// <summary>The steps that can be redone, the next one first.</summary>
    public IReadOnlyList<EditStep> UndoneSteps { get { SyncSteps(); return _undoneSteps.AsEnumerable().Reverse().ToList(); } }

    static readonly FieldInfo? UndoField = typeof(LoadDocument).GetField("_undo", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? RedoField = typeof(LoadDocument).GetField("_redo", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? LastVersionField = typeof(LoadDocument).GetField("_lastVersion", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? DepthField = typeof(LoadDocument).GetField("_stepDepth", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo? StepBeforeField = typeof(LoadDocument).GetField("_stepBefore", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>True when GMP's undo can be counted (the test that pins the field names checks this).</summary>
    internal static bool CanCountSteps => UndoField?.GetValue(LoadDocument.CreateEmpty()) is ICollection && RedoField?.GetValue(LoadDocument.CreateEmpty()) is ICollection
        && LastVersionField?.FieldType == typeof(long) && DepthField?.FieldType == typeof(int) && StepBeforeField != null;

    (int Undo, int Redo, long Last, bool Open) Counts()
    {
        if (UndoField?.GetValue(Doc) is ICollection u && RedoField?.GetValue(Doc) is ICollection r && LastVersionField?.GetValue(Doc) is long last)
        {
            bool open = DepthField?.GetValue(Doc) is int depth && depth > 0 && StepBeforeField?.GetValue(Doc) != null;
            return (u.Count, r.Count, last, open);
        }
        // the fields are not there (a GMP that renamed them): one step either way is all that can be said
        return (Doc.CanUndo ? Math.Max(1, _doneSteps.Count) : 0, Doc.CanRedo ? Math.Max(1, _undoneSteps.Count) : 0, _seenVersion, false);
    }

    void NoteField(string section, string name)
    {
        if (section.Length == 0) return;   // an undo, a redo or a reload: no step of its own
        if (LastVersionField?.GetValue(Doc) is not long v) return;
        if (!_pendingFields.TryGetValue(v, out var list)) _pendingFields[v] = list = [];
        if (list.Count < 50) list.Add((section, name));
    }

    /// <summary>Brings the words in step with GMP's counts: a step started since the last look gets its words (the
    /// inputs it changed), one still open (a drag) waits, and the lists are cut or filled to GMP's counts.</summary>
    void SyncSteps()
    {
        var (undo, redo, last, open) = Counts();
        if (_seenVersion < 0) _seenVersion = Math.Min(last, _pendingFields.Count > 0 ? _pendingFields.Keys.Min() - 1 : last);
        long upTo = open ? last - 1 : last;
        if (upTo > _seenVersion)
        {
            for (long v = _seenVersion + 1; v <= upTo; v++)
            {
                if (_pendingFields.Remove(v, out var fields)) _doneSteps.Add(new EditStep(StepWords.OfLoad(fields), DateTime.Now));
                else if (v == upTo) _doneSteps.Add(new EditStep(Loc.T("Editing.LoadChanged"), DateTime.Now));
            }
            _seenVersion = upTo;
            if (_doneSteps.Count >= undo) _undoneSteps.Clear();   // a new step clears the redo
        }
        Fit(_doneSteps, undo);
        Fit(_undoneSteps, redo);
    }

    static void Fit(List<EditStep> steps, int count)
    {
        while (steps.Count > count) steps.RemoveAt(0);   // GMP dropped its oldest steps (its limit, a reload)
        while (steps.Count < count) steps.Insert(0, new EditStep(Loc.T("Editing.LoadChanged"), DateTime.Now));
    }

    void StepMoved(bool undoing)
    {
        var (from, to) = undoing ? (_doneSteps, _undoneSteps) : (_undoneSteps, _doneSteps);
        var step = from.Count > 0 ? from[^1] : new EditStep(Loc.T("Editing.LoadChanged"), DateTime.Now);
        if (from.Count > 0) from.RemoveAt(from.Count - 1);
        to.Add(step);
        SyncSteps();
    }
}
