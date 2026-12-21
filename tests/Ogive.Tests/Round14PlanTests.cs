using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Import;
using Ogive.Features.Plan;
using TestSupport;
using Xunit;

namespace Ogive.Tests;

/// <summary>The printable range test plan. The randomised order is fixed by its seed alone, every charge
/// gets exactly its shots, the PDF pages on A4 and Letter without ever shrinking, the plan sheet keeps its plans in the
/// side file with undo, and an import is filed under the plan's charges in plan order only when the user ticks it.</summary>
public sealed class Round14PlanTests
{
    static readonly DateOnly Day = new(2026, 12, 5);
    const double Gr = 0.00006479891;

    static RangePlan Plan(int charges, int shots, string order = RangePlan.Randomised, int seed = 4242) => new()
    {
        Id = RangePlans.NewId(), Name = "Plan", Created = "2026-12-05", Source = RangePlan.Typed, Shots = shots, Order = order, Seed = seed,
        Charges = Enumerable.Range(0, charges).Select(i => new PlanCharge { MassKg = (40 + 0.3 * i) * Gr }).ToList(),
    };

    static string SaveLoad(string folder, string name)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    // ── the order ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_same_seed_always_gives_the_same_order_and_a_pinned_seed_gives_the_pinned_order()
    {
        var p = Plan(4, 3, seed: 123456);
        var a = RangePlans.Order(p);
        for (int i = 0; i < 5; i++) Assert.Equal(a, RangePlans.Order(Plan(4, 3, seed: 123456)));
        // pinned: a change to the shuffle would change every printed plan's order for its seed
        Assert.Equal(Golden, string.Join(" ", a.Select(s => $"{s.Charge}.{s.Shot}")));
        // another seed, another order (for these sizes)
        Assert.NotEqual(a, RangePlans.Order(Plan(4, 3, seed: 123457)));
        // in sequence: every shot of a charge, then the next
        var seq = RangePlans.Order(Plan(3, 2, RangePlan.InSequence));
        Assert.Equal("0.1 0.2 1.1 1.2 2.1 2.2", string.Join(" ", seq.Select(s => $"{s.Charge}.{s.Shot}")));
    }

    const string Golden = "0.1 0.2 2.1 2.2 1.1 3.1 3.2 1.2 2.3 1.3 3.3 0.3";

    [Fact]
    public void Every_charge_appears_exactly_its_shots_and_shot_numbers_count_up_within_a_charge()
    {
        var rng = new Random(7);
        for (int run = 0; run < 400; run++)
        {
            int charges = rng.Next(1, RangePlans.MaxCharges + 1), shots = rng.Next(1, RangePlans.MaxShots + 1), seed = rng.Next(RangePlans.MinSeed, RangePlans.MaxSeed + 1);
            var p = Plan(charges, shots, rng.Next(2) == 0 ? RangePlan.InSequence : RangePlan.Randomised, seed);
            var order = RangePlans.Order(p);
            Assert.Equal(charges * shots, order.Count);
            Assert.Equal(RangePlans.TotalShots(p), order.Count);
            foreach (var g in order.GroupBy(s => s.Charge))
            {
                Assert.InRange(g.Key, 0, charges - 1);
                Assert.Equal(Enumerable.Range(1, shots), g.Select(s => s.Shot));   // in firing order, 1..shots
            }
            Assert.Equal(charges, order.Select(s => s.Charge).Distinct().Count());
        }
    }

    [Fact]
    public void A_seed_out_of_range_is_folded_into_range_the_same_way_every_time()
    {
        foreach (int bad in new[] { 0, -1, -999_999, 1_000_000, int.MaxValue, int.MinValue })
        {
            int t = RangePlans.TidySeed(bad);
            Assert.InRange(t, RangePlans.MinSeed, RangePlans.MaxSeed);
            Assert.Equal(t, RangePlans.TidySeed(bad));
        }
        Assert.Equal(77, RangePlans.TidySeed(77));
    }

    [Fact]
    public void Typed_charges_read_in_the_users_unit_and_culture_and_a_bad_part_refuses_the_whole()
    {
        var gr = Format.ChargeUnit(UnitSet.Imperial);
        var en = CultureInfo.GetCultureInfo("en");
        var de = CultureInfo.GetCultureInfo("de");
        var a = RangePlans.ParseCharges("41.0 41.3; 41.6\n41.9", gr, en)!;
        Assert.Equal(4, a.Count);
        Assert.Equal(41.3, gr.FromBase(a[1]), 9);
        var b = RangePlans.ParseCharges("41,0; 41,3 41,6", gr, de)!;
        Assert.Equal(3, b.Count);
        Assert.Equal(41.6, gr.FromBase(b[2]), 9);
        Assert.Equal(2, RangePlans.ParseCharges("41.0, 41.3", gr, en)!.Count);   // a comma separates where it is no decimal mark
        // But not between two digits, so "41,5" is one charge (as Ogive reads a lone comma), never 41 and 5
        var one = RangePlans.ParseCharges("41,5", gr, en)!;
        Assert.Equal(41.5, gr.FromBase(Assert.Single(one)), 9);
        Assert.Equal([41.5, 42.0], RangePlans.ParseCharges("41,5, 42", gr, en)!.Select(kg => Math.Round(gr.FromBase(kg), 9)));
        Assert.Equal(1234.0, gr.FromBase(Assert.Single(RangePlans.ParseCharges("1,234", gr, en)!)), 9);   // grouped thousands
        // A comma right after decimals cannot group thousands, so it separates
        Assert.Equal([41.0, 41.3], RangePlans.ParseCharges("41.0,41.3", gr, en)!.Select(kg => Math.Round(gr.FromBase(kg), 9)));
        Assert.Equal([41.5, 42.0], RangePlans.ParseCharges("41.5,42", gr, en)!.Select(kg => Math.Round(gr.FromBase(kg), 9)));
        Assert.Equal([1234.5, 42.0], RangePlans.ParseCharges("1,234.5,42", gr, en)!.Select(kg => Math.Round(gr.FromBase(kg), 9)));
        Assert.Equal(41.5, gr.FromBase(Assert.Single(RangePlans.ParseCharges("41,5", gr, de)!)), 9);
        Assert.Empty(RangePlans.ParseCharges("  ", gr, en)!);
        Assert.Null(RangePlans.ParseCharges("41.0 abc", gr, en));
        Assert.Null(RangePlans.ParseCharges("41.0 -2", gr, en));
        Assert.Null(RangePlans.ParseCharges(string.Join(" ", Enumerable.Repeat("40", RangePlans.MaxCharges + 1)), gr, en));
    }

    // ── the PDF ────────────────────────────────────────────────────────────────────────────────────────────────────

    static PlanSheet Sheet(int rows, string title = "Ladder 41.0–42.5 gr") => new(title, "Krieger 6.5",
        [("Cartridge", "6.5 Test"), ("Bullet", "Maker B 140 9.07 g"), ("Powder", "Maker P 1"), ("OAL", "71.10 mm"), ("Barrel", "660.4 mm")],
        "Order: randomised, seed 4242", "Charges: 6 · shots each: 5 · total shots: 30", "Velocity (ft/s)", "Plan · seed 4242 · 2026-12-05",
        Enumerable.Range(0, rows).Select(i => new PlanSheetRow(i + 1, $"{41 + 0.1 * (i % 7):0.0} gr", $"{i % 5 + 1} of 5", i % 5 == 0)).ToList());

    [Fact]
    public void Long_plans_go_on_over_pages_on_both_papers_with_every_row_once_in_order_and_nothing_in_the_footer()
    {
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            foreach (int rows in new[] { 1, 5, 20, 37, 60, 150, RangePlans.MaxCharges * RangePlans.MaxShots })
            {
                var sheet = Sheet(rows);
                var pages = PlanPdf.Pages(sheet, paper);
                int at = 0;
                foreach (var (from, count) in pages) { Assert.Equal(at, from); Assert.True(count > 0); at += count; }
                Assert.Equal(rows, at);
                foreach (var (bottom, height) in PlanPdf.PageFits(sheet, paper)) Assert.True(bottom <= height - PlanPdf.FooterRoom + 1e-6, $"{paper} {rows}: {bottom} of {height}");
                if (rows <= 60)
                {
                    string raw = Encoding.Latin1.GetString(PlanPdf.ToBytes(sheet, paper));
                    Assert.Equal(pages.Count, Regex.Matches(raw, @"/Type\s*/Page\b").Count);
                }
            }
        // A4 is taller for its width, so it holds more rows on a page; nothing is ever drawn smaller to fit
        var big = Sheet(500);
        var a4 = PlanPdf.Pages(big, CardPaper.A4);
        var letter = PlanPdf.Pages(big, CardPaper.Letter);
        Assert.True(a4[0].Count > letter[0].Count);
        Assert.True(a4[1].Count > letter[1].Count);
        Assert.True(a4.Count <= letter.Count);
        Assert.True(a4[0].Count >= 15 && letter[0].Count >= 12, $"{a4[0].Count} / {letter[0].Count}");   // a readable first page still holds a fair grid
    }

    [Fact]
    public void The_first_page_has_the_summary_blanks_and_order_and_every_page_its_heading_and_page_number()
    {
        var sheet = Sheet(120);
        int count = PlanPdf.PageCount(sheet, CardPaper.A4);
        Assert.True(count >= 3);
        var first = PlanPdf.PageTexts(sheet, CardPaper.A4, 0);
        foreach (var t in new[] { "6.5 Test", "Maker P 1", "71.10 mm", "Order: randomised, seed 4242", "Velocity (ft/s)".ToUpper(Loc.Culture), sheet.Title, "Krieger 6.5" })
            Assert.Contains(t, first);
        Assert.Contains(Loc.T("Plan.Pdf.Date").ToUpper(Loc.Culture), first);
        Assert.Contains(Loc.T("Plan.Pdf.Rifle").ToUpper(Loc.Culture), first);
        Assert.Contains(Loc.T("Plan.Pdf.Conditions").ToUpper(Loc.Culture), first);
        Assert.Contains(Loc.F("Sturdy.PageOf", 1, count), first);
        var second = PlanPdf.PageTexts(sheet, CardPaper.A4, 1);
        Assert.Contains(Loc.F("CardExtra.Continued", sheet.Title), second);
        Assert.Contains(Loc.T("Plan.Pdf.Charge").ToUpper(Loc.Culture), second);
        Assert.Contains(Loc.F("Sturdy.PageOf", 2, count), second);
        Assert.DoesNotContain(Loc.T("Plan.Pdf.Conditions").ToUpper(Loc.Culture), second);
        Assert.Contains(sheet.Footer, second);
    }

    [Fact]
    public void A_preview_page_is_a_png_of_the_paper_shape_and_a_cancelled_one_throws()
    {
        var sheet = Sheet(40);
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var png = PlanPdf.PagePng(sheet, paper, 0, 200, TestContext.Current.CancellationToken);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
            var (w, h) = CardPapers.Points(paper);
            using var bmp = SkiaSharp.SKBitmap.Decode(png);
            Assert.Equal(200, bmp.Width);
            Assert.Equal((int)Math.Round(200 * h / w), bmp.Height);
        }
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => PlanPdf.PagePng(sheet, CardPaper.A4, 0, 200, cancel.Token));
    }

    [Fact]
    public void A_long_title_and_wide_words_wrap_or_cut_and_never_run_off_the_page()
    {
        var sheet = Sheet(10, string.Concat(Enumerable.Repeat("Überlang ", 40)) + new string('W', 300));
        var texts = PlanPdf.PageTexts(sheet, CardPaper.Letter, 0);
        Assert.Contains(texts, t => t.EndsWith('…'));
        foreach (var (bottom, height) in PlanPdf.PageFits(sheet, CardPaper.Letter)) Assert.True(bottom <= height - PlanPdf.FooterRoom);
        var cjk = Sheet(10, new string('射', 200));
        Assert.Contains(PlanPdf.PageTexts(cjk, CardPaper.A4, 0), t => t.EndsWith('…'));
    }

    // ── filing an import under the plan ────────────────────────────────────────────────────────────────────────────

    /// <summary>Imported strings made with GMP's own editing: string i has shots[i] shots of 800 + 10 i + s m/s.</summary>
    static List<XElement> Strings(params int[] shots)
    {
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < shots.Length; c++)
        {
            tab = MeasurementEdit.AddCharge(tab);
            tab = MeasurementEdit.SetChargeName(tab, c, "String " + (c + 1));
            for (int s = 0; s < shots[c]; s++)
            {
                tab = MeasurementEdit.AddShot(tab, c);
                tab = MeasurementEdit.SetShotVelocity(tab, c, s, 800 + 10 * c + s);
            }
        }
        return tab.Elements().Where(e => e.Name.LocalName == "charge").Select(e => new XElement(e)).ToList();
    }

    static double Mass(XElement charge) => double.Parse((string?)charge.Attribute("value") ?? "0", CultureInfo.InvariantCulture);
    static List<double> Speeds(XElement charge) => charge.Elements().Where(e => e.Name.LocalName == "shot")
        .Select(e => double.Parse((string)e.Attribute("velocity")!, CultureInfo.InvariantCulture)).ToList();

    [Fact]
    public void Strings_are_filed_under_the_plans_charges_in_plan_order_and_extra_strings_are_kept_as_read()
    {
        var p = Plan(3, 5, RangePlan.InSequence);
        var strings = Strings(5, 5, 5, 4);
        var before = strings.Select(s => s.ToString()).ToList();
        var m = RangePlans.Match(p, [5, 5, 5, 4])!;
        Assert.Equal(PlanMatchKind.ByString, m.Kind);
        Assert.Equal([0, 1, 2, -1], m.ChargeOf);
        var filed = RangePlans.FileUnder(strings, p, m, ["a", "b", "c"]);
        Assert.Equal(4, filed.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(p.Charges[i].MassKg, Mass(filed[i]), 12);
            Assert.Equal(Speeds(strings[i]), Speeds(filed[i]));
            Assert.Equal((string?)strings[i].Attribute("name"), (string?)filed[i].Attribute("name"));   // the string keeps its name
        }
        Assert.Equal(Mass(strings[3]), Mass(filed[3]));
        Assert.Equal(before, strings.Select(s => s.ToString()).ToList());   // the read is untouched
    }

    [Fact]
    public void One_string_of_every_shot_is_split_into_the_plans_charges_by_its_firing_order()
    {
        var p = Plan(4, 3, seed: 98765);
        var order = RangePlans.Order(p);
        var one = Strings(12);
        var m = RangePlans.Match(p, [12])!;
        Assert.Equal(PlanMatchKind.ByShot, m.Kind);
        var filed = RangePlans.FileUnder(one, p, m, ["c0", "c1", "c2", "c3"]);
        Assert.Equal(4, filed.Count);
        for (int j = 0; j < 4; j++)
        {
            Assert.Equal(p.Charges[j].MassKg, Mass(filed[j]), 12);
            Assert.Equal("c" + j, (string?)filed[j].Attribute("name"));
            // shot k of the string was fired with charge order[k].Charge: those land here, in the order fired
            var expect = Enumerable.Range(0, 12).Where(k => order[k].Charge == j).Select(k => 800.0 + k).ToList();
            Assert.Equal(expect, Speeds(filed[j]));
        }
        // One string of another count is not filed (which shot was missed cannot be known), in either
        // order; a plan of one charge takes one string of any count; no plan, no strings: no offer
        Assert.Null(RangePlans.Match(p, [11]));
        Assert.Null(RangePlans.Match(p, [13]));
        Assert.Null(RangePlans.Match(Plan(4, 3, RangePlan.InSequence), [11]));
        Assert.Null(RangePlans.Match(Plan(4, 3, RangePlan.InSequence), [3]));
        Assert.Equal([0], RangePlans.Match(Plan(1, 5), [7])!.ChargeOf);
        Assert.Null(RangePlans.Match(Plan(0, 3), [5]));
        Assert.Null(RangePlans.Match(p, []));
    }

    [Fact]
    public void Several_strings_go_by_string_only_for_a_sequence_of_full_strings_else_joined_by_shot_or_not_at_all()
    {
        // A randomised plan recorded as one string per charge's worth of shots mixes charges in every
        // string: filed by string, string i would take charge i's mass for shots of other charges
        var rnd = Plan(3, 5, seed: 31337);
        var order = RangePlans.Order(rnd);
        Assert.Contains(Enumerable.Range(0, 5), k => order[k].Charge != 0);   // the first string holds other charges' shots
        var m = RangePlans.Match(rnd, [5, 5, 5])!;
        Assert.Equal(PlanMatchKind.ByShot, m.Kind);
        var strings = Strings(5, 5, 5);
        var filed = RangePlans.FileUnder(strings, rnd, m, ["a", "b", "c"]);
        Assert.Equal(3, filed.Count);
        for (int j = 0; j < 3; j++)
        {
            // joined in import order: shot k is string k / 5, shot k % 5 (800 + 10 string + shot m/s)
            var expect = Enumerable.Range(0, 15).Where(k => order[k].Charge == j).Select(k => 800.0 + 10 * (k / 5) + k % 5).ToList();
            Assert.Equal(expect, Speeds(filed[j]));
            Assert.Equal(rnd.Charges[j].MassKg, Mass(filed[j]), 12);
        }
        Assert.Equal(PlanMatchKind.ByShot, RangePlans.Match(rnd, [7, 8])!.Kind);   // any split of every shot
        Assert.Null(RangePlans.Match(rnd, [5, 5, 4]));   // a shot short: nothing offered
        Assert.Null(RangePlans.Match(rnd, [5, 5, 5, 5]));
        // a sequence split 12 + 13 for 5 × 5: joined, the first five shots are the first charge and so on
        var seq = Plan(5, 5, RangePlan.InSequence);
        var sm = RangePlans.Match(seq, [12, 13])!;
        Assert.Equal(PlanMatchKind.ByShot, sm.Kind);
        var sf = RangePlans.FileUnder(Strings(12, 13), seq, sm, ["1", "2", "3", "4", "5"]);
        Assert.Equal([800.0, 801, 802, 803, 804], Speeds(sf[0]));
        Assert.Equal([810.0, 811, 810, 811, 812], Speeds(sf[2]));   // the last two of the first string, the first three of the second
        Assert.Equal([818.0, 819, 820, 821, 822], Speeds(sf[4]));
        // the good cases: a sequence of full strings goes string by string, extra strings kept as read
        Assert.Equal([0, 1, 2, 3, 4], RangePlans.Match(seq, [5, 5, 5, 5, 5])!.ChargeOf);
        Assert.Equal([0, 1], RangePlans.Match(seq, [5, 5])!.ChargeOf);   // the rest not fired yet
        Assert.Null(RangePlans.Match(seq, [5, 4, 5]));   // a string a shot short in a sequence: nothing offered
        Assert.Equal([0, -1], RangePlans.Match(Plan(1, 5), [5, 3])!.ChargeOf);   // one charge: the string under it, the rest as read
    }

    [Fact]
    public async Task The_import_sheet_offers_the_loads_plan_and_files_under_it_only_when_ticked()
    {
        string dir = TestHome.NewFolder("plan-import");
        using var s = LoadSession.Open(SaveLoad(dir, "Load P"));
        var f = MeasureImportFixtures.Caldwell();
        var raw = MeasureImport.Read(s.Doc, f.Device, f.Files);
        Assert.True(raw.CanAdd);
        // one shot per charge, randomised: every string holds other charges' shots, so they are joined and filed shot by
        // shot in the plan's order
        Assert.True(raw.Rows.Count > 1);
        int total = raw.Rows.Sum(r => r.Shots);
        var p = Plan(total, 1);
        p.Load = LoadLinks.For(s)!;
        p.Name = "Ladder day";
        var vm = new ImportViewModel { Post = a => a(), Work = fn => Task.FromResult(fn()), PlanFor = _ => p };
        vm.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        await vm.Reading;
        Assert.True(vm.HasPlanOffer);
        Assert.Contains("Ladder day", vm.PlanOffer);
        Assert.Equal(PlanMatchKind.ByShot, RangePlans.Match(p, raw.Rows.Select(r => r.Shots).ToList())!.Kind);
        Assert.False(vm.UsePlan);
        Assert.Equal(raw.Rows.Select(r => r.MassKg), vm.Plan!.Rows.Select(r => r.MassKg));   // off: as read
        vm.UsePlan = true;
        Assert.Equal(p.Charges.Count, vm.Plan!.Rows.Count);
        for (int i = 0; i < p.Charges.Count; i++) Assert.Equal(p.Charges[i].MassKg, vm.Plan!.Rows[i].MassKg, 9);
        Assert.All(vm.Plan!.Rows, r => Assert.Equal(1, r.Shots));
        vm.UsePlan = false;
        Assert.Equal(raw.Rows.Select(r => r.MassKg), vm.Plan!.Rows.Select(r => r.MassKg));
        vm.UsePlan = true;
        long sheet = 0;
        vm.Added = id => sheet = id;
        vm.Add();
        Assert.NotEqual(0, sheet);
        var charges = Measurements.Sheets(s.Doc).Single(t => t.Id == sheet).Charges;
        Assert.Equal(p.Charges.Count, charges.Count);
        for (int i = 0; i < charges.Count; i++) Assert.Equal(p.Charges[i].MassKg, charges[i].MassKg, 9);
        // the next open starts unticked; no plan: no offer
        vm.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        await vm.Reading;
        Assert.False(vm.UsePlan);
        var none = new ImportViewModel { Post = a => a(), Work = fn => Task.FromResult(fn()), PlanFor = _ => null };
        none.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        await none.Reading;
        Assert.False(none.HasPlanOffer);
    }

    [Fact]
    public async Task Ticking_the_plan_box_while_the_files_are_read_again_never_brings_back_the_old_read_with_Add_on()
    {
        // A Garmin file is read again for another unit; ticking the box meanwhile showed the old read
        // again and turned Add on, so the old read could be added
        string dir = TestHome.NewFolder("plan-import-busy");
        using var s = LoadSession.Open(SaveLoad(dir, "Load N"));
        var f = MeasureImportFixtures.Caldwell();
        var raw = MeasureImport.Read(s.Doc, f.Device, f.Files);
        var p = Plan(raw.Rows.Sum(r => r.Shots), 1);
        p.Load = LoadLinks.For(s)!;
        var vm = new ImportViewModel { Post = a => a(), Work = fn => Task.FromResult(fn()), PlanFor = _ => p };
        vm.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        await vm.Reading;
        Assert.True(vm.CanAdd && vm.HasPlanOffer && !vm.UsePlan);
        var gate = new TaskCompletionSource();
        vm.Work = async fn => { await gate.Task; return fn(); };
        var reading = vm.ReadAgain();
        Assert.True(vm.Busy);
        vm.UsePlan = true;
        Assert.True(vm.Busy);
        Assert.False(vm.CanAdd);   // the old read is not shown again, so it cannot be added
        long sheet = 0;
        vm.Added = id => sheet = id;
        vm.Add();
        Assert.Equal(0, sheet);
        gate.SetResult();
        await reading;
        Assert.True(vm.CanAdd);
        Assert.Equal(p.Charges.Count, vm.Plan!.Rows.Count);   // the new read, filed under the plan as the box says
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheets
    {
        public readonly PlanViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("plan-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public IReadOnlyList<double>? Ladder;
        public int Seed = 111;
        public Sheets(LoadSession? load)
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.NewSeed = () => Seed++;
            Vm.LadderCharges = () => Ladder;
            Vm.Post = a => a();
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(load, UnitSet.Imperial, CardPaper.A4);
        }
    }

    [Fact]
    public void A_plan_needs_a_saved_load_takes_the_ladder_and_its_boxes_commit_as_one_undo_step()
    {
        using var fresh = LoadSession.New();
        var unsaved = new Sheets(fresh);
        Assert.False(unsaved.Vm.CanMake);
        Assert.Equal(Loc.T("Plan.LoadNotSaved"), unsaved.Vm.LoadText);
        unsaved.Vm.NewPlan();
        Assert.False(unsaved.Vm.HasSelected);

        string dir = TestHome.NewFolder("plan-new");
        using var s = LoadSession.Open(SaveLoad(dir, "Load L"));
        var sheet = new Sheets(s) { Ladder = [41.0 * Gr, 41.3 * Gr, 41.6 * Gr] };
        var vm = sheet.Vm;
        var told = new List<string?>();
        vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        vm.Close();
        vm.Open(s, UnitSet.Imperial, CardPaper.A4);
        Assert.Contains(nameof(vm.ChargeUnit), told);   // the box's unit is said again for the units given
        Assert.Equal("gr", vm.ChargeUnit);
        Assert.True(vm.NoPlans && vm.CanMake);
        // A ladder that was not chosen for the load (Ogive's own default range) is not copied
        // unasked: the new plan starts empty, to type, and "From the ladder" is still there
        vm.NewPlan();
        Assert.Equal(RangePlan.Typed, vm.Selected!.Source);
        Assert.Empty(vm.Selected!.Charges);
        Assert.True(vm.HasLadder);
        vm.DeletePlan();
        sheet.Seed = 111;
        vm.LadderIsChosen = () => true;   // the load's saved ladder, or a range the user set
        vm.NewPlan();
        var p = vm.Selected!;
        Assert.Equal(RangePlan.FromLadder, p.Source);
        Assert.Equal(3, p.Charges.Count);
        Assert.Equal(RangePlans.DefaultShots, p.Shots);
        Assert.Equal(RangePlan.InSequence, p.Order);
        Assert.Equal("2026-12-05", p.Created);
        Assert.Equal(111, p.Seed);
        Assert.Equal(LoadLinks.For(s)!.Path, p.Load.Path);
        Assert.Matches("^[0-9a-f]{32}$", p.Id);
        // typed boxes: one step when left
        vm.UseTyped();
        Assert.True(vm.IsTyped);
        vm.Name = "Node hunt";
        vm.ChargesText = "40.5; 40.8 41.1 41.4";
        vm.ShotsText = "3";
        Assert.True(vm.HasDraft);
        vm.Commit();
        p = vm.Selected!;
        Assert.Equal("Node hunt", p.Name);
        Assert.Equal(4, p.Charges.Count);
        Assert.Equal(3, p.Shots);
        Assert.False(vm.HasDraft);
        vm.Undo();
        Assert.Equal(3, vm.Selected!.Charges.Count);
        vm.Redo();
        Assert.Equal(4, vm.Selected!.Charges.Count);
        // a box that does not read is not written and stays marked
        vm.ShotsText = "99";
        Assert.True(vm.ShotsBad);
        Assert.False(vm.Commit());
        Assert.Equal(3, vm.Selected!.Shots);
        Assert.Equal("99", vm.ShotsText);
        // Nor does closing the sheet drop it: the sheet stays open on what was typed
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal("99", vm.ShotsText);
        Assert.True(vm.HasDraft);
        vm.ChargesText = "40.5; 40,8 abc";
        vm.ShotsText = "3";
        Assert.False(vm.Commit());
        vm.Close();
        Assert.True(vm.IsOpen && vm.ChargesBad);
        Assert.Equal(4, vm.Selected!.Charges.Count);
        vm.ChargesText = "40.5; 40.8 41.1 41.4";
        Assert.True(vm.Commit());   // nothing left to write
        // order and seed
        vm.Randomise();
        Assert.True(vm.IsRandom);
        var order = RangePlans.Order(vm.Selected!);
        vm.Reroll();
        Assert.NotEqual(111, vm.Selected!.Seed);
        Assert.Contains(Loc.F("Plan.Rerolled", vm.Selected!.Seed.ToString(CultureInfo.InvariantCulture)), sheet.Said);
        vm.SeedText = "111";
        vm.Commit();
        Assert.Equal(order, RangePlans.Order(vm.Selected!));   // typing the seed back gives the same order back
        // more and fewer shots stay in range
        for (int i = 0; i < 40; i++) vm.MoreShots();
        Assert.Equal(RangePlans.MaxShots, vm.Selected!.Shots);
        for (int i = 0; i < 40; i++) vm.FewerShots();
        Assert.Equal(1, vm.Selected!.Shots);
        // it is on disk, linked to the load
        var back = RangePlans.Open(sheet.Store).Data;
        Assert.Single(RangePlans.For(back, LoadLinks.For(s)!));
        Assert.Equal("Node hunt", back.Plans[0].Name);
    }

    [Fact]
    public void Ladder_steps_over_the_pressure_limit_are_never_copied_into_a_plan_and_how_many_is_said()
    {
        // The Ladder page marks a step over the limit; a plan copied from it printed that step unmarked
        string dir = TestHome.NewFolder("plan-over");
        using var s = LoadSession.Open(SaveLoad(dir, "Load O"));
        var sheet = new Sheets(s) { Ladder = [41.0 * Gr, 41.3 * Gr, 41.6 * Gr, 41.9 * Gr] };
        var vm = sheet.Vm;
        vm.LadderIsChosen = () => true;
        vm.OverLimit = kg => kg.Select(c => c > 41.5 * Gr).ToList();
        vm.NewPlan();
        Assert.Equal(RangePlan.FromLadder, vm.Selected!.Source);
        Assert.Equal([41.0, 41.3], vm.Selected!.Charges.Select(c => Math.Round(c.MassKg / Gr, 6)));
        Assert.Equal([Loc.F("Plan.LadderOverLimit", 2)], sheet.Said);
        Assert.Equal(["41.0 gr", "41.3 gr"], vm.Sheet()!.Rows.Select(r => r.Charge).Distinct());
        // copied again by hand: the same
        vm.UseTyped();
        vm.ChargesText = "40";
        vm.Commit();
        sheet.Said.Clear();
        vm.UseLadder();
        Assert.Equal(2, vm.Selected!.Charges.Count);
        Assert.Equal([Loc.F("Plan.LadderOverLimit", 2)], sheet.Said);
        // every step over the limit: nothing is copied and the plan is as it was; a new plan starts empty, to type
        vm.UseTyped();
        vm.ChargesText = "40";
        vm.Commit();
        vm.OverLimit = kg => kg.Select(_ => true).ToList();
        sheet.Said.Clear();
        vm.UseLadder();
        Assert.Equal(RangePlan.Typed, vm.Selected!.Source);
        Assert.Single(vm.Selected!.Charges);
        Assert.Equal([Loc.F("Plan.LadderOverLimit", 4)], sheet.Said);
        vm.NewPlan();
        Assert.Equal(RangePlan.Typed, vm.Selected!.Source);
        Assert.Empty(vm.Selected!.Charges);
        // no way to tell (no load to run): copied as it is
        vm.OverLimit = _ => null;
        vm.UseLadder();
        Assert.Equal(4, vm.Selected!.Charges.Count);
    }

    [Fact]
    public void A_new_plan_from_the_search_box_takes_only_a_ladder_the_user_set_and_drops_its_steps_over_the_limit()
    {
        // Through the shell: the Ladder page's own default range is not a ladder chosen for the load
        var shell = TestHome.Shell();
        shell.Plan.Store = () => new SideStore(TestHome.NewFolder("shell-plan-ladder"));
        string path = Path.Combine(TestHome.NewFolder("shell-plan-ladder-load"), "load.grtload");
        GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot().Save(path);
        Assert.True(shell.OpenPath(path, quiet: true));
        Assert.Null(LadderSweep.SavedCharges(shell.Session!.Doc.Snapshot()));   // the example has no saved ladder
        shell.Ladder.Axis = LadderAxis.Charge;
        shell.Ladder.RefreshNow();
        Assert.False(shell.Ladder.RangeIsMine);
        Assert.NotEmpty(shell.Ladder.Sweep!.Points);
        shell.OpenPlan();
        shell.Plan.NewPlan();
        Assert.Equal(RangePlan.Typed, shell.Plan.Selected!.Source);
        Assert.Empty(shell.Plan.Selected!.Charges);
        shell.Plan.Close();
        // a range the user set, up past the limit: a new plan takes it, without the steps the Ladder page marks as over
        Assert.True(Format.TryParseShown(shell.Ladder.To.Text, Loc.Culture, out double to));
        Assert.True(shell.Ladder.To.Commit((to * 1.25).ToString("0.0", Loc.Culture)));
        shell.Ladder.RefreshNow();
        Assert.True(shell.Ladder.RangeIsMine);
        var sweep = shell.Ladder.Sweep!;
        var under = sweep.Points.Where(p => p.Sim.Level != PressureLevel.Over).Select(p => p.Value).Distinct().Order().ToList();
        Assert.Contains(sweep.Points, p => p.Sim.Level == PressureLevel.Over);
        Assert.NotEmpty(under);
        shell.OpenPlan();
        shell.Plan.NewPlan();
        Assert.Equal(RangePlan.FromLadder, shell.Plan.Selected!.Source);
        Assert.Equal(under.Take(RangePlans.MaxCharges), shell.Plan.Selected!.Charges.Select(c => c.MassKg));
    }

    [Fact]
    public async Task The_printed_sheet_lists_only_the_plans_charges_with_the_seed_and_the_preview_pages()
    {
        string dir = TestHome.NewFolder("plan-print");
        using var s = LoadSession.Open(SaveLoad(dir, "Load Q"));
        var sheet = new Sheets(s);
        var vm = sheet.Vm;
        vm.NewPlan();
        Assert.True(vm.IsTyped);   // no ladder: typed
        vm.ChargesText = "41.0 41.5 42.0";
        vm.ShotsText = "20";
        vm.Commit();
        vm.Randomise();
        var ps = vm.Sheet()!;
        Assert.Equal(60, ps.Rows.Count);
        Assert.Equal(new[] { "41.0 gr", "41.5 gr", "42.0 gr" }.Order(), ps.Rows.Select(r => r.Charge).Distinct().Order());
        Assert.Contains(vm.Selected!.Seed.ToString(CultureInfo.InvariantCulture), ps.OrderText);
        Assert.Contains(vm.Selected!.Seed.ToString(CultureInfo.InvariantCulture), ps.Footer);
        Assert.Contains(ps.Summary, x => x.Value == "6.5 Test");
        Assert.Equal(Enumerable.Range(1, 60), ps.Rows.Select(r => r.Number));
        await vm.Previewing;
        Assert.NotNull(vm.PagePicture);
        Assert.Equal(PlanPdf.PageCount(ps, CardPaper.A4), vm.PageCount);
        Assert.True(vm.CanPage);
        vm.NextPageCommand.Execute(null);
        Assert.Equal(1, vm.Page);
        CardPaper? chosen = null;
        vm.PaperChosen = p => chosen = p;
        vm.UseLetterCommand.Execute(null);
        Assert.Equal(CardPaper.Letter, chosen);
        Assert.Equal(PlanPdf.PageCount(ps, CardPaper.Letter), vm.PageCount);
        // no charges: nothing to print
        vm.NewPlan();
        Assert.True(vm.Sheet() is not { Rows.Count: > 0 });
        Assert.False(vm.HasPreview);
    }

    [Fact]
    public async Task A_late_preview_never_lands_in_a_closed_or_changed_sheet()
    {
        string dir = TestHome.NewFolder("plan-late");
        using var s = LoadSession.Open(SaveLoad(dir, "Load R"));
        var queue = new List<Action>();
        var sheet = new Sheets(s);
        var vm = sheet.Vm;
        vm.Post = queue.Add;
        vm.NewPlan();
        vm.ChargesText = "41 42";
        vm.Commit();
        await vm.Previewing;
        vm.Close();
        foreach (var a in queue) a();
        Assert.Null(vm.PagePicture);
        Assert.False(vm.IsOpen);
        // a page drawn before a change is dropped; the newest one lands
        queue.Clear();
        vm.Open(s, UnitSet.Imperial, CardPaper.A4);
        await vm.Previewing;
        var older = queue.ToList();
        vm.MoreShots();
        await vm.Previewing;
        foreach (var a in older) a();
        Assert.Null(vm.PagePicture);
        foreach (var a in queue.Except(older)) a();
        Assert.NotNull(vm.PagePicture);
    }

    [Fact]
    public void Deleting_a_plan_says_so_and_undo_brings_it_back_and_another_loads_plans_are_not_shown()
    {
        string dir = TestHome.NewFolder("plan-delete");
        using var a = LoadSession.Open(SaveLoad(dir, "Load A"));
        using var b = LoadSession.Open(SaveLoad(dir, "Load B"));
        var sheet = new Sheets(a);
        var vm = sheet.Vm;
        vm.NewPlan();
        vm.NewPlan();
        Assert.Equal(2, vm.Plans.Count);
        vm.Close();
        vm.Open(b, UnitSet.Imperial, CardPaper.A4);
        Assert.True(vm.NoPlans);
        vm.Close();
        vm.Open(a, UnitSet.Imperial, CardPaper.A4);
        Assert.Equal(2, vm.Plans.Count);
        vm.DeletePlan();
        Assert.Single(vm.Plans);
        Assert.Contains(Loc.T("Plan.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal(2, vm.Plans.Count);
        Assert.Null(vm.LatestFor(b));
        Assert.Null(vm.LatestFor(a));   // neither has charges yet
    }

    [Fact]
    public void Test_plan_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("shell-plan"));
        shell.Plan.Store = () => store;
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Plan.Title");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Plan.Title"));
        item.Run();
        Assert.True(shell.Plan.IsOpen);
        Assert.False(shell.Plan.CanMake);   // no saved load open: the sheet says why
        Assert.True(shell.Escape());
        Assert.False(shell.Plan.IsOpen);
        // A draft asks before quitting. A saved load, a new plan from the search box, a name typed
        Assert.True(shell.OpenPath(SaveLoad(TestHome.NewFolder("shell-plan-load"), "Load S"), quiet: true));
        Assert.False(shell.MustAskToQuit);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Plan.NewPlanAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Plan.NewPlanAction")).Run();
        Assert.True(shell.Plan.IsOpen && shell.Plan.HasSelected);
        Assert.False(shell.Plan.HasDraft);
        Assert.False(shell.MustAskToQuit);
        shell.Plan.Name = "Before the match";
        Assert.True(shell.Plan.HasDraft);
        Assert.True(shell.MustAskToQuit);
        // N3: Escape writes it and closes; a box that does not read keeps the sheet open on what was typed
        shell.Plan.ShotsText = "0";
        Assert.True(shell.Escape());
        Assert.True(shell.Plan.IsOpen);
        Assert.Equal("0", shell.Plan.ShotsText);
        Assert.True(shell.MustAskToQuit);
        shell.Plan.ShotsText = "4";
        Assert.True(shell.Escape());
        Assert.False(shell.Plan.IsOpen);
        Assert.False(shell.Plan.HasDraft);
        Assert.False(shell.MustAskToQuit);
        Assert.Equal("Before the match", RangePlans.Open(store).Data.Plans.Single().Name);
    }

    // ── a damaged plan file ──────────────────────────────────────────────────────────────────

    static SideStore DamagedPlans(string name)
    {
        var store = new SideStore(TestHome.NewFolder(name));
        File.WriteAllText(store.PathOf(RangePlans.Name), "{\"plans\":[{\"id\":");
        return store;
    }

    [Fact]
    public void A_damaged_plan_file_read_first_for_a_range_day_or_an_import_is_said_once()
    {
        string dir = TestHome.NewFolder("plan-damaged-load");
        using var s = LoadSession.Open(SaveLoad(dir, "Load D"));
        // read first by Range days or the Import sheet before the sheet could say anything: said at the next open, once
        foreach (Action<PlanViewModel> first in new Action<PlanViewModel>[] { vm => vm.ChoicesFor(LoadLinks.For(s)), vm => vm.LatestFor(s), vm => vm.TitleOf("x") })
        {
            var store = DamagedPlans("plan-damaged");
            var problems = new List<string>();
            var vm = new PlanViewModel { Store = () => store, Post = a => a() };
            first(vm);
            Assert.True(vm.HasFileNote);
            vm.SayProblem = (t, _) => problems.Add(t);
            vm.Open(s, UnitSet.Imperial, CardPaper.A4);
            vm.Close();
            vm.Open(s, UnitSet.Imperial, CardPaper.A4);
            Assert.Equal([vm.FileNote], problems);
            Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
        }
        // the sheet able to say it when the file is read: said then, and not again when the sheet opens
        {
            var store = DamagedPlans("plan-damaged-wired");
            var problems = new List<string>();
            var vm = new PlanViewModel { Store = () => store, Post = a => a(), SayProblem = (t, _) => problems.Add(t) };
            Assert.Null(vm.LatestFor(s));
            Assert.Single(problems);
            vm.ChoicesFor(LoadLinks.For(s));
            vm.Open(s, UnitSet.Imperial, CardPaper.A4);
            Assert.Single(problems);
        }
    }

    [Fact]
    public async Task A_damaged_plan_file_is_said_when_Range_days_or_the_Import_sheet_reads_it_first_in_the_shell()
    {
        // Range days first: its plan choices come from the Test plan sheet's file
        var shell = TestHome.Shell();
        var store = DamagedPlans("shell-plan-damaged");
        shell.Plan.Store = () => store;
        shell.Conditions.Store = () => new SideStore(TestHome.NewFolder("shell-plan-damaged-days"));
        Assert.True(shell.OpenPath(SaveLoad(TestHome.NewFolder("shell-plan-damaged-load"), "Load D"), quiet: true));
        shell.OpenConditions();
        shell.Conditions.NewDay();   // a day of the open load: its plans are looked up
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(shell.Plan.FileNote, shell.ConfirmTitle);
        Assert.True(shell.Plan.HasFileNote);
        shell.Answer("cancel");
        Assert.False(shell.ConfirmOpen);
        shell.Conditions.Close();
        shell.OpenPlan();   // not said again
        Assert.False(shell.ConfirmOpen);
        shell.Plan.Close();

        // the Import sheet first: its plan offer reads the file
        var other = TestHome.Shell();
        var bad = DamagedPlans("shell-plan-damaged-import");
        other.Plan.Store = () => bad;
        Assert.True(other.OpenPath(SaveLoad(TestHome.NewFolder("shell-plan-damaged-import-load"), "Load I"), quiet: true));
        var f = MeasureImportFixtures.Caldwell();
        other.Imports.Work = fn => Task.FromResult(fn());
        other.Imports.Post = a => a();
        other.OpenImport(f.Device, f.Files);
        Assert.True(other.Imports.IsOpen);
        await other.Imports.Reading;
        Assert.True(other.ConfirmOpen);
        Assert.Equal(other.Plan.FileNote, other.ConfirmTitle);
        other.Answer("cancel");
        Assert.False(other.ConfirmOpen);
        other.Imports.Close();
        other.OpenPlan();
        Assert.False(other.ConfirmOpen);
    }
}

/// <summary>The Caldwell fixture the import tests use, for the plan's import test.</summary>
static class MeasureImportFixtures
{
    public static (Grt.Core.Import.ImportDevice Device, string[] Files) Caldwell()
    {
        string dir = TestHome.NewFolder("plan-import-fixture");
        string p = Path.Combine(dir, "c.csv");
        File.WriteAllText(p, ImportFixtures.Caldwell);
        return (Grt.Core.Import.ImportDevice.Caldwell, [p]);
    }
}
