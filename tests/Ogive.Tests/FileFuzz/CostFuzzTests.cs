using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Stock;
using Xunit;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Tests.FileFuzz;

/// <summary>The fields Ogive adds to stock.json (each component's buys with a date, a price, a pack
/// size, a shop note and what it added; a lot's date, shop note and spread) damaged in every way the corpus knows. The
/// store reads something usable, every cost (N rounds, a ladder, what if, shots on days, spent between two days, a buy
/// logged and deleted) works on whatever came out, and the sheet's Costs page never throws.</summary>
public class CostFuzzTests
{
    static StockFile Good()
    {
        var f = new StockFile { Schema = StockData.Schema };
        for (int i = 0; i < 3; i++)
        {
            f.Items.Add(new StockItem { Id = "p" + i, Kind = StockItem.Powder, Name = "Powder " + i, OnHand = 0.45, PackPrice = 52.99m, PackSize = 0.45359237,
                Buys = [new StockBuy { Id = "pb" + i, Date = "2026-10-0" + (i + 1), Price = 49.99m + i, Size = 0.45359237, Shop = "Shop ü " + i, Added = 0.45359237 },
                        new StockBuy { Id = "pc" + i, Date = "", Price = null, Size = null, Shop = "" }] });
            f.Items.Add(new StockItem { Id = "r" + i, Kind = StockItem.Primer, Name = "Primer " + i, OnHand = 1000, PackPrice = 109.99m, PackSize = 1000,
                Buys = [new StockBuy { Id = "rb" + i, Date = "2026-11-01", Price = 109.99m, Size = 1000, Shop = "a\nb", Added = 1000 }] });
            f.Items.Add(new StockItem { Id = "b" + i, Kind = StockItem.Bullet, Name = "Bullet " + i, OnHand = 100, PackPrice = 54.99m, PackSize = 100 });
            f.Brass.Add(new StockBrass { Lot = "lot" + i, PackPrice = 129.99m, PackSize = 100, Firings = 5, Bought = "2026-09-0" + (i + 1), Shop = "Shop " + i,
                Spread = i == 0 ? Cost.Fired : i == 1 ? Cost.Expected : null });
            f.Loads.Add(new StockLoad { Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)), Powder = "p" + i, Primer = "r" + i, Bullet = "b" + i });
            f.Log.Add(new StockUse { Id = "u" + i, Date = "2026-11-0" + (i + 1), Rounds = 20, Load = "load " + i,
                Taken = [new StockTaken { Item = "p" + i, Kind = StockItem.Powder, Name = "Powder", Amount = 0.05 }, new StockTaken { Item = "r" + i, Kind = StockItem.Primer, Name = "Primer", Amount = 20 }] });
        }
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static readonly double[] Charges = [0.0028, 0, 1e-30, 0.5, double.NaN];

    static BrassFile Brass()
    {
        var brass = new BrassFile();
        for (int i = 0; i < 3; i++)
        {
            var lot = new BrassLot { Id = "lot" + i, Name = "Lot " + i, Count = 100 };
            for (int n = 0; n < i; n++) lot.Events.Add(new BrassEvent { Id = $"f{i}{n}", Kind = BrassEvent.Fired, Date = "2026-11-10" });
            brass.Lots.Add(lot);
            brass.Uses.Add(new BrassUse { Lot = "lot" + i, Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)) });
        }
        return brass;
    }

    static void AssertUsable(StockFile f, string what)
    {
        var brass = Brass();
        foreach (var item in f.Items)
        {
            bool powder = StockData.IsPowder(item);
            Assert.True(item.Buys is null || item.Buys.Count is > 0 and <= Cost.MaxBuys, what);
            var ids = new HashSet<string>();
            foreach (var b in item.Buys ?? [])
            {
                Assert.NotNull(b);
                Assert.True(!string.IsNullOrWhiteSpace(b.Id) && ids.Add(b.Id), $"{what}: buy id");
                Assert.NotNull(b.Date); Assert.NotNull(b.Shop);
                Assert.True(b.Shop.Length <= Cost.MaxShop, what);
                Assert.True(b.Price is null || b.Price >= 0 && b.Price <= Money.Max, what);
                Assert.True(b.Size is null || double.IsFinite(b.Size.Value) && b.Size > 0 && b.Size <= (powder ? StockData.MaxKg : StockData.MaxCount), what);
                Assert.True(b.Added is null || double.IsFinite(b.Added.Value) && b.Added > 0, what);
                _ = EntryDates.Show(b.Date, Loc.Culture);
            }
            _ = Cost.Paid(item);
            _ = Cost.PriceOn(item, new DateTime(2026, 10, 15));
            _ = Cost.NewestFirst(item);
        }
        foreach (var b in f.Brass)
        {
            Assert.True(b.Bought is null || b.Bought.Trim().Length > 0, what);
            Assert.True(b.Shop is null || b.Shop.Length is > 0 and <= Cost.MaxShop, what);
            Assert.True(b.Spread is null or Cost.Fired or Cost.Expected, what);
            foreach (var lot in brass.Lots)
            {
                var part = Cost.Brass(lot, b);
                Assert.True(part.PerRound is null || part.PerRound >= 0, what);
            }
        }
        var shots = new List<ShotsFired>();
        foreach (var l in f.Loads)
        {
            var lot = BrassLots.UseOf(brass, l.Load) is { } use ? BrassLots.Find(brass, use.Lot) : null;
            foreach (double charge in Charges)
            {
                Assert.True(Cost.OfRounds(f, l, charge, lot, StockData.MaxCount).Total is null or >= 0, what);
                var whatIf = Cost.WhatIf(f, l, charge, lot, new WhatIfPicks(f.Items.FirstOrDefault()?.Id, "", "nope", "lot2"), brass);
                _ = Cost.Difference(Cost.Round(f, l, charge, lot), whatIf);
                shots.Add(new("2026-11-0" + (shots.Count % 9 + 1), l.Load, charge, 1000));
            }
            Assert.True(Cost.Ladder(f, l, lot, Charges, Cost.MaxPerStep).Total is null or >= 0, what);
        }
        Assert.True(Cost.OfShots(f, brass, shots).Total is null or >= 0, what);
        _ = Cost.OfShots(f, brass, shots, new DateTime(2026, 11, 2), new DateTime(2026, 11, 4));
        Assert.True(Cost.Spent(f, DateTime.MinValue, DateTime.MaxValue).Total >= 0, what);
    }

    [Fact]
    public void Every_damaged_cost_field_reads_as_something_usable_and_every_cost_works_on_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("cost-fuzz"));
            File.WriteAllBytes(store.PathOf(StockData.Name), bytes);
            SideBook<StockFile> book;
            try { book = StockData.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            if (book.Problem == SideProblem.None) fine++; else damaged++;
            try { AssertUsable(book.Data, name); }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException) { Assert.Fail($"{name}: a cost threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            // a buy logged and deleted on whatever came out, written and read back as a good file
            var first = book.Data.Items.FirstOrDefault();
            if (first != null)
            {
                string id = first.Id;
                Assert.True(book.Change(f => Cost.AddBuy(f, id, new StockBuy { Date = "2026-12-06", Price = Money.Max, Size = 1e300, Shop = "after" }, true), out var problem), $"{name}: {problem}");
                var back = store.Read(StockData.Kind);
                Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
                AssertUsable(back.Data, name);
                string buy = book.Data.Items.Single(i => i.Id == id).Buys!.Last(b => b.Shop == "after").Id;
                Assert.True(book.Change(f => Cost.DeleteBuy(f, id, buy), out problem), $"{name}: {problem}");
                Assert.True(book.Data.Items.Single(i => i.Id == id).OnHand >= 0, name);
            }
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void Cost_fields_out_of_range_in_a_valid_file_are_held_in_range()
    {
        string json = $$"""
        {"schema":1,"items":[{"id":"a","kind":"primer","onHand":5,"buys":[null,{"id":"x","date":"never","price":-4,"size":0.2,"shop":"{{new string('s', 2000)}}","added":-1},
            {"id":"x","price":1e20,"size":1e300,"added":1e300},{"price":1.5}]},
          {"id":"b","kind":"powder","onHand":1,"buys":[{"id":"y","size":1e-40,"price":2}]},{"id":"c","kind":"bullet","onHand":1,"buys":[]}],
         "brass":[{"lot":"l","bought":"   ","shop":"","spread":"FIRED"},{"lot":"m","bought":"2026-01-01","spread":"expected"}],
         "loads":[],"log":[]}
        """;
        var store = new SideStore(TestHome.NewFolder("cost-range"));
        File.WriteAllText(store.PathOf(StockData.Name), json);
        var book = StockData.Open(store);
        AssertUsable(book.Data, "range");
        var a = book.Data.Items.Single(i => i.Id == "a");
        Assert.All(a.Buys!, b => Assert.True(b.Price is null or >= 0 and <= Money.Max));
        Assert.Null(book.Data.Items.Single(i => i.Id == "c").Buys);
        Assert.Null(book.Data.Brass.Single(b => b.Lot == "l").Spread);
    }

    [Fact]
    public void The_costs_page_opens_on_every_damaged_file_and_never_throws()
    {
        string path = Path.Combine(TestHome.NewFolder("cost-fuzz-load"), "load 0.grtload");
        using (var s = LoadSession.New())
        {
            s.Doc.Set("caliber", "CaliberName", "6.5 Test");
            s.Doc.Set("projectile", "pname", "B");
            s.Doc.Set("propellant", "pname", "P");
            s.SetBase(Fields.Charge, 0.0028);
            s.Save(path);
        }
        using var load = LoadSession.Open(path);
        var brass = Brass();
        brass.Uses.Add(new BrassUse { Lot = "lot1", Load = LoadLinks.For(load)! });
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("cost-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(StockData.Name), bytes);
            var vm = new StockViewModel
            {
                Store = () => store, Today = () => new DateOnly(2026, 12, 6), CurrentLoad = () => load, BrassData = () => brass,
                Say = _ => { }, SayProblem = (_, _) => { }, LadderCharges = () => [0.0027, 0.0028, double.NaN],
                ChargeReader = _ => double.NaN,
            };
            try
            {
                vm.Open(UnitSet.Metric);
                foreach (var id in vm.Data!.Items.Select(i => i.Id).ToList())
                {
                    vm.SelectId(id);
                    if (vm.BuyRows.FirstOrDefault() is { } row) { vm.DeleteBuy(row); vm.Undo(); }
                    vm.BuyPrice = "1.50";
                    vm.LogBuy();
                    vm.Undo();
                }
                foreach (var lot in vm.Data.Brass.Select(b => b.Lot).ToList())
                {
                    vm.SelectId(StockViewModel.LotId(lot));
                    if (vm.SpreadChoices.Count > 0) vm.SpreadPick = vm.SpreadChoices[^1];
                }
                vm.SelectId(StockViewModel.CostsId);
                vm.CostRoundsText = "1000000";
                vm.PerStepText = "1000";
                if (vm.WhatIfPowders.Count > 2) vm.WhatIfPowder = vm.WhatIfPowders[2];
                if (vm.WhatIfLots.Count > 1) vm.WhatIfLot = vm.WhatIfLots[1];
                vm.SpentFrom = "2000-01-01";
                vm.Close();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); return; }
        }
    }
}
