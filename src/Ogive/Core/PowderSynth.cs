using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>One powder the synthesis found a charge for: GMP's charge and result, the marks of the targeted values, and
/// where its peak pressure sits against the cartridge's limit.</summary>
public sealed record SynthHit(string Powder, PowderRow Row, double ChargeKg, Result Result, SynthMarks Marks, PressureLevel Level);

/// <summary>A finished run: the powders kept, how many were discarded, and why it stopped early (no room for powder in
/// the case, or cancelled).</summary>
public sealed record SynthRun(IReadOnlyList<SynthHit> Hits, int Discarded, bool NoCaseVolume, bool Cancelled);

/// <summary>GMP's parametric powder search (its PowderSynthesisViewModel, the Gordon's Reloading Tool window
/// PropellantSynthesisWin) without its window: <see cref="PowderSearch"/> finds powders near the load's own by a Vieille
/// factor, and <see cref="PowderSynthesis.Compute"/> works out each one's charge for the targets, with GMP's rules for
/// keeping or discarding a result. Nothing here changes the load or the user's database.</summary>
public static class PowderSynth
{
    /// <summary>"Maker Name Lot", as GMP lists a powder.</summary>
    public static string Text(PowderRow r) => string.Join(" ", new[] { r.Info.Maker, r.Info.Name, r.Info.LotId }.Where(s => s.Length > 0));

    /// <summary>Every powder to search: the library's, then the user's own (GMP's PowderSearch.Load); none without a database.</summary>
    public static IReadOnlyList<PowderRow> Rows(ReloadingDb db, UserDb? user)
    {
        try { return db.Available ? PowderSearch.Load(db, user) : PowderSearch.Rows([], user?.Entries("propellant") ?? []); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException || UserEntries.IsFileError(e)) { return []; }
    }

    /// <summary>The load powder's value of the factor, from its constants (GMP's OfLoad).</summary>
    public static double OwnValue(LoadDocument doc, PowderFactor factor) => new PowderRow(PowderSearch.OfLoad(doc), false, _ => "").Factor(factor);

    /// <summary>GMP's "Find": the powders whose factor lies within the ‰ window around the load powder's.</summary>
    public static IReadOnlyList<PowderRow> Find(LoadDocument doc, IEnumerable<PowderRow> rows, PowderFactor factor, double permille,
        PowderRange range, PowderSource source) =>
        PowderSearch.Find(rows, factor, OwnValue(doc, factor), permille, range, source);

    /// <summary>GMP refuses shotshell loads.</summary>
    public static bool IsShotshell(XDocument load) => GrtLoad.Parse(load).W.isShotShell;

    /// <summary>GMP's Start: each powder goes into a copy of the load and its charge is searched to the targets (already
    /// normalized). A powder the engine fails on, or whose rounded result is not valid for the targets, is discarded;
    /// a case with no room for powder ends the run, as it is the same for every powder. BNP1 seeds stay in memory.</summary>
    public static async Task<SynthRun> RunAsync(XDocument load, Settings settings, SynthTargets targets, SynthFilters filters,
        IReadOnlyList<PowderRow> powders, Action<int, string>? progress = null, Action<SynthHit>? found = null, CancellationToken ct = default)
    {
        var (w, _) = GrtLoad.Parse(load);
        var run = Bnp1PowderStore.InMemory(settings, ct);
        var hits = new List<SynthHit>();
        int discarded = 0;
        try
        {
            for (int i = 0; i < powders.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                string name = Text(powders[i]);
                progress?.Invoke(i, name);
                SynthResult r;
                try
                {
                    var copy = PowderSynthesis.WithPropellant(load, powders[i].Get);
                    r = await Task.Run(() => PowderSynthesis.Compute(copy, run, targets, ct), ct);
                }
                catch (Exception e) when (e is not OperationCanceledException) { discarded++; continue; }
                if (r.Error == PowderSynthesis.NoCaseVolume) return new(hits, powders.Count - hits.Count, true, false);
                if (r.Error != null || r.Result is not { } res || res.invalidData || res.invalidPressure || res.invalidPropellant
                    || !PowderSynthesis.IsValid(PowderSynthesis.Rounded(res, w.ps), targets, filters))
                {
                    discarded++;
                    continue;
                }
                var hit = new SynthHit(name, powders[i], r.ChargeKg, res, PowderSynthesis.Marks(PowderSynthesis.Rounded(res, w.ps), targets),
                    Level(res, w.pMaxZul));
                // closed while this charge was worked out: nothing more is shown
                if (ct.IsCancellationRequested) return new(hits, discarded, false, true);
                hits.Add(hit);
                found?.Invoke(hit);
            }
        }
        catch (OperationCanceledException) { return new(hits, discarded, false, true); }
        return new(hits, discarded, false, false);
    }

    /// <summary>GMP's pressure check (ResultView.Level): over at or above the cartridge's limit (bar), near above 90 %.</summary>
    public static PressureLevel Level(Result r, double maxBar) =>
        maxBar <= 0 ? PressureLevel.Unknown
        : r.MaxPressure >= maxBar ? PressureLevel.Over
        : r.MaxPressure > 0.9 * maxBar ? PressureLevel.Near
        : PressureLevel.Ok;

    /// <summary>A new load: the original with the found powder in it at the found charge. Never the original itself.
    /// The original's measurements and shot groups were shot with its own powder, so they are left out.</summary>
    public static LoadDocument LoadWith(XDocument load, SynthHit hit) => LoadWith(load, hit.Row, hit.ChargeKg);

    /// <summary>A new load: the original with <paramref name="powder"/> in it at <paramref name="chargeKg"/> (the finder
    /// opens its rows the same way). Never the original itself.</summary>
    public static LoadDocument LoadWith(XDocument load, PowderRow powder, double chargeKg)
    {
        var xml = PowderSynthesis.WithPropellant(load, powder.Get);
        xml.Root?.Element("InnerBallistikInput")?.Elements().Where(e => e.Name.LocalName.Equals("appendix", StringComparison.OrdinalIgnoreCase))
            .Elements().Where(e => e.Name.LocalName.ToLowerInvariant() is "measurement" or "shotgroup").Remove();
        var doc = new LoadDocument(xml);
        LoadEdit.SetBase(doc, Fields.Charge, chargeKg);
        return doc;
    }
}
