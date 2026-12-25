using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>What a flag is about.</summary>
public static class TypoKinds
{
    /// <summary>A decimal point slipped (4.15 for 41.5): ten times the number, or a tenth of it, is in the usual range.</summary>
    public const string Decimal = "decimal";
    /// <summary>Inches and millimetres mixed up.</summary>
    public const string Inch = "inch";
    /// <summary>Grains and grams mixed up.</summary>
    public const string Grain = "grain";
    /// <summary>Grains of water and cubic centimetres mixed up (a case capacity).</summary>
    public const string Water = "water";
    /// <summary>Far outside the usual range for the cartridge or the bullet in the database, with no slip that explains it.</summary>
    public const string Range = "range";
    /// <summary>A charge that can't fit the case (GMP's own "too much powder" check).</summary>
    public const string Fit = "fit";
    /// <summary>A charge that fills far less of the case than loads do.</summary>
    public const string Low = "low";
    /// <summary>The cartridge is longer than the magazine (the Bullets sheet's magazine length).</summary>
    public const string Magazine = "magazine";
    /// <summary>The bullet sits in the lands (the barrel log's distance to the lands).</summary>
    public const string Lands = "lands";
    /// <summary>The model estimate's peak pressure is above the cartridge's maximum in the database.</summary>
    public const string Pressure = "pressure";
    /// <summary>The load's pressure limit is above the cartridge's maximum in the database.</summary>
    public const string Limit = "limit";

    public static readonly IReadOnlyList<string> All = [Decimal, Inch, Grain, Water, Range, Fit, Low, Magazine, Lands, Pressure, Limit];
}

/// <summary>One likely typo. Values are in GMP's base units (m, kg, m³, m², bar). <see cref="Stamp"/> is the stored text of
/// what the flag rests on: a "checked, it's right" mark holds while the stamp is the same, and the flag comes back when it
/// changes. A flag only says why; it never changes a value and never gives a value to use.</summary>
public sealed record TypoFlag(string Kind, FieldDef Field, string Stamp)
{
    /// <summary>The value as the load has it.</summary>
    public double Value { get; init; }
    /// <summary>What the value would be if the slip were put right (a slip kind only).</summary>
    public double? Meant { get; init; }
    /// <summary>The usual range the value is held against (a range or a slip kind).</summary>
    public double Low { get; init; }
    public double High { get; init; }
    /// <summary>The database's value, the magazine length or the distance to the lands.</summary>
    public double? Reference { get; init; }
    /// <summary>The cartridge or bullet the range is from, or the barrel the lands are from.</summary>
    public string Source { get; init; } = "";
    /// <summary>The cartridge's standard in the database (CIP, SAAMI), or "".</summary>
    public string Standard { get; init; } = "";
    /// <summary>GMP's load ratio (the case fill) for a charge flag, and at the meant charge (a GMP run at that charge).</summary>
    public double? Fill { get; init; }
    public double? MeantFill { get; init; }

    /// <summary>What a mark is kept under: the kind and the field.</summary>
    public string Key => $"{Kind}|{Field.Section}|{Field.Name}";
    public bool IsSlip => Kind is TypoKinds.Decimal or TypoKinds.Inch or TypoKinds.Grain or TypoKinds.Water;
}

/// <summary>What the check is worked with besides the load: the database for the cartridge's and the bullet's usual
/// values, the settings a charge is run again with, the Bullets sheet's magazine length and the barrel log's lands.</summary>
public sealed record TypoContext(ReloadingDb? Db = null, Settings? Settings = null, SeatingTools? Tools = null, LandsSource? Lands = null);

/// <summary>Flags likely typos before a result is trusted. The usual values are GMP's: the cartridge's
/// row in the database (else the copy of it GMP keeps in the load) and the bullet's row, put into a copy of the load by GMP's
/// own database code and read back as GMP stores them; the case fill is GMP's load ratio, and a charge's slip is tried by
/// running GMP's engine at that charge. Nothing is written to the load: the check reads a copy.</summary>
public static class TypoCheck
{
    /// <summary>The usual range of each input against the database's value (a share of it).</summary>
    public static readonly IReadOnlyDictionary<string, (double Low, double High)> Bands = new Dictionary<string, (double, double)>
    {
        ["caselen"] = (0.9, 1.05), ["oal"] = (0.8, 1.15), ["casevol"] = (0.85, 1.15), ["Dz"] = (0.98, 1.02), ["Aeff"] = (0.95, 1.05),
        ["pMaxZul"] = (0.5, 1.0005), ["mp"] = (0.98, 1.02), ["Dbul"] = (0.98, 1.02), ["glen"] = (0.9, 1.1), ["Dbul-groove"] = (0.98, 1.03),
    };

    /// <summary>The case fill (GMP's load ratio) below which a charge is flagged; above, GMP's own limit (1.2) holds.</summary>
    public const double LowFill = 0.3;
    /// <summary>The middle of the usual case fill, the target a slip's candidates are ranked by.</summary>
    const double MidFill = 0.9;

    /// <summary>The factors a slip is tried with: GMP's own unit factors.</summary>
    public static double InchFactor => UnitCatalog.Inch.Factor / UnitCatalog.Millimetre.Factor;
    public static double GrainFactor => UnitCatalog.Gram.Factor / UnitCatalog.Grain.Factor;
    public static double WaterFactor => UnitCatalog.CubicCentimetre.Factor / UnitCatalog.GrainH2O.Factor;

    sealed record CaliberRef(string Name, string Standard, double CaseLen, double Oal, double CaseVol, double Dz, double Aeff, double Pmax);
    sealed record BulletRef(string Name, double Mass, double Diameter, double Length);

    static readonly object Gate = new();
    static readonly Dictionary<string, CaliberRef?> Calibers = [];
    static readonly Dictionary<string, BulletRef?> Bullets = [];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ReloadingDb, object> DbIds = new();
    static int _dbIds;

    /// <summary>Every likely typo in the load, in the order of the inspector's fields. <paramref name="sim"/> is the load's
    /// latest run (null: the charge and pressure checks are left out).</summary>
    public static IReadOnlyList<TypoFlag> Run(XDocument load, Simulation? sim, TypoContext ctx)
    {
        var flags = new List<TypoFlag>();
        LoadDocument doc;
        try { doc = new LoadDocument(new XDocument(load)); }
        catch (Exception e) when (e is not OutOfMemoryException) { return flags; }
        var cal = Caliber(load, doc, ctx.Db);
        var bullet = Bullet(load, doc, ctx.Db);
        if (cal != null)
        {
            Band(flags, doc, Fields.CaseVolume, cal.CaseVol, cal.Name, cal.Standard);
            Band(flags, doc, Fields.Oal, cal.Oal, cal.Name, cal.Standard);
            Band(flags, doc, Fields.CaseLength, cal.CaseLen, cal.Name, cal.Standard);
            Limit(flags, doc, cal);
        }
        if (bullet != null)
        {
            Band(flags, doc, Fields.BulletWeight, bullet.Mass, bullet.Name, "");
            Band(flags, doc, Fields.BulletDiameter, bullet.Diameter, bullet.Name, "");
            Band(flags, doc, Fields.BulletLength, bullet.Length, bullet.Name, "");
        }
        else if (cal != null) Band(flags, doc, Fields.BulletDiameter, cal.Dz, cal.Name, cal.Standard, "Dbul-groove");
        Seating(flags, load, doc, ctx);
        if (sim != null) Charge(flags, load, doc, sim, ctx);
        if (sim != null && cal != null) Pressure(flags, doc, sim, cal);
        if (cal != null)
        {
            Band(flags, doc, Fields.GrooveDiameter, cal.Dz, cal.Name, cal.Standard);
            Band(flags, doc, Fields.BoreArea, cal.Aeff, cal.Name, cal.Standard);
        }
        return flags;
    }

    // ── the usual values ─────────────────────────────────────────────────────────────────────────────────────────

    static string DbKey(ReloadingDb? db)
    {
        if (db is not { Available: true }) return "-";
        lock (Gate) return DbIds.GetValue(db, _ => Interlocked.Increment(ref _dbIds)).ToString()!;
    }

    static T? Cached<T>(Dictionary<string, T?> cache, string key, Func<T?> make) where T : class
    {
        lock (Gate) if (cache.TryGetValue(key, out var hit)) return hit;
        var made = make();
        lock (Gate)
        {
            if (cache.Count > 256) cache.Clear();
            cache[key] = made;
        }
        return made;
    }

    /// <summary>The cartridge's usual values: its row in the database by its exact name, else the copy of its row GMP keeps
    /// in the load (the caliberfile section, written when it was picked) when it names the same cartridge (the load's name is
/// the row's name, or starts with it).</summary>
    static CaliberRef? Caliber(XDocument load, LoadDocument doc, ReloadingDb? db)
    {
        string name = (doc.Get("caliber", "CaliberName") ?? "").Trim();
        if (name.Length == 0) return null;
        var own = DbEntry.Columns["caliber"].ToDictionary(c => c, c => doc.GetVar("caliberfile", c) ?? "", StringComparer.OrdinalIgnoreCase);
        string key = DbKey(db) + "\u001f" + name.ToUpperInvariant() + "\u001f" + string.Join("\u001f", own.Values);
        return Cached(Calibers, key, () =>
        {
            try
            {
                var copy = new LoadDocument(new XDocument(load));
                string standard, cip = own["cipname"].Trim();
                // the load's own copy names this cartridge: the same name, or the start of a name the user lengthened
                bool ownFits = cip.Length > 0 && name.StartsWith(cip, StringComparison.OrdinalIgnoreCase);
                DbItem? hit = null;
                if (db is { Available: true })
                    foreach (string look in ownFits && !string.Equals(cip, name, StringComparison.OrdinalIgnoreCase) ? new[] { name, cip } : [name])
                        if ((hit = Named(db, look, own["standard"])) != null) break;
                // a load made when the database still wrote "(SAAMI)" after the name: the SAAMI cartridge without it
                if (hit == null && db is { Available: true } && DbEntry.WithoutSaami("SAAMI", name) is { } bare
                    && Named(db, bare, "SAAMI") is { } renamed && UserEntries.SameOrg(renamed.Maker, "SAAMI")) hit = renamed;
                if (hit != null)
                {
                    db!.Apply("caliber", hit.Id, copy);
                    standard = hit.Info?.Org ?? hit.Maker;
                }
                else if (ownFits)
                {
                    DbEntry.Apply("caliber", c => own.TryGetValue(c, out var v) ? v : "", copy);
                    standard = own["standard"];
                }
                else return null;
                return new CaliberRef(hit?.Name.Trim() ?? cip, standard.Trim(), Base(copy, Fields.CaseLength), Base(copy, Fields.Oal), Base(copy, Fields.CaseVolume),
                    Base(copy, Fields.GrooveDiameter), Base(copy, Fields.BoreArea), Base(copy, Fields.MaxPressure));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        });
    }

    /// <summary>The database's cartridge of this name; of several, the one of the load's own Org., else the first.</summary>
    static DbItem? Named(ReloadingDb db, string name, string org)
    {
        var hits = db.SearchCalibers(name, 50).Where(i => string.Equals(i.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
        return hits.FirstOrDefault(i => UserEntries.SameOrg(i.Maker, org)) ?? hits.FirstOrDefault();
    }

    /// <summary>The bullet's usual values: its row in the database by maker and name (the lot may differ), put into a copy
    /// of the load by GMP's database code. Without one, none (the bullet's diameter is then held against the cartridge's).</summary>
    static BulletRef? Bullet(XDocument load, LoadDocument doc, ReloadingDb? db)
    {
        if (db is not { Available: true }) return null;
        string maker = (doc.Get("projectile", "mname") ?? "").Trim(), name = (doc.Get("projectile", "pname") ?? "").Trim();
        if (name.Length == 0) return null;
        string key = DbKey(db) + "\u001f" + maker.ToUpperInvariant() + "\u001f" + name.ToUpperInvariant();
        return Cached(Bullets, key, () =>
        {
            try
            {
                var hit = db.SearchProjectiles(name, null, 200).FirstOrDefault(i =>
                    string.Equals(i.Name.Trim(), name, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Maker.Trim(), maker, StringComparison.OrdinalIgnoreCase));
                if (hit == null) return null;
                var copy = new LoadDocument(new XDocument(load));
                db.Apply("projectile", hit.Id, copy, c => c is "gmass" or "gdia" or "glen" or "mname" or "pname");
                string shown = maker.Length > 0 ? maker + " " + name : name;
                return new BulletRef(shown, Base(copy, Fields.BulletWeight), Base(copy, Fields.BulletDiameter), Base(copy, Fields.BulletLength));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        });
    }

    static double Base(LoadDocument doc, FieldDef f)
    {
        if (doc.Get(f.Section, f.Name) is null) return 0;
        double v = LoadEdit.GetBase(doc, f);
        return double.IsFinite(v) && v > 0 ? v : 0;
    }

    static string Raw(LoadDocument doc, FieldDef f) => (doc.Get(f.Section, f.Name) ?? "").Trim();

    static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>The model peak as a pressure flag's stamp keeps it: rounded to 10 bar.</summary>
    internal static double PeakStamp(double bar) => Math.Round(bar / 10, MidpointRounding.AwayFromZero) * 10;

    // ── the checks ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The slips tried for a quantity: (kind, factor) — the value the user meant is the stored one times the factor.</summary>
    static IEnumerable<(string Kind, double Factor)> Slips(Quantity? q)
    {
        yield return (TypoKinds.Decimal, 10);
        yield return (TypoKinds.Decimal, 0.1);
        switch (q)
        {
            case Quantity.Length: yield return (TypoKinds.Inch, InchFactor); yield return (TypoKinds.Inch, 1 / InchFactor); break;
            case Quantity.Mass: yield return (TypoKinds.Grain, GrainFactor); yield return (TypoKinds.Grain, 1 / GrainFactor); break;
            case Quantity.Volume: yield return (TypoKinds.Water, WaterFactor); yield return (TypoKinds.Water, 1 / WaterFactor); break;
        }
    }

    /// <summary>The slip that brings the value into [low, high], nearest the reference; null for none.</summary>
    static (string Kind, double Meant)? Slip(double v, double low, double high, double reference, Quantity? q)
    {
        (string, double)? best = null;
        double nearest = double.PositiveInfinity;
        foreach (var (kind, factor) in Slips(q))
        {
            double meant = v * factor;
            if (meant < low || meant > high) continue;
            double off = Math.Abs(Math.Log(meant / reference));
            if (off < nearest) (best, nearest) = ((kind, meant), off);
        }
        return best;
    }

    static void Band(List<TypoFlag> flags, LoadDocument doc, FieldDef f, double reference, string source, string standard, string? band = null)
    {
        if (!(reference > 0)) return;
        double v = Base(doc, f);
        if (!(v > 0)) return;   // not filled in: nothing to check
        var (lo, hi) = Bands[band ?? f.Name];
        double low = reference * lo, high = reference * hi;
        if (v >= low && v <= high) return;
        string stamp = Raw(doc, f) + "|" + R(reference);
        var slip = Slip(v, low, high, reference, f.Quantity);
        flags.Add(new TypoFlag(slip?.Kind ?? TypoKinds.Range, f, stamp)
        {
            Value = v, Meant = slip?.Meant, Low = low, High = high, Reference = reference, Source = source, Standard = standard,
        });
    }

    /// <summary>The load's pressure limit against the cartridge's maximum: above it, or a slip of the decimal point.</summary>
    static void Limit(List<TypoFlag> flags, LoadDocument doc, CaliberRef cal)
    {
        if (!(cal.Pmax > 0)) return;
        double v = Base(doc, Fields.MaxPressure);
        if (!(v > 0)) return;
        var (lo, hi) = Bands["pMaxZul"];
        double low = cal.Pmax * lo, high = cal.Pmax * hi;
        if (v >= low && v <= high) return;
        var slip = Slip(v, low, high, cal.Pmax, Fields.MaxPressure.Quantity);
        string kind = slip?.Kind ?? (v > high ? TypoKinds.Limit : TypoKinds.Range);
        flags.Add(new TypoFlag(kind, Fields.MaxPressure, Raw(doc, Fields.MaxPressure) + "|" + R(cal.Pmax))
        {
            Value = v, Meant = slip?.Meant, Low = low, High = cal.Pmax, Reference = cal.Pmax, Source = cal.Name, Standard = cal.Standard,
        });
    }

    /// <summary>The charge against the case: GMP's load ratio (its case fill). Past GMP's own limit, or far below a load's
    /// fill, a slip is tried by running GMP's engine at the charge the slip would give.</summary>
    static void Charge(List<TypoFlag> flags, XDocument load, LoadDocument doc, Simulation sim, TypoContext ctx)
    {
        double fill = sim.Result.LoadRatio, v = Base(doc, Fields.Charge);
        if (!(v > 0) || !double.IsFinite(fill) || !(fill > 0)) return;
        bool high = sim.Result.PropellantChargeTooHigh;
        if (!high && fill >= LowFill) return;
        string stamp = Raw(doc, Fields.Charge) + "|" + R(Math.Round(fill, 4));
        (string Kind, double Meant, double Fill)? best = null;
        double nearest = double.PositiveInfinity;
        foreach (var (kind, factor) in Slips(Quantity.Mass).Where(s => high ? s.Factor < 1 : s.Factor > 1))
        {
            double meant = v * factor;
            Simulation alt;
            try { alt = Simulation.RunAt(load, ctx.Settings ?? new Settings(), meant); }
            catch (Exception e) when (e is not OutOfMemoryException) { continue; }
            double f = alt.Result.LoadRatio;
            if (!double.IsFinite(f) || alt.Result.PropellantChargeTooHigh || alt.Result.PropellantChargeTooSmall || f < LowFill) continue;   // a slip that gives no result is not offered
            double off = Math.Abs(Math.Log(f / MidFill));
            if (off < nearest) (best, nearest) = ((kind, meant, f), off);
        }
        flags.Add(new TypoFlag(best?.Kind ?? (high ? TypoKinds.Fit : TypoKinds.Low), Fields.Charge, stamp)
        {
            Value = v, Meant = best?.Meant, Fill = fill, MeantFill = best?.Fill,
        });
    }

    /// <summary>The model estimate's peak pressure against the cartridge's maximum in the database. Linked to the charge.
    /// The stamp holds the peak itself (to 10 bar), so a mark made on one load state comes back when
    /// anything that drives the peak changes (the powder, the bullet, the seating, the case capacity), not only the charge.</summary>
    static void Pressure(List<TypoFlag> flags, LoadDocument doc, Simulation sim, CaliberRef cal)
    {
        if (!sim.HasNumbers || !(cal.Pmax > 0)) return;
        double p = sim.Result.MaxPressure;
        if (!double.IsFinite(p) || p <= cal.Pmax) return;
        flags.Add(new TypoFlag(TypoKinds.Pressure, Fields.Charge, Raw(doc, Fields.Charge) + "|" + Raw(doc, Fields.MaxPressure) + "|" + R(cal.Pmax) + "|" + R(PeakStamp(p)))
        {
            Value = p, Reference = cal.Pmax, Source = cal.Name, Standard = cal.Standard,
        });
    }

    /// <summary>The overall length against the magazine (the Bullets sheet's) and the lands (the barrel log's newest
    /// distance, measured as the Bullets sheet says). Both linked to the overall length.</summary>
    static void Seating(List<TypoFlag> flags, XDocument load, LoadDocument doc, TypoContext ctx)
    {
        if (ctx.Tools == null) return;
        SeatingLengths len;
        try { len = Core.Seating.Read(load); }
        catch (Exception e) when (e is not OutOfMemoryException) { return; }
        if (!(len.OalM > 0) || !double.IsFinite(len.OalM)) return;
        string oal = Raw(doc, Fields.Oal);
        if (Core.Seating.Fit(Core.Seating.Longest(len, len.OalM, null), ctx.Tools.MagazineM) is { Fits: false } fit)
            flags.Add(new TypoFlag(TypoKinds.Magazine, Fields.Oal, oal + "|" + R(fit.MagazineM))
            {
                Value = fit.LongestM, Reference = fit.MagazineM,
            });
        if (ctx.Lands is { } lands && lands.LengthM > 0)
        {
            double? cbto = len.CbtoM ?? Core.Seating.CbtoAt(len, len.DepthM, len.BbtoM);
            if (Core.Seating.Jump(ctx.Tools.LandsAs, lands.LengthM, len.OalM, cbto) is { } jump && jump < 0)
                flags.Add(new TypoFlag(TypoKinds.Lands, Fields.Oal, oal + "|" + R(cbto ?? 0) + "|" + ctx.Tools.LandsAs + "|" + R(lands.LengthM))
                {
                    Value = -jump, Reference = lands.LengthM, Source = lands.Barrel,
                });
        }
    }
}
