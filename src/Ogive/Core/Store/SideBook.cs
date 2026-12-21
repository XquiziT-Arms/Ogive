using System.Text.Json;
using Ogive.Core.Editing;

namespace Ogive.Core.Store;

/// <summary>One side file in use, with its own undo. Read it once (<see cref="SideStore.Read{T}"/>), change it only
/// through <see cref="Change"/> (one undo step each, written at once), and undo and redo it. A change that cannot be written
/// is taken back, so what is shown is always what is on disk. A file that could not be read is never written
/// (<see cref="ReadOnly"/>). <see cref="Notice"/> is the calm sentence to say once about how the file was found.</summary>
public sealed partial class SideBook<T> : ISideSteps where T : SideDoc, new()
{
    readonly SideStore _store;
    readonly SideKind<T> _kind;
    readonly List<byte[]> _undo = [], _redo = [];
    // A book may be changed on a worker (History's keeps) while the screen reads it, so a change, an
    // undo, a redo and a read again after a replace run one at a time; a read of data that is fresh takes no lock
    readonly object _gate = new();
    volatile int _generation;   // SideStore.GenerationOf(File) when last read
    volatile T _data;

    /// <summary>The most undo steps kept.</summary>
    public const int MaxSteps = 200;

    public SideBook(SideStore store, SideKind<T> kind)
    {
        (_store, _kind) = (store, kind);
        _generation = SideStore.GenerationOf(store.PathOf(kind.Name));
        var read = store.Read(kind);
        _data = read.Data;
        Problem = read.Problem;
        DamagedCopy = read.DamagedCopy;
        Notice = NoticeFor(kind.Name, read.Problem, read.DamagedCopy, read.TooBig);
        NoteOnDisk();
    }

    /// <summary>The data as it is on disk. Change it only through <see cref="Change"/>.</summary>
    public T Data
    {
        get
        {
            if (SideStore.GenerationOf(File) != _generation) lock (_gate) Fresh();
            return _data;
        }
        private set => _data = value;
    }

    /// <summary>When the file was replaced from outside this book (an import, a restore: <see
    /// cref="SideStore.Replaced"/>), it is read again and the undo starts afresh (its steps were of the file before).</summary>
    void Fresh()
    {
        int now = SideStore.GenerationOf(File);
        if (now == _generation) return;
        if (!ReadOnly)
        {
            var read = _store.Read(_kind);
            _data = read.Data;   // before the generation, so a read that sees the new generation sees the new data
            _undo.Clear();
            _redo.Clear();
            ClearSteps();
            NoteOnDisk();
        }
        _generation = now;
    }
    public SideProblem Problem { get; }
    public string DamagedCopy { get; private set; }
    public bool ReadOnly => Problem == SideProblem.Unreadable;
    /// <summary>What to say about the file as it was found (null when all was well); a later write that finds a damaged file
    /// on disk sets it again.</summary>
    public string? Notice { get; private set; }
    public string File => _store.PathOf(_kind.Name);

    public bool CanUndo { get { lock (_gate) { Fresh(); return _undo.Count > 0 && !ReadOnly; } } }
    public bool CanRedo { get { lock (_gate) { Fresh(); return _redo.Count > 0 && !ReadOnly; } } }

    /// <summary>Raised after every change, undo and redo that was written.</summary>
    public event Action? Changed;

    /// <summary>Makes one change as one undo step and writes it. False (and nothing changed) when it could not be written;
    /// <paramref name="problem"/> is then the reason.</summary>
    public bool Change(Action<T> edit, out Exception? problem)
    {
        problem = null;
        if (ReadOnly) return false;
        lock (_gate)
        {
            Fresh();
            byte[] before = Snapshot(_data);
            var next = Restore(before);
            edit(next);
            _kind.Tidy(next);
            byte[] after = Snapshot(next);
            if (after.AsSpan().SequenceEqual(before)) return true;   // nothing changed: no step
            if (!Write(next, out problem)) return false;
            _undo.Add(before);
            if (_undo.Count > MaxSteps) _undo.RemoveAt(0);
            _redo.Clear();
            Stepped(before, after);
            Data = next;
        }
        Changed?.Invoke();
        return true;
    }

    public bool Change(Action<T> edit) => Change(edit, out _);

    public bool Undo(out Exception? problem) => Step(_undo, _redo, out problem);
    public bool Redo(out Exception? problem) => Step(_redo, _undo, out problem);
    public bool Undo() => Undo(out _);
    public bool Redo() => Redo(out _);

    bool Step(List<byte[]> from, List<byte[]> to, out Exception? problem)
    {
        problem = null;
        lock (_gate)
        {
            Fresh();
            if (from.Count == 0 || ReadOnly) return false;
            var target = Restore(from[^1]);
            if (!Write(target, out problem)) return false;
            to.Add(Snapshot(_data));
            from.RemoveAt(from.Count - 1);
            MoveStep(ReferenceEquals(from, _undo));
            Data = target;
        }
        Changed?.Invoke();
        return true;
    }

    bool Write(T data, out Exception? problem)
    {
        problem = null;
        try
        {
            KeepOutsideCopy();   // A file changed by another program is kept beside, never silently written over
            string aside = _store.Write(_kind, data);
            if (aside.Length > 0)
            {
                DamagedCopy = aside;
                Notice = Loc.F(SideStore.IsTooBigCopy(aside) ? "Store.TooBigReplaced" : "Store.DamagedReplaced", Loc.T("Store.Kind." + _kind.Name), Path.GetFileName(aside), MegaBytes);   // what is shown was written in its place
            }
            NoteOnDisk();
            return true;
        }
        catch (Exception e) when (Trouble.IsFileProblem(e))
        {
            Trouble.Log("writing " + _kind.Name, e);
            problem = e;
            return false;
        }
    }

    static string MegaBytes => Format.Number(SideStore.MaxBytes >> 20, 0);

    static byte[] Snapshot(T data) => JsonSerializer.SerializeToUtf8Bytes(data, SideStore.Json);
    T Restore(byte[] bytes)
    {
        var t = JsonSerializer.Deserialize<T>(bytes, SideStore.Json) ?? new T();
        _kind.Tidy(t);
        return t;
    }

    /// <summary>The sentence for a side file found damaged or unreadable: what happened and where the damaged file is kept.</summary>
    public static string? NoticeFor(string name, SideProblem problem, string damagedCopy, bool tooBig = false)
    {
        string what = Loc.T("Store.Kind." + name);
        string kept = Path.GetFileName(damagedCopy);
        return problem switch
        {
            // Past the size limit is said as too big, never as damaged (its content was not looked at)
            SideProblem.FromBak when tooBig => Loc.F("Store.TooBigFromBak", what, kept, MegaBytes),
            SideProblem.Empty when tooBig => Loc.F("Store.TooBigEmpty", what, kept, MegaBytes),
            SideProblem.Restored => Loc.F("Store.RestoredFromBak", what, Path.GetFileName(SideStore.BakOf(name + ".json"))),
            SideProblem.FromBak => Loc.F("Store.DamagedFromBak", what, kept),
            SideProblem.Salvaged => Loc.F("Store.DamagedSalvaged", what, kept),
            SideProblem.Empty => Loc.F("Store.DamagedEmpty", what, kept),
            SideProblem.Unreadable => Loc.F("Store.Unreadable", what),
            _ => null,
        };
    }
}
