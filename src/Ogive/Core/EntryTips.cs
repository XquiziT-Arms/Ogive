using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>The hover tip of a text box in Your entries (and the entry sheet): its name and a sentence of what it is,
/// as the inspector's boxes have (<see cref="FieldTips"/>). The sentences are GMP's own descriptions of the column
/// (its <c>LoadDescriptions</c>, "bullet manufacturer", "powder date, lot or ID", the Cartridge Designer's labels),
/// put in Ogive's words under <c>Entries.Tip.*</c>; a number's tip is its name, its group and its unit.</summary>
public static class EntryTips
{
    /// <summary>The tip of the maker, name or lot box of a table (GMP's table names; the texts say "bullet" for its
    /// <c>projectile</c>). A box a table does not have gets its name alone.</summary>
    public static string Of(string table, string box)
    {
        string kind = table == "projectile" ? "bullet" : table;
        return box switch
        {
            "maker" => Help(Loc.T("Entries.Maker"), "Entries.Tip.Maker." + kind),
            "lot" => Help(Loc.T("Entries.Lot"), "Entries.Tip.Lot." + kind),
            _ => Help(Loc.T(table == "caliber" ? "Entries.CartridgeName" : "Entries.Name"), "Entries.Tip.Name." + kind),
        };
    }

    static string Help(string name, string helpKey) => Loc.Has(helpKey) ? Join(name, Loc.T(helpKey)) : name;

    /// <summary>The tip of one of the other columns.</summary>
    public static string Of(EntryExtra x, UnitSet units)
    {
        if (EntryExtras.IsNumber(x))
        {
            var lines = new List<string> { x.Label };
            if (x.GroupTitle.Length > 0) lines.Add(x.GroupTitle);
            if (EntryExtras.UnitLabel(x, units) is { Length: > 0 } unit) lines.Add(Loc.F("Tips.Unit", unit));
            return string.Join("\n", lines);
        }
        string tip = Help(x.Label, "Entries.Tip." + x.Column);
        return x.Kind == CaliberValueKind.Date ? tip + "\n" + Loc.F("Entries.Tip.DateType", EntryDates.Example(Loc.Culture)) : tip;
    }

    static string Join(string name, string help) => name + "\n" + help;
}
