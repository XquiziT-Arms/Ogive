using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Lots;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder and primer lots. The lots file (tidy, tags, delete), each lot's offset against the
/// model and the new-lot check to the last digit of GMP's own Chrono vs Sim and Powder Calibration, the load never
/// written or changed by a lot, the Lots sheet (boxes, tags, check, keep, undo, Powder Calibration on a copy), the lot
/// history chart and the shell.</summary>
public sealed class Round34LotsTests
{
    static readonly DateOnly Day = new(2026, 12, 6);
    const double Gr = 0.00006479891;
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A copy of GMP's first example load with a measured sheet of four strings (charges just under the load's
    /// own, three shots each); not saved, so the file on disk is GMP's.</summary>
    static (LoadSession Session, string Path, long Sheet) LoadWithStrings(string folderName, int[]? only = null)
    {
        string path = Path.Combine(TestHome.NewFolder(folderName), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        var s = LoadSession.Open(path);
        double kg = s.GetBase(Fields.Charge);
        long id = Measurements.NewSheet(s.Doc, "Ladder ünï");
        for (int c = 0; c < 4; c++)
        {
            if (only != null && !only.Contains(c)) continue;
            int at = Measurements.AddCharge(s.Doc, id);
            Assert.True(Measurements.SetChargeMass(s.Doc, id, at, kg * (0.94 + 0.02 * c)));
            Assert.True(Measurements.AddShots(s.Doc, id, at, [(790 + 12 * c, null), (796 + 12 * c, null), (801 + 12 * c, null)]));
        }
        return (s, path, id);
    }

    static LotsViewModel Sheet(SideStore store, LoadSession? session, List<string>? said = null) => new()
    {
        Store = () => store,
        Today = () => Day,
        CurrentLoad = () => session,
        Say = t => said?.Add(t),
        SayProblem = (t, _) => said?.Add(t),
    };

    static string Xml(LoadSession s) => s.Doc.Snapshot().ToString(SaveOptions.DisableFormatting);

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Tidy_leaves_no_nulls_unique_ids_known_kinds_and_amounts_in_range()
    {
        var f = new LotsFile
        {
            Lots =
            [
                new Lot { Id = "a", Kind = "jug", Product = null!, Amount = double.NaN, Checks = [null!, new LotCheck { Id = "x", OffsetMs = 5e9, DevPercent = double.PositiveInfinity, Shots = -3 }, new LotCheck { Id = "x", OffsetMs = -12.5 }] },
                new Lot { Id = "a", Kind = Lot.Primer, Amount = 12.6 },
                new Lot { Id = "", Kind = Lot.Primer, Amount = 1e12 },
                null!,
            ],
            Loads = [null!],
        };
        LotsData.Tidy(f);
        Assert.Equal(3, f.Lots.Count);
        Assert.Equal(3, f.Lots.Select(l => l.Id).Distinct().Count());
        Assert.All(f.Lots, l => Assert.False(string.IsNullOrWhiteSpace(l.Id)));
        Assert.Equal(Lot.Powder, f.Lots[0].Kind);
        Assert.Equal("", f.Lots[0].Product);
        Assert.Equal(0, f.Lots[0].Amount);
        Assert.Equal(13, f.Lots[1].Amount);   // a count of primers is whole
        Assert.Equal(LotsData.MaxCount, f.Lots[2].Amount);
        var checks = f.Lots[0].Checks;
        Assert.Equal(2, checks.Count);
        Assert.NotEqual(checks[0].Id, checks[1].Id);
        Assert.Null(checks[0].OffsetMs);
        Assert.Null(checks[0].DevPercent);
        Assert.Equal(0, checks[0].Shots);
        Assert.Equal(-12.5, checks[1].OffsetMs);
        Assert.Empty(f.Loads);
    }

    [Fact]
    public void A_string_names_only_lots_of_its_kind_and_one_record_a_string_and_a_load()
    {
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("6.5 Test", "B", "P", "a"));
        var f = new LotsFile
        {
            Lots = [new Lot { Id = "pw", Kind = Lot.Powder }, new Lot { Id = "pr", Kind = Lot.Primer }],
            Loads =
            [
                new LoadLots { Load = link, Strings = [new StringLot { Sheet = "S", Charge = 0, MassKg = 40 * Gr, Powder = "pr", Primer = "pw" }] },
                new LoadLots { Load = link, Strings =
                [
                    new StringLot { Sheet = "S", Charge = 1, MassKg = 40 * Gr, Powder = "pw", Primer = "gone" },
                    new StringLot { Sheet = "S", Charge = 1, MassKg = 40 * Gr, Powder = "pw", Primer = "pr" },
                    new StringLot { Sheet = "S", Charge = -1, MassKg = 40 * Gr, Powder = "pw" },
                    new StringLot { Sheet = "S", Charge = 2, MassKg = 1e9, Powder = "pw" },
                ] },
            ],
        };
        LotsData.Tidy(f);
        var l = Assert.Single(f.Loads);   // one record a path (the last), the first's strings named the wrong kinds
        var s = Assert.Single(l.Strings);
        Assert.Equal((1, "pw", "pr"), (s.Charge, s.Powder, s.Primer));
    }

    [Fact]
    public void Tags_find_a_moved_load_and_deleting_a_lot_clears_its_strings()
    {
        var f = new LotsFile { Lots = [new Lot { Id = "pw", Kind = Lot.Powder }, new Lot { Id = "pw2", Kind = Lot.Powder }, new Lot { Id = "pr", Kind = Lot.Primer }] };
        var id = new LoadIdentity("6.5 Test", "B", "P", "a");
        var link = LoadLinks.Of("/loads/a.grtload", id);
        LotsData.Tag(f, link, "S", 0, 0, 40 * Gr, Lot.Powder, "pw", _ => false);
        LotsData.Tag(f, link, "S", 0, 0, 40 * Gr, Lot.Primer, "pr", _ => false);
        LotsData.Tag(f, link, "S", 0, 1, 40.3 * Gr, Lot.Powder, "pw2", _ => false);
        Assert.Equal("pw", LotsData.LotOf(f, link, "S", 0, 0, 40 * Gr, Lot.Powder));
        Assert.Equal("pr", LotsData.LotOf(f, link, "S", 0, 0, 40 * Gr, Lot.Primer));
        Assert.Equal("", LotsData.LotOf(f, link, "S", 0, 1, 40.3 * Gr, Lot.Primer));
        Assert.Equal("", LotsData.LotOf(f, link, "S", 1, 0, 40 * Gr, Lot.Powder));   // the second sheet of that title is another string
        // moved: found by its identity, and the record follows it
        var moved = LoadLinks.Of("/elsewhere/a.grtload", id);
        Assert.Equal("pw", LotsData.LotOf(f, moved, "S", 0, 0, 40 * Gr, Lot.Powder));
        LotsData.Tag(f, moved, "S", 0, 0, 40 * Gr, Lot.Powder, "pw2", _ => false);
        Assert.Equal("/elsewhere/a.grtload", Assert.Single(f.Loads).Load.Path);
        // a copy still at the old path: the new path gets its own record, the old one keeps its lots
        var copy = LoadLinks.Of("/third/a.grtload", id);
        LotsData.Tag(f, copy, "S", 0, 0, 40 * Gr, Lot.Powder, "pw", _ => true);
        Assert.Equal(2, f.Loads.Count);
        Assert.Equal("pw2", LotsData.LotOf(f, moved, "S", 0, 0, 40 * Gr, Lot.Powder));
        Assert.Equal("pw", LotsData.LotOf(f, copy, "S", 0, 0, 40 * Gr, Lot.Powder));
        // "" takes a tag away; a string left with no lot goes
        LotsData.Tag(f, moved, "S", 0, 1, 40.3 * Gr, Lot.Powder, "", _ => false);
        Assert.Single(f.Loads.Single(l => l.Load.Path == "/elsewhere/a.grtload").Strings);
        LotsData.Delete(f, "pr");
        LotsData.Delete(f, "pw2");
        Assert.Equal(["pw"], f.Lots.Select(l => l.Id));
        Assert.Equal("/third/a.grtload", Assert.Single(f.Loads).Load.Path);
        Assert.DoesNotContain(f.Loads.SelectMany(l => l.Strings), s => s.Primer == "pr" || s.Powder == "pw2");
    }

    [Fact]
    public void History_is_by_date_and_titles_join_product_and_number()
    {
        var lot = new Lot
        {
            Product = " H4350 ", Number = "24-0815",
            Checks = [new LotCheck { Id = "c", Date = "2026-09-01" }, new LotCheck { Id = "a", Date = "2026-03-01" }, new LotCheck { Id = "z", Date = "not a date" }, new LotCheck { Id = "b", Date = "2026-03-01" }],
        };
        Assert.Equal(["a", "b", "c", "z"], LotsData.History(lot).Select(c => c.Id));
        Assert.Equal("H4350 · 24-0815", LotsData.Title(lot, "?"));
        Assert.Equal("?", LotsData.Title(new Lot(), "?"));
        Assert.True(LotsData.SameProduct(lot, new Lot { Product = "h4350" }));
        Assert.False(LotsData.SameProduct(lot, new Lot { Product = "h4350", Kind = Lot.Primer }));
    }

    // ── GMP's numbers ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_offset_is_GMPs_Chrono_vs_Sim_to_the_last_digit()
    {
        var (s, _, id) = LoadWithStrings("lots-offset");
        using var _s = s;
        var strings = MeasuredSpread.Strings(s.Doc);
        Assert.Equal(4, strings.Count);
        var mine = strings.Take(2).ToList();
        var sheet = Measurements.Sheets(s.Doc).Single(x => x.Id == id);
        var gmp = ChronoVsSim.Compute(s.Doc.Snapshot(), s.Settings, [sheet.Charges[0], sheet.Charges[1]], TestContext.Current.CancellationToken);
        var r = LotOffsets.Offset(s.Doc, s.Settings, mine, Ct);
        Assert.NotNull(gmp.MeanOffsetMs);
        Assert.Equal(gmp.MeanOffsetMs, r.OffsetMs);
        Assert.Equal(gmp.Matched, r.Ran);
        Assert.Equal((2, 6), (r.Strings, r.Shots));
        // no strings: no offset, and the engine is not asked
        Assert.Null(LotOffsets.Offset(s.Doc, s.Settings, [], Ct).OffsetMs);
    }

    [Fact]
    public void The_check_is_GMPs_Powder_Calibration_on_the_lots_strings_alone_to_the_last_digit()
    {
        var (s, _, _) = LoadWithStrings("lots-calib");
        using var _s = s;
        var mine = MeasuredSpread.Strings(s.Doc).Where(x => x.Charge is 1 or 3).ToList();
        string before = Xml(s);
        var r = LotOffsets.Check(s.Doc, s.Settings, mine, null, Ct);
        Assert.Equal(before, Xml(s));   // worked on a copy
        // GMP straight, on a load that only ever had those two strings
        var (alone, _, _) = LoadWithStrings("lots-calib-alone", [1, 3]);
        using var _a = alone;
        var load = alone.Doc.Snapshot();
        var gmp = PowderCalibration.Compute(PowderModel.From(load), [PowderCalibration.Of(alone.Path!, load)], alone.Settings with { Model = InteriorModel.Grt }, Ct);
        Assert.NotNull(gmp.Vmax);
        Assert.Equal(gmp.Vmax!.Average, r.VmaxDev);
        Assert.Equal(LotOffsets.Offset(s.Doc, s.Settings, mine, Ct).OffsetMs, r.OffsetMs);
        // the copy holds the two strings and nothing else
        var filtered = LotOffsets.Filtered(s.Doc, mine);
        var kept = Assert.Single(Measurements.Sheets(filtered));
        Assert.Equal(2, kept.Charges.Count);
        Assert.Equal(MeasuredSpread.Strings(alone.Doc).Select(x => x.MassKg), MeasuredSpread.Strings(filtered).Select(x => x.MassKg));
    }

    [Fact]
    public void A_lot_with_no_usable_string_has_no_deviation_and_does_not_throw()
    {
        var (s, _, id) = LoadWithStrings("lots-none", [0]);
        using var _s = s;
        int c = Measurements.AddCharge(s.Doc, id);   // a charge with no mass and no shot
        var strings = MeasuredSpread.Strings(s.Doc);
        var fake = new MeasuredString(99, "gone", 7, "x", 0.002, strings[0].Spread);
        var r = LotOffsets.Check(s.Doc, s.Settings, [fake], null, Ct);
        Assert.Null(r.OffsetMs);
        Assert.Null(r.VmaxDev);
        Assert.True(c >= 1);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sheet_tags_strings_runs_the_check_keeps_it_and_never_writes_the_load()
    {
        var (s, path, _) = LoadWithStrings("lots-sheet");
        using var _s = s;
        byte[] bytes = File.ReadAllBytes(path);
        var stamp = File.GetLastWriteTimeUtc(path);
        string xml = Xml(s);
        var store = new SideStore(TestHome.NewFolder("lots-sheet-store"));
        var said = new List<string>();
        var vm = Sheet(store, s, said);
        vm.Open(UnitSet.Metric);
        Assert.True(vm.NoLots);
        vm.NewPowderLot();
        string a = vm.SelectedId;
        Assert.Equal(s.Text("propellant", "pname").Trim(), vm.Product);   // a new powder lot starts as the load's powder
        vm.Number = "A-1";
        Assert.True(vm.Commit());
        vm.NewPowderLot();
        string b = vm.SelectedId;
        vm.Number = "B-2";
        vm.NewPrimerLot();
        string p = vm.SelectedId;
        Assert.True(vm.IsPrimer);
        Assert.Equal(4, vm.Strings.Count);
        // strings 0 and 1 with lot A, 2 and 3 with lot B, all with the primer lot
        for (int i = 0; i < 4; i++)
        {
            vm.Tag(i, Lot.Powder, i < 2 ? a : b);
            vm.Tag(i, Lot.Primer, p);
        }
        vm.SelectCommand.Execute(vm.Lots.Single(r => r.Id == a));
        Assert.Equal([true, true, false, false], vm.Strings.Select(r => r.Mine));
        Assert.True(vm.CanCheck);
        var link = LoadLinks.For(s)!;
        var strings = MeasuredSpread.Strings(s.Doc);
        var offsetA = LotOffsets.Offset(s.Doc, s.Settings, strings.Take(2).ToList(), Ct).OffsetMs!.Value;
        var offsetB = LotOffsets.Offset(s.Doc, s.Settings, strings.Skip(2).ToList(), Ct).OffsetMs!.Value;
        Assert.Contains(offsetA.ToString("+#,0.0;−#,0.0;0.0", Loc.Culture), vm.OffsetText);
        // the check against lot B: the difference of the two offsets
        vm.AgainstPick = vm.AgainstChoices.Single(c => c.Id == b);
        vm.RunCheck();
        Assert.True(vm.HasResult);
        Assert.Contains((offsetA - offsetB).ToString("+#,0.0;−#,0.0;0.0", Loc.Culture), vm.ResultDetail);
        Assert.True(vm.CanKeep);
        vm.KeepCheck();
        Assert.True(vm.ResultKept);
        Assert.False(vm.CanKeep);
        var check = Assert.Single(LotsData.Find(vm.Data!, a)!.Checks);
        Assert.Equal("2026-12-06", check.Date);
        Assert.Equal(offsetA, check.OffsetMs);
        Assert.Equal(offsetA - offsetB, check.DiffMs!.Value, 12);
        Assert.Equal(b, check.Against);
        Assert.Equal((2, 6), (check.Strings, check.Shots));
        Assert.True(vm.HasHistory);
        Assert.Single(vm.Checks);
        // read back from disk: the tags and the check
        var back = store.Read(LotsData.Kind).Data;
        Assert.Equal(a, LotsData.LotOf(back, link, strings[1], Lot.Powder));
        Assert.Equal(p, LotsData.LotOf(back, link, strings[3], Lot.Primer));
        Assert.Single(LotsData.Find(back, a)!.Checks);
        // undo takes the kept check off, redo puts it back
        vm.Undo();
        Assert.Empty(LotsData.Find(vm.Data!, a)!.Checks);
        vm.Redo();
        Assert.Single(LotsData.Find(vm.Data!, a)!.Checks);
        vm.DeleteCheck(vm.Checks[0]);
        Assert.Empty(LotsData.Find(vm.Data!, a)!.Checks);
        // nothing of it touched the load
        Assert.Equal(xml, Xml(s));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void A_lot_is_compared_only_with_a_check_kept_on_the_same_load_and_Keep_stays_off_without_one()
    {
        // A model offset belongs to its load, so the other lot's check kept on another load is never used
        var (s, _, _) = LoadWithStrings("lots-same-load");
        using var _s = s;
        var store = new SideStore(TestHome.NewFolder("lots-same-load-store"));
        var vm = Sheet(store, s);
        vm.Open(UnitSet.Metric);
        vm.NewPowderLot();
        string a = vm.SelectedId;
        vm.Number = "A-1";
        vm.NewPowderLot();
        string b = vm.SelectedId;
        vm.Number = "B-2";
        Assert.True(vm.Commit());
        for (int i = 0; i < 4; i++) vm.Tag(i, Lot.Powder, a);   // lot B has no strings in this load
        var link = LoadLinks.For(s)!;
        var lotB = LotsData.Find(vm.Data!, b)!;
        lotB.Checks.Add(new LotCheck { Id = "elsewhere", Date = "2026-11-01", Load = "another load", Strings = 2, Shots = 6, OffsetMs = 12.5 });
        vm.SelectCommand.Execute(vm.Lots.Single(r => r.Id == a));
        vm.AgainstPick = vm.AgainstChoices.Single(c => c.Id == b);
        vm.RunCheck();
        Assert.True(vm.HasResult);
        string title = vm.AgainstChoices.Single(c => c.Id == b).Title;
        Assert.Contains(Loc.F("Lots.OtherNoReading", title), vm.ResultDetail);
        Assert.DoesNotContain(Loc.F("Lots.OtherKept", EntryDates.Show("2026-11-01", Loc.Culture)), vm.ResultDetail);
        Assert.False(vm.CanKeep);   // nothing to keep a difference against
        vm.KeepCheck();
        Assert.Empty(LotsData.Find(vm.Data!, a)!.Checks);
        // a check of lot B kept on this same load (its file name, any case) is used, with its date
        lotB.Checks.Add(new LotCheck { Id = "here", Date = "2026-11-20", Load = " " + link.FileName.ToUpperInvariant() + " ", Strings = 2, Shots = 6, OffsetMs = 3.25 });
        Assert.True(LotsData.SameLoad(lotB.Checks[^1], link));
        Assert.False(LotsData.SameLoad(lotB.Checks[0], link));
        vm.RunCheck();
        Assert.Contains(Loc.F("Lots.OtherKept", EntryDates.Show("2026-11-20", Loc.Culture)), vm.ResultDetail);
        Assert.DoesNotContain(Loc.F("Lots.OtherNoReading", title), vm.ResultDetail);
        var offsetA = LotOffsets.Offset(s.Doc, s.Settings, MeasuredSpread.Strings(s.Doc), Ct).OffsetMs!.Value;
        Assert.Contains((offsetA - 3.25).ToString("+#,0.0;−#,0.0;0.0", Loc.Culture), vm.ResultDetail);
        Assert.True(vm.CanKeep);
        vm.Close();
    }

    [Fact]
    public void Powder_Calibration_opens_on_a_copy_with_only_the_lots_strings()
    {
        var (s, path, _) = LoadWithStrings("lots-calib-sheet");
        using var _s = s;
        byte[] bytes = File.ReadAllBytes(path);
        string xml = Xml(s);
        var store = new SideStore(TestHome.NewFolder("lots-calib-store"));
        var vm = Sheet(store, s);
        (string Name, LoadSession Copy)? opened = null;
        vm.OpenCalibration = (n, c) => opened = (n, c);
        vm.Open(UnitSet.Metric);
        vm.NewPowderLot();
        vm.Number = "N-7";
        vm.Tag(0, Lot.Powder, vm.SelectedId);
        vm.Tag(2, Lot.Powder, vm.SelectedId);
        vm.ShowInCalibration();
        Assert.False(vm.IsOpen);
        var (name, copy) = opened!.Value;
        Assert.Contains("N-7", name);
        Assert.Equal(2, MeasuredSpread.Strings(copy.Doc).Count);
        Assert.Equal(MeasuredSpread.Strings(s.Doc).Where(x => x.Charge is 0 or 2).Select(x => x.MassKg), MeasuredSpread.Strings(copy.Doc).Select(x => x.MassKg));
        Assert.Equal(xml, Xml(s));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        copy.Dispose();
    }

    [Fact]
    public void Boxes_read_dates_and_amounts_in_the_users_units_and_keep_a_bad_one_marked()
    {
        var store = new SideStore(TestHome.NewFolder("lots-boxes"));
        var vm = Sheet(store, null);
        vm.Open(UnitSet.Imperial);
        Assert.Equal(Loc.T("Lots.NoOpenLoad"), vm.OpenLoadText);
        vm.NewPowderLot();
        Assert.Equal("", vm.Product);
        Assert.Equal(EntryDates.Show("2026-12-06", Loc.Culture), vm.BoughtText);
        vm.AmountText = "8";
        vm.OpenedText = "not a date";
        Assert.True(vm.OpenedBad);
        Assert.False(vm.Commit());
        Assert.True(vm.OpenedBad);
        Assert.Equal("not a date", vm.OpenedText);
        vm.OpenedText = "";
        Assert.True(vm.Commit());
        var lot = vm.Data!.Lots.Single();
        Assert.Equal(8 * 0.45359237, lot.Amount, 9);   // 8 lb, kept in kilograms
        vm.NewPrimerLot();
        vm.AmountText = "1000.5";
        Assert.True(vm.AmountBad);   // primers are counted whole
        vm.AmountText = "1000";
        Assert.True(vm.Commit());
        Assert.Equal(1000, vm.Data!.Lots[1].Amount);
        vm.DeleteLot();
        Assert.Single(vm.Data!.Lots);
        vm.Undo();
        Assert.Equal(2, vm.Data!.Lots.Count);
    }

    [Fact]
    public void An_unsaved_load_cannot_be_tagged_and_says_why()
    {
        using var s = LoadSession.New();
        var store = new SideStore(TestHome.NewFolder("lots-unsaved"));
        var vm = Sheet(store, s);
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Lots.OpenLoadNotSaved"), vm.OpenLoadText);
        Assert.DoesNotContain(vm.Strings, r => r.CanPick);
        vm.NewPowderLot();
        Assert.False(vm.CanCheck);
    }

    [Fact]
    public void The_stock_item_list_is_of_the_lots_kind()
    {
        var store = new SideStore(TestHome.NewFolder("lots-stock"));
        var vm = Sheet(store, null);
        vm.StockItems = () =>
        [
            new StockItem { Id = "p1", Kind = StockItem.Powder, Name = "H4350", OnHand = 1.5 },
            new StockItem { Id = "r1", Kind = StockItem.Primer, Name = "LR", OnHand = 900 },
        ];
        vm.Open(UnitSet.Metric);
        vm.NewPowderLot();
        Assert.Equal(["", "p1"], vm.StockChoices.Select(c => c.Id));
        vm.StockPick = vm.StockChoices[1];
        Assert.Equal("p1", vm.Data!.Lots[0].Stock);
        Assert.Contains("1.5", vm.StockText);
        vm.NewPrimerLot();
        Assert.Equal(["", "r1"], vm.StockChoices.Select(c => c.Id));
    }

    // ── the chart ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_history_chart_always_takes_in_the_model_line()
    {
        var m = new LotHistoryModel([new LotSeries("A", [(new DateTime(2026, 3, 1), 6.0), (new DateTime(2026, 8, 1), 9.5)], true)]);
        var (y0, y1, step) = LotHistoryGeometry.Values(m);
        Assert.True(y0 <= 0 && y1 >= 9.5 && step > 0);
        var (d0, d1) = LotHistoryGeometry.Days(m);
        Assert.True(d0 < new DateTime(2026, 3, 1) && d1 > new DateTime(2026, 8, 1));
        Assert.True(LotHistoryModel.Empty.IsEmpty);
        var one = new LotHistoryModel([new LotSeries("B", [(new DateTime(2026, 3, 1), -4.0)], false)]);
        var (o0, o1, _) = LotHistoryGeometry.Values(one);
        Assert.True(o0 <= -4 && o1 >= 0);
        Assert.True(LotHistoryGeometry.Days(one).D1 > LotHistoryGeometry.Days(one).D0);
    }

    // ── the shell and the languages ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_search_box_opens_lots_and_escape_closes_writing_the_draft()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-lots"));
        shell.Lots.Store = () => store;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Lots.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Lots.Title")).Run();
        Assert.True(shell.Lots.IsOpen);
        Assert.True(shell.AnyOverlay);
        shell.Lots.NewPrimerLot();
        shell.Lots.Number = "typed, not left";
        Assert.True(shell.Lots.HasDraft);
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Lots.IsOpen);
        Assert.Equal("typed, not left", shell.Lots.Data!.Lots[0].Number);
    }

    [Fact]
    public void Every_lots_key_is_in_every_language_and_says_model_estimate_where_it_shows_a_number()
    {
        var en = Loc.Texts("en");
        var mine = en.Keys.Where(k => k.StartsWith("Lots.", StringComparison.Ordinal)).Append("Store.Kind." + LotsData.Name).ToList();
        Assert.True(mine.Count > 80);
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var words = Loc.Texts(code);
            foreach (var k in mine)
            {
                Assert.True(words.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{code}: {k}");
                Assert.DoesNotContain("GRT", v, StringComparison.Ordinal);
            }
        }
        foreach (var k in new[] { "Lots.OffsetLine", "Lots.ResultOffset", "Lots.Difference", "Lots.ChartModel" })
            Assert.Contains("model estimate", en[k], StringComparison.OrdinalIgnoreCase);
        foreach (var bad in new[] { "safe", "best", "recommended", "optimal" })
            Assert.DoesNotContain(mine, k => en[k].Contains(bad, StringComparison.OrdinalIgnoreCase));
    }
}
