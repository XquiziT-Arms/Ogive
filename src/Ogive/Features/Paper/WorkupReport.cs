using Grt.Engine;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Workup;

namespace Ogive.Features.Paper;

/// <summary>A charge step of the report's ladder table: every text already in the user's language and units.</summary>
public sealed record ReportRow(string Charge, string ModelSpeed, string ModelPressure, string Status, string Logged, string Signs,
    string Flag, bool Flagged, bool Picked, bool Confirm);

/// <summary>A row of the report's sim-vs-measured table, and its point on the chart (display units; null: none).</summary>
public sealed record ReportCompare(string Charge, string Model, string Measured, string Difference, double ChargeShown,
    double? ModelShown, double? MeanShown, double? SdShown);

/// <summary>A string's shots and their signs, as logged.</summary>
public sealed record ReportString(string Title, string Flag, IReadOnlyList<string> Shots, string Note);

/// <summary>A shot-group photo the load holds (its picture as the card draws it) and its caption.</summary>
public sealed record ReportPhoto(string Caption, byte[] Data);

/// <summary>What the workup report prints: the plan and load, where the workup stands, the ladder with the model estimate
/// and the logged statistics, the model beside what was measured, every shot's pressure signs and the load's shot
/// group photos. It computes nothing itself: the model estimates are GMP's engine (<see cref="Simulation.RunAt"/>), the
/// statistics GMP's (<see cref="WorkupGuide.LoggedStats"/>), everything else what the user logged.</summary>
public sealed record WorkupReportModel
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required IReadOnlyList<(string Label, string Value)> Summary { get; init; }
    /// <summary>The stop-and-check banner when a stop rule is met; "" otherwise.</summary>
    public required string Banner { get; init; }
    public required IReadOnlyList<string> Status { get; init; }
    public required string Rules { get; init; }
    public required IReadOnlyList<ReportRow> Rows { get; init; }
    public required IReadOnlyList<ReportCompare> Compare { get; init; }
    public required string ChargeUnit { get; init; }
    public required string SpeedUnit { get; init; }
    public required string ModelNote { get; init; }
    public required IReadOnlyList<ReportString> Strings { get; init; }
    public required IReadOnlyList<ReportPhoto> Photos { get; init; }
    public required string MadeLine { get; init; }
    public required string DateText { get; init; }
}

/// <summary>The full workup report. <see cref="Build"/> reads a workup with the model estimates the
/// sheet ran; <see cref="WorkupReportPdf"/> prints it.</summary>
public static class WorkupReport
{
    /// <summary>At most this many shot-group photos.</summary>
    public const int MaxPhotos = 4;

    /// <summary>The distinct charges a workup's model estimates are run at.</summary>
    public static IReadOnlyList<double> Masses(Core.Store.Workup w) => w.Strings.Select(x => x.MassKg).Distinct().ToList();

    /// <summary>GMP's engine at each charge (<see cref="Simulation.RunAt"/>, as the workup guide runs it); null for a charge
    /// whose run fails. Off the screen's thread; stops between charges when cancelled.</summary>
    public static Dictionary<double, Simulation?> Models(System.Xml.Linq.XDocument snapshot, Settings settings, IEnumerable<double> masses, CancellationToken cancel)
    {
        var d = new Dictionary<double, Simulation?>();
        foreach (var kg in masses)
        {
            cancel.ThrowIfCancellationRequested();
            try { d[kg] = Simulation.RunAt(snapshot, settings, kg); }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException) { Trouble.Log("workup report model estimate", e); d[kg] = null; }
        }
        return d;
    }

    public static WorkupReportModel Build(LoadSession s, Core.Store.Workup w, IReadOnlyDictionary<double, Simulation?> models, UnitSet units,
        string barrelTitle, string planTitle, bool photos, string madeLine, string brassLot = "")
    {
        var load = PaperLoad.Of(s, units);
        var speedDef = units.Result(Quantity.Velocity);
        var chargeDef = Format.ChargeUnit(units);
        var lengthDef = units[Quantity.Length];
        int lengthDecimals = lengthDef == UnitCatalog.Inch ? 4 : 3;
        string speedUnit = Format.Label(speedDef), pressureUnit = Format.Label(units.Result(Quantity.Pressure)), chargeUnit = Format.Label(chargeDef);
        string Charge(double kg) => $"{Format.Charge(kg, units)} {chargeUnit}";
        string Speed(double? ms) => ms is { } v ? Format.Velocity(v, units) : "";
        string Length(double m) => Format.In(m, lengthDef, lengthDecimals);
        string Stats(int n, double? mean, double? sd, double? es) =>
            n < 2 || sd == null || es == null
                ? Loc.F("Workup.StatsOne", n, Speed(mean), speedUnit)
                : Loc.F("Workup.Stats", n, Speed(mean), Format.Number(sd.Value * speedDef.FromBase(1), 1), Format.Number(es.Value * speedDef.FromBase(1), 0), speedUnit);
        string SignsText(SignSummary x)
        {
            if (x.Shots == 0) return "";
            var parts = new List<string>();
            if (x.Primer != Signs.Normal) parts.Add(Loc.T("Workup.Primer." + x.Primer));
            if (x.EjectorMarks > 0) parts.Add(Loc.F("Workup.EjectorMarks", x.EjectorMarks));
            if (x.Bolt != Signs.Normal) parts.Add(Loc.T("Workup.Bolt." + x.Bolt));
            if (x.ExpansionMaxM is { } e) parts.Add(Loc.F("Workup.ExpansionUpTo", Length(e), Format.Label(lengthDef)));
            return parts.Count == 0 ? Loc.T("Workup.NoSigns") : string.Join(" · ", parts);
        }

        var measured = MeasuredSpread.Strings(s.Doc);
        var rows = WorkupGuide.Rows(w, kg => models.TryGetValue(kg, out var m) ? m : null, measured);

        // the plan and the load
        var summary = new List<(string, string)>();
        foreach (var (key, value) in new[]
        {
            ("Plan.Pdf.Caliber", load.Id.Caliber), ("Plan.Pdf.Bullet", load.Bullet), ("Plan.Pdf.Powder", load.Id.Powder),
            ("Fields.Primer", load.Primer), ("Plan.Pdf.Oal", load.Oal), ("Plan.Pdf.Barrel", load.Barrel),
            ("Plan.Pdf.Rifle", barrelTitle), ("Paper.Labels.Lot", brassLot), ("Paper.Report.Plan", planTitle),
            ("Paper.Report.Started", w.Created.Length > 0 ? EntryDates.Show(w.Created, Loc.Culture) : ""),
        })
            if (value.Trim().Length > 0) summary.Add((Loc.T(key), value.Trim()));

        // where it stands: the stop, the pick, the confirmation, the tick
        string banner = WorkupGuide.StopAt(rows) is { } stop
            ? Loc.F("Workup.StopBanner", Charge(stop), WorkupViewModel.ReasonsText(rows.Where(r => r.Flagged).SelectMany(r => r.Reasons).Distinct().Order()))
            : "";
        var status = new List<string>
        {
            w.PickedKg is { } p
                ? (WorkupGuide.CanPick(rows, p) ? Loc.F("Workup.Picked", Charge(p)) : Loc.F("Workup.PickedPastStop", Charge(p)))
                : Loc.T("Workup.PickNone"),
        };
        var confirm = w.PickedKg is { } pk ? rows.Where(r => r.String.Confirm && Workups.Same(r.String.MassKg, pk)).ToList() : [];
        status.Add(w.PickedKg == null ? Loc.T("Workup.ConfirmFirstPick")
            : confirm.Any(r => r.Flagged) ? Loc.F("Workup.StopAndCheckBecause", WorkupViewModel.ReasonsText(confirm.SelectMany(r => r.Reasons).Distinct().Order()))
            : confirm.Sum(r => r.String.Shots.Count) is int n and > 0 ? Loc.F("Workup.ConfirmShots", n)
            : Loc.T("Workup.ConfirmNoShots"));
        status.Add(w.Checked ? "☑ " + Loc.T("Workup.Checked") : "☐ " + Loc.T("Workup.Checked"));

        // the stop rules, as set
        var r0 = w.Rules;
        var rules = new List<string>
        {
            Loc.T("Workup.RulePrimer") + ": " + Loc.T("Workup.Rule." + Cap(r0.Primer)),
            Loc.T("Workup.RuleBolt") + ": " + Loc.T("Workup.Rule." + Cap(r0.Bolt)),
        };
        if (r0.Ejector) rules.Add(Loc.T("Workup.RuleEjector"));
        if (r0.ExpansionMaxM is { } ex) rules.Add(Loc.T("Workup.RuleExpansion") + ": " + Length(ex) + " " + Format.Label(lengthDef));
        if (r0.VelocityMaxMs is { } vx) rules.Add(Loc.T("Workup.RuleVelocity") + ": " + Speed(vx) + " " + speedUnit);
        if (r0.ModelLimit) rules.Add(Loc.T("Workup.RuleModel"));

        var table = new List<ReportRow>();
        var compare = new List<ReportCompare>();
        foreach (var r in rows)
        {
            string charge = r.String.Confirm ? Loc.F("Workup.ConfirmAt", Charge(r.String.MassKg)) : Charge(r.String.MassKg);
            var m = r.Model is { HasNumbers: true } mm ? mm : null;
            table.Add(new(charge,
                m != null ? Format.Velocity(m.Result.MuzzleVelocity, units) + " " + speedUnit : "",
                m != null ? Format.Pressure(m.Result.MaxPressure, units) + " " + pressureUnit : "",
                m != null ? Status.Of(m).Text : Loc.T("Workup.NoModelResult"),
                r.Logged.Shots == 0 ? Loc.T("Workup.NoShots") : Stats(r.Logged.Shots, r.Logged.VelocityMs, r.Logged.SdMs, r.Logged.EsMs),
                SignsText(r.Signs),
                r.Flagged ? Loc.F("Workup.StopAndCheckBecause", WorkupViewModel.ReasonsText(r.Reasons)) : r.PastStop ? Loc.T("Workup.PastStop") : "",
                r.Flagged || r.PastStop,
                !r.String.Confirm && w.PickedKg is { } kg && Workups.Same(kg, r.String.MassKg),
                r.String.Confirm));

            // the model beside what was measured: the load's measured string at the charge, else the logged shots
            int shots; double? mean, sd, es; string source;
            if (r.Measured is { } ms) { (shots, mean, sd, es) = (ms.Spread.Shots, ms.Spread.MeanMs, ms.Spread.SdMs, ms.Spread.EsMs); source = Loc.T("Paper.Report.FromLoad"); }
            else { (shots, mean, sd, es) = (r.Logged.Shots, r.Logged.VelocityMs, r.Logged.SdMs, r.Logged.EsMs); source = Loc.T("Paper.Report.FromLog"); }
            if (m == null && (shots == 0 || mean == null)) continue;
            double? modelMs = m?.Result.MuzzleVelocity;
            string diff = modelMs is { } a && mean is { } b && shots > 0
                ? Format.Signed((b - a > 0 ? "+" : "") + Format.Number((b - a) * speedDef.FromBase(1), 0)) + " " + speedUnit
                : "";
            compare.Add(new(charge,
                modelMs is { } mv ? Format.Velocity(mv, units) + " " + speedUnit : Loc.T("Workup.NoModelResult"),
                shots > 0 && mean != null ? Stats(shots, mean, sd, es) + " · " + source : Loc.T("Workup.NoShots"),
                diff,
                chargeDef.FromBase(r.String.MassKg),
                modelMs is { } mv2 ? speedDef.FromBase(mv2) : null,
                shots > 0 && mean is { } mn ? speedDef.FromBase(mn) : null,
                shots > 1 && sd is { } sv ? sv * speedDef.FromBase(1) : null));
        }

        // every shot's signs, string by string
        var strings = new List<ReportString>();
        foreach (var r in rows.Where(r => r.String.Shots.Count > 0))
        {
            var lines = new List<string>();
            for (int i = 0; i < r.String.Shots.Count; i++)
            {
                var shot = r.String.Shots[i];
                var parts = new List<string> { Loc.F("Paper.Report.ShotNo", i + 1) };
                parts.Add(shot.VelocityMs is { } v ? Speed(v) + " " + speedUnit : Loc.T("Paper.Report.NoVelocity"));
                parts.Add(Loc.T("Workup.ShotPrimer") + ": " + Loc.T("Workup.Primer." + shot.Primer));
                parts.Add(Loc.T("Workup.ShotBolt") + ": " + Loc.T("Workup.Bolt." + shot.Bolt));
                if (shot.Ejector) parts.Add(Loc.T("Workup.ShotEjector"));
                if (shot.ExpansionM is { } e) parts.Add(Loc.T("Workup.ShotExpansion") + ": " + Length(e) + " " + Format.Label(lengthDef));
                if (shot.Note.Trim().Length > 0) parts.Add(shot.Note.Trim());
                lines.Add(string.Join(" · ", parts));
            }
            string title = r.String.Confirm ? Loc.F("Workup.ConfirmAt", Charge(r.String.MassKg)) : Loc.F("Workup.ShotsAt", Charge(r.String.MassKg));
            if (r.String.Day.Length > 0 && EntryDates.Show(r.String.Day, Loc.Culture) is { Length: > 0 } day) title += " · " + day;
            strings.Add(new(title, r.Flagged ? Loc.F("Workup.StopAndCheckBecause", WorkupViewModel.ReasonsText(r.Reasons)) : "", lines, r.String.Note.Trim()));
        }

        // the load's shot-group photos, the sheets ticked "Show in report"
        var pictures = new List<ReportPhoto>();
        if (photos)
            foreach (var sheet in ShotGroups.Sheets(s.Doc).Where(x => x.ShowInReport))
            {
                if (pictures.Count >= MaxPhotos) break;
                if (ShotGroups.Picture(sheet.Sheet, -1) is not { } pic || pic.Data.Length == 0) continue;
                bool imperial = RangeDays.Imperial(units);
                string distance = sheet.Sheet.ShootDistanceM > 0
                    ? (imperial ? (sheet.Sheet.ShootDistanceM / 0.9144).ToString("0.##", Loc.Culture) + " yd" : sheet.Sheet.ShootDistanceM.ToString("0.##", Loc.Culture) + " m")
                    : "";
                pictures.Add(new(string.Join(" · ", new[] { sheet.Title, distance }.Where(x => x.Trim().Length > 0)), pic.Data));
            }

        string name = w.Name.Trim().Length > 0 ? w.Name.Trim() : Loc.T("Workup.Unnamed");
        return new()
        {
            Title = Loc.F("Paper.Report.Heading", name),
            Subtitle = string.Join("  ·  ", new[] { load.Heading(s.Title), load.Bullet, load.Id.Powder }.Where(x => x.Trim().Length > 0).Distinct()),
            Summary = summary,
            Banner = banner,
            Status = status,
            Rules = string.Join(" · ", rules),
            Rows = table,
            Compare = compare,
            ChargeUnit = chargeUnit,
            SpeedUnit = speedUnit,
            ModelNote = rows.Select(r => r.Model).FirstOrDefault(m => m is { ModelText.Length: > 0 }) is { } any
                ? Loc.T("Workup.ModelEstimateNote") + " " + any.ModelText : Loc.T("Workup.ModelEstimateNote"),
            Strings = strings,
            Photos = pictures,
            MadeLine = madeLine,
            DateText = DateTime.Now.ToString("d", Loc.Culture),
        };
    }

    static string Cap(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}
