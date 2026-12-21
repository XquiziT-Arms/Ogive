using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Card;

namespace Ogive.Features.Paper;

/// <summary>One binder page: a load's inputs, GMP's model estimate of it, the rifle and workup it belongs to, its
/// measurements and notes, every text already in the user's language and units.</summary>
public sealed record BinderPage
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required IReadOnlyList<(string Label, string Value)> Inputs { get; init; }
    /// <summary>The model estimate's figures; empty when the load gives no result.</summary>
    public required IReadOnlyList<(string Label, string Value)> Results { get; init; }
    public required string Status { get; init; }
    public required string ModelLine { get; init; }
    public required IReadOnlyList<(string Label, string Value)> Record { get; init; }
    public CardMeasurements? Measurements { get; init; }
    public required IReadOnlyList<CardNote> Notes { get; init; }
    public required string DateText { get; init; }
}

/// <summary>Binder pages: one load to a page, on A4 or Letter, with a margin on the left for the
/// hole punch (faint marks where the holes go: two on A4, three on Letter) and ruled lines to write on under the load.
/// The model estimate is GMP's engine of the load as saved (<see cref="Simulation.Run"/>), stamped as a simulation.</summary>
public static class Binder
{
    /// <summary>The hole-punch margin (mm) and the holes: their diameter and how far their centres are from the edge.</summary>
    public const double PunchMarginMm = 25, HoleMm = 6, HoleInsetMm = 12;
    /// <summary>Measured charges and note lines a page holds; the rest are left off ("+ n more").</summary>
    public const int MaxMeasured = 8, MaxNoteLines = 8;

    /// <summary>The load's model estimate, off the screen's thread (null when it fails).</summary>
    public static Simulation? Model(System.Xml.Linq.XDocument snapshot, Settings settings)
    {
        try { return Simulation.Run(snapshot, settings); }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("binder model estimate", e); return null; }
    }

    public static BinderPage Page(LoadDocument doc, string path, string title, Simulation? sim, UnitSet units, string rifle, string workup, string modelName)
    {
        var load = PaperLoad.Of(doc, path, units);
        var inputs = new List<(string, string)>();
        foreach (var (key, value) in new[]
        {
            ("Plan.Pdf.Caliber", load.Id.Caliber), ("Plan.Pdf.Bullet", load.Bullet), ("Plan.Pdf.Powder", load.Id.Powder),
            ("Plan.Pdf.Charge", load.Charge), ("Fields.Primer", load.Primer), ("Fields.Brass", load.Brass), ("Plan.Pdf.Oal", load.Oal),
            ("Fields.CaseCapacity", load.CaseVolume), ("Plan.Pdf.Barrel", load.Barrel), ("Fields.Twist", load.Twist),
            ("Fields.PowderTemperature", load.Temperature),
        })
            if (value.Trim().Length > 0) inputs.Add((Loc.T(key), value.Trim()));

        var results = new List<(string, string)>();
        string status = "", modelLine = "";
        if (sim is { HasNumbers: true } s)
        {
            var r = s.Result;
            string P(double bar) => Format.Pressure(bar, units) + " " + Format.Label(units.Result(Quantity.Pressure));
            results.Add((Loc.T("Paper.Binder.Velocity"), Format.MuzzleVelocity(r.MuzzleVelocity, units) + " " + Format.Label(units.Result(Quantity.Velocity))));
            results.Add((Loc.T("Canvas.PeakPressure"), P(r.MaxPressure)));
            if (s.MaxAllowedBar > 0)
            {
                results.Add((Loc.T("Paper.Binder.Limit"), P(s.MaxAllowedBar)));
                results.Add((Loc.T("Paper.Binder.OfLimit"), Format.OfLimit(s.PressureRatio) + " %"));
            }
            results.Add((Loc.T("Paper.Binder.Energy"), Format.Energy(r.MuzzleEnergy, units) + " " + Format.Label(units.Result(Quantity.Energy))));
            results.Add((Loc.T("Paper.Binder.Fill"), Format.Percent(r.LoadRatio, 1) + " %"));
            results.Add((Loc.T("Canvas.Burnt"), Format.Percent(r.z, 1) + " %"));
            results.Add((Loc.T("Canvas.BarrelTime"), Format.Milliseconds(r.MuzzleTime) + " ms"));
            status = Status.Of(s).Text;
            modelLine = Loc.T("Shell.Model") + ": " + (s.ModelText.Length > 0 ? s.ModelText : modelName);
        }

        var record = new List<(string, string)>();
        string rifleName = rifle.Trim().Length > 0 ? rifle.Trim() : load.RifleName;
        if (rifleName.Length > 0) record.Add((Loc.T("Plan.Pdf.Rifle"), rifleName));
        if (workup.Trim().Length > 0) record.Add((Loc.T("Paper.Binder.Workup"), workup.Trim()));

        return new()
        {
            Title = load.Heading(title),
            Subtitle = string.Join("  ·  ", new[] { title, load.Bullet, load.Id.Powder }.Where(x => x.Trim().Length > 0).Distinct()),
            Inputs = inputs,
            Results = results,
            Status = status,
            ModelLine = modelLine,
            Record = record,
            Measurements = CardExtras.Measurements(doc, units),
            Notes = CardExtras.NotesFor(doc),
            DateText = DateTime.Now.ToString("d", Loc.Culture),
        };
    }
}

/// <summary>The binder pages' PDF and preview.</summary>
public static class BinderPdf
{
    const double M = PaperPages.Margin, W = PaperPages.PageW;

    public static void Write(IReadOnlyList<BinderPage> pages, string path, CardPaper paper) => CardPdf.Replace(path, s => Write(pages, s, paper));

    public static byte[] ToBytes(IReadOnlyList<BinderPage> pages, CardPaper paper)
    {
        using var ms = new MemoryStream();
        Write(pages, ms, paper);
        return ms.ToArray();
    }

    static void Write(IReadOnlyList<BinderPage> pages, Stream to, CardPaper paper) =>
        PaperPages.Write(to, Loc.T("Paper.Binder.Kind"), string.Join(", ", pages.Select(p => p.Title)), paper, pages.Count,
            (ink, i, h) => Draw(ink, pages[i], paper, i, pages.Count, h, holes: true));

    public static byte[] PagePng(IReadOnlyList<BinderPage> pages, CardPaper paper, int index, int pixelWidth, CancellationToken cancel = default)
    {
        index = Math.Clamp(index, 0, pages.Count - 1);
        return PaperPages.Png(paper, pixelWidth, (ink, h) => Draw(ink, pages[index], paper, index, pages.Count, h, holes: true), cancel);
    }

    /// <summary>The left edge of a page's content (layout units): past the punch margin.</summary>
    public static double Left(CardPaper paper) => Binder.PunchMarginMm * PaperPages.PerMm(paper);

    /// <summary>The holes' centres (layout units from the top of the page): two 80 mm apart on A4, three 108 mm (4¼ in)
    /// apart on Letter, about the middle of the page, as the common punches make them.</summary>
    public static IReadOnlyList<double> Holes(CardPaper paper)
    {
        double per = PaperPages.PerMm(paper), mid = PaperPages.PageH(paper) / 2;
        return paper == CardPaper.Letter ? [mid - 108 * per, mid, mid + 108 * per] : [mid - 40 * per, mid + 40 * per];
    }

    /// <summary>For the tests: every text a page draws, the lowest content y and the page's height.</summary>
    internal static (List<string> Texts, double Bottom, double Height) Texts(BinderPage page, CardPaper paper)
    {
        var texts = new List<string>();
        double h = PaperPages.PageH(paper);
        double bottom = Draw(new PaperInk(null) { Seen = texts.Add }, page, paper, 0, 1, h, holes: true);
        return (texts, bottom, h);
    }

    /// <summary>Draws a page; returns the lowest y its content (not the ruled lines) reaches.</summary>
    static double Draw(PaperInk ink, BinderPage p, CardPaper paper, int index, int count, double h, bool holes)
    {
        double per = PaperPages.PerMm(paper), left = Left(paper), inner = W - M - left;
        double limit = h - PaperPages.FooterRoom;
        if (holes)
            foreach (var cy in Holes(paper))
                ink.Circle(Binder.HoleInsetMm * per, cy, Binder.HoleMm / 2 * per, PaperInk.P.Grid, 0.75, dashed: true);
        ink.Line(left - 10, M, left - 10, h - M, PaperInk.P.Grid, 0.5);

        double y = M;
        ink.Text(Loc.T("Paper.Binder.Kind").ToUpper(Loc.Culture), left, y, Spec.Micro, PaperInk.P.AccentInk);
        ink.Text(p.DateText, W - M, y, Spec.Small, PaperInk.P.TextMuted, right: true);
        y += PaperInk.LineHeight(Spec.Micro) + 4;
        ink.Text(PaperInk.Ellipsis(p.Title, Spec.Title, inner), left, y, Spec.Title, PaperInk.P.Text);
        y += PaperInk.LineHeight(Spec.Title) + 2;
        if (p.Subtitle.Length > 0)
        {
            ink.Text(PaperInk.Ellipsis(p.Subtitle, Spec.Body, inner), left, y, Spec.Body, PaperInk.P.TextMuted);
            y += PaperInk.LineHeight(Spec.Body) + 2;
        }
        y += 8;

        y = Section(ink, Loc.T("Paper.Binder.Load"), left, y, inner);
        y += PaperPages.Pairs(ink, p.Inputs, left, y, inner) + 10;

        y = Section(ink, Loc.T("Paper.Binder.Model"), left, y, inner);
        if (p.Results.Count == 0)
        {
            ink.Text(Loc.T("Paper.Binder.NoModel"), left, y, Spec.Body, PaperInk.P.TextMuted);
            y += PaperInk.LineHeight(Spec.Body) + 10;
        }
        else
        {
            // the stamp: a simulation, not load data
            string stamp = Loc.T("Card.Stamp");
            double sw = PaperInk.Width(stamp, Spec.Micro) + 16, sh = PaperInk.LineHeight(Spec.Micro) + 8;
            ink.Box(left, y, sw, sh, PaperInk.P.Danger, 1, 3);
            ink.Text(stamp, left + 8, y + 4, Spec.Micro, PaperInk.P.Danger);
            y += sh + 6;
            y += PaperPages.Pairs(ink, p.Results, left, y, inner) + 2;
            if (p.Status.Length > 0) { ink.Text(PaperInk.Ellipsis(p.Status, Spec.Strong, inner), left, y, Spec.Strong, PaperInk.P.Text); y += PaperInk.LineHeight(Spec.Strong) + 2; }
            if (p.ModelLine.Length > 0) { ink.Text(PaperInk.Ellipsis(p.ModelLine, Spec.Small, inner), left, y, Spec.Small, PaperInk.P.TextMuted); y += PaperInk.LineHeight(Spec.Small); }
            y += 10;
        }

        if (p.Record.Count > 0)
        {
            y = Section(ink, Loc.T("Paper.Binder.Record"), left, y, inner);
            y += PaperPages.Pairs(ink, p.Record, left, y, inner) + 10;
        }

        if (p.Measurements is { Rows.Count: > 0 } m)
        {
            y = Section(ink, Loc.T("CardExtra.Measurements"), left, y, inner);
            string[] heads = [Loc.T("CardExtra.Charge"), "n", Loc.T("CardExtra.Velocity"), Loc.T("CardExtra.Sd"), Loc.T("CardExtra.Es")];
            double[] widths = [inner * 0.34, inner * 0.08, inner * 0.26, inner * 0.16, inner * 0.16];
            double lh = PaperInk.LineHeight(Spec.Small) + 3, x = left;
            for (int c = 0; c < heads.Length; c++) { ink.Text(PaperInk.Ellipsis(heads[c].ToUpper(Loc.Culture), Spec.Micro, widths[c] - 6), x, y, Spec.Micro, PaperInk.P.TextMuted); x += widths[c]; }
            y += PaperInk.LineHeight(Spec.Micro) + 4;
            int shown = 0;
            foreach (var row in m.Rows.Take(Binder.MaxMeasured))
            {
                string[] cells = [row.Name + (row.Charge != "–" ? " · " + row.Charge + " " + m.ChargeUnit : ""), row.Shots, row.Velocity + " " + m.VelocityUnit, row.Sd, row.Es];
                x = left;
                for (int c = 0; c < cells.Length; c++) { ink.Text(PaperInk.Ellipsis(cells[c], Spec.Small, widths[c] - 6), x, y, Spec.Small, c == 0 ? PaperInk.P.Text : PaperInk.P.TextMuted); x += widths[c]; }
                y += lh;
                shown++;
            }
            int more = m.Rows.Count - shown + m.More;
            if (more > 0) { ink.Text(Loc.F("CardExtra.More", more), left, y, Spec.Small, PaperInk.P.TextMuted); y += lh; }
            y += 8;
        }

        if (p.Notes.Count > 0)
        {
            y = Section(ink, Loc.T("Plan.Pdf.Notes"), left, y, inner);
            string text = string.Join("\n", p.Notes.Select(n => n.Title.Trim().Length > 0 ? n.Title.Trim() + ": " + n.Text.Trim() : n.Text.Trim()));
            var lines = PaperInk.Wrap(text, Spec.Small, inner, Binder.MaxNoteLines);
            double lh = PaperInk.LineHeight(Spec.Small);
            foreach (var line in lines) { ink.Text(line, left, y, Spec.Small, PaperInk.P.TextMuted); y += lh; }
            y += 10;
        }
        double bottom = y;

        // ruled lines to write on, down to the foot
        if (limit - y > 60)
        {
            y = Section(ink, Loc.T("Paper.Binder.Handwritten"), left, y, inner);
            for (double ly = y + 22; ly <= limit - 4; ly += 22) ink.Line(left, ly, W - M, ly, PaperInk.P.Grid, 0.6);
        }
        PaperPages.Footer(ink, Loc.T("Canvas.SimulationNotLoadDataStart"), index, count, h, left);
        return bottom;
    }

    static double Section(PaperInk ink, string title, double x, double y, double inner)
    {
        ink.Text(PaperInk.Ellipsis(title.ToUpper(Loc.Culture), Spec.Micro, inner), x, y, Spec.Micro, PaperInk.P.TextMuted);
        y += PaperInk.LineHeight(Spec.Micro) + 3;
        ink.Line(x, y, W - M, y, PaperInk.P.Border, 0.6);
        return y + 6;
    }
}
