using System.Globalization;
using System.Text;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Traces;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>pressure-traces.json, the traces kept per load, and the CSV exports they come from. Whatever
/// is on disk, the side file opens with only usable traces in it, the Traces sheet opens and draws on it, and a trace then
/// written reads back; a damaged export is either read within the limits or refused with a reason. All trace data here is
/// MADE UP.</summary>
[Collection("Language")]
public class PressureTracesFuzzTests
{
    static TraceRecord MadeUp(string id, int n, double height)
    {
        var t = Enumerable.Range(0, n).Select(i => Math.Round(i * 0.004, 6)).ToList();
        var r = t.Select(x => Math.Round(0.01 + height * Math.Exp(-Math.Pow((x - n * 0.0015) / (n * 0.0005), 2)), 6)).ToList();
        return new() { Id = id, Name = "made up " + id, Source = "made-up.csv", Imported = "2026-12-06", ChargeKg = 0.0025 + height / 1000, ReadingLabel = "CH1", TimeMs = t, Reading = r };
    }

    static byte[] GoodBytes(LoadLink? first = null)
    {
        var f = new PressureTraceFile { Schema = PressureTraces.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadTraces
            {
                Load = i == 0 && first != null ? first : LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Made Up", "B", "P", "load " + i)),
                Traces = [MadeUp($"t{i}a", 40, 1 + i), MadeUp($"t{i}b", 60, 1.2 + i)],
            });
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecords(PressureTraceFile f, string what)
    {
        Assert.NotNull(f.Loads);
        Assert.True(PressureTraces.Count(f) <= PressureTraces.MaxKept, what);
        var ids = new HashSet<string>();
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.NotEmpty(l.Load.Path);
            Assert.NotNull(l.Traces);
            Assert.True(l.Traces.Count <= PressureTraces.MaxPerLoad, what);
            foreach (var t in l.Traces)
            {
                Assert.True(PressureTraces.Usable(t), $"{what}: {t.Id}");
                Assert.True(ids.Add(t.Id), $"{what}: id {t.Id} twice");
                Assert.True(t.Name.Length <= PressureTraces.MaxName && t.Note.Length <= PressureTraces.MaxNote, what);
                Assert.True(t.ChargeKg >= 0 && t.ChargeKg <= PressureTraces.MaxChargeKg, $"{what}: charge {t.ChargeKg}");
                Assert.NotNull(t.Source);
                Assert.NotNull(t.Imported);
                Assert.NotNull(t.ReadingLabel);
            }
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_usable_traces_and_a_written_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"timeMs\"", Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("traces-fuzz"));
            File.WriteAllBytes(store.PathOf(PressureTraces.Name), bytes);
            SideBook<PressureTraceFile> book;
            try { book = PressureTraces.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecords(book.Data, name);
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            var rec = MadeUp("after-" + count, 30, 2);
            Assert.True(book.Change(f => PressureTraces.For(f, link).Traces.Add(rec), out var problem), $"{name}: {problem}");
            var back = store.Read(PressureTraces.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecords(back.Data, name);
            var mine = Assert.Single(back.Data.Loads.Single(l => l.Load.Path == link.Path).Traces);
            Assert.Equal(rec.Reading, mine.Reading);
            Assert.Equal(rec.TimeMs, mine.TimeMs);
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Values_out_of_range_or_of_the_wrong_kind_drop_that_trace_and_the_others_are_kept()
    {
        var store = new SideStore(TestHome.NewFolder("traces-fuzz-range"));
        File.WriteAllText(store.PathOf(PressureTraces.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"traces":[
                {"id":"ok","name":"made up","chargeKg":0.003,"timeMs":[0,1,2,3,4,5,6,7,8,9],"reading":[0,0,1,3,5,4,3,2,1,0]},
                {"id":"nan","timeMs":[0,1,2,3,4,5,6,7,8,9],"reading":[0,0,1,"x",5,4,3,2,1,0]},
                {"id":"back","timeMs":[0,1,2,3,4,4,6,7,8,9],"reading":[0,0,1,3,5,4,3,2,1,0]},
                {"id":"huge","timeMs":[0,1,2,3,4,5,6,7,8,9],"reading":[0,0,1,3,1e300,4,3,2,1,0]},
                {"id":"uneven","timeMs":[0,1,2,3,4,5,6,7,8],"reading":[0,0,1,3,5,4,3,2,1,0]},
                {"id":"ok","name":"made up twin","chargeKg":-4,"imported":"someday","timeMs":[0,1,2,3,4,5,6,7,8,9],"reading":[0,0,1,3,5,4,3,2,1,0]},
                null, 7, "trace"
              ]},
              {"load":"not a link","traces":[]},
              {"load":{"path":"/b.grtload"},"traces":"none"},
              null
            ]}
            """);
        var book = PressureTraces.Open(store);
        AssertRecords(book.Data, "range");
        var a = book.Data.Loads.Single(l => l.Load.Path == "/a.grtload");
        Assert.Equal(["made up", "made up twin"], a.Traces.Select(t => t.Name));
        Assert.Equal("ok", a.Traces[0].Id);
        Assert.NotEqual("ok", a.Traces[1].Id);
        Assert.Equal((0.0, ""), (a.Traces[1].ChargeKg, a.Traces[1].Imported));
    }

    [Fact]
    public void The_sheet_opens_and_draws_on_every_damaged_file_and_keeps_a_typed_name()
    {
        string path = Path.Combine(TestHome.NewFolder("traces-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[2]), path);
        using var session = LoadSession.Open(path);
        var link = LoadLinks.For(session)!;
        var mine = GoodBytes(link);
        foreach (var (name, bytes) in Corpus.Json(mine).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("traces-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(PressureTraces.Name), bytes);
            var vm = new TracesViewModel
            {
                Store = () => store, CurrentLoad = () => session, SayProblem = (_, _) => { },
                RunWork = work => Task.FromResult(work()), ReadWork = work => Task.FromResult(work()),
            };
            try
            {
                Loc.Use("en");
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                if (vm.HasSelection && !vm.ReadOnly)
                {
                    vm.NameText = "made-up typed";
                    Assert.True(vm.Commit(), name);
                    Assert.False(vm.HasDraft, name);
                    var kept = PressureTraces.LoadOf(store.Read(PressureTraces.Kind).Data, link)!;
                    Assert.Contains(kept.Traces, t => t.Name == "made-up typed");
                    Assert.True(vm.HasCompare || vm.CompareNote.Length > 0, name);
                }
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }

    // ── the CSV exports ─────────────────────────────────────────────────────────────────────────────────────────────

    static string GoodCsv()
    {
        var sb = new StringBuilder("# MADE-UP export for the fuzz test\nTime (s);Channel 1 (V)\n");
        for (int i = 0; i < 400; i++)
        {
            double x = i / 100.0;
            sb.Append((i * 1e-6).ToString("0.000000", CultureInfo.InvariantCulture).Replace('.', ',')).Append(';')
              .Append((0.05 + Math.Exp(-Math.Pow(x - 1.5, 2))).ToString("0.0000", CultureInfo.InvariantCulture).Replace('.', ',')).Append('\n');
        }
        return sb.ToString();
    }

    static void ReadsOrRefuses(byte[] bytes, string what)
    {
        string path = Path.Combine(TestHome.NewFolder("traces-fuzz-csv"), "made-up.csv");
        File.WriteAllBytes(path, bytes);
        try
        {
            var t = TraceCsv.Read(path);
            Assert.True(t.Columns.Count is > 0 and <= TraceCsv.MaxColumns, what);
            Assert.True(t.Rows <= TraceCsv.MaxRows && t.Rows * t.Columns.Count <= TraceCsv.MaxCells, what);
            Assert.All(t.Columns, c => Assert.Equal(t.Rows, c.Length));
            Assert.All(t.Headers, h => Assert.True(h.Length <= TraceCsv.MaxHeader, what));
            var m = TraceCsv.Guess(t);
            try
            {
                var s = TraceCsv.Apply(t, m.TimeColumn < 0 ? m with { SampleIntervalUs = 1 } : m);
                Assert.True(s.TimeMs.Length is >= TraceCsv.MinSamples and <= TraceCsv.MaxPoints, what);
                Assert.Equal(s.TimeMs.Length, s.Reading.Length);
                Assert.True(PressureTraces.Usable(new TraceRecord { TimeMs = [.. s.TimeMs], Reading = [.. s.Reading] }), what);
                PressureTrace.Align(s.TimeMs, s.Reading, 0.05);   // never throws
            }
            catch (TraceFileException) { }
        }
        catch (TraceFileException e) { Assert.StartsWith("Traces.Csv.", e.Key); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { Assert.Fail($"{what}: {e.GetType().Name}: {e.Message}"); }
    }

    [Fact]
    public void A_damaged_export_is_read_within_the_limits_or_refused_with_a_reason()
    {
        var good = Encoding.UTF8.GetBytes(GoodCsv());
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good, 60)) { ReadsOrRefuses(bytes, name); count++; }
        var rnd = new Random(44);
        for (int i = 0; i < 20; i++)
        {
            var junk = new byte[rnd.Next(0, 20000)];
            rnd.NextBytes(junk);
            ReadsOrRefuses(junk, "random " + i);
            count++;
        }
        string[] odd =
        [
            "t,v\n" + string.Concat(Enumerable.Range(0, 50).Select(i => $"{i},NaN\n")),
            "t,v\n" + string.Concat(Enumerable.Range(0, 50).Select(i => $"{i},Infinity\n")),
            "t,v\n" + string.Concat(Enumerable.Range(0, 50).Select(i => $"{i},1e308\n")),
            "t,v\n" + string.Concat(Enumerable.Range(0, 50).Select(i => "0,1\n")),
            string.Concat(Enumerable.Range(0, 50).Select(i => new string(',', 5000) + "\n")),
            string.Concat(Enumerable.Range(0, 50).Select(i => "\"" + new string('"', 3000) + "\n")),
            new string('9', 200000),
            string.Concat(Enumerable.Range(0, 2000).Select(i => $"{i};{i % 13}\r")),
            string.Concat(Enumerable.Range(0, 50).Select(i => string.Join("\t", Enumerable.Range(0, 33).Select(c => c + i)) + "\n")),
            "\u0000\u0001\u0002,\u0003\n1,2\n3,4\n5,6\n",
        ];
        foreach (var o in odd) { ReadsOrRefuses(Encoding.UTF8.GetBytes(o), "odd " + count); count++; }
        Assert.True(count > 80, $"{count} cases");
    }
}
