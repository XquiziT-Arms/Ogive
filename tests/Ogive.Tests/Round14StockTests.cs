using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Stock;
using Xunit;
using StockData = Ogive.Core.Store.Stock;

namespace Ogive.Tests;

/// <summary>Components on hand, the cost of a round part by part, the rounds the stock makes, Use
/// stock as one undo step, low-stock marks, money in decimal and in the user's own currency, and mass through GMP's
/// unit code. The cost examples are worked by hand in the comments.</summary>
public sealed class Round14StockTests : IDisposable
{
    static readonly DateOnly Day = new(2026, 12, 5);
    static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public Round14StockTests() => Money.Override = Us;
    public void Dispose() => Money.Override = null;

    static double Gr(double grains) => UnitCatalog.Grain.ToBase(grains);
    static double Lb(double pounds) => UnitCatalog.Pound.ToBase(pounds);

    static StockItem Item(string kind, string name, double onHand, decimal? price, double? size, double? low = null) =>
        new() { Id = StockData.NewId(), Kind = kind, Name = name, OnHand = onHand, PackPrice = price, PackSize = size, Low = low };

    /// <summary>The example worked by hand: 43.5 gr of a powder bought at 52.99 a pound, primers at 109.99 a thousand,
    /// bullets at 54.99 a hundred, and a lot of 100 cases at 129.99 fired 5 times each.</summary>
    static (StockFile F, StockLoad Load, StockItem Powder, StockItem Primer, StockItem Bullet) Example()
    {
        var f = new StockFile { Schema = StockData.Schema };
        var powder = Item(StockItem.Powder, "Maker P 1", Lb(1), 52.99m, Lb(1));
        var primer = Item(StockItem.Primer, "Primer LR", 1000, 109.99m, 1000);
        var bullet = Item(StockItem.Bullet, "Maker B 140", 100, 54.99m, 100);
        f.Items.AddRange([powder, primer, bullet]);
        var load = new StockLoad { Load = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("6.5 Test", "B", "P", "a")), Powder = powder.Id, Primer = primer.Id, Bullet = bullet.Id };
        f.Loads.Add(load);
        f.Brass.Add(new StockBrass { Lot = "lot1", PackPrice = 129.99m, PackSize = 100, Firings = 5 });
        return (f, load, powder, primer, bullet);
    }

    static BrassLot Lot(int count = 100, int lost = 0)
    {
        var lot = new BrassLot { Id = "lot1", Name = "Lot A", Count = count };
        if (lost > 0) lot.Events.Add(new BrassEvent { Id = "l", Kind = BrassEvent.Lost, Date = "2026-11-01", Cases = lost });
        return lot;
    }

    // ── the cost of a round, worked by hand ────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_cost_of_a_round_matches_the_example_worked_by_hand()
    {
        var (f, load, _, _, _) = Example();
        var cost = StockData.CostOf(f, load, Gr(43.5), Lot());
        // powder: 52.99 × 43.5 / 7000 = 2305.065 / 7000 = 0.329295 (a pound is 7000 grains)
        Assert.Equal(0.329295m, cost[StockPart.Powder].PerRound!.Value, 9);
        // primer: 109.99 / 1000 = 0.10999; bullet: 54.99 / 100 = 0.5499; brass: 129.99 / 100 / 5 = 0.25998 (exact in decimal)
        Assert.Equal(0.10999m, cost[StockPart.Primer].PerRound);
        Assert.Equal(0.5499m, cost[StockPart.Bullet].PerRound);
        Assert.Equal(0.25998m, cost[StockPart.Brass].PerRound);
        // total 1.249165, shown $1.25; the parts shown $0.33, $0.11, $0.55, $0.26 also make $1.25
        Assert.True(cost.Complete);
        Assert.Equal(1.249165m, cost.Total, 9);
        Assert.Equal("$1.25", Money.Show(cost.Total, Us));
        Assert.Equal(["$0.33", "$0.11", "$0.55", "$0.26"], cost.Parts.Select(p => Money.Show(p.PerRound!.Value, Us)));
        Assert.Equal("$124.92", Money.Show(cost.Total * 100, Us));
    }

    [Fact]
    public void A_second_example_in_grams_and_kilograms_matches_by_hand()
    {
        // 2.6 g from a 0.5 kg tin at 45.00: 45 × 2.6 / 500 = 0.234; primers 6.50 per 100 = 0.065; bullets 39.90 per 50 = 0.798
        var f = new StockFile();
        var powder = Item(StockItem.Powder, "P", 0.5, 45.00m, UnitCatalog.Kilogram.ToBase(0.5));
        var primer = Item(StockItem.Primer, "Pr", 100, 6.50m, 100);
        var bullet = Item(StockItem.Bullet, "B", 50, 39.90m, 50);
        f.Items.AddRange([powder, primer, bullet]);
        var load = new StockLoad { Powder = powder.Id, Primer = primer.Id, Bullet = bullet.Id };
        var cost = StockData.CostOf(f, load, UnitCatalog.Gram.ToBase(2.6), null);
        Assert.Equal(0.234m, cost[StockPart.Powder].PerRound!.Value, 9);
        Assert.Equal(0.065m, cost[StockPart.Primer].PerRound);
        Assert.Equal(0.798m, cost[StockPart.Bullet].PerRound);
        // no lot: the brass is not picked, and the total counts the three parts with a price (1.097)
        Assert.Equal(CostMissing.NotPicked, cost[StockPart.Brass].Missing);
        Assert.False(cost.Complete);
        Assert.Equal(1.097m, cost.Total, 9);
    }

    [Fact]
    public void A_part_without_a_price_says_what_is_missing_and_is_left_out_of_the_total()
    {
        var (f, load, powder, primer, _) = Example();
        powder.PackPrice = null;
        primer.PackSize = null;
        f.Brass[0].Firings = null;
        var cost = StockData.CostOf(f, load, Gr(43.5), Lot());
        Assert.Equal(CostMissing.NoPrice, cost[StockPart.Powder].Missing);
        Assert.Equal(CostMissing.NoPrice, cost[StockPart.Primer].Missing);
        Assert.Equal(CostMissing.NoFirings, cost[StockPart.Brass].Missing);
        Assert.Equal(0.5499m, cost.Total);
        // a load with no charge has no powder cost
        var e = Example();
        Assert.Equal(CostMissing.NoCharge, StockData.CostOf(e.F, e.Load, 0, null)[StockPart.Powder].Missing);
        Assert.Equal(CostMissing.NoCharge, StockData.PowderCost(e.Powder, double.NaN).Missing);
        // nothing picked at all
        Assert.All(StockData.CostOf(f, null, Gr(43.5), null).Parts, p => Assert.Equal(CostMissing.NotPicked, p.Missing));
    }

    // ── mass through GMP's unit code ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Mass_goes_through_GMPs_units_a_pound_holds_7000_grains_and_a_kilogram_1000_grams()
    {
        Assert.Equal(7000, StockData.ChargesIn(Lb(1), Gr(1)));
        Assert.Equal(1000, StockData.ChargesIn(UnitCatalog.Kilogram.ToBase(1), UnitCatalog.Gram.ToBase(1)));
        Assert.Equal(160, StockData.ChargesIn(Lb(1), Gr(43.5)));        // 7000 / 43.5 = 160.9
        Assert.Equal(14000, StockData.ChargesIn(Lb(8), Gr(4)));         // 56000 / 4, a hair off a whole number in double
        Assert.Equal(0, StockData.ChargesIn(0, Gr(43.5)));
        Assert.Null(StockData.ChargesIn(Lb(1), 0));
        // the units are GMP's own: the charge unit of a unit set, and the pound as GMP shows a gun's mass
        Assert.Same(UnitCatalog.Grain, Format.ChargeUnit(UnitSet.Imperial));
        Assert.Same(UnitCatalog.Gram, Format.ChargeUnit(UnitSet.Metric));
        Assert.Same(UnitCatalog.Pound, UnitSet.Imperial[Quantity.GunMass]);
        Assert.Same(UnitCatalog.Kilogram, UnitSet.Metric[Quantity.GunMass]);
        Assert.Equal(Grt.Engine.Units.Grain, UnitCatalog.Grain.Factor);
    }

    [Fact]
    public void The_cost_is_the_same_whichever_units_are_shown()
    {
        var a = Sheet.Make(UnitSet.Imperial, out var one);
        a.Vm.NewPowder();
        a.Type(one, onHand: "1", price: "52.99", size: "1");
        var b = Sheet.Make(UnitSet.Metric, out var two);
        b.Vm.NewPowder();
        b.Type(two, onHand: "0.45359237", price: "52.99", size: "0.45359237");
        var pa = a.Vm.Data!.Items.Single();
        var pb = b.Vm.Data!.Items.Single();
        Assert.Equal(Lb(1), pa.OnHand, 12);
        Assert.Equal(pa.OnHand, pb.OnHand, 12);
        Assert.Equal(pa.PackSize!.Value, pb.PackSize!.Value, 12);
        Assert.Equal(StockData.PowderCost(pa, Gr(43.5)).PerRound!.Value, StockData.PowderCost(pb, Gr(43.5)).PerRound!.Value, 12);
        // the per-unit price shows in the unit of the sheet
        Assert.Equal(Loc.F("Stock.PerUnit", "$52.99", "lb"), a.Vm.ItemPerText);
        Assert.Equal(Loc.F("Stock.PerUnit", "$116.82", "kg"), b.Vm.ItemPerText);   // 52.99 / 0.45359237 = 116.823...
    }

    // ── money ──────────────────────────────────────────────────────────────────────────────────────────────────

    static CultureInfo WithDigits(int digits, string symbol)
    {
        var c = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        c.NumberFormat.CurrencyDecimalDigits = digits;
        c.NumberFormat.CurrencySymbol = symbol;
        return c;
    }

    [Fact]
    public void Money_is_rounded_to_the_cultures_currency_digits_half_away_from_zero()
    {
        Assert.Equal(0.13m, Money.Round(0.125m, Us));
        Assert.Equal(0.12m, Money.Round(0.1249m, Us));
        Assert.Equal("$0.13", Money.Show(0.125m, Us));
        var yen = CultureInfo.GetCultureInfo("ja-JP");
        Assert.Equal(0, yen.NumberFormat.CurrencyDecimalDigits);
        Assert.Equal(2m, Money.Round(1.5m, yen));
        Assert.Equal(125m, Money.Round(124.9165m, yen));
        Assert.DoesNotContain(yen.NumberFormat.CurrencyDecimalSeparator, Money.Show(124.9165m, yen).Replace(yen.NumberFormat.CurrencySymbol, ""));
        Assert.Contains("125", Money.Show(124.9165m, yen));
        var three = WithDigits(3, "KD");
        Assert.Equal(0.260m, Money.Round(0.25998m, three));
        Assert.Equal("KD0.260", Money.Show(0.25998m, three));
        Assert.Equal(1.250m, Money.Round(1.2495m, three));
        // the user's own decimal sign and symbol, never another currency
        var de = CultureInfo.GetCultureInfo("de-DE");
        string shown = Money.Show(1.249165m, de);
        Assert.Contains("1,25", shown);
        Assert.Contains("€", shown);
        Assert.DoesNotContain("$", shown);
    }

    [Theory]
    [InlineData("en-US", "52.99", "52.99")]
    [InlineData("en-US", "$52.99", "52.99")]
    [InlineData("en-US", " USD 52.99 ", "52.99")]
    [InlineData("en-US", "1,234.50", "1234.50")]
    [InlineData("en-US", "52,99", "52.99")]
    [InlineData("en-US", "52,000", "52000")]
    [InlineData("en-US", "0.10999", "0.10999")]
    [InlineData("de-DE", "52,99", "52.99")]
    [InlineData("de-DE", "52,99 €", "52.99")]
    [InlineData("de-DE", "1.234,50", "1234.50")]
    [InlineData("de-DE", "41.5", "41.5")]
    [InlineData("fr-FR", "1 234,50", "1234.50")]
    [InlineData("ja-JP", "¥1,250", "1250")]
    public void A_typed_price_reads_as_the_user_writes_money(string culture, string typed, string expected)
    {
        Assert.True(Money.TryParse(typed, CultureInfo.GetCultureInfo(culture), out var v), typed);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), v);
    }

    [Theory]
    [InlineData("en-US", "")]
    [InlineData("en-US", "-1")]
    [InlineData("en-US", "abc")]
    [InlineData("en-US", "1.2.3")]
    [InlineData("en-US", "1e5")]
    [InlineData("en-US", "1,23,4")]
    [InlineData("en-US", "100000001")]
    [InlineData("en-US", "NaN")]
    [InlineData("de-CH", "52,000")]
    public void A_price_that_does_not_read_is_refused(string culture, string typed) =>
        Assert.False(Money.TryParse(typed, CultureInfo.GetCultureInfo(culture), out _), typed);

    [Fact]
    public void A_price_in_a_box_reads_back_as_the_same_decimal()
    {
        foreach (var name in new[] { "en-US", "de-DE", "fr-FR", "ja-JP", "ru-RU", "fi-FI", "pt-BR" })
        {
            var c = CultureInfo.GetCultureInfo(name);
            foreach (var v in new[] { 0m, 52.99m, 0.10999m, 1234.5m, 99_999_999.99m })
            {
                string box = Money.Edit(v, c);
                Assert.True(Money.TryParse(box, c, out var back), $"{name}: {box}");
                Assert.Equal(v, back);
            }
        }
    }

    [Fact]
    public void Money_never_passes_through_a_double()
    {
        // every money field and result in the stock data is a decimal
        var moneyTypes = new[] { typeof(decimal), typeof(decimal?) };
        Assert.Contains(typeof(StockItem).GetProperty(nameof(StockItem.PackPrice))!.PropertyType, moneyTypes);
        Assert.Contains(typeof(StockBrass).GetProperty(nameof(StockBrass.PackPrice))!.PropertyType, moneyTypes);
        Assert.Contains(typeof(PartCost).GetProperty(nameof(PartCost.PerRound))!.PropertyType, moneyTypes);
        Assert.Equal(typeof(decimal), typeof(RoundCost).GetProperty(nameof(RoundCost.Total))!.PropertyType);
        // a price that a double cannot hold exactly stays exact: 0.1 + 0.2 is 0.3
        var f = new StockFile();
        var a = Item(StockItem.Primer, "a", 1, 0.1m, 1);
        var b = Item(StockItem.Bullet, "b", 1, 0.2m, 1);
        f.Items.AddRange([a, b]);
        Assert.Equal(0.3m, StockData.CostOf(f, new StockLoad { Primer = a.Id, Bullet = b.Id }, 0, null).Total);
        // and a price is written to the file as the number typed
        string json = JsonSerializer.Serialize(new StockFile { Items = [Item(StockItem.Primer, "p", 1, 109.99m, 1000)] }, SideStore.Json);
        Assert.Contains("\"packPrice\":109.99", json.Replace(" ", ""));
    }

    // ── rounds you can load ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Rounds_you_can_load_is_the_smallest_and_names_what_runs_out_first()
    {
        var (f, load, powder, primer, bullet) = Example();
        // powder 160 charges, primers 1000, bullets 100, cases left 96
        var left = StockData.RoundsOf(f, load, Gr(43.5), Lot(100, 4));
        Assert.Equal(96, left.Rounds);
        Assert.Equal([StockPart.Brass], left.First);
        Assert.Empty(left.NotCounted);
        bullet.OnHand = 96;
        left = StockData.RoundsOf(f, load, Gr(43.5), Lot(100, 4));
        Assert.Equal(96, left.Rounds);
        Assert.Equal([StockPart.Bullet, StockPart.Brass], left.First);
        powder.OnHand = Gr(43.5) * 10;
        left = StockData.RoundsOf(f, load, Gr(43.5), Lot(100, 4));
        Assert.Equal(10, left.Rounds);
        Assert.Equal([StockPart.Powder], left.First);
        // a component not picked is not counted, and is said
        load.Primer = "";
        primer.OnHand = 0;
        left = StockData.RoundsOf(f, load, Gr(43.5), null);
        Assert.Equal(10, left.Rounds);
        Assert.Equal([StockPart.Primer, StockPart.Brass], left.NotCounted);
        // nothing picked: no number
        Assert.Null(StockData.RoundsOf(f, null, Gr(43.5), null).Rounds);
    }

    // ── low-stock marks ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Low_stock_marks_are_off_until_the_user_sets_one()
    {
        var item = Item(StockItem.Primer, "p", 0, null, null);
        Assert.Null(item.Low);
        Assert.False(StockData.IsLow(item));        // even with none on hand
        item.Low = 100;
        item.OnHand = 100;
        Assert.True(StockData.IsLow(item));
        item.OnHand = 101;
        Assert.False(StockData.IsLow(item));
        Assert.False(StockData.IsLow(null, 0));
        Assert.False(StockData.IsLow(new StockBrass { Lot = "x" }, 0));
        Assert.True(StockData.IsLow(new StockBrass { Lot = "x", Low = 20 }, 20));

        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        vm.NewPrimer();
        sheet.Type(vm, onHand: "50");
        Assert.False(vm.ItemLow);
        Assert.False(vm.Primers.Single().Low);
        sheet.Type(vm, low: "50");
        Assert.True(vm.ItemLow);
        Assert.True(vm.Primers.Single().Low);
        Assert.Contains(Loc.T("Stock.Low"), vm.Primers.Single().Spoken);
        sheet.Type(vm, low: "");
        Assert.Null(vm.Data!.Items.Single().Low);
        Assert.False(vm.ItemLow);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly StockViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("stock-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public BrassFile Brass = new();

        public static Sheet Make(UnitSet units, out StockViewModel vm)
        {
            var s = new Sheet();
            s.Vm.Open(units);
            vm = s.Vm;
            return s;
        }

        Sheet()
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.BrassData = () => Brass;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
        }

        /// <summary>Types in the selected component's boxes (null: left as it is) and leaves them.</summary>
        public void Type(StockViewModel vm, string? name = null, string? onHand = null, string? price = null, string? size = null, string? low = null)
        {
            if (name != null) vm.Name = name;
            if (onHand != null) vm.OnHandText = onHand;
            if (price != null) vm.PriceText = price;
            if (size != null) vm.SizeText = size;
            if (low != null) vm.LowText = low;
            vm.Commit();
        }

        public void Cost() => Vm.SelectId(StockViewModel.CostId);
    }

    /// <summary>A load saved by GMP's own code with a charge, opened as the open load.</summary>
    static LoadSession SavedLoad(string folder, double chargeKg, string name = "Krieger")
    {
        string path = Path.Combine(folder, name + ".grtload");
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

    /// <summary>The worked example on the sheet: the open load at 43.5 gr, its powder, primer and bullet made from the
    /// load (so picked), priced as in <see cref="Example"/>, and a lot of 100 cases linked on the Brass sheet.</summary>
    static Sheet ExampleSheet(out StockViewModel vm, out string path)
    {
        var sheet = Sheet.Make(UnitSet.Imperial, out vm);
        sheet.Load = SavedLoad(TestHome.NewFolder("stock-load"), Gr(43.5));
        path = sheet.Load.Path!;
        sheet.Brass.Lots.Add(Lot());
        sheet.Brass.Uses.Add(new BrassUse { Lot = "lot1", Load = LoadLinks.For(sheet.Load)! });
        vm.NewPowder();
        sheet.Type(vm, onHand: "1", price: "52.99", size: "1");
        vm.NewPrimer();
        sheet.Type(vm, onHand: "1000", price: "109.99", size: "1000");
        vm.NewBullet();
        sheet.Type(vm, onHand: "100", price: "54.99", size: "100");
        vm.SelectId(StockViewModel.LotId("lot1"));
        vm.LotPriceText = "129.99";
        vm.LotSizeText = "100";
        vm.LotFiringsText = "5";
        vm.Commit();
        sheet.Cost();
        return sheet;
    }

    [Fact]
    public void New_components_are_named_and_picked_from_the_open_load()
    {
        var sheet = ExampleSheet(out var vm, out _);
        var f = vm.Data!;
        Assert.Equal(["Maker P 1", "Primer LR", "Maker B 140"], f.Items.Select(i => i.Name));
        var load = Assert.Single(f.Loads);
        Assert.Equal((f.Items[0].Id, f.Items[1].Id, f.Items[2].Id), (load.Powder, load.Primer, load.Bullet));
        Assert.Equal(f.Items[0].Id, vm.PowderPick!.Id);
        Assert.Equal(f.Items[1].Id, vm.PrimerPick!.Id);
        Assert.Equal(f.Items[2].Id, vm.BulletPick!.Id);
        // a second powder is not picked over the first; picking it is one undo step
        vm.NewPowder();
        Assert.Equal(f.Items[0].Id, vm.Data!.Loads[0].Powder);
        sheet.Cost();
        vm.PowderPick = vm.PowderChoices.Last();
        Assert.Equal(vm.Data!.Items[3].Id, vm.Data!.Loads[0].Powder);
        vm.Undo();
        Assert.Equal(f.Items[0].Id, vm.Data!.Loads[0].Powder);
        // "None" un-picks
        vm.PowderPick = vm.PowderChoices[0];
        Assert.Equal("", vm.Data!.Loads[0].Powder);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void The_sheet_shows_each_part_of_the_cost_and_the_total()
    {
        var sheet = ExampleSheet(out var vm, out _);
        Assert.True(vm.ShowsCost);
        Assert.Equal(4, vm.CostRows.Count);
        Assert.Equal(["$0.33", "$0.11", "$0.55", "$0.26"], vm.CostRows.Select(r => r.PerRound));
        Assert.Equal(["$32.93", "$11.00", "$54.99", "$26.00"], vm.CostRows.Select(r => r.Per100));
        Assert.Equal(Enum.GetNames<StockPart>().Select(p => Loc.T("Stock.Part." + p)), vm.CostRows.Select(r => r.Part));
        Assert.Equal(Loc.F("Stock.How.Powder", "43.5 gr", "1 lb", "$52.99"), vm.CostRows[0].How);
        Assert.Equal(Loc.F("Stock.How.Piece", "$109.99", "1,000"), vm.CostRows[1].How);
        Assert.Equal(Loc.F("Stock.How.Brass", "$129.99", "100", 5), vm.CostRows[3].How);
        Assert.Equal("$1.25", vm.TotalText);
        Assert.Equal("$124.92", vm.Total100Text);
        Assert.False(vm.HasCostNote);
        // the lot's firings typed on the cost: 10 firings halve the brass part
        Assert.Equal("5", vm.CostFiringsText);
        Assert.Equal(Loc.F("Stock.FiredSoFar", 0), vm.CostFiredText);
        vm.CostFiringsText = "10";
        vm.Commit();
        Assert.Equal("$0.13", vm.CostRows[3].PerRound);
        Assert.Equal(10, vm.Data!.Brass.Single().Firings);
        // rounds: 7000 / 43.5 = 160 charges, 1000 primers, 100 bullets, 100 cases: bullets and cases together
        Assert.Equal(Loc.F("Stock.RoundsMany", "100", Loc.T("Stock.Part.Bullet") + Loc.T("Stock.ListAnd") + Loc.T("Stock.Part.Brass")), vm.RoundsText);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void Parts_rounded_on_their_own_that_do_not_add_up_are_said()
    {
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        sheet.Load = SavedLoad(TestHome.NewFolder("stock-round"), UnitCatalog.Gram.ToBase(2));
        vm.NewPrimer();
        sheet.Type(vm, price: "4.99", size: "1000");      // 0.00499, shown $0.00
        vm.NewBullet();
        sheet.Type(vm, price: "4.99", size: "1000");
        sheet.Cost();
        Assert.Equal(["", "$0.00", "$0.00", ""], vm.CostRows.Select(r => r.PerRound));
        Assert.Equal("$0.01", vm.TotalText);                  // 0.00998, rounded once
        Assert.Contains(Loc.T("Stock.RoundedNote"), vm.CostNote);
        Assert.Contains(Loc.T("Stock.PartTotal"), vm.CostNote);
        Assert.Equal(Loc.T("Stock.Missing.NotPicked"), vm.CostRows[0].How);
        Assert.Equal(Loc.T("Stock.Missing.NotPicked"), vm.CostRows[3].How);
        Assert.True(vm.CostRows[0].Missing);
    }

    [Fact]
    public void Use_stock_takes_off_what_was_used_as_one_undo_step_logged_with_its_date()
    {
        var sheet = ExampleSheet(out var vm, out string path);
        byte[] loadBytes = File.ReadAllBytes(path);
        Assert.True(vm.CanUse);
        Assert.Equal(EntryDates.Show("2026-12-05", Loc.Culture), vm.UseDate);
        vm.UseRounds = "20";
        vm.UseDate = EntryDates.Show("2026-12-01", Loc.Culture);
        vm.UseStock();
        var f = vm.Data!;
        Assert.Equal(Lb(1) - 20 * Gr(43.5), f.Items[0].OnHand, 12);
        Assert.Equal(980, f.Items[1].OnHand);
        Assert.Equal(80, f.Items[2].OnHand);
        var use = Assert.Single(f.Log);
        Assert.Equal(("2026-12-01", 20, "Krieger"), (use.Date, use.Rounds, use.Load));
        Assert.Equal(3, use.Taken.Count);
        Assert.Equal(Loc.F("Stock.Used", "20", EntryDates.Show("2026-12-01", Loc.Culture)), sheet.Said.Last());
        Assert.Equal("", vm.UseRounds);
        Assert.True(vm.HasLog);
        Assert.Equal(Loc.F("Stock.LogRoundsOf", "20", "Krieger"), vm.LogRows.Single().Title);
        // the brass is not taken off (its cases come back), and the load file is never written
        Assert.Equal(100, BrassLots.CasesLeft(sheet.Brass.Lots[0]));
        Assert.Equal(loadBytes, File.ReadAllBytes(path));
        // one undo puts all three back and takes the log entry off; redo does it again
        vm.Undo();
        f = vm.Data!;
        Assert.Equal((Lb(1), 1000d, 100d), (f.Items[0].OnHand, f.Items[1].OnHand, f.Items[2].OnHand));
        Assert.Empty(f.Log);
        vm.Redo();
        Assert.Equal(980, vm.Data!.Items[1].OnHand);
        Assert.Single(vm.Data!.Log);
        // the file on disk holds what is shown
        var disk = sheet.Store.Read(StockData.Kind).Data;
        Assert.Equal(980, disk.Items[1].OnHand);
        Assert.Single(disk.Log);
    }

    [Fact]
    public void Use_stock_never_goes_below_nothing_and_says_what_ran_short()
    {
        var sheet = ExampleSheet(out var vm, out _);
        vm.UseRounds = "150";
        vm.UseStock();
        var f = vm.Data!;
        Assert.Equal(Lb(1) - 150 * Gr(43.5), f.Items[0].OnHand, 12);
        Assert.Equal(850, f.Items[1].OnHand);
        Assert.Equal(0, f.Items[2].OnHand);
        Assert.Contains(Loc.F("Stock.Short", Loc.T("Stock.Part.Bullet")), sheet.Said.Last());
        Assert.Equal(100, f.Log.Single().Taken.Single(t => t.Kind == StockItem.Bullet).Amount);
        // a count or a date that does not read takes nothing off
        vm.UseRounds = "1.5";
        vm.UseStock();
        Assert.Equal(Loc.T("Stock.RoundsNeeded"), sheet.Said.Last());
        vm.UseRounds = "5";
        vm.UseDate = "not a date";
        Assert.True(vm.UseDateBad);
        vm.UseStock();
        Assert.Equal(Loc.F("Stock.DateNotRead", EntryDates.Example(Loc.Culture)), sheet.Said.Last());
        Assert.Single(vm.Data!.Log);
    }

    [Fact]
    public void A_box_that_does_not_read_is_not_written_and_stays_marked()
    {
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        vm.NewPrimer();
        sheet.Type(vm, onHand: "100", price: "6.50", size: "100");
        var before = JsonSerializer.Serialize(vm.Data, SideStore.Json);
        byte[] fileBefore = File.ReadAllBytes(sheet.Store.PathOf(StockData.Name));
        vm.PriceText = "six fifty";
        Assert.True(vm.PriceBad);
        vm.SizeText = "-3";
        Assert.True(vm.SizeBad);
        vm.Commit();
        Assert.Equal(6.50m, vm.Data!.Items[0].PackPrice);
        Assert.Equal(100, vm.Data!.Items[0].PackSize);
        Assert.Equal("six fifty", vm.PriceText);
        Assert.True(vm.HasDraft);
        // no step and the file as it was: the data and the bytes on disk are unchanged, and one Undo takes back the
        // last good edit (the typed price and size), not a step this commit made
        Assert.Equal(before, JsonSerializer.Serialize(vm.Data, SideStore.Json));
        Assert.Equal(fileBefore, File.ReadAllBytes(sheet.Store.PathOf(StockData.Name)));
        vm.OnHandText = "12.5";                                 // primers are counted whole
        Assert.True(vm.OnHandBad);
        vm.Undo();
        Assert.Null(vm.Data!.Items[0].PackPrice);
        Assert.Null(vm.Data!.Items[0].PackSize);
    }

    [Fact]
    public void Deleting_a_component_unpicks_it_and_undo_brings_both_back()
    {
        var sheet = ExampleSheet(out var vm, out _);
        string powder = vm.Data!.Items[0].Id;
        vm.SelectId(powder);
        vm.DeleteItem();
        Assert.Equal(Loc.T("Stock.Deleted"), sheet.Said.Last());
        Assert.Equal("", vm.Data!.Loads[0].Powder);
        Assert.True(vm.ShowsCost);
        vm.Undo();
        Assert.Equal(powder, vm.Data!.Loads[0].Powder);
        Assert.Equal(3, vm.Data!.Items.Count);
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Fields_a_later_version_writes_are_kept()
    {
        var store = new SideStore(TestHome.NewFolder("stock-unknown"));
        var (f, _, _, _, _) = Example();
        var node = JsonNode.Parse(JsonSerializer.Serialize(f, SideStore.Json))!;
        node["future"] = "root";
        node["items"]![0]!["future"] = 1;
        node["brass"]![0]!["future"] = true;
        node["loads"]![0]!["future"] = new JsonArray(1, 2);
        node["log"] = new JsonArray(new JsonObject { ["id"] = "u1", ["date"] = "2026-11-01", ["rounds"] = 5, ["future"] = "log",
            ["taken"] = new JsonArray(new JsonObject { ["item"] = "x", ["amount"] = 5, ["future"] = "taken" }) });
        File.WriteAllText(store.PathOf(StockData.Name), node.ToJsonString());
        var book = StockData.Open(store);
        Assert.Equal(SideProblem.None, book.Problem);
        Assert.True(book.Change(d => d.Items[0].Name = "changed", out _));
        var back = JsonNode.Parse(File.ReadAllText(store.PathOf(StockData.Name)))!;
        Assert.Equal("root", (string?)back["future"]);
        Assert.Equal(1, (int?)back["items"]![0]!["future"]);
        Assert.True((bool?)back["brass"]![0]!["future"]);
        Assert.Equal(2, back["loads"]![0]!["future"]!.AsArray().Count);
        Assert.Equal("log", (string?)back["log"]![0]!["future"]);
        Assert.Equal("taken", (string?)back["log"]![0]!["taken"]![0]!["future"]);
        Assert.Equal("changed", (string?)back["items"]![0]!["name"]);
    }

    [Fact]
    public void Tidy_keeps_every_amount_in_range()
    {
        var f = new StockFile
        {
            Items =
            [
                new() { Id = "a", Kind = StockItem.Powder, OnHand = double.NaN, PackPrice = -5m, PackSize = -1, Low = double.PositiveInfinity },
                new() { Id = "a", Kind = StockItem.Primer, OnHand = 12.6, PackPrice = 1e12m, PackSize = 0 },
                new() { Id = "", Kind = StockItem.Bullet, OnHand = -4 },
                null!,
            ],
            Brass = [new() { Lot = "l", Firings = 0, PackSize = -2, Low = -1 }, new() { Lot = "l", Firings = 5 }, new() { Lot = "" }],
            Loads = [new() { Load = new LoadLink { Path = "/a" }, Powder = "gone" }, new() { Load = new LoadLink { Path = "" } }],
        };
        StockData.Tidy(f);
        Assert.Equal(3, f.Items.Count);
        Assert.Equal(3, f.Items.Select(i => i.Id).Distinct().Count());
        Assert.All(f.Items, i => Assert.False(string.IsNullOrEmpty(i.Id)));
        Assert.Equal(0, f.Items[0].OnHand);
        Assert.Equal(0m, f.Items[0].PackPrice);
        Assert.Null(f.Items[0].PackSize);
        Assert.Null(f.Items[0].Low);
        Assert.Equal(13, f.Items[1].OnHand);
        Assert.Equal(Money.Max, f.Items[1].PackPrice);
        Assert.Equal(0, f.Items[2].OnHand);
        var b = Assert.Single(f.Brass);
        Assert.InRange(b.Firings ?? 1, 1, StockData.MaxFirings);
        var l = Assert.Single(f.Loads);
        Assert.Equal("", l.Powder);
    }

    // ── fixes ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_powder_pack_next_to_nothing_in_the_file_is_no_pack_and_a_cost_never_throws()
    {
        // M1: a double under 1e-28 is decimal 0, and a pack of 1e-22 kg at 100,000,000 is past what a decimal holds
        var f = new StockFile
        {
            Items =
            [
                new() { Id = "a", Kind = StockItem.Powder, OnHand = 1, PackPrice = 50m, PackSize = 1e-30, Low = 1e-30 },
                new() { Id = "b", Kind = StockItem.Powder, OnHand = 1, PackPrice = 50m, PackSize = 1e-320, Low = 0 },
                new() { Id = "c", Kind = StockItem.Powder, OnHand = 1, PackPrice = 100_000_000m, PackSize = 1e-22 },
                new() { Id = "d", Kind = StockItem.Powder, OnHand = 1, PackPrice = 50m, PackSize = Gr(1), Low = Gr(1) },
            ],
        };
        var raw = f.Items.Select(i => new StockItem { Id = i.Id, Kind = i.Kind, PackPrice = i.PackPrice, PackSize = i.PackSize }).ToList();
        StockData.Tidy(f);
        Assert.Equal([null, null, null, Gr(1)], f.Items.Select(i => i.PackSize));
        Assert.Equal([0d, 0d, null, Gr(1)], f.Items.Select(i => i.Low));    // a set mark under a grain stays set, at nothing
        // straight from a file that was never tidied: no part throws, the pack is said to have no price
        foreach (var item in raw)
            foreach (double charge in new[] { Gr(43.5), 0.5, 1e-30, 1e-16, 0 })
            {
                var cost = StockData.PowderCost(item, charge);
                Assert.True(cost.Known || cost.Missing is CostMissing.NoPrice or CostMissing.NoCharge, $"{item.Id} {charge}");
            }
        Assert.Equal(CostMissing.NoCharge, StockData.PowderCost(f.Items[3], 1e-30).Missing);
        Assert.Null(StockData.Over(1m, 1e-30));
        Assert.Null(StockData.Over(Money.Max, 1e-22));
        Assert.Null(StockData.Hundred(decimal.MaxValue / 10));
        Assert.Equal(5m, StockData.Over(10m, 2));
    }

    [Fact]
    public void Typing_a_powder_pack_next_to_nothing_is_refused_and_the_sheet_never_throws()
    {
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        sheet.Load = SavedLoad(TestHome.NewFolder("stock-tiny"), Gr(43.5));
        vm.NewPowder();
        vm.PriceText = "50";
        vm.SizeText = "1e-30";
        Assert.True(vm.SizeBad);
        Assert.False(vm.Commit());
        Assert.Null(vm.Data!.Items[0].PackSize);
        Assert.Equal("1e-30", vm.SizeText);
        Assert.Null(sheet.Store.Read(StockData.Kind).Data.Items[0].PackSize);
        // under a grain (0.06 g) is refused, a grain or more reads; a low mark is nothing or a grain or more
        vm.SizeText = "0.00006";
        Assert.True(vm.SizeBad);
        vm.SizeText = "0.0001";
        Assert.False(vm.SizeBad);
        vm.LowText = "1e-30";
        Assert.True(vm.LowBad);
        vm.LowText = "0";
        Assert.False(vm.LowBad);
        Assert.True(vm.Commit());
        sheet.Cost();
        Assert.Equal(Loc.T("Stock.Part.Powder"), vm.CostRows[0].Part);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void Saving_another_box_never_rewrites_a_mass_with_the_figure_shown()
    {
        // S1: 0.45359237 kg shows as 0.454; editing the notes or the price leaves the stored masses as typed
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        vm.NewPowder();
        sheet.Type(vm, onHand: "0.45359237", price: "52.99", size: "0.45359237", low: "0.1234567");
        string id = vm.Data!.Items[0].Id;
        vm.SelectId(StockViewModel.CostId);
        vm.SelectId(id);
        Assert.Equal("0.454", vm.SizeText);
        vm.NotesText = "only the notes";
        Assert.True(vm.Commit());
        var item = vm.Data!.Items[0];
        Assert.Equal("only the notes", item.Notes);
        Assert.Equal(0.45359237, item.PackSize!.Value, 15);
        Assert.Equal(0.45359237, item.OnHand, 15);
        Assert.Equal(0.1234567, item.Low!.Value, 15);
        sheet.Type(vm, price: "53.99");
        Assert.Equal(0.45359237, vm.Data!.Items[0].PackSize!.Value, 15);
        Assert.Equal(53.99m, vm.Data!.Items[0].PackPrice);
        // a unit switch shows the boxes again; an edit after it still leaves the masses
        vm.SetUnits(UnitSet.Imperial);
        sheet.Type(vm, name: "renamed");
        Assert.Equal(0.45359237, vm.Data!.Items[0].OnHand, 15);
        // a box the user changes is written, and an emptied one clears
        sheet.Type(vm, size: "2", low: "");
        Assert.Equal(Lb(2), vm.Data!.Items[0].PackSize!.Value, 15);
        Assert.Null(vm.Data!.Items[0].Low);
        Assert.Equal(0.45359237, vm.Data!.Items[0].OnHand, 15);
    }

    [Fact]
    public void A_copied_load_gets_its_own_picks_and_the_original_keeps_its_own()
    {
        // S2: /a/308 has picks; /b/308 is a copy of it (same identity, another folder)
        var sheet = Sheet.Make(UnitSet.Imperial, out var vm);
        var a = SavedLoad(TestHome.NewFolder("stock-copy-a"), Gr(43.5), "308");
        string b = Path.Combine(TestHome.NewFolder("stock-copy-b"), "308.grtload");
        File.Copy(a.Path!, b);
        sheet.Load = a;
        vm.NewPowder();
        vm.NewPrimer();
        string powder = vm.Data!.Items[0].Id, primer = vm.Data!.Items[1].Id;
        var orig = Assert.Single(vm.Data!.Loads);
        Assert.Equal((powder, primer), (orig.Powder, orig.Primer));
        // the copy shows the original's picks until it picks its own
        sheet.Load = LoadSession.Open(b);
        sheet.Cost();
        Assert.Equal(primer, vm.PrimerPick!.Id);
        vm.PrimerPick = vm.PrimerChoices[0];
        Assert.Equal(2, vm.Data!.Loads.Count);
        var ofA = vm.Data!.Loads.Single(l => l.Load.Path == a.Path);
        var ofB = vm.Data!.Loads.Single(l => l.Load.Path == Path.GetFullPath(b));
        Assert.Equal((powder, primer), (ofA.Powder, ofA.Primer));
        Assert.Equal((powder, ""), (ofB.Powder, ofB.Primer));
        // a new component made on the copy is the copy's alone
        vm.NewBullet();
        string bullet = vm.Data!.Items.Single(i => i.Kind == StockItem.Bullet).Id;
        Assert.Equal(bullet, vm.Data!.Loads.Single(l => l.Load.Path == Path.GetFullPath(b)).Bullet);
        Assert.Equal("", vm.Data!.Loads.Single(l => l.Load.Path == a.Path).Bullet);
        // and the original still finds its own record and uses it
        sheet.Load = a;
        sheet.Cost();
        Assert.Equal(primer, vm.PrimerPick!.Id);
        Assert.Equal(StockViewModel.CostId, vm.SelectedId);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void NewItem_on_a_copy_does_not_take_the_originals_record()
    {
        // S2 in NewItem: the original picks only a powder; a bullet made on the copy goes to a record of the copy's own
        var sheet = Sheet.Make(UnitSet.Imperial, out var vm);
        var a = SavedLoad(TestHome.NewFolder("stock-new-a"), Gr(43.5), "308");
        string b = Path.Combine(TestHome.NewFolder("stock-new-b"), "308.grtload");
        File.Copy(a.Path!, b);
        sheet.Load = a;
        vm.NewPowder();
        sheet.Load = LoadSession.Open(b);
        vm.NewBullet();
        Assert.Equal(2, vm.Data!.Loads.Count);
        var ofA = vm.Data!.Loads.Single(l => l.Load.Path == a.Path);
        Assert.Equal("", ofA.Bullet);
        Assert.Equal(ofA.Powder, vm.Data!.Loads.Single(l => l.Load.Path == Path.GetFullPath(b)).Powder);
    }

    [Fact]
    public void A_moved_load_is_pointed_at_where_it_is_now_keeping_its_links_unknown_fields()
    {
        // S2 and N7: nothing at the old path any more, so the record follows the load; the link's own unknown fields stay
        var id = new LoadIdentity("6.5 Test", "B", "P", "load");
        string gone = Path.Combine(TestHome.NewFolder("stock-moved"), "old", "load.grtload");
        var store = new SideStore(TestHome.NewFolder("stock-moved-store"));
        var node = JsonNode.Parse(JsonSerializer.Serialize(new StockFile
        {
            Items = [new() { Id = "p1", Kind = StockItem.Powder }, new() { Id = "r1", Kind = StockItem.Primer }],
            Loads = [new() { Load = LoadLinks.Of(gone, id), Powder = "p1" }],
        }, SideStore.Json))!;
        node["loads"]![0]!["load"]!["future"] = "inner";
        File.WriteAllText(store.PathOf(StockData.Name), node.ToJsonString());
        var book = StockData.Open(store);
        var moved = LoadLinks.Of(Path.Combine(TestHome.NewFolder("stock-moved-new"), "load.grtload"), id);
        Assert.True(book.Change(f => StockData.Pick(f, moved, StockPart.Primer, "r1"), out _));
        var l = Assert.Single(book.Data.Loads);
        Assert.Equal((moved.Path, "p1", "r1"), (l.Load.Path, l.Powder, l.Primer));
        var back = JsonNode.Parse(File.ReadAllText(store.PathOf(StockData.Name)))!;
        Assert.Equal("inner", (string?)back["loads"]![0]!["load"]!["future"]);
        // picked again at the same path: still kept
        Assert.True(book.Change(f => StockData.Pick(f, moved, StockPart.Primer, ""), out _));
        back = JsonNode.Parse(File.ReadAllText(store.PathOf(StockData.Name)))!;
        Assert.Equal("inner", (string?)back["loads"]![0]!["load"]!["future"]);
    }

    [Fact]
    public void Use_stock_says_the_powder_was_not_taken_off_when_the_load_has_no_charge()
    {
        // S3: powder and primers picked, the load has no charge
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        sheet.Load = SavedLoad(TestHome.NewFolder("stock-nocharge"), 0);
        vm.NewPowder();
        sheet.Type(vm, onHand: "1");
        vm.NewPrimer();
        sheet.Type(vm, onHand: "100");
        sheet.Cost();
        string notPicked = Loc.F("Stock.NotCounted", Loc.T("Stock.Part.Bullet") + Loc.T("Stock.ListAnd") + Loc.T("Stock.Part.Brass"));
        Assert.Equal(notPicked + " " + Loc.T("Stock.NotCountedNoCharge"), vm.RoundsNote);
        Assert.DoesNotContain(Loc.T("Stock.Part.Powder"), vm.RoundsNote.Replace(Loc.T("Stock.NotCountedNoCharge"), ""));
        vm.UseRounds = "20";
        vm.UseStock();
        Assert.Equal(1, vm.Data!.Items[0].OnHand);
        Assert.Equal(80, vm.Data!.Items[1].OnHand);
        Assert.EndsWith(" " + Loc.T("Stock.UsedNoCharge"), sheet.Said.Last());
        Assert.StartsWith(Loc.F("Stock.Used", "20", EntryDates.Show("2026-12-05", Loc.Culture)), sheet.Said.Last());
        // only the powder picked: nothing is taken, and it says why
        vm.PrimerPick = vm.PrimerChoices[0];
        vm.UseRounds = "5";
        vm.UseStock();
        Assert.Equal(Loc.T("Stock.UsedNoCharge"), sheet.Said.Last());
        Assert.Single(vm.Data!.Log);
        // the core says it too
        var e = Example();
        var result = StockData.Use(e.F, e.Load, 0, 5, "2026-12-05", "a");
        Assert.True(result.PowderNoCharge);
        Assert.DoesNotContain(StockPart.Powder, result.Taken);
        Assert.True(StockData.RoundsOf(e.F, e.Load, 0, null).PowderNoCharge);
        Assert.False(StockData.RoundsOf(e.F, e.Load, Gr(43.5), null).PowderNoCharge);
    }

    [Fact]
    public void The_per_100_column_that_does_not_add_up_to_its_total_is_said()
    {
        // N8: two parts of 0.001234 show $0.00 a round (total $0.00, which adds up) but $0.12 + $0.12 per 100 against $0.25
        var sheet = Sheet.Make(UnitSet.Metric, out var vm);
        sheet.Load = SavedLoad(TestHome.NewFolder("stock-per100"), UnitCatalog.Gram.ToBase(2));
        vm.NewPrimer();
        sheet.Type(vm, price: "1.234", size: "1000");
        vm.NewBullet();
        sheet.Type(vm, price: "1.234", size: "1000");
        sheet.Cost();
        Assert.Equal(["", "$0.00", "$0.00", ""], vm.CostRows.Select(r => r.PerRound));
        Assert.Equal(["", "$0.12", "$0.12", ""], vm.CostRows.Select(r => r.Per100));
        Assert.Equal("$0.00", vm.TotalText);
        Assert.Equal("$0.25", vm.Total100Text);
        Assert.Contains(Loc.T("Stock.RoundedNote"), vm.CostNote);
    }

    [Fact]
    public void Rounds_left_from_a_charge_next_to_nothing_is_held_at_the_most_kept()
    {
        // N9: 10,000 kg over 1e-16 kg is 1e20, past a long
        Assert.Equal(StockData.MaxCount, StockData.ChargesIn(StockData.MaxKg, 1e-16));
        Assert.Equal(StockData.MaxCount, StockData.ChargesIn(1, 1e-15));
        Assert.Null(StockData.ChargesIn(1, 1e-30));     // no charge as a decimal: as the cost and Use stock read it
    }

    [Fact]
    public void Close_keeps_the_sheet_open_while_a_box_does_not_read()
    {
        // N3: a count typed as "12o" stays in its box and the sheet stays open; once it reads, Close writes it and closes
        var sheet = ExampleSheet(out var vm, out _);
        vm.SelectId(vm.Data!.Items[1].Id);
        vm.OnHandText = "12o";
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal("12o", vm.OnHandText);
        vm.OnHandText = "120";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(120, vm.Data!.Items[1].OnHand);
        // the firings box on the cost too
        vm.Open(UnitSet.Imperial);
        vm.CostFiringsText = "0";
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.CostFiringsText = "4";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Equal(4, vm.Data!.Brass.Single().Firings);
        // a lot's box
        vm.Open(UnitSet.Imperial);
        vm.SelectId(StockViewModel.LotId("lot1"));
        vm.LotSizeText = "-1";
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.LotSizeText = "100";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Empty(sheet.Problems);
    }

    [Fact]
    public void A_failed_write_keeps_the_box_on_leaving_it_and_Close_then_closes()
    {
        // Close once kept the sheet open, which trapped it and the quit while the write kept failing
        if (OperatingSystem.IsWindows()) return;   // folder permissions as below are Unix's
        var sheet = ExampleSheet(out var vm, out _);
        vm.SelectId(vm.Data!.Items[1].Id);
        double before = vm.Data!.Items[1].OnHand;
        // the file cannot be written: the folder is read-only
        string folder = sheet.Store.Folder;
        var mode = File.GetUnixFileMode(folder);
        try
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            vm.OnHandText = "500";
            Assert.False(vm.Commit());   // leaving the box: refused, said, and what was typed stays
            Assert.Equal("500", vm.OnHandText);
            Assert.Contains(Loc.T("Stock.NotWritten"), sheet.Problems);
            vm.Close();   // the write is refused again: the sheet closes, the edit dropped
            Assert.False(vm.IsOpen);
        }
        finally { File.SetUnixFileMode(folder, mode); }
        Assert.Equal(before, vm.Data!.Items[1].OnHand);
    }

    // ── the shell and the languages ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_search_box_opens_stock_and_closing_writes_the_draft()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-stock"));
        shell.Stock.Store = () => store;
        shell.Brass.Store = () => store;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Stock.NewPowderAction");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Stock.NewPowderAction"));
        item.Run();
        Assert.True(shell.Stock.IsOpen);
        Assert.True(shell.Stock.ShowsItem);
        shell.Stock.Name = "typed, not left";
        Assert.True(shell.Stock.HasDraft);
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Stock.IsOpen);
        Assert.Equal("typed, not left", shell.Stock.Data!.Items[0].Name);   // closing writes the draft
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Stock.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Stock.Title"));
    }

    [Fact]
    public void Every_made_up_key_is_in_every_language()
    {
        var keys = new List<string> { "Store.Kind." + StockData.Name };
        keys.AddRange(Enum.GetNames<StockPart>().Select(p => "Stock.Part." + p));
        keys.AddRange(Enum.GetNames<CostMissing>().Where(m => m != nameof(CostMissing.None)).Select(m => "Stock.Missing." + m));
        keys.AddRange(StockItem.Kinds.SelectMany(k => new[] { "Stock.Kind." + k, "Stock.NewName." + k }));
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var k in keys) Assert.True(texts.TryGetValue(k, out var t) && t.Trim().Length > 0, $"{code}: {k}");
        }
    }
}
