using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;
using Grt.Core.Import.ShotMarker;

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
    /// <summary>ShotMarker: each string's Shot group tab (its target, hits and scores, as GMP's import adds it), added with
    /// the charges in the same undo step. Empty for every other device.</summary>
    public IReadOnlyList<XElement> Groups { get; init; } = [];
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
        new(ImportDevice.ShotMarker, "Import.ShotMarker", "ShotMarker", ["csv", "tar"]),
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
        if (ext == "tar") return ImportDevice.ShotMarker;
        // a ShotMarker shot log is told by its own column row (x mm, y mm), which no chronograph's file has: tried first
        if (ext == "csv" && LooksLikeShotMarker(paths[0])) return ImportDevice.ShotMarker;
        foreach (var k in Kinds.Where(k => !k.Folder && k.Device is not (ImportDevice.PressureTrace or ImportDevice.GRTrace or ImportDevice.ShotMarker)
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

    /// <summary>Whether a .csv is a ShotMarker shot log: its first lines name ShotMarker or carry its column row. Reads
    /// the start of the file only; false when it cannot be read.</summary>
    static bool LooksLikeShotMarker(string path)
    {
        try
        {
            using var r = new StreamReader(path);
            for (int i = 0; i < 12 && r.ReadLine() is { } line; i++)
            {
                if (line.StartsWith("ShotMarker", StringComparison.OrdinalIgnoreCase)) return true;
                var cells = line.Split(',').Select(c => c.Trim()).ToList();
                if (cells.Contains("x mm", StringComparer.OrdinalIgnoreCase) && cells.Contains("y mm", StringComparer.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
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
        if (device == ImportDevice.ShotMarker) return ReadShotMarker(doc, files);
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

    /// <summary>A ShotMarker export (.csv shot log or .tar backup), as GMP's ShotMarker import adds it with its strings
    /// ticked as they start (<c>ShotMarkerTabs.ImportAsync</c>): the strings of no firing point or of the shooter's
    /// (<see cref="ShotMarkerImport.DefaultFiringPoint"/>, over every file), each one charge of its velocities
    /// (<see cref="ShotMarkerImport.Charge"/>) with the ladder's masses in order across the files, and a Shot group tab of
    /// its target drawn as GMP draws it. Ogive adds the charges to one Measured sheet, as for every other device.</summary>
    static ImportPlan ReadShotMarker(LoadDocument doc, IReadOnlyList<string> files)
    {
        var perFile = new List<(string Name, IReadOnlyList<SmString> Strings, string? Error)>();
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            var log = new List<string>();
            try { perFile.Add((name, ShotMarkerImport.Read(file, log), log.Count > 0 ? log[^1] : null)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            { Trouble.Log("import", e); perFile.Add((name, [], Trouble.Reason(e))); }
        }
        string? mine = ShotMarkerImport.DefaultFiringPoint([.. perFile.SelectMany(f => f.Strings)]);
        double bulletMm = doc.GetNumber("projectile", "Dbul");
        var charges = new List<XElement>();
        var groups = new List<XElement>();
        var outcomes = new List<ImportFile>();
        foreach (var (name, strings, error) in perFile)
        {
            if (strings.Count == 0)
            {
                outcomes.Add(error != null ? new(name, 0, 0, Loc.F("Import.Failed", name, error), false, true) : new(name, 0, 0, Loc.F("Import.NothingFound", name)));
                continue;
            }
            int before = charges.Count;
            foreach (var s in strings.Where(s => ShotMarkerImport.Ticked(s, mine)))
            {
                if (ShotMarkerImport.Charge(s) is { } charge) charges.Add(charge);
                if (ShotGroup(s, bulletMm) is { } tab) groups.Add(tab);
            }
            var read = charges.Skip(before).ToList();
            outcomes.Add(new(name, read.Count, read.Sum(c => c.Elements().Count(e => e.Name.LocalName == "shot")),
                read.Count == 0 ? Loc.F("Import.NothingFound", name) : null));
        }
        // the ladder's masses, in the order of the strings, as GMP's ShotMarker import gives them
        ImportMass.Apply(charges, ImportMass.Masses(doc.Snapshot()));
        return new(ImportDevice.ShotMarker, outcomes, charges, Rows(charges)) { Groups = groups };
    }

    /// <summary>A string's Shot group tab as GMP's ShotMarker import makes it, or null when no hit but a sighter has a
    /// position or the target cannot be drawn (the velocities still come in).</summary>
    static XElement? ShotGroup(SmString s, double bulletMm)
    {
        if (!s.Shots.Any(sh => sh.IsImported)) return null;
        try
        {
            var face = ShotMarkerImport.Face(s);
            return ShotMarkerImport.ShotGroupTab(s, face, Grt.App.Services.ShotMarkerRenderer.Render(s, face, RenderOptions.ForGrt),
                double.IsFinite(bulletMm) ? bulletMm : 0);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("import-shotmarker", e); return null; }
    }

    /// <summary>The devices whose series get no ladder mass per file (GMP's list at <c>MeasurementTabViewModel.cs:1078</c>,
    /// pinned against GMP's source by the tests): LabRadar and the traces.</summary>
    public static bool KeepsOwnMasses(ImportDevice device) =>
        device is ImportDevice.LabradarFile or ImportDevice.LabradarFolder or ImportDevice.PressureTrace or ImportDevice.GRTrace;

    /// <summary>The plan's charges as GMP's reader of a measurement tab sees them (the same parse the sheet uses once added).</summary>
    public static IReadOnlyList<ImportCharge> Rows(IReadOnlyList<XElement> charges)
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
    public static bool AddTo(LoadDocument doc, long sheetId, ImportPlan plan)
    {
        if (!plan.CanAdd || doc.Locked) return false;
        using (doc.UndoStep())
        {
            if (!Measurements.Edit(doc, sheetId, t => MeasurementEdit.AppendCharges(t, plan.Charges))) return false;
            AddGroups(doc, plan);
            return true;
        }
    }

    /// <summary>Adds them as a new sheet (GMP's AddImportTabAsync): one undo step; its ID, or 0 with nothing to add or a locked load.</summary>
    public static long AddAsNewSheet(LoadDocument doc, ImportPlan plan, string title)
    {
        if (!plan.CanAdd || doc.Locked) return 0;
        using (doc.UndoStep())
        {
            long id = doc.AddAppendixTab(MeasurementEdit.SetTitle(MeasurementEdit.AppendCharges(MeasurementEdit.NewTab(), plan.Charges), title));
            AddGroups(doc, plan);
            return id;
        }
    }

    /// <summary>ShotMarker's Shot group tabs, after the charges (in the caller's undo step).</summary>
    static void AddGroups(LoadDocument doc, ImportPlan plan)
    {
        foreach (var g in plan.Groups) doc.AddAppendixTab(new XElement(g));
    }
}
