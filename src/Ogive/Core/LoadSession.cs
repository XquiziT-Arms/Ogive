using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One open load: GMP's <see cref="LoadDocument"/> plus live results. Every edit goes into the document the
/// way GMP writes it (same stored units, same link between overall length and seating depth), a snapshot is run through
/// GMP's engine off the caller's thread, and the newest result comes back through <see cref="Simulated"/>.
/// All members are called from one thread (the UI thread); <see cref="Simulated"/> is raised through the post
/// action given to the constructor.</summary>
public sealed partial class LoadSession : IDisposable
{
    readonly Action<Action> _post;
    readonly object _gate = new();
    long _generation, _shown;
    bool _running, _dirty, _disposed;
    readonly bool _live;
    XDocument? _next;
    Settings _settings;
    Settings? _nextSettings;

    /// <summary>With <paramref name="live"/> off the load is only edited, never run (an entry of the user's database
    /// held in a scratch load).</summary>
    public LoadSession(LoadDocument doc, Settings? settings = null, Action<Action>? post = null, bool live = true)
    {
        _live = live;
        Doc = doc;
        _settings = settings ?? new Settings();
        _post = post ?? (a => a());
        Doc.ValueChanged += OnValueChanged;
    }

    public LoadDocument Doc { get; }
    /// <summary>GMP's engine settings the load is run with. Setting them runs the load again.</summary>
    public Settings Settings
    {
        get => _settings;
        set
        {
            if (ReferenceEquals(_settings, value)) return;
            _settings = value;
            Recompute();
        }
    }
    /// <summary>GMP's BNP1 powder store, when the settings resolve through one: after a BNP1 result the load keeps
    /// its own seed, as in GMP, so the next save holds it.</summary>
    public Bnp1PowderStore? Bnp1Store { get; set; }
    public string? Path => Doc.Path;

    /// <summary>The newest result shown; null until the first one lands.</summary>
    public Simulation? Latest { get; private set; }

    /// <summary>The result of the newest change asked for has landed (on the post thread): nothing is still running
    /// behind <see cref="Latest"/>. The tests wait on this rather than on a time.</summary>
    internal bool UpToDate { get { lock (_gate) return _shown == _generation; } }

    /// <summary>An input changed: re-read what you show. Section and name say which; both are "" when anything may
    /// have changed (Undo, Redo).</summary>
    public event Action<string, string>? InputsChanged;
    /// <summary>The newest result, on the post thread. Stale results are never raised.</summary>
    public event Action<Simulation>? Simulated;

    public static LoadSession Open(string path, Settings? settings = null, Action<Action>? post = null) =>
        new(GrtLoadFile.Open(path), settings, post);

    public static LoadSession New(Settings? settings = null, Action<Action>? post = null) =>
        new(LoadDocument.CreateNew(), settings, post);

    public string Title
    {
        get
        {
            if (WhatIfOf is { } original) return Loc.F("WhatIf.Title", original.Title);   // A scratch copy
            if (Doc.Path != null) return System.IO.Path.GetFileNameWithoutExtension(Doc.Path);
            var cal = Text("caliber", "CaliberName");
            return cal.Length > 0 ? cal : Loc.T("Shell.UntitledLoad");
        }
    }

    // ── reading and writing inputs, in GMP's stored units ────────────────────────────────────────────────────

    /// <summary>The input in GMP's base unit of its quantity (m, bar, kg, °C, m³ …).</summary>
    public double GetBase(FieldDef f) => LoadEdit.GetBase(Doc, f);

    /// <summary>Writes the input from a base-unit value, then applies GMP's links.</summary>
    public void SetBase(FieldDef f, double value) => LoadEdit.SetBase(Doc, f, value);

    /// <summary>Writes the input as the user typed it: the value, GMP's links and, for one of the eleven
    /// inputs to verify, GMP's "User entered" mark. One undo step.</summary>
    public void SetTyped(FieldDef f, double value) => LoadEdit.SetTyped(Doc, f, value);

    /// <summary><see cref="SetTyped"/> for a value in the unit shown (<see cref="LoadEdit.SetTypedShown"/>).</summary>
    public void SetTypedShown(FieldDef f, double shown, UnitDef unit) => LoadEdit.SetTypedShown(Doc, f, shown, unit);

    /// <summary>GMP's ✓: the input's value as it is now is verified by the user (one undo step).</summary>
    public void Confirm(FieldDef f) { if (Verify.Applies(f)) Measured.Confirm(Doc, f.Section, f.Name); }

    /// <summary>GMP's ✕: takes the verification back; a typed-in value shows as typed in again.</summary>
    public void Unconfirm(FieldDef f) { if (Verify.Applies(f)) Measured.Unconfirm(Doc, f.Section, f.Name); }

    /// <summary>GMP's typing back the value shown: an unverified input becomes the user's own.</summary>
    public void Enter(FieldDef f) { if (Verify.Applies(f)) Measured.Enter(Doc, f.Section, f.Name); }

    public string Text(string section, string name) => Doc.Get(section, name) ?? "";

    /// <summary>Fills the load from a database entry with GMP's own <c>ReloadingDb.Apply</c>, then keeps the seating
    /// depth true to CBTO (with BBTO) or to the overall length, as GMP does after a pick. One undo step.</summary>
    public void ApplyFromDatabase(ReloadingDb db, string table, DbItem item)
    {
        using (Doc.UndoStep())
        {
            // GMP's two ways in: a user entry holds its own values, a library entry is read by its id
            if (item.User is { } entry) DbEntry.Apply(table, entry.Get, Doc);
            else db.Apply(table, item.Id, Doc);
            LoadEdit.KeepLengths(Doc);   // CBTO kept beside BBTO, else the overall length
        }
    }

    /// <summary>Several edits as one undo step (a scrub drag).</summary>
    public IDisposable UndoStep()
    {
        var inner = Doc.UndoStep();
        _editing++;
        return new Step(this, inner);
    }

    // A step opened here can span results (a drag), so "Why did it change" waits for its end
    int _editing;
    /// <summary>A step opened through <see cref="UndoStep"/> is still open (a drag is going on).</summary>
    public bool Editing => _editing > 0;
    /// <summary>The outermost step opened through <see cref="UndoStep"/> was closed.</summary>
    public event Action? EditEnded;

    sealed class Step(LoadSession s, IDisposable inner) : IDisposable
    {
        bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            inner.Dispose();
            if (--s._editing == 0) s.EditEnded?.Invoke();
        }
    }
    public bool CanUndo => Doc.CanUndo;
    public bool CanRedo => Doc.CanRedo;
    public void Undo() { if (!Doc.CanUndo) return; SyncSteps(); Doc.Undo(); PutModelBack(); LoadEdit.ForgetComparator(Doc); StepMoved(undoing: true); }
    public void Redo() { if (!Doc.CanRedo) return; SyncSteps(); Doc.Redo(); PutModelBack(); LoadEdit.ForgetComparator(Doc); StepMoved(undoing: false); }

    public void Save(string path) { PutModelBack(); Saver(Doc, path); ModelSaved(); NoteDisk(); }   // Every save notes what is on disk

    /// <summary>What writes the file (GMP's own save). A seam for the tests: a disk that fills up is hard to make
    /// on a machine that has room, so a journey's test puts a writer here that fails the way a full disk does.</summary>
    internal static Action<LoadDocument, string> Saver { get; set; } = GrtLoadFile.Save;

    // ── live compute: newest snapshot wins ───────────────────────────────────────────────────────────────────

    void OnValueChanged(LoadDocument d, string section, string name)
    {
        NoteField(section, name);   // The words of the step for the Edit history
        InputsChanged?.Invoke(section, name);
        Recompute();
    }

    /// <summary>Runs the load as it is now. While a run is going, only the newest snapshot waits; older ones are
    /// dropped, so a fast drag never queues up work.</summary>
    public void Recompute()
    {
        if (!_live) return;
        var snapshot = Doc.Snapshot();
        var settings = _settings;
        long generation;
        lock (_gate)
        {
            if (_disposed) return;
            generation = ++_generation;
            if (_running) { _next = snapshot; _nextSettings = settings; _dirty = true; return; }
            _running = true;
        }
        Start(snapshot, settings, generation);
    }

    void Start(XDocument snapshot, Settings settings, long generation) => Task.Run(() =>
    {
        Simulation? sim = null;
        try { sim = RunCache.Shared.Run(snapshot, settings); }   // An undo or a value typed back comes from memory
        catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive compute failed: {e}"); }
        if (sim != null) _post(() => Show(sim, generation));
        XDocument? again;
        Settings? with;
        long gen;
        lock (_gate)
        {
            if (!_dirty || _disposed) { _running = false; return; }
            again = _next;
            with = _nextSettings;
            _next = null;
            _dirty = false;
            gen = _generation;
        }
        Start(again!, with!, gen);
    });

    void Show(Simulation sim, long generation)
    {
        if (_disposed || generation < _shown) return;
        _shown = generation;
        Latest = sim;
        KeepSeed();
        Simulated?.Invoke(sim);
    }

    /// <summary>The load run right now on this thread (tests, first paint).</summary>
    public Simulation RunNow()
    {
        var sim = RunCache.Shared.Run(Doc.Snapshot(), Settings);
        Latest = sim;
        KeepSeed();
        return sim;
    }

    /// <summary>After a Kolbe result, in GMP's order (its DocumentViewModel): a User line the load runs on (a
    /// powder without a Kolbe default) goes into it when it keeps no Ba of its own (<see cref="Bnp1PowderStore.KeepBaIn"/>,
    /// so the load gives the same results on another computer), then the load's own seed. Both are quiet: no undo step, not marked
    /// changed; the next save writes them.</summary>
    void KeepSeed()
    {
        if (_settings.Model != InteriorModel.Bnp1 || Bnp1Store is not { } store) return;
        store.KeepBaIn(Doc);
        store.KeepSeedIn(Doc);
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Doc.ValueChanged -= OnValueChanged;
    }
}
