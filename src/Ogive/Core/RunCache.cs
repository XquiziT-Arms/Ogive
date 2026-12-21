using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>Repeat runs of GMP's engine come from memory. A run is kept under a key made of
/// everything its numbers depend on, and of nothing else:
/// <list type="bullet">
/// <item>the load's whole text (its SHA-256: every input, the load's own units and its saved ladder are in it);</item>
/// <item>GMP's settings, every field (the record's own equality, so a field GMP adds later is in the key too), with the
///   BNP1 resolver replaced by the powder it gives for this load (the BNP1 store's fits, edits and seeds);</item>
/// <item>the charge of a ladder step (its bits) and whether the step is compared with the other model;</item>
/// <item><see cref="DataVersion"/> (raised when the database or the user's entries change) and the engine's build
///   (<see cref="EngineVersion"/>).</item>
/// </list>
/// The units on screen are not in the key: they never reach the engine, and a run is kept in GMP's base units.
/// A run from memory is the very object the engine's run gave, so its numbers are the same to the bit. The memory is
/// bounded (<see cref="BudgetBytes"/> and <see cref="MaxEntries"/>), least recently used first out; nothing is written
/// to disk.</summary>
public sealed class RunCache
{
    /// <summary>The one the app uses: 64 MB, about 150 runs of 2,000 points.</summary>
    public static RunCache Shared { get; } = new(64L << 20);

    /// <summary>Summary rows of batch runs (<see cref="Batch.Simulate"/>): small, so many are kept.</summary>
    internal static RowCache Rows { get; } = new(20_000);

    public RunCache(long budgetBytes, int maxEntries = 4096)
    {
        BudgetBytes = Math.Max(0, budgetBytes);
        MaxEntries = Math.Max(0, maxEntries);
    }

    public long BudgetBytes { get; }
    public int MaxEntries { get; }

    static readonly AsyncLocal<bool> _reference = new();

    /// <summary>True inside <see cref="Reference"/>: every sweep runs on one thread and nothing is taken from memory or
    /// kept, as Ogive ran in earlier versions.</summary>
    public static bool InReference => _reference.Value;

    /// <summary>Until disposed, this flow of work (and the threads it starts) runs every sweep on one thread
    /// with no memory: the one-core runs the parallel and remembered ones are checked against (tests, self-test).</summary>
    public static IDisposable Reference()
    {
        bool was = _reference.Value;
        _reference.Value = true;
        return new Restore(() => _reference.Value = was);
    }

    sealed class Restore(Action undo) : IDisposable
    {
        int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) undo(); }
    }

    static long _dataVersion;

    /// <summary>Raised by <see cref="DataChanged"/>: part of every key, so a run made before a database change is never
    /// given after it.</summary>
    public static long DataVersion => Interlocked.Read(ref _dataVersion);

    /// <summary>The database or the user's entries changed: every kept run is let go, and no key made before matches.</summary>
    public static void DataChanged()
    {
        Interlocked.Increment(ref _dataVersion);
        Shared.Clear();
        Rows.Clear();
    }

    /// <summary>The build of GMP's engine and core this process runs (their modules' ids): a new build is a new key.</summary>
    public static readonly Guid EngineVersion = Combine(typeof(Solver).Assembly.ManifestModule.ModuleVersionId,
        typeof(Interior).Assembly.ManifestModule.ModuleVersionId);

    static Guid Combine(Guid a, Guid b)
    {
        var x = a.ToByteArray();
        var y = b.ToByteArray();
        for (int i = 0; i < x.Length; i++) x[i] ^= (byte)(y[i] * 31 + i);
        return new Guid(x);
    }

    /// <summary>What a run's numbers depend on. <see cref="Settings"/> has no resolver (the powder stands for it).</summary>
    internal readonly record struct Key(string Load, Settings Settings, Bnp1Powder? Powder, long ChargeBits, byte Kind, long Data, Guid Engine);

    const byte KindRun = 0, KindStep = 1, KindStepCompared = 2;

    /// <summary>The load's text as a key: its SHA-256, so a key stays small whatever the load's size.</summary>
    internal static string StampOf(XDocument load) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(load.ToString(SaveOptions.DisableFormatting))));

    /// <summary>The settings with the BNP1 powder resolved once for <paramref name="load"/> (as GMP's engine resolves it:
    /// a failing lookup is no powder, a cancel is thrown), and that powder. GMP's "compare" is kept. In the other model
    /// the settings are as given and the powder null.</summary>
    public static (Settings With, Bnp1Powder? Powder) Pin(XDocument load, Settings settings)
    {
        if (settings.Model != InteriorModel.Bnp1) return (settings, null);
        Bnp1Powder? powder = null;
        try { powder = settings.Bnp1Powder?.Invoke(load); }
        catch (Exception e) when (e is not OperationCanceledException) { }
        return (settings with { Bnp1Powder = _ => powder }, powder);
    }

    internal static Key KeyOf(XDocument load, Settings with, Bnp1Powder? powder, byte kind, double chargeKg = 0, string? stamp = null) =>
        new(stamp ?? StampOf(load), with with { Bnp1Powder = null }, powder, BitConverter.DoubleToInt64Bits(chargeKg), kind, DataVersion, EngineVersion);

    /// <summary><see cref="Simulation.Run"/>, from memory when this load ran with these settings before.</summary>
    public Simulation Run(XDocument load, Settings settings)
    {
        var (with, powder) = Pin(load, settings);
        var key = KeyOf(load, with, powder, KindRun);
        if (!InReference && TryGet(key, out var kept)) return kept;
        var sim = Simulation.Run(load, with);
        Put(key, sim);
        return sim;
    }

    /// <summary><see cref="Simulation.RunAt"/> (GMP's ladder step), from memory when this step ran before.
    /// <paramref name="stamp"/>: the load's <see cref="StampOf"/>, when a sweep has it already (every step of a charge
    /// ladder has the same load, and a large load takes about as long to stamp as a run in the default model).</summary>
    public Simulation RunAt(XDocument load, Settings settings, double chargeKg, bool compare = false, string? stamp = null)
    {
        var (with, powder) = Pin(load, settings);
        bool compared = compare && settings.CompareGrt && settings.Model == InteriorModel.Bnp1;
        var key = KeyOf(load, with, powder, compared ? KindStepCompared : KindStep, chargeKg, stamp);
        if (!InReference && TryGet(key, out var kept)) return kept;
        var sim = Simulation.RunAt(load, with, chargeKg, compare);
        Put(key, sim);
        return sim;
    }

    sealed class Entry(Key key, Simulation sim, long bytes)
    {
        public readonly Key Key = key;
        public readonly Simulation Sim = sim;
        public readonly long Bytes = bytes;
    }

    readonly object _gate = new();
    readonly Dictionary<Key, LinkedListNode<Entry>> _map = new();
    readonly LinkedList<Entry> _order = new();   // most recently used first
    long _bytes, _hits, _misses;

    public int Count { get { lock (_gate) return _map.Count; } }
    public long Bytes { get { lock (_gate) return _bytes; } }
    public long Hits => Interlocked.Read(ref _hits);
    public long Misses => Interlocked.Read(ref _misses);

    /// <summary>What a kept run holds on the heap, counted from its parts as the runtime lays them
    /// out (64-bit): GMP's result and each of its points (an object of the point's fields), the points list's whole
    /// array (its capacity, not its count), Ogive's five arrays, the run itself and the run of the other model when
    /// there is one. Measured against the heap after a compacting collection: within 1 % for runs of 2,000 points.
    /// (The count in earlier versions guessed 224 bytes a point and 4 KB a run; the "twice as much held" seen in the
    /// audit was <see cref="GC.GetTotalMemory"/>, which on .NET 8 reports about twice the live heap.)</summary>
    public static long SizeOf(Simulation sim) => One(sim) + (sim.Gordon is { } g ? One(g) : 0);

    /// <summary>What a kept entry holds: its run (<see cref="SizeOf(Simulation)"/>) and its key (the load's stamp and
    /// the settings copied for it) with the cache's own bookkeeping (the entry, its list node and its slot in the map).</summary>
    internal static long SizeOf(Key key, Simulation sim) =>
        SizeOf(sim) + StringBytes(key.Load) + SettingsBytes + EntryBytes + NodeBytes + SlotBytes;

    const long ObjectHeader = 16, ArrayHeader = 24, RefBytes = 8;
    // A result also holds GMP's label strings and a second, short list; this is their usual size.
    const long ResultExtras = 256;
    static readonly long PointBytes = ObjectBytes(typeof(ResultPoint));
    static readonly long ResultBytes = ObjectBytes(typeof(Result));
    static readonly long SimulationBytes = ObjectBytes(typeof(Simulation));
    static readonly long ListBytes = ObjectBytes(typeof(List<ResultPoint>));
    static readonly long SettingsBytes = ObjectBytes(typeof(Settings));
    static readonly long EntryBytes = ObjectBytes(typeof(Entry));
    static readonly long NodeBytes = ObjectBytes(typeof(LinkedListNode<Entry>));
    // The map's slot: the key struct, its hash and next link, the node's reference, and the bucket.
    static readonly long SlotBytes = FieldsBytes(typeof(Key)) + 8 + RefBytes + 4;

    static long One(Simulation s)
    {
        var points = s.Result.Points;
        long arrays = 5 * ArrayHeader + 8L * (s.TimeMs.Length + s.PressureBar.Length + s.TravelM.Length + s.VelocityMs.Length + s.Burnt.Length);
        return SimulationBytes + ResultBytes + ResultExtras + ListBytes + ArrayHeader + RefBytes * points.Capacity
            + PointBytes * points.Count + arrays;
    }

    static long StringBytes(string s) => (22 + 2L * s.Length + 7) & ~7L;

    /// <summary>An object's size on the heap: its header and its fields, rounded up to 8 bytes (24 at least).</summary>
    static long ObjectBytes(Type t) => Math.Max(24, ObjectHeader + ((FieldsBytes(t) + 7) & ~7L));

    static long FieldsBytes(Type t)
    {
        long bytes = 0;
        for (var tt = t; tt != null && tt != typeof(object); tt = tt.BaseType)
            foreach (var f in tt.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            {
                var ft = f.FieldType.IsEnum ? Enum.GetUnderlyingType(f.FieldType) : f.FieldType;
                bytes += !ft.IsValueType ? RefBytes
                    : ft == typeof(bool) || ft == typeof(byte) || ft == typeof(sbyte) ? 1
                    : ft == typeof(short) || ft == typeof(ushort) || ft == typeof(char) ? 2
                    : ft == typeof(int) || ft == typeof(uint) || ft == typeof(float) ? 4
                    : ft.IsPrimitive ? 8
                    : FieldsBytes(ft);
            }
        return bytes;
    }

    internal bool TryGet(Key key, out Simulation sim)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                _hits++;
                sim = node.Value.Sim;
                return true;
            }
            _misses++;
        }
        sim = null!;
        return false;
    }

    internal void Put(Key key, Simulation sim)
    {
        long bytes = SizeOf(key, sim);
        if (bytes > BudgetBytes || MaxEntries == 0 || InReference) return;
        lock (_gate)
        {
            if (_map.ContainsKey(key)) return;   // another thread ran it meanwhile: the same numbers, keep the first
            var node = _order.AddFirst(new Entry(key, sim, bytes));
            _map[key] = node;
            _bytes += bytes;
            while ((_bytes > BudgetBytes || _map.Count > MaxEntries) && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }
        }
    }

    /// <summary>Lets every kept run go.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _order.Clear();
            _bytes = 0;
        }
    }
}

/// <summary>A batch run's summary rows from memory (<see cref="BatchRow"/>, about 100 bytes and a 64-character
/// key each), keyed like <see cref="RunCache"/>. Bounded by count, least recently used first out.</summary>
internal sealed class RowCache(int maxEntries)
{
    readonly object _gate = new();
    readonly Dictionary<RunCache.Key, LinkedListNode<(RunCache.Key Key, BatchRow Row)>> _map = new();
    readonly LinkedList<(RunCache.Key Key, BatchRow Row)> _order = new();

    public int MaxEntries { get; } = Math.Max(0, maxEntries);
    public int Count { get { lock (_gate) return _map.Count; } }

    public bool TryGet(RunCache.Key key, out BatchRow row)
    {
        if (RunCache.InReference) { row = default; return false; }
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                row = node.Value.Row;
                return true;
            }
        }
        row = default;
        return false;
    }

    public void Put(RunCache.Key key, BatchRow row)
    {
        if (MaxEntries == 0 || RunCache.InReference) return;
        lock (_gate)
        {
            if (_map.ContainsKey(key)) return;
            _map[key] = _order.AddFirst((key, row));
            while (_map.Count > MaxEntries && _order.Last is { } last)
            {
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
            }
        }
    }

    public void Clear()
    {
        lock (_gate) { _map.Clear(); _order.Clear(); }
    }
}
