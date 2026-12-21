using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Store;

/// <summary>A bundle as read: the load's bytes (exactly as they were in the file exported) and the side records that go
/// with it, each already through its kind's own tidy step.</summary>
public sealed class BundleContent
{
    public required byte[] Load { get; init; }
    /// <summary>The load file's own name (no folder), with a load extension.</summary>
    public required string FileName { get; init; }
    public string Made { get; init; } = "";
    public BrassFile Brass { get; init; } = new();
    public PlanFile Plans { get; init; } = new();
    public RangeDayFile Days { get; init; } = new();
    public StringDaysFile Strings { get; init; } = new();
    public SpreadsFile Spreads { get; init; } = new();
    public ExplorerFile Explorer { get; init; } = new();
    /// <summary>The load's Downrange inputs.</summary>
    public DownrangeFile Downrange { get; init; } = new();
    /// <summary>The rifle the load is shot in (with its barrels) and that use, and the rifles of the
    /// barrels the load's workups name.</summary>
    public RifleFile Rifles { get; init; } = new();
    /// <summary>The load's workups, with the range mode shots not yet landed in workups.json.</summary>
    public WorkupFile Workups { get; init; } = new();
    /// <summary>The bullet lots of the load's bullet (a lot names its bullet as the load had it,
    /// never a load), without the seating tools, which stay the user's own.</summary>
    public BulletFile Bullets { get; init; } = new();
    /// <summary>Which powder and primer lot each of the load's strings was shot with, and those lots.</summary>
    public LotsFile Lots { get; init; } = new();
    /// <summary>The load's box label texts, without the label size or the QR choice.</summary>
    public AmmoLabelFile Labels { get; init; } = new();

    /// <summary>The side files that were not whole when the bundle was gathered, and what it
    /// took from each instead (empty when every file read).</summary>
    public IReadOnlyList<BundleGap> Gaps { get; init; } = [];

    /// <summary>Range mode files that are on the disk but could not be read, so their shots are not
    /// in the bundle (the export says so, in the Workup guide's words).</summary>
    public int UnreadJournals { get; init; }

    /// <summary>The load's waits at the bench.</summary>
    public RangeWaitsFile Waits { get; init; } = new();
    /// <summary>The load's group statistics.</summary>
    public GroupStatsFile Groups { get; init; } = new();
    /// <summary>The handguns (bench-wide, added where their id is not there yet) and the load's own handgun record.</summary>
    public HandgunFile Handguns { get; init; } = new();
    /// <summary>The load's leading notes, with the castings they name and those castings' slugs.</summary>
    public CastFile Cast { get; init; } = new();
    /// <summary>The bench's equipment: bench-wide, added where a record's id is not there yet.</summary>
    public EquipmentFile Equipment { get; init; } = new();
    /// <summary>The hands-free range settings: one per computer, taken only where there are none yet.</summary>
    public RangeHandsFile? Hands { get; init; }
    /// <summary>The load's strings' times and typed conditions.</summary>
    public StringConditionsFile Conditions { get; init; } = new();
    /// <summary>The weather logs those strings' times fall in, within the slack the match takes: bench-wide,
    /// added where a log's id is not there yet.</summary>
    public WeatherLogFile Weather { get; init; } = new();
    /// <summary>The load's zero records, with the scopes they name and those scopes' tall-target tests: scopes and
    /// tests are added where their id is not there yet.</summary>
    public OpticsFile Optics { get; init; } = new();
    /// <summary>The bench's checklists (added where their id is not there yet) and the load's runs.</summary>
    public ChecklistFile Checklists { get; init; } = new();
    /// <summary>The case weights and logs of the brass lots the bundle carries.</summary>
    public CasesFile Cases { get; init; } = new();
    /// <summary>The bench's saved batch recipes, added where their name is not there yet.</summary>
    public BatchRecipesFile Recipes { get; init; } = new();
    /// <summary>The bench's suppressors (added where their id is not there yet) and the load's string and group tags.</summary>
    public SuppressorFile Suppressors { get; init; } = new();
    /// <summary>The ammo lots loaded with the load and the matches they were shot at, added by id.</summary>
    public MatchFile Matches { get; init; } = new();
    /// <summary>The load's strain-gauge traces, which a bundle left behind before.</summary>
    public PressureTraceFile Traces { get; init; } = new();

    static int EquipmentCount(EquipmentFile e) => e.Scales.Count + e.Throws.Count + e.Chronos.Count + e.Dies.Count + e.Upkeep.Count;

    /// <summary>How many side records came with the load.</summary>
    public int SideRecords => Brass.Lots.Count + Plans.Plans.Count + Days.Days.Count + Strings.Loads.Count + Spreads.Loads.Count + Explorer.Loads.Count
        + Waits.Loads.Count + Groups.Loads.Count + Handguns.Guns.Count + Handguns.Loads.Count + Cast.Loads.Count + Cast.Casts.Count + Cast.Slugs.Count
        + EquipmentCount(Equipment) + (Hands != null ? 1 : 0)
        + Conditions.Loads.Count + Weather.Logs.Count + Optics.Scopes.Count + Optics.Tests.Count + Optics.Zeros.Count
        + Checklists.Lists.Count + Checklists.Runs.Count + Cases.Lots.Count + Recipes.Recipes.Count
        + Suppressors.Cans.Count + Suppressors.Loads.Count + Matches.Lots.Count + Matches.Matches.Count
        + Downrange.Loads.Count + Rifles.Rifles.Count + Workups.Workups.Count + Bullets.Lots.Count + Lots.Lots.Count + Lots.Loads.Count
        + Labels.Loads.Count + Traces.Loads.Count;

    /// <summary>Equipment records there are.</summary>
    public static bool AnyEquipment(EquipmentFile e) => EquipmentCount(e) > 0;
}

/// <summary>A side file that was not whole when a bundle was gathered: its kind's name, how it
/// was (as <see cref="SideStore.Read{T}"/> would find it), and whether the bundle took its last good copy (.bak).</summary>
public sealed record BundleGap(string Kind, SideProblem Problem, bool FromBak);

/// <summary>What an import keeps from what was here instead of the bundle's, and what it drops to stay
/// within a file's caps. <see cref="Kept"/>: records already here (same id, or a recipe's name, or the hands-free settings)
/// whose content differs from the bundle's, kept as they are. <see cref="Dropped"/>: weather logs (here or the bundle's)
/// that the weather file's caps leave out after the merge, and the bundle's traces that do not fit in the traces file.</summary>
public readonly record struct BundleCounts(int Kept, int Dropped)
{
    /// <summary>Anything is kept or dropped: the import backs up first and says so.</summary>
    public bool Any => Kept > 0 || Dropped > 0;
}

/// <summary>Bundle's manifest: its schema, the load's file name, size and SHA-256, the parts it holds, and each side part's
/// size and SHA-256.</summary>
public sealed class BundleManifest
{
    public int Schema { get; set; } = Bundles.Schema;
    public string Made { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Bytes { get; set; }
    public List<string> Parts { get; set; } = [];
    /// <summary>Every side part's name, size and SHA-256: a side part is checked like the load.</summary>
    public List<BackupEntry> Files { get; set; } = [];
}

/// <summary>One file (<c>.ogivebundle</c>, a zip) that carries a load to another PC or a safe place: the load
/// file byte for byte (its notes, photos and chronograph data are inside it, as GMP keeps them), and the side records that
/// go with it, each in its own side file's shape: the brass lot it uses with that use, its range plans, its range days
/// (linked to it, to one of its plans, or named by its strings, spreads or downrange inputs), its strings' range days, its
/// spreads, its explorer settings and its downrange inputs, the rifle it is shot in and its workups (range mode shots not yet landed in workups.json go in with their
/// workup). The load's links in a bundle hold only its file name, never the folders it was in.
/// <para>Reading checks everything before anything is written: only the fixed entry names, each once, sizes bounded
/// whatever the zip says (no zip bomb), the load's SHA-256 as the manifest gives it, the load opening with GMP's own reader,
/// each side part a file of its kind with the size and SHA-256 the manifest gives, the manifest's list of parts the entries
/// there. An import never overwrites: the caller asks when the load file or records of a load at that path are there
/// (<see cref="Taken"/>), and records already there keep their own content (a brass lot of the same id is kept as it is; a
/// plan or day of the same id but other content comes in under a new id).</para></summary>
public static class Bundles
{
    public const int Schema = 1;
    public const string Extension = ".ogivebundle";
    public const long MaxBundleBytes = 256L << 20;
    public const int MaxEntries = 32;
    const string ManifestName = "manifest.json";
    static readonly string[] LoadNames = ["load.grtload", "load.gmpload"];
    static readonly string[] SideNames =
    [
        BrassLots.Name, RangePlans.Name, RangeDays.Name, StringDays.Name, Spreads.Name, Store.Explorer.Name, DownrangeStore.Name,
        Store.Rifles.Name, Store.Workups.Name, BulletLots.Name, LotsData.Name, AmmoLabels.Name,
        RangeHandsStore.Name, RangeWaitsStore.Name, GroupStatsStore.Name, Store.Equipment.Name, Store.Handguns.Name, CastLog.Name,
        StringConditions.Name, WeatherLogs.Name, OpticsStore.Name,
        // manual-loads.json stays out: the user's own manuals are private
        Store.Checklists.Name, BrassCases.Name, BatchRecipes.Name, Store.Suppressors.Name, MatchLog.Name,
        PressureTraces.Name,
    ];

    /// <summary>The side files a bundle may hold (tests).</summary>
    public static IReadOnlyList<string> Parts => SideNames;

    // ── export ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The side records of the load at <paramref name="loadPath"/> (its identity <paramref name="id"/>), with its links
    /// holding only its file name.</summary>
    public static BundleContent Gather(SideStore store, byte[] loadBytes, string loadPath, LoadIdentity id)
    {
        string full = Path.GetFullPath(loadPath);
        string fp = id.Fingerprint;
        bool Mine(LoadLink? l) => l != null && (BrassLots.PathComparer.Equals(l.Path, full)
            || (LoadLinks.FingerprintOf(l) == fp && !File.Exists(l.Path)));
        var bare = LoadLinks.Of(full, id);
        bare.Path = Path.GetFileName(full);
        LoadLink Bare() => new() { Path = bare.Path, Caliber = bare.Caliber, Bullet = bare.Bullet, Powder = bare.Powder, FileName = bare.FileName, Fingerprint = bare.Fingerprint };
        // Every kind is read as the sheets read it (a damaged or deleted file's last good copy,
        // what still reads of it), never renaming or writing anything; a file that was not whole is listed in Gaps
        var gaps = new List<BundleGap>();
        T Side<T>(SideKind<T> kind) where T : SideDoc, new()
        {
            var (data, problem, fromBak) = store.Peek(kind);
            if (problem != SideProblem.None) gaps.Add(new(kind.Name, problem, fromBak));
            return data;
        }

        var brassAll = Side(BrassLots.Kind);
        var brass = new BrassFile();
        foreach (var use in brassAll.Uses.Where(u => Mine(u.Load)))
            if (BrassLots.Find(brassAll, use.Lot) is { } lot)
            {
                if (!brass.Lots.Any(l => l.Id == lot.Id)) brass.Lots.Add(lot);
                brass.Uses.Add(new BrassUse { Lot = lot.Id, Load = Bare(), Extra = use.Extra });
            }

        var plansAll = Side(RangePlans.Kind);
        var plans = new PlanFile { Plans = plansAll.Plans.Where(p => Mine(p.Load)).ToList() };
        foreach (var p in plans.Plans) p.Load = Bare();
        var planIds = plans.Plans.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);

        var stringsAll = Side(StringDays.Kind);
        var strings = new StringDaysFile { Loads = stringsAll.Loads.Where(l => Mine(l.Load)).ToList() };
        foreach (var l in strings.Loads) l.Load = Bare();

        var spreadsAll = Side(Spreads.Kind);
        var spreads = new SpreadsFile { Loads = spreadsAll.Loads.Where(l => Mine(l.Load)).ToList() };
        foreach (var l in spreads.Loads) l.Load = Bare();

        var explorerAll = Side(Store.Explorer.Kind);
        var explorer = new ExplorerFile { Loads = explorerAll.Loads.Where(l => Mine(l.Load)).ToList() };
        foreach (var l in explorer.Loads) l.Load = Bare();

        var downrangeAll = Side(DownrangeStore.Kind);
        var downrange = new DownrangeFile { Loads = downrangeAll.Loads.Where(l => Mine(l.Load)).ToList() };
        foreach (var l in downrange.Loads) l.Load = Bare();

        // The load's workups, with range mode's shots not landed yet (a journal is landed only when
        // the Workup guide opens): they are landed in this copy alone, so the bundle holds what the guide will show
        var riflesAll = Side(Store.Rifles.Kind);
        var workupsAll = Side(Store.Workups.Kind);
        string today = EntryDates.Stored(DateTime.Today);
        var pendingJournals = RangeJournal.Pending(store, out var unread);
        foreach (var j in pendingJournals)
            if (Store.Workups.Find(workupsAll, j.Workup) is { } jw ? Mine(jw.Load) : Mine(j.Load))
                RangeJournal.Land(workupsAll, j, today);
        var workups = new WorkupFile { Workups = workupsAll.Workups.Where(w => Mine(w.Load)).ToList() };
        var barrelIds = new HashSet<string>(StringComparer.Ordinal);
        var rifles = new RifleFile();
        if (riflesAll.Uses.FirstOrDefault(u => Mine(u.Load)) is { } ruse && Store.Rifles.FindBarrel(riflesAll, ruse.Barrel) != null)
        {
            barrelIds.Add(ruse.Barrel);
            rifles.Uses.Add(new BarrelUse { Barrel = ruse.Barrel, Load = Bare(), Extra = ruse.Extra });
        }
        foreach (var w in workups.Workups)
        {
            w.Load = Bare();
            if (!planIds.Contains(w.Plan)) w.Plan = "";
            if (Store.Rifles.FindBarrel(riflesAll, w.Barrel) != null) barrelIds.Add(w.Barrel);
            else w.Barrel = "";
        }
        rifles.Rifles = riflesAll.Rifles.Where(r => r.Barrels.Any(b => barrelIds.Contains(b.Id))).ToList();

        var dayIds = strings.Loads.SelectMany(l => l.Strings).Select(s => s.Day).Concat(spreads.Loads.Select(s => s.Day))
            .Concat(downrange.Loads.Select(l => l.Day)).Concat(workups.Workups.SelectMany(w => w.Strings).Select(s => s.Day))
            .Where(d => d.Length > 0).ToHashSet(StringComparer.Ordinal);
        var daysAll = Side(RangeDays.Kind);
        var days = new RangeDayFile { Days = daysAll.Days.Where(d => Mine(d.Load) || planIds.Contains(d.Plan) || dayIds.Contains(d.Id)).ToList() };
        foreach (var d in days.Days)
        {
            if (d.Load != null) d.Load = Mine(d.Load) ? Bare() : null;   // a day linked to another load keeps no path of it
            if (!planIds.Contains(d.Plan)) d.Plan = "";
        }

        // The bullet lots of the load's bullet (a lot names the bullet, not a load), the powder and primer
        // lots its strings were shot with, and its box label texts; the seating tools, label size and QR choice stay home
        var bulletsAll = Side(BulletLots.Kind);
        string bulletName = bare.Bullet.Trim();
        var bullets = new BulletFile
        {
            Lots = bulletName.Length == 0 ? [] : bulletsAll.Lots.Where(l => string.Equals(l.Bullet.Trim(), bulletName, StringComparison.OrdinalIgnoreCase)).ToList(),
        };
        var lotsAll = Side(LotsData.Kind);
        var lots = new LotsFile { Loads = lotsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in lots.Loads) l.Load = Bare();
        var lotIds = lots.Loads.SelectMany(l => l.Strings).SelectMany(s => new[] { s.Powder, s.Primer }).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        lots.Lots = lotsAll.Lots.Where(l => lotIds.Contains(l.Id)).ToList();
        // A lot travels with this load's checks only (no other load's name, offset or note) and without
        // its stock item, an id that means nothing on another machine (the lots are a fresh read, so this changes no file)
        var own = Bare();
        foreach (var l in lots.Lots)
        {
            l.Checks = l.Checks.Where(c => LotsData.SameLoad(c, own)).ToList();
            l.Stock = "";
        }
        var labelsAll = Side(AmmoLabels.Kind);
        var labels = new AmmoLabelFile { Loads = labelsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in labels.Loads) l.Load = Bare();

        // The load's waits, groups, handgun record and leading notes; the guns and equipment of the
        // bench; the computer's hands-free settings when there are any
        var waitsAll = Side(RangeWaitsStore.Kind);
        var waits = new RangeWaitsFile { Loads = waitsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in waits.Loads) l.Load = Bare();

        var groupsAll = Side(GroupStatsStore.Kind);
        var groups = new GroupStatsFile { Loads = groupsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in groups.Loads) l.Load = Bare();

        var gunsAll = Side(Store.Handguns.Kind);
        var guns = new HandgunFile { Guns = gunsAll.Guns, Loads = gunsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in guns.Loads) l.Load = Bare();

        var castAll = Side(CastLog.Kind);
        var castLoads = castAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList();
        foreach (var l in castLoads) l.Load = Bare();
        var castIds = castLoads.SelectMany(l => l.Notes).Select(n => n.Cast).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        var casts = castAll.Casts.Where(x => castIds.Contains(x.Id)).ToList();
        var slugIds = casts.Select(x => x.Slug).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        var cast = new CastFile { Loads = castLoads, Casts = casts, Slugs = castAll.Slugs.Where(x => slugIds.Contains(x.Id)).ToList() };

        var equipment = Side(Store.Equipment.Kind);
        var hands = File.Exists(store.PathOf(RangeHandsStore.Name)) ? Side(RangeHandsStore.Kind) : null;

        // The load's strings' conditions and the weather logs their times fall in (within the match's
        // slack); the load's zeros with the scopes they name and those scopes' tall-target tests
        var conditionsAll = Side(StringConditions.Kind);
        var conditions = new StringConditionsFile { Loads = conditionsAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in conditions.Loads) l.Load = Bare();
        var windows = conditions.Loads.SelectMany(l => l.Strings).Select(RangeConditions.Window).Where(w => w != null).Select(w => w!.Value).ToList();
        var slack = RangeConditions.MatchSlack;
        var weatherAll = windows.Count == 0 ? new WeatherLogFile()
            : Side(WeatherLogs.Kind);
        var weather = new WeatherLogFile
        {
            Logs = weatherAll.Logs.Where(l => WeatherLogs.SpanOf(l) is { } span && windows.Any(w => span.From <= w.To + slack && span.To >= w.From - slack)).ToList(),
        };

        var opticsAll = Side(OpticsStore.Kind);
        var zeros = opticsAll.Zeros.Where(z => Mine(z.Load)).ToList();
        foreach (var z in zeros) z.Load = Bare();
        var scopeIds = zeros.Select(z => z.Scope).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        var optics = new OpticsFile
        {
            Scopes = opticsAll.Scopes.Where(x => scopeIds.Contains(x.Id)).ToList(),
            Tests = opticsAll.Tests.Where(x => scopeIds.Contains(x.Scope)).ToList(),
            Zeros = zeros,
        };
        // The bench's checklists, recipes and suppressors; the load's checklist runs and suppressor tags;
        // the case records of the brass lots carried; the ammo lots of the load and the matches they were shot at
        var listsAll = Side(Store.Checklists.Kind);
        var lists = new ChecklistFile { Lists = listsAll.Lists, Runs = listsAll.Runs.Where(r => Mine(r.Load)).ToList() };
        foreach (var r in lists.Runs) r.Load = Bare();

        var brassIds = brass.Lots.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var casesAll = Side(BrassCases.Kind);
        var cases = new CasesFile { Lots = casesAll.Lots.Where(l => brassIds.Contains(l.Lot)).ToList() };

        var recipes = Side(BatchRecipes.Kind);

        var cansAll = Side(Store.Suppressors.Kind);
        var cans = new SuppressorFile { Cans = cansAll.Cans, Loads = cansAll.Loads.Where(l => Mine(l.Load)).Take(1).ToList() };
        foreach (var l in cans.Loads) l.Load = Bare();

        var matchAll = Side(MatchLog.Kind);
        var ammo = matchAll.Lots.Where(l => Mine(l.Load)).ToList();
        foreach (var l in ammo) l.Load = Bare();
        var ammoIds = ammo.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var matches = new MatchFile { Lots = ammo, Matches = matchAll.Matches.Where(m => ammoIds.Contains(m.AmmoLot)).ToList() };

        // The load's traces
        var tracesAll = Side(PressureTraces.Kind);
        var traces = new PressureTraceFile { Loads = tracesAll.Loads.Where(l => Mine(l.Load) && l.Traces.Count > 0).Take(1).ToList() };
        foreach (var l in traces.Loads) l.Load = Bare();

        return new BundleContent
        {
            Load = loadBytes, FileName = Path.GetFileName(full), Brass = brass, Plans = plans, Days = days,
            Strings = strings, Spreads = spreads, Explorer = explorer, Downrange = downrange, Rifles = rifles, Workups = workups,
            Bullets = bullets, Lots = lots, Labels = labels,
            Waits = waits, Groups = groups, Handguns = guns, Cast = cast, Equipment = equipment, Hands = hands,
            Conditions = conditions, Weather = weather, Optics = optics,
            Checklists = lists, Cases = cases, Recipes = recipes, Suppressors = cans, Matches = matches, Traces = traces,
            Gaps = gaps.OrderBy(g => Array.IndexOf(SideNames, g.Kind)).ToList(), UnreadJournals = unread.Count,
        };
    }

    /// <summary>Writes the bundle atomically (GMP's <see cref="AtomicFile"/>). The load's entry is its bytes as they are.
    /// With a <paramref name="password"/> the whole file is locked with it (<see cref="Privacy.LockedFile"/>).</summary>
    public static void Write(BundleContent c, string path, DateTime? now = null, string? password = null)
    {
        string ext = GrtLoadFile.IsLoadPath(c.FileName) ? Path.GetExtension(c.FileName).ToLowerInvariant() : GrtLoadFile.Extension;
        string loadEntry = "load" + (ext == ".gmpload" ? ".gmpload" : ".grtload");
        var parts = new List<(string Name, byte[] Bytes)>();
        void Side<T>(SideKind<T> kind, T data, bool any) where T : SideDoc, new()
        {
            if (!any) return;
            data.Schema = Math.Max(data.Schema, kind.Schema);
            parts.Add((kind.Name + ".json", JsonSerializer.SerializeToUtf8Bytes(data, SideStore.Json)));
        }
        Side(BrassLots.Kind, c.Brass, c.Brass.Lots.Count > 0);
        Side(RangePlans.Kind, c.Plans, c.Plans.Plans.Count > 0);
        Side(RangeDays.Kind, c.Days, c.Days.Days.Count > 0);
        Side(StringDays.Kind, c.Strings, c.Strings.Loads.Count > 0);
        Side(Spreads.Kind, c.Spreads, c.Spreads.Loads.Count > 0);
        Side(Store.Explorer.Kind, c.Explorer, c.Explorer.Loads.Count > 0);
        Side(DownrangeStore.Kind, c.Downrange, c.Downrange.Loads.Count > 0);
        Side(Store.Rifles.Kind, c.Rifles, c.Rifles.Rifles.Count > 0);
        Side(Store.Workups.Kind, c.Workups, c.Workups.Workups.Count > 0);
        Side(BulletLots.Kind, c.Bullets, c.Bullets.Lots.Count > 0);
        Side(LotsData.Kind, c.Lots, c.Lots.Loads.Count > 0 || c.Lots.Lots.Count > 0);
        Side(AmmoLabels.Kind, c.Labels, c.Labels.Loads.Count > 0);
        Side(RangeWaitsStore.Kind, c.Waits, c.Waits.Loads.Count > 0);
        Side(GroupStatsStore.Kind, c.Groups, c.Groups.Loads.Count > 0);
        Side(Store.Handguns.Kind, c.Handguns, c.Handguns.Guns.Count > 0 || c.Handguns.Loads.Count > 0);
        Side(CastLog.Kind, c.Cast, c.Cast.Loads.Count > 0 || c.Cast.Casts.Count > 0 || c.Cast.Slugs.Count > 0);
        Side(Store.Equipment.Kind, c.Equipment, BundleContent.AnyEquipment(c.Equipment));
        if (c.Hands != null) Side(RangeHandsStore.Kind, c.Hands, true);
        Side(StringConditions.Kind, c.Conditions, c.Conditions.Loads.Count > 0);
        Side(WeatherLogs.Kind, c.Weather, c.Weather.Logs.Count > 0);
        Side(OpticsStore.Kind, c.Optics, c.Optics.Scopes.Count > 0 || c.Optics.Tests.Count > 0 || c.Optics.Zeros.Count > 0);
        Side(Store.Checklists.Kind, c.Checklists, c.Checklists.Lists.Count > 0 || c.Checklists.Runs.Count > 0);
        Side(BrassCases.Kind, c.Cases, c.Cases.Lots.Count > 0);
        Side(BatchRecipes.Kind, c.Recipes, c.Recipes.Recipes.Count > 0);
        Side(Store.Suppressors.Kind, c.Suppressors, c.Suppressors.Cans.Count > 0 || c.Suppressors.Loads.Count > 0);
        Side(MatchLog.Kind, c.Matches, c.Matches.Lots.Count > 0 || c.Matches.Matches.Count > 0);
        Side(PressureTraces.Kind, c.Traces, c.Traces.Loads.Any(l => l.Traces.Count > 0));
        var manifest = new BundleManifest
        {
            Made = (now ?? DateTime.Now).ToString("o", CultureInfo.InvariantCulture), FileName = c.FileName,
            Sha256 = LoadHistory.HashOf(c.Load), Bytes = c.Load.LongLength, Parts = [loadEntry, .. parts.Select(p => p.Name)],
            Files = parts.Select(p => new BackupEntry { Name = p.Name, Sha256 = LoadHistory.HashOf(p.Bytes), Bytes = p.Bytes.LongLength }).ToList(),
        };
        void Zip(Stream s)
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Create, leaveOpen: true);
            Backups.Add(zip, ManifestName, JsonSerializer.SerializeToUtf8Bytes(manifest, SideStore.Json));
            Backups.Add(zip, loadEntry, c.Load);
            foreach (var (name, bytes) in parts) Backups.Add(zip, name, bytes);
        }
        if (password == null) { AtomicFile.Write(path, Zip); return; }
        using var plain = new MemoryStream();
        Zip(plain);
        AtomicFile.WriteAllBytes(path, Privacy.LockedFile.Lock(plain.ToArray(), password));
    }

    // ── import ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Reads and checks a bundle; null when any check fails (<paramref name="problem"/> is then the reason key).
    /// Nothing is written here. <paramref name="scratch"/> is the folder the load is opened in for its check (removed at
    /// once).</summary>
    public static BundleContent? Read(string path, string scratch, out string problem) => Read(path, scratch, out problem, null);

    /// <summary><see cref="Read(string, string, out string)"/> for a bundle that may be locked: a locked one read
    /// with no password gives <see cref="Privacy.LockedFile.Needed"/>, a wrong password or a changed file
    /// <see cref="Privacy.LockedFile.WrongOrDamaged"/>.</summary>
    public static BundleContent? Read(string path, string scratch, out string problem, string? password)
    {
        problem = "YourData.Bundle.Damaged";
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) { problem = "YourData.Bundle.Missing"; return null; }
            if (info.Length > MaxBundleBytes) { problem = "YourData.Bundle.TooLarge"; return null; }
            byte[] all = BoundedFile.ReadAllBytes(path, MaxBundleBytes);
            if (!Privacy.LockedFile.Open(ref all, password, out problem)) return null;
            problem = "YourData.Bundle.Damaged";
            if (Backups.TooManyEntries(all, MaxEntries)) return null;   // Before the zip reader lists them all
            using var zip = new ZipArchive(new MemoryStream(all), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries) return null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            byte[]? manifestBytes = null, load = null;
            string loadName = "";
            var sides = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var e in zip.Entries)
            {
                string name = e.FullName;
                if (!seen.Add(name)) return null;
                if (name == ManifestName) manifestBytes = Backups.ReadEntry(e, 1 << 20) ?? throw new InvalidDataException();
                else if (LoadNames.Contains(name))
                {
                    load = load == null ? Backups.ReadEntry(e, LoadHistory.MaxLoadBytes) ?? throw new InvalidDataException() : throw new InvalidDataException();
                    loadName = name;
                }
                else if (name.EndsWith(".json", StringComparison.Ordinal) && SideNames.Contains(name[..^5]))
                {
                    if (e.Length > SideStore.MaxBytes) { problem = "YourData.Bundle.TooLarge"; return null; }   // Too big, not damaged
                    sides[name[..^5]] = Backups.ReadEntry(e, SideStore.MaxBytes) ?? throw new InvalidDataException();
                }
                else return null;   // nothing but the fixed names
            }
            if (manifestBytes == null || load == null) return null;
            var manifest = JsonSerializer.Deserialize<BundleManifest>(manifestBytes, SideStore.Json);
            if (manifest == null || manifest.Schema < 1) return null;
            if (manifest.Schema > Schema) { problem = "YourData.Bundle.Newer"; return null; }
            if (manifest.Bytes != load.LongLength || !string.Equals(manifest.Sha256, LoadHistory.HashOf(load), StringComparison.Ordinal)) return null;
            // The parts listed are the parts there, and each side part is the one the manifest hashed
            var listed = (manifest.Parts ?? []).ToHashSet(StringComparer.Ordinal);
            if (listed.Count != (manifest.Parts ?? []).Count || !listed.SetEquals(sides.Keys.Select(k => k + ".json").Append(loadName))) return null;
            foreach (var (side, bytes) in sides)
            {
                var entry = (manifest.Files ?? []).FirstOrDefault(f => f?.Name == side + ".json");
                if (entry == null || entry.Bytes != bytes.LongLength || !string.Equals(entry.Sha256, LoadHistory.HashOf(bytes), StringComparison.Ordinal)) return null;
            }
            if (LoadHistory.OpenBytes(scratch, load) == null) { problem = "YourData.Bundle.NotALoad"; return null; }
            return new BundleContent
            {
                Load = load, FileName = SafeName(manifest.FileName), Made = manifest.Made ?? "",
                Brass = Part(sides, BrassLots.Kind) ?? new(), Plans = Part(sides, RangePlans.Kind) ?? new(),
                Days = Part(sides, RangeDays.Kind) ?? new(), Strings = Part(sides, StringDays.Kind) ?? new(),
                Spreads = Part(sides, Spreads.Kind) ?? new(), Explorer = Part(sides, Store.Explorer.Kind) ?? new(),
                Downrange = Part(sides, DownrangeStore.Kind) ?? new(),
                Rifles = Part(sides, Store.Rifles.Kind) ?? new(), Workups = Part(sides, Store.Workups.Kind) ?? new(),
                Bullets = Part(sides, BulletLots.Kind) ?? new(), Lots = Part(sides, LotsData.Kind) ?? new(),
                Labels = Part(sides, AmmoLabels.Kind) ?? new(),
                Waits = Part(sides, RangeWaitsStore.Kind) ?? new(), Groups = Part(sides, GroupStatsStore.Kind) ?? new(),
                Handguns = Part(sides, Store.Handguns.Kind) ?? new(), Cast = Part(sides, CastLog.Kind) ?? new(),
                Equipment = Part(sides, Store.Equipment.Kind) ?? new(), Hands = Part(sides, RangeHandsStore.Kind),
                Conditions = Part(sides, StringConditions.Kind) ?? new(), Weather = Part(sides, WeatherLogs.Kind) ?? new(),
                Optics = Part(sides, OpticsStore.Kind) ?? new(),
                Checklists = Part(sides, Store.Checklists.Kind) ?? new(), Cases = Part(sides, BrassCases.Kind) ?? new(),
                Recipes = Part(sides, BatchRecipes.Kind) ?? new(), Suppressors = Part(sides, Store.Suppressors.Kind) ?? new(),
                Matches = Part(sides, MatchLog.Kind) ?? new(), Traces = Part(sides, PressureTraces.Kind) ?? new(),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or NotSupportedException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>A side part through its kind's shape and tidy step; a part that does not read fails the whole bundle.</summary>
    static T? Part<T>(Dictionary<string, byte[]> sides, SideKind<T> kind) where T : SideDoc, new()
    {
        if (!sides.TryGetValue(kind.Name, out var bytes)) return null;
        var data = JsonSerializer.Deserialize<T>(bytes, SideStore.Json) ?? throw new InvalidDataException();
        kind.Tidy(data);
        return data;
    }

    /// <summary>The name the load is imported under: the manifest's, without any folder or character a file name cannot
    /// hold (nor an invisible format character, such as a right-to-left mark), with a load extension, at most
    /// <see cref="MaxNameBytes"/> bytes as UTF-8, never a name Windows keeps for a device (CON, NUL …: "_" is added);
    /// "Load.grtload" when nothing is left.</summary>
    public static string SafeName(string? name)
    {
        string s = (name ?? "").Replace('\\', '/');
        s = s[(s.LastIndexOf('/') + 1)..];
        var bad = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*']).ToHashSet();
        s = new string(s.Where(ch => !bad.Contains(ch) && !char.IsControl(ch) && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format).ToArray())
            .Trim().TrimEnd('.', ' ');
        string ext = GrtLoadFile.IsLoadPath(s) ? Path.GetExtension(s) : GrtLoadFile.Extension;
        string stem = GrtLoadFile.IsLoadPath(s) ? s[..^ext.Length].Trim() : s;
        if (stem.Length > 120) stem = Cut(stem, 120).Trim();
        while (System.Text.Encoding.UTF8.GetByteCount(stem) > MaxNameBytes) stem = Cut(stem, stem.Length - 1).TrimEnd();
        stem = stem.TrimEnd('.', ' ');
        if (stem.Length == 0 || stem.Trim('.').Length == 0) stem = "Load";
        if (IsDeviceName(stem)) stem += "_";
        return stem + ext;
    }

    /// <summary>The most bytes a name's stem may take: a file name is at most 255 on most file systems, and the
    /// extension and a "Keep both" count need room.</summary>
    public const int MaxNameBytes = 200;

    /// <summary>The first <paramref name="length"/> characters, never half a surrogate pair.</summary>
    static string Cut(string s, int length)
    {
        if (length <= 0) return "";
        if (length >= s.Length) return s;
        if (char.IsHighSurrogate(s[length - 1])) length--;
        return s[..length];
    }

    /// <summary>A name Windows keeps for a device, whatever follows its first dot.</summary>
    static bool IsDeviceName(string stem)
    {
        string first = stem.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return first is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (first.Length == 4 && (first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal))
                && (first[3] is >= '0' and <= '9' or '\u00b9' or '\u00b2' or '\u00b3'));
    }

    /// <summary>The load file or side records of a load at <paramref name="dest"/> are there (range days linked to it too):
    /// an import must ask first.</summary>
    public static bool Taken(SideStore store, string dest)
    {
        string full = Path.GetFullPath(dest);
        if (File.Exists(full)) return true;
        bool At(LoadLink? l) => l != null && BrassLots.PathComparer.Equals(l.Path, full);
        // Read as the import's books will read them (a damaged file's last good copy), so records
        // the import would replace are never missed
        return store.Peek(BrassLots.Kind).Data.Uses.Any(u => At(u.Load))
            || store.Peek(RangePlans.Kind).Data.Plans.Any(p => At(p.Load))
            || store.Peek(RangeDays.Kind).Data.Days.Any(d => At(d.Load))
            || store.Peek(StringDays.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(Spreads.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(Store.Explorer.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(DownrangeStore.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(Store.Rifles.Kind).Data.Uses.Any(u => At(u.Load))
            || store.Peek(Store.Workups.Kind).Data.Workups.Any(w => At(w.Load))
            || store.Peek(LotsData.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(AmmoLabels.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(RangeWaitsStore.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(GroupStatsStore.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(Store.Handguns.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(CastLog.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(StringConditions.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(OpticsStore.Kind).Data.Zeros.Any(z => At(z.Load))
            || store.Peek(Store.Checklists.Kind).Data.Runs.Any(r => At(r.Load))
            || store.Peek(Store.Suppressors.Kind).Data.Loads.Any(l => At(l.Load))
            || store.Peek(MatchLog.Kind).Data.Lots.Any(l => At(l.Load))
            || store.Peek(PressureTraces.Kind).Data.Loads.Any(l => At(l.Load) && l.Traces.Count > 0);
    }

    /// <summary>The name "Keep both" gives: GMP's own copy name ("name (1)") counted past every name that is taken.</summary>
    public static string KeepBothName(SideStore store, string folder, string fileName)
    {
        string ext = Path.GetExtension(fileName);
        string stem = Path.GetFileNameWithoutExtension(fileName);
        return LoadDocument.CopyName(stem, n => Taken(store, Path.Combine(folder, n + ext))) + ext;
    }

    /// <summary>Merges the bundle's side records, their links pointed at <paramref name="dest"/>, then writes the load there
    /// (its bytes as they came, atomically) last. The caller has asked first when <see cref="Taken"/> said so; records of a
    /// load at that path are then replaced by the bundle's, but only of the kinds the bundle holds (a kind it does not hold
    /// is left as it is; a range day of a plan replaced is relinked to the bundle's plan of that id, or loses its plan).
    /// Every side file is opened and checked before anything is written: one that cannot be read stops the import with
    /// nothing written. When a write fails, the side files already written are put back as they were and the problem is
    /// thrown. <paramref name="loadWritten"/> is called once the load file is written. Every side file
    /// changed is marked replaced, so open books read it again. Returns the names of the side files changed.</summary>
    public static IReadOnlyList<string> Import(SideStore store, BundleContent c, string dest, Action? loadWritten = null) =>
        Import(store, c, dest, out _, loadWritten);

    /// <summary>What <see cref="Import(SideStore, BundleContent, string, Action?)"/> will keep and drop, read
    /// from the files as they are now (nothing written): the caller backs the side files up first when anything is.</summary>
    public static BundleCounts Preview(SideStore store, BundleContent c, string dest) =>
        CountsOf(c, Path.GetFullPath(dest), new Peeker(store));

    /// <summary><see cref="Import(SideStore, BundleContent, string, Action?)"/> with what it kept of the
    /// records here and what the caps dropped (<paramref name="counts"/>), so the result can name them.</summary>
    public static IReadOnlyList<string> Import(SideStore store, BundleContent c, string dest, out BundleCounts counts, Action? loadWritten = null)
    {
        string full = Path.GetFullPath(dest);
        var doc = LoadHistory.OpenBytes(store.Folder, c.Load, GrtLoadFile.ExtensionOf(full)) ?? throw new IOException("The imported load does not open.");
        var id = LoadLinks.IdentityOf(doc, full);
        LoadLink Link() => LoadLinks.Of(full, id);
        bool At(LoadLink? l) => l != null && BrassLots.PathComparer.Equals(l.Path, full);

        // every side book opened, and every file as it is now read, before anything is written
        var plansBook = RangePlans.Open(store);
        var daysBook = RangeDays.Open(store);
        var brassBook = BrassLots.Open(store);
        var stringsBook = StringDays.Open(store);
        var spreadsBook = Spreads.Open(store);
        var explorerBook = Store.Explorer.Open(store);
        var downrangeBook = DownrangeStore.Open(store);
        var riflesBook = Store.Rifles.Open(store);
        var workupsBook = Store.Workups.Open(store);
        var bulletsBook = BulletLots.Open(store);
        var lotsBook = LotsData.Open(store);
        var labelsBook = AmmoLabels.Open(store);
        var waitsBook = RangeWaitsStore.Open(store);
        var groupsBook = GroupStatsStore.Open(store);
        var gunsBook = Store.Handguns.Open(store);
        var castBook = CastLog.Open(store);
        var equipmentBook = Store.Equipment.Open(store);
        var handsBook = RangeHandsStore.Open(store);
        var conditionsBook = StringConditions.Open(store);
        var weatherBook = WeatherLogs.Open(store);
        var opticsBook = OpticsStore.Open(store);
        bool handsThere = File.Exists(handsBook.File);
        var listsBook = Store.Checklists.Open(store);
        var casesBook = BrassCases.Open(store);
        var recipesBook = BatchRecipes.Open(store);
        var cansBook = Store.Suppressors.Open(store);
        var matchBook = MatchLog.Open(store);
        var tracesBook = PressureTraces.Open(store);
        var was = new List<(string File, byte[]? Bytes)>();
        foreach (var (file, readOnly, kind) in new[]
                 {
                     (plansBook.File, plansBook.ReadOnly, RangePlans.Name), (daysBook.File, daysBook.ReadOnly, RangeDays.Name),
                     (brassBook.File, brassBook.ReadOnly, BrassLots.Name), (stringsBook.File, stringsBook.ReadOnly, StringDays.Name),
                     (spreadsBook.File, spreadsBook.ReadOnly, Spreads.Name), (explorerBook.File, explorerBook.ReadOnly, Store.Explorer.Name),
                     (downrangeBook.File, downrangeBook.ReadOnly, DownrangeStore.Name),
                     (riflesBook.File, riflesBook.ReadOnly, Store.Rifles.Name),
                     (workupsBook.File, workupsBook.ReadOnly, Store.Workups.Name),
                     (bulletsBook.File, bulletsBook.ReadOnly, BulletLots.Name), (lotsBook.File, lotsBook.ReadOnly, LotsData.Name),
                     (labelsBook.File, labelsBook.ReadOnly, AmmoLabels.Name),
                     (waitsBook.File, waitsBook.ReadOnly, RangeWaitsStore.Name), (groupsBook.File, groupsBook.ReadOnly, GroupStatsStore.Name),
                     (gunsBook.File, gunsBook.ReadOnly, Store.Handguns.Name), (castBook.File, castBook.ReadOnly, CastLog.Name),
                     (equipmentBook.File, equipmentBook.ReadOnly, Store.Equipment.Name), (handsBook.File, handsBook.ReadOnly, RangeHandsStore.Name),
                     (conditionsBook.File, conditionsBook.ReadOnly, StringConditions.Name), (weatherBook.File, weatherBook.ReadOnly, WeatherLogs.Name),
                     (opticsBook.File, opticsBook.ReadOnly, OpticsStore.Name),
                     (listsBook.File, listsBook.ReadOnly, Store.Checklists.Name), (casesBook.File, casesBook.ReadOnly, BrassCases.Name),
                     (recipesBook.File, recipesBook.ReadOnly, BatchRecipes.Name), (cansBook.File, cansBook.ReadOnly, Store.Suppressors.Name),
                     (matchBook.File, matchBook.ReadOnly, MatchLog.Name),
                     (tracesBook.File, tracesBook.ReadOnly, PressureTraces.Name),
                 })
        {
            if (readOnly) throw new IOException("A side file could not be read: " + kind);
            was.Add((file, File.Exists(file) ? Backups.ReadShared(file, BoundedFile.MaxBytes) : null));
        }

        // what the merge keeps and drops, counted from the files as the books read them, before any write
        counts = CountsOf(c, full, new BookReader(handsThere, brassBook, riflesBook, bulletsBook, lotsBook, gunsBook, castBook,
            equipmentBook, handsBook, weatherBook, opticsBook, listsBook, casesBook, recipesBook, cansBook, matchBook, tracesBook));

        var changed = new List<string>();
        var written = new List<int>();
        void Merge<T>(SideBook<T> book, int index, string name, Action<T> edit) where T : SideDoc, new()
        {
            written.Add(index);   // from here it may be written: put back on a failure
            if (!book.Change(edit, out var problem)) throw problem ?? new IOException("A side file could not be written: " + name);
            byte[]? before = was[index].Bytes;
            if (File.Exists(book.File) && (before == null || !File.ReadAllBytes(book.File).AsSpan().SequenceEqual(before))) changed.Add(name);
        }

        // plans and days first: their ids may change, and the strings and spreads name days by id
        var planIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var dayIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var plansGone = new HashSet<string>(StringComparer.Ordinal);
        var plansNow = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            Merge(plansBook, 0, RangePlans.Name, f =>
            {
                if (c.Plans.Plans.Count > 0)
                {
                    foreach (var p in f.Plans.Where(p => At(p.Load))) plansGone.Add(p.Id);
                    f.Plans.RemoveAll(p => At(p.Load));
                }
                foreach (var p in c.Plans.Plans.Select(Copy))
                {
                    p.Load = Link();
                    var same = f.Plans.FirstOrDefault(x => x.Id == p.Id);
                    if (same != null) { string old = p.Id; p.Id = RangePlans.NewId(); planIds[old] = p.Id; }
                    f.Plans.Add(p);
                    plansNow.Add(p.Id);
                }
            });
            Merge(daysBook, 1, RangeDays.Name, f =>
            {
                // a day here of a plan replaced: the bundle's plan of the same id took its place (same id), or it has none now
                foreach (var d in f.Days.Where(d => plansGone.Contains(d.Plan) && !plansNow.Contains(d.Plan))) d.Plan = "";
                foreach (var d in c.Days.Days.Select(Copy))
                {
                    if (d.Load != null) d.Load = Link();
                    if (planIds.TryGetValue(d.Plan, out var plan)) d.Plan = plan;
                    var same = RangeDays.Find(f, d.Id);
                    if (same != null)
                    {
                        if (SameDay(same, d)) continue;   // the same day: kept as it is
                        string old = d.Id;
                        d.Id = RangeDays.NewId();
                        dayIds[old] = d.Id;
                    }
                    f.Days.Add(d);
                }
            });
            string Day(string id) => dayIds.TryGetValue(id, out var to) ? to : id;
            Merge(brassBook, 2, BrassLots.Name, f =>
            {
                foreach (var lot in c.Brass.Lots.Select(Copy))
                    if (BrassLots.Find(f, lot.Id) == null) f.Lots.Add(lot);   // a lot already here is kept as it is
                if (c.Brass.Uses.FirstOrDefault() is { } use && BrassLots.Find(f, use.Lot) != null)
                {
                    BrassLots.Use(f, use.Lot, Link());   // the use replaces the one at this path
                    f.Uses[^1].Extra = Copy(use).Extra;   // Fields this Ogive does not know come along
                }
            });
            Merge(stringsBook, 3, StringDays.Name, f =>
            {
                if (c.Strings.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Strings.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    foreach (var s in l.Strings) s.Day = Day(s.Day);
                    f.Loads.Add(l);
                }
            });
            Merge(spreadsBook, 4, Spreads.Name, f =>
            {
                if (c.Spreads.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Spreads.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    l.Day = Day(l.Day);
                    f.Loads.Add(l);
                }
            });
            Merge(explorerBook, 5, Store.Explorer.Name, f =>
            {
                if (c.Explorer.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Explorer.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    f.Loads.Add(l);
                }
            });
            Merge(downrangeBook, 6, DownrangeStore.Name, f =>
            {
                if (c.Downrange.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Downrange.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    l.Day = Day(l.Day);
                    f.Loads.Add(l);
                }
            });
            // A rifle already here is kept as it is (like a brass lot); a new rifle whose barrel's id is
            // taken here gets a new id for it (a barrel id is unique across rifles); the use replaces the one at this path
            var barrelIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var barrelsNow = new HashSet<string>(StringComparer.Ordinal);
            string Barrel(string id) => barrelIds.TryGetValue(id, out var to) ? to : id;
            Merge(riflesBook, 7, Store.Rifles.Name, f =>
            {
                foreach (var r in c.Rifles.Rifles.Select(Copy))
                {
                    if (Store.Rifles.Find(f, r.Id) != null) continue;
                    foreach (var b in r.Barrels.Where(b => Store.Rifles.FindBarrel(f, b.Id) != null))
                    {
                        string old = b.Id;
                        b.Id = Store.Rifles.NewId();
                        barrelIds[old] = b.Id;
                    }
                    f.Rifles.Add(r);
                }
                if (c.Rifles.Uses.FirstOrDefault() is { } use && Store.Rifles.FindBarrel(f, Barrel(use.Barrel)) != null)
                {
                    Store.Rifles.Use(f, Barrel(use.Barrel), Link());
                    f.Uses[^1].Extra = Copy(use).Extra;
                }
                barrelsNow.UnionWith(f.Rifles.SelectMany(r => r.Barrels).Select(b => b.Id));
            });
            // the load's workups here are replaced by the bundle's; a workup id taken by another load's comes in under a new id
            Merge(workupsBook, 8, Store.Workups.Name, f =>
            {
                if (c.Workups.Workups.Count == 0) return;
                f.Workups.RemoveAll(w => At(w.Load));
                foreach (var w in c.Workups.Workups.Select(Copy))
                {
                    w.Load = Link();
                    if (Store.Workups.Find(f, w.Id) != null) w.Id = Store.Workups.NewId();
                    if (planIds.TryGetValue(w.Plan, out var plan)) w.Plan = plan;
                    if (!plansNow.Contains(w.Plan)) w.Plan = "";
                    w.Barrel = Barrel(w.Barrel);
                    if (!barrelsNow.Contains(w.Barrel)) w.Barrel = "";
                    foreach (var st in w.Strings) st.Day = Day(st.Day);
                    f.Workups.Add(w);
                }
            });
            // A bullet lot or a powder or primer lot already here is kept as it is (like a brass lot); the
            // load's string lots and box label texts here are replaced by the bundle's; the seating tools, the label size and
            // the QR choice here are never touched
            Merge(bulletsBook, 9, BulletLots.Name, f =>
            {
                foreach (var lot in c.Bullets.Lots.Select(Copy))
                    if (BulletLots.Find(f, lot.Id) == null) f.Lots.Add(lot);
            });
            Merge(lotsBook, 10, LotsData.Name, f =>
            {
                foreach (var lot in c.Lots.Lots.Select(Copy))
                    if (LotsData.Find(f, lot.Id) == null) f.Lots.Add(lot);
                if (c.Lots.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Lots.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    f.Loads.Add(l);
                }
            });
            Merge(labelsBook, 11, AmmoLabels.Name, f =>
            {
                if (c.Labels.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Labels.Loads.Take(1).Select(Copy))
                {
                    l.Load = Link();
                    f.Loads.Add(l);
                }
            });
            // A load's own records replace those at this path; bench-wide records (guns, castings, slugs,
            // equipment) come in only where their id is not there yet; the hands-free settings only where there are none
            Merge(waitsBook, 12, RangeWaitsStore.Name, f =>
            {
                if (c.Waits.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Waits.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(groupsBook, 13, GroupStatsStore.Name, f =>
            {
                if (c.Groups.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Groups.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(gunsBook, 14, Store.Handguns.Name, f =>
            {
                foreach (var g in c.Handguns.Guns.Select(Copy)) if (g.Id.Length > 0 && f.Guns.All(x => x.Id != g.Id)) f.Guns.Add(g);
                if (c.Handguns.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Handguns.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(castBook, 15, CastLog.Name, f =>
            {
                foreach (var x in c.Cast.Slugs.Select(Copy)) if (x.Id.Length > 0 && f.Slugs.All(y => y.Id != x.Id)) f.Slugs.Add(x);
                foreach (var x in c.Cast.Casts.Select(Copy)) if (x.Id.Length > 0 && f.Casts.All(y => y.Id != x.Id)) f.Casts.Add(x);
                if (c.Cast.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Cast.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(equipmentBook, 16, Store.Equipment.Name, f =>
            {
                var e = c.Equipment;
                foreach (var x in e.Scales.Select(Copy)) if (x.Id.Length > 0 && f.Scales.All(y => y.Id != x.Id)) f.Scales.Add(x);
                foreach (var x in e.Throws.Select(Copy)) if (x.Id.Length > 0 && f.Throws.All(y => y.Id != x.Id)) f.Throws.Add(x);
                foreach (var x in e.Chronos.Select(Copy)) if (x.Id.Length > 0 && f.Chronos.All(y => y.Id != x.Id)) f.Chronos.Add(x);
                foreach (var x in e.Dies.Select(Copy)) if (x.Id.Length > 0 && f.Dies.All(y => y.Id != x.Id)) f.Dies.Add(x);
                foreach (var x in e.Upkeep.Select(Copy)) if (x.Id.Length > 0 && f.Upkeep.All(y => y.Id != x.Id)) f.Upkeep.Add(x);
            });
            Merge(handsBook, 17, RangeHandsStore.Name, f =>
            {
                if (handsThere || c.Hands is not { } h) return;
                var x = Copy(h);
                (f.Voice, f.SayShots, f.SayStats, f.Rate, f.KeysSet, f.Keys) = (x.Voice, x.SayShots, x.SayStats, x.Rate, x.KeysSet, x.Keys);
                (f.CoolShotS, f.CoolStringS, f.SayCoolDone) = (x.CoolShotS, x.CoolStringS, x.SayCoolDone);
            });
            // The load's conditions and zeros replace those at this path; weather logs, scopes and tall-target
            // tests come in only where their id is not there yet (a scope already there keeps its own content)
            Merge(conditionsBook, 18, StringConditions.Name, f =>
            {
                if (c.Conditions.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Conditions.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(weatherBook, 19, WeatherLogs.Name, f =>
            {
                foreach (var x in c.Weather.Logs.Select(Copy)) if (x.Id.Length > 0 && f.Logs.All(y => y.Id != x.Id)) f.Logs.Add(x);
            });
            Merge(opticsBook, 20, OpticsStore.Name, f =>
            {
                var o = c.Optics;
                foreach (var x in o.Scopes.Select(Copy)) if (x.Id.Length > 0 && f.Scopes.All(y => y.Id != x.Id)) f.Scopes.Add(x);
                foreach (var x in o.Tests.Select(Copy)) if (x.Id.Length > 0 && f.Tests.All(y => y.Id != x.Id)) f.Tests.Add(x);
                if (o.Zeros.Count == 0) return;
                f.Zeros.RemoveAll(z => At(z.Load));
                foreach (var z in o.Zeros.Select(Copy))
                {
                    z.Load = Link();
                    if (f.Zeros.Any(y => y.Id == z.Id)) z.Id = OpticsStore.NewId();
                    f.Zeros.Add(z);
                }
            });
            // bench-wide records (checklists, recipes by name, suppressors, ammo lots, matches, a lot's
            // case records) come in only where they are not there yet; the load's runs and tags replace those at this path
            Merge(listsBook, 21, Store.Checklists.Name, f =>
            {
                foreach (var x in c.Checklists.Lists.Select(Copy)) if (x.Id.Length > 0 && f.Lists.All(y => y.Id != x.Id)) f.Lists.Add(x);
                if (c.Checklists.Runs.Count == 0) return;
                f.Runs.RemoveAll(r => At(r.Load));
                foreach (var r in c.Checklists.Runs.Select(Copy))
                {
                    r.Load = Link();
                    if (r.Id.Length == 0 || f.Runs.Any(y => y.Id == r.Id)) r.Id = Store.Checklists.NewId();
                    f.Runs.Add(r);
                }
            });
            Merge(casesBook, 22, BrassCases.Name, f =>
            {
                foreach (var x in c.Cases.Lots.Select(Copy)) if (x.Lot.Length > 0 && f.Lots.All(y => y.Lot != x.Lot)) f.Lots.Add(x);
            });
            Merge(recipesBook, 23, BatchRecipes.Name, f =>
            {
                foreach (var x in c.Recipes.Recipes.Select(Copy)) if (BatchRecipes.Find(f, x.Name) == null && x.Name.Trim().Length > 0) f.Recipes.Add(x);
            });
            Merge(cansBook, 24, Store.Suppressors.Name, f =>
            {
                foreach (var x in c.Suppressors.Cans.Select(Copy)) if (x.Id.Length > 0 && f.Cans.All(y => y.Id != x.Id)) f.Cans.Add(x);
                if (c.Suppressors.Loads.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                foreach (var l in c.Suppressors.Loads.Take(1).Select(Copy)) { l.Load = Link(); f.Loads.Add(l); }
            });
            Merge(matchBook, 25, MatchLog.Name, f =>
            {
                foreach (var x in c.Matches.Lots.Select(Copy))
                    if (x.Id.Length > 0 && f.Lots.All(y => y.Id != x.Id)) { if (x.Load != null) x.Load = Link(); f.Lots.Add(x); }
                foreach (var x in c.Matches.Matches.Select(Copy)) if (x.Id.Length > 0 && f.Matches.All(y => y.Id != x.Id)) f.Matches.Add(x);
            });
            // The load's traces replace those at this path, as many as fit (TracesTaken; the rest are counted)
            Merge(tracesBook, 26, PressureTraces.Name, f =>
            {
                var came = c.Traces.Loads.SelectMany(l => l.Traces).ToList();
                if (came.Count == 0) return;
                f.Loads.RemoveAll(l => At(l.Load));
                int take = TracesTaken(f, came.Count);
                if (take == 0) return;
                f.Loads.Add(new LoadTraces { Load = Link(), Traces = came.Take(take).Select(Copy).ToList() });
            });
            AtomicFile.WriteAllBytes(full, c.Load);   // last: a load without its records is never left behind
        }
        catch (Exception)
        {
            foreach (int i in Enumerable.Reverse(written))
            {
                var (file, bytes) = was[i];
                try
                {
                    if (bytes == null) File.Delete(file);
                    else AtomicFile.WriteAllBytes(file, bytes);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("putting back " + Path.GetFileName(file), e); }
                SideStore.Replaced(file);
            }
            throw;
        }
        loadWritten?.Invoke();
        foreach (var name in changed) SideStore.Replaced(store.PathOf(name));
        return changed;
    }

    // ── What an import keeps and drops ────────────────────────────────────────────────────────────

    /// <summary>How many of <paramref name="came"/> traces of a load fit in <paramref name="f"/> (its own traces already
    /// taken out): the file stays within <see cref="PressureTraces.MaxInFile"/>, and a load keeps at most
    /// <see cref="PressureTraces.MaxPerLoad"/>.</summary>
    static int TracesTaken(PressureTraceFile f, int came) => TracesTaken(f.Loads.Sum(l => l.Traces.Count), came);

    static int TracesTaken(int others, int came)
    {
        return Math.Max(0, Math.Min(Math.Min(came, PressureTraces.MaxPerLoad), PressureTraces.MaxInFile - others));
    }

    /// <summary>The side files' data as an import will read it.</summary>
    interface ISides
    {
        T Get<T>(SideKind<T> kind) where T : SideDoc, new();
        bool HandsThere { get; }
    }

    /// <summary>The files read without writing (a preview).</summary>
    sealed class Peeker(SideStore store) : ISides
    {
        public T Get<T>(SideKind<T> kind) where T : SideDoc, new() => store.Peek(kind).Data;
        public bool HandsThere => File.Exists(store.PathOf(RangeHandsStore.Name));
    }

    /// <summary>The import's own open books (what it merges into).</summary>
    sealed class BookReader(bool handsThere, params object[] books) : ISides
    {
        public T Get<T>(SideKind<T> kind) where T : SideDoc, new() =>
            books.OfType<SideBook<T>>().FirstOrDefault() is { } b ? Copy(b.Data) : new T();
        public bool HandsThere => handsThere;
    }

    /// <summary>What the merge keeps of the records here (their content differs from the bundle's record of the same id) and
    /// what the caps drop (weather logs after the merge, the bundle's traces that do not fit).</summary>
    static BundleCounts CountsOf(BundleContent c, string full, ISides here)
    {
        bool At(LoadLink? l) => l != null && BrassLots.PathComparer.Equals(l.Path, full);
        int kept = 0;
        kept += KeptOf(here.Get(BrassLots.Kind).Lots, c.Brass.Lots, x => x.Id);
        kept += KeptOf(here.Get(Store.Rifles.Kind).Rifles, c.Rifles.Rifles, x => x.Id);
        kept += KeptOf(here.Get(BulletLots.Kind).Lots, c.Bullets.Lots, x => x.Id);
        // a lot travels without its stock item and with this load's checks only: those are not differences
        kept += KeptOf(here.Get(LotsData.Kind).Lots, c.Lots.Lots, x => x.Id, x => { x.Stock = ""; x.Checks = []; });
        kept += KeptOf(here.Get(Store.Handguns.Kind).Guns, c.Handguns.Guns, x => x.Id);
        var cast = here.Get(CastLog.Kind);
        kept += KeptOf(cast.Slugs, c.Cast.Slugs, x => x.Id) + KeptOf(cast.Casts, c.Cast.Casts, x => x.Id);
        var eq = here.Get(Store.Equipment.Kind);
        kept += KeptOf(eq.Scales, c.Equipment.Scales, x => x.Id) + KeptOf(eq.Throws, c.Equipment.Throws, x => x.Id)
            + KeptOf(eq.Chronos, c.Equipment.Chronos, x => x.Id) + KeptOf(eq.Dies, c.Equipment.Dies, x => x.Id)
            + KeptOf(eq.Upkeep, c.Equipment.Upkeep, x => x.Id);
        if (here.HandsThere && c.Hands != null && !SameJson(here.Get(RangeHandsStore.Kind), c.Hands, h => h.Schema = 0)) kept++;
        var weather = here.Get(WeatherLogs.Kind);
        kept += KeptOf(weather.Logs, c.Weather.Logs, x => x.Id);
        var optics = here.Get(OpticsStore.Kind);
        kept += KeptOf(optics.Scopes, c.Optics.Scopes, x => x.Id) + KeptOf(optics.Tests, c.Optics.Tests, x => x.Id);
        kept += KeptOf(here.Get(Store.Checklists.Kind).Lists, c.Checklists.Lists, x => x.Id);
        kept += KeptOf(here.Get(BrassCases.Kind).Lots, c.Cases.Lots, x => x.Lot);
        var recipes = here.Get(BatchRecipes.Kind);
        foreach (var r in c.Recipes.Recipes.Where(r => r.Name.Trim().Length > 0))
            if (BatchRecipes.Find(recipes, r.Name) is { } mine && !SameJson(mine, r)) kept++;
        kept += KeptOf(here.Get(Store.Suppressors.Kind).Cans, c.Suppressors.Cans, x => x.Id);
        var match = here.Get(MatchLog.Kind);
        kept += KeptOf(match.Lots, c.Matches.Lots, x => x.Id, x => x.Load = null) + KeptOf(match.Matches, c.Matches.Matches, x => x.Id);

        // the weather file after the merge, through its caps: every log that is not there any more is dropped
        int added = c.Weather.Logs.Count(x => x.Id.Length > 0 && weather.Logs.All(y => y.Id != x.Id));
        var after = Copy(weather);
        foreach (var x in c.Weather.Logs.Select(Copy)) if (x.Id.Length > 0 && after.Logs.All(y => y.Id != x.Id)) after.Logs.Add(x);
        WeatherLogs.Tidy(after);
        int dropped = Math.Max(0, weather.Logs.Count + added - after.Logs.Count);
        // the bundle's traces that do not fit beside the others
        int traces = c.Traces.Loads.Sum(l => l.Traces.Count);
        if (traces > 0)
        {
            int others = here.Get(PressureTraces.Kind).Loads.Where(l => !At(l.Load)).Sum(l => l.Traces.Count);
            dropped += traces - TracesTaken(others, traces);
        }
        return new(kept, dropped);
    }

    /// <summary>The bundle's records whose key is a record here with other content (the one here is kept as it is).</summary>
    static int KeptOf<T>(IEnumerable<T> here, IEnumerable<T> came, Func<T, string> key, Action<T>? same = null) where T : class
    {
        var mine = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var x in here) if (key(x) is { Length: > 0 } k) mine.TryAdd(k, x);
        int n = 0;
        foreach (var x in came)
            if (key(x) is { Length: > 0 } k && mine.TryGetValue(k, out var m) && !SameJson(m, x, same)) n++;
        return n;
    }

    static bool SameJson<T>(T a, T b, Action<T>? same = null) where T : class
    {
        var x = Copy(a); var y = Copy(b);
        same?.Invoke(x); same?.Invoke(y);
        return JsonSerializer.Serialize(x, SideStore.Json) == JsonSerializer.Serialize(y, SideStore.Json);
    }

    /// <summary>A deep copy of a record through its own shape (its unknown fields kept).</summary>
    static T Copy<T>(T record) where T : class =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(record, SideStore.Json), SideStore.Json) ?? throw new InvalidDataException();

    /// <summary>Two days are the same when all but their load link reads the same.</summary>
    static bool SameDay(RangeDay a, RangeDay b)
    {
        var x = Copy(a); var y = Copy(b);
        x.Load = y.Load = null;
        return JsonSerializer.Serialize(x, SideStore.Json) == JsonSerializer.Serialize(y, SideStore.Json);
    }
}
