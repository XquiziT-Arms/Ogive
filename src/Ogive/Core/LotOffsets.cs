using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>A lot's strings in a load against the model (model estimates): GMP's Chrono vs Sim mean offset (measured less
/// the model, m/s) and Powder Calibration's average velocity deviation (1 − measured ÷ predicted, as a fraction).</summary>
public sealed record LotReading(int Strings, int Shots, double? OffsetMs, double? VmaxDev, int Ran)
{
    public static readonly LotReading None = new(0, 0, null, null, 0);
}

/// <summary>What a lot's strings say against the model, worked out only by GMP's code: Chrono vs Sim
/// (<see cref="ChronoVsSim.Compute"/>, through <see cref="ChronoSim"/>) for the offset, and Powder Calibration
/// (<see cref="PowderCalibration.Compute"/>, through <see cref="Calibration"/>) for the new-lot check. Every reading is
/// made on a copy of the load: nothing here writes a load, and nothing changes a load from a lot.</summary>
public static class LotOffsets
{
    /// <summary>GMP's charges of the strings, in the load's order (a string no longer on its sheet is left out).</summary>
    public static IReadOnlyList<Charge> ChargesOf(LoadDocument doc, IReadOnlyList<MeasuredString> strings)
    {
        var sheets = Measurements.Sheets(doc).ToDictionary(s => s.Position);
        var list = new List<Charge>();
        foreach (var s in strings)
            if (sheets.TryGetValue(s.SheetPosition, out var sheet) && s.Charge >= 0 && s.Charge < sheet.Charges.Count)
                list.Add(sheet.Charges[s.Charge]);
        return list;
    }

    /// <summary>The lot's measured velocity offset: GMP's Chrono vs Sim over the strings, each run at its own charge with
    /// the load's settings (as the Measured page's Chrono vs Sim). Null offset when no string ran.</summary>
    public static LotReading Offset(LoadDocument doc, Settings settings, IReadOnlyList<MeasuredString> strings, CancellationToken ct = default)
    {
        var charges = ChargesOf(doc, strings);
        int shots = strings.Sum(s => s.Spread.Shots);
        if (!ChronoSim.Usable(charges)) return new(strings.Count, shots, null, null, 0);
        ct.ThrowIfCancellationRequested();
        var r = ChronoSim.Compute(doc.Snapshot(), settings, charges);
        return new(strings.Count, shots, r.MeanOffsetMs, null, r.Matched);
    }

    /// <summary>A copy of the load holding only the given strings: every other charge taken off with GMP's
    /// <see cref="MeasurementEdit.DeleteCharge"/>, and a sheet left with none taken away. The load itself is untouched.</summary>
    public static LoadDocument Filtered(LoadDocument doc, IReadOnlyList<MeasuredString> keep)
    {
        var copy = new LoadDocument(doc.Snapshot(), doc.Path);
        var kept = keep.Select(s => (s.SheetPosition, s.Charge)).ToHashSet();
        foreach (var sheet in Measurements.Sheets(copy).ToList())
        {
            for (int c = sheet.Charges.Count - 1; c >= 0; c--)
                if (!kept.Contains((sheet.Position, c))) Measurements.DeleteCharge(copy, sheet.Id, c);
        }
        foreach (var sheet in Measurements.Sheets(copy).Where(s => s.Charges.Count == 0).ToList())
            Measurements.RemoveSheet(copy, sheet.Id);
        return copy;
    }

    /// <summary>The new-lot check: the lot's strings through GMP's Powder Calibration, run with the load's own powder (in
    /// BNP1 mode with <paramref name="bnp"/>, as the Powder Calibration sheet runs it). Null when the copy has no charge
    /// Powder Calibration takes (GMP's <see cref="PowderCalibration.Of"/> says why).</summary>
    public static CalibrationResult? Calibrate(LoadDocument filtered, Settings settings, Bnp1Powder? bnp, CancellationToken ct = default)
    {
        var load = filtered.Snapshot();
        CalibrationFile file;
        try { file = PowderCalibration.Of(filtered.Path ?? "", load); }
        catch (InvalidDataException) { return null; }
        var model = PowderModel.From(load);
        return bnp is null ? Calibration.Offsets(model, [file], settings, ct) : Calibration.Offsets(model, [file], settings, bnp, ct);
    }

    /// <summary>The whole check of a lot: the offset by Chrono vs Sim and the deviation by Powder Calibration.</summary>
    public static LotReading Check(LoadDocument doc, Settings settings, IReadOnlyList<MeasuredString> strings, Bnp1Powder? bnp,
        CancellationToken ct = default)
    {
        var offset = Offset(doc, settings, strings, ct);
        if (strings.Count == 0) return offset;
        var cal = Calibrate(Filtered(doc, strings), settings, bnp, ct);
        return offset with { VmaxDev = cal?.Vmax?.Average };
    }

    /// <summary>The BNP1 powder the Powder Calibration sheet would run the load with (its saved base and Ba), or null when
    /// the settings are not BNP1 or the load's powder has none.</summary>
    public static Bnp1Powder? Bnp1Of(Settings settings, Bnp1PowderStore? store, LoadDocument doc)
    {
        if (settings.Model != InteriorModel.Bnp1 || store is null) return null;
        try
        {
            return BurnRate.Read(store, doc).Entry is { } e ? new Bnp1Powder(e.Base, e.Ba, e.Source == Bnp1Entry.SeededSource) : null;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>This lot's offset less the other lot's (m/s), when both have one.</summary>
    public static double? Difference(LotReading mine, LotReading other) =>
        mine.OffsetMs is { } a && other.OffsetMs is { } b ? a - b : null;
}
