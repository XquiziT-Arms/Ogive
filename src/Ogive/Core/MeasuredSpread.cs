using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>One measured string of a load: a charge of a measurement sheet with at least one shot that counts. Its sheet's
/// title and place, its place on the sheet, the name shown, its mass (kg; 0 when none was entered), the reading of
/// its shots (<see cref="ShotStats.Of"/>: GMP's mean, SD and ES, with the SD's 90 % interval) and which sheet of that title
/// it is on (0: the first in the load with that title; two sheets may share one).</summary>
public sealed record MeasuredString(int SheetPosition, string Sheet, int Charge, string Name, double MassKg, ChargeSpread Spread, int TitleIndex = 0);

/// <summary>How a string's powder temperature was found.</summary>
public enum DaySource
{
    /// <summary>The user picked the range day for the string.</summary>
    Picked,
    /// <summary>Exactly one range day linked to the load names a test plan that holds the string's charge.</summary>
    Plan,
    /// <summary>The user said the sheet's temperature on purpose.</summary>
    PickedSheet,
    /// <summary>Several range days' plans hold the string's charge: none is taken, the sheet's temperature is used.</summary>
    PlanSeveral,
    /// <summary>Nothing links the string to a range day: the sheet's temperature is used.</summary>
    None,
}

/// <summary>The range day a string was shot on (null: none) and how it was found. <paramref name="PickGone"/>: the user
/// picked a range day that is no longer there or whose powder temperature GMP's engine does not take, so the pick is not
/// used and the string was matched as if it had none.</summary>
public sealed record StringDayOf(RangeDay? Day, DaySource Source, bool PickGone = false);

/// <summary>How the predicted SD sits against the measured SD's 90 % interval.</summary>
public enum SdVerdict
{
    /// <summary>Fewer than 2 shots: no SD, no interval.</summary>
    TooFewShots,
    /// <summary>The model gave no spread (too few samples ran).</summary>
    NoPrediction,
    /// <summary>The predicted SD is inside the interval.</summary>
    Inside,
    /// <summary>The predicted SD is below the interval: the measured spread is clearly bigger than the entered spreads explain.</summary>
    MeasuredBigger,
    /// <summary>The predicted SD is above the interval: the measured spread is clearly smaller than the model expects.</summary>
    PredictedBigger,
}

/// <summary>The predicted velocity spread beside the measured one. Each measured string
/// (the chrono records) is predicted at its own charge and at the powder temperature of the range day it was shot
/// on, with the Spreads sheet's spreads, samples and seed (<see cref="MonteCarlo.Run"/>, GMP's engine), and its
/// measured SD is read with its 90 % interval (<see cref="ShotStats.SdInterval"/>). The comparison says only whether the
/// predicted SD falls inside that interval: never whether a load is good. Method.</summary>
public static class MeasuredSpread
{
    /// <summary>Two masses closer than this (kg, 0.0015 gr) are the same charge.</summary>
    public const double SameMassKg = 1e-7;

    /// <summary>The load's measured strings, sheet by sheet and charge by charge: every charge with a shot that counts.</summary>
    public static IReadOnlyList<MeasuredString> Strings(LoadDocument doc)
    {
        var list = new List<MeasuredString>();
        var titles = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sheet in Measurements.Sheets(doc))
        {
            int titleIndex = titles.GetValueOrDefault(sheet.Title);
            titles[sheet.Title] = titleIndex + 1;
            for (int c = 0; c < sheet.Charges.Count; c++)
            {
                var ch = sheet.Charges[c];
                var spread = ShotStats.Of(ch);
                if (spread.Shots < 1) continue;
                double mass = double.IsFinite(ch.MassKg) && ch.MassKg > 0 ? ch.MassKg : 0;
                list.Add(new(sheet.Position, sheet.Title, c, Measurements.ChargeName(ch, c), mass, spread, titleIndex));
            }
        }
        return list;
    }

    /// <summary>The range days linked to the load (by path, or by identity) with a powder temperature GMP's engine takes,
    /// oldest first (as the Spreads sheet lists them).</summary>
    public static IReadOnlyList<RangeDay> DaysOf(RangeDayFile? f, LoadLink load)
    {
        if (f == null) return [];
        return RangeDays.Ordered(f).Where(d => d.Load is { } l && RangeDays.PowderTempC(d) is { } t && RangeDays.PowderOk(t)
            && (BrassLots.PathComparer.Equals(l.Path, load.Path) || LoadLinks.FingerprintOf(l) == LoadLinks.FingerprintOf(load))).ToList();
    }

    /// <summary>The range day of a string. A pick wins (a day id among <paramref name="days"/>, or
    /// <see cref="StringDays.SheetTemperature"/>); a pick of a day no longer there (or no longer with a powder temperature
    /// the engine takes) is as no pick, and said (<see cref="StringDayOf.PickGone"/>). Else the links:
    /// the days whose test plan (<see cref="RangeDay.Plan"/>) holds a charge of the string's mass; exactly one is taken,
    /// several are said and none taken. A string with no mass is never matched.</summary>
    public static StringDayOf DayOf(MeasuredString s, string pick, IReadOnlyList<RangeDay> days, PlanFile? plans)
    {
        if (pick == StringDays.SheetTemperature) return new(null, DaySource.PickedSheet);
        if (pick.Length > 0 && days.FirstOrDefault(d => d.Id == pick) is { } picked) return new(picked, DaySource.Picked);
        bool gone = pick.Length > 0;
        if (s.MassKg <= 0 || plans == null) return new(null, DaySource.None, gone);
        var match = days.Where(d => d.Plan.Length > 0 && RangePlans.Find(plans, d.Plan) is { } p
            && p.Charges.Any(c => Math.Abs(c.MassKg - s.MassKg) <= SameMassKg)).ToList();
        return match.Count switch
        {
            1 => new(match[0], DaySource.Plan, gone),
            > 1 => new(null, DaySource.PlanSeveral, gone),
            _ => new(null, DaySource.None, gone),
        };
    }

    /// <summary>The load a string is predicted from: the load itself, or a copy with its charge set to the string's mass
    /// as the canvas writes it (<see cref="LoadEdit.SetBase"/>). A mass of 0, or the load's own charge, leaves the load as it
    /// is, so a string at the load's charge is predicted exactly as the Spreads sheet's own run.</summary>
    public static XDocument LoadFor(XDocument load, double massKg)
    {
        if (!(massKg > 0)) return load;
        var doc = new LoadDocument(new XDocument(load));
        double own = LoadEdit.GetBase(doc, Fields.Charge);
        if (Math.Abs(own - massKg) <= SameMassKg * 1e-3) return load;
        LoadEdit.SetBase(doc, Fields.Charge, massKg);
        return doc.Snapshot();
    }

    /// <summary>Predicts one string: the Monte Carlo (<see cref="MonteCarlo.Run"/>) on <see cref="LoadFor"/> with the
    /// sheet's spreads and options, the powder temperature centred on <paramref name="tempC"/> (the range day's; null: the
    /// options' own centre, the sheet's).</summary>
    public static McResult Predict(XDocument load, Settings settings, McSpreads spreads, McOptions options, double massKg, double? tempC,
        Action<int>? progress = null, CancellationToken ct = default) =>
        MonteCarlo.Run(LoadFor(load, massKg), settings, spreads, tempC is { } t ? options with { CentreTempC = t } : options, progress, ct);

    /// <summary>Where the predicted SD sits against the measured SD's interval (m/s). The interval's ends count as inside.</summary>
    public static SdVerdict Compare(double? predictedSd, ChargeSpread measured)
    {
        if (measured.Shots < 2 || measured.SdLowMs is not { } lo || measured.SdHighMs is not { } hi) return SdVerdict.TooFewShots;
        if (predictedSd is not { } p || !double.IsFinite(p)) return SdVerdict.NoPrediction;
        return p < lo ? SdVerdict.MeasuredBigger : p > hi ? SdVerdict.PredictedBigger : SdVerdict.Inside;
    }

    /// <summary>The predicted ES of a string of <paramref name="shots"/> shots (m/s): the samples that ran, taken in order
    /// in groups of that many (each group's ES by GMP's <see cref="ChargeStats"/>, as a measured string's), averaged. The ES
    /// of all samples together would grow with the sample count; a string's does not. Null under 2 shots or 2 groups.</summary>
    public static double? EsFor(McResult r, int shots)
    {
        if (shots < 2) return null;
        var ran = new List<double>();
        for (int i = 0; i < r.Outcome.Length; i++)
            if (r.Outcome[i] == McOutcome.Ran && r.Velocity[i] > 0) ran.Add(r.Velocity[i]);
        int groups = ran.Count / shots;
        if (groups < 2) return null;
        double sum = 0;
        for (int g = 0; g < groups; g++)
        {
            var group = ran.Skip(g * shots).Take(shots).Select(v => new Shot("", v, 0, "")).ToList();
            if (ChargeStats.For(new Charge("", 0, "", false, group), null) is not { } st) return null;
            sum += st.Velocity.Es;
        }
        return sum / groups;
    }
}
