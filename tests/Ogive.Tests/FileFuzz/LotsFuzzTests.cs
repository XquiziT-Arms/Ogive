using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Lots;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged lots.json never stops Ogive and is never written over. Whatever is on disk,
/// the store reads something usable (no nulls, unique ids, known kinds, amounts and readings in range, strings that name
/// lots of their kind, one record per load), keeps the damaged file renamed beside it, the Lots sheet opens on it, and
/// what it then writes reads back as a good file.</summary>
public class LotsFuzzTests
{
    const double Gr = 0.00006479891;

    static LotsFile Good()
    {
        var f = new LotsFile { Schema = LotsData.Schema };
        for (int i = 0; i < 3; i++)
            f.Lots.Add(new Lot
            {
                Id = "pw" + i, Kind = Lot.Powder, Product = "H4350 ünï", Number = "24-08" + i, Stock = "s" + i, Bought = "2026-03-0" + (i + 1),
                Amount = 0.45 * (i + 1), Notes = "jug " + i,
                Checks = Enumerable.Range(0, 3).Select(c => new LotCheck
                {
                    Id = $"c{i}{c}", Date = $"2026-0{c + 3}-15", Load = "load " + i, Strings = 2, Shots = 6, OffsetMs = 4.5 - c, DevPercent = 0.8 * c,
                    Against = c == 2 ? "pw0" : "", AgainstNumber = c == 2 ? "24-080" : "", DiffMs = c == 2 ? 1.25 : null,
                }).ToList(),
            });
        f.Lots.Add(new Lot { Id = "pr0", Kind = Lot.Primer, Product = "LR", Number = "L-3307", Amount = 1000 });
        for (int i = 0; i < 2; i++)
            f.Loads.Add(new LoadLots
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load ünï " + i)),
                Strings = Enumerable.Range(0, 4).Select(c => new StringLot
                {
                    Sheet = c % 2 == 0 ? "Ladder ünï" : "", TitleIndex = c == 2 ? 1 : 0, Charge = c, MassKg = (40 + 0.3 * c) * Gr,
                    Powder = "pw" + (c % 3), Primer = c == 3 ? "" : "pr0",
                }).ToList(),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(LotsFile f, string what)
    {
        Assert.NotNull(f.Lots); Assert.NotNull(f.Loads);
        Assert.Equal(f.Lots.Count, f.Lots.Select(l => l.Id).Distinct().Count());
        var kinds = f.Lots.ToDictionary(l => l.Id, l => l.Kind);
        foreach (var l in f.Lots)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Id), what);
            Assert.Contains(l.Kind, Lot.Kinds);
            Assert.NotNull(l.Product); Assert.NotNull(l.Number); Assert.NotNull(l.Stock); Assert.NotNull(l.Bought);
            Assert.NotNull(l.Opened); Assert.NotNull(l.Finished); Assert.NotNull(l.Notes);
            Assert.True(double.IsFinite(l.Amount) && l.Amount >= 0 && l.Amount <= LotsData.MaxCount, $"{what}: {l.Amount}");
            Assert.NotNull(l.Checks);
            Assert.True(l.Checks.Count <= LotsData.MaxChecks, what);
            Assert.Equal(l.Checks.Count, l.Checks.Select(c => c.Id).Distinct().Count());
            foreach (var c in l.Checks)
            {
                Assert.NotNull(c); Assert.NotNull(c.Date); Assert.NotNull(c.Against);
                Assert.True(c.OffsetMs is null || Math.Abs(c.OffsetMs.Value) <= LotsData.MaxOffsetMs, what);
                Assert.True(c.DevPercent is null || Math.Abs(c.DevPercent.Value) <= LotsData.MaxDevPercent, what);
                Assert.InRange(c.Shots, 0, LotsData.MaxCount);
            }
            _ = LotsData.History(l);
            _ = LotsData.Title(l, "?");
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load); Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotEmpty(l.Strings);
            Assert.True(l.Strings.Count <= LotsData.MaxStrings, what);
            foreach (var s in l.Strings)
            {
                Assert.NotNull(s.Sheet);
                Assert.True(s.Powder.Length > 0 || s.Primer.Length > 0, what);
                Assert.True(s.Powder.Length == 0 || kinds[s.Powder] == Lot.Powder, what);
                Assert.True(s.Primer.Length == 0 || kinds[s.Primer] == Lot.Primer, what);
                Assert.InRange(s.Charge, 0, LotsData.MaxCharge);
                Assert.True(double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg, $"{what}: {s.MassKg}");
            }
            _ = LotsData.LotOf(f, l.Load, "Ladder ünï", 1, 2, 40.6 * Gr, Lot.Powder);
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("lots-fuzz"));
            string file = store.PathOf(LotsData.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<LotsFile> book;
            try { book = LotsData.Open(store); }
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
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f =>
            {
                f.Lots.Add(new Lot { Id = "after", Kind = Lot.Powder, Number = "X" });
                LotsData.Tag(f, link, "S", 1, 2, 41 * Gr, Lot.Powder, "after", _ => false);
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(LotsData.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Equal("after", LotsData.LotOf(back.Data, link, "S", 1, 2, 41 * Gr, Lot.Powder));
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_main_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("lots-fuzz-bak"));
            string file = store.PathOf(LotsData.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = LotsData.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(4, book.Data.Lots.Count);
            Assert.Equal(2, book.Data.Loads.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_are_held_or_dropped_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("lots-fuzz-range"));
        File.WriteAllText(store.PathOf(LotsData.Name), """
            {"schema":1,"lots":[
              {"id":"a","kind":"powder","number":"N1","amount":1e300,"checks":[{"id":"k","offsetMs":1e9,"devPercent":-3,"shots":-4},null,{"id":"k","offsetMs":"oops"},{"id":"k2","offsetMs":-7.5}]},
              {"id":"b","kind":"cannon","amount":-4,"product":null},
              {"id":"c","kind":"primer","amount":"lots","number":"P1"},
              {"id":"a","kind":"primer","amount":12.4},
              null
            ],"loads":[
              {"load":{"path":"/a.grtload"},"strings":[{"sheet":null,"charge":-5,"massKg":0.0025,"powder":"a"},{"sheet":"s","charge":1,"massKg":1e300,"powder":"a"},{"sheet":"s","charge":"x","powder":"a"}]},
              {"load":{"path":"/b.grtload"},"strings":[{"sheet":"t","charge":1,"massKg":0.0025,"powder":"c","primer":"a"},{"sheet":"t","charge":2,"massKg":0.0025,"powder":"a","primer":"c"},{"sheet":"t","charge":3,"massKg":0.0025,"powder":"gone"}]},
              {"load":{"path":""},"strings":[{"powder":"a"}]},
              null
            ]}
            """);
        var book = LotsData.Open(store);
        AssertUsable(book.Data, "range");
        Assert.Equal(4, book.Data.Lots.Count);
        var a = book.Data.Lots[0];
        Assert.Equal(("a", "N1", LotsData.MaxKg), (a.Id, a.Number, a.Amount));
        Assert.Equal([null, -7.5], a.Checks.Select(c => c.OffsetMs));
        Assert.Equal(-3, a.Checks[0].DevPercent);
        Assert.Equal(0, a.Checks[0].Shots);
        Assert.Equal((Lot.Powder, 0.0), (book.Data.Lots[1].Kind, book.Data.Lots[1].Amount));   // an unknown kind reads as powder
        Assert.Equal(("c", "P1", 0.0), (book.Data.Lots[2].Id, book.Data.Lots[2].Number, book.Data.Lots[2].Amount));
        Assert.NotEqual("a", book.Data.Lots[3].Id);   // a second "a" gets an id of its own
        Assert.Equal(12, book.Data.Lots[3].Amount);
        // /a's strings are all out of range; of /b's, only the one naming lots of the right kinds is kept whole
        var b = Assert.Single(book.Data.Loads);
        Assert.Equal("/b.grtload", b.Load.Path);
        Assert.Equal([(2, "a", "c")], b.Strings.Select(s => (s.Charge, s.Powder, s.Primer)));
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("lots-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        long id = Measurements.NewSheet(session.Doc, "Ladder ünï");
        int c = Measurements.AddCharge(session.Doc, id);
        Assert.True(Measurements.SetChargeMass(session.Doc, id, c, 40 * Gr));
        Assert.True(Measurements.AddShots(session.Doc, id, c, [(800, null), (805, null), (811, null)]));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("lots-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(LotsData.Name), bytes);
            var problems = new List<string>();
            var vm = new LotsViewModel { Store = () => store, CurrentLoad = () => session, Today = () => new DateOnly(2026, 12, 6), SayProblem = (t, _) => problems.Add(t) };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                vm.Relocalize();
                if (vm.Lots.Count > 0) vm.SelectCommand.Execute(vm.Lots[^1]);
                vm.NewPowderLot();
                vm.Tag(0, Lot.Powder, vm.SelectedId);
                vm.RunCheck();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            Assert.Single(vm.Strings);
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
