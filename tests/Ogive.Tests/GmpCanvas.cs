using System.Xml.Linq;
using Grt.App.Fields;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Tests;

/// <summary>GMP's canvas typing a length into a load, transcribed from its app (GMP's view models need its UI, so
/// Ogive's tests cannot run <c>DocumentViewModel</c> itself): <c>FieldViewModel.SetBase</c> writes stored =
/// unit.FromBase(value) in the unit <c>FileUnits.Of</c> picks (GMP's own code, compiled from its checkout), and
/// <c>DocumentViewModel</c>'s links follow: the seating depth moves the OAL (<c>OalFromSeating</c>), the OAL moves the
/// seating depth (<c>SeatFromOal</c>), each = projectile length + case length − the other, then <c>CbtoFromSeating</c>.
/// Used to hold Ogive's <c>LoadEdit</c> to GMP's numbers without leaning on Ogive's own code.</summary>
static class GmpCanvas
{
    public static XDocument Typed(XDocument xml, string section, string name, double value)
    {
        var doc = new LoadDocument(new XDocument(xml));
        Type(doc, section, name, value);
        return doc.Snapshot();
    }

    public static void Type(LoadDocument doc, string section, string name, double value)
    {
        SetBase(doc, section, name, value);
        if ((section, name) == ("projectile", "gdepth")) Link(doc, ("caliber", "oal"), ("projectile", "gdepth"));
        else if ((section, name) is ("caliber", "oal") or ("projectile", "glen") or ("caliber", "caselen"))
            Link(doc, ("projectile", "gdepth"), ("caliber", "oal"));
    }

    static UnitDef? Unit(LoadDocument doc, string section, string name) =>
        FileUnits.Of(GrtLoad.ReadsUnit(section, name) ? doc.UnitOf(section, name) : null, "mm");

    public static double Base(LoadDocument doc, string section, string name) =>
        Unit(doc, section, name) is { } u ? u.ToBase(doc.GetNumber(section, name)) : doc.GetNumber(section, name);

    static void SetBase(LoadDocument doc, string section, string name, double v)
    {
        var unit = Unit(doc, section, name);
        doc.SetNumber(section, name, unit is { } u ? u.FromBase(v) : v, unit?.Symbol ?? "mm");
    }

    static void Link(LoadDocument doc, (string Section, string Name) target, (string Section, string Name) from)
    {
        double glen = Base(doc, "projectile", "glen"), caselen = Base(doc, "caliber", "caselen"),
            known = Base(doc, from.Section, from.Name), value = glen + caselen - known;
        if (glen > 0 && caselen > 0 && known > 0 && value > 0) SetBase(doc, target.Section, target.Name, value);
        double depth = Base(doc, "projectile", "gdepth"), cbto = Base(doc, "projectile", "cbto"), bbto = Base(doc, "projectile", "bbto"),
            toCbto = caselen - depth + bbto;
        if (caselen > 0 && depth > 0 && cbto > 0 && bbto > 0 && toCbto > 0) SetBase(doc, "projectile", "cbto", toCbto);
    }
}
