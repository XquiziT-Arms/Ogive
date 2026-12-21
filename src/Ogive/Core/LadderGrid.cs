using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>What a two-input ladder steps through across its columns.</summary>
public enum GridAcross { Charge, SeatingDepth }

/// <summary>What a two-input ladder steps through down its rows.</summary>
public enum GridDown { SeatingDepth, Oal, Temperature, BarrelLength }

/// <summary>What a two-input ladder's cells show.</summary>
public enum GridShow { Velocity, Pressure, BarrelTime, Fill }

/// <summary>A ladder over two inputs at once: the charge (or the seating depth) across, the seating depth, the
/// cartridge's overall length, the powder temperature or the barrel length down. Every cell is one run of GMP's
/// engine on a copy of the load with the row's value written the way Ogive's canvas writes it
/// (<see cref="LoadEdit.SetBase"/>, Ogive's own class, whose seating depth/overall length link is GMP's:
/// <c>DocumentViewModel.SeatFromOal</c> and <c>OalFromSeating</c>; a temperature goes into the powder's own temperature,
/// which GMP's models read through their temperature coefficients). With the charge
/// across, a cell is GMP's own ladder step (<c>LadderDriver.RunAt</c>, through <see cref="Simulation.RunAt"/>);
/// with the seating depth across, the depth is written too and the copy runs through <c>Interior.Run</c>
/// (<see cref="Simulation.Run"/>), as the one-input seating-depth ladder does. In BNP1 mode every cell uses the burn
/// rate of the load itself, resolved once (<see cref="LadderSweep.Pinned"/>), as the one-input ladders do. Rows is
/// filled from the top; a row is null until it has run.</summary>
public sealed class LadderGrid
{
    /// <summary>Most columns across and rows down: 21 × 15 cells is about a third of a second of runs.</summary>
    public const int MaxColumns = 21, MaxRows = 15;

    LadderGrid(GridAcross acrossBy, IReadOnlyList<double> across, IReadOnlyList<double> downs, GridDown down, double maxAllowedBar,
        double loadChargeKg, double loadAcross, double loadDown)
    {
        AcrossBy = acrossBy;
        Across = across;
        Downs = downs;
        Down = down;
        MaxAllowedBar = maxAllowedBar;
        LoadChargeKg = loadChargeKg;
        LoadAcross = loadAcross;
        LoadDown = loadDown;
        _rows = new IReadOnlyList<LadderPoint>?[downs.Count];
    }

    readonly IReadOnlyList<LadderPoint>?[] _rows;

    /// <summary>What runs across.</summary>
    public GridAcross AcrossBy { get; }
    /// <summary>The values across, in GMP's base unit (kg for a charge, m for a seating depth).</summary>
    public IReadOnlyList<double> Across { get; }
    /// <summary>The values down, in GMP's base unit (m, or °C for a temperature).</summary>
    public IReadOnlyList<double> Downs { get; }
    public GridDown Down { get; }
    public double MaxAllowedBar { get; }
    public double LoadChargeKg { get; }
    /// <summary>The load's own value across and down (base units).</summary>
    public double LoadAcross { get; }
    public double LoadDown { get; }
    /// <summary>Each row's runs, one per value across (a point's <see cref="LadderPoint.Value"/> is that value);
    /// null until the row has run.</summary>
    public IReadOnlyList<IReadOnlyList<LadderPoint>?> Rows => _rows;
    public bool Complete => _rows.All(r => r != null);

    public LadderPoint? Cell(int row, int column) =>
        row >= 0 && row < _rows.Length && _rows[row] is { } r && column >= 0 && column < r.Count ? r[column] : null;

    public static FieldDef Field(GridDown down) => down switch
    {
        GridDown.Oal => Fields.Oal,
        GridDown.Temperature => Fields.Temperature,
        GridDown.BarrelLength => Fields.BarrelLength,
        _ => Fields.SeatingDepth,
    };

    public static FieldDef Field(GridAcross across) => across == GridAcross.SeatingDepth ? Fields.SeatingDepth : Fields.Charge;

    /// <summary>False for a pair that moves one input twice: the seating depth across with the seating depth or the
    /// overall length (which is linked to it) down.</summary>
    public static bool Allowed(GridAcross across, GridDown down) =>
        across == GridAcross.Charge || down is GridDown.Temperature or GridDown.BarrelLength;

    /// <summary>A grid with its rows still to run, the charge across.</summary>
    public static LadderGrid Plan(XDocument load, GridDown down, IReadOnlyList<double> charges, IReadOnlyList<double> downs) =>
        Plan(load, GridAcross.Charge, down, charges, downs);

    /// <summary>A grid with its rows still to run.</summary>
    public static LadderGrid Plan(XDocument load, GridAcross acrossBy, GridDown down, IReadOnlyList<double> across, IReadOnlyList<double> downs)
    {
        if (!Allowed(acrossBy, down)) throw new ArgumentException($"{acrossBy} across with {down} down moves one input twice.", nameof(down));
        var (w, p) = GrtLoad.Parse(load);
        var doc = new LoadDocument(new XDocument(load));
        return new(acrossBy, across.Take(MaxColumns).ToList(), downs.Take(MaxRows).ToList(), down, w.pMaxZul, p.mc,
            LoadEdit.GetBase(doc, Field(acrossBy)), LoadEdit.GetBase(doc, Field(down)));
    }

    sealed record Pin(XDocument Load, Settings Given, Settings With);
    Pin? _pin;

    /// <summary>The settings every cell runs with (<see cref="LadderSweep.Pinned"/>), resolved once per grid rather
    /// than once per row.</summary>
    Settings PinnedFor(XDocument load, Settings settings)
    {
        if (_pin is { } pin && ReferenceEquals(pin.Load, load) && ReferenceEquals(pin.Given, settings)) return pin.With;
        var with = LadderSweep.Pinned(load, settings);
        _pin = new(load, settings, with);
        return with;
    }

    /// <summary>Runs one row (from the caller's thread; its cells side by side on the batch's threads) and keeps it.
    /// The same row always gives the same runs.</summary>
    public IReadOnlyList<LadderPoint> RunRow(XDocument load, Settings settings, int row, CancellationToken ct = default)
    {
        var with = PinnedFor(load, settings);
        // the load's own value down or across is the load's own number, not written back from the base unit (I4)
        var doc = new LoadDocument(new XDocument(load));
        if (Downs[row] != LoadDown) LoadEdit.SetBase(doc, Field(Down), Downs[row]);
        var rowLoad = doc.Snapshot();
        // The cells run at once on the batch's threads, repeats from memory, each in its place; a charge step
        // reads the row's load as a ladder step does, another cell's copy is written on the thread that runs it
        string? stamp = AcrossBy == GridAcross.Charge ? RunCache.StampOf(rowLoad) : null;
        var sims = Batch.Sweep(Across.Count, i =>
        {
            if (AcrossBy == GridAcross.Charge) return RunCache.Shared.RunAt(rowLoad, with, Across[i], stamp: stamp);
            var cell = new LoadDocument(new XDocument(rowLoad));
            if (Across[i] != LoadAcross) LoadEdit.SetBase(cell, Field(AcrossBy), Across[i]);
            return RunCache.Shared.Run(cell.Snapshot(), with);
        }, ct);
        var points = new List<LadderPoint>(Across.Count);
        for (int i = 0; i < sims.Length; i++) points.Add(new(Across[i], sims[i]));
        return _rows[row] = points;
    }

    /// <summary>Plans and runs every row; <paramref name="rowDone"/> hears of each row as it finishes (from the
    /// thread running it).</summary>
    public static LadderGrid Run(XDocument load, Settings settings, GridDown down, IReadOnlyList<double> charges, IReadOnlyList<double> downs,
        Action<int>? rowDone = null, CancellationToken ct = default) =>
        Run(load, settings, GridAcross.Charge, down, charges, downs, rowDone, ct);

    public static LadderGrid Run(XDocument load, Settings settings, GridAcross acrossBy, GridDown down, IReadOnlyList<double> across,
        IReadOnlyList<double> downs, Action<int>? rowDone = null, CancellationToken ct = default)
    {
        var grid = Plan(load, acrossBy, down, across, downs);
        using var run = LongRuns.Begin(grid.Downs.Count, "Win.Run.Grid");   // The taskbar's progress
        for (int i = 0; i < grid.Downs.Count; i++)
        {
            grid.RunRow(load, settings, i, ct);
            rowDone?.Invoke(i);
            run?.Report(i + 1);
        }
        run?.Done();
        return grid;
    }

    /// <summary>The number a cell shows: m/s, bar, ms (GMP's barrel time, <c>Result.MuzzleTime</c>) or the load
    /// ratio (fraction); null when the cell did not run.</summary>
    public static double? Value(LadderPoint p, GridShow show) => !p.Valid ? null : show switch
    {
        GridShow.Pressure => p.Sim.Result.MaxPressure,
        GridShow.BarrelTime => p.Sim.Result.MuzzleTime,
        GridShow.Fill => p.Sim.Result.LoadRatio,
        _ => p.Sim.Result.MuzzleVelocity,
    };
}
