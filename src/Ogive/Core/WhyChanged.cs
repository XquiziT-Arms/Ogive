using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One finished edit of a load: the load and its result as they were before it, and as they are
/// after it. <see cref="SameSettings"/> is false when the engine settings changed in between (the model, a setting),
/// so the move is not the inputs' alone.</summary>
public sealed record EditPair(XDocument ThenLoad, Simulation Then, XDocument NowLoad, Simulation Now, Settings Settings, bool SameSettings);

/// <summary>One changed input's share of the move: what changing it alone did (m/s, bar, through GMP's engine), and
/// that as a part of the whole move in percent. The percent is null when the whole move is too small to divide by.
/// <see cref="HasNumbers"/> is false when GMP gives no result with this change alone: no numbers, no percent.</summary>
public sealed record WhyRow(FieldDef Field, double From, double To, double VelocityMs, double PressureBar, double? VelocityPercent, double? PressurePercent,
    bool HasNumbers = true);

/// <summary>"Why did it change": each changed input's own share, the remainder the inputs make together, the part GMP's
/// re-fit of the burn rate makes (BNP1 mode, a powder with no BNP1 entry; 0 otherwise), and the whole move. The shares
/// are never scaled to add up to the whole: the remainder is what is left, shown as it is.</summary>
public sealed record WhyResult(IReadOnlyList<WhyRow> Rows, double TotalVelocityMs, double TotalPressureBar,
    double RestVelocityMs, double RestPressureBar, double? RestVelocityPercent, double? RestPressurePercent,
    double RefitVelocityMs = 0, double RefitPressureBar = 0, double? RefitVelocityPercent = null, double? RefitPressurePercent = null)
{
    public static readonly WhyResult None = new([], 0, 0, 0, 0, null, null);

    /// <summary>The remainder has a line of its own: at or above the same thresholds as the percent, in base units
    /// (0.05 m/s, 0.5 bar), whatever units the sheet shows.</summary>
    public bool ShowsRest => WhyChanged.Shows(RestVelocityMs, RestPressureBar);
    /// <summary>The burn rate re-fit has a line of its own (same thresholds as <see cref="ShowsRest"/>).</summary>
    public bool ShowsRefit => WhyChanged.Shows(RefitVelocityMs, RefitPressureBar);
}

/// <summary>Works out <see cref="WhyResult"/> from an <see cref="EditPair"/> with <see cref="Explain.Of"/>: each changed
/// input alone on the earlier load, run through GMP's engine (<see cref="Simulation.Run"/>) with the earlier load's
/// settings. It describes how the model answers; it proposes nothing.</summary>
public static class WhyChanged
{
    /// <summary>Below these whole moves (m/s, bar) a percent says nothing and is not shown.</summary>
    public const double MinVelocityMs = 0.05, MinPressureBar = 0.5;

    /// <summary>A part of a whole in percent; null when the whole is too small to divide by.</summary>
    public static double? Percent(double part, double whole, double min) =>
        Math.Abs(whole) >= min && double.IsFinite(part) && double.IsFinite(whole) ? 100 * part / whole : null;

    /// <summary>A part big enough for a line of its own: at or above <see cref="MinVelocityMs"/> or <see cref="MinPressureBar"/>.</summary>
    public static bool Shows(double velocityMs, double pressureBar) =>
        Math.Abs(velocityMs) >= MinVelocityMs || Math.Abs(pressureBar) >= MinPressureBar;

    /// <summary>The same model with the same options, as the pin's "What changed" compares them.</summary>
    public static bool SameModel(Settings a, Settings b) =>
        a.Model == b.Model && (a.Model != InteriorModel.Bnp1 || a.Bnp1HeatLoss == b.Bnp1HeatLoss && a.Bnp1Covolume == b.Bnp1Covolume);

    public static WhyResult Of(EditPair e, CancellationToken ct = default) =>
        Of(Explain.Of(e.ThenLoad, e.Then, e.NowLoad, e.Now, e.Settings, ct));

    public static WhyResult Of(Explanation x)
    {
        double tv = x.TotalVelocityMs, tp = x.TotalPressureBar;
        var rows = x.Shares.Select(s => s.HasNumbers
            ? new WhyRow(s.Field, s.From, s.To, s.VelocityMs, s.PressureBar,
                Percent(s.VelocityMs, tv, MinVelocityMs), Percent(s.PressureBar, tp, MinPressureBar))
            : new WhyRow(s.Field, s.From, s.To, 0, 0, null, null, HasNumbers: false)).ToList();
        return new(rows, tv, tp, x.RestVelocityMs, x.RestPressureBar,
            Percent(x.RestVelocityMs, tv, MinVelocityMs), Percent(x.RestPressureBar, tp, MinPressureBar),
            x.RefitVelocityMs, x.RefitPressureBar,
            Percent(x.RefitVelocityMs, tv, MinVelocityMs), Percent(x.RefitPressureBar, tp, MinPressureBar));
    }
}

/// <summary>Keeps the last finished edit of a load (<see cref="Last"/>). An edit opens with the first input change after
/// a result that was up to date, and closes with the next result that is up to date while no drag is going on
/// (<see cref="LoadSession.Editing"/>), so a scrub or a slider drag is one edit, as it is one undo step. Undo and Redo
/// count as edits. Nothing is run here: it only keeps the two loads and their results, all on the session's post thread.</summary>
public sealed class EditWatch
{
    static readonly ConditionalWeakTable<LoadSession, EditWatch> All = new();

    readonly LoadSession _s;
    (XDocument Load, Simulation? Sim, Settings Settings) _settled;
    (XDocument Load, Simulation Sim, Settings Settings)? _before;

    /// <summary>The one watch of a session, made the first time it is asked for.</summary>
    public static EditWatch For(LoadSession session) => All.GetValue(session, s => new EditWatch(s));

    EditWatch(LoadSession s)
    {
        _s = s;
        // the load as it is now; its result may come later from a run on the caller's thread (the shell runs a load
        // it shows for the first time right away), which raises no event: it is taken when the first edit comes
        _settled = (s.Doc.Snapshot(), s.Latest is { } sim && s.UpToDate ? sim : null, s.Settings);
        s.InputsChanged += (_, _) =>
        {
            if (_before != null) return;
            var sim = _settled.Sim ?? (s.UpToDate ? s.Latest : null);
            if (sim != null) _before = (_settled.Load, sim, _settled.Settings);
        };
        s.Simulated += Settle;
        s.EditEnded += () => { if (s.Latest is { } sim && s.UpToDate) Settle(sim); };
    }

    /// <summary>The last finished edit that changed an input; null until there is one.</summary>
    public EditPair? Last { get; private set; }
    /// <summary>Counts the finished edits (a sheet showing <see cref="Last"/> knows it is new).</summary>
    public int Edits { get; private set; }
    /// <summary>Raised when <see cref="Last"/> is a new edit.</summary>
    public event Action? Changed;

    void Settle(Simulation sim)
    {
        if (!_s.UpToDate || _s.Editing) return;
        var now = (Load: _s.Doc.Snapshot(), Sim: sim, Settings: _s.Settings);
        var before = _before;
        _before = null;
        _settled = now;
        if (before is not { } b || Explain.Changes(b.Load, now.Load).Count == 0) return;
        Last = new(b.Load, b.Sim, now.Load, sim, b.Settings, WhyChanged.SameModel(b.Settings, now.Settings));
        Edits++;
        Changed?.Invoke();
    }
}
