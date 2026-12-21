using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>A case length in a lot's log, oldest first: how many times the lot had been fired by then, the length in
/// metres, and whether it is a length trimmed to (else a length measured).</summary>
public sealed record LengthPoint(int Firing, double LengthM, bool Trim, string Date);

/// <summary>Which of the user's own rules a lot has reached.</summary>
public enum BrassReminderKind { Firings, Anneal, Trim, Pockets }

/// <summary>A rule reached: what it counts now and the user's own number (a length in metres for <see cref="BrassReminderKind.Trim"/>;
/// nothing for <see cref="BrassReminderKind.Pockets"/>).</summary>
public sealed record BrassReminder(BrassReminderKind Kind, double Now, double Limit);

/// <summary>What a lot's round-27 case measurements hold, for the Brass sheet's link to the Cases sheet.</summary>
public sealed record CasesSummary(int Weighed, int Runout, int NeckWall, int Headspace)
{
    public bool Any => Weighed + Runout + NeckWall + Headspace > 0;
}

/// <summary>A brass lot's life from its log (the brass-lots.json): firings since the last anneal
/// and trim, the case lengths and their growth per firing, the newest primer-pocket feel, the user's own retire rules as
/// reminders, retirement with the history kept, and the firings filled from range days (the range-days.json, through
/// the load each day is linked to and the lot that load uses). All of it is the user's own records counted, not a model
/// number; the rules are the user's own and only ever remind. No Avalonia types.</summary>
public static class BrassLife
{
    public const string Tight = "tight", Firm = "firm", Loose = "loose";
    public static readonly IReadOnlyList<string> Feels = [Tight, Firm, Loose];
    /// <summary>The largest firings number a rule keeps.</summary>
    public const int MaxFirings = 1000;

    /// <summary>After every read (from <see cref="BrassLots.Tidy"/>): an empty retired date is in use; a rule outside its range
    /// is not kept, and rules that say nothing are none.</summary>
    public static void Tidy(BrassLot lot)
    {
        if (string.IsNullOrWhiteSpace(lot.Retired)) lot.Retired = null;
        if (lot.Retired == null || string.IsNullOrWhiteSpace(lot.RetiredNote)) lot.RetiredNote = null;
        if (lot.Rules is not { } r) return;
        if (r.RetireFirings is not (>= 1 and <= MaxFirings)) r.RetireFirings = null;
        if (r.AnnealEvery is not (>= 1 and <= MaxFirings)) r.AnnealEvery = null;
        if (r.TrimAtM is { } m && !(double.IsFinite(m) && m > 0 && m <= 1)) r.TrimAtM = null;
        if (r.RemindLoose == false) r.RemindLoose = null;
        if (r.RetireFirings == null && r.AnnealEvery == null && r.TrimAtM == null && r.RemindLoose == null && r.Extra is not { Count: > 0 }) lot.Rules = null;
    }

    public static bool IsRetired(BrassLot lot) => lot.Retired is { Length: > 0 };

    /// <summary>The log oldest first (by date, then as entered): the order lengths and firings are counted in.</summary>
    public static IReadOnlyList<BrassEvent> Oldest(BrassLot lot) => BrassLots.Log(lot).Reverse().ToList();

    /// <summary>The firings since the newest entry of a kind (annealed, trimmed); null when the log has no entry of it.</summary>
    public static int? FiringsSince(BrassLot lot, string kind)
    {
        int? n = null;
        foreach (var e in Oldest(lot))
        {
            if (e.Kind == kind) n = 0;
            else if (e.Kind == BrassEvent.Fired && n != null) n++;
        }
        return n;
    }

    /// <summary>Every length in the log (measured and trimmed to), oldest first, with the firings counted by then.</summary>
    public static IReadOnlyList<LengthPoint> Lengths(BrassLot lot)
    {
        var list = new List<LengthPoint>();
        int fired = 0;
        foreach (var e in Oldest(lot))
        {
            if (e.Kind == BrassEvent.Fired) fired++;
            else if (e.Kind is BrassEvent.Measured or BrassEvent.Trimmed && e.LengthM is { } m)
                list.Add(new(fired, m, e.Kind == BrassEvent.Trimmed, e.Date));
        }
        return list;
    }

    /// <summary>How much the cases grew per firing, from the user's own lengths: over each pair of lengths next to each other
    /// in the log where the later is a measurement taken after more firings, the growth added up over the firings added up.
    /// Null when there is no such pair.</summary>
    public static double? GrowthPerFiring(IReadOnlyList<LengthPoint> points)
    {
        double grew = 0;
        int firings = 0;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            if (b.Trim || b.Firing <= a.Firing) continue;
            grew += b.LengthM - a.LengthM;
            firings += b.Firing - a.Firing;
        }
        return firings > 0 ? grew / firings : null;
    }

    /// <summary>The newest length when it is a measurement (a trim after it means the cases were cut back); null otherwise.</summary>
    public static double? NewestMeasured(IReadOnlyList<LengthPoint> points) => points.Count > 0 && !points[^1].Trim ? points[^1].LengthM : null;

    /// <summary>The newest primer-pocket note's feel (null: none said).</summary>
    public static string? NewestFeel(BrassLot lot) => Oldest(lot).LastOrDefault(e => e.Kind == BrassEvent.Pocket && e.Feel != null)?.Feel;

    /// <summary>The user's own rules the lot has reached. A retired lot has none (it is out of use).</summary>
    public static IReadOnlyList<BrassReminder> Reminders(BrassLot lot)
    {
        var list = new List<BrassReminder>();
        if (IsRetired(lot) || lot.Rules is not { } r) return list;
        int fired = BrassLots.Firings(lot);
        if (r.RetireFirings is { } max && fired >= max) list.Add(new(BrassReminderKind.Firings, fired, max));
        if (r.AnnealEvery is { } every && (FiringsSince(lot, BrassEvent.Annealed) ?? fired) is var since && since >= every)
            list.Add(new(BrassReminderKind.Anneal, since, every));
        if (r.TrimAtM is { } at && NewestMeasured(Lengths(lot)) is { } len && len >= at - 1e-12) list.Add(new(BrassReminderKind.Trim, len, at));
        if (r.RemindLoose == true && NewestFeel(lot) == Loose) list.Add(new(BrassReminderKind.Pockets, 0, 0));
        return list;
    }

    // ── firings from range days ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The range days shot with a load that uses this lot (found as the Brass sheet finds a load's lot: by path, or
    /// else by fingerprint) that are not yet a firing in its log, oldest first.</summary>
    public static IReadOnlyList<RangeDay> DaysNotLogged(BrassFile f, RangeDayFile? days, string lotId)
    {
        if (days == null || BrassLots.Find(f, lotId) is not { } lot) return [];
        var logged = lot.Events.Where(e => e.Kind == BrassEvent.Fired && e.Day != null).Select(e => e.Day!).ToHashSet(StringComparer.Ordinal);
        return days.Days.Where(d => d.Load is { Path.Length: > 0 } && !logged.Contains(d.Id) && BrassLots.UseOf(f, d.Load)?.Lot == lotId)
            .OrderBy(d => EntryDates.Parse(d.Date) ?? DateTime.MaxValue).ToList();
    }

    /// <summary>Adds each day as a firing (dated as the day, its place as the note, its id kept so it is added once).</summary>
    public static int AddDayFirings(BrassFile f, string lotId, IEnumerable<RangeDay> days)
    {
        if (BrassLots.Find(f, lotId) is not { } lot) return 0;
        int n = 0;
        foreach (var d in days)
        {
            if (lot.Events.Any(e => e.Kind == BrassEvent.Fired && e.Day == d.Id)) continue;
            lot.Events.Add(new BrassEvent { Id = BrassLots.NewId(), Kind = BrassEvent.Fired, Date = d.Date, Note = d.Place.Trim(), Day = d.Id });
            n++;
        }
        return n;
    }

    // ── retirement ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Retires a lot: only the date and a note are written; its log, loads and measurements stay.</summary>
    public static void Retire(BrassFile f, string lotId, string date, string note)
    {
        if (BrassLots.Find(f, lotId) is not { } lot) return;
        lot.Retired = date.Trim().Length > 0 ? date.Trim() : "?";
        lot.RetiredNote = note.Trim().Length > 0 ? note.Trim() : null;
    }

    /// <summary>Brings a retired lot back into use (its history unchanged).</summary>
    public static void BringBack(BrassFile f, string lotId)
    {
        if (BrassLots.Find(f, lotId) is not { } lot) return;
        lot.Retired = null;
        lot.RetiredNote = null;
    }

    // ── the case measurements ─────────────────────────────────────────────────────────────────────────────

    /// <summary>How many cases the lot has weighed (newest weights) and how many runout, neck wall and headspace entries.</summary>
    public static CasesSummary Cases(CasesFile? cases, string lotId)
    {
        var lc = cases == null ? null : BrassCases.Of(cases, lotId);
        if (lc == null) return new(0, 0, 0, 0);
        int Count(string kind) => lc.Logs.Count(m => m.Kind == kind);
        return new(BrassCases.Latest(lc).Count, Count(CaseMeasure.Runout), Count(CaseMeasure.NeckWall), Count(CaseMeasure.Headspace));
    }
}
