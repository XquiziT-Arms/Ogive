using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;

namespace Ogive.Core;

/// <summary>One measurement tab of a load as Ogive shows it: where it sits in the appendix, its hidden ID (kept through
/// edits and undo), its title, its charges (GMP's records, base units) and the tab's "Show in report".</summary>
public sealed record MeasureSheet(int Position, long Id, string Title, IReadOnlyList<Charge> Charges, bool ShowInReport = true);

/// <summary>Shots read from typed or pasted text: velocity in m/s, pressure in bar (null when none was given), and how
/// many pieces were not numbers.</summary>
public sealed record ChargeSummary(int Shots, double? VelocityMs, double? SdMs, double? EsMs, double? PressureBar);

/// <summary>Why the chosen charges cannot be merged, or <see cref="None"/> when they can.</summary>
public enum MergeBlock { None, TooFew, Masses, Series }

public sealed record PastedShots(IReadOnlyList<(double Ms, double? Bar)> Shots, int Skipped);

/// <summary>A load's measured shots, kept where GMP keeps them: measurement tabs in the load's &lt;appendix&gt;, read
/// with GMP's <see cref="LoadAppendix"/> and changed only with GMP's <see cref="MeasurementEdit"/>. Every change is
/// one <see cref="LoadDocument.SetAppendixTab"/> (one undo step), so a .grtload written by Ogive opens in GMP as GMP
/// wrote it.</summary>
public static class Measurements
{
    public static IReadOnlyList<MeasureSheet> Sheets(LoadDocument doc) =>
        LoadAppendix.Read(doc).OfType<MeasurementTab>()
            .Select(t => new MeasureSheet(t.Position, t.Id, t.Title, t.Charges, t.ShowInReport)).ToList();

    /// <summary>What a charge's shots say, the one reading the Measured page and the load card share: how many shots
    /// count (not excluded, with a velocity), and GMP's <see cref="ChargeStats"/> of them: the average velocity
    /// (with one shot or more), SD and ES (with two or more) and the average pressure (when one was measured), all in
    /// base units, null where there is nothing to say.</summary>
    public static ChargeSummary Summary(Charge c)
    {
        var st = ChargeStats.For(c, null);
        int n = c.Shots.Count(x => !x.Excluded && c.Velocity(x) is > 0);
        return new(n,
            n > 0 ? st!.Velocity.Avg : null,
            n > 1 ? st!.Velocity.Sd : null,
            n > 1 ? st!.Velocity.Es : null,
            st is { Pressure.Avg: > 0 } ? st.Pressure.Avg : null);
    }

    /// <summary>A charge's name as the Measured page and the load card show it: its own, or "Charge n".</summary>
    public static string ChargeName(Charge c, int index) => c.Name.Length > 0 ? c.Name : Loc.F("Measure.ChargeN", index + 1);

    /// <summary>A new, empty measurement tab (GMP's "Add measurement results"), titled; returns its ID.</summary>
    public static long NewSheet(LoadDocument doc, string title) =>
        doc.AddAppendixTab(MeasurementEdit.SetTitle(MeasurementEdit.NewTab(), title));

    /// <summary>GMP's "Show in report" box of the tab (<see cref="LoadDocument.SetShowInReport"/>, one undo step); the
    /// load card follows it as GMP's report does. False when the tab is gone.</summary>
    public static bool SetShowInReport(LoadDocument doc, long id, bool show)
    {
        if (LoadAppendix.Find(doc, id) is not { } live) return false;
        doc.SetShowInReport(live.Position, show);
        return true;
    }

    public static bool Rename(LoadDocument doc, long id, string title) => Edit(doc, id, t => MeasurementEdit.SetTitle(t, title));

    public static void RemoveSheet(LoadDocument doc, long id)
    {
        if (LoadAppendix.Find(doc, id) is { } found) doc.RemoveAppendixTab(found.Position);
    }

    /// <summary>GMP's +Charge: "Charge N" with the mass GMP gives it (the load's charge, or the ladder's step for that
    /// place). Returns the new charge's index, or -1.</summary>
    public static int AddCharge(LoadDocument doc, long id)
    {
        int index = -1;
        var masses = ImportMass.Masses(doc.Snapshot());
        Edit(doc, id, t =>
        {
            index = MeasurementEdit.ChargeCount(t);
            return MeasurementEdit.AddCharge(t, ImportMass.ForNewCharge(masses, index));
        });
        return index;
    }

    public static bool DeleteCharge(LoadDocument doc, long id, int c) => Edit(doc, id, t => MeasurementEdit.DeleteCharge(t, c));
    public static bool SetChargeName(LoadDocument doc, long id, int c, string name) => Edit(doc, id, t => MeasurementEdit.SetChargeName(t, c, name));
    public static bool SetChargeMass(LoadDocument doc, long id, int c, double kg) => Edit(doc, id, t => MeasurementEdit.SetChargeMass(t, c, kg));
    /// <summary>A shot's velocity, written where the charge reads it: in a LabRadar series, the column in use
    /// (GMP's <see cref="MeasurementEdit.SetShotColumn"/>), else the shot's own velocity.</summary>
    public static bool SetShotVelocity(LoadDocument doc, long id, int c, int s, double ms)
    {
        string column = Sheets(doc).FirstOrDefault(x => x.Id == id) is { } sheet && c >= 0 && c < sheet.Charges.Count
            ? Column(sheet.Charges[c]) : "";
        return Edit(doc, id, t => column.Length > 0 ? MeasurementEdit.SetShotColumn(t, c, s, column, ms) : MeasurementEdit.SetShotVelocity(t, c, s, ms));
    }

    /// <summary>The LabRadar column a charge's velocities are read from, or "" when it is a plain charge.</summary>
    public static string Column(Charge c) => c.Menu.Count > 0 && c.MenuValue.Length > 0 ? c.MenuValue : "";

    /// <summary>A charge takes new shots unless it is a LabRadar series (GMP's CanAddShot: their columns come from
    /// the device).</summary>
    public static bool CanAddShots(Charge c) => c.Menu.Count == 0;
    public static bool SetShotPressure(LoadDocument doc, long id, int c, int s, double bar) => Edit(doc, id, t => MeasurementEdit.SetShotPressure(t, c, s, bar));
    public static bool SetShotExcluded(LoadDocument doc, long id, int c, int s, bool excluded) => Edit(doc, id, t => MeasurementEdit.SetShotExcluded(t, c, s, excluded));
    public static bool DeleteShot(LoadDocument doc, long id, int c, int s) => Edit(doc, id, t => MeasurementEdit.DeleteShot(t, c, s));

    /// <summary>Whether GMP's Merge charges may be offered for these charges (positions in the sheet): two or more, all
    /// of one mass (GMP's <see cref="MeasurementEdit.SameChargeMass"/>), and no LabRadar shot that would lose its velocity
    /// in the first one. The last rule is GMP's too (its app's KeepsVelocities, which Ogive cannot call).</summary>
    public static MergeBlock CanMerge(IReadOnlyList<Charge> charges, IReadOnlyList<int> positions)
    {
        var picked = positions.Distinct().Where(i => i >= 0 && i < charges.Count).Order().Select(i => charges[i]).ToList();
        if (picked.Count < 2) return MergeBlock.TooFew;
        var into = picked[0];
        if (!picked.Skip(1).All(c => MeasurementEdit.SameChargeMass(into.MassKg, c.MassKg))) return MergeBlock.Masses;
        return picked.Skip(1).All(c => c.Shots.All(s => c.Velocity(s) == null || into.Velocity(s) != null))
            ? MergeBlock.None : MergeBlock.Series;
    }

    /// <summary>GMP's Merge charges: the shots of the chosen charges go into the first of them (table order), the others
    /// are removed; one undo step. False, and nothing changes, when <see cref="CanMerge"/> says no.</summary>
    public static bool Merge(LoadDocument doc, long id, IReadOnlyList<int> positions) =>
        Sheets(doc).FirstOrDefault(x => x.Id == id) is { } sheet && CanMerge(sheet.Charges, positions) == MergeBlock.None
        && Edit(doc, id, t => MeasurementEdit.MergeCharges(t, positions));

    /// <summary>Shots added after the charge's last, all in one undo step (GMP's +Shot, then its velocity and pressure).</summary>
    public static bool AddShots(LoadDocument doc, long id, int c, IReadOnlyList<(double Ms, double? Bar)> shots) =>
        shots.Count > 0
        && Sheets(doc).FirstOrDefault(x => x.Id == id) is { } sheet && c >= 0 && c < sheet.Charges.Count && CanAddShots(sheet.Charges[c])
        && Edit(doc, id, t =>
        {
            foreach (var (ms, bar) in shots)
            {
                t = MeasurementEdit.AddShot(t, c);
                var s = Named(Named(t, "charge").ElementAt(c), "shot").Count() - 1;
                t = MeasurementEdit.SetShotVelocity(t, c, s, ms);
                if (bar is > 0) t = MeasurementEdit.SetShotPressure(t, c, s, bar.Value);
            }
            return t;
        });

    // GMP reads the names in any case (GRT wrote both)
    static IEnumerable<XElement> Named(XElement e, string name) =>
        e.Elements().Where(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

    internal static bool Edit(LoadDocument doc, long id, Func<XElement, XElement> edit)
    {
        if (LoadAppendix.Find(doc, id) is not { } found) return false;
        doc.SetAppendixTab(found.Position, edit(found.Tab));
        return true;
    }

    /// <summary>Reads typed or pasted shots: one shot per line, or several on a line split by spaces, tabs or
    /// semicolons (commas too where the comma is not the decimal sign). A line of exactly two numbers is a velocity
    /// and a pressure when <paramref name="pairs"/> is set (every line has two); otherwise every number is a velocity.
    /// Velocities in <paramref name="velocity"/>, pressures in <paramref name="pressure"/>; both returned in base units.
    /// Nothing at or below 0 is a shot.</summary>
    public static PastedShots Parse(string text, UnitDef velocity, UnitDef pressure, CultureInfo culture)
    {
        bool commaSplits = culture.NumberFormat.NumberDecimalSeparator != ",";
        var seps = commaSplits ? new[] { ' ', '\t', ';', ',' } : new[] { ' ', '\t', ';' };
        var lines = text.Replace("\r", "").Split('\n')
            .Select(l => l.Split(seps, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(l => l.Length > 0).ToList();
        bool pairs = lines.Count > 0 && lines.All(l => l.Length == 2);
        var shots = new List<(double, double?)>();
        int skipped = 0;
        foreach (var line in lines)
        {
            if (pairs)
            {
                if (Format.TryParse(line[0], culture, out var v) && v > 0)
                {
                    double? bar = Format.TryParse(line[1], culture, out var p) && p > 0 ? pressure.ToBase(p) : null;
                    if (bar is null) skipped++;
                    shots.Add((velocity.ToBase(v), bar));
                }
                else skipped++;
                continue;
            }
            foreach (var piece in line)
            {
                if (Format.TryParse(piece, culture, out var v) && v > 0) shots.Add((velocity.ToBase(v), null));
                else skipped++;
            }
        }
        return new(shots, skipped);
    }
}
