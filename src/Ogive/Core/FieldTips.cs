namespace Ogive.Core;

/// <summary>The hover tip of a canvas input: its full name, GMP's help sentence for it and the unit it is shown in.
/// The texts are Ogive's <c>Tips.*</c> keys, taken from GMP's own locale wording so every language reads it.</summary>
public static class FieldTips
{
    public static string NameKey(FieldDef f) => $"Tips.Name.{f.Section}.{f.Name}";
    public static string HelpKey(FieldDef f) => $"Tips.Help.{f.Section}.{f.Name}";

    /// <summary>The input's full name ("Case capacity (H2O)").</summary>
    public static string Name(FieldDef f) => Loc.T(NameKey(f));
    /// <summary>What the input is, in a sentence or two.</summary>
    public static string Help(FieldDef f) => Loc.T(HelpKey(f));

    /// <summary>The tip: name, help, its glossary entry and "Unit: …" on their own lines; no unit line when the input has none (a
    /// choice, a plain ratio).</summary>
    public static string Of(FieldDef f, string unit)
    {
        var lines = new List<string> { Name(f), Help(f) };
        if (Glossary.TipLine(f) is { } gloss) lines.Add(gloss);   // The glossary entry, opened with F1
        if (unit.Trim().Length > 0) lines.Add(Loc.F("Tips.Unit", unit));
        return string.Join("\n", lines);
    }

    /// <summary>The tip of a text input (the primer, the brass, the rifle's name): its full name and help; it has no unit.</summary>
    public static string Of(TextDef t) => Loc.T($"Tips.Name.{t.Section}.{t.Name}") + "\n" + Loc.T($"Tips.Help.{t.Section}.{t.Name}");
}
