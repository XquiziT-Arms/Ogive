using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>Chrono vs Sim: the measured charges of a sheet against the load run at each charge, by GMP's own
/// <see cref="ChronoVsSim.Compute"/> (the load at that exact charge, the ladder off).</summary>
public static class ChronoSim
{
    public static bool Usable(IReadOnlyList<Charge> charges) => ChronoVsSim.Usable(charges);

    public static ChronoVsSimResult Compute(XDocument load, Settings settings, IReadOnlyList<Charge> charges) =>
        ChronoVsSim.Compute(load, settings, charges);
}

/// <summary>Powder Calibration as GMP's window runs it (its PowderCalibrationViewModel): the offsets with
/// <see cref="PowderCalibration.Compute(PowderModel, IEnumerable{CalibrationFile}, Settings, CancellationToken)"/>, the
/// fit with <see cref="PowderCalibrationFit.Run"/> and the window's own options (Qex, pc, pcd and pn locked until
/// unlocked, anchored on the start model), the result saved in the user database with
/// <see cref="PowderCalibrationSave"/>. In BNP1 mode only Ba is fitted (<see cref="PowderCalibrationFit.RunBnp1"/>) and
/// kept in GMP's BNP1 powder store. No fitting of Ogive's own.</summary>
public static class Calibration
{
    public const double DefaultPressureWeight = 0.5;

    /// <summary>The window's lock boxes at first: the opt-in values are locked.</summary>
    public static IReadOnlySet<string> DefaultLocked => PowderCalibrationFit.OptIn.ToHashSet();

    /// <summary>Every value the fit can move (a lock box each): Ba, a0, z1, z2, k, then Qex, pc, pcd, pn.</summary>
    public static IReadOnlyList<string> Lockable => [.. PowderCalibrationFit.Fitted, .. PowderCalibrationFit.OptIn];

    /// <summary>GMP's "Ba only": every lock box ticked but Ba's.</summary>
    public static IReadOnlySet<string> BaOnly => Lockable.Where(n => n != "Ba").ToHashSet();

    /// <summary>The model of Gordon's Reloading Tool, whatever the app runs (GMP's GrtSettings).</summary>
    public static Settings Grt(Settings s) => s with { Model = InteriorModel.Grt };

    /// <summary>The measured loads for one powder: each load that has the powder and at least one usable measured
    /// charge, read by GMP's <see cref="PowderCalibration.Of"/>. Loads without either are left out.</summary>
    public static IReadOnlyList<CalibrationFile> Files(IEnumerable<(string Name, XDocument Load)> loads, PowderName powder)
    {
        var files = new List<CalibrationFile>();
        foreach (var (name, load) in loads)
        {
            try
            {
                var f = PowderCalibration.Of(name, load);
                if (f.Powder.Equals(powder)) files.Add(f);
            }
            catch (InvalidDataException) { }
        }
        return files;
    }

    public static FitOptions Options(double pressureWeight, IEnumerable<string> locked, PowderModel anchor) =>
        new(pressureWeight, new HashSet<string>(locked), Also: new HashSet<string>(PowderCalibrationFit.OptIn), Anchor: anchor);

    public static CalibrationResult Offsets(PowderModel model, IReadOnlyList<CalibrationFile> files, Settings settings, CancellationToken ct = default) =>
        PowderCalibration.Compute(model, files, Grt(settings), ct);

    public static CalibrationResult Offsets(PowderModel model, IReadOnlyList<CalibrationFile> files, Settings settings, Bnp1Powder powder, CancellationToken ct = default) =>
        PowderCalibration.Compute(model, files, settings, powder, ct);

    /// <summary>GMP's Fit: from <paramref name="start"/>, pulled toward <paramref name="anchor"/> (what Reset goes back
    /// to). A run that did nothing (0 runs) gives the start back.</summary>
    public static FitResult Fit(PowderModel start, PowderModel anchor, IReadOnlyList<CalibrationFile> files, Settings settings,
        double pressureWeight, IEnumerable<string> locked, IProgress<FitProgress>? progress, CancellationToken ct) =>
        PowderCalibrationFit.Run(start, files, Grt(settings), Options(pressureWeight, locked, anchor), progress, ct);

    /// <summary>The files with each measured speed worked back to the muzzle (GMP's AtMuzzle): Kolbe's model gives the
    /// speed at the muzzle. A load with no bullet BC, or no distance, keeps its speeds as measured.</summary>
    public static IReadOnlyList<CalibrationFile> AtMuzzle(IReadOnlyList<CalibrationFile> files, double? distanceM) =>
        distanceM > 0 ? [.. files.Select(f => PowderCalibration.AtMuzzle(f, distanceM))] : files;

    /// <summary>The Ba a Kolbe fit starts from: the powder's own, never a saved fit, so the same loads give the
    /// same answer again. Null when the powder has none of this base: the Ba on screen is the start then.</summary>
    public static double? OriginalBa(Bnp1PowderStore? store, IReadOnlyList<CalibrationFile> files, Bnp1Base kind, CancellationToken ct) =>
        files.Count > 0 && store?.Original(files[0].Load, ct) is { } o && o.Base == kind ? o.Ba : null;

    public static Bnp1FitResult FitBnp1(Bnp1Base kind, double startBa, IReadOnlyList<CalibrationFile> files, Settings settings,
        double pressureWeight, IProgress<FitProgress>? progress, CancellationToken ct) =>
        PowderCalibrationFit.RunBnp1(kind, startBa, files, settings, progress, ct, new FitOptions(pressureWeight));

    /// <summary>How well Gordon's model <paramref name="m"/> matches the loads (lower is better), with no
    /// pull toward a start: a fit whose score is not below the start's did not help and is not saved.</summary>
    public static double Score(CalibrationResult offsets, PowderModel m, double pressureWeight) =>
        PowderCalibrationFit.Score(offsets, m, m, pressureWeight);

    /// <summary>The same for Kolbe's Ba.</summary>
    public static double ScoreBnp1(CalibrationResult offsets, double ba, double pressureWeight) =>
        PowderCalibrationFit.ScoreBnp1(offsets, ba, ba, pressureWeight);

    /// <summary>The user's own entry for the powder, when there is one (Update or a dated copy).</summary>
    public static UserEntry? Own(UserDb user, PowderModel m) => PowderCalibrationSave.FindUserEntry(user, m.Key);

    /// <summary>Saves the model as GMP does: over the user's own entry (<paramref name="update"/>), else as a dated
    /// copy. Returns the entry as written, whose name is the one saved (the user database may add " CopyN").</summary>
    public static UserEntry Save(UserDb user, PowderModel m, bool update, DateTime today) => Save(user, m, update, today, out _);

    /// <summary><see cref="Save(UserDb, PowderModel, bool, DateTime)"/>, with the entry it wrote over
    /// (<paramref name="replaced"/>), or null when it added a copy: what Undo puts back.</summary>
    public static UserEntry Save(UserDb user, PowderModel m, bool update, DateTime today, out UserEntry? replaced)
    {
        replaced = update ? Own(user, m) : null;
        if (replaced is { } own) return user.Update("propellant", own, PowderCalibrationSave.UpdateOf(own, m));
        return user.Add("propellant", PowderCalibrationSave.ToEntry(m, PowderCalibrationSave.CopyName(m.Key, today)));
    }

    /// <summary>Undo of <see cref="Save"/> as GMP's UndoWrite does it: an updated entry is put back as it was
    /// (<paramref name="before"/>), a new copy is taken out again. False, and nothing written, when the entry has
    /// changed since (GMP's "changed since, left as it is").</summary>
    public static bool UndoSave(UserDb user, UserEntry written, UserEntry? before) =>
        before is null ? user.Delete("propellant", written) : user.Restore("propellant", written, before);

    /// <summary>What a Kolbe Save writes, by GMP's rule, before it is named. Copied from GMP's
    /// PowderCalibrationViewModel.SaveBnp1, which lives only in GMP's App, so no test can run GMP's own (CalibUndoTests
    /// checks each case of the rule as copied). A fit is "fitted" from the files named, anything else the user's own
    /// ("user"), with the covolume and heat loss it was calibrated with. An unchanged starting value (the book's or a
    /// maker's), seed or User line is not written: null.</summary>
    public static Bnp1Entry? Bnp1ToSave(Bnp1Entry? loaded, bool fromFit, Bnp1Base kind, double ba, string names, DateTime utcNow,
        bool covolume, double heatLoss)
    {
        bool edited = loaded is null || ba != loaded.Ba || kind != loaded.Base;
        if (!fromFit && !edited && (Bnp1Book.IsStarting(loaded) || loaded!.Id is not null || loaded.Source is Bnp1Entry.SeededSource)) return null;
        return (fromFit ? new Bnp1Entry(kind, ba, "fitted", names, utcNow) : new Bnp1Entry(kind, ba, "user", null, utcNow))
            with { Covolume = covolume, HeatLoss = heatLoss };
    }

    /// <summary>The names GMP records with a fitted Ba: the file names of the loads in the fit, comma separated.</summary>
    public static string Bnp1Names(IEnumerable<string> paths) => string.Join(", ", paths.Select(Path.GetFileName));

    /// <summary>The User line on screen as the store has it now: what its kept name updates and Undo puts back.</summary>
    public static Bnp1Entry? Bnp1Line(Bnp1PowderStore store, PowderName powder, Bnp1Entry? loaded) =>
        loaded?.Id is { } id ? store.Lines(powder).FirstOrDefault(l => l.Id == id) : null;

    /// <summary>The name a save suggests: the line's own, else the first ticked load's file name (made free).</summary>
    public static string Bnp1Suggested(Bnp1PowderStore store, PowderName powder, Bnp1Entry? line, string? firstPath) =>
        line is not null ? Bnp1Powders.LineName(line)
        : store.FreeName(powder, firstPath is null ? Loc.T("KolbeList.LineUnnamed") : Path.GetFileNameWithoutExtension(firstPath));

    /// <summary>GMP's SaveBnp1 after the name is asked: the name of the line on screen kept updates that line, any other name
    /// is a new User line. Returns the line as saved; <paramref name="before"/> is the updated line as it was.</summary>
    public static Bnp1Entry Bnp1Save(Bnp1PowderStore store, PowderName powder, Bnp1Entry entry, Bnp1Entry? line, string suggested, string name,
        out Bnp1Entry? before)
    {
        name = name.Trim();
        before = line is not null && string.Equals(name, suggested, StringComparison.CurrentCultureIgnoreCase) ? line : null;
        Editing.OutsideCopies.BeforeBnp1Write(store);   // Never a silent overwrite
        return store.SetLine(powder, entry with { Id = before?.Id, Name = store.FreeName(powder, name, before?.Id), Note = before?.Note });
    }

    /// <summary>GMP's UndoBnp1Save: the updated line put back as it was, or the new one taken out. False, and nothing
    /// written, when the line is no longer the one written.</summary>
    public static bool UndoBnp1(Bnp1PowderStore store, PowderName powder, Bnp1Entry? before, Bnp1Entry written)
    {
        if (written.Id is not { } id || store.Lines(powder).FirstOrDefault(l => l.Id == id) != written) return false;
        Editing.OutsideCopies.BeforeBnp1Write(store);   // Never a silent overwrite
        if (before != null) store.SetLine(powder, before);
        else store.RemoveLine(powder, id);
        return true;
    }

    /// <summary>The fitted values put into the load, one undo step: only the values the fit can move (Ba, a0, z1, z2,
    /// k, Qex, pc, pcd, pn), so the powder's name, lot and temperature stay the load's. GMP's Apply to files does the
    /// same to files on disk; Ogive does it to the open load, which the user then saves.</summary>
    public static void UseInLoad(LoadSession session, PowderModel m)
    {
        var entry = PowderCalibrationSave.ToEntry(m, m.Key.Name);
        var only = Lockable.ToHashSet();
        using (session.UndoStep()) DbEntry.Apply("propellant", entry.Get, session.Doc, only.Contains);
    }

    /// <summary>The data-rule warnings of a row, as GMP's keys.</summary>
    public static IReadOnlyList<string> Warnings(CalibrationRow row) =>
        row.Failed ? [] : PowderCalibration.DataRuleWarnings(row, row.LoadRatio ?? 1);
}

public enum AutoFitOrigin { Database, UserDb, Load }

/// <summary>The library or user database could not be read, so the original powder cannot be looked up: Auto Fit
/// refuses rather than start from the load's own powder.</summary>
public sealed class AutoFitDatabaseException(string reason) : Exception(reason);

/// <summary>Where OBT Auto Fit starts: the original powder (the database's, else the user's own, else the load's), how
/// it was found, and the chrono strings of the load (one per measured charge, its velocity taken back to the muzzle).
/// <see cref="OriginalLoad"/> is the load with the original powder in it, which Kolbe's half runs and seeds its Ba
/// from (GMP's NewAutoFit).</summary>
public sealed record AutoFitStart(PowderModel Original, AutoFitOrigin Origin, IReadOnlyList<AutoFitString> Strings, XDocument OriginalLoad);

/// <summary>OBT Auto Fit, all by GMP's <see cref="ObtAutoFit"/>: always from the original powder,
/// the user ticks the strings to use, Chrono vs Sim before and after, nothing saved until the user accepts; then
/// Gordon's fitted powder goes to the user database ("Name (fitted date)") and into the load, and Kolbe's
/// fitted Ba becomes the User line "Auto Fit date" of the original powder and the load's own Ba.</summary>
public static class AutoFit
{
    /// <summary>GMP's NewAutoFit. Throws InvalidDataException (<see cref="ObtAutoFit.NoStrings"/>) when the load has no
    /// usable measured charge, or a string cannot be taken to the muzzle, and <see cref="AutoFitDatabaseException"/>
    /// when a database cannot be read.</summary>
    public static AutoFitStart Start(XDocument load, ReloadingDb db, UserDb user, double chronoM, double g1, double g7)
    {
        var strings = ObtAutoFit.Strings(load, chronoM, g1, g7);
        var own = PowderModel.From(load);
        // Always from the original powder. A database that cannot be read must not pass for "not in the
        // databases", or a load that holds an earlier fit would be fitted again from that fit.
        if (!db.Available) throw new AutoFitDatabaseException(db.Reason ?? "");
        if (user.Error("propellant") is { } userError) throw new AutoFitDatabaseException(userError);
        IReadOnlyList<PowderRow> rows;
        try { rows = PowderSearch.Load(db, user); }
        catch (Exception e) when (e is System.Data.Common.DbException or IOException or UnauthorizedAccessException)
        {
            Trouble.Log("Auto Fit database", e);
            throw new AutoFitDatabaseException(Trouble.Reason(e));
        }
        var row = ObtAutoFit.FindOriginal(own.Key, rows, own.Text("lotid"));
        var original = row is null ? own : ObtAutoFit.Original(load, row.Get);
        var origin = row is null ? AutoFitOrigin.Load : row.User ? AutoFitOrigin.UserDb : AutoFitOrigin.Database;
        return new(original, origin, strings, row is null ? load : PowderSynthesis.WithPropellant(load, row.Get));
    }

    /// <summary>The Kolbe Ba Kolbe's half starts from: the store's original for the original powder (GMP's
    /// <c>store.Original(originalLoad)</c>); null without a store, or when the powder has none.</summary>
    public static Bnp1Powder? KolbeStart(Bnp1PowderStore? store, AutoFitStart start, CancellationToken ct) =>
        store?.Original(start.OriginalLoad, ct);

    public static IReadOnlySet<int> All(AutoFitStart start) => Enumerable.Range(0, start.Strings.Count).ToHashSet();

    /// <summary>GMP's AcceptFitAsync: Gordon's fitted powder (when given) saved in the user database under its
    /// dated name, Kolbe's fitted Ba (when given) saved as a User line of <paramref name="kolbePowder"/> (the original
    /// powder) under a free name, then both put in the load in one undo step (Gordon's powder, then the load's own Ba).
    /// When Kolbe's line cannot be written after Gordon's entry was, Gordon's still goes in the load and
    /// <paramref name="kolbeError"/> holds the error; when nothing could be written, the error is thrown.</summary>
    public static AutoFitSaved Accept(LoadSession session, UserDb user, PowderModel? fitted, string name,
        Bnp1Entry? kolbe, PowderName kolbePowder, out Exception? kolbeError)
    {
        kolbeError = null;
        UserEntry? added = fitted is null ? null : user.Add("propellant", PowderCalibrationSave.ToEntry(fitted, name));
        Bnp1Entry? line = null;
        if (kolbe is not null)
        {
            try
            {
                if (session.Bnp1Store is not { } store) throw new InvalidOperationException("Kolbe powders list not loaded");
                Editing.OutsideCopies.BeforeBnp1Write(store);   // Never a silent overwrite
                line = store.SetLine(kolbePowder, kolbe with { Name = store.FreeName(kolbePowder, kolbe.Name ?? "") });
            }
            catch (Exception e) when (added is not null && e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentOutOfRangeException)
            {
                kolbeError = e;
            }
        }
        using (session.UndoStep())
        {
            if (added is not null) DbEntry.Apply("propellant", added.Get, session.Doc);
            if (line is not null) Bnp1LoadBa.Set(session.Doc, line);
        }
        return new(added?.Get("pname"), line?.Name);
    }

    /// <summary>Gordon's half only, as before GMP. Returns the name as saved.</summary>
    public static string Accept(LoadSession session, UserDb user, PowderModel fitted, string name) =>
        Accept(session, user, fitted, name, null, fitted.Key, out _).GordonsName!;
}

/// <summary>What Auto Fit's Use saved: Gordon's entry name and Kolbe's User line name, each null when not saved.</summary>
public sealed record AutoFitSaved(string? GordonsName, string? KolbeLine);
