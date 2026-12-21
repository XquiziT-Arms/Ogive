using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Paper;

/// <summary>What a load says, as the paper pages print it: every value read from the load's own
/// inputs (GMP's stored units) and shown in the user's units, "" for a value the load does not hold. Nothing here is
/// a value Ogive chose or a database entry: only the load the user made.</summary>
internal sealed record PaperLoad(LoadIdentity Id, string Weight, string Charge, string Primer, string Brass, string Oal,
    string CaseVolume, string Barrel, string Twist, string Temperature, string RifleName)
{
    public static PaperLoad Of(LoadSession s, UnitSet units) => Of(s.Doc, s.Path ?? "", units);

    public static PaperLoad Of(LoadDocument doc, string path, UnitSet units)
    {
        string Of(FieldDef f, int? decimals = null)
        {
            double v = LoadEdit.GetBase(doc, f);
            var u = Format.UnitOf(f, units);
            return v > 0 && double.IsFinite(v) ? Format.In(v, u, decimals) + " " + Format.Label(u) : "";
        }
        string Text(TextDef t) => (doc.Get(t.Section, t.Name) ?? "").Trim();
        double kg = LoadEdit.GetBase(doc, Fields.Charge);
        string charge = kg > 0 && double.IsFinite(kg) ? Format.Charge(kg, units) + " " + Format.Label(Format.ChargeUnit(units)) : "";
        double t = LoadEdit.GetBase(doc, Fields.Temperature);
        var tu = Format.UnitOf(Fields.Temperature, units);
        string temp = double.IsFinite(t) ? Format.In(t, tu, 0) + " " + Format.Label(tu) : "";
        return new(LoadLinks.IdentityOf(doc, path), Of(Fields.BulletWeight), charge, Text(Fields.Primer), Text(Fields.Brass),
            Of(Fields.Oal), Of(Fields.CaseVolume), Of(Fields.BarrelLength), Of(Fields.Twist), temp, Text(Fields.RifleName));
    }

    /// <summary>The bullet's name with its weight.</summary>
    public string Bullet => string.Join(" ", new[] { Id.Bullet, Weight }.Where(x => x.Trim().Length > 0));

    /// <summary>The load's name for a heading: its cartridge, else the file's name.</summary>
    public string Heading(string title) => Id.Caliber.Trim().Length > 0 ? Id.Caliber.Trim() : title;
}
