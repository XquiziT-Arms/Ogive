using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What one input does to the result over a range around the load's own number. Point
/// <see cref="Own"/> is the load as it is; every other point is a copy of the load with that input alone written the
/// canvas's way, run through GMP's engine. A point that did not run keeps its result with no numbers.</summary>
public sealed record InputCurve(FieldDef Field, IReadOnlyList<LadderPoint> Points, int Own, double MaxAllowedBar)
{
    public LadderPoint? First => Points.FirstOrDefault(p => p.Valid);
    public LadderPoint? Last => Points.LastOrDefault(p => p.Valid);
    /// <summary>True when at least two points ran: there is something to draw.</summary>
    public bool Drawable => Points.Count(p => p.Valid) >= 2;
}

/// <summary>The explainer cards' curves: each input of <see cref="Inputs"/> stepped over <see cref="Steps"/> (fractions
/// of its value; the powder temperature in degrees), as the sensitivity rows do one step. In BNP1 mode the load's own
/// burn rate is used for every run (<see cref="LadderSweep.Pinned"/>). It reads the load and never changes it.</summary>
public static class InputCurves
{
    /// <summary>The inputs that get a card: what a reloader measures or sets, the powder temperature, and the two
    /// powder constants that differ most from lot to lot.</summary>
    public static readonly IReadOnlyList<FieldDef> Inputs =
    [
        Fields.Charge, Fields.CaseVolume, Fields.BulletWeight, Fields.SeatingDepth, Fields.BarrelLength, Fields.Temperature,
        Fields.StartPressure, Fields.BoreArea, Fields.Friction, Fields.Ba, Fields.Qex,
    ];

    /// <summary>The steps of an input that has a size: −10 % to +10 % of its value in nine points.</summary>
    public static readonly IReadOnlyList<double> Steps = [-0.10, -0.075, -0.05, -0.025, 0, 0.025, 0.05, 0.075, 0.10];

    /// <summary>The steps of the powder temperature: −20 to +20 degrees around the load's own, in nine points.</summary>
    public static readonly IReadOnlyList<double> TemperatureSteps = [-20, -15, -10, -5, 0, 5, 10, 15, 20];

    /// <summary>The index of the load's own point in either list of steps.</summary>
    public const int OwnIndex = 4;

    /// <summary>The input's values (its base unit) a curve runs at, around the load's own number.</summary>
    public static IReadOnlyList<double> Values(FieldDef field, double own) =>
        field == Fields.Temperature ? TemperatureSteps.Select(d => own + d).ToList() : Steps.Select(s => own * (1 + s)).ToList();

    /// <summary>One input's curve. Null when the result on screen has no numbers or the input is 0 in the load (a
    /// fraction of nothing is nothing); the temperature always has a curve.</summary>
    public static InputCurve? Of(XDocument load, Simulation now, Settings settings, FieldDef field, CancellationToken ct = default)
    {
        if (!now.HasNumbers) return null;
        var doc = new LoadDocument(new XDocument(load));
        double own = LoadEdit.GetBase(doc, field);
        if (field != Fields.Temperature && !(Math.Abs(own) > 0)) return null;
        var with = LadderSweep.Pinned(load, settings);
        var values = Values(field, own);
        // Each point's copy is written on the thread that runs it; the points run at once, repeats from
        // memory, each in its place
        var sims = Batch.Sweep(values.Count, i =>
        {
            var changed = new LoadDocument(new XDocument(load));
            if (i != OwnIndex) LoadEdit.SetBase(changed, field, values[i]);   // the own point keeps the load's own number (I4)
            return RunCache.Shared.Run(changed.Snapshot(), with);
        }, ct);
        var points = new List<LadderPoint>(values.Count);
        for (int i = 0; i < sims.Length; i++) points.Add(new(values[i], sims[i]));
        return new(field, points, OwnIndex, now.MaxAllowedBar);
    }
}
