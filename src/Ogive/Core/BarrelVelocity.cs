using Grt.Core;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>A measured string on a barrel's round count: which load and charge, the range day it was shot on, the rounds
/// fired through the barrel by the end of that day, and the string's mean velocity and SD (m/s; the reading of
/// its shots, GMP's own statistics).</summary>
public sealed record VelocityPoint(string Load, string Charge, double MassKg, string Date, int Rounds, double MeanMs, double? SdMs, int Shots);

/// <summary>What a barrel's velocity chart can show: the dated strings, and how many strings could not be placed (no
/// range day, or a day before the barrel was fitted), and how many linked loads could not be read.</summary>
public sealed record BarrelVelocities(IReadOnlyList<VelocityPoint> Points, int NotDated, int BeforeFitted, int Unread)
{
    public static readonly BarrelVelocities None = new([], 0, 0, 0);
}

/// <summary>Muzzle velocity against a barrel's round count, from the chrono data already in Ogive. GMP's
/// measurement sheets hold no date, so a string is dated by the range day it was shot on, found exactly as the Spreads
/// sheet finds it (<see cref="MeasuredSpread.DayOf"/>: the user's pick, else the one range day whose test plan holds the
/// charge). Its place on the round count is the rounds fired by the end of that day (<see cref="Rifles.RoundsAt"/>). Only
/// what was measured is shown; nothing is fitted or predicted.</summary>
public static class BarrelVelocity
{
    /// <summary>The range days linked to a load (by path, or by identity), newest first. Unlike the Spreads sheet's list
    /// a day needs no powder temperature here: only its date is used.</summary>
    public static IReadOnlyList<RangeDay> DaysOf(RangeDayFile? f, LoadLink load)
    {
        if (f == null) return [];
        string fp = LoadLinks.FingerprintOf(load);
        return RangeDays.Ordered(f).Where(d => d.Load is { } l
            && (BrassLots.PathComparer.Equals(l.Path, load.Path) || LoadLinks.FingerprintOf(l) == fp)).ToList();
    }

    /// <summary>The barrel's points from its loads (each with its document; null when it could not be read).</summary>
    public static BarrelVelocities For(Barrel barrel, IEnumerable<(LoadLink Link, LoadDocument? Doc)> loads,
        RangeDayFile? days, StringDaysFile? picks, PlanFile? plans)
    {
        var points = new List<VelocityPoint>();
        int notDated = 0, before = 0, unread = 0;
        DateTime? fitted = EntryDates.Parse(barrel.Fitted);
        foreach (var (link, doc) in loads)
        {
            if (doc == null) { unread++; continue; }
            var linked = DaysOf(days, link);
            string loadName = LoadName(link);
            foreach (var s in MeasuredSpread.Strings(doc))
            {
                if (s.Spread.MeanMs is not { } mean || !double.IsFinite(mean)) continue;
                string pick = picks != null ? StringDays.PickOf(picks, link, s.Sheet, s.TitleIndex, s.Charge, s.MassKg) : "";
                var found = MeasuredSpread.DayOf(s, pick, linked, plans);
                if (found.Day is not { } day || EntryDates.Parse(day.Date) is not { } date) { notDated++; continue; }
                if (fitted is { } f && date.Date < f.Date) { before++; continue; }
                double? sd = s.Spread.SdMs is { } x && double.IsFinite(x) ? x : null;
                points.Add(new(loadName, s.Name, s.MassKg, day.Date, Rifles.RoundsAt(barrel, date), mean, sd, s.Spread.Shots));
            }
        }
        return new(points.OrderBy(p => p.Rounds).ThenBy(p => p.Date, StringComparer.Ordinal).ToList(), notDated, before, unread);
    }

    /// <summary>The name a load goes by in the chart: its file name, else its caliber and bullet. <see
    /// cref="LoadLink.FileName"/> is kept without its extension already, so it is used as it is ("6.5 CM 144 H4350"
    /// keeps its ".5"); only a load extension is taken off the path when no file name was kept.</summary>
    public static string LoadName(LoadLink l)
    {
        string name = l.FileName.Trim().Length > 0 ? l.FileName : FromPath(l.Path);
        return name.Trim().Length > 0 ? name.Trim() : $"{l.Caliber} {l.Bullet}".Trim();
    }

    static string FromPath(string path)
    {
        string file = Path.GetFileName(path);
        return GrtLoadFile.IsLoadPath(file) ? Path.GetFileNameWithoutExtension(file) : file;
    }

    /// <summary>Two masses this close (kg) are one charge in the chart: the same as the Spreads sheet's.</summary>
    public static bool SameCharge(double a, double b) => Math.Abs(a - b) <= MeasuredSpread.SameMassKg;
}
