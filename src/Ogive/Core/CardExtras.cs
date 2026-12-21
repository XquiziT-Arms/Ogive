using Grt.Core;

namespace Ogive.Core;

/// <summary>One measured charge on the card: its name, charge, how many shots count, and GMP's statistics of them,
/// as text in the display units ("–" where a value is missing).</summary>
public sealed record CardMeasureRow(string Name, string Charge, string Shots, string Velocity, string Sd, string Es, string Pressure)
{
    /// <summary>The pressure column is shown only when some charge has a pressure; set on every row alike.</summary>
    public bool HasPressure { get; init; }
}

/// <summary>The measurements summary on the card: the rows, how many more charges did not fit, and the units.</summary>
public sealed record CardMeasurements(IReadOnlyList<CardMeasureRow> Rows, int More, string ChargeUnit, string VelocityUnit, string PressureUnit)
{
    /// <summary>The summary goes on when more charges were picked than the card's page holds: these boxes are drawn on the
    /// following pages of the PDF (each with its own rows; "and n more" only on the last).</summary>
    public IReadOnlyList<CardMeasurements> Continued { get; init; } = [];
    public bool HasMore => More > 0;
    public bool HasPressure => Rows.Any(r => r.HasPressure);
    public string MoreText => Loc.F("CardExtra.More", More);
}

/// <summary>One group's lines on the card: its name, colour index, shots ("Shots 5"), and ES and mean radius as length and
/// MOA, each with its label.</summary>
public sealed record CardGroupLine(int Index, string Name, string Shots, string Es, string MeanRadius);

/// <summary>The shot group on the card: the sheet's title, its target drawing, the distance and one line a group.</summary>
public sealed record CardShotGroup(string Title, TargetPicture Picture, string Distance, IReadOnlyList<CardGroupLine> Lines)
{
    /// <summary>More groups than the page holds, or groups of other sheets: boxes for the following pages of the PDF.</summary>
    public IReadOnlyList<CardShotGroup> Continued { get; init; } = [];
}

/// <summary>A charge the card can show: its key (sheet and charge, as <see cref="CardExtras.Measurements"/> reads
/// them), the text in the Save sheet and whether the card's first page would take it by default. The key is a position,
/// not an identity: it holds only while the modal sheet is open (the load cannot change under it), so picks are never
/// kept past it.</summary>
public sealed record CardChargeChoice(string Key, string Text, bool Default);

/// <summary>A shot group the card can show, likewise (the key is the group's sheet and index).</summary>
public sealed record CardGroupChoice(string Key, string Text, bool Default);

/// <summary>What the user ticked for the card. A null set means the default: the first <see cref="CardExtras.MaxRows"/>
/// charges, and the first sheet's first <see cref="CardExtras.MaxGroups"/> groups: the one-page card.</summary>
public sealed record CardPick(IReadOnlySet<string>? Charges = null, IReadOnlySet<string>? Groups = null)
{
    /// <summary>The load's notes go on the card (off by default).</summary>
    public bool Notes { get; init; }
}

/// <summary>One of the load's notes as the card prints it.</summary>
public sealed record CardNote(string Title, string Text);

/// <summary>What the load card can carry besides the simulation: the measurements summary and a shot group, built
/// from the load's appendix with GMP's own statistics (<see cref="ChargeStats"/>, <see cref="ShotGroupStats"/>).
/// Each is null when the load has no such data, so the card's tick box is only offered when there is something.</summary>
public static class CardExtras
{
    /// <summary>The notes for the card, in tab order, read as the Notes page reads them.</summary>
    public static IReadOnlyList<CardNote> NotesFor(LoadDocument doc) =>
        Notes.List(doc).Select(n => new CardNote(n.Title, n.Text)).ToList();

    /// <summary>What one page of the card holds; more go on the next pages of the PDF.</summary>
    public const int MaxRows = 6, MaxGroups = 3;
    /// <summary>A pick that runs over a page by no more than this stays on it (the page is drawn a little smaller),
    /// as a page holding one or two more rows alone would be a page wasted (1.1). The default ticks stay at
    /// <see cref="MaxRows"/> and <see cref="MaxGroups"/>.</summary>
    public const int RowsOver = 2, GroupsOver = 1;
    /// <summary>How many rows the first page holds for <paramref name="count"/> ticked charges.</summary>
    public static int FirstPageRows(int count) => count <= MaxRows + RowsOver ? count : MaxRows;
    /// <summary>How many groups one box holds for <paramref name="count"/> ticked groups of a sheet.</summary>
    public static int BoxGroups(int count) => count <= MaxGroups + GroupsOver ? count : MaxGroups;
    /// <summary>What a following page holds: the rows of one summary box, or the boxes of groups.</summary>
    const int PageRows = 24;
    const double MmPerInch = 25.4, MPerYard = 0.9144;

    /// <summary>The measured charges, in order, with at least one shot that counts (a velocity, or else a pressure: a
    /// strain-gauge-only charge shows "–" for its speeds, as GMP's report prints only its pressure row), read and summed
    /// up by the same code as the Measured page (<see cref="Ogive.Core.Measurements.Summary"/>), so both count the same
    /// shots and show the same figures (the card rounds the average and ES to whole units, for room). As GMP's report:
    /// a tab whose "Show in report" box is unticked is left out, and so is a charge left out of the report.</summary>
    public static CardMeasurements? Measurements(LoadDocument doc, UnitSet units, CardPick? pick = null)
    {
        var v = units.Result(Quantity.Velocity);
        var p = units.Result(Quantity.Pressure);
        var all = new List<(string Key, CardMeasureRow Row)>();
        foreach (var (key, sheet, i, c) in Charges(doc))
        {
            var m = Ogive.Core.Measurements.Summary(c);
            int shots = m.Shots > 0 ? m.Shots : c.Shots.Count(x => !x.Excluded && x.PressureBar > 0);
            if (shots == 0 || !c.ShowInReport) continue;
            all.Add((key, new(
                Ogive.Core.Measurements.ChargeName(c, i),
                c.MassKg > 0 ? Format.Charge(c.MassKg, units) : "–",
                shots.ToString(Loc.Culture),
                m.VelocityMs is { } avg ? Format.In(avg, v, 0) : "–",
                m.SdMs is { } sd ? Format.In(sd, v, 1) : "–",
                m.EsMs is { } es ? Format.In(es, v, 0) : "–",
                m.PressureBar is { } bar ? Format.In(bar, p, 0) : "–")));
        }
        var chosen = pick?.Charges is { } ticked ? all.Where(x => ticked.Contains(x.Key)).ToList() : all.Take(MaxRows).ToList();
        if (chosen.Count == 0) return null;
        bool anyP = chosen.Any(r => r.Row.Pressure != "–");
        var rows = chosen.Select(r => r.Row with { HasPressure = anyP }).ToList();
        // "and n more" says what did not fit the one-page card; a pick is shown whole (on further pages), so nothing is left
        int more = pick?.Charges == null ? all.Count - rows.Count : 0;
        string cu = Format.Label(Format.ChargeUnit(units)), vu = Format.Label(v), pu = Format.Label(p);
        // the first page's rows, then boxes of PageRows for the pages after it; "and n more" closes the last box
        int onFirst = FirstPageRows(rows.Count);
        var chunks = rows.Skip(onFirst).Chunk(PageRows).Select(c => c.ToList()).ToList();
        var first = rows.Take(onFirst).ToList();
        CardMeasurements Box(List<CardMeasureRow> r, bool last) => new(r, last ? more : 0, cu, vu, pu);
        return Box(first, chunks.Count == 0) with { Continued = chunks.Select((c, k) => Box(c, k == chunks.Count - 1)).ToList() };
    }

    /// <summary>Every charge of a tab ticked "Show in report", with the key the card's choice uses.</summary>
    static IEnumerable<(string Key, Ogive.Core.MeasureSheet Sheet, int Index, Charge Charge)> Charges(LoadDocument doc)
    {
        int si = 0;
        foreach (var sheet in Ogive.Core.Measurements.Sheets(doc).Where(x => x.ShowInReport))
        {
            for (int i = 0; i < sheet.Charges.Count; i++) yield return ($"{si}:{i}", sheet, i, sheet.Charges[i]);
            si++;
        }
    }

    /// <summary>The charges the Save sheet offers (the ones <see cref="Measurements"/> would show, in order); the first
    /// <see cref="MaxRows"/> are the default.</summary>
    public static IReadOnlyList<CardChargeChoice> ChargeChoices(LoadDocument doc, UnitSet units)
    {
        var keys = new List<(string Key, string Text)>();
        foreach (var (key, sheet, i, c) in Charges(doc))
        {
            var m = Ogive.Core.Measurements.Summary(c);
            int shots = m.Shots > 0 ? m.Shots : c.Shots.Count(x => !x.Excluded && x.PressureBar > 0);
            if (shots == 0 || !c.ShowInReport) continue;
            string charge = c.MassKg > 0 ? "  ·  " + Format.Charge(c.MassKg, units) + " " + Format.Label(Format.ChargeUnit(units)) : "";
            keys.Add((key, Ogive.Core.Measurements.ChargeName(c, i) + charge));
        }
        return keys.Select((k, n) => new CardChargeChoice(k.Key, k.Text, n < MaxRows)).ToList();
    }

    /// <summary>The first sheet ticked "Show in report" (GMP's tab box, which its report follows) with a picture and a
    /// group that has hits: its drawing (no group stands out) and the groups' figures.</summary>
    public static CardShotGroup? ShotGroup(LoadDocument doc, bool imperial, CardPick? pick = null) => ShotGroup(doc, imperial, imperial, pick);

    /// <summary>As <see cref="ShotGroup(LoadDocument, bool, CardPick?)"/> in the units shown: the distance by the range
    /// row, group sizes by the length row.</summary>
    public static CardShotGroup? ShotGroup(LoadDocument doc, UnitSet units, CardPick? pick = null) =>
        ShotGroup(doc, UnitRows.LengthImperial(units), Store.RangeDays.Imperial(units), pick);

    static CardShotGroup? ShotGroup(LoadDocument doc, bool imperial, bool rangeImperial, CardPick? pick)
    {
        var boxes = new List<CardShotGroup>();
        int si = 0;
        foreach (var s in ShotGroups.Sheets(doc).Where(x => x.ShowInReport))
        {
            var sheet = s.Sheet;
            int sheetNo = si++;
            var shown = sheet.Groups.Select((g, i) => (g, i)).Where(x => x.g.Hits.Any()).ToList();
            if (pick?.Groups is { } ticked) shown = shown.Where(x => ticked.Contains($"{sheetNo}:{x.i}")).ToList();
            else if (boxes.Count > 0) break;                        // the default: the first sheet with hits only
            if (shown.Count == 0) continue;
            if (ShotGroups.Picture(sheet, -1) is not { } picture) continue;
            string distance = rangeImperial
                ? (sheet.ShootDistanceM / MPerYard).ToString("0.##", Loc.Culture) + " yd"
                : sheet.ShootDistanceM.ToString("0.##", Loc.Culture) + " m";
            var take = pick?.Groups == null ? shown.Take(MaxGroups) : shown;
            var lines = new List<CardGroupLine>();
            foreach (var (g, i) in take)
            {
                if (ShotGroups.Figures(sheet, g) is not { } f) continue;
                lines.Add(new(i, GroupName(g, i), Loc.F("CardExtra.ShotsLine", f.Count),
                    Loc.F("CardExtra.EsLine", f.HasScale ? Length(f.EsMm, imperial) + Angle(f.EsMm, f.DistanceM) : ShotGroupText.Px(f.EsPx)),
                    Loc.F("CardExtra.MrLine", f.HasScale ? Length(f.MeanRadiusMm, imperial) + Angle(f.MeanRadiusMm, f.DistanceM) : "–")));
            }
            // a sheet's groups go MaxGroups to a box; the picture is drawn in each, so a box stands on its own
            foreach (var chunk in lines.Chunk(BoxGroups(lines.Count))) boxes.Add(new(s.Title, picture, distance, chunk));
            if (pick?.Groups == null) break;
        }
        if (boxes.Count == 0) return null;
        // the first box is page 1's; the rest go PageGroupBoxes to a page
        return boxes[0] with { Continued = boxes.Skip(1).ToList() };
    }

    /// <summary>The groups the Save sheet offers: every group with a hit on a tab ticked "Show in report" that has a
    /// picture; the first sheet's first <see cref="MaxGroups"/> are the default.</summary>
    public static IReadOnlyList<CardGroupChoice> GroupChoices(LoadDocument doc)
    {
        var list = new List<(string Key, string Text, bool First)>();
        int si = 0;
        bool firstSheet = true;
        foreach (var s in ShotGroups.Sheets(doc).Where(x => x.ShowInReport))
        {
            int sheetNo = si++;
            if (ShotGroups.Picture(s.Sheet, -1) is null) continue;
            int n = 0;
            for (int i = 0; i < s.Sheet.Groups.Count; i++)
            {
                var g = s.Sheet.Groups[i];
                if (!g.Hits.Any()) continue;
                list.Add(($"{sheetNo}:{i}", s.Title + "  ·  " + GroupName(g, i), firstSheet && n++ < MaxGroups));
            }
            if (n > 0) firstSheet = false;
        }
        return list.Select(x => new CardGroupChoice(x.Key, x.Text, x.First)).ToList();
    }

    /// <summary>A group's name, or "Group n" for one GMP left unnamed: the same in the Save sheet and on the card.</summary>
    static string GroupName(ShotGroup g, int index) => g.Name.Length > 0 ? g.Name : Loc.F("Group.GroupName", index + 1);

    static string Length(double mm, bool imperial) => ShotGroupText.Length(mm, imperial);

    // no angle without a distance (GMP's sheet can hold 0)
    static string Angle(double mm, double distanceM) => distanceM > 0 ? "  ·  " + ShotGroupText.Moa(mm, distanceM) : "";
}
