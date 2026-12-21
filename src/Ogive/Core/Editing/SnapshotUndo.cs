using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core.Editing;

/// <summary>An undo of whole states, for what keeps no file of its own to step back in (Make it
/// yours' prefs, the barrel planner's lines). Each step keeps the state before it and its words.</summary>
public sealed class SnapshotUndo<T>(int maxSteps = 100)
{
    readonly List<(T State, EditStep Step)> _undo = [], _redo = [];

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The steps that can be undone, oldest first.</summary>
    public IReadOnlyList<EditStep> Done => _undo.Select(u => u.Step).ToList();
    /// <summary>The steps that can be redone, the next one first.</summary>
    public IReadOnlyList<EditStep> Undone => _redo.AsEnumerable().Reverse().Select(u => u.Step).ToList();

    /// <summary>A change is about to be made: <paramref name="before"/> is the state it starts from.</summary>
    public void Push(T before, string what)
    {
        _undo.Add((before, new EditStep(what, DateTime.Now)));
        if (_undo.Count > maxSteps) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>The state to go back to (the current one is kept for redo); default when there is nothing to undo.</summary>
    public bool TryUndo(T current, out T state) => Move(_undo, _redo, current, out state);
    public bool TryRedo(T current, out T state) => Move(_redo, _undo, current, out state);

    static bool Move(List<(T State, EditStep Step)> from, List<(T State, EditStep Step)> to, T current, out T state)
    {
        state = default!;
        if (from.Count == 0) return false;
        var (s, step) = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((current, step));
        state = s;
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}

/// <summary>Puts one load's inputs into another as one undo step, through GMP's own document edits (keeping a
/// "what if" copy, a recovered draft). The load's view state (config) is left as it is.</summary>
public static class LoadMerge
{
    /// <summary>The sections of <paramref name="from"/> written into <paramref name="into"/> (each only when it differs).
    /// With <paramref name="since"/> (a "what if" copy's load as it was when the copy began), only the sections the copy
    /// changed go in, so a change made in the load's own tab meanwhile stays. True when anything
    /// changed.</summary>
    public static bool Into(LoadDocument into, XDocument from, XDocument? since = null)
    {
        var sections = from.Root?.Element("InnerBallistikInput")?.Elements().Where(e => e.Name.LocalName != "config").ToList() ?? [];
        if (since?.Root?.Element("InnerBallistikInput") is { } was)
            sections = sections.Where(e => was.Element(e.Name) is not { } before || !XNode.DeepEquals(before, e)).ToList();
        bool before = into.Changed;
        long stamp = Stamp(into);
        using (into.UndoStep())
            foreach (var section in sections) into.ReplaceSection(section);
        return Stamp(into) != stamp || into.Changed != before;
    }

    static long Stamp(LoadDocument doc) => doc.Xml.ToString(SaveOptions.DisableFormatting).GetHashCode();
}
