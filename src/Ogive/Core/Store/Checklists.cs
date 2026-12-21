using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>Checklists.json. The user's own step lists for a loading session and for a range day, and each run
/// of one: the day, the batch and which steps were ticked. A run keeps its own copy of the steps, so it still shows what
/// was done after the list is edited. Reminders only: nothing in Ogive waits on a tick, and an unticked step never stops
/// or asks anything. The starter lists are general steps in Ogive's own words, never charges or load data.</summary>
public sealed class ChecklistFile : SideDoc
{
    public List<Checklist> Lists { get; set; } = [];
    public List<ChecklistRun> Runs { get; set; } = [];
}

/// <summary>One list of steps. <see cref="Id"/> is a stable string (32 hex digits).</summary>
public sealed class Checklist : SideRecord
{
    public const string Loading = "loading", Range = "range";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary><see cref="Loading"/> (a loading session) or <see cref="Range"/> (a range day).</summary>
    public string Kind { get; set; } = Loading;
    /// <summary>The day it was made, "yyyy-MM-dd".</summary>
    public string Created { get; set; } = "";
    public List<ChecklistStep> Steps { get; set; } = [];
}

/// <summary>A line of a list: a step to tick, a heading that starts a part of the list (case prep, priming), or the
/// powder-on-bench check, a step that also shows the run's powder.</summary>
public sealed class ChecklistStep : SideRecord
{
    public const string Step = "step", Heading = "heading", Powder = "powder";

    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary><see cref="Step"/>, <see cref="Heading"/> or <see cref="Powder"/>.</summary>
    public string Kind { get; set; } = Step;
}

/// <summary>One run of a list: when, for which batch (and load), and which steps were ticked.</summary>
public sealed class ChecklistRun : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>The list it was started from (it may since have been deleted).</summary>
    public string List { get; set; } = "";
    /// <summary>The list's name and kind when the run was started.</summary>
    public string ListName { get; set; } = "";
    public string Kind { get; set; } = Checklist.Loading;
    /// <summary>The day, "yyyy-MM-dd" (or text the user typed that is not a date).</summary>
    public string Date { get; set; } = "";
    /// <summary>The user's name or number for the ammunition made or fired.</summary>
    public string Batch { get; set; } = "";
    /// <summary>The load the run was for; an empty link when none.</summary>
    public LoadLink Load { get; set; } = new();
    /// <summary>The powder the user has on the bench, for the powder check (the load's own powder when started from it).</summary>
    public string Powder { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<RunStep> Steps { get; set; } = [];
}

/// <summary>A step of a run: the list's line as it was, and whether it was ticked.</summary>
public sealed class RunStep : SideRecord
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";
    public string Kind { get; set; } = ChecklistStep.Step;
    public bool Done { get; set; }
}

public static class Checklists
{
    public const string Name = "checklists";
    public const int Schema = 1;
    public const int MaxLists = 200, MaxSteps = 150, MaxRuns = 5000, MaxText = 300, MaxName = 120, MaxNotes = 4000;

    public static readonly SideKind<ChecklistFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<ChecklistFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    static string Cut(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max];

    static bool GoodKind(string? k) => k is Checklist.Loading or Checklist.Range;

    static string StepKind(string? k) => k is ChecklistStep.Heading or ChecklistStep.Powder ? k : ChecklistStep.Step;

    /// <summary>After every read: no nulls, every list, step and run an id (unique where it must be), kinds known, text
    /// within its length and counts within their limits. A missing or repeated id gets a new one; every other one stays.</summary>
    public static void Tidy(ChecklistFile f)
    {
        f.Lists = (f.Lists ?? []).Where(l => l != null).Take(MaxLists).ToList();
        f.Runs = (f.Runs ?? []).Where(r => r != null).Take(MaxRuns).ToList();
        var ids = new HashSet<string>();
        foreach (var l in f.Lists)
        {
            if (string.IsNullOrWhiteSpace(l.Id) || !ids.Add(l.Id)) { l.Id = NewId(); ids.Add(l.Id); }
            l.Name = Cut(l.Name, MaxName); l.Created = Cut(l.Created, 40);
            if (!GoodKind(l.Kind)) l.Kind = Checklist.Loading;
            var stepIds = new HashSet<string>();
            l.Steps = (l.Steps ?? []).Where(s => s != null).Take(MaxSteps).ToList();
            foreach (var s in l.Steps)
            {
                if (string.IsNullOrWhiteSpace(s.Id) || !stepIds.Add(s.Id)) { s.Id = NewId(); stepIds.Add(s.Id); }
                s.Text = Cut(s.Text, MaxText);
                s.Kind = StepKind(s.Kind);
            }
        }
        ids.Clear();
        foreach (var r in f.Runs)
        {
            if (string.IsNullOrWhiteSpace(r.Id) || !ids.Add(r.Id)) { r.Id = NewId(); ids.Add(r.Id); }
            r.List ??= ""; r.ListName = Cut(r.ListName, MaxName); r.Date = Cut(r.Date, 40); r.Batch = Cut(r.Batch, MaxName);
            r.Powder = Cut(r.Powder, MaxName); r.Notes = Cut(r.Notes, MaxNotes);
            if (!GoodKind(r.Kind)) r.Kind = Checklist.Loading;
            r.Load ??= new();
            r.Load.Path ??= ""; r.Load.Caliber ??= ""; r.Load.Bullet ??= ""; r.Load.Powder ??= ""; r.Load.FileName ??= ""; r.Load.Fingerprint ??= "";
            var stepIds = new HashSet<string>();
            r.Steps = (r.Steps ?? []).Where(s => s != null).Take(MaxSteps).ToList();
            foreach (var s in r.Steps)
            {
                if (string.IsNullOrWhiteSpace(s.Id) || !stepIds.Add(s.Id)) { s.Id = NewId(); stepIds.Add(s.Id); }
                s.Text = Cut(s.Text, MaxText);
                s.Kind = StepKind(s.Kind);
                if (s.Kind == ChecklistStep.Heading) s.Done = false;
            }
        }
    }

    /// <summary>A file that does not read as a whole: keeps every list and run that reads on its own.</summary>
    static ChecklistFile? Salvage(JsonElement root)
    {
        var f = new ChecklistFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        Take(root, "lists", f.Lists);
        Take(root, "runs", f.Runs);
        return f.Lists.Count + f.Runs.Count > 0 ? f : null;
    }

    static void Take<T>(JsonElement root, string name, List<T> into) where T : class
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
        foreach (var item in arr.EnumerateArray())
        {
            try { if (item.Deserialize<T>(SideStore.Json) is { } x) into.Add(x); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
    }

    // ── lists and runs ───────────────────────────────────────────────────────────────────────────────────────

    public static Checklist? FindList(ChecklistFile f, string id) => f.Lists.FirstOrDefault(l => l.Id == id);
    public static ChecklistRun? FindRun(ChecklistFile f, string id) => f.Runs.FirstOrDefault(r => r.Id == id);

    public static ChecklistStep NewStep(string text, string kind = ChecklistStep.Step) => new() { Id = NewId(), Text = Cut(text, MaxText), Kind = StepKind(kind) };

    /// <summary>A new run of <paramref name="list"/>: its steps copied as they are now, none ticked; the powder from the
    /// load's link when one is given.</summary>
    public static ChecklistRun StartRun(Checklist list, string date, LoadLink? load) => new()
    {
        Id = NewId(),
        List = list.Id,
        ListName = list.Name,
        Kind = list.Kind,
        Date = date,
        Load = load ?? new(),
        Powder = Cut(load?.Powder, MaxName),
        Steps = list.Steps.Select(s => new RunStep { Id = s.Id, Text = s.Text, Kind = s.Kind }).ToList(),
    };

    /// <summary>The steps a run can tick (headings are not ticked).</summary>
    public static int Tickable(ChecklistRun r) => r.Steps.Count(s => s.Kind != ChecklistStep.Heading);
    public static int Ticked(ChecklistRun r) => r.Steps.Count(s => s.Kind != ChecklistStep.Heading && s.Done);

    /// <summary>The runs of a load, oldest first: by its path, or else by its identity (the load was moved).</summary>
    public static IReadOnlyList<ChecklistRun> RunsFor(ChecklistFile f, LoadLink load)
    {
        var byPath = f.Runs.Where(r => r.Load.Path.Length > 0 && BrassLots.PathComparer.Equals(r.Load.Path, load.Path)).ToList();
        if (byPath.Count > 0) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        return f.Runs.Where(r => r.Load.Path.Length > 0 && LoadLinks.FingerprintOf(r.Load) == fp).ToList();
    }

    /// <summary>Moves a step of a list one place up (−1) or down (+1); false at either end.</summary>
    public static bool Move(Checklist l, string stepId, int by)
    {
        int i = l.Steps.FindIndex(s => s.Id == stepId), j = i + by;
        if (i < 0 || j < 0 || j >= l.Steps.Count) return false;
        (l.Steps[i], l.Steps[j]) = (l.Steps[j], l.Steps[i]);
        return true;
    }

    // ── starter lists ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The loading-session starter, in the language's words: parts as headings, one powder check. General steps
    /// for the user to change; never a charge or other load data.</summary>
    public static Checklist StarterLoading(string created, Func<string, string> t) => Starter(Checklist.Loading, t("Checklists.Starter.LoadingName"), created, t,
    [
        ("Prep", ChecklistStep.Heading), ("Prep1", null), ("Prep2", null), ("Prep3", null), ("Prep4", null), ("Prep5", null),
        ("Prime", ChecklistStep.Heading), ("Prime1", null), ("Prime2", null), ("Prime3", null),
        ("Charge", ChecklistStep.Heading), ("Charge1", ChecklistStep.Powder), ("Charge2", null), ("Charge3", null), ("Charge4", null),
        ("Seat", ChecklistStep.Heading), ("Seat1", null), ("Seat2", null), ("Seat3", null),
        ("Final", ChecklistStep.Heading), ("Final1", null), ("Final2", null), ("Final3", null), ("Final4", null),
    ]);

    /// <summary>The range-day starter: a packing list and the chronograph set-up.</summary>
    public static Checklist StarterRange(string created, Func<string, string> t) => Starter(Checklist.Range, t("Checklists.Starter.RangeName"), created, t,
    [
        ("Pack", ChecklistStep.Heading), ("Pack1", null), ("Pack2", null), ("Pack3", null), ("Pack4", null), ("Pack5", null), ("Pack6", null), ("Pack7", null),
        ("Chrono", ChecklistStep.Heading), ("Chrono1", null), ("Chrono2", null), ("Chrono3", null), ("Chrono4", null),
        ("Bench", ChecklistStep.Heading), ("Bench1", null), ("Bench2", null), ("Bench3", null),
        ("Leave", ChecklistStep.Heading), ("Leave1", null), ("Leave2", null),
    ]);

    /// <summary>Every key the starters use (tests check each is in every language).</summary>
    public static IEnumerable<string> StarterKeys()
    {
        var keys = new List<string>();
        StarterLoading("", k => { keys.Add(k); return k; });
        StarterRange("", k => { keys.Add(k); return k; });
        return keys;
    }

    static Checklist Starter(string kind, string name, string created, Func<string, string> t, (string Key, string? Kind)[] lines) => new()
    {
        Id = NewId(),
        Name = Cut(name, MaxName),
        Kind = kind,
        Created = created,
        Steps = lines.Select(x => NewStep(t("Checklists.Starter." + x.Key), x.Kind ?? ChecklistStep.Step)).ToList(),
    };
}
