using System.Text;
using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Stock;
using Xunit;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged stock.json never stops Ogive and is never written over. Whatever is on disk,
/// the store reads something usable (amounts in range, prices never negative, picks only of components that exist),
/// keeps the damaged file renamed beside it, and what it then writes reads back as a good file. A cost, the rounds
/// left and Use stock work on whatever came out.</summary>
public class StockFuzzTests
{
    static StockFile Good()
    {
        var f = new StockFile { Schema = StockData.Schema };
        for (int i = 0; i < 3; i++)
        {
            f.Items.Add(new StockItem { Id = "p" + i, Kind = StockItem.Powder, Name = $"Powder {i} ünïcode", OnHand = 0.45359237 * (i + 1), PackPrice = 52.99m + i, PackSize = 0.45359237, Low = 0.1, Notes = "a\nb" });
            f.Items.Add(new StockItem { Id = "r" + i, Kind = StockItem.Primer, Name = "Primer " + i, OnHand = 1000, PackPrice = 109.99m, PackSize = 1000 });
            f.Items.Add(new StockItem { Id = "b" + i, Kind = StockItem.Bullet, Name = "Bullet " + i, OnHand = 100, PackPrice = 54.99m, PackSize = 100, Low = 20 });
            f.Brass.Add(new StockBrass { Lot = "lot" + i, PackPrice = 129.99m, PackSize = 100, Firings = 5, Low = 10 });
            f.Loads.Add(new StockLoad { Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)), Powder = "p" + i, Primer = "r" + i, Bullet = "b" + i });
            f.Log.Add(new StockUse { Id = "u" + i, Date = "2026-11-0" + (i + 1), Rounds = 20, Load = "load " + i,
                Taken = [new StockTaken { Item = "p" + i, Kind = StockItem.Powder, Name = "Powder", Amount = 0.05 }, new StockTaken { Item = "r" + i, Kind = StockItem.Primer, Name = "Primer", Amount = 20 }] });
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    /// <summary>Charges a cost is worked at: a usual one, none, ones under what a decimal holds, next to nothing, and
    /// half a kilogram.</summary>
    static readonly double[] Charges = [0.0028, 0, 1e-30, 1e-15, 0.5, double.NaN];

    /// <summary>The corpus, and valid files with a powder pack next to nothing (a pack under what a
    /// decimal holds divided by zero, on every open).</summary>
    static IEnumerable<(string Name, byte[] Bytes)> All(byte[] good)
    {
        foreach (var v in Corpus.Bytes(good).Concat(Corpus.Json(good))) yield return v;
        string text = Encoding.UTF8.GetString(good);
        foreach (string tiny in new[] { "1e-30", "1e-320", "1E-22" })
        {
            string json = text.Replace("\"packSize\": 0.45359237", "\"packSize\": " + tiny);
            Assert.NotEqual(text, json);
            yield return ($"powder packSize {tiny}", Encoding.UTF8.GetBytes(json));
            yield return ($"powder packSize {tiny} and low {tiny}", Encoding.UTF8.GetBytes(json.Replace("\"low\": 0.1,", "\"low\": " + tiny + ",")));
        }
        yield return ("powder pack 1e-22 at the most a price holds",
            Encoding.UTF8.GetBytes(text.Replace("\"packSize\": 0.45359237", "\"packSize\": 1e-22").Replace("\"packPrice\": 52.99,", "\"packPrice\": 100000000,")));
    }

    static void AssertUsable(StockFile f, string what)
    {
        Assert.NotNull(f.Items); Assert.NotNull(f.Brass); Assert.NotNull(f.Loads); Assert.NotNull(f.Log);
        Assert.Equal(f.Items.Count, f.Items.Select(i => i.Id).Distinct().Count());
        foreach (var i in f.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(i.Id), what);
            Assert.NotNull(i.Kind); Assert.NotNull(i.Name); Assert.NotNull(i.Notes);
            Assert.True(double.IsFinite(i.OnHand) && i.OnHand >= 0, what);
            Assert.True(i.OnHand <= (StockData.IsPowder(i) ? StockData.MaxKg : StockData.MaxCount), what);
            Assert.True(i.PackPrice is null || i.PackPrice >= 0 && i.PackPrice <= Ogive.Core.Money.Max, what);
            Assert.True(i.PackSize is null || double.IsFinite(i.PackSize.Value) && i.PackSize > 0, what);
            Assert.True(i.Low is null || double.IsFinite(i.Low.Value) && i.Low >= 0, what);
            _ = StockData.IsLow(i);
        }
        Assert.Equal(f.Brass.Count, f.Brass.Select(b => b.Lot).Distinct().Count());
        foreach (var b in f.Brass)
        {
            Assert.False(string.IsNullOrEmpty(b.Lot), what);
            Assert.True(b.PackPrice is null || b.PackPrice >= 0 && b.PackPrice <= Ogive.Core.Money.Max, what);
            Assert.True(b.PackSize is null || b.PackSize > 0, what);
            Assert.True(b.Firings is null || b.Firings is >= 1 and <= StockData.MaxFirings, what);
            Assert.True(b.Low is null || b.Low >= 0, what);
            _ = StockData.BrassCost(true, b);
        }
        foreach (var l in f.Loads)
        {
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotNull(l.Powder); Assert.NotNull(l.Primer); Assert.NotNull(l.Bullet);
            foreach (var id in new[] { l.Powder, l.Primer, l.Bullet }.Where(id => id.Length > 0)) Assert.Contains(f.Items, i => i.Id == id);
            _ = LoadLinks.FingerprintOf(l.Load);
            // a cost and the rounds left work on whatever came out
            foreach (double charge in Charges)
            {
                var cost = StockData.CostOf(f, l, charge, null);
                Assert.True(cost.Total >= 0, what);
                _ = StockData.Hundred(cost.Total);
                Assert.InRange(StockData.RoundsOf(f, l, charge, null).Rounds ?? 0, 0, StockData.MaxCount);
            }
        }
        Assert.InRange(f.Log.Count, 0, StockData.MaxLog);
        foreach (var u in f.Log)
        {
            Assert.NotNull(u.Id); Assert.NotNull(u.Date); Assert.NotNull(u.Load); Assert.NotNull(u.Taken);
            Assert.InRange(u.Rounds, 0, StockData.MaxCount);
        }
        _ = StockData.LogNewestFirst(f);
    }

    [Fact]
    public void Every_damaged_stock_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in All(good))
        {
            var store = new SideStore(TestHome.NewFolder("stock-fuzz"));
            string file = store.PathOf(StockData.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<StockFile> book;
            try { book = StockData.Open(store); }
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
            // whatever came out takes a Use stock and writes and reads back as a good file
            Assert.True(book.Change(f =>
            {
                f.Items.Add(new StockItem { Id = "after", Kind = StockItem.Primer, Name = "after", OnHand = 5 });
                var load = f.Loads.FirstOrDefault() ?? new StockLoad();
                load.Primer = "after";
                if (f.Loads.Count == 0) { load.Load = new LoadLink { Path = "/loads/after.grtload" }; f.Loads.Add(load); }
                StockData.Use(f, load, 0.0028, 7, "2026-12-05", "after");
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(StockData.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Equal(0, back.Data.Items.Single(i => i.Id == "after").OnHand);
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_never_throws()
    {
        // the open load is a real saved load whose identity is the file's "load 0", so the sheet finds its record
        string folder = TestHome.NewFolder("stock-fuzz-load");
        string path = Path.Combine(folder, "load 0.grtload");
        using (var s = LoadSession.New())
        {
            s.Doc.Set("caliber", "CaliberName", "6.5 Test");
            s.Doc.Set("projectile", "pname", "B");
            s.Doc.Set("propellant", "pname", "P");
            s.SetBase(Fields.Charge, 0.0028);
            s.Save(path);
        }
        using var load = LoadSession.Open(path);
        var link = LoadLinks.For(load)!;
        var brass = new BrassFile();
        brass.Lots.Add(new BrassLot { Id = "lot0", Name = "Lot 0", Count = 100 });
        brass.Uses.Add(new BrassUse { Lot = "lot0", Load = link });
        var good = GoodBytes();
        Assert.Equal("p0", StockData.LoadOf(Good(), link)!.Powder);
        foreach (var (name, bytes) in All(good))
        {
            var store = new SideStore(TestHome.NewFolder("stock-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(StockData.Name), bytes);
            var problems = new List<string>();
            var vm = new StockViewModel
            {
                Store = () => store, Today = () => new DateOnly(2026, 12, 5), CurrentLoad = () => load, BrassData = () => brass,
                Say = _ => { }, SayProblem = (t, _) => problems.Add(t),
            };
            try
            {
                vm.Open(UnitSet.Metric);
                bool metric = true;
                foreach (double charge in Charges)
                {
                    load.SetBase(Fields.Charge, charge);
                    foreach (var id in vm.Data!.Items.Select(i => i.Id).Concat(vm.Data.Brass.Select(b => StockViewModel.LotId(b.Lot))).ToList())
                    {
                        vm.SelectId(id);
                        Assert.True(vm.Commit(), $"{name}: {id} did not commit as shown");
                    }
                    vm.SelectId(StockViewModel.CostId);
                    Assert.True(vm.Commit(), $"{name}: the cost did not commit as shown");
                    vm.SetUnits((metric = !metric) ? UnitSet.Metric : UnitSet.Imperial);
                }
                load.SetBase(Fields.Charge, 0.0028);
                vm.SelectId(StockViewModel.CostId);
                vm.UseRounds = "3";
                vm.UseStock();
                vm.Undo();
                vm.Close();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); return; }
            Assert.False(vm.IsOpen, name);
            Assert.DoesNotContain(Loc.T("Stock.NotWritten"), problems);
        }
    }

    [Fact]
    public void A_damaged_stock_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("stock-fuzz-bak"));
            string file = store.PathOf(StockData.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = StockData.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(9, book.Data.Items.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_in_a_valid_file_are_held_in_range()
    {
        string json = """
        {"schema":1,"items":[{"id":"a","kind":"powder","onHand":1e308,"packPrice":99999999999,"packSize":-1,"low":-5},
          {"id":"a","kind":"primer","onHand":-3,"packPrice":0.1,"packSize":1e300},{"id":"c","kind":"bullet","onHand":12.7}],
         "brass":[{"lot":"l","firings":100000,"packSize":0,"low":-1}],
         "loads":[{"load":{"path":"/x.grtload"},"powder":"a","primer":"nope","bullet":"c"}],
         "log":[{"id":"u","date":"2026-12-01","rounds":-4,"taken":null}]}
        """;
        var store = new SideStore(TestHome.NewFolder("stock-range"));
        File.WriteAllText(store.PathOf(StockData.Name), json);
        var book = StockData.Open(store);
        AssertUsable(book.Data, "range");
        Assert.Equal(StockData.MaxKg, book.Data.Items[0].OnHand);
        Assert.Equal(Ogive.Core.Money.Max, book.Data.Items[0].PackPrice);
        Assert.Equal(13, book.Data.Items[2].OnHand);
        Assert.Equal("", book.Data.Loads[0].Primer);
        Assert.Equal(StockData.MaxFirings, book.Data.Brass[0].Firings);
    }
}
