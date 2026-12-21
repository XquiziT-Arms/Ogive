using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>The model a load keeps in its file with "Model applies to: This tab only". GMP's
/// <see cref="LoadModel.WriteQuiet"/> puts it in the document without counting as a change, so a model switched and not
/// saved was lost without a word. The session remembers what the file keeps: another model counts as an unsaved change
/// (<see cref="Changed"/>), back to the file's model does not, and Undo, which puts the whole document back, leaves the
/// tab's model in it.</summary>
public sealed partial class LoadSession
{
    ModelChoice? _keptModel, _savedModel;

    /// <summary>The load's own model; null while it runs the app's (All load tabs).</summary>
    public ModelChoice? KeptModel => _keptModel;

    /// <summary>The load has edits, or another model of its own than its file.</summary>
    public bool Changed => Doc.Changed || ModelUnsaved;

    /// <summary>The load's own model was switched since it was opened or saved. Never for a load without a file (nothing is
    /// lost with it), unless it is a "what if" copy, whose load takes the model over on Keep.</summary>
    public bool ModelUnsaved => _keptModel is { } kept && _savedModel is { } saved && (Doc.Path != null || WhatIfOf != null) && !Same(kept, saved);

    /// <summary>The load keeps <paramref name="m"/> in its document, without an undo step. With <paramref name="switched"/>
    /// the user chose it, so it counts as unsaved when the file keeps another; else (opened, or given the model every tab
    /// ran) it is taken as the file's.</summary>
    public void KeepModel(ModelChoice m, bool switched)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (Doc.Locked) return;   // nothing of it can be saved
        if (switched) _savedModel ??= LoadModel.Read(Doc.Snapshot()) ?? new(InteriorModel.Grt);   // a file with none opens in Gordon's
        else _savedModel = m;
        _keptModel = m;
        LoadModel.WriteQuiet(Doc, m);
    }

    /// <summary>All load tabs: the load runs the app's model and keeps none of its own.</summary>
    public void ForgetModel() => _keptModel = null;

    /// <summary>The document as a whole was put back or replaced: the load's own model goes into it again.</summary>
    void PutModelBack() { if (_keptModel is { } m) LoadModel.WriteQuiet(Doc, m); }

    /// <summary>The file was written: what it keeps now is what a later switch is measured against.</summary>
    void ModelSaved() => _savedModel = _keptModel ?? LoadModel.Read(Doc.Snapshot());

    /// <summary>Kolbe's options count only under Kolbe's model (they are hidden under Gordon's).</summary>
    static bool Same(ModelChoice a, ModelChoice b) => a == b || a.Model == InteriorModel.Grt && b.Model == InteriorModel.Grt;
}
