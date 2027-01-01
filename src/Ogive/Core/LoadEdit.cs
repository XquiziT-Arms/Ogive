using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>Reading and writing a load's inputs the way GMP stores them: its fixed units and its link between the
/// overall length and the seating depth. One place, so the canvas and a sweep over an input write a load alike.</summary>
public static class LoadEdit
{
    /// <summary>The unit the input's number is stored in: GMP's fixed unit, or the file's own for the one input
    /// whose unit attribute GMP reads.</summary>
    public static UnitDef? StoredUnit(LoadDocument doc, FieldDef f) =>
        UnitCatalog.Find(GrtLoad.ReadsUnit(f.Section, f.Name) && !string.IsNullOrWhiteSpace(doc.UnitOf(f.Section, f.Name))
            ? doc.UnitOf(f.Section, f.Name) : f.FileUnit);

    /// <summary>The input in GMP's base unit of its quantity (m, bar, kg, °C, m³ …).</summary>
    public static double GetBase(LoadDocument doc, FieldDef f)
    {
        double stored = doc.GetNumber(f.Section, f.Name);
        return StoredUnit(doc, f) is { } u ? u.ToBase(stored) : stored;
    }

    /// <summary>Writes the input from a base-unit value, then applies GMP's links. One undo step.</summary>
    public static void SetBase(LoadDocument doc, FieldDef f, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return;
        var unit = StoredUnit(doc, f);
        Write(doc, f, unit is { } u ? u.FromBase(value) : value, value, unit);
    }

    /// <summary>Writes the input as another load stores it (the number in the file, in that load's unit), then GMP's
    /// links, as <see cref="SetBase"/> does. When both loads store it in the same unit the number is copied as it is,
    /// never through the base unit and back, which is not always exact in doubles (7.85 mm × 0.001 / 0.001 is
    /// 7.849999999999999).</summary>
    public static void CopyFrom(LoadDocument doc, LoadDocument from, FieldDef f)
    {
        var unit = StoredUnit(doc, f);
        if (unit?.Symbol != StoredUnit(from, f)?.Symbol) { SetBase(doc, f, GetBase(from, f)); return; }
        double stored = from.GetNumber(f.Section, f.Name);
        if (double.IsNaN(stored) || double.IsInfinity(stored)) return;
        Write(doc, f, stored, unit is { } u ? u.ToBase(stored) : stored, unit);
    }

    /// <summary>Writes the input as the user typed it: the value, GMP's links, then GMP's "User entered"
    /// mark when the input is one of the eleven to verify (<see cref="Measured"/>), all one undo step. A typed value
    /// never keeps a verified mark; GMP's typing does the same (its Commit writes, then MarkEntered).</summary>
    public static void SetTyped(LoadDocument doc, FieldDef f, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return;
        var unit = StoredUnit(doc, f);
        using (doc.UndoStep())
        {
            // An overall length typed beside both comparator lengths is green or red by itself (TypedOal)
            bool comparatorOal = f == Fields.Oal && ComparatorSet(doc);
            Write(doc, f, unit is { } u ? u.FromBase(value) : value, value, unit, keepMark: false, typed: true);
            if (Measured.Applies(f.Section, f.Name) && !comparatorOal) Measured.Enter(doc, f.Section, f.Name);
        }
    }

    /// <summary><see cref="SetTyped"/> for a value in the unit shown: the stored number is GMP's
    /// <see cref="UnitCatalog.Convert"/> of it (as GMP's typing), not a trip through the base unit, so a value
    /// typed in the stored unit is kept as typed and one in a unit a power of ten away (g/cm³, cm², J/g) is exactly the
    /// number typing it in the stored unit gives.</summary>
    public static void SetTypedShown(LoadDocument doc, FieldDef f, double shown, UnitDef shownUnit)
    {
        if (double.IsNaN(shown) || double.IsInfinity(shown)) return;
        if (StoredUnit(doc, f) is not { } unit || unit.Quantity != shownUnit.Quantity) { SetTyped(doc, f, shownUnit.ToBase(shown)); return; }
        double stored = UnitCatalog.Convert(shown, shownUnit, unit);
        using (doc.UndoStep())
        {
            bool comparatorOal = f == Fields.Oal && ComparatorSet(doc);
            Write(doc, f, stored, unit.ToBase(stored), unit, keepMark: false, typed: true);
            if (Measured.Applies(f.Section, f.Name) && !comparatorOal) Measured.Enter(doc, f.Section, f.Name);
        }
    }

    static void Write(LoadDocument doc, FieldDef f, double stored, double value, UnitDef? unit, bool keepMark = true, bool typed = false)
    {
        using (doc.UndoStep())
        {
            // GMP hangs these on the row (typed, stepped or dragged) and on a pick; the tools that write a length
            // themselves (ladders, the manual check, batches) keep the overall length leading, as GMP's do
            if (typed && f == Fields.Oal && ComparatorSet(doc)) { TypedOal(doc, stored, unit); return; }
            Put(doc, f, stored, unit, keepMark);
            if (f == Fields.StartPressure) CopyStartPressure(doc, value);
            if (f == Fields.SeatingDepth) { ForgetComparator(doc); Link(doc, Fields.Oal, Fields.SeatingDepth); VerifyWorkedOutOal(doc); }
            else if (f == Fields.Oal) { ForgetComparator(doc); Link(doc, Fields.SeatingDepth, Fields.Oal); }
            // (KeepLengths): a new bullet or case length keeps CBTO when both comparator lengths are given and
            // works the seating depth and overall length out again; otherwise the overall length is kept
            else if (typed && (f == Fields.BulletLength || f == Fields.CaseLength)) KeepLengths(doc);
            else if (f == Fields.BulletLength || f == Fields.CaseLength) { ForgetComparator(doc); Link(doc, Fields.SeatingDepth, Fields.Oal); }
            else if (f == Fields.Cbto || f == Fields.Bbto) SeatFromComparator(doc);
        }
    }

    // ── The overall length beside CBTO and BBTO ──────────────────────

    /// <summary>GMP's KeepLengths, after a new bullet or case length (typed or a database pick): with both comparator
    /// lengths CBTO is kept and the seating depth and overall length are worked out from it again; otherwise the overall
    /// length is kept and the seating depth follows.</summary>
    public static void KeepLengths(LoadDocument doc)
    {
        if (ComparatorSet(doc)) SeatFromComparator(doc);
        else { ForgetComparator(doc); Link(doc, Fields.SeatingDepth, Fields.Oal); }
    }

    /// <summary>Both comparator lengths are given: CBTO leads the seating depth and the overall length.</summary>
    public static bool ComparatorSet(LoadDocument doc) => GetBase(doc, Cbto) > 0 && GetBase(doc, Bbto) > 0;

    /// <summary>The overall length CBTO and BBTO give: CBTO − BBTO + bullet length (GMP's ComparatorOal); null without all three.</summary>
    public static double? ComparatorOal(LoadDocument doc)
    {
        double cbto = GetBase(doc, Cbto), bbto = GetBase(doc, Bbto), glen = GetBase(doc, Fields.BulletLength), value = cbto - bbto + glen;
        return cbto > 0 && bbto > 0 && glen > 0 && value > 0 ? value : null;
    }

    /// <summary>The overall length shows the worked-out one (GMP's MatchesComparator; Ogive asks "shows" in both unit systems).</summary>
    public static bool MatchesComparator(LoadDocument doc) => ComparatorOal(doc) is { } v && SameShown(Fields.Oal, GetBase(doc, Fields.Oal), v);

    /// <summary>GMP's OalTyped: with both comparator lengths an overall length typed moves nothing else (CBTO leads). It
    /// is verified (green) when it matches the worked-out length and unverified (red) when it doesn't.</summary>
    static void TypedOal(LoadDocument doc, double stored, UnitDef? unit)
    {
        Put(doc, Fields.Oal, stored, unit, keepMark: false);
        if (MatchesComparator(doc)) Measured.Confirm(doc, Fields.Oal.Section, Fields.Oal.Name);
        else
        {
            Measured.Unconfirm(doc, Fields.Oal.Section, Fields.Oal.Name);
            Measured.Unenter(doc, Fields.Oal.Section, Fields.Oal.Name);
        }
    }

    /// <summary>GMP's VerifyWorkedOutOal: an overall length worked out from CBTO, BBTO and the bullet length is verified
    /// (green), as the user measured those three.</summary>
    static void VerifyWorkedOutOal(LoadDocument doc)
    {
        if (MatchesComparator(doc) && Measured.State(doc, Fields.Oal.Section, Fields.Oal.Name) != MeasureState.Verified)
            Measured.Confirm(doc, Fields.Oal.Section, Fields.Oal.Name);
    }

    /// <summary>Writes one number. GMP's SetBase: an input to verify that is rewritten (an assistant, a link,
    /// a ladder step) loses its mark, as its value is no longer the one the user gave, unless the value shown stays the
    /// same: then a typed-in mark stays typed in and a verified one stays verified. Ogive asks "the same" in both unit
    /// systems' row units, as the load does not know which one the user reads.</summary>
    static void Put(LoadDocument doc, FieldDef f, double stored, UnitDef? unit, bool keepMark = true)
    {
        var state = keepMark && Measured.Applies(f.Section, f.Name) ? Measured.State(doc, f.Section, f.Name) : MeasureState.Unverified;
        double before = GetBase(doc, f), after = unit is { } u ? u.ToBase(stored) : stored;
        doc.SetNumber(f.Section, f.Name, stored, unit?.Symbol ?? f.FileUnit);
        if (state == MeasureState.Unverified || !SameShown(f, before, after)) return;
        if (state == MeasureState.Entered) Measured.Enter(doc, f.Section, f.Name);
        else Measured.Confirm(doc, f.Section, f.Name);
    }

    static bool SameShown(FieldDef f, double a, double b)
    {
        if (f.Quantity is null) return Math.Round(a, f.Decimals) == Math.Round(b, f.Decimals);
        foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
        {
            var u = Format.UnitOf(f, units);
            if (Math.Round(u.FromBase(a), u.Decimals) != Math.Round(u.FromBase(b), u.Decimals)) return false;
        }
        return true;
    }

    // GMP's _depthBeforeComparator: the seating depth before CBTO + BBTO first moved it, so a 0 in either puts it back.
    // Forgotten once the depth moves another way (overall length, seating depth, bullet or case length, a pick, undo,
    // redo). Kept per load, beside it, as GMP keeps it per open document.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LoadDocument, System.Runtime.CompilerServices.StrongBox<double>> DepthBeforeComparator = new();

    /// <summary>Forgets the seating depth the comparator lengths would put back (a pick, an undo, a redo).</summary>
    public static void ForgetComparator(LoadDocument doc) => DepthBeforeComparator.Remove(doc);

    /// <summary>GMP's SeatFromComparator: CBTO − BBTO is the case head to the bullet's base, so seating depth =
    /// case length − CBTO + BBTO, and the overall length follows. Only when both are given; a 0 in either puts back the
    /// seating depth and overall length from before they moved it.</summary>
    static void SeatFromComparator(LoadDocument doc)
    {
        double caselen = GetBase(doc, Fields.CaseLength), cbto = GetBase(doc, Cbto), bbto = GetBase(doc, Bbto),
            depth = caselen - cbto + bbto;
        if (cbto <= 0 || bbto <= 0)
        {
            if (!DepthBeforeComparator.TryGetValue(doc, out var before)) return;
            DepthBeforeComparator.Remove(doc);
            PutBase(doc, Fields.SeatingDepth, before.Value);
        }
        else
        {
            if (caselen <= 0 || depth <= 0) return;
            if (!DepthBeforeComparator.TryGetValue(doc, out _)) DepthBeforeComparator.Add(doc, new(GetBase(doc, Fields.SeatingDepth)));
            PutBase(doc, Fields.SeatingDepth, depth);
        }
        LinkOnly(doc, Fields.Oal, Fields.SeatingDepth);
        VerifyWorkedOutOal(doc);
    }

    static void PutBase(LoadDocument doc, FieldDef f, double value)
    {
        var unit = StoredUnit(doc, f);
        Put(doc, f, unit is { } u ? u.FromBase(value) : value, unit);
    }

    static readonly FieldDef BulletStart = new("projectile", "gpressure", "Fields.StartPressure", Quantity.Pressure, "bar");
    public static FieldDef Cbto => Fields.Cbto;
    public static FieldDef Bbto => Fields.Bbto;

    /// <summary>The start pressure lives twice in a load, as in GMP: the solver reads the cartridge's <c>ps</c>, the
    /// bullet's entry in a database is made from the bullet's own <c>gpressure</c>. GMP's row edits the bullet's and
    /// copies it to the cartridge's; Ogive shows the one the solver uses and writes both, so they end up the same.</summary>
    static void CopyStartPressure(LoadDocument doc, double bar)
    {
        var unit = StoredUnit(doc, BulletStart);
        doc.SetNumber(BulletStart.Section, BulletStart.Name, unit is { } u ? u.FromBase(bar) : bar, unit?.Symbol ?? BulletStart.FileUnit);
    }

    /// <summary>GMP's CbtoFromSeating: when the load holds both comparator lengths, the cartridge's (CBTO) follows
    /// the seating depth: CBTO = case length − seating depth + BBTO.</summary>
    public static void CbtoFromSeating(LoadDocument doc)
    {
        double caselen = GetBase(doc, Fields.CaseLength), depth = GetBase(doc, Fields.SeatingDepth),
            cbto = GetBase(doc, Cbto), bbto = GetBase(doc, Bbto), value = caselen - depth + bbto;
        if (!(caselen > 0 && depth > 0 && cbto > 0 && bbto > 0 && value > 0)) return;
        PutBase(doc, Cbto, value);
    }

    /// <summary>GMP's link between the cartridge lengths: seating depth = bullet length + case length − overall
    /// length, kept true whichever of them moves. The comparator length follows (<see cref="CbtoFromSeating"/>).</summary>
    public static void Link(LoadDocument doc, FieldDef target, FieldDef from)
    {
        LinkOnly(doc, target, from);
        CbtoFromSeating(doc);
    }

    static void LinkOnly(LoadDocument doc, FieldDef target, FieldDef from)
    {
        double glen = GetBase(doc, Fields.BulletLength), caselen = GetBase(doc, Fields.CaseLength), known = GetBase(doc, from),
            value = glen + caselen - known;
        if (glen > 0 && caselen > 0 && known > 0 && value > 0) PutBase(doc, target, value);
    }
}
