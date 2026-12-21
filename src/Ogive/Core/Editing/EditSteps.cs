using System.Text.Json;
using Grt.Core;

namespace Ogive.Core.Editing;

/// <summary>One step in an edit history: what it changed, in words, and when.</summary>
public sealed record EditStep(string What, DateTime When);

/// <summary>Anything with its own undo that the Edit history sheet lists: an open load, a sheet's side file,
/// Make it yours, the barrel planner. <see cref="Done"/> is oldest first (the last one is the next undo);
/// <see cref="Undone"/> is the next redo first.</summary>
public sealed class EditOwner(string key, string name, Func<IReadOnlyList<EditStep>> done, Func<IReadOnlyList<EditStep>> undone,
    Action undo, Action redo)
{
    public string Key { get; } = key;
    public string Name { get; } = name;
    public IReadOnlyList<EditStep> Done => done();
    public IReadOnlyList<EditStep> Undone => undone();
    public void Undo() => undo();
    public void Redo() => redo();

    /// <summary>Undoes or redoes until <paramref name="doneCount"/> steps are done (0: back to the start of the
    /// history). Stops early when a step does not move (a write that failed), so it never loops.</summary>
    public void GoTo(int doneCount)
    {
        for (int guard = 0; guard < 1000; guard++)
        {
            int now = Done.Count;
            if (now == doneCount) return;
            if (now > doneCount) Undo(); else Redo();
            if (Done.Count == now) return;
        }
    }
}

/// <summary>A side file's undo with the words of each step (<see cref="Store.SideBook{T}"/>).</summary>
public interface ISideSteps
{
    string KindName { get; }
    IReadOnlyList<EditStep> DoneSteps { get; }
    IReadOnlyList<EditStep> UndoneSteps { get; }
    bool Undo();
    bool Redo();
}

/// <summary>The words for a step. A side file's step says what records were added, changed or removed (by the
/// record's name when it has one); a load's step names the inputs that changed, as the inspector labels them.</summary>
public static class StepWords
{
    static readonly string[] NameProps = ["Name", "Title", "Label", "Product", "Powder", "Cartridge", "Id"];

    /// <summary>What changed between two side-file snapshots (UTF-8 JSON of the same kind).</summary>
    public static string OfSide(byte[] before, byte[] after)
    {
        try
        {
            using var a = JsonDocument.Parse(before);
            using var b = JsonDocument.Parse(after);
            if (a.RootElement.ValueKind != JsonValueKind.Object || b.RootElement.ValueKind != JsonValueKind.Object) return Loc.T("Editing.Changed");
            int added = 0, removed = 0, changed = 0;
            string? name = null;
            var props = new HashSet<string>();
            foreach (var p in a.RootElement.EnumerateObject()) props.Add(p.Name);
            foreach (var p in b.RootElement.EnumerateObject()) props.Add(p.Name);
            foreach (var prop in props)
            {
                a.RootElement.TryGetProperty(prop, out var x);
                b.RootElement.TryGetProperty(prop, out var y);
                if (x.ValueKind == JsonValueKind.Array || y.ValueKind == JsonValueKind.Array)
                {
                    var xs = Items(x);
                    var ys = Items(y);
                    var xKeys = xs.Select(KeyOf).ToList();
                    var yKeys = ys.Select(KeyOf).ToList();
                    for (int i = 0; i < ys.Count; i++)
                    {
                        int at = xKeys.IndexOf(yKeys[i]);
                        if (at < 0) { added++; name ??= NameOf(ys[i]); continue; }
                        if (xs[at].GetRawText() != ys[i].GetRawText()) { changed++; name ??= NameOf(ys[i]); }
                        xKeys[at] = "\0";
                    }
                    for (int i = 0; i < xKeys.Count; i++)
                        if (xKeys[i] != "\0") { removed++; name ??= NameOf(xs[i]); }
                }
                else if (x.ValueKind == JsonValueKind.Undefined || y.ValueKind == JsonValueKind.Undefined || x.GetRawText() != y.GetRawText())
                    changed++;
            }
            string who = name is { Length: > 0 } n ? Short(n) : "";
            if (added > 0 && removed == 0 && changed == 0) return who.Length > 0 ? Loc.F("Editing.AddedName", who) : Loc.T("Editing.Added");
            if (removed > 0 && added == 0 && changed == 0) return who.Length > 0 ? Loc.F("Editing.RemovedName", who) : Loc.T("Editing.Removed");
            return who.Length > 0 ? Loc.F("Editing.ChangedName", who) : Loc.T("Editing.Changed");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return Loc.T("Editing.Changed");
        }
    }

    static List<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : [];

    // a record is the same record by its id when it has one, else by its whole text
    static string KeyOf(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object && Prop(e, "Id") is { } id && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } s)
            return "id:" + s;
        return "raw:" + e.GetRawText();
    }

    static string? NameOf(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.String) return e.GetString();
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in NameProps)
            if (p != "Id" && Prop(e, p) is { } v && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
        return null;
    }

    // side files write camelCase names ("id", "name"); records from older files may not
    static JsonElement? Prop(JsonElement e, string name)
    {
        foreach (var p in e.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    static string Short(string s)
    {
        s = s.ReplaceLineEndings(" ").Trim();
        return s.Length <= 40 ? s : s[..39] + "…";
    }

    /// <summary>The words for a load's step from the inputs it changed (section and name, as GMP raises them).</summary>
    public static string OfLoad(IReadOnlyList<(string Section, string Name)> fields)
    {
        var labels = new List<string>();
        foreach (var (section, name) in fields)
        {
            string label = LabelOf(section, name);
            if (!labels.Contains(label)) labels.Add(label);
        }
        if (labels.Count == 0) return Loc.T("Editing.LoadChanged");
        return labels.Count == 1 ? labels[0] : Loc.F("Editing.AndMore", labels[0], Format.Number(labels.Count - 1, 0));
    }

    static string LabelOf(string section, string name)
    {
        if (section.Length == 0) return Loc.T("Editing.LoadChanged");
        if (Grt.Core.Measured.IsMark(name)) name = Grt.Core.Measured.Owner(name);   // A verify mark's step names its input
        if (name.Length > 0 && Fields.All.FirstOrDefault(f => f.Section.Equals(section, StringComparison.OrdinalIgnoreCase)
                && f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } f)
            return f.FullLabel;
        if (section.Equals("appendix", StringComparison.OrdinalIgnoreCase)) return Loc.T("Editing.Appendix");
        string kind = "Kinds.One." + section.ToLowerInvariant();
        return Loc.Has(kind) ? Loc.T(kind) : Loc.T("Editing.LoadChanged");
    }
}
