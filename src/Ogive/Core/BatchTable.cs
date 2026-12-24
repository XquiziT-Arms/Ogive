using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>A load of a batch: its name in the table and its text; <see cref="Load"/> is null for a file that did not read
/// (<see cref="Problem"/> says why), which the table lists as one row that could not be read.</summary>
public sealed record BatchLoad(string Name, XDocument? Load, string Problem = "");

/// <summary>One row of the results table: a load with a variation. <see cref="Row"/> holds GMP's numbers in base units;
/// <see cref="EnergyJ"/> is GMP's muzzle energy. <see cref="Inputs"/> are the varied inputs as the run's copy of the load
/// has them (base units, after GMP's links), in <see cref="BatchTable.Varied"/>'s order; <see cref="Formulas"/> the formula
/// columns in the units shown. NaN is an empty cell.</summary>
/// Review: <see cref="ModelLabel"/> is GMP's label of the model the row ran in, <see cref="LimitBar"/> the
/// cartridge's pressure limit in bar (0 = none); the file names both.</summary>
public sealed record BatchTableRow(string Load, string Variation, bool Unreadable, BatchRow Row, double EnergyJ, double[] Inputs, double[] Formulas,
    string ModelLabel = "", double LimitBar = 0)
{
    public bool Ran => !Unreadable && Row.Ran;
}

/// <summary>The results table of a batch. Every load runs with every variation through GMP's engine,
/// as <see cref="Batch.Simulate"/> runs a job (a copy of the load written as the canvas writes it, then
/// <see cref="Simulation.Run"/>, which is GMP's <c>Interior.Run</c>), so its numbers are GMP's to the last digit. A row's
/// formula columns are worked out from its numbers in the units shown (<see cref="Names"/>). The load is never changed.</summary>
public sealed class BatchTable
{
    /// <summary>The names a formula may use for a run's results, in the units shown: the charge, the muzzle velocity, the
    /// peak pressure, the muzzle energy, the load ratio and the burnt share in %, GMP's barrel time (BT) and bullet lead time
    /// from 10 % of peak pressure (BLT) in ms, and the burnout point (empty while the powder still burns at the muzzle).</summary>
    public static readonly IReadOnlyList<string> ResultNames = ["charge", "velocity", "pressure", "energy", "loadratio", "burnt", "barreltime", "leadtime", "burnout"];

    /// <summary>Every name a formula may use: the results and each input's names (<see cref="BatchInputs"/>).</summary>
    public static IReadOnlyCollection<string> Names { get; } = ResultNames.Concat(BatchInputs.Names).Distinct().ToList();

    BatchTable(UnitSet units, IReadOnlyList<FieldDef> varied, IReadOnlyList<BatchFormula> formulas, IReadOnlyList<BatchTableRow> rows)
    {
        Units = units;
        Varied = varied;
        Formulas = formulas;
        Rows = rows;
        Ran = rows.Count(r => r.Ran);
        Unreadable = rows.Count(r => r.Unreadable);
        OutOfRange = rows.Count(r => !r.Unreadable && r.Row.Outcome == BatchOutcome.OutOfRange);
        Refused = rows.Count - Ran - Unreadable - OutOfRange;
    }

    public UnitSet Units { get; }
    public IReadOnlyList<FieldDef> Varied { get; }
    public IReadOnlyList<BatchFormula> Formulas { get; }
    public IReadOnlyList<BatchTableRow> Rows { get; }
    public int Ran { get; }
    public int Refused { get; }
    public int OutOfRange { get; }
    public int Unreadable { get; }
    /// <summary>Every run gave numbers.</summary>
    public bool AllRan => Ran == Rows.Count;

    /// <summary>How many runs <see cref="Run"/> makes.</summary>
    public static int CountOf(IReadOnlyList<BatchLoad> loads, BatchVariations variations) =>
        loads.Sum(l => l.Load == null ? 1 : Math.Max(1, variations.Rows.Count));

    /// <summary>Runs every load with every variation (each load once, as it is, when there are none) on background
    /// threads. <paramref name="progress"/> gets the count done. Cancelling throws <see cref="OperationCanceledException"/>.
    /// With <paramref name="ownModel"/> ("Model applies to: This tab only" is on) a load
    /// that remembers its own model (<see cref="LoadModel.Read"/>) runs in it, over <paramref name="settings"/>.</summary>
    public static BatchTable Run(IReadOnlyList<BatchLoad> loads, BatchVariations variations, IReadOnlyList<BatchFormula> formulas,
        Settings settings, UnitSet units, Action<int>? progress = null, CancellationToken ct = default, int workers = 0, bool ownModel = false)
    {
        var varied = variations.Columns.Select(c => c.Field).ToList();
        var rowsOf = variations.Rows.Count > 0 ? variations.Rows : [BatchVariation.AsIs];
        var jobs = new List<(BatchLoad Load, BatchVariation Variation, int Index)>();
        foreach (var l in loads)
            if (l.Load == null) jobs.Add((l, BatchVariation.AsIs, 0));
            else for (int i = 0; i < rowsOf.Count; i++) jobs.Add((l, rowsOf[i], i + 1));
        // the inputs read back from each copy: the varied ones and those a formula uses
        var used = formulas.SelectMany(f => f.Uses).Where(n => !ResultNames.Contains(n)).Distinct()
            .Select(n => (Name: n, Field: BatchInputs.Find(n)!)).Where(u => u.Field != null).ToList();
        var plain = Batch.Plain(settings, ct);
        var own = new Dictionary<XDocument, Settings>();   // Each load's own model, made before the threads start
        if (ownModel)
            foreach (var l in loads)
                if (l.Load is { } x && !own.ContainsKey(x) && LoadModel.Read(x) is { } m)
                    own[x] = Batch.Plain(m.Apply(settings) with { CompareGrt = false }, ct);
        var rows = Batch.Map(jobs, job =>
        {
            string label = job.Load.Load == null ? "" : job.Variation.Name.Length > 0 ? job.Variation.Name
                : variations.Rows.Count > 0 ? job.Index.ToString(CultureInfo.InvariantCulture) : "";
            var none = new double[varied.Count];
            Array.Fill(none, double.NaN);
            var noFormulas = new double[formulas.Count];
            Array.Fill(noFormulas, double.NaN);
            if (job.Load.Load is not { } load) return new BatchTableRow(job.Load.Name, label, true, BatchRow.Refused(), double.NaN, none, noFormulas);
            var copy = Change(load, job.Variation);
            if (copy == null) return new BatchTableRow(job.Load.Name, label, false, BatchRow.OutOfRange(), double.NaN, none, noFormulas);
            var sim = Simulation.Run(copy, LadderSweep.Pinned(copy, own.TryGetValue(load, out var mine) ? mine : plain));
            var row = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar);
            double energy = row.Ran ? sim.Result.MuzzleEnergy : double.NaN;
            var doc = new LoadDocument(copy);
            var inputs = varied.Select(f => LoadEdit.GetBase(doc, f)).ToArray();
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            if (formulas.Count > 0)
            {
                foreach (var (name, value) in ResultValues(row, energy, units)) values[name] = value;
                foreach (var (name, f) in used) values[name] = Shown(f, LoadEdit.GetBase(doc, f), units);
            }
            var shown = formulas.Select(f => row.Ran ? f.Evaluate(values) : double.NaN).ToArray();
            return new BatchTableRow(job.Load.Name, label, false, row, energy, inputs, shown, sim.Result.ModelLabel, sim.MaxAllowedBar);
        }, (job, e) =>
        {
            Trouble.Log("running a batch row", e);
            var none = new double[varied.Count];
            Array.Fill(none, double.NaN);
            var noFormulas = new double[formulas.Count];
            Array.Fill(noFormulas, double.NaN);
            return new BatchTableRow(job.Load.Name, job.Variation.Name, false, BatchRow.Refused(), double.NaN, none, noFormulas);
        }, workers, progress, ct);
        return new BatchTable(units, varied, formulas, rows);
    }

    /// <summary>A copy of the load with a variation's inputs written as the canvas writes them (<see cref="LoadEdit.SetBase"/>,
    /// GMP's links included), in the CSV's column order; the load as it is when the variation sets nothing. Null when a value
    /// is one GMP's engine does not take (<see cref="BatchInputs.Accepts"/>).</summary>
    public static XDocument? Change(XDocument load, BatchVariation variation)
    {
        var copy = new XDocument(load);
        if (variation.Values.Count == 0) return copy;
        if (variation.Values.Any(v => !BatchInputs.Accepts(v.Field, v.Base))) return null;
        var doc = new LoadDocument(copy);
        foreach (var (f, value) in variation.Values) LoadEdit.SetBase(doc, f, value);
        return doc.Snapshot();
    }

    /// <summary>A copy of the load shot in a barrel from the Rifles sheet: the barrel's length and twist, each where the
    /// barrel has it and GMP's engine takes it, are set on the copy (Batch and Manual check use it). A
    /// variation that sets them too is applied after this, so it wins. The load itself is not changed.</summary>
    public static XDocument OnBarrel(XDocument load, Store.BarrelSetup? barrel)
    {
        var copy = new XDocument(load);
        if (barrel is null || barrel.Id.Length == 0) return copy;
        var doc = new LoadDocument(copy);
        if (barrel.LengthM is { } m && BatchInputs.Accepts(Fields.BarrelLength, m)) LoadEdit.SetBase(doc, Fields.BarrelLength, m);
        if (barrel.TwistM is { } t && BatchInputs.Accepts(Fields.Twist, t)) LoadEdit.SetBase(doc, Fields.Twist, t);
        return doc.Snapshot();
    }

    /// <summary>A base-unit input in the unit it is shown in.</summary>
    public static double Shown(FieldDef f, double baseValue, UnitSet units) =>
        BatchInputs.ShownUnit(f, units) is { } u ? u.FromBase(baseValue) : baseValue;

    /// <summary>A run's results by name, in the units shown (NaN for those it has not).</summary>
    public static IEnumerable<(string Name, double Value)> ResultValues(BatchRow r, double energyJ, UnitSet units)
    {
        yield return ("charge", Format.ChargeUnit(units).FromBase(r.ChargeKg));
        yield return ("velocity", units.Result(Quantity.Velocity).FromBase(r.VelocityMs));
        yield return ("pressure", units.Result(Quantity.Pressure).FromBase(r.PressureBar));
        yield return ("energy", units.Result(Quantity.Energy).FromBase(energyJ));
        yield return ("loadratio", r.LoadRatio * 100);
        yield return ("burnt", r.Burnt * 100);
        yield return ("barreltime", r.BarrelTimeMs);
        yield return ("leadtime", r.LeadTimeMs);
        yield return ("burnout", r.BurnoutInBarrel ? LengthUnit(units).FromBase(r.BurnoutM) : double.NaN);
    }

    /// <summary>The unit of the burnout point (the barrel's).</summary>
    public static UnitDef LengthUnit(UnitSet units) => units[Fields.BarrelLength.UnitKey, Quantity.Length];
}

/// <summary>The results table as CSV that Excel reads: UTF-8 with a BOM (the writer adds it), commas,
/// CRLF line ends, numbers invariant with a point to the decimals the screen shows, in the units
/// shown, with the unit in the heading. Line 1 is a note that the numbers are model estimates; line 2 the headings; then one row per run.
/// The columns are always in this order: load, variation, outcome, model, pressure against the limit, charge, velocity, peak pressure, muzzle energy, load
/// ratio %, burnt %, barrel time BT ms, bullet lead time BLT ms, burnout point; then the varied inputs in the variation
/// CSV's order; then the formula columns in their order. A run that gave no numbers has empty number cells. Text cells
/// that a spreadsheet would read as a formula get a ' first (<see cref="LadderExport.Safe"/>).</summary>
public static class BatchCsv
{
    /// <summary>The number of fixed columns before the varied inputs.</summary>
    public const int FixedColumns = 14;

    /// <summary>The text columns before the numbers: load, variation, outcome, model, pressure limit.</summary>
    public const int TextColumns = 5;

    public static IReadOnlyList<string> Headings(BatchTable t)
    {
        var u = t.Units;
        string In(string key, string unit) => Loc.T(key) + " [" + unit + "]";
        var heads = new List<string>
        {
            Loc.T("Batch.Col.Load"), Loc.T("Batch.Col.Variation"), Loc.T("Batch.Col.Outcome"),
            Loc.T("Batch.Col.Model"), Loc.T("Batch.Col.Limit"),
            In("Batch.Col.Charge", Format.Label(Format.ChargeUnit(u))),
            In("Batch.Col.Velocity", Format.Label(u.Result(Quantity.Velocity))),
            In("Batch.Col.Pressure", Format.Label(u.Result(Quantity.Pressure))),
            In("Batch.Col.Energy", Format.Label(u.Result(Quantity.Energy))),
            In("Batch.Col.LoadRatio", "%"), In("Batch.Col.Burnt", "%"),
            In("Batch.Col.BarrelTime", "ms"), In("Batch.Col.LeadTime", "ms"),
            In("Batch.Col.Burnout", Format.Label(BatchTable.LengthUnit(u))),
        };
        foreach (var f in t.Varied)
            heads.Add(BatchInputs.ShownUnit(f, u) is { } unit ? f.FullLabel + " [" + Format.Label(unit) + "]" : f.FullLabel);
        heads.AddRange(t.Formulas.Select(f => f.Name));
        return heads;
    }

    /// <summary>A row's outcome in words.</summary>
    public static string Outcome(BatchTableRow r) => Loc.T(r.Unreadable ? "Batch.Outcome.Unreadable" : r.Row.Outcome switch
    {
        BatchOutcome.Ran => r.Row.ChargeTooHigh ? "Batch.Outcome.RanOverfull" : "Batch.Outcome.Ran",
        BatchOutcome.OutOfRange => "Batch.Outcome.OutOfRange",
        _ => "Batch.Outcome.Refused",
    });

    /// <summary>The model a row ran in, in Ogive's words ("" for a row that did not run).</summary>
    public static string Model(BatchTableRow r) =>
        r.Unreadable || r.Row.Outcome == BatchOutcome.OutOfRange ? ""
        : Simulation.ModelTextOf(r.ModelLabel) is { Length: > 0 } kolbe ? kolbe : Loc.T("W79Model.GordonsModel");

    /// <summary>The row's peak pressure against the cartridge's limit, as the badge says it
    /// ("Over the limit", …); "" for a row without numbers.</summary>
    public static string Limit(BatchTableRow r) => r.Ran ? Status.TextOf(r.Row.PressureBar, r.LimitBar) : "";

    /// <summary>A row's number cells in the units shown, invariant, to the decimals the screen shows them with (a 44.0 gr
    /// charge was written 43.99999999983301); "" for NaN. A formula of a row that ran but gave no number (a division by 0,
    /// the root of a negative) says so (<see cref="NoNumber"/>) instead of an empty cell.</summary>
    public static IReadOnlyList<string> Numbers(BatchTable t, BatchTableRow r)
    {
        var u = t.Units;
        var cells = new List<string>();
        var results = BatchTable.ResultValues(r.Row, r.EnergyJ, u).ToDictionary(p => p.Name, p => p.Value);
        bool ran = r.Ran;
        foreach (var name in BatchTable.ResultNames) cells.Add(ran ? ResultNumber(name, results[name], u) : "");
        for (int i = 0; i < t.Varied.Count; i++)
        {
            var f = t.Varied[i];
            cells.Add(Number(BatchTable.Shown(f, r.Inputs[i], u), BatchInputs.ShownUnit(f, u) is { } unit ? unit.Decimals : Math.Min(f.Decimals, 6)));
        }
        cells.AddRange(r.Formulas.Select(v => double.IsFinite(v) ? FormulaNumber(v, CultureInfo.InvariantCulture) : ran ? Cell(NoNumber) : ""));
        return cells;
    }

    /// <summary>The cell of a formula that gave no number for a row that ran.</summary>
    public static string NoNumber => Loc.T("Batch.Formula.NoNumber");

    /// <summary>A result in the units shown, to the screen's decimals (<see cref="Format.Charge"/>,
    /// <see cref="Format.MuzzleVelocity"/>, <see cref="Format.Pressure"/>, …), invariant and without thousands separators.</summary>
    public static string ResultNumber(string name, double v, UnitSet u)
    {
        if (!double.IsFinite(v)) return "";
        if (name == "charge") return v.ToString(Format.ChargeUnit(u).Symbol == "grain" ? "0.0#" : "0.00#", CultureInfo.InvariantCulture);
        return Number(v, name switch
        {
            "velocity" or "loadratio" or "burnt" => 1,
            "pressure" or "energy" => 0,
            "barreltime" or "leadtime" => 4,
            "burnout" => BatchTable.LengthUnit(u).Decimals,
            _ => 4,
        });
    }

    /// <summary>A number to a fixed count of decimals, invariant; "" for NaN.</summary>
    public static string Number(double v, int decimals) =>
        double.IsFinite(v) ? v.ToString("F" + Math.Clamp(decimals, 0, 6), CultureInfo.InvariantCulture) : "";

    /// <summary>A formula's value as the screen shows it: up to four decimals, fewer when they are 0.</summary>
    public static string FormulaNumber(double v, IFormatProvider culture, bool groups = false) =>
        v.ToString(Math.Abs(v) >= 1e9 || Math.Abs(v) < 1e-4 && v != 0 ? "G6" : groups ? "#,0.####" : "0.####", culture);

    /// <summary>The whole CSV text (without the BOM, which the file writer adds).</summary>
    public static string Write(BatchTable t)
    {
        var sb = new StringBuilder();
        sb.Append(Cell(Loc.T("Batch.CsvNote"))).Append("\r\n");
        sb.Append(string.Join(",", Headings(t).Select(Cell))).Append("\r\n");
        foreach (var r in t.Rows)
        {
            sb.Append(Cell(r.Load)).Append(',').Append(Cell(r.Variation)).Append(',').Append(Cell(Outcome(r)))
                .Append(',').Append(Cell(Model(r))).Append(',').Append(Cell(Limit(r)));
            foreach (var n in Numbers(t, r)) sb.Append(',').Append(n);
            sb.Append("\r\n");
        }
        return Format.FileText(sb.ToString());   // No soft hyphens or word joiners in a file
    }

    /// <summary>A text cell: made safe for a spreadsheet, quoted when it holds a comma, a quote, a line end or edge spaces.</summary>
    public static string Cell(string text)
    {
        string s = LadderExport.Safe(text ?? "");
        bool quote = s.IndexOfAny([',', '"', '\n', '\r', ';', '\t']) >= 0 || s.Length > 0 && (s[0] == ' ' || s[^1] == ' ');
        return quote ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
