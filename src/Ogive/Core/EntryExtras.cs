using System.Globalization;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>A column of a user entry that Ogive shows as it is stored, beside the load inputs the entry fills: a
/// cartridge's drawing dimensions and details, a bullet's or powder's notes, a bullet's UBCS.</summary>
/// <param name="Column">The column of GMP's table.</param>
/// <param name="Section">"notes", "details", "cartridge" or "chamber" (the order they are shown in).</param>
/// <param name="Group">GMP's group inside the section (a cartridge's "Neck"); "" for none.</param>
/// <param name="Kind">GMP's kind of value: what unit it is stored in.</param>
public sealed record EntryExtra(string Column, string Section, string Group, CaliberValueKind Kind, bool Multiline = false)
{
    /// <summary>The label: a plain word in the language in use, or for a drawing dimension GMP's own symbol.</summary>
    public string Label => Kind is CaliberValueKind.Text or CaliberValueKind.Date ? Loc.T("Entries.Col." + Column) : Symbol;
    /// <summary>GMP's row label: the column, and for a chamber column its second "_" field ("c_alpha1" is "alpha1").</summary>
    public string Symbol => Column.StartsWith("c_", StringComparison.Ordinal) ? Column[2..].TrimEnd('_') : Column;
    public string SectionTitle => Loc.T("Entries.Section." + Section);
    public string GroupTitle => Group.Length == 0 ? "" : Loc.T("Entries.Group." + Group);
}

/// <summary>Which of an entry's other columns Ogive edits, and how a number in one is shown and read. Everything
/// here is GMP's: the columns and groups are the Cartridge Designer's (<see cref="CaliberFields"/>), the notes are
/// its <c>descr</c> column, and a number is stored in GMP's own unit (mm, bar, J, mm², grain H2O, degrees) whatever
/// unit is shown. A column that is not touched keeps its text to the letter (<see cref="UserEntryEdit"/>).</summary>
public static class EntryExtras
{
    /// <summary>The columns a caliber's load inputs already fill (<c>DbEntry</c>'s map), so they are not listed twice.</summary>
    static readonly HashSet<string> Inputs = new(StringComparer.Ordinal) { "cipname", "Pmax", "G1", "sebert", "L3", "L6", "V", "c_Q" };
    /// <summary>The stamps GMP writes itself on every save.</summary>
    static readonly HashSet<string> Stamps = new(StringComparer.Ordinal) { "cby", "mby" };

    public static IReadOnlyList<EntryExtra> Of(string table)
    {
        if (table == "projectile")
            return [new("gUBCS", "details", "", CaliberValueKind.Text), new("descr", "notes", "", CaliberValueKind.Text, true)];
        if (table == "propellant") return [new("descr", "notes", "", CaliberValueKind.Text, true)];
        if (table != "caliber") return [];
        var list = new List<EntryExtra>();
        foreach (var f in CaliberFields.All)
        {
            if (Inputs.Contains(f.Column) || Stamps.Contains(f.Column)) continue;
            string section = f.Tab switch { CaliberTab.General => f.Column == "descr" ? "notes" : "details", CaliberTab.Cartridge => "cartridge", _ => "chamber" };
            list.Add(new(f.Column, section, f.Column == "descr" ? "" : f.Group, f.Kind, f.Column == "descr"));
        }
        string[] order = ["details", "cartridge", "chamber", "notes"];
        return list.OrderBy(e => Array.IndexOf(order, e.Section)).ToList();   // stable: GMP's order inside a section
    }

    public static bool IsNumber(EntryExtra e) => e.Kind is not (CaliberValueKind.Text or CaliberValueKind.Date);

    /// <summary>The unit a value is shown in and the one it is stored in; null for angles, plain numbers and text.
    /// GMP's <c>CaliberRowViewModel.Units</c>.</summary>
    public static (UnitDef Shown, UnitDef Stored)? Units(EntryExtra e, UnitSet units) => e.Kind switch
    {
        CaliberValueKind.Length => (units[e.Column, Quantity.Length], UnitCatalog.Millimetre),
        CaliberValueKind.Pressure => (units[e.Column, Quantity.Pressure], UnitCatalog.Bar),
        CaliberValueKind.Energy => (units[e.Column, Quantity.Energy], UnitCatalog.Joule),
        CaliberValueKind.Area => (units[e.Column, Quantity.Area], UnitCatalog.SquareMillimetre),
        CaliberValueKind.Volume => (units[e.Column, Quantity.Volume], UnitCatalog.GrainH2O),
        _ => null,
    };

    /// <summary>The unit written after the number.</summary>
    public static string UnitLabel(EntryExtra e, UnitSet units) =>
        Units(e, units) is var (shown, _) ? Format.Label(shown) : e.Kind == CaliberValueKind.Angle ? "°" : "";

    /// <summary>The stored text as shown: a number converted to the shown unit (GMP's <c>CaliberRowViewModel.Format</c>
    /// decimals: the unit's own, four for inches, two for degrees); text and anything unreadable as it is.</summary>
    public static string Show(EntryExtra e, string raw, UnitSet units)
    {
        // a year of 1900 or before is GMP's "no date" (ReloadingDb shows it as unknown): shown empty, kept as stored
        if (e.Kind == CaliberValueKind.Date) return EntryDates.Parse(raw) is { Year: <= 1900 } ? "" : EntryDates.Show(raw, Loc.Culture);
        if (!IsNumber(e) || raw.Trim().Length == 0 || !Format.TryParse(raw, CultureInfo.InvariantCulture, out var v)) return raw;
        if (Units(e, units) is var (shown, stored))
            return shown.FromBase(stored.ToBase(v)).ToString("F" + (shown == UnitCatalog.Inch ? 4 : shown.Decimals), Loc.Culture);
        return v.ToString(e.Kind == CaliberValueKind.Angle ? "F2" : "0.############", Loc.Culture);
    }

    /// <summary>The text to store for what was typed (GMP's <c>CartridgeDesignerViewModel.Store</c>): text as typed; a
    /// number converted from the shown unit and rounded to 12 decimals; blank stays blank. Null: not a number.</summary>
    public static string? Store(EntryExtra e, string text, UnitSet units)
    {
        if (e.Kind == CaliberValueKind.Date) return EntryDates.Store(text, Loc.Culture) ?? text;   // not a date: kept as typed, as GMP keeps text
        if (!IsNumber(e)) return text;
        var t = text.Trim();
        if (t.Length == 0) return "";
        if (!Format.TryParse(t, out var v)) return null;
        double d = Units(e, units) is var (shown, stored) ? stored.FromBase(shown.ToBase(v)) : v;
        return LoadDocument.Format(Math.Round(d, 12));
    }
}
