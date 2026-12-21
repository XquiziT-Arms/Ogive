using System.Xml.Linq;
using Grt.Core;

namespace Ogive.Core;

/// <summary>One line of a field-by-field comparison: the part of the load, how it is in each, and whether it differs.</summary>
public sealed record DiffRow(string Label, string Before, string After, bool Changed);

/// <summary>One line of a comparison of two or more loads: the part of the load, how it is in each (in order), and whether
/// any differs from the first.</summary>
public sealed record CompareRow(string Label, IReadOnlyList<string> Values, bool Changed);

/// <summary>Two versions of a load (or two to four loads), field by field. Every load is read with GMP's own load
/// reader (<see cref="GrtLoadFile"/>); the names (cartridge, bullet, powder), every input the canvas edits
/// (<see cref="Fields.All"/>, shown in the user's display units), the text inputs, and the load's notes, measured shots,
/// photos and shot groups, as counts with a mark when their content differs. Nothing here is a judgement of a load.</summary>
public static class LoadDiff
{
    public static IReadOnlyList<DiffRow> Of(LoadDocument a, LoadDocument b, UnitSet units, bool onlyChanged = false) =>
        Table([a, b], units, onlyChanged).Select(r => new DiffRow(r.Label, r.Values[0], r.Values[1], r.Changed)).ToList();

    /// <summary>The loads side by side, row by row (the first is the one the others are measured against).</summary>
    public static IReadOnlyList<CompareRow> Table(IReadOnlyList<LoadDocument> docs, UnitSet units, bool onlyChanged = false)
    {
        var rows = new List<CompareRow>();
        var ids = docs.Select(d => Store.LoadLinks.IdentityOf(d, "")).ToList();
        Text(rows, Loc.T("Kinds.One.caliber"), ids.Select(i => i.Caliber).ToList());
        Text(rows, Loc.T("Kinds.One.projectile"), ids.Select(i => i.Bullet).ToList());
        Text(rows, Loc.T("Kinds.One.propellant"), ids.Select(i => i.Powder).ToList());
        foreach (var f in Fields.All)
        {
            var values = docs.Select(d => LoadEdit.GetBase(d, f)).ToList();
            bool same = values.All(v => v.Equals(values[0]) || (!double.IsFinite(v) && !double.IsFinite(values[0])));
            rows.Add(new(f.FullLabel, values.Select(v => Show(v, f, units)).ToList(), !same));
        }
        foreach (var t in new[] { Fields.RifleName, Fields.Primer, Fields.Brass })
            Text(rows, t.Label, docs.Select(d => d.Get(t.Section, t.Name) ?? "").ToList());
        var tabs = docs.Select(LoadAppendix.Read).ToList();
        var xml = docs.Select(Tabs).ToList();
        Count(rows, "YourData.Diff.Notes", tabs.Select(t => t.OfType<NoteTab>().Count()).ToList(), xml, "note", "notes");
        Count(rows, "YourData.Diff.Shots", tabs.Select(t => t.OfType<MeasurementTab>().Sum(m => m.Charges.Sum(c => c.Shots.Count))).ToList(), xml, "measurement");
        Count(rows, "YourData.Diff.Photos", tabs.Select(t => t.OfType<GalleryTab>().Sum(g => g.Items.Count)).ToList(), xml, "gallery");
        Count(rows, "YourData.Diff.Groups", tabs.Select(t => t.OfType<ShotGroupTab>().Count()).ToList(), xml, "shotgroup");
        return onlyChanged ? rows.Where(r => r.Changed).ToList() : rows;
    }

    /// <summary>A value as the inspector shows it: in the user's display unit with its symbol, or a choice's name.</summary>
    public static string Show(double baseValue, FieldDef f, UnitSet units)
    {
        if (!double.IsFinite(baseValue)) return "—";
        if (f.Quantity is null)
        {
            if (f.Choices is { } names && baseValue >= 0 && baseValue < names.Count && baseValue == Math.Floor(baseValue)) return names[(int)baseValue];
            string n = Format.Number(baseValue, f.Decimals);
            return f.PlainUnit.Length > 0 ? n + " " + f.PlainUnit : n;
        }
        var unit = Format.UnitOf(f, units);
        return Format.In(baseValue, unit) + " " + Format.Label(unit);
    }

    static void Text(List<CompareRow> rows, string label, IReadOnlyList<string> values) =>
        rows.Add(new(label, values.Select(Shown).ToList(), values.Any(v => !string.Equals(v.Trim(), values[0].Trim(), StringComparison.Ordinal))));

    static string Shown(string s) => s.Trim().Length > 0 ? s.Trim() : "—";

    static List<XElement> Tabs(LoadDocument d) =>
        d.Snapshot().Root?.Element("InnerBallistikInput")?.Element("appendix")?.Elements().ToList() ?? [];

    static void Count(List<CompareRow> rows, string key, IReadOnlyList<int> counts, IReadOnlyList<List<XElement>> xml, params string[] names)
    {
        var parts = xml.Select(x => x.Where(e => names.Contains(e.Name.LocalName, StringComparer.OrdinalIgnoreCase)).ToList()).ToList();
        bool changed = false;
        var shown = new List<string>();
        for (int i = 0; i < counts.Count; i++)
        {
            bool same = parts[i].Count == parts[0].Count && parts[i].Zip(parts[0]).All(p => XNode.DeepEquals(p.First, p.Second));
            string s = counts[i].ToString(Loc.Culture);
            if (!same && counts[i] == counts[0]) s = Loc.F("YourData.Diff.CountChanged0", s);
            changed |= !same || counts[i] != counts[0];
            shown.Add(s);
        }
        rows.Add(new(Loc.T(key), shown, changed));
    }
}
