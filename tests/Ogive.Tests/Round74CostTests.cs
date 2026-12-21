using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Stock;
using Xunit;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Tests;

/// <summary>The price paid for each pack with its date and shop note, a brass lot's price spread over
/// its firings so far (the log) or the firings expected, the cost of N rounds of any load, of a ladder (GMP's ladder
/// steps), of shots on days (the seam for the workup, match log and season) and of the Use stock entries between two days,
/// "what if" with another component, money in decimal in the user's own (or chosen) currency, the sheet's Costs page and
/// the words in every language. Every cost is worked by hand in the comments.</summary>
[Collection("Language")]
public sealed class Round74CostTests : IDisposable
{
    static readonly DateOnly Day = new(2026, 12, 6);
    static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public Round74CostTests() { Money.Override = Us; Money.Chosen = null; }
    public void Dispose() { Money.Override = null; Money.Chosen = null; }

    static double Gr(double grains) => UnitCatalog.Grain.ToBase(grains);
    static double Lb(double pounds) => UnitCatalog.Pound.ToBase(pounds);

    static StockItem Item(string id, string kind, double onHand, decimal? price, double? size) =>
        new() { Id = id, Kind = kind, Name = id, OnHand = onHand, PackPrice = price, PackSize = size };

    /// <summary>the worked example: 52.99 a pound of powder, 109.99 a thousand primers, 54.99 a hundred bullets, a
    /// lot of 100 cases at 129.99 expected to be fired 5 times (0.25998 a round). At 43.5 gr a round is 1.249165.</summary>
    static (StockFile F, StockLoad Load) Example()
    {
        var f = new StockFile { Schema = StockData.Schema };
        f.Items.AddRange([Item("pw", StockItem.Powder, Lb(1), 52.99m, Lb(1)), Item("pr", StockItem.Primer, 1000, 109.99m, 1000),
            Item("bu", StockItem.Bullet, 100, 54.99m, 100), Item("pr2", StockItem.Primer, 1000, 89.99m, 1000)]);
        var load = new StockLoad { Load = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("6.5 Test", "B", "P", "a")), Powder = "pw", Primer = "pr", Bullet = "bu" };
        f.Loads.Add(load);
        f.Brass.Add(new StockBrass { Lot = "lot1", PackPrice = 129.99m, PackSize = 100, Firings = 5 });
        return (f, load);
    }

    static BrassLot Lot(int fired = 0)
    {
        var lot = new BrassLot { Id = "lot1", Name = "Lot A", Count = 100 };
        for (int i = 0; i < fired; i++) lot.Events.Add(new BrassEvent { Id = "f" + i, Kind = BrassEvent.Fired, Date = $"2026-0{i + 1}-10" });
        return lot;
    }

    // ── brass spread over the lot's firings ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Brass_is_spread_over_the_firings_so_far_or_the_firings_expected()
    {
        var price = new StockBrass { Lot = "lot1", PackPrice = 129.99m, PackSize = 100, Firings = 5 };
        // no choice made, firings typed: the figure, 129.99 / 100 / 5 = 0.25998
        Assert.Equal(Cost.Expected, Cost.SpreadOf(price));
        Assert.Equal(0.25998m, Cost.Brass(Lot(3), price).PerRound);
        // over the firings so far: 3 fired entries in the lot's log, 129.99 / 100 / 3 = 1.2999 / 3 = 0.4333
        price.Spread = Cost.Fired;
        Assert.Equal(0.4333m, Cost.Brass(Lot(3), price).PerRound);
        // none logged yet: said plainly, not a made-up figure
        var none = Cost.Brass(Lot(0), price);
        Assert.Null(none.PerRound);
        Assert.Equal(CostMissing.NoFiringsYet, none.Missing);
        // no choice, no firings typed: the firings so far (2 → 0.64995); none logged is the NoFirings
        var bare = new StockBrass { Lot = "lot1", PackPrice = 129.99m, PackSize = 100 };
        Assert.Equal(Cost.Fired, Cost.SpreadOf(bare));
        Assert.Equal(0.64995m, Cost.Brass(Lot(2), bare).PerRound);
        Assert.Equal(CostMissing.NoFirings, Cost.Brass(Lot(0), bare).Missing);
        // expected chosen but not typed
        Assert.Equal(CostMissing.NoFirings, Cost.Brass(Lot(4), new StockBrass { Lot = "lot1", PackPrice = 1m, PackSize = 1, Spread = Cost.Expected }).Missing);
        Assert.Equal(CostMissing.NotPicked, Cost.Brass(null, price).Missing);
        Assert.Equal(CostMissing.NoPrice, Cost.Brass(Lot(3), null).Missing);
        // the cost of a round follows the spread: 1.249165 − 0.25998 + 0.4333 = 1.422485
        var (f, load) = Example();
        f.Brass[0].Spread = Cost.Fired;
        Assert.Equal(1.422485m, Cost.Round(f, load, Gr(43.5), Lot(3)).Total, 6);
    }

    // ── N rounds, a ladder, what if ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void N_rounds_of_a_load_match_the_example_worked_by_hand()
    {
        var (f, load) = Example();
        var cost = Cost.OfRounds(f, load, Gr(43.5), Lot(), 1000);
        Assert.True(cost.Complete);
        // 1.249165 × 1000 = 1249.165, shown $1,249.17 (half away from zero)
        Assert.Equal(1249.165m, cost.Total!.Value, 6);
        Assert.Equal("$1,249.17", Money.Show(cost.Total.Value, Us));
        Assert.Equal(0m, Cost.OfRounds(f, load, Gr(43.5), Lot(), -5).Total);
        // a part without a price: the total counts the others and says it is not complete
        f.Items[2].PackPrice = null;
        var part = Cost.OfRounds(f, load, Gr(43.5), Lot(), 10);
        Assert.False(part.Complete);
        Assert.Equal((1.249165m - 0.5499m) * 10, part.Total!.Value, 6);
        // money sums never throw: past what a decimal holds is no figure
        Assert.Null(Cost.Times(decimal.MaxValue / 2, 3));
        Assert.Null(Cost.Sum([decimal.MaxValue, decimal.MaxValue]));
        Assert.Null(Cost.Sum([null, null]));
    }

    [Fact]
    public void A_ladder_is_costed_at_GMPs_own_ladder_steps()
    {
        var (f, load) = Example();
        // a GMP example load with a saved ladder (laddercnt 5); its steps come from GMP's LadderDriver
        var xml = GrtLoadFile.Open(GmpLoads.Path_("003 Brux-01 284 Shehane 180 RL16-Lapua 8.5T.grtload")).Snapshot();
        var steps = LadderSweep.SavedCharges(xml)!;
        Assert.Equal(5, steps.Count);
        var cost = Cost.Ladder(f, load, Lot(), steps, 5);
        Assert.Equal(steps, cost.Steps.Select(s => s.ChargeKg));
        Assert.Equal(25, cost.Rounds);
        Assert.True(cost.Complete);
        // each step: the powder at its own charge (52.99 × charge / pound) and the same primer, bullet and brass
        decimal others = 0.10999m + 0.5499m + 0.25998m;
        foreach (var s in cost.Steps)
            Assert.Equal(Cost.Share(52.99m, s.ChargeKg, Lb(1))!.Value + others, s.Per.Total, 12);
        Assert.Equal(cost.Steps.Sum(s => s.Per.Total * 5), cost.Total);
        // by hand on three charges: (52.99 × 129 / 7000) × 5 + 0.91987 × 15 = 4.88265 + 13.79805 = 18.6807
        var three = Cost.Ladder(f, load, Lot(), [Gr(42), Gr(43), Gr(44)], 5);
        Assert.Equal(18.6807m, three.Total!.Value, 6);
        Assert.Equal("$18.68", Money.Show(three.Total.Value, Us));
        // nothing priced: no total; the steps and rounds are capped
        Assert.Null(Cost.Ladder(f, null, null, [Gr(42)], 5).Total);
        Assert.Equal(Cost.MaxSteps, Cost.Ladder(f, load, Lot(), Enumerable.Repeat(Gr(42), 500).ToList(), 1).Steps.Count);
        Assert.Equal(Cost.MaxPerStep, Cost.Ladder(f, load, Lot(), [Gr(42)], 1_000_000).Steps[0].Rounds);
    }

    [Fact]
    public void What_if_puts_another_component_in_place_and_keeps_the_charge()
    {
        var (f, load) = Example();
        var brass = new BrassFile();
        brass.Lots.Add(Lot());
        brass.Lots.Add(new BrassLot { Id = "lot2", Name = "Lot B", Count = 50 });
        f.Brass.Add(new StockBrass { Lot = "lot2", PackPrice = 50m, PackSize = 50, Firings = 10 });
        var own = Cost.Round(f, load, Gr(43.5), Lot());
        // primers at 89.99 a thousand: 0.08999 in place of 0.10999, 0.02 less a round
        var other = Cost.WhatIf(f, load, Gr(43.5), Lot(), new WhatIfPicks(Primer: "pr2"), brass);
        Assert.Equal(-0.02m, Cost.Difference(own, other));
        Assert.Equal(own.Parts[0].PerRound, other.Parts[0].PerRound);   // the charge stays the load's own
        // lot B: 50 / 50 / 10 = 0.1 in place of 0.25998
        var lot = Cost.WhatIf(f, load, Gr(43.5), Lot(), new WhatIfPicks(Lot: "lot2"), brass);
        Assert.Equal(0.1m - 0.25998m, Cost.Difference(own, lot));
        // none: the part is not picked, so there is no difference to show
        var none = Cost.WhatIf(f, load, Gr(43.5), Lot(), new WhatIfPicks(Bullet: ""), brass);
        Assert.Equal(CostMissing.NotPicked, none.Parts[2].Missing);
        Assert.Null(Cost.Difference(own, none));
        // the load's own picks: no difference
        Assert.Equal(0m, Cost.Difference(own, Cost.WhatIf(f, load, Gr(43.5), Lot(), new WhatIfPicks(), brass)));
    }

    // ── shots on days and Use stock between two days ───────────────────────────────────────────────────────────

    [Fact]
    public void Shots_on_days_are_costed_inside_the_dates_with_the_lot_from_the_Brass_sheet()
    {
        var (f, load) = Example();
        var brass = new BrassFile();
        brass.Lots.Add(Lot());
        brass.Uses.Add(new BrassUse { Lot = "lot1", Load = load.Load });
        var other = LoadLinks.Of("/loads/none.grtload", new LoadIdentity("x", "y", "z", "none"));
        ShotsFired[] shots =
        [
            new("2026-03-01", load.Load, Gr(43.5), 20),
            new("2026-06-01", load.Load, Gr(43.5), 10),
            new("not a day", load.Load, Gr(43.5), 99),
            new("2026-06-02", other, Gr(43.5), 7),
        ];
        // every entry: 30 rounds at 1.249165 + 99 more; the unknown load has nothing priced
        var all = Cost.OfShots(f, brass, shots);
        Assert.Equal(4, all.Each.Count);
        Assert.Equal(136, all.Rounds);
        Assert.False(all.Complete);
        Assert.Equal(1.249165m * 129, all.Total!.Value, 6);
        // from May 1 to June 30: the June entry (10 × 1.249165 = 12.49165); a date that does not read is left out
        var june = Cost.OfShots(f, brass, shots, new DateTime(2026, 5, 1), new DateTime(2026, 6, 30));
        Assert.Equal(2, june.Each.Count);
        Assert.Equal(12.49165m, june.Total!.Value, 6);
        Assert.Equal(1.249165m, june.Each[0].Cost.Per.Total, 6);
        // the lot comes from the Brass sheet's link: no link, no brass part
        var unlinked = Cost.OfShots(f, new BrassFile(), shots.Take(1));
        Assert.Equal(CostMissing.NotPicked, unlinked.Each[0].Cost.Per.Parts[3].Missing);
    }

    [Fact]
    public void Use_stock_between_two_days_is_priced_at_what_was_paid_by_each_day()
    {
        var (f, _) = Example();
        var primer = f.Items[1];
        Assert.True(Cost.AddBuy(f, "pr", new StockBuy { Date = "2026-10-01", Price = 99.99m, Size = 1000 }, false));
        Assert.True(Cost.AddBuy(f, "pr", new StockBuy { Date = "2026-11-15", Price = 119.99m, Size = 1000 }, false));
        Assert.Equal((99.99m, 1000.0), PriceOn(primer, new DateTime(2026, 10, 20)));
        Assert.Equal((119.99m, 1000.0), PriceOn(primer, new DateTime(2026, 11, 15)));
        Assert.Equal((119.99m, 1000.0), PriceOn(primer, new DateTime(2026, 9, 1)));   // before any buy: the price now
        f.Log.Add(Use("u1", "2026-10-20", 50, ("pr", 50), ("pw", Gr(100))));
        f.Log.Add(Use("u2", "2026-11-20", 20, ("pr", 20), ("gone", 3)));
        f.Log.Add(Use("u3", "2027-01-02", 10, ("pr", 10)));
        var spent = Cost.Spent(f, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        Assert.Equal(2, spent.Uses.Count);
        Assert.Equal(70, spent.Rounds);
        // u1: 99.99 × 50 / 1000 = 4.9995, powder 52.99 × 100 / 7000 = 0.757; u2: 119.99 × 20 / 1000 = 2.3998
        Assert.Equal(4.9995m + 0.757m + 2.3998m, spent.Total, 6);
        Assert.Equal(["gone"], spent.Unpriced);
        Assert.False(spent.Complete);
        Assert.Empty(Cost.Spent(f, new DateTime(2025, 1, 1), new DateTime(2025, 12, 31)).Uses);
    }

    static (decimal?, double?) PriceOn(StockItem item, DateTime day) => Cost.PriceOn(item, day);

    static StockUse Use(string id, string date, int rounds, params (string Item, double Amount)[] taken) => new()
    {
        Id = id, Date = date, Rounds = rounds, Load = "a",
        Taken = taken.Select(t => new StockTaken { Item = t.Item, Name = t.Item, Kind = StockItem.Primer, Amount = t.Amount }).ToList(),
    };

    // ── buys ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_buy_sets_the_pack_price_when_newest_and_adds_to_stock_when_asked()
    {
        var (f, _) = Example();
        var primer = f.Items[1];
        Assert.True(Cost.AddBuy(f, "pr", new StockBuy { Date = "2026-11-01", Price = 119.99m, Size = 1000, Shop = "Shop A" }, true));
        Assert.Equal(2000, primer.OnHand);
        Assert.Equal(119.99m, primer.PackPrice);
        Assert.Equal(1000, primer.Buys![0].Added);
        // an older buy logged later does not change the pack price
        Assert.True(Cost.AddBuy(f, "pr", new StockBuy { Date = "2026-10-01", Price = 99.99m, Size = 500 }, false));
        Assert.Equal(119.99m, primer.PackPrice);
        Assert.Equal(["2026-11-01", "2026-10-01"], Cost.NewestFirst(primer).Select(b => b.Date));
        // paid: 219.98 for 1500 primers over 2 buys
        Assert.Equal(new BuysPaid(219.98m, 1500, 2), Cost.Paid(primer));
        // deleting the newest takes its pack back off and the price follows the newest left
        Assert.True(Cost.DeleteBuy(f, "pr", primer.Buys[0].Id));
        Assert.Equal(1000, primer.OnHand);
        Assert.Equal((99.99m, 500.0), (primer.PackPrice, primer.PackSize));
        Assert.False(Cost.DeleteBuy(f, "pr", primer.Buys![0].Id));
        Assert.Null(primer.Buys);
        Assert.Equal(99.99m, primer.PackPrice);   // none left: the price stays
        Assert.False(Cost.AddBuy(f, "gone", new StockBuy(), false));
        // a powder pack is a mass; never past the most kept on hand
        Assert.True(Cost.AddBuy(f, "pw", new StockBuy { Date = "2026-12-01", Price = 1m, Size = 1e9 }, true));
        Assert.Equal(StockData.MaxKg, f.Items[0].OnHand);
    }

    [Fact]
    public void Tidy_keeps_buys_and_lot_fields_in_range_and_a_file_from_before_writes_as_it_was()
    {
        var f = new StockFile { Schema = StockData.Schema };
        var item = Item("pr", StockItem.Primer, 10, 1m, 100);
        item.Buys = [null!, new StockBuy { Id = "x", Price = -5m, Size = 0.4, Shop = new string('s', 900), Date = null!, Added = double.NaN },
            new StockBuy { Id = "x", Price = 1e12m, Size = 2.6 }];
        f.Items.Add(item);
        f.Items.Add(Item("empty", StockItem.Bullet, 1, null, null));
        f.Items[1].Buys = [];
        f.Brass.Add(new StockBrass { Lot = "l", Bought = "  ", Shop = "", Spread = "weird" });
        StockData.Tidy(f);
        Assert.Equal(2, item.Buys!.Count);
        Assert.NotEqual(item.Buys[0].Id, item.Buys[1].Id);
        Assert.Equal(0m, item.Buys[0].Price);
        Assert.Null(item.Buys[0].Size);   // 0.4 of a primer is no pack
        Assert.Equal(Cost.MaxShop, item.Buys[0].Shop.Length);
        Assert.Equal("", item.Buys[0].Date);
        Assert.Null(item.Buys[0].Added);
        Assert.Equal(Money.Max, item.Buys[1].Price);
        Assert.Equal(3, item.Buys[1].Size);
        Assert.Null(f.Items[1].Buys);
        Assert.Null(f.Brass[0].Bought);
        Assert.Null(f.Brass[0].Shop);
        Assert.Null(f.Brass[0].Spread);
        // a file with no buys and no lot fields writes no new names
        var json = System.Text.Json.JsonSerializer.Serialize(Example().F, SideStore.Json);
        foreach (var name in new[] { "\"buys\"", "\"bought\"", "\"shop\"", "\"spread\"" }) Assert.DoesNotContain(name, json);
    }

    // ── money ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Money_follows_the_region_chosen_and_the_preferences_keep_only_a_real_one()
    {
        Assert.NotNull(Money.Region("de-CH"));
        Assert.Null(Money.Region("de"));          // a language, not a region
        Assert.Null(Money.Region("xx-nowhere"));
        Assert.Null(Money.Region(""));
        Assert.All(Money.Regions(), c => Assert.False(c.IsNeutralCulture));
        Money.Override = null;
        try
        {
            Money.Chosen = Money.Region("de-DE");
            Assert.Equal("de-DE", Money.Culture.Name);
            Assert.Equal("1.234,50 €", Money.Show(1234.5m));
            Money.Chosen = Money.Region("ja-JP");
            Assert.Equal(1235m, Money.Round(1234.5m, Money.Culture));   // the yen has no decimals
            Money.Chosen = null;
            Assert.Equal(Money.SystemCulture.Name, Money.Culture.Name);
        }
        finally { Money.Override = Us; Money.Chosen = null; }
        string folder = TestHome.NewFolder("money-prefs");
        foreach (var (kept, want) in new[] { ("de-CH", "de-CH"), ("xx-nowhere", ""), ("fr", ""), (new string('a', 90), "") })
        {
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(file, $$"""{"MoneyRegion":"{{kept}}"}""");
            Assert.Equal(want, Prefs.Load(file).MoneyRegion);
        }
    }

    // ── the sheet ─────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly StockViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("cost-sheet"));
        public readonly List<string> Said = [];
        public LoadSession? Load;
        public BrassFile Brass = new();
        public IReadOnlyList<double>? Ladder;

        public Sheet()
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.BrassData = () => Brass;
            Vm.LadderCharges = () => Ladder;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Said.Add(t);
        }

        public void Type(string? onHand = null, string? price = null, string? size = null)
        {
            if (onHand != null) Vm.OnHandText = onHand;
            if (price != null) Vm.PriceText = price;
            if (size != null) Vm.SizeText = size;
            Vm.Commit();
        }
    }

    static LoadSession SavedLoad(double chargeKg)
    {
        string path = Path.Combine(TestHome.NewFolder("cost-load"), "Krieger.grtload");
        using (var s = LoadSession.New())
        {
            s.Doc.Set("caliber", "CaliberName", "6.5 Test");
            s.Doc.Set("projectile", "mname", "Maker");
            s.Doc.Set("projectile", "pname", "B 140");
            s.Doc.Set("propellant", "mname", "Maker");
            s.Doc.Set("propellant", "pname", "P 1");
            s.Doc.Set("propellant", "primer", "Primer LR");
            s.SetBase(Fields.Charge, chargeKg);
            s.Save(path);
        }
        return LoadSession.Open(path);
    }

    /// <summary>The worked example on the sheet, the open load at 43.5 gr, and a second primer to put in its place.</summary>
    static Sheet ExampleSheet()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.Open(UnitSet.Imperial);
        sheet.Load = SavedLoad(Gr(43.5));
        sheet.Brass.Lots.Add(Lot());
        sheet.Brass.Uses.Add(new BrassUse { Lot = "lot1", Load = LoadLinks.For(sheet.Load)! });
        vm.NewPowder(); sheet.Type("1", "52.99", "1");
        vm.NewPrimer(); sheet.Type("1000", "109.99", "1000");
        vm.NewBullet(); sheet.Type("100", "54.99", "100");
        vm.SelectId(StockViewModel.LotId("lot1"));
        vm.LotPriceText = "129.99";
        vm.LotSizeText = "100";
        vm.LotFiringsText = "5";
        vm.Commit();
        return sheet;
    }

    [Fact]
    public void The_costs_page_shows_each_load_a_ladder_and_what_if()
    {
        var sheet = ExampleSheet();
        var vm = sheet.Vm;
        // a second primer, not picked by the load
        vm.NewPrimer();
        vm.Name = "Primer B";
        sheet.Type("1000", "89.99", "1000");
        string second = vm.SelectedId;
        sheet.Ladder = [Gr(42), Gr(43), Gr(44)];
        vm.SelectId(StockViewModel.CostsId);
        Assert.True(vm.ShowsCosts);
        Assert.False(vm.ShowsCost);
        Assert.True(vm.CostsRow.On);
        // each load: $1.25 a round, $124.92 for 100
        var row = Assert.Single(vm.LoadCostRows);
        Assert.Equal("$1.25", row.PerRound);
        Assert.Equal("$124.92", row.ForRounds);
        Assert.True(row.Known);
        vm.CostRoundsText = "20";   // 24.9833
        Assert.Equal("$24.98", vm.LoadCostRows[0].ForRounds);
        Assert.Equal(Loc.F("Cost.ForRounds", "20"), vm.ForRoundsHeader);
        // the ladder: 3 steps of 5 (no plan), $18.68
        Assert.Equal(Loc.T("Cost.LadderFromLadder"), vm.LadderSource);
        Assert.Equal(3, vm.StepRows.Count);
        Assert.Equal("5", vm.PerStepText);
        Assert.Equal("$18.68", vm.LadderTotalText);
        Assert.Equal(Loc.F("Cost.LadderRounds", 3, 5, "15"), vm.LadderRoundsText);
        vm.PerStepText = "10";   // 37.3614
        Assert.Equal("$37.36", vm.LadderTotalText);
        // what if with primer B: 0.02 less a round, 2.00 less per 100
        Assert.Equal(StockViewModel.AsLoad, vm.WhatIfPrimer!.Id);
        Assert.Equal(Loc.F("Cost.Same", "$0.00", "$0.00"), vm.WhatIfDifference);
        vm.WhatIfPrimer = vm.WhatIfPrimers.Single(c => c.Id == second);
        Assert.Equal(Loc.F("Cost.LessBy", "$0.02", "$2.00"), vm.WhatIfDifference);
        Assert.Equal("$1.25", vm.WhatIfLoadTotal);
        Assert.Equal("$1.23", vm.WhatIfTotal);
        Assert.True(vm.WhatIfRows[1].Changed);
        Assert.False(vm.WhatIfRows[0].Changed);
        vm.WhatIfPrimer = vm.WhatIfPrimers.Single(c => c.Id == "");
        Assert.Equal(Loc.T("Cost.NoDifference"), vm.WhatIfDifference);
        // nothing on the Costs page writes the file
        Assert.Equal(4, vm.Data!.Items.Count);
        // no ladder: the test plan's charges and shots
        sheet.Ladder = null;
        vm.PlanFor = () => new RangePlan { Name = "Plan A", Shots = 3, Charges = [new PlanCharge { MassKg = Gr(42) }, new PlanCharge { MassKg = Gr(44) }] };
        vm.PerStepText = "";
        vm.SelectId(StockViewModel.CostsId);
        Assert.Equal(Loc.F("Cost.LadderFromPlan", "Plan A"), vm.LadderSource);
        Assert.Equal(2, vm.StepRows.Count);
        Assert.Equal("3", vm.PerStepText);
        vm.PlanFor = () => null;
        vm.CostRoundsText = "x";
        Assert.True(vm.CostRoundsBad);
    }

    [Fact]
    public void The_costs_page_says_what_is_missing_without_a_load()
    {
        var sheet = new Sheet();
        sheet.Vm.Open(UnitSet.Metric);
        sheet.Vm.SelectId(StockViewModel.CostsId);
        Assert.True(sheet.Vm.ShowsCosts);
        Assert.Empty(sheet.Vm.LoadCostRows);
        Assert.Equal(Loc.T("Cost.NoLoads"), sheet.Vm.LoadsNote);
        Assert.Equal(Loc.T("Cost.LadderNoLoad"), sheet.Vm.LadderSource);
        Assert.Equal(Loc.T("Cost.WhatIfNoLoad"), sheet.Vm.WhatIfNote);
        Assert.Equal(Loc.F("Cost.SpentRounds", 0, "0"), sheet.Vm.SpentRoundsText);
        Assert.Contains(Loc.T("Cost.SpentNone"), sheet.Vm.SpentNote);
    }

    [Fact]
    public void Spent_on_the_sheet_follows_the_dates_typed()
    {
        var sheet = ExampleSheet();
        var vm = sheet.Vm;
        vm.SelectId(StockViewModel.CostId);
        vm.UseRounds = "10";
        vm.UseStock();
        vm.SelectId(StockViewModel.CostsId);
        // from Jan 1 to today: 10 rounds, powder 52.99 × 435 / 7000 = 3.29295, primers 1.0999, bullets 5.499 = 9.89185
        Assert.Equal(EntryDates.Show("2026-01-01", Loc.Culture), vm.SpentFrom);
        Assert.Equal(Loc.F("Cost.SpentRounds", 1, "10"), vm.SpentRoundsText);
        Assert.Equal("$9.89", vm.SpentTotalText);
        Assert.Contains(Loc.T("Cost.SpentNoBrass"), vm.SpentNote);
        vm.SpentTo = EntryDates.Show("2026-11-30", Loc.Culture);
        Assert.Equal(Loc.F("Cost.SpentRounds", 0, "0"), vm.SpentRoundsText);
        vm.SpentTo = "not a day";
        Assert.True(vm.SpentToBad);
        Assert.Equal("", vm.SpentRoundsText);
    }

    [Fact]
    public void A_buy_logged_on_the_sheet_is_one_undo_step()
    {
        var sheet = ExampleSheet();
        var vm = sheet.Vm;
        string primer = vm.Data!.Items.Single(i => i.Kind == StockItem.Primer).Id;
        vm.SelectId(primer);
        Assert.Equal("1000", vm.BuySize);
        Assert.Equal(EntryDates.Show("2026-12-06", Loc.Culture), vm.BuyDate);
        Assert.False(vm.HasBuys);
        vm.BuyDate = EntryDates.Show("2026-11-01", Loc.Culture);
        vm.BuyPrice = "119.99";
        vm.BuyShop = "Shop A";
        vm.LogBuy();
        Assert.Equal(Loc.T("Cost.BuyLoggedAdded"), sheet.Said[^1]);
        var item = vm.Data.Items.Single(i => i.Id == primer);
        Assert.Equal(2000, item.OnHand);
        Assert.Equal(119.99m, item.PackPrice);
        var row = Assert.Single(vm.BuyRows);
        Assert.Equal("$119.99", row.PriceText);
        Assert.Equal("Shop A", row.Shop);
        Assert.Equal("2026-11-01", item.Buys![0].Date);
        Assert.Equal("", vm.BuyPrice);
        vm.Undo();
        item = vm.Data.Items.Single(i => i.Id == primer);
        Assert.Equal(1000, item.OnHand);
        Assert.Equal(109.99m, item.PackPrice);
        Assert.Null(item.Buys);
        vm.Redo();
        Assert.Single(vm.BuyRows);
        // a second buy without adding: the average shows
        vm.BuyAddsStock = false;
        vm.BuyDate = EntryDates.Show("2026-12-01", Loc.Culture);
        vm.BuyPrice = "100";
        vm.LogBuy();
        Assert.Equal(Loc.T("Cost.BuyLogged"), sheet.Said[^1]);
        Assert.Equal(2, vm.BuyRows.Count);
        Assert.Equal(Loc.F("Cost.PaidAverage", 2, "$219.99", Loc.F("Stock.PerPiece", "$0.11")), vm.BuysPaidText);
        // deleting the first takes its pack back off
        vm.DeleteBuy(vm.BuyRows.Single(r => r.PriceText == "$119.99"));
        Assert.Equal(Loc.T("Cost.BuyDeletedTaken"), sheet.Said[^1]);
        Assert.Equal(1000, vm.Data.Items.Single(i => i.Id == primer).OnHand);
        // a price that does not read writes nothing
        vm.BuyPrice = "abc";
        Assert.True(vm.BuyPriceBad);
        vm.LogBuy();
        Assert.Equal(Loc.T("Cost.PriceNeeded"), sheet.Said[^1]);
        Assert.Single(vm.BuyRows);
    }

    [Fact]
    public void A_lots_spread_date_and_shop_are_kept_and_no_firings_is_said_plainly()
    {
        var sheet = ExampleSheet();
        var vm = sheet.Vm;
        vm.SelectId(StockViewModel.LotId("lot1"));
        Assert.Equal(2, vm.SpreadChoices.Count);
        Assert.Equal(Cost.Expected, vm.SpreadPick!.Id);
        Assert.Equal("", vm.LotSpreadNote);
        vm.LotBoughtText = EntryDates.Show("2026-11-02", Loc.Culture);
        vm.LotShopText = "Shop B";
        Assert.True(vm.HasDraft);
        vm.Commit();
        var b = vm.Data!.Brass.Single();
        Assert.Equal(("2026-11-02", "Shop B"), (b.Bought, b.Shop));
        Assert.False(vm.HasDraft);
        // over the firings so far, none logged yet
        vm.SpreadPick = vm.SpreadChoices.Single(c => c.Id == Cost.Fired);
        Assert.Equal(Cost.Fired, vm.Data.Brass.Single().Spread);
        Assert.Equal(Loc.T("Cost.NoFiringsYetLong"), vm.LotSpreadNote);
        vm.SelectId(StockViewModel.CostId);
        Assert.Contains(vm.CostRows, r => r.How == Loc.T("Stock.Missing.NoFiringsYet"));
        // two firings logged in Brass: 129.99 / 100 / 2 = 0.64995 a round
        sheet.Brass.Lots[0].Events.Add(new BrassEvent { Id = "a", Kind = BrassEvent.Fired, Date = "2026-11-10" });
        sheet.Brass.Lots[0].Events.Add(new BrassEvent { Id = "b", Kind = BrassEvent.Fired, Date = "2026-11-20" });
        vm.SelectId(StockViewModel.LotId("lot1"));
        Assert.Equal("", vm.LotSpreadNote);
        Assert.Equal(Loc.F("Cost.SpreadFired", 2), vm.SpreadPick!.Title);
        vm.Undo();   // the spread back to as it was
        Assert.Null(vm.Data.Brass.Single().Spread);
        vm.LotBoughtText = "not a day";
        Assert.True(vm.LotBoughtBad);
    }

    [Fact]
    public void Picking_a_money_region_on_the_sheet_keeps_it_in_the_preferences()
    {
        var sheet = ExampleSheet();
        var vm = sheet.Vm;
        var prefs = new Prefs();
        vm.UseMoneyRegion(prefs);
        Assert.Null(Money.Chosen);
        vm.SelectId(StockViewModel.CostsId);
        Assert.Equal("", vm.MoneyPick!.Id);
        Assert.True(vm.MoneyChoices.Count > 20);
        vm.MoneyPick = vm.MoneyChoices.Single(c => c.Id == "de-CH");
        Assert.Equal("de-CH", Money.Chosen!.Name);
        Assert.Equal("de-CH", prefs.MoneyRegion);
        vm.MoneyPick = vm.MoneyChoices[0];
        Assert.Null(Money.Chosen);
        Assert.Equal("", prefs.MoneyRegion);
        vm.UseMoneyRegion(new Prefs { MoneyRegion = "en-GB" });
        Assert.Equal("en-GB", Money.Chosen!.Name);
    }

    [Fact]
    public void The_search_box_opens_the_costs_page()
    {
        using var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-cost"));
        shell.Stock.Store = () => store;
        shell.Brass.Store = () => store;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Cost.Action");
        shell.Palette.Items.First(i => i.Title == Loc.T("Cost.Action")).Run();
        Assert.True(shell.Stock.IsOpen);
        Assert.True(shell.Stock.ShowsCosts);
        Assert.Equal(StockViewModel.CostsId, shell.Stock.SelectedId);
        Assert.True(shell.Escape());
    }

    // ── the words ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_cost_words_are_in_every_language_in_one_block_and_give_no_advice()
    {
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var ours = en.Keys.Where(k => k.StartsWith("Cost.") || k == "Stock.Missing.NoFiringsYet").ToList();
        Assert.Equal("Stock.Missing.NoFiringsYet", ours[0]);
        Assert.True(ours.Count > 90);
        foreach (var k in ours)
        {
            Assert.False(banned.IsMatch(en[k]), $"{k}: {en[k]}");
            Assert.DoesNotContain("CUP", en[k]);
            Assert.DoesNotContain("GRT", en[k]);
        }
        var holes = new Regex(@"\{\d+\}");
        Assert.Equal(27, Directory.GetFiles(dir, "*.json").Length);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            int same = 0;
            foreach (var k in ours)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", v);
                Assert.DoesNotContain("CUP", v);
                Assert.Equal(holes.Matches(en[k]).Select(m => m.Value).Order(), holes.Matches(v!).Select(m => m.Value).Order());
                if (v == en[k]) same++;
            }
            if (!file.EndsWith("en.json")) Assert.True(same < 8, $"{Path.GetFileName(file)}: {same} keys left in English");
            var keys = t.Keys.ToList();
            int first = keys.IndexOf(ours[0]);
            Assert.Equal(ours, keys.Skip(first).Take(ours.Count));
        }
        foreach (var (code, _) in Loc.Languages)
            Assert.False(string.IsNullOrWhiteSpace(Loc.Texts(code).GetValueOrDefault("Stock.Missing." + CostMissing.NoFiringsYet)), code);
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
