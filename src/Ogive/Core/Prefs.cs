using System.Text;
using System.Text.Json;
using Grt.Core;

namespace Ogive.Core;

/// <summary>A recent load as its card shows it: read once when the load is opened or saved, so the library never
/// has to run the engine to draw itself.</summary>
public sealed record RecentLoad(string Path, string Title, string Caliber, string Bullet, string Powder,
    double ChargeKg, double VelocityMs, double PressureBar, double MaxAllowedBar, double[] Spark, DateTime Opened);

/// <summary>How a preferences file was when it was read.</summary>
public enum PrefsProblem { None, Damaged, Unreadable }

/// <summary>What Ogive remembers between runs: theme, units and recent loads. One small JSON file.</summary>
public sealed class Prefs
{
    public string Theme { get; set; } = "dark";
    /// <summary>The all-switch (the top bar's Imperial | Metric). Every unit row not in <see cref="UnitChoices"/> follows
    /// it, so a file from before the rows shows what it always showed.</summary>
    public bool Imperial { get; set; } = true;
    /// <summary>The Units panel: the rows (<see cref="Core.UnitRows"/>) set apart from the all-switch, row id to true for
    /// imperial; the case capacity row is here only when it is cm³ (false). Empty: every row as the all-switch.
    /// A null (a moved-in settings file's) reads as empty.</summary>
    public Dictionary<string, bool> UnitChoices { get => _unitChoices; set => _unitChoices = value ?? []; }
    Dictionary<string, bool> _unitChoices = [];
    /// <summary>The fields given their own unit by a click on the unit beside them (as in Gordon's
    /// Reloading Tool): the field's key (its name in the load, "mc" for the charge) to the unit's symbol ("grain").
    /// Put over the rows and the all-switch, which leave it alone. Empty: every field as its row. A null reads as empty.</summary>
    public Dictionary<string, string> UnitFields { get => _unitFields; set => _unitFields = value ?? []; }
    Dictionary<string, string> _unitFields = [];
    /// <summary>The most fields kept with their own unit, and the longest key (a hand-edited file stays small).</summary>
    public const int MaxUnitFields = 200, MaxUnitFieldKey = 40;
    /// <summary>Kolbe's model (GMP's Bnp1) instead of the model of Gordon's Reloading Tool, and its two options as GMP keeps them.</summary>
    /// <remarks>Ogive always starts in Gordon's model with Compare off, so neither switch is
    /// written to the file, and one an older Ogive wrote there is not read. Heat loss and covolume are kept.</remarks>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Bnp1Model { get; set; }
    public double Bnp1HeatLoss { get; set; } = 1;
    public bool Bnp1Covolume { get; set; } = true;
    /// <summary>With Kolbe's model on, the curve of Gordon's Reloading Tool's model is drawn over the load's (GMP's "compare").</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CompareGordon { get; set; }
    /// <summary>The Model panel's "Model applies to": true is This tab only (the default), each open load keeps its own
    /// model and Kolbe options (<see cref="Grt.Core.LoadModel"/>), and the four values above stay the app's own; false is
    /// All load tabs. Not written: the file keeps only
    /// <see cref="ModelAllTabs"/>, so the "ModelPerTab": false every older file holds (the old default) is not read and
    /// those files open with This tab only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ModelPerTab { get => !ModelAllTabs; set => ModelAllTabs = !value; }
    /// <summary>All load tabs, chosen by the person: the only value of this choice that is written (false = This tab only).</summary>
    public bool ModelAllTabs { get; set; }
    /// <summary>The note that explains the "user verified" marks when a load with values not verified
    /// yet is opened, and once a new load has its caliber, projectile and powder. "Don't show this again" turns it off;
    /// the About page and the search box turn it back on. On unless the file says otherwise.</summary>
    public bool VerifyNotice { get; set; } = DefaultVerifyNotice;

    /// <summary>What a person who never chose gets: the note is on.</summary>
    public const bool ShippedVerifyNotice = true;
    /// <summary>The tests turn the note off for every shell they make (it is a question box that waits for an answer);
    /// the tests of the note itself ask for it on.</summary>
    internal static bool DefaultVerifyNotice = ShippedVerifyNotice;
    /// <summary>The barrel-time view lists half nodes too (GMP's default for its barrel-time window).</summary>
    public bool HalfNodes { get; set; } = true;
    /// <summary>The inspector's "All inputs" part was open when Ogive was last used.</summary>
    public bool AllInputsOpen { get; set; }
    /// <summary>The picked language's code; empty follows the system (<see cref="Loc.Use"/>).</summary>
    public string Language { get; set; } = "";
    /// <summary>Less motion: every animation off. Null follows the system's own setting (<see cref="OsMotion"/>).</summary>
    public bool? ReduceMotion { get; set; }
    /// <summary>The first-run tour has been seen to its end.</summary>
    public bool TourDone { get; set; }
    /// <summary>Check for a new version of Ogive when it starts (at most once a day). Off until the person says yes.</summary>
    public bool UpdateAuto { get; set; }
    /// <summary>The once-only question about the check at the start has been answered (either way).</summary>
    public bool UpdateAsked { get; set; }
    /// <summary>The last check, at the start or by hand, in Unix seconds; null: never.</summary>
    public long? UpdateLastCheck { get; set; }
    /// <summary>The newest version the pop-up has already shown, so a check at the start shows each version once.</summary>
    public string UpdateShownVersion { get; set; } = "";
    /// <summary>The ids of the lessons marked done. Only ids: the lessons' made-up sample is never kept.</summary>
    public List<string> LessonsDone { get; set; } = [];
    /// <summary>OBT Auto Fit: how far the chronograph stood from the muzzle, in metres (GMP's ChronoDistance); null = not set.</summary>
    public double? ChronoDistanceM { get; set; }
    /// <summary>The chronograph the Import sheet last read, by its name (GMP's <c>ImportDevice</c>);
    /// empty or a name this Ogive does not know: Caldwell, the first.</summary>
    public string ImportDevice { get; set; } = "";
    /// <summary>The GMP folder picked with "Choose database…": its user entries (and library) are used first. Empty: none.</summary>
    public string ChosenDatabase { get; set; } = "";
    /// <summary>A loads folder used where it is (a GMP's, moved in "in place"). Empty: Ogive's own.</summary>
    public string LoadsFolder { get; set; } = "";
    /// <summary>The moving-in wizard was shown at the first run (it opens from search after).</summary>
    public bool MoveInDone { get; set; }
    /// <summary>Shot groups: scoring rings on the target, and the distance between two rings in mm.</summary>
    public bool GroupRings { get; set; }
    public double GroupRingMm { get; set; } = 10;
    /// <summary>The load card's paper: "a4" or "letter".</summary>
    public string CardPaper { get; set; } = "a4";
    /// <summary>Downrange's wind direction as GMP's clock (12 = head wind, 3 = from the right) rather than degrees.</summary>
    public bool DownrangeClock { get; set; }
    /// <summary>Range mode in the sunlight theme (very high contrast) rather than the app's own theme.</summary>
    public bool RangeSunlight { get; set; } = true;
    /// <summary>The region money is written in (a culture name such as "en-GB"); empty follows the system.</summary>
    public string MoneyRegion { get; set; } = "";
    /// <summary>How many engine runs a sweep or a batch makes at once; 0 = half the cores (<see cref="Batch.DefaultWorkers"/>).</summary>
    public int EngineWorkers { get; set; }
    /// <summary>The ids of the commands last run from the search box, newest first. Only
    /// ids, a new key: no existing key of prefs.json changes.</summary>
    public List<string> RecentCommands { get; set; } = [];
    /// <summary>The ids of the Library's sections left open, as the user left them (a profile's
    /// own, since each profile has its own prefs file). Empty: every section closed, as at the first run.</summary>
    public List<string> LibraryOpen { get; set; } = [];
    /// <summary>Whether Home's Loads folder list is open, as the user left it. Not set: open with up to
    /// <c>LibraryViewModel.FolderOpenUpTo</c> loads, closed with more (122 loads, no reason to show them all).</summary>
    public bool? LoadsFolderOpen { get; set; }
    /// <summary>The Accessibility page's options. An easier-to-read typeface, wider letter and
    /// line spacing, bigger click targets, and every chart shown as its table (each chart can still switch back).</summary>
    public bool EasyRead { get; set; }
    public bool WideSpacing { get; set; }
    public bool BigTargets { get; set; }
    public bool ChartTables { get; set; }
    public List<RecentLoad> Recent { get; set; } = [];
    /// <summary>Where the popped-out windows and the wall view were, per monitor setup (newest setup first).</summary>
    public List<ScreenSetupPlaces> WindowPlaces { get; set; } = [];
    /// <summary>The tiles the wall view shows, in order; empty shows its first set.</summary>
    public List<string> WallTiles { get; set; } = [];
    /// <summary>The text size, 1 (100 %) to 2 (200 %); see <see cref="Core.TextScale"/>.</summary>
    public double TextScale { get; set; } = 1;
    /// <summary>The canvas's result tiles to show, in order; empty is every tile in today's order.</summary>
    public List<string> ResultTiles { get; set; } = [];
    /// <summary>The canvas's panels top to bottom; empty is today's order.</summary>
    public List<string> PanelOrder { get; set; } = [];
    /// <summary>The canvas's hidden panels (tiles, charge, inspector); empty hides none.</summary>
    public List<string> HiddenPanels { get; set; } = [];
    /// <summary>The inspector on the canvas's right rather than its left.</summary>
    public bool InspectorRight { get; set; }
    /// <summary>The user's saved layouts, one per task.</summary>
    public List<ScreenLayout> Layouts { get; set; } = [];
    /// <summary>The shortcuts the user changed: command id to its keys ("Shift+S", several split by spaces,
    /// "" for none). A command not here keeps its own keys.</summary>
    public Dictionary<string, string> KeyOverrides { get; set; } = [];
    /// <summary>Favourite powders and bullets (<see cref="Favourites"/>), pinned first in the pickers.</summary>
    public List<string> FavPowders { get; set; } = [];
    public List<string> FavBullets { get; set; } = [];
    /// <summary>13.18: Your entries' "Remember my settings". Off: a new start has every filter at
    /// All (the run keeps them anyway: Your entries' DbFilterPrefs).</summary>
    public bool DbFiltersRemember { get; set; }
    /// <summary>13.18: with <see cref="DbFiltersRemember"/>, the unticked groups of each filter ("projectile.mname");
    /// null without it, or with every filter at All. A bad list costs only the filters.</summary>
    public Dictionary<string, List<string>>? DbFilters { get; set; }

    public const int MaxRecent = 12;
    /// <summary>The most engine runs at once a preferences file may ask for (more than any PC's cores today).</summary>
    public const int MaxEngineWorkers = 256;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultFile => System.IO.Path.Combine(AppPaths.DataFolder, "prefs.json");

    /// <summary>How the preferences file was when this one was read. A damaged file is copied to
    /// <see cref="BadCopy"/> and Ogive starts with defaults for what could not be read; a file that could not be opened
    /// at all (locked, no rights) is left alone: it is never written over this run (<see cref="Save"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public PrefsProblem Problem { get; set; }
    /// <summary>The copy of a damaged file, next to it; "" when none was made.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string BadCopy { get; private set; } = "";
    bool _keepFile;

    /// <summary>The largest preferences file read; a real one is a few kilobytes.</summary>
    public const long MaxBytes = 4 << 20;
    const int MaxText = 2000, MaxSpark = 200;
    /// <summary>The farthest a chronograph is taken to stand from the muzzle.</summary>
    public const double MaxChronoDistanceM = 1000;
    /// <summary>A language code as Ogive writes one ("de", "pt-br", "es-419"); anything else is not passed on.</summary>
    static readonly System.Text.RegularExpressions.Regex LanguageCode = new(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8}){0,3}\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 };

    public static Prefs Load(string? file = null)
    {
        file ??= DefaultFile;
        var prefs = new Prefs();
        try
        {
            if (!File.Exists(file)) return prefs;
            byte[]? bytes = null;
            for (int attempt = 0; bytes == null; attempt++)
            {
                try { bytes = BoundedFile.ReadAllBytes(file, MaxBytes); }
                catch (FileTooLargeException) { return prefs.Damaged(file, move: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= 2) { prefs.Problem = PrefsProblem.Unreadable; prefs._keepFile = true; return prefs; }
                    Thread.Sleep(80);   // a scanner or sync tool may hold it for a moment
                }
            }
            if (!prefs.Read(bytes)) prefs.Damaged(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            prefs.Problem = PrefsProblem.Unreadable;
            prefs._keepFile = true;
        }
        return prefs;
    }

    /// <summary>Keeps the damaged file as it is next to itself (prefs.json.bad) and says so through <see cref="Problem"/>.
    /// An oversized one is moved there, not copied (N9); when no copy can be made, the file is left
    /// alone like an unreadable one and never written over this run, since it is then the only copy (N1).</summary>
    Prefs Damaged(string file, bool move = false)
    {
        Problem = PrefsProblem.Damaged;
        try
        {
            BadCopy = file + ".bad";
            if (move) File.Move(file, BadCopy, overwrite: true);
            else File.Copy(file, BadCopy, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BadCopy = "";
            Problem = PrefsProblem.Unreadable;
            _keepFile = true;
        }
        return this;
    }

    /// <summary>Reads what can be read, field by field, so one wrong field costs that field and not the file. False when
    /// anything was wrong: not JSON, not an object, a field of the wrong kind, a value that makes no sense.</summary>
    bool Read(byte[] bytes)
    {
        bool good = true;
        JsonDocument doc;
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            doc = JsonDocument.Parse(reader.ReadToEnd(), Lenient);
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or ArgumentException) { return false; }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var member in doc.RootElement.EnumerateObject())
            {
                var prop = typeof(Prefs).GetProperty(member.Name);
                if (prop is not { CanWrite: true } || prop.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), true).Length > 0) continue;   // a field from a newer Ogive
                try
                {
                    if (prop.PropertyType == typeof(List<RecentLoad>)) { Recent = ReadRecent(member.Value, ref good); continue; }
                    var value = member.Value.Deserialize(prop.PropertyType, Json);
                    if (value == null && Nullable.GetUnderlyingType(prop.PropertyType) == null && prop.PropertyType.IsValueType) { good = false; continue; }
                    if (value == null && prop.PropertyType == typeof(string)) { good = false; continue; }
                    prop.SetValue(this, value);
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NotSupportedException or OverflowException) { good = false; }
            }
        }
        return Sanitize() && good;
    }

    static List<RecentLoad> ReadRecent(JsonElement list, ref bool good)
    {
        var recent = new List<RecentLoad>();
        if (list.ValueKind != JsonValueKind.Array) { good = false; return recent; }
        foreach (var item in list.EnumerateArray())
        {
            try { if (item.Deserialize<RecentLoad>(Json) is { } r) recent.Add(r); else good = false; }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NotSupportedException or OverflowException) { good = false; }
        }
        return recent;
    }

    /// <summary>Puts every value in the range the rest of Ogive relies on. False when something had to be changed.</summary>
    bool Sanitize()
    {
        bool good = true;
        bool Fix(bool ok) { if (!ok) good = false; return ok; }
        string Text(string? v) => v == null ? "" : v.Length > MaxText ? v[..MaxText] : v;
        if (!Fix(Theme is "dark" or "light" or "system")) Theme = "dark";   // "system" follows the system
        if (!Fix(CardPaper is "a4" or "letter")) CardPaper = "a4";
        if (!Fix(double.IsFinite(Bnp1HeatLoss) && Bnp1HeatLoss is >= 0 and <= 1)) Bnp1HeatLoss = 1;
        if (!Fix(double.IsFinite(GroupRingMm) && GroupRingMm is > 0 and <= 1000)) GroupRingMm = 10;
        if (ChronoDistanceM is { } d && !Fix(double.IsFinite(d) && d > 0 && d <= MaxChronoDistanceM)) ChronoDistanceM = null;
        if (!Fix(Language is "" || Language is { Length: <= 35 } && LanguageCode.IsMatch(Language))) Language = "";
        if (!Fix(ImportDevice is { Length: <= 40 })) ImportDevice = "";
        ChosenDatabase = Text(ChosenDatabase);
        LoadsFolder = Text(LoadsFolder);
        if (UpdateShownVersion is not { Length: <= 40 } || UpdateShownVersion.Any(char.IsControl)) UpdateShownVersion = "";
        // Short ids, each once; an id this Ogive does not know (a newer one's lesson) is kept as it is
        LessonsDone = (LessonsDone ?? []).Where(id => id is { Length: > 0 and <= 40 }).Distinct(StringComparer.Ordinal).Take(64).ToList();
        // Short ids, each once, the newest few; an id this Ogive does not know (a newer one's) is kept
        LibraryOpen = (LibraryOpen ?? []).Where(id => id is { Length: > 0 and <= 40 }).Distinct(StringComparer.Ordinal).Take(32).ToList();
        RecentCommands = (RecentCommands ?? []).Where(id => id is { Length: > 0 and <= 80 }).Distinct(StringComparer.Ordinal).Take(8).ToList();
        if (!Fix(MoneyRegion is "" || Money.Region(MoneyRegion) != null)) MoneyRegion = "";
        if (!Fix(EngineWorkers is >= 0 and <= MaxEngineWorkers)) EngineWorkers = 0;
        // Places on a known setup with finite numbers; tile ids short and each once (a newer Ogive's tile is kept)
        Fix(ScreenFit.Clean(WindowPlaces, out var places));
        WindowPlaces = places;
        var tiles = (WallTiles ?? []).Where(ScreenFit.IsId).Distinct(StringComparer.Ordinal).Take(ScreenFit.MaxPlaces).ToList();
        Fix(WallTiles != null && tiles.Count == WallTiles.Count);
        WallTiles = tiles;
        var clean = new List<RecentLoad>();
        foreach (var r in Recent ?? [])
        {
            if (r == null || string.IsNullOrWhiteSpace(r.Path)) { good = false; continue; }
            double F(double v) => double.IsFinite(v) && v >= 0 ? v : 0;   // no load has a negative charge, speed or pressure
            double[] spark = (r.Spark ?? []).Take(MaxSpark).Select(F).ToArray();
            clean.Add(new RecentLoad(Text(r.Path), Text(r.Title), Text(r.Caliber), Text(r.Bullet), Text(r.Powder), F(r.ChargeKg), F(r.VelocityMs), F(r.PressureBar),
                F(r.MaxAllowedBar), spark, r.Opened > DateTime.MinValue ? r.Opened : DateTime.Now));
        }
        if (clean.Count > MaxRecent) { clean.RemoveRange(MaxRecent, clean.Count - MaxRecent); }
        Recent = clean;
        // What the user made their own; a value that makes no sense goes back to today's look
        if (!Fix(double.IsFinite(TextScale) && TextScale is >= Core.TextScale.Min and <= Core.TextScale.Max)) TextScale = 1;
        TextScale = Core.TextScale.Clean(TextScale);
        List<string> Ids(List<string>? list, IEnumerable<string> known)
        {
            if (list == null) { good = false; return []; }
            var ids = list.Where(i => i != null && known.Contains(i)).Distinct().ToList();
            if (ids.Count != list.Count) good = false;
            return ids;
        }
        ResultTiles = Ids(ResultTiles, Core.ResultTiles.Offered);
        PanelOrder = Ids(PanelOrder, CanvasPanels.Order);
        HiddenPanels = Ids(HiddenPanels, CanvasPanels.Hideable);
        var layouts = new List<ScreenLayout>();
        foreach (var l in Layouts ?? [])
        {
            string name = (l?.Name ?? "").Trim();
            if (name.Length > ScreenLayout.MaxName) name = name[..ScreenLayout.MaxName].TrimEnd();
            if (l == null || name.Length == 0 || layouts.Count >= ScreenLayout.MaxLayouts
                || layouts.Any(o => string.Equals(o.Name, name, StringComparison.CurrentCultureIgnoreCase))) { good = false; continue; }
            double? scale = l.TextScale is { } t ? (double.IsFinite(t) ? Core.TextScale.Clean(t) : null) : null;
            layouts.Add(new(name,
                Ids(l.Tiles, Core.ResultTiles.Offered), Ids(l.PanelOrder, CanvasPanels.Order), Ids(l.HiddenPanels, CanvasPanels.Hideable), l.InspectorRight, scale));
        }
        if (Layouts == null || layouts.Count != Layouts.Count) good = false;
        Layouts = layouts;
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, value) in KeyOverrides ?? [])
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 40 || value == null || value.Length > 200 || keys.Count >= 100) { good = false; continue; }
            keys[id] = value;
        }
        if (KeyOverrides == null || keys.Count != KeyOverrides.Count) good = false;
        KeyOverrides = keys;
        // the unit rows this Ogive knows, each once; a row of a newer Ogive is left out (it shows as the all-switch)
        var rows = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (id, imperial) in UnitChoices)
            if (id != null && Core.UnitRows.Known(id)) rows[id] = imperial;
        if (rows.Count != UnitChoices.Count) good = false;
        UnitChoices = rows;
        // Each field's own unit, a unit GMP knows by its stored symbol; anything else is left out
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, symbol) in UnitFields)
            if (!string.IsNullOrWhiteSpace(key) && key.Length <= MaxUnitFieldKey && fields.Count < MaxUnitFields
                && !fields.ContainsKey(key) && UnitCatalog.Find(symbol) is { } unit)
                fields[key] = unit.Symbol;
        if (fields.Count != UnitFields.Count) good = false;   // "gr" for "grain" is fine
        UnitFields = fields;
        var powders = Favourites.Clean(FavPowders);
        var bullets = Favourites.Clean(FavBullets);
        if (FavPowders == null || FavBullets == null || powders.Count != FavPowders.Count || bullets.Count != FavBullets.Count) good = false;
        FavPowders = powders;
        FavBullets = bullets;
        // 13.18: the filters only while Remember is ticked; odd keys or groups are left out
        var filters = DbFiltersRemember ? CleanFilters(DbFilters) : null;
        if (DbFiltersRemember && DbFilters != null && (filters?.Count ?? 0) != DbFilters.Count) good = false;
        DbFilters = filters;
        return good;
    }

    /// <summary>13.18: the most filters kept, groups per filter, and characters per key or group: far above any real list,
    /// so a hand-edited prefs file can't make Your entries slow.</summary>
    public const int MaxFilters = 64, MaxFilterGroups = 2000, MaxFilterText = 200;

    /// <summary>13.18: what <see cref="DbFilters"/> may hold: short keys and groups, each group once, a filter with no
    /// group left out; null for none.</summary>
    public static Dictionary<string, List<string>>? CleanFilters(IReadOnlyDictionary<string, List<string>>? saved)
    {
        if (saved == null) return null;
        var clean = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (key, off) in saved)
        {
            if (clean.Count >= MaxFilters) break;
            if (string.IsNullOrWhiteSpace(key) || key.Length > MaxFilterText || off == null) continue;
            var groups = off.Where(g => g is { Length: <= MaxFilterText }).Distinct(StringComparer.Ordinal).Take(MaxFilterGroups).ToList();
            if (groups.Count > 0) clean[key] = groups;
        }
        return clean.Count > 0 ? clean : null;
    }

    /// <summary>Raised after every Save (written or not), so Make it yours can note a step.</summary>
    public event Action? Saved;

    /// <summary>Raised when the settings could not be written (a folder that is read-only, gone
    /// or full), with why; the shell says so once, so a lost setting is never silent.</summary>
    public event Action<Exception>? SaveFailed;

    public void Save(string? file = null)
    {
        try { SaveFile(file); }
        finally { Saved?.Invoke(); }
    }

    void SaveFile(string? file)
    {
        if (_keepFile) return;   // the file could not be read: what is in it is not ours to replace
        try
        {
            file ??= DefaultFile;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            // GMP's atomic write: a temp name of its own beside the file, so two Ogives
            // saving at once never share one, and no temp file is left when the move fails
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(this, Json), new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveFailed?.Invoke(e); }
    }

    public void Remember(RecentLoad load)
    {
        Recent.RemoveAll(r => string.Equals(r.Path, load.Path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, load);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
    }

    /// <summary>Takes a load off the list (the file is not touched). False when it was not on it.</summary>
    public bool Forget(string path) => Recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>The card of a load from its session and newest result.</summary>
    public static RecentLoad Card(LoadSession s, Simulation? sim)
    {
        double[] spark = [];
        if (sim is { HasNumbers: true } && sim.PressureBar.Length > 1)
        {
            const int n = 40;
            spark = new double[n];
            double t0 = sim.TimeMs[0], t1 = sim.TimeMs[^1];
            int j = 0;
            for (int i = 0; i < n; i++)
            {
                double t = t0 + (t1 - t0) * i / (n - 1);
                while (j < sim.TimeMs.Length - 2 && sim.TimeMs[j + 1] < t) j++;
                double span = sim.TimeMs[j + 1] - sim.TimeMs[j];
                double f = span > 0 ? Math.Clamp((t - sim.TimeMs[j]) / span, 0, 1) : 0;
                spark[i] = sim.PressureBar[j] + (sim.PressureBar[j + 1] - sim.PressureBar[j]) * f;
            }
        }
        string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));
        return new(s.Path ?? "", s.Title, s.Text("caliber", "CaliberName"),
            Join(s.Text("projectile", "mname"), s.Text("projectile", "pname")),
            Join(s.Text("propellant", "mname"), s.Text("propellant", "pname")),
            s.GetBase(Fields.Charge), sim is { HasNumbers: true } ? sim.Result.MuzzleVelocity : 0,
            sim is { HasNumbers: true } ? sim.Result.MaxPressure : 0, sim?.MaxAllowedBar ?? 0, spark, DateTime.Now);
    }
}
