using System.Xml.Linq;
using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>Why a step is flagged: a stop rule the user set was met.</summary>
public enum StopReason { Primer, Ejector, Bolt, Expansion, Velocity, Model }

/// <summary>The steps of the guided path, in order.</summary>
public enum WorkupStep { Plan, Shoot, Import, Stats, Pick, Confirm }

/// <summary>Where a step of the path stands.</summary>
public enum StepState { Waiting, Here, Done, Flagged }

/// <summary>What a string's signs add up to: the furthest primer look and bolt lift, how many shots left an ejector mark,
/// the largest measured case-head expansion (m; null when none was measured) and how many shots were logged.</summary>
public sealed record SignSummary(int Shots, string Primer, int EjectorMarks, string Bolt, double? ExpansionMaxM);

/// <summary>One charge step side by side: the model estimate (GMP's engine at the step's charge; null until run or when
/// it gave no numbers), the logged shots' velocity statistics, the load's measured string at that charge (null when
/// the load has none), the signs, and the stop rules the step meets. <see cref="PastStop"/>: the step is at or above
/// the lowest flagged charge.</summary>
public sealed record WorkupRow(WorkupString String, Simulation? Model, ChargeSummary Logged, MeasuredString? Measured,
    SignSummary Signs, IReadOnlyList<StopReason> Reasons, bool PastStop)
{
    public bool Flagged => Reasons.Count > 0;
}

/// <summary>The workup guide's reading of a workup. Everything here is a reading of what the user
/// typed and tapped, of GMP's engine and of GMP's statistics. It never chooses, ranks or suggests a charge: the stop
/// rules only flag a step, and a flag always reads "stop and check".</summary>
public static class WorkupGuide
{
    /// <summary>The stop rules one shot meets, in the order of <see cref="StopReason"/>.</summary>
    public static IReadOnlyList<StopReason> ReasonsOf(StopRules r, WorkupShot s)
    {
        var list = new List<StopReason>();
        if (r.Primer != Store.Signs.Off && Store.Signs.PrimerLevel(s.Primer) > 0
            && Store.Signs.PrimerLevel(s.Primer) >= Store.Signs.PrimerLevel(r.Primer)) list.Add(StopReason.Primer);
        if (r.Ejector && s.Ejector) list.Add(StopReason.Ejector);
        if (r.Bolt != Store.Signs.Off && Store.Signs.BoltLevel(s.Bolt) > 0
            && Store.Signs.BoltLevel(s.Bolt) >= Store.Signs.BoltLevel(r.Bolt)) list.Add(StopReason.Bolt);
        if (r.ExpansionMaxM is { } e && s.ExpansionM is { } x && x > e) list.Add(StopReason.Expansion);
        if (r.VelocityMaxMs is { } v && s.VelocityMs is { } ms && ms > v) list.Add(StopReason.Velocity);
        return list;
    }

    /// <summary>The model estimate meets the model rule: GMP's check says the peak pressure is over the cartridge's
    /// limit, or at it (the last half percent under it, as Ogive's status calls it).</summary>
    public static bool ModelMeets(StopRules r, Simulation? sim) =>
        r.ModelLimit && sim is { HasNumbers: true } s && (s.Level == PressureLevel.Over || Status.AtLimit(s));

    /// <summary>The stop rules a string meets: every shot's, then the model's.</summary>
    public static IReadOnlyList<StopReason> ReasonsOf(StopRules r, WorkupString s, Simulation? sim)
    {
        var set = new SortedSet<StopReason>();
        foreach (var shot in s.Shots) set.UnionWith(ReasonsOf(r, shot));
        if (ModelMeets(r, sim)) set.Add(StopReason.Model);
        return set.ToList();
    }

    /// <summary>The logged shots as a GMP charge (the shots with a velocity; pressure 0, which GMP leaves out).</summary>
    public static Charge AsCharge(WorkupString s) =>
        new("", s.MassKg, "", true, s.Shots.Where(x => x.VelocityMs is > 0).Select(x => new Shot("", x.VelocityMs!.Value, 0, "")).ToList());

    /// <summary>The logged shots' n, mean, SD and ES: GMP's <see cref="ChargeStats"/> through <see cref="Measurements.Summary"/>.</summary>
    public static ChargeSummary LoggedStats(WorkupString s) => Measurements.Summary(AsCharge(s));

    public static SignSummary SignsOf(WorkupString s)
    {
        string primer = Store.Signs.PrimerLooks[s.Shots.Select(x => Store.Signs.PrimerLevel(x.Primer)).DefaultIfEmpty(0).Max()];
        string bolt = Store.Signs.BoltLifts[s.Shots.Select(x => Store.Signs.BoltLevel(x.Bolt)).DefaultIfEmpty(0).Max()];
        double? exp = s.Shots.Where(x => x.ExpansionM != null).Select(x => x.ExpansionM!.Value).DefaultIfEmpty(double.NaN).Max();
        return new(s.Shots.Count, primer, s.Shots.Count(x => x.Ejector), bolt, double.IsNaN(exp ?? double.NaN) ? null : exp);
    }

    /// <summary>The load's measured string at a charge: the last one in the load at that mass (the newest sheet).</summary>
    public static MeasuredString? MeasuredAt(IReadOnlyList<MeasuredString> measured, double kg) =>
        measured.LastOrDefault(m => m.MassKg > 0 && Workups.Same(m.MassKg, kg));

    /// <summary>The rows of a workup's charge steps, lowest charge first, with the confirmation strings after them.
    /// <paramref name="model"/> gives the model estimate at a charge (null: not run).</summary>
    public static IReadOnlyList<WorkupRow> Rows(Workup w, Func<double, Simulation?> model, IReadOnlyList<MeasuredString> measured)
    {
        var steps = Workups.Steps(w);
        var rows = new List<WorkupRow>();
        foreach (var s in steps.Concat(w.Strings.Where(x => x.Confirm)))
        {
            var sim = model(s.MassKg);
            rows.Add(new(s, sim, LoggedStats(s), MeasuredAt(measured, s.MassKg), SignsOf(s), ReasonsOf(w.Rules, s, sim), false));
        }
        double? stop = rows.Where(r => r.Flagged).Select(r => (double?)r.String.MassKg).Min();
        return stop is { } kg ? rows.Select(r => r with { PastStop = r.String.MassKg >= kg - MeasuredSpread.SameMassKg }).ToList() : rows;
    }

    /// <summary>The lowest flagged charge (kg), or null when no step is flagged.</summary>
    public static double? StopAt(IReadOnlyList<WorkupRow> rows) => rows.Where(r => r.Flagged).Select(r => (double?)r.String.MassKg).Min();

    /// <summary>A charge can be picked when a step at it has a logged shot and it is below the lowest flagged charge.
    /// The guide never picks one itself.</summary>
    public static bool CanPick(IReadOnlyList<WorkupRow> rows, double kg) =>
        rows.Any(r => !r.String.Confirm && Workups.Same(r.String.MassKg, kg) && r.String.Shots.Count > 0)
        && !(StopAt(rows) is { } stop && kg >= stop - MeasuredSpread.SameMassKg);

    /// <summary>Where each step of the path stands. A step is done by what is in the files; the first step not done is
    /// "here"; the Shoot step is flagged when a stop rule is met, and so is Pick when the picked charge is at or past the
    /// lowest flagged one, and Confirm when the confirmation string meets a stop rule.</summary>
    public static IReadOnlyList<StepState> States(Workup w, IReadOnlyList<WorkupRow> rows)
    {
        var steps = rows.Where(r => !r.String.Confirm).ToList();
        bool plan = steps.Count > 0;
        bool shot = steps.Any(r => r.String.Shots.Count > 0);
        bool imported = steps.Any(r => r.Measured != null);
        bool stats = imported || steps.Any(r => r.Logged.Shots > 0);
        bool picked = w.PickedKg is { } kg && CanPick(rows, kg);
        var confirm = w.PickedKg is { } p ? rows.Where(r => r.String.Confirm && Workups.Same(r.String.MassKg, p)).ToList() : [];
        bool confirmed = picked && w.Checked && confirm.Any(r => r.String.Shots.Count > 0) && !confirm.Any(r => r.Flagged);
        bool[] done = [plan, shot, imported, stats, picked, confirmed];
        var states = new StepState[done.Length];
        bool here = false;
        for (int i = 0; i < done.Length; i++)
        {
            if (done[i]) states[i] = StepState.Done;
            else if (!here) { states[i] = StepState.Here; here = true; }
            else states[i] = StepState.Waiting;
        }
        if (steps.Any(r => r.Flagged)) states[(int)WorkupStep.Shoot] = StepState.Flagged;
        if (w.PickedKg is { } k && !CanPick(rows, k)) states[(int)WorkupStep.Pick] = StepState.Flagged;
        if (confirm.Any(r => r.Flagged)) states[(int)WorkupStep.Confirm] = StepState.Flagged;
        return states;
    }

    /// <summary>The logged velocities as a new measurement sheet for the load, built with GMP's own edits
    /// (<see cref="MeasurementEdit"/>): one charge per string with a velocity, its mass and its shots, the string's
    /// note as the charge's. Added with one <see cref="LoadDocument.AddAppendixTab"/>: one undo step. Returns the sheet's
    /// id, or 0 when there is nothing to add or the load is locked.</summary>
    public static long AddAsSheet(LoadDocument doc, Workup w, string title, Func<WorkupString, string> chargeName)
    {
        if (doc.Locked) return 0;
        var strings = w.Strings.Where(s => s.Shots.Any(x => x.VelocityMs is > 0)).OrderBy(s => s.Confirm).ThenBy(s => s.MassKg).ToList();
        if (strings.Count == 0) return 0;
        XElement tab = MeasurementEdit.SetTitle(MeasurementEdit.NewTab(), title);
        for (int c = 0; c < strings.Count; c++)
        {
            var s = strings[c];
            tab = MeasurementEdit.AddCharge(tab, s.MassKg);
            tab = MeasurementEdit.SetChargeName(tab, c, chargeName(s));
            if (s.Note.Length > 0) tab = MeasurementEdit.SetChargeNote(tab, c, s.Note);
            int n = 0;
            foreach (var shot in s.Shots.Where(x => x.VelocityMs is > 0))
            {
                tab = MeasurementEdit.AddShot(tab, c);
                tab = MeasurementEdit.SetShotVelocity(tab, c, n++, shot.VelocityMs!.Value);
            }
        }
        return doc.AddAppendixTab(tab);
    }
}
