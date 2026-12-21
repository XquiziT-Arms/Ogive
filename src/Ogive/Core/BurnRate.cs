using System.Globalization;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>A load's Kolbe burn-rate data as the sheet shows it: the entry the load runs on (null before it was seeded)
/// and whether it is the load's own Ba, kept in its file (<see cref="Bnp1LoadBa"/>). <paramref name="Line"/> is the
/// powder's User line the entry came from, also when that line was changed since (the sheet names it); <paramref
/// name="Offer"/> the User line the sheet offers to use instead, and <paramref name="Lines"/> how many the powder
/// has.</summary>
public sealed record BurnRateState(PowderName? Powder, Bnp1Entry? Entry, Bnp1Base DefaultBase, bool Own = false,
    Bnp1Entry? Line = null, Bnp1Entry? Offer = null, int Lines = 0)
{
    public bool Seeded => Entry?.Source == Bnp1Entry.SeededSource;
    /// <summary>The line still has the values the load runs on.</summary>
    public bool LineSame => Line is { } l && BurnRate.Same(l, Entry);
    /// <summary>Several User lines and the load uses none of them: the sheet opens the list to choose one.</summary>
    public bool Choose => !Own && Line is null && Lines > 1;
}

/// <summary>A load's Kolbe values (base and Ba), read and written the way GMP's own app does (its Bnp1PowderViewModel).
/// The powder's values live in the Kolbe powders list, its
/// Kolbe default and the user's named User lines; this sheet is about one load. An edit goes into the load as its own Ba
/// (one undo step), so it gives the same results on another computer; the list and the databases are never touched here.
/// Ba is shown and typed in the book's 1/(s·bar) and stored in GMP's unit.</summary>
public static class BurnRate
{
    public const string Unit = "1/(s·bar)";

    public static PowderName? Powder(LoadDocument doc)
    {
        try { return PowderModel.From(doc.Snapshot()).Key is { Name.Length: > 0 } k ? k : null; }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>GMP's base for a powder without an entry: its base table's, else from the heat of explosion.</summary>
    public static Bnp1Base DefaultBase(Bnp1PowderStore store, LoadDocument doc)
    {
        try
        {
            double qex = doc.ToEngineInputs().P.Qex;
            return Powder(doc) is { } key ? store.BaseFor(key, qex).Base : Bnp1Model.DefaultBase(qex);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return Bnp1Base.Single; }
    }

    /// <summary>GMP's own reading (its Shown and Lines): the load's own Ba, else what the store gives the load (the Kolbe
    /// default, its seed, the newest User line), and the User line that goes with it.</summary>
    public static BurnRateState Read(Bnp1PowderStore store, LoadDocument doc)
    {
        var key = Powder(doc);
        if (key is null) return new(null, null, DefaultBase(store, doc));
        var load = doc.Snapshot();
        var own = Bnp1LoadBa.Read(load);
        var entry = own ?? store.For(load);
        var lines = store.Lines(key);
        Bnp1Entry? line = null, offer = null;
        if (own is not null)
        {
            line = own.Name is { } name
                ? lines.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))
                : lines.LastOrDefault(l => Same(l, own));
            // a load whose named line is gone (another user's load, a deleted line) keeps its value without a note
            offer = line is not null ? Same(line, own) ? null : line : own.Name is null ? lines.LastOrDefault() : null;
        }
        else if (entry is not null && lines.Count > 0)
        {
            // without a Kolbe default the load runs on its seed or on the newest line (the store's For)
            if (entry.Source != Bnp1Entry.SeededSource && store.Default(key) is null) line = lines.FirstOrDefault(l => l.Id == entry.Id);
            else if (lines.Count == 1) offer = lines[0];
        }
        return new(key, entry, DefaultBase(store, doc), own is not null, line, offer, lines.Count);
    }

    /// <summary>Two entries with the same values as shown (GMP's rule for its notes: five decimals).</summary>
    public static bool Same(Bnp1Entry line, Bnp1Entry? entry) =>
        entry is not null && Bnp1Powders.Show(line.Ba) == Bnp1Powders.Show(entry.Ba) && line.Base == entry.Base;

    /// <summary>Which of the powder's values the load uses, in words: "Kolbe default", a User line's name, "your Ba".</summary>
    public static string Used(BurnRateState s) =>
        s.Entry is null ? ""
        : s.Own ? s.Entry.Name ?? (s.Line is { } l ? Bnp1Powders.LineName(l) : Loc.T("KolbeList.UsedOwn"))
        : s.Line is { } line ? Bnp1Powders.LineName(line)
        : Loc.T(s.Seeded ? "KolbeList.UsedSeeded" : "KolbeList.UsedDefault");

    /// <summary>GMP's note under the Ba and its button: a picked User line changed since, a User line the load does not use,
    /// or how many there are to choose from. Empty when there is nothing to say.</summary>
    public static (string Note, string Use) Note(BurnRateState s)
    {
        if (s.Own && s is { Entry: { } own, Offer: { } other })
        {
            bool baseToo = Bnp1Powders.Show(own.Ba) == Bnp1Powders.Show(other.Ba);
            string Text(Bnp1Entry e) => Bnp1Powders.Show(e.Ba) + (baseToo ? ", " + Bnp1Powders.BaseName(e.Base) : "");
            return (Loc.F("KolbeList.LoadDiffers", Text(own), Bnp1Powders.LineName(other), Text(other)), Loc.F("W79Model.UseYoursBa", Text(other)));
        }
        if (s.Offer is { } one)
            return (Loc.F(s.Seeded ? "KolbeList.UsesSeed" : "KolbeList.UsesDefault", Bnp1Powders.LineName(one), Bnp1Powders.Show(one.Ba)),
                Loc.F("W79Model.UseYoursBa", Bnp1Powders.Show(one.Ba)));
        return s.Choose ? (Loc.F(s.Seeded ? "KolbeList.UsesSeedMany" : "KolbeList.UsesDefaultMany", s.Lines), Loc.T("KolbeList.ChooseLine")) : ("", "");
    }

    /// <summary>GMP's settings note: the User line in use was calibrated with another heat loss or covolume setting.</summary>
    public static string SettingsNote(BurnRateState s, double heatLoss, bool covolume) =>
        s is { LineSame: true, Line: { } l } && Bnp1Powders.Differs(l, heatLoss, covolume)
            ? Loc.F("KolbeList.SettingsDiffer", Bnp1Powders.SettingsText(l.HeatLoss ?? heatLoss, l.Covolume ?? covolume), Bnp1Powders.SettingsText(heatLoss, covolume))
            : "";

    /// <summary>The propellant force Kolbe's model runs with for a base, and the heat of explosion that goes with it
    /// (force / (γ − 1)), in kJ/kg as GMP shows them.</summary>
    public static string ShowForce(Bnp1Base b) => (Bnp1Model.Force(b) / 1000).ToString("0", CultureInfo.InvariantCulture);
    public static string ShowQex(Bnp1Base b) => (Bnp1Model.Force(b) / (Bnp1Model.K(b) - 1) / 1000).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>The gas values Kolbe's model runs with, as GMP shows them: γ from the base and the pressure exponent n.</summary>
    public static string ShowGamma(Bnp1Base b) => Bnp1Model.K(b).ToString("0.00", CultureInfo.InvariantCulture);
    public static string ShowN => Bnp1Model.DefaultPressureExponent.ToString("0.0##", CultureInfo.InvariantCulture);

    /// <summary>A stored Ba in the book's unit, as GMP shows it: five decimals.</summary>
    public static string Show(double ba) => ShowBook(Bnp1Book.ToBookBa(ba));
    static string ShowBook(double bookBa) => bookBa.ToString("0.#####", Loc.Culture);

    /// <summary>Where the sheet's values come from: the load's own (GMP's "(this load's)"), else
    /// <see cref="Source(Bnp1Entry?)"/>.</summary>
    public static string Source(BurnRateState s) =>
        s.Own ? Loc.T(s.Entry?.Source == "fitted" ? "W79Model.ThisLoadsOwnFitted" : "W79Model.ThisLoadsOwn") : Source(s.Entry);

    /// <summary>Where an entry's values come from, in Ogive's words.</summary>
    public static string Source(Bnp1Entry? e) => e?.Source switch
    {
        null => Loc.T("BurnRate.NoBurnRateYetOne"),
        Bnp1Entry.SeededSource => Loc.T("BurnRate.SeededFromTheModelOf"),
        Bnp1Entry.BookSource => Loc.F("BurnRate.StartingValueFromGeoffreyKolbes", From(e)),
        Bnp1Entry.HodgdonSource => Loc.F("BurnRate.StartingValueFittedToHodgdons", From(e)),
        Bnp1Entry.VihtavuoriSource => Loc.F("BurnRate.StartingValueFittedToVihtavuoris", From(e)),
        "fitted" => Loc.F("BurnRate.Fitted0", From(e)),
        Bnp1Entry.EditedSource => Bnp1Powders.SourceWords(e),
        _ when Bnp1Book.IsStarting(e) => $"{Loc.T("KolbeList.UsedDefault")}: {Bnp1Powders.SourceWords(e)}{From(e)}",
        _ => Loc.T("BurnRate.YourOwnValue"),
    };

    static string From(Bnp1Entry e) => string.IsNullOrWhiteSpace(e.FittedFrom) ? "" : $" ({e.FittedFrom})";

    /// <summary>The same in a word, for the inspector's row.</summary>
    public static string Short(Bnp1Entry? e) => e?.Source switch
    {
        null => Loc.T("BurnRate.Short.NotSeeded"),
        Bnp1Entry.SeededSource => Loc.T("BurnRate.Short.Seeded"),
        Bnp1Entry.BookSource => Loc.T("BurnRate.Short.Book"),
        "fitted" => Loc.T("BurnRate.Short.Fitted"),
        Bnp1Entry.EditedSource => Loc.T("BurnRate.Short.Starting"),
        _ when Bnp1Book.IsStarting(e) => Loc.T("BurnRate.Short.Starting"),
        _ => Loc.T("BurnRate.Short.Yours"),
    };

    /// <summary>The inspector's row: "0.592 · book".</summary>
    public static string Summary(Bnp1PowderStore store, LoadDocument doc)
    {
        var s = Read(store, doc);
        string word = s.Own ? Loc.T(s.Entry?.Source == "fitted" ? "W79Model.Short.ThisLoadsFitted" : "W79Model.Short.ThisLoads") : Short(s.Entry);
        return s.Entry is { } e ? $"{Bnp1Book.ToBookBa(e.Ba).ToString("G4", Loc.Culture)} · {word}" : word;
    }

    /// <summary>Saves the typed values as the load's own, by GMP's rules: Ba is a number above 0 (a single comma is a
    /// decimal point); typing back what is shown with the same base saves nothing; a new base alone keeps the exact
    /// Ba. One undo step; the powder's default and its User lines stay as they are. Returns what is wrong, or null.
    /// <paramref name="changed"/> is false when nothing had to be saved.</summary>
    public static string? Save(Bnp1PowderStore store, LoadDocument doc, Bnp1Base @base, string baText, out bool changed)
    {
        changed = false;
        if (Powder(doc) is null) return Loc.T("Shell.ChooseAPowderFirst");
        if (string.IsNullOrWhiteSpace(baText)) return Loc.T("BurnRate.TypeABurnRate");
        if (!Format.TryParse(baText, out double bookBa)) return Format.NotANumberHint(baText);
        if (!(bookBa > 0) || !double.IsFinite(bookBa)) return Loc.T("BurnRate.TheBurnRateMustBe");
        var old = Read(store, doc).Entry;
        // Numbers compared as GMP compares them (the exact value, or the shown one typed back), so a Ba typed
        // with more digits than the box shows is saved
        bool sameBa = old != null && (Bnp1Book.ToBookBa(old.Ba) == bookBa || Format.TryParse(Show(old.Ba), out double back) && back == bookBa);
        if (sameBa && old!.Base == @base) return null;   // typing back what is shown: GMP saves nothing
        if (doc.Locked) return Loc.T("KolbeList.NoLoad");
        Bnp1LoadBa.Set(doc, new Bnp1Entry(@base, sameBa ? old!.Ba : Bnp1Book.FromBookBa(bookBa), "user", null, DateTime.UtcNow));
        changed = true;
        return null;
    }

    /// <summary>Takes the load's own Ba out of it, one undo step: it runs on the Kolbe default (or its seed) again. The
    /// User lines stay. Returns what is wrong, or null; <paramref name="changed"/> is false when it keeps none.</summary>
    public static string? Forget(LoadDocument doc, out bool changed)
    {
        changed = false;
        if (Bnp1LoadBa.Read(doc.Snapshot()) is null) return null;
        if (doc.Locked) return Loc.T("KolbeList.NoLoad");
        Bnp1LoadBa.Remove(doc);
        changed = true;
        return null;
    }

    /// <summary>GMP's "Use": the load takes the User line the note offers, with its name, one undo step.
    /// <paramref name="changed"/> is false when there is none to take.</summary>
    public static string? UseYours(Bnp1PowderStore store, LoadDocument doc, out bool changed)
    {
        changed = false;
        if (Read(store, doc).Offer is not { } line) return null;
        if (doc.Locked) return Loc.T("KolbeList.NoLoad");
        Bnp1LoadBa.Set(doc, line);
        changed = true;
        return null;
    }
}
