using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged brass-cases.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (cases numbered and weighed in range, entries in range, one record per lot),
/// keeps the damaged file renamed beside it, and what it then writes reads back as a good file.</summary>
public class CasesFuzzTests
{
    const double Grain = 6.479891e-5;

    static byte[] GoodBytes()
    {
        var f = new CasesFile { Schema = BrassCases.Schema };
        for (int i = 0; i < 3; i++)
        {
            var lot = new LotCases { Lot = "lot" + i };
            for (int s = 0; s < 2; s++)
                lot.Sets.Add(new WeighSet
                {
                    Id = $"s{i}{s}", Date = "2026-12-0" + (s + 1),
                    Cases = Enumerable.Range(1 + s * 5, 5).Select(n => new CaseWeight { Number = n, EmptyKg = (180 + n * 0.1) * Grain, PowderKg = (225 + n * 0.1) * Grain, WaterKg = (232 + n * 0.1) * Grain }).ToList(),
                });
            lot.Logs.Add(new CaseMeasure { Id = "r" + i, Kind = CaseMeasure.Runout, Date = "2026-12-03", Case = 2, ValueM = 0.00004, Note = "ünïcode" });
            lot.Logs.Add(new CaseMeasure { Id = "n" + i, Kind = CaseMeasure.NeckWall, Date = "2026-12-03", ValueM = 0.00038 });
            lot.Logs.Add(new CaseMeasure { Id = "h" + i, Kind = CaseMeasure.Headspace, Date = "2026-12-04", ValueM = 0.0413 });
            f.Lots.Add(lot);
        }
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertUsable(CasesFile f, string what)
    {
        Assert.NotNull(f.Lots);
        Assert.Equal(f.Lots.Count, f.Lots.Select(l => l.Lot).Distinct().Count());
        foreach (var lot in f.Lots)
        {
            Assert.False(string.IsNullOrWhiteSpace(lot.Lot), what);
            Assert.True(lot.Sets.Count > 0 || lot.Logs.Count > 0, what);
            var ids = lot.Sets.Select(s => s.Id).Concat(lot.Logs.Select(m => m.Id)).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            foreach (var s in lot.Sets)
            {
                Assert.NotNull(s.Date);
                Assert.InRange(s.Cases.Count, 1, BulkDensity.MaxCases);
                Assert.Equal(s.Cases.Count, s.Cases.Select(c => c.Number).Distinct().Count());
                foreach (var c in s.Cases)
                {
                    Assert.InRange(c.Number, 1, BrassCases.MaxNumber);
                    Assert.True((c.EmptyKg ?? c.PowderKg ?? c.WaterKg) != null, what);
                    foreach (var kg in new[] { c.EmptyKg, c.PowderKg, c.WaterKg })
                        Assert.True(kg is null || double.IsFinite(kg.Value) && kg > 0 && kg <= BrassCases.MaxKg, what);
                }
            }
            foreach (var m in lot.Logs)
            {
                Assert.NotNull(m.Kind); Assert.NotNull(m.Date); Assert.NotNull(m.Note);
                Assert.True(double.IsFinite(m.ValueM) && m.ValueM >= 0 && m.ValueM <= BrassCases.MaxM, what);
                Assert.True(m.Case is null || m.Case is >= 1 and <= BrassCases.MaxNumber, what);
            }
            // what the sheet reads from it works
            _ = BrassCases.Latest(lot);
            _ = BrassCases.NextNumber(lot);
            foreach (var by in new[] { CaseSortBy.Weight, CaseSortBy.Capacity })
            {
                var values = CaseSort.Values(lot, by);
                if (CaseSort.SuggestWidth(values.Select(v => v.Value).ToList()) is { } w)
                    Assert.Equal(values.Count, CaseSort.Bins(values, w).Sum(b => b.Cases.Count));
            }
        }
    }

    [Fact]
    public void Every_damaged_cases_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("cases-fuzz"));
            string file = store.PathOf(BrassCases.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<CasesFile> book;
            try { book = BrassCases.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None)
            {
                fine++;
                Assert.Empty(kept);
                Assert.Null(book.Notice);
            }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
                Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice, StringComparison.Ordinal);
            }
            // whatever came out writes and reads back as a good file
            var set = new WeighSet { Id = "after", Date = "2026-12-06", Cases = [new CaseWeight { Number = 1, EmptyKg = 0.0117 }] };
            Assert.True(book.Change(f => BrassCases.Keep(f, "after-lot", set), out var problem), $"{name}: {problem}");
            var back = store.Read(BrassCases.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.NotNull(BrassCases.Of(back.Data, "after-lot"));
            Assert.True(book.Undo(out _), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_cases_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("cases-fuzz-bak"));
            string file = store.PathOf(BrassCases.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = BrassCases.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Lots.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }
}
