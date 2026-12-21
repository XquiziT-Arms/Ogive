using System.Text.Json;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged range-plans.json never stops Ogive and is never written over. Whatever is on disk,
/// the store reads plans that can be ordered and printed, keeps the damaged file renamed beside it, and what it then
/// writes reads back as a good file.</summary>
public class PlanFuzzTests
{
    static PlanFile Good()
    {
        var f = new PlanFile { Schema = RangePlans.Schema };
        for (int i = 0; i < 3; i++)
            f.Plans.Add(new RangePlan
            {
                Id = "plan" + i, Name = $"Plan {i} ünïcode", Created = "2026-12-0" + (i + 1), Source = i == 0 ? RangePlan.FromLadder : RangePlan.Typed,
                Shots = 3 + i, Order = i == 1 ? RangePlan.Randomised : RangePlan.InSequence, Seed = 1000 + i,
                Charges = Enumerable.Range(0, 4).Select(c => new PlanCharge { MassKg = 0.0026 + c * 2e-5 }).ToList(),
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(PlanFile f, string what)
    {
        Assert.NotNull(f.Plans);
        Assert.Equal(f.Plans.Count, f.Plans.Select(p => p.Id).Distinct().Count());
        foreach (var p in f.Plans)
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Id), what);
            Assert.NotNull(p.Name); Assert.NotNull(p.Created); Assert.NotNull(p.Load); Assert.NotNull(p.Load.Path);
            Assert.True(p.Source is RangePlan.FromLadder or RangePlan.Typed, what);
            Assert.True(p.Order is RangePlan.InSequence or RangePlan.Randomised, what);
            Assert.InRange(p.Shots, 1, RangePlans.MaxShots);
            Assert.InRange(p.Seed, RangePlans.MinSeed, RangePlans.MaxSeed);
            Assert.InRange(p.Charges.Count, 0, RangePlans.MaxCharges);
            Assert.All(p.Charges, c => Assert.True(RangePlans.GoodMass(c.MassKg), what));
            var order = RangePlans.Order(p);
            Assert.Equal(RangePlans.TotalShots(p), order.Count);
            _ = LoadLinks.FingerprintOf(p.Load);
            if (p.Charges.Count > 0) _ = RangePlans.Match(p, [order.Count]);
        }
    }

    [Fact]
    public void Every_damaged_plan_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("plan-fuzz"));
            string file = store.PathOf(RangePlans.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<PlanFile> book;
            try { book = RangePlans.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, "*.damaged-*");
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
            Assert.True(book.Change(f => f.Plans.Add(new RangePlan { Id = "after", Name = "after" }), out var problem), $"{name}: {problem}");
            var back = store.Read(RangePlans.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Plans, p => p.Name == "after");
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_plan_file_with_a_good_bak_always_opens_the_bak_with_the_same_ids()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("plan-fuzz-bak"));
            string file = store.PathOf(RangePlans.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = RangePlans.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(["plan0", "plan1", "plan2"], book.Data.Plans.Select(p => p.Id));   // other files point at these
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }
}
