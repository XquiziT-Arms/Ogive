using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;

namespace Ogive.Core;

/// <summary>One way to bring a chronograph's or a pressure trace's file in: GMP's device, the key of its menu text, what
/// the file picker asks for and what GMP's Measure tab does with it (<c>MeasurementTabViewModel.ImportItems</c>).</summary>
public sealed record ImportKind(ImportDevice Device, string NameKey, string FileKind, string[] Extensions, bool Folder = false);

/// <summary>What one file gave: its name, how many charges and shots, or why nothing came of it (a calm text).</summary>
public sealed record ImportFile(string Name, int Charges, int Shots, string? Problem, bool LabelledFps = false, bool Unreadable = false);

/// <summary>One charge as it will be added: the name and mass (kg) GMP's <see cref="ImportMass"/> gives it, its shots,
/// how many count (a velocity above 0, not excluded) and the average velocity of those (m/s, as read; the Measured page's
/// own reading, <see cref="Measurements.Summary"/>), which shows a wrong unit at a glance. It was the
/// first shot's velocity, shown unlabelled; it is the string's average now, labelled.</summary>
public sealed record ImportCharge(string Name, double MassKg, int Shots, int Counted, string Note, double? AverageMs = null);

/// <summary>What an import will add, read and shown before anything is written. <see cref="Charges"/> are GMP's own
/// &lt;charge&gt; elements, appended as they are.</summary>
public sealed record ImportPlan(ImportDevice Device, IReadOnlyList<ImportFile> Files, IReadOnlyList<XElement> Charges, IReadOnlyList<ImportCharge> Rows)
{
    public int Shots => Rows.Sum(r => r.Shots);
    public bool CanAdd => Charges.Count > 0;
    public bool AskGarmin => Device == ImportDevice.GarminXero && Files.Any(f => f.LabelledFps);
}

/// <summary>GMP's Measure "Import ▸" for Ogive's Measure page. The reading is GMP's <see cref="MeasurementImport"/>
/// (files) and <see cref="ImportMass"/> (the ladder's masses), applied as <c>MeasurementTabViewModel.ReadImportAsync</c>
/// does; the writing is GMP's <see cref="MeasurementEdit.AppendCharges"/> as one undo step. GMP's readers skip rows they
/// cannot read without counting them, so what is reported as left out is a whole file or a series without shots.</summary>
public static class MeasureImport
{
    /// <summary>GMP's menu order.</summary>
    public static readonly IReadOnlyList<ImportKind> Kinds =
    [
        new(ImportDevice.Caldwell, "Import.Caldwell", "CSV", ["csv"]),
        new(ImportDevice.LabradarFile, "Import.LabradarFile", "CSV", ["csv"]),
        new(ImportDevice.LabradarFolder, "Import.LabradarFolder", "", [], true),
        new(ImportDevice.MagnetoSpeed, "Import.MagnetoSpeed", "CSV", ["csv"]),
        new(ImportDevice.ProChrono, "Import.ProChrono", "CSV", ["csv"]),
        new(ImportDevice.GarminXero, "Import.GarminXero", "Garmin Xero", ["xlsx", "xls", "csv"]),
        new(ImportDevice.FxConnect, "Import.FxConnect", "CSV", ["csv"]),
        new(ImportDevice.Athlon, "Import.Athlon", "Excel", ["xlsx"]),
        new(ImportDevice.GRTrace, "Import.GRTrace", "GRTrace", ["grtrace"]),
        new(ImportDevice.PressureTrace, "Import.PressureTrace", "PressureTrace II", ["ptc"]),
    ];

    public static ImportKind Kind(ImportDevice d) => Kinds.First(k => k.Device == d);

    /// <summary>Whether a file is one this window can import by dropping it: any of the extensions of a device.</summary>
    public static bool Droppable(string path) =>
        Kinds.Any(k => k.Extensions.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase));

    static string Ext(string p) => Path.GetExtension(p).TrimStart('.').ToLowerInvariant();

    /// <summary>Files of different kinds dropped together (.xls and .xlsx are one kind, a workbook): refused rather
    /// than each read as the first one's device.</summary>
    public static bool Mixed(IReadOnlyList<string> paths)
    {
        static string Family(string e) => e is "xls" or "xlsx" ? "xls" : e;
        return paths.Count > 1 && paths.Any(p => Family(Ext(p)) != Family(Ext(paths[0])));
    }

    /// <summary>Whether every file is of a kind <paramref name="kind"/> reads (a folder device reads no dropped file).</summary>
    public static bool Reads(ImportKind kind, IReadOnlyList<string> paths) =>
        !kind.Folder && paths.All(p => kind.Extensions.Contains(Ext(p), StringComparer.OrdinalIgnoreCase));

    /// <summary>The device a dropped file most likely comes from: .ptc and .grtrace say so; for the others the devices
    /// are tried in GMP's order and the first that reads shots (and no unit it refuses) is taken. Null when none does.
    /// GMP never guesses, so this is Ogive's own: it reads the file (run it off the UI thread).</summary>
    public static ImportDevice? Guess(IReadOnlyList<string> paths) => Guess(paths, out _);

    /// <summary><see cref="Guess(IReadOnlyList{string})"/>, with why nothing was guessed when there is a reason to say:
    /// files of different kinds dropped together (each would be read as the first one's device), or a file that cannot
    /// be read at all (too large, gone, locked).</summary>
    public static ImportDevice? Guess(IReadOnlyList<string> paths, out string? problem)
    {
        problem = null;
        if (paths.Count == 0) return null;
        string ext = Ext(paths[0]);
        if (Mixed(paths)) { problem = Loc.T("Import.Mixed"); return null; }
        if (ext == "ptc") return ImportDevice.PressureTrace;
        if (ext == "grtrace") return ImportDevice.GRTrace;
        foreach (var k in Kinds.Where(k => !k.Folder && k.Device is not (ImportDevice.PressureTrace or ImportDevice.GRTrace)
                     && k.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)))
        {
            try
            {
                var r = MeasurementImport.ReadFile(k.Device, paths[0], false, false);
                if (r.UnknownUnit == null && r.Charges.Any(c => c.Elements().Any())) return k.Device;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // the file itself cannot be read (too large, gone, locked): no other device would read it either
                problem = Loc.F("Import.Failed", Path.GetFileName(paths[0]), Trouble.Reason(e));
                return null;
            }
            catch (Exception e)
            {
                // anything else the reader throws (a parse it cannot make, an unexpected state) means only that this
                // device does not read the file: the next one is tried
                if (e is not (NotSupportedException or FormatException or OverflowException or InvalidDataException or System.Xml.XmlException))
                    Trouble.Log("import-guess", e);
            }
        }
        return null;
    }

    /// <summary>The reports of a LabRadar folder (GMP's <see cref="LabradarImport.FindReports"/>); a calm problem text in
    /// <paramref name="problem"/> when there are none or the folder cannot be read.</summary>
    public static IReadOnlyList<string> FolderFiles(string folder, out string? problem)
    {
        problem = null;
        try
        {
            var files = LabradarImport.FindReports(folder);
            if (files.Count == 0) problem = Loc.F("Import.NothingFound", folder);
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problem = Loc.F("Import.Failed", folder, Trouble.Reason(e));
            return [];
        }
    }

    /// <summary>Reads the files as GMP's Measure tab does. <paramref name="doc"/> gives the ladder's masses; ProChrono
    /// files are metric or imperial as told; Garmin Xero speeds labelled FPS are m/s when <paramref name="garminMs"/>.
    /// Never throws for a bad file: that file's problem is in the plan and the others still read.</summary>
    public static ImportPlan Read(LoadDocument doc, ImportDevice device, IReadOnlyList<string> files, bool proChronoMetric = false, bool garminMs = false)
    {
        (string Name, ImportResult? Result, string? Error) One(string file, bool ms)
        {
            string name = Path.GetFileName(file);
            try { return (name, MeasurementImport.ReadFile(device, file, proChronoMetric, ms), null); }
            catch (Exception e) when (e is InvalidDataException or FormatException or OverflowException or System.Xml.XmlException)
            { return (name, null, Loc.T("Import.Damaged")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            { Trouble.Log("import", e); return (name, null, Trouble.Reason(e)); }
        }
        var results = files.Select(f => One(f, false)).ToList();
        if (device == ImportDevice.GarminXero && garminMs)
            for (int i = 0; i < results.Count; i++)
                if (results[i].Result?.LabelledFps == true) results[i] = One(files[i], true);

        var masses = ImportMass.Masses(doc.Snapshot());
        var charges = new List<XElement>();
        var outcomes = new List<ImportFile>();
        bool restart = !KeepsOwnMasses(device);
        foreach (var (name, result, error) in results)
        {
            if (result == null) { outcomes.Add(new(name, 0, 0, Loc.F("Import.Failed", name, error ?? ""), false, true)); continue; }
            var read = result.Charges;
            string? problem = result.UnknownUnit is { } unit ? Loc.F("Import.UnknownUnit", name, unit)
                : read.Count == 0 ? Loc.F("Import.NothingFound", name) : null;
            if (restart) ImportMass.Apply(read, masses);
            charges.AddRange(read);   // as GMP (:1079): always, a refused unit included (its readers return no charges then)
            outcomes.Add(new(name, read.Count, read.Sum(c => c.Elements().Count(e => e.Name.LocalName == "shot")), problem, result.LabelledFps));
        }
        if (device == ImportDevice.PressureTrace) ImportMass.Apply(charges, masses);
        return new(device, outcomes, charges, Rows(charges));
    }

    /// <summary>The devices whose series get no ladder mass per file (GMP's list at <c>MeasurementTabViewModel.cs:1078</c>,
    /// pinned against GMP's source by the tests): LabRadar and the traces.</summary>
    public static bool KeepsOwnMasses(ImportDevice device) =>
        device is ImportDevice.LabradarFile or ImportDevice.LabradarFolder or ImportDevice.PressureTrace or ImportDevice.GRTrace;

    /// <summary>The plan's charges as GMP's reader of a measurement tab sees them (the same parse the sheet uses once added).</summary>
    static IReadOnlyList<ImportCharge> Rows(IReadOnlyList<XElement> charges)
    {
        if (charges.Count == 0) return [];
        var tab = (MeasurementTab)LoadAppendix.Parse(MeasurementEdit.AppendCharges(MeasurementEdit.NewTab(), charges));
        return tab.Charges.Select((c, i) => new ImportCharge(Measurements.ChargeName(c, i), c.MassKg, c.Shots.Count,
            c.Shots.Count(s => !s.Excluded && c.Velocity(s) is > 0), c.Note, Measurements.Summary(c).VelocityMs)).ToList();
    }

    /// <summary>The same import with other charges (filed under a test plan), its rows read again.</summary>
    public static ImportPlan WithCharges(ImportPlan plan, IReadOnlyList<XElement> charges) => plan with { Charges = charges, Rows = Rows(charges) };

    /// <summary>Adds the plan's charges after the last charge of a sheet: one undo step. False when the sheet is gone or
    /// the load is locked.</summary>
    public static bool AddTo(LoadDocument doc, long sheetId, ImportPlan plan) =>
        plan.CanAdd && !doc.Locked && Measurements.Edit(doc, sheetId, t => MeasurementEdit.AppendCharges(t, plan.Charges));

    /// <summary>Adds them as a new sheet (GMP's AddImportTabAsync): one undo step; its ID, or 0 with nothing to add or a locked load.</summary>
    public static long AddAsNewSheet(LoadDocument doc, ImportPlan plan, string title) =>
        plan.CanAdd && !doc.Locked ? doc.AddAppendixTab(MeasurementEdit.SetTitle(MeasurementEdit.AppendCharges(MeasurementEdit.NewTab(), plan.Charges), title)) : 0;
}
