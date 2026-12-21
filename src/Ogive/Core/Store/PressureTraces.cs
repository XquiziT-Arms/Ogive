using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>pressure-traces.json. The strain-gauge traces kept for each load, named by the load's link
/// (<see cref="LoadLink"/>); nothing is ever written into a .grtload. A trace keeps its samples (at most
/// <see cref="TraceCsv.MaxPoints"/>) as a relative reading against time, never as a pressure.</summary>
public sealed class PressureTraceFile : SideDoc
{
    public List<LoadTraces> Loads { get; set; } = [];
}

public sealed class LoadTraces : SideRecord
{
    public LoadLink Load { get; set; } = new();
    public List<TraceRecord> Traces { get; set; } = [];
}

/// <summary>One trace: its name, the file it came from (the name only), the day it was brought in (yyyy-MM-dd), the charge it
/// was fired with (kg; 0 = not given), a note, the reading column's name, and the samples: ms from the first sample and the
/// reading as the file had it.</summary>
public sealed class TraceRecord : SideRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public string Imported { get; set; } = "";
    public double ChargeKg { get; set; }
    public string Note { get; set; } = "";
    public string ReadingLabel { get; set; } = "";
    public List<double> TimeMs { get; set; } = [];
    public List<double> Reading { get; set; } = [];
}

public static class PressureTraces
{
    public const string Name = "pressure-traces";
    public const int Schema = 1;
    /// <summary>The most traces kept for one load.</summary>
    public const int MaxPerLoad = 24;
    /// <summary>The most traces a new one may join in the whole file. A full trace (<see cref="TraceCsv.MaxPoints"/>
    /// samples at six figures, names and note at their longest, written indented with Windows line ends) takes about 86 KB,
    /// so this many stay under 15 MiB, a margin below the store's <see cref="SideStore.MaxBytes"/>; 400 could never be
    /// reached (the file was refused as too big at about 264).</summary>
    public const int MaxInFile = 170;
    /// <summary>The most traces <see cref="Tidy"/> keeps in all: higher than <see cref="MaxInFile"/>, so a file written
    /// in earlier versions with more short traces is never cut.</summary>
    public const int MaxKept = 400;
    public const int MaxName = 80, MaxNote = 500;
    /// <summary>The highest charge kept (kg): a slip is held without overflowing anything.</summary>
    public const double MaxChargeKg = 0.1;

    public static readonly SideKind<PressureTraceFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<PressureTraceFile> Open(SideStore store) => new(store, Kind);

    public static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A trace's samples are usable: as many times as readings, at least <see cref="TraceCsv.MinSamples"/>, at most
    /// <see cref="TraceCsv.MaxPoints"/>, every value finite and the time always going forward.</summary>
    public static bool Usable(TraceRecord t)
    {
        if (t.TimeMs == null || t.Reading == null || t.TimeMs.Count != t.Reading.Count) return false;
        if (t.TimeMs.Count < TraceCsv.MinSamples || t.TimeMs.Count > TraceCsv.MaxPoints) return false;
        for (int i = 0; i < t.TimeMs.Count; i++)
        {
            if (!double.IsFinite(t.TimeMs[i]) || !double.IsFinite(t.Reading[i]) || Math.Abs(t.Reading[i]) > 1e12 || Math.Abs(t.TimeMs[i]) > 1e9) return false;
            if (i > 0 && !(t.TimeMs[i] > t.TimeMs[i - 1])) return false;
        }
        return true;
    }

    /// <summary>After every read: no nulls, texts cut to length, a charge in range (else none), unique ids, only traces whose
    /// samples are usable, at most <see cref="MaxPerLoad"/> per load and <see cref="MaxKept"/> in all, one record per load
    /// path (the last).</summary>
    public static void Tidy(PressureTraceFile f)
    {
        f.Loads = (f.Loads ?? []).Where(l => l != null).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int total = 0;
        foreach (var l in f.Loads)
        {
            l.Load ??= new();
            l.Load.Path ??= ""; l.Load.Caliber ??= ""; l.Load.Bullet ??= ""; l.Load.Powder ??= ""; l.Load.FileName ??= ""; l.Load.Fingerprint ??= "";
        }
        f.Loads = f.Loads.Where(l => l.Load.Path.Length > 0)
            .GroupBy(l => l.Load.Path, BrassLots.PathComparer).Select(g => g.Last()).ToList();
        foreach (var l in f.Loads)
        {
            var kept = new List<TraceRecord>();
            foreach (var t in (l.Traces ?? []).Where(t => t != null))
            {
                t.Name = Cut(t.Name, MaxName);
                t.Source = Cut(Path.GetFileName(t.Source ?? ""), MaxName);
                t.Imported = DateOnly.TryParseExact(t.Imported ?? "", "yyyy-MM-dd", out _) ? t.Imported! : "";
                t.Note = Cut(t.Note, MaxNote);
                t.ReadingLabel = Cut(t.ReadingLabel, TraceCsv.MaxHeader);
                t.ChargeKg = double.IsFinite(t.ChargeKg) && t.ChargeKg > 0 && t.ChargeKg <= MaxChargeKg ? t.ChargeKg : 0;
                t.TimeMs ??= []; t.Reading ??= [];
                if (!Usable(t) || kept.Count >= MaxPerLoad || total >= MaxKept) continue;
                if (string.IsNullOrWhiteSpace(t.Id) || t.Id.Length > 64 || !ids.Add(t.Id)) { t.Id = NewId(); ids.Add(t.Id); }
                kept.Add(t);
                total++;
            }
            l.Traces = kept;
        }
    }

    static string Cut(string? s, int max)
    {
        var clean = new string((s ?? "").Where(c => !char.IsControl(c) || c == '\n').ToArray());
        return clean.Length > max ? clean[..max] : clean;
    }

    /// <summary>A file that does not read as a whole: keeps every load's record that reads on its own, and of a record whose
    /// list is broken, the traces that read.</summary>
    static PressureTraceFile? Salvage(JsonElement root)
    {
        var f = new PressureTraceFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("loads", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageLoad(item) is { } one) f.Loads.Add(one);
        return f.Loads.Count > 0 ? f : null;
    }

    static LoadTraces? SalvageLoad(JsonElement item)
    {
        try { return item.Deserialize<LoadTraces>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var l = new LoadTraces();
        if (item.TryGetProperty("load", out var link))
            try { l.Load = link.Deserialize<LoadLink>(SideStore.Json) ?? new(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { return null; }
        if (item.TryGetProperty("traces", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var t in list.EnumerateArray())
                try { if (t.Deserialize<TraceRecord>(SideStore.Json) is { } one) l.Traces.Add(one); }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        return l;
    }

    /// <summary>A load's traces: found by its path, or else by its identity (the load was moved); null when none.</summary>
    public static LoadTraces? LoadOf(PressureTraceFile f, LoadLink load)
    {
        var byPath = f.Loads.FirstOrDefault(l => BrassLots.PathComparer.Equals(l.Load.Path, load.Path));
        if (byPath != null) return byPath;
        string fp = LoadLinks.FingerprintOf(load);
        var same = f.Loads.Where(l => LoadLinks.FingerprintOf(l.Load) == fp).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    /// <summary>The record to change for a load (inside SideBook.Change), new when there is none; a copy of a load still at
    /// its old path gets its own record (a copy of the traces), a moved load's record is pointed at where it is now (as
    /// <see cref="DownrangeStore.For(DownrangeFile, LoadLink, Func{LoadDownrange})"/>).</summary>
    public static LoadTraces For(PressureTraceFile f, LoadLink load) => For(f, load, File.Exists);

    internal static LoadTraces For(PressureTraceFile f, LoadLink load, Func<string, bool> exists)
    {
        var id = new LoadIdentity(load.Caliber, load.Bullet, load.Powder, load.FileName);
        var l = LoadOf(f, load);
        if (l == null)
        {
            l = new LoadTraces { Load = LoadLinks.Relinked(load, load.Path, id) };
            f.Loads.Add(l);
        }
        else if (!BrassLots.PathComparer.Equals(l.Load.Path, load.Path) && exists(l.Load.Path))
        {
            var copy = new LoadTraces { Load = LoadLinks.Relinked(load, load.Path, id), Traces = l.Traces.Select(t => Copy(t, NewId())).ToList() };
            f.Loads.Add(copy);
            l = copy;
        }
        else l.Load = LoadLinks.Relinked(l.Load, load.Path, id);
        return l;
    }

    public static TraceRecord Copy(TraceRecord t, string? id = null) => new()
    {
        Id = id ?? t.Id, Name = t.Name, Source = t.Source, Imported = t.Imported, ChargeKg = t.ChargeKg, Note = t.Note,
        ReadingLabel = t.ReadingLabel, TimeMs = [.. t.TimeMs], Reading = [.. t.Reading],
    };

    /// <summary>The traces in the whole file.</summary>
    public static int Count(PressureTraceFile f) => f.Loads.Sum(l => l.Traces.Count);
}
