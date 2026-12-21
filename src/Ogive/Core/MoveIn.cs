using Grt.Core;

namespace Ogive.Core;

/// <summary>What kind of setup was found.</summary>
public enum MoveInKind
{
    /// <summary>GMP's user folder on this computer (GRTMultiPlatform).</summary>
    Gmp,
    /// <summary>An older GMP's user folder (GRTNextGen), before GMP renamed it.</summary>
    OldGmp,
    /// <summary>A portable GMP: its folder, with UserData (and Loads) beside the app.</summary>
    PortableGmp,
    /// <summary>Gordon's Reloading Tool's own folder: its user tables and its cfg.</summary>
    Gordons,
}

/// <summary>A place to look, and what it is taken for. <see cref="MoveInKind.Gmp"/> with a folder the user picked is
/// looked at more closely (<see cref="MoveIn.Classify"/>).</summary>
public sealed record MoveInPlace(string Folder, MoveInKind Kind);

/// <summary>One line of the report: its text (made again when the language changes) and a tag the tests read.</summary>
public sealed record MoveInNote(string Tag, Func<string> Say)
{
    public string Text => Say();
}

/// <summary>The settings found, each null when the setup has none or it could not be used. The model an older GMP was
/// left in is not one of them (every start is Gordon's model).</summary>
public sealed record MoveInSettings(bool? Imperial = null, string? Language = null,
    double? HeatLoss = null, bool? Covolume = null, double? ChronoDistanceM = null, bool? HalfNodes = null)
{
    public bool Any => Imperial != null || Language != null || HeatLoss != null || Covolume != null
        || ChronoDistanceM != null || HalfNodes != null;
}

/// <summary>A setup found: where it is, what it holds, and what was skipped and why.</summary>
public sealed class MoveInSetup
{
    public required MoveInKind Kind { get; init; }
    /// <summary>The folder the user knows: the portable GMP's folder, else the user folder.</summary>
    public required string Folder { get; init; }
    /// <summary>The folder of the user tables.</summary>
    public required string UserData { get; init; }
    /// <summary>The loads folder, or null when none is known.</summary>
    public string? Loads { get; init; }
    /// <summary>Entries per table that could be read.</summary>
    public IReadOnlyDictionary<string, int> Entries { get; init; } = new Dictionary<string, int>();
    public int EntryCount => Entries.Values.Sum();
    /// <summary>Tables whose file could not be read: skipped (the report says why).</summary>
    public IReadOnlyList<string> DamagedTables { get; init; } = [];
    public int Powders { get; init; }
    /// <summary>Load files found in the loads folder (up to <see cref="MoveIn.MaxLoads"/>).</summary>
    public int LoadCount { get; init; }
    /// <summary>Loads that GMP could not open, by path: never copied.</summary>
    public IReadOnlyList<string> BadLoads { get; init; } = [];
    /// <summary>More load files than <see cref="MoveIn.MaxLoads"/>: the loads are not copied.</summary>
    public bool TooManyLoads { get; init; }
    public MoveInSettings Settings { get; init; } = new();
    public IReadOnlyList<MoveInNote> Found { get; init; } = [];
    public IReadOnlyList<MoveInNote> Skipped { get; init; } = [];
    /// <summary>The scan's own copy of the files it read (tables, BNP1 powders, session): readers run on it, never on
    /// the originals, so a reader that keeps a ".bad" copy beside a damaged file writes in the copy only.</summary>
    internal string? Snapshot { get; init; }

    /// <summary>Only a GMP setup with table files is used where it is: Gordon's Reloading Tool's files are only
    /// ever copied, as GMP does when it seeds from them.</summary>
    public bool CanUseInPlace => Kind != MoveInKind.Gordons && UserFolders.HasTables(UserData);

    public bool HasAnything => EntryCount > 0 || Powders > 0 || LoadCount > 0 || Settings.Any;
}

/// <summary>What to bring.</summary>
public sealed record MoveInChoice(bool Entries = true, bool Powders = true, bool Loads = true, bool Settings = true);

/// <summary>What a copy did: counts, the user folder it made (null when no table was written), what failed and
/// what was left (with the reason).</summary>
public sealed record MoveInResult(int Entries, int Powders, int Loads, string? UserFolder, IReadOnlyList<string> Failed,
    IReadOnlyList<MoveInNote> Left);

/// <summary>Moving in from GMP or Gordon's Reloading Tool. Finds a setup (user entries, the
/// loads folder, settings, units, language, BNP1 powders) with GMP's own readers (<see cref="UserDb"/>,
/// <see cref="Bnp1PowderStore.ReadSaved"/>, <see cref="LastOpen.Read"/>, <see cref="GrtLoadFile.Open"/>,
/// <see cref="UnitSet.Parse"/>), and copies it with GMP's own <see cref="BringBack"/>. The originals are only read:
/// every reader runs on a scratch copy of the files it reads, and a copy writes only in Ogive's own folders. Nothing
/// here touches the screen.</summary>
public static class MoveIn
{
    /// <summary>Load files counted in one loads folder at most; past this, they are counted no further and not copied.</summary>
    public const int MaxLoads = 2000;

    /// <summary>Loads opened with GMP's reader to check them, at most.</summary>
    public const int MaxChecked = 300;

    /// <summary>Files looked at in a loads folder at most (a folder of the session could be the desktop).</summary>
    public const int MaxFilesSeen = 20000;

    const string Bnp1File = "bnp1-powders.json";
    /// <summary>GMP's copy of every User line beside it (its Bnp1PowderStore.CopyName): GMP's reader takes the lines from here
    /// when an older GMP, which keeps one entry per powder, saved the file last.</summary>
    internal const string Bnp1Copy = "bnp1-powders User lines.json";

    /// <summary>The places to look on this computer, GMP's first: GMP's user folder, an older GMP's, the portable GMPs
    /// near Ogive (GMP's own search rule) and Gordon's Reloading Tool's folder.</summary>
    public static IReadOnlyList<MoveInPlace> Places(string baseDir, string? home = null)
    {
        var list = new List<MoveInPlace>
        {
            new(UserDb.DefaultFolder(), MoveInKind.Gmp),
            new(UserDb.DefaultFolder(UserDb.OldAppName), MoveInKind.OldGmp),
        };
        foreach (var gmp in Database.GmpFoldersNear(Database.DataDir(baseDir), home)) list.Add(new(gmp, MoveInKind.PortableGmp));
        list.Add(new(UserDb.DefaultFolder("GordonsReloadingTool"), MoveInKind.Gordons));
        return list;
    }

    /// <summary>What a folder the user picked holds: a portable GMP (UserData in it), GMP's user folder (its session
    /// or BNP1 powders), Gordon's Reloading Tool's (its cfg, or table files in a folder of its name), or GMP's (table
    /// files); null for none of these.</summary>
    public static MoveInKind? Classify(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            if (UserDb.PortableFolderIn(folder) != null) return MoveInKind.PortableGmp;
            if (File.Exists(Path.Combine(folder, PortableStart.SessionFile)) || File.Exists(Path.Combine(folder, Bnp1File))) return MoveInKind.Gmp;
            if (File.Exists(Path.Combine(folder, GordonsCfg.FileName))) return MoveInKind.Gordons;
            if (UserFolders.HasTables(folder))
                return Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)).Contains("Gordons", StringComparison.OrdinalIgnoreCase)
                    ? MoveInKind.Gordons : MoveInKind.Gmp;
        }
        catch (Exception e) when (IsProblem(e)) { }
        return null;
    }

    /// <summary>Looks in every place and returns the setups that hold something, each folder once. Never throws.</summary>
    public static IReadOnlyList<MoveInSetup> Find(IEnumerable<MoveInPlace> places, string scratch, CancellationToken cancel = default)
    {
        var found = new List<MoveInSetup>();
        var seen = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var place in places)
        {
            cancel.ThrowIfCancellationRequested();
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place.Folder)); }
            catch (Exception e) when (IsProblem(e)) { continue; }
            if (!seen.Add(full)) continue;
            if (Scan(place with { Folder = full }, scratch, cancel) is { HasAnything: true } setup) found.Add(setup);
        }
        return found;
    }

    /// <summary>What one place holds, or null when it holds no setup. Reads only; never throws (but for cancel).</summary>
    public static MoveInSetup? Scan(MoveInPlace place, string scratch, CancellationToken cancel = default)
    {
        string folder = place.Folder;
        try { if (!Directory.Exists(folder)) return null; }
        catch (Exception e) when (IsProblem(e)) { return null; }
        var kind = place.Kind;
        string userData = folder;
        string? loads = null;
        if (kind == MoveInKind.PortableGmp)
        {
            if (UserDb.PortableFolderIn(folder) is not { } data) return null;
            userData = data;
            loads = Existing(Path.Combine(folder, PortableStart.LoadsFolder));
        }
        var found = new List<MoveInNote>();
        var skipped = new List<MoveInNote>();
        bool gordons = kind == MoveInKind.Gordons;

        // the scan's own copy of the files the readers read
        string snapshot = Path.Combine(scratch, "scan-" + Guid.NewGuid().ToString("N")[..12]);
        try { Directory.CreateDirectory(snapshot); }
        catch (Exception e) when (IsProblem(e)) { return null; }
        foreach (var name in UserDb.Tables.Select(t => t + ".xml").Append(Bnp1File).Append(Bnp1Copy).Append(PortableStart.SessionFile))
            CopyIn(Path.Combine(userData, name), Path.Combine(snapshot, name), skipped);

        // entries, with GMP's reader
        var copy = new UserDb(snapshot);
        var entries = new Dictionary<string, int>();
        var damaged = new List<string>();
        foreach (var table in UserDb.Tables)
        {
            if (!File.Exists(copy.PathOf(table))) continue;
            if (copy.Error(table) is { } why)
            {
                damaged.Add(table);
                SafeDelete(copy.PathOf(table));   // the scan's copy only: a copy brings the tables that read
                skipped.Add(new("table-damaged", () => Loc.F("MoveIn.Skip.Table", TableName(table), why)));
                continue;
            }
            entries[table] = copy.Entries(table).Count;
        }
        int entryCount = entries.Values.Sum();
        if (entryCount > 0)
            found.Add(new("entries", () => Loc.F("MoveIn.Found.Entries", entryCount,
                string.Join(", ", UserDb.Tables.Where(entries.ContainsKey).Select(t => Loc.F("Library.KindCount", TableName(t), entries[t]))))));

        // BNP1 powders, with GMP's read-only reader
        int powders = 0;
        if (gordons) skipped.Add(new("powders-none", () => Loc.T("MoveIn.Skip.PowdersGordons")));
        else
        {
            string file = Path.Combine(snapshot, Bnp1File);
            try { powders = Bnp1PowderStore.ReadLines(file).Count; }
            catch (Exception e) when (IsProblem(e)) { powders = 0; }
            if (powders > 0) found.Add(new("powders", () => Loc.F("MoveIn.Found.Powders", powders)));
            else if (File.Exists(file) && new FileInfo(file).Length > 2)
            {
                SafeDelete(file);
                skipped.Add(new("powders-damaged", () => Loc.T("MoveIn.Skip.Powders")));
            }
        }

        // settings: GMP's session (GMP's reader on the scan's copy), or Gordon's Reloading Tool's cfg (Ogive's reader)
        var settings = new MoveInSettings();
        if (gordons) settings = FromCfg(folder, found, skipped);
        else
        {
            string session = Path.Combine(snapshot, PortableStart.SessionFile);
            if (File.Exists(session))
            {
                var last = LastOpen.Read(session);
                if (ReferenceEquals(last, LastOpen.None)) skipped.Add(new("session-damaged", () => Loc.T("MoveIn.Skip.Session")));
                else
                {
                    settings = FromSession(last, found, skipped);
                    loads ??= LoadsOf(last);
                }
            }
        }

        // the loads folder: counted, and checked with GMP's own reader
        int loadCount = 0;
        bool tooMany = false;
        var bad = new List<string>();
        if (loads != null)
        {
            (loadCount, tooMany) = CountLoads(loads, bad, cancel);
            string where = loads;
            if (loadCount > 0)
                found.Add(new("loads", () => Loc.F(tooMany ? "MoveIn.Found.LoadsMany" : "MoveIn.Found.Loads", loadCount, where)));
            if (tooMany) skipped.Add(new("loads-many", () => Loc.F("MoveIn.Skip.LoadsMany", MaxLoads)));
            foreach (var path in bad.Take(5))
                skipped.Add(new("load-damaged", () => Loc.F("MoveIn.Skip.Load", Path.GetFileName(path))));
            if (bad.Count > 5) { int more = bad.Count - 5; skipped.Add(new("load-damaged", () => Loc.F("MoveIn.Skip.LoadsMore", more))); }
        }
        else if (gordons) skipped.Add(new("loads-unknown", () => Loc.T("MoveIn.Skip.LoadsGordons")));
        else if (entryCount > 0 || settings.Any) skipped.Add(new("loads-unknown", () => Loc.T("MoveIn.Skip.LoadsUnknown")));

        return new MoveInSetup
        {
            Kind = kind, Folder = folder, UserData = userData, Loads = loads, Entries = entries, DamagedTables = damaged,
            Powders = powders, LoadCount = loadCount, BadLoads = bad, TooManyLoads = tooMany, Settings = settings,
            Found = found, Skipped = skipped, Snapshot = snapshot,
        };
    }

    /// <summary>Copies what <paramref name="what"/> names into Ogive's own folders, with GMP's own
    /// <see cref="BringBack"/>: entries and BNP1 powders into a new user folder under <paramref name="targetRoot"/>
    /// (from the scan's copy, so a damaged table stays behind), loads into <paramref name="loadsTarget"/> (only new
    /// names: a load already there is never replaced). The originals are only read. Never throws for a file problem:
    /// what fails is listed.</summary>
    public static MoveInResult Copy(MoveInSetup setup, MoveInChoice what, string targetRoot, string loadsTarget)
    {
        var failed = new List<string>();
        var left = new List<MoveInNote>();
        int entries = 0, powders = 0, loads = 0;
        string? userFolder = null;
        string empty = Path.Combine(setup.Snapshot ?? EntryLink.TempRoot, "empty-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(empty);
            if ((what.Entries && setup.EntryCount > 0 || what.Powders && setup.Powders > 0) && setup.Snapshot != null)
            {
                string data = Path.Combine(targetRoot, UserDb.PortableFolderName);
                Directory.CreateDirectory(data);
                var user = new UserDb(data);
                var store = Bnp1PowderStore.Load(Path.Combine(data, Bnp1File));
                var plan = BringBack.Plan(new BringBackSource(setup.Snapshot, null), user, null, store);
                var chosen = plan.Where(i => i.Kind == BringBackKind.Entry && what.Entries || i.Kind == BringBackKind.Bnp1Powder && what.Powders).ToList();
                var r1 = BringBack.Apply(chosen.Where(i => i.Kind == BringBackKind.Entry), user, null);
                var r2 = BringBack.Apply(chosen.Where(i => i.Kind == BringBackKind.Bnp1Powder), user, store);
                (entries, powders) = (r1.Entries, r2.Entries);
                failed.AddRange(r1.Failed.Concat(r2.Failed));
                // BNP1 powders alone: an empty table file (GMP's writer) makes the folder a user database to choose
                if (!UserFolders.HasTables(data) && powders > 0) UserDb.WriteFile("caliber", [], user.PathOf("caliber"));
                if (UserFolders.HasTables(data)) userFolder = data;
            }
            if (what.Loads && setup.Loads != null && setup.LoadCount > 0)
            {
                if (setup.TooManyLoads) left.Add(new("loads-many", () => Loc.F("MoveIn.Skip.LoadsMany", MaxLoads)));
                else
                {
                    Directory.CreateDirectory(loadsTarget);
                    var plan = BringBack.Plan(new BringBackSource(empty, setup.Loads), new UserDb(empty), loadsTarget, null);
                    var badSet = new HashSet<string>(setup.BadLoads, StringComparer.Ordinal);
                    var take = new List<BringBackItem>();
                    int there = 0, other = 0;
                    foreach (var item in plan.Where(i => i.Kind == BringBackKind.Load))
                    {
                        if (!GrtLoadFile.IsLoadPath(item.Name)) { other++; continue; }
                        if (badSet.Contains(Path.Combine(setup.Loads, item.Name))) continue;
                        if (item.Change != BringBackChange.New) { there++; continue; }
                        take.Add(item);
                    }
                    var r = BringBack.Apply(take, new UserDb(empty), null);
                    loads = r.Files;
                    failed.AddRange(r.Failed);
                    if (there > 0) left.Add(new("loads-there", () => Loc.F("MoveIn.Left.LoadsThere", there)));
                    if (other > 0) left.Add(new("loads-other", () => Loc.F("MoveIn.Left.OtherFiles", other)));
                }
            }
        }
        catch (Exception e) when (IsProblem(e)) { failed.Add(e.Message); }
        finally { SafeDeleteFolder(empty); }
        return new(entries, powders, loads, userFolder, failed, left);
    }

    /// <summary>The folder to hand to "Choose database…" to use a setup where it is: a portable GMP's folder, else
    /// its user folder.</summary>
    public static string InPlaceFolder(MoveInSetup setup) => setup.Kind == MoveInKind.PortableGmp ? setup.Folder : setup.UserData;

    /// <summary>A new folder for a copy in Ogive's data folder, named with the day and time (never one that is there).</summary>
    public static string NewCopyFolder(string dataFolder, DateTime now)
    {
        string name = "Moved in " + now.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(dataFolder, name);
        for (int i = 2; Directory.Exists(path); i++) path = Path.Combine(dataFolder, $"{name} ({i})");
        return path;
    }

    /// <summary>The scan's copies, when the wizard closes.</summary>
    public static void Forget(IEnumerable<MoveInSetup> setups)
    {
        foreach (var s in setups) if (s.Snapshot != null) SafeDeleteFolder(s.Snapshot);
    }

    /// <summary>GMP's language code as Ogive's, or null when Ogive has no such language. GMP's codes are its locale
    /// files' (de, pt-br, es-419); a regional code Ogive lacks falls back to its language.</summary>
    public static string? LanguageOf(string? gmpCode)
    {
        if (string.IsNullOrWhiteSpace(gmpCode) || gmpCode.Length > 16) return null;
        string code = gmpCode.Trim().Replace('_', '-').ToLowerInvariant();
        if (Loc.Languages.Any(l => l.Code == code)) return code;
        if (code is "no" or "nn" or "nb-no") return "nb";
        int dash = code.IndexOf('-');
        if (dash > 0 && Loc.Languages.Any(l => l.Code == code[..dash])) return code[..dash];
        return null;
    }

    /// <summary>Ogive shows metric or imperial throughout: GMP's unit table counts as imperial when its velocity is
    /// in imperial's unit (ft/s).</summary>
    public static bool IsImperial(UnitSet units) => units[Quantity.Velocity] == UnitSet.Imperial[Quantity.Velocity];

    /// <summary>A table's name in the report: the library's kind names, and the gun table's own.</summary>
    static string TableName(string table) => table == "gun" ? Loc.T("MoveIn.Table.gun") : Loc.T("Kinds." + table);

    static bool Mixed(UnitSet units) => !units.Is(UnitSet.Metric) && !units.Is(UnitSet.Imperial);

    static MoveInSettings FromSession(LastOpen last, List<MoveInNote> found, List<MoveInNote> skipped)
    {
        bool? imperial = null;
        try
        {
            var units = last.UnitTable();
            imperial = IsImperial(units);
            bool imp = imperial.Value;
            found.Add(new("units", () => Loc.T(imp ? "MoveIn.Found.Imperial" : "MoveIn.Found.Metric")));
            if (Mixed(units)) skipped.Add(new("units-mixed", () => Loc.T(imp ? "MoveIn.Skip.MixedImperial" : "MoveIn.Skip.MixedMetric")));
        }
        catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException) { imperial = null; }
        string? language = null;
        if (last.GuiLanguage is { Length: > 0 } gui)
        {
            language = LanguageOf(gui);
            string shown = gui.Length > 16 ? gui[..16] : gui;
            if (language is { } code)
            {
                string name = Loc.Languages.First(l => l.Code == code).Name;
                found.Add(new("language", () => Loc.F("MoveIn.Found.Language", name)));
            }
            else skipped.Add(new("language-unknown", () => Loc.F("MoveIn.Skip.Language", shown)));
        }
        double? heat = null;
        if (last.Bnp1HeatLoss is { } h)
        {
            if (EngineModel.HeatLossSteps.Contains(h)) heat = h;
            else skipped.Add(new("heat-loss", () => Loc.T("MoveIn.Skip.HeatLoss")));
        }
        double? chrono = null;
        if (last.ObtChronoDistance is { } d)
        {
            if (double.IsFinite(d) && d > 0 && d <= Prefs.MaxChronoDistanceM) chrono = d;
            else skipped.Add(new("chrono", () => Loc.T("MoveIn.Skip.Chrono")));
        }
        var s = new MoveInSettings(imperial, language, heat, last.Bnp1Covolume, chrono, last.ObtHalfNodes);
        if (s.HeatLoss != null || s.Covolume != null || s.ChronoDistanceM != null || s.HalfNodes != null)
            found.Add(new("model", () => Loc.T("MoveIn.Found.ModelSettings")));
        return s;
    }

    static MoveInSettings FromCfg(string folder, List<MoveInNote> found, List<MoveInNote> skipped)
    {
        skipped.Add(new("language-gordons", () => Loc.T("MoveIn.Skip.LanguageGordons")));
        string path = Path.Combine(folder, GordonsCfg.FileName);
        GordonsCfg? cfg;
        try { cfg = GordonsCfg.Read(path); }
        catch (Exception e) when (IsProblem(e)) { cfg = null; }
        if (cfg == null)
        {
            if (File.Exists(path)) skipped.Add(new("cfg-damaged", () => Loc.T("MoveIn.Skip.Cfg")));
            return new();
        }
        if (cfg.Get("ValueUnits") is not { Length: > 0 } text) return new();
        var units = UnitSet.Parse(text);
        bool imperial = IsImperial(units);
        found.Add(new("units", () => Loc.T(imperial ? "MoveIn.Found.Imperial" : "MoveIn.Found.Metric")));
        if (Mixed(units)) skipped.Add(new("units-mixed", () => Loc.T(imperial ? "MoveIn.Skip.MixedImperial" : "MoveIn.Skip.MixedMetric")));
        return new(Imperial: imperial);
    }

    /// <summary>A GMP that is not portable keeps no loads folder: the folder that holds most of the loads in its session
    /// (open and recent files) stands for it.</summary>
    static string? LoadsOf(LastOpen last)
    {
        var paths = last.Paths.Concat(last.Recent ?? []).Concat(last.WindowList().SelectMany(w => w.Paths));
        var folders = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(p) || !GrtLoadFile.IsLoadPath(p) || !Path.IsPathRooted(p)) continue;
                if (Path.GetDirectoryName(Path.GetFullPath(p)) is { } dir) folders.Add(dir);
            }
            catch (Exception e) when (IsProblem(e)) { }
        }
        foreach (var g in folders.GroupBy(f => f).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            if (Existing(g.Key) is { } dir) return dir;
        return null;
    }

    static (int Count, bool TooMany) CountLoads(string folder, List<string> bad, CancellationToken cancel)
    {
        int count = 0, seen = 0, checkedN = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancel.ThrowIfCancellationRequested();
                if (++seen > MaxFilesSeen) return (count, true);
                if (!GrtLoadFile.IsLoadPath(file)) continue;
                if (++count > MaxLoads) return (MaxLoads, true);
                if (checkedN++ >= MaxChecked) continue;
                try { GrtLoadFile.Open(file); }
                catch (Exception e) when (IsProblem(e)) { bad.Add(file); }
            }
        }
        catch (Exception e) when (IsProblem(e)) { }
        return (count, false);
    }

    static void CopyIn(string from, string to, List<MoveInNote> skipped)
    {
        try
        {
            if (!File.Exists(from)) return;
            if (new FileInfo(from).Length > BoundedFile.MaxBytes)
            {
                string name = Path.GetFileName(from);
                skipped.Add(new("too-large", () => Loc.F("MoveIn.Skip.TooLarge", name)));
                return;
            }
            File.WriteAllBytes(to, BoundedFile.ReadAllBytes(from));
        }
        catch (Exception e) when (IsProblem(e))
        {
            string name = Path.GetFileName(from), why = e.Message;
            skipped.Add(new("unreadable", () => Loc.F("MoveIn.Skip.Unreadable", name, why)));
        }
    }

    static string? Existing(string folder)
    {
        try { return Directory.Exists(folder) ? folder : null; }
        catch (Exception e) when (IsProblem(e)) { return null; }
    }

    static void SafeDelete(string file)
    {
        try { File.Delete(file); } catch (Exception e) when (IsProblem(e)) { }
    }

    static void SafeDeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch (Exception e) when (IsProblem(e)) { }
    }

    static bool IsProblem(Exception e) => Trouble.IsFileProblem(e) || e is FileTooLargeException or ArgumentException
        or NotSupportedException or System.Text.Json.JsonException;
}
