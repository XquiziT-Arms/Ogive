using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Paper;
using QRCoder;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>Paper. Ammo box labels on the common label sheets and label printer sizes, each with a
/// QR code that holds the load as plain text and never a link; the workup report (plan, ladder, stats, pressure signs,
/// photos, model estimate against measured) and binder pages (one load a page, a hole-punch margin), all vector PDFs on
/// A4 and Letter with a preview. Model figures are GMP's engine to the last digit; a late preview or model estimate never
/// lands in a closed sheet; the labels' details are a side file of their own.</summary>
[Collection("Language")]
public class Round32PaperTests
{
    static int _copies;

    static LoadSession OpenCopy(string? example = null)
    {
        string path = Path.Combine(TestHome.NewFolder("paper-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example ?? GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    static double[] Ladder(LoadSession s, int n = 4)
    {
        double kg = Simulation.Run(s.Doc.Snapshot(), s.Settings).ChargeKg;
        return Enumerable.Range(0, n).Select(i => kg * (0.94 + 0.02 * i)).ToArray();
    }

    /// <summary>A workup on the load with logged shots on the first two steps, signs on the second.</summary>
    static (WorkupFile File, Workup Workup) WorkupOn(LoadSession s, int steps = 4)
    {
        var f = new WorkupFile { Schema = WorkupStore.Schema };
        var w = WorkupStore.Add(f, LoadLinks.For(s)!, "Ladder one", "2026-12-01", "", Ladder(s, steps));
        foreach (var v in new double[] { 812.3, 815.9, 809.1, 818.4, 811.0 }) w.Strings[0].Shots.Add(new WorkupShot { VelocityMs = v, Note = "calm" });
        foreach (var v in new double[] { 826.0, 829.5, 824.1 }) w.Strings[1].Shots.Add(new WorkupShot { VelocityMs = v, Primer = Signs.Flattened, Ejector = v > 828 });
        w.Strings[1].Shots.Add(new WorkupShot { Bolt = Signs.Sticky });
        return (f, w);
    }

    sealed class Sheet : IDisposable
    {
        public readonly PaperViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public WorkupFile? Workups;
        public List<BinderSource> Sources = [];
        public Sheet(LoadSession? load, PaperKind kind = PaperKind.Labels, CardPaper paper = CardPaper.A4, bool sync = true)
        {
            Loc.Use("en");
            Load = load;
            Store = new SideStore(TestHome.NewFolder("paper-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Settings = () => Load?.Settings ?? new Grt.Engine.Settings();
            Vm.Today = () => new DateOnly(2026, 12, 6);
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.WorkupData = () => Workups;
            Vm.BinderLoads = () => Sources;
            Vm.MadeLine = "Ogive test";
            if (sync)
            {
                Vm.Post = a => a();
                Vm.RunWork = work => Task.FromResult(work());
            }
            Vm.Open(kind, UnitSet.Metric, paper);
        }
        public AmmoLabelFile Stored => SideStore.ReadOne(AmmoLabels.Kind, Store.PathOf(AmmoLabels.Name))!;
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    static readonly string[] Links =
    [
        "https://example.com/x", "http://a.b", "HTTPS://EXAMPLE.ORG", "www.example.com", "example.com", "mail@example.com",
        "mailto:me@x.org", "tel:+15551234", "WIFI:S:net;T:WPA;P:pw;;", "BEGIN:VCARD", "geo:47.1,8.5", "sms:12345", "ftp://h/x",
        "//host/path", "file:///etc/passwd", "javascript:alert(1)", "data:text/html,x", "bit.ly/abc", "x.co", "intent://scan",
        "smsto:1:hi", "MATMSG:TO:a@b.cd;", "market://details?id=x", "\\\\server\\share", "(https://x.y)", "«www.x.de»",
    ];

    // ── the QR code: plain text, never a link ────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_labels_QR_code_holds_the_load_as_plain_text_and_never_a_link()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var rnd = new Random(32);
        int coded = 0;
        for (int i = 0; i < 400; i++)
        {
            string Mix() => string.Join(" ", Enumerable.Range(0, rnd.Next(1, 4)).Select(_ => rnd.Next(3) == 0 ? Links[rnd.Next(Links.Length)] : "Lot" + rnd.Next(100)));
            var content = PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "06/12/2026", Mix(), Mix(), Mix(), true);
            string text = AmmoLabelText.QrText(content.QrLines);
            Assert.StartsWith(AmmoLabelText.Header, text);
            Assert.True(AmmoLabelText.IsPlain(text), text);
            Assert.True(text.Length <= AmmoLabelText.MaxQr);
            foreach (var bad in new[] { "://", "www.", "mailto:", "tel:", "WIFI:", "BEGIN:", "javascript:", "@example" })
                Assert.DoesNotContain(bad, text, StringComparison.OrdinalIgnoreCase);
            foreach (var link in Links) Assert.DoesNotContain(link, text, StringComparison.OrdinalIgnoreCase);
            if (AmmoLabelText.Matrix(text) != null) coded++;
        }
        Assert.Equal(400, coded);
        foreach (var link in Links)
        {
            Assert.True(AmmoLabelText.LooksLikeLink(link), link);
            Assert.Null(AmmoLabelText.Matrix(link));
            Assert.Equal(AmmoLabelText.Header, AmmoLabelText.QrText([("Note", link)]));
        }
        // a label's own words stay
        foreach (var plain in new[] { "Lot: 12", "12:30", "6.5 Creedmoor", "H4350", "41.5 gr", "2.800 in", "Tikka T3x", "6.5×55", "OAL 71,5 mm", "z. B.", "Bergara B-14" })
            Assert.Equal(plain, AmmoLabelText.NoLinks(plain));
        // Ordinary dotted and colon words a label prints stay in the code, so it matches the label's face
        foreach (var plain in new[] { "Win.Mag.", "7mm Rem.Mag", "Lapua.Scenar", "St.Marks", "OAL:2.800in", "Lot:A12", "300 Win.Mag. 190gr",
            "Nosler.BT", "Sierra.MK", "308.Win", "e.g.", "Hornady.ELD-X", "CBTO:2.210", "Note:fireformed" })
            Assert.Equal(plain, AmmoLabelText.NoLinks(plain));
        foreach (var link in new[] { "EXAMPLE.ORG", "Example.Com/x", "foo.bar.io", "shop.de", "go.win", "x.co.", "mailto:a", "Tel:123", "geo:1,2" })
            Assert.True(AmmoLabelText.LooksLikeLink(link), link);
        var face = AmmoLabelText.QrText([("Cartridge", "300 Win.Mag."), ("Note", "OAL:2.800in Lot:A12")]);
        Assert.Contains("300 Win.Mag.", face);
        Assert.Contains("OAL:2.800in Lot:A12", face);
        var qr = AmmoLabelText.QrText(PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "06/12/2026", "L-7", "Tikka", "", true).QrLines);
        Assert.Contains("\n" + Loc.T("Paper.Labels.Lot") + ": L-7", qr);
        Assert.Contains(PaperLoad.Of(s, UnitSet.Metric).Id.Powder, qr);
    }

    [Fact]
    public void The_QR_modules_are_QRCoders_own_and_never_print_too_small_to_scan_with_a_four_module_quiet_zone()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var lines = PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "06/12/2026", "Lot 7", "Tikka · Bartlein 26 in", "first box", true).QrLines;
        string text = AmmoLabelText.QrText(lines);
        var ours = AmmoLabelText.Matrix(text)!;
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M, forceUtf8: true);
        int core = 21 + 4 * (data.Version - 1), pad = (data.ModuleMatrix.Count - core) / 2;
        Assert.Equal(core, ours.GetLength(0));
        for (int y = 0; y < core; y++)
            for (int x = 0; x < core; x++)
                Assert.Equal(data.ModuleMatrix[y + pad][x + pad], ours[y, x]);
        // on every label size the code fits with its quiet zone (four modules a side, as the QR standard asks), modules no
        // smaller than the minimum, or is left off
        Assert.Equal(4, AmmoLabelText.QuietModules);
        foreach (var f in LabelFormats.All)
        {
            var fit = LabelsPdf.FitOf(new LabelSheet(s.Title, f, PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "06/12/2026", "Lot 7", "Tikka", "first box", true), 1, 0));
            if (fit.Qr is not { } q) continue;
            double moduleMm = fit.QrSide / (q.Size + 2 * AmmoLabelText.QuietModules) * 25.4 / 72;
            Assert.True(moduleMm >= AmmoLabelText.MinModuleMm - 1e-9, $"{f.Id}: {moduleMm:0.000} mm");
            Assert.True(AmmoLabelText.IsPlain(q.Text), f.Id);
            Assert.True(fit.QrX + fit.QrSide <= fit.Width + 1e-6 && fit.QrSide <= fit.Height + 1e-6, f.Id);
        }
        Assert.Contains(LabelFormats.All, f => LabelsPdf.FitOf(new LabelSheet("t", f, PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "", "", "", "", true), 1, 0)).Qr != null);
    }

    // ── label sizes ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_label_size_fits_its_page_and_the_labels_do_not_overlap()
    {
        Assert.Equal(LabelFormats.All.Count, LabelFormats.All.Select(f => f.Id).Distinct().Count());
        Assert.Contains(LabelFormats.All, f => f.IsLetterSheet);
        Assert.Contains(LabelFormats.All, f => f.Media == LabelMedia.Sheet && !f.IsLetterSheet);
        Assert.Contains(LabelFormats.All, f => f.Media == LabelMedia.Roll);
        foreach (var f in LabelFormats.All)
        {
            Assert.True(f.PerPage >= 1, f.Id);
            Assert.True(f.PitchXMm >= f.LabelWMm - 1e-9 && f.PitchYMm >= f.LabelHMm - 1e-9, f.Id);
            for (int i = 0; i < f.PerPage; i++)
            {
                var (x, y) = f.Corner(i);
                Assert.True(x >= -1e-9 && y >= -1e-9, $"{f.Id} {i}");
                Assert.True(x + f.LabelWMm <= f.PageWMm + 0.01 && y + f.LabelHMm <= f.PageHMm + 0.01, $"{f.Id} {i}");
            }
            Assert.Equal(0, LabelFormats.Pages(f, 0, 0));
            Assert.Equal(1, LabelFormats.Pages(f, f.PerPage, 0));
            Assert.Equal(2, LabelFormats.Pages(f, f.PerPage + 1, 0));
            if (f.PerPage > 1) Assert.Equal(2, LabelFormats.Pages(f, f.PerPage, 1));
            Assert.NotEmpty(LabelFormats.SizeText(f));
        }
        Assert.Equal("a4-21", LabelFormats.Or(null).Id);
        Assert.True(LabelFormats.Or("nonsense", letter: true).IsLetterSheet);
    }

    [Fact]
    public void A_labels_words_fit_it_on_every_size_and_in_every_language()
    {
        using var s = OpenCopy();
        foreach (var code in new[] { "en", "de", "fi", "ru", "ja" })
        {
            Loc.Use(code);
            var load = PaperLoad.Of(s, UnitSet.Metric);
            var content = PaperFacts.Label(load, s.Title, "06/12/2026", new string('W', AmmoLabels.MaxText), new string('M', AmmoLabels.MaxText), new string('g', AmmoLabels.MaxText), true);
            foreach (var f in LabelFormats.All)
            {
                var fit = LabelsPdf.FitOf(new LabelSheet(s.Title, f, content, 3, 0));
                Assert.True(fit.TextBottom <= fit.Height + 1e-6, $"{code} {f.Id}: {fit.TextBottom} > {fit.Height}");
                Assert.True(fit.TextRight <= fit.Width + 1e-6, $"{code} {f.Id}: {fit.TextRight} > {fit.Width}");
                Assert.True(fit.TextSize >= LabelsPdf.MinText - 1e-9, $"{code} {f.Id}");
                Assert.True(fit.Lines >= 1, $"{code} {f.Id}");
                if (fit.Qr != null) Assert.True(fit.TextRight <= fit.QrX + 1e-6, $"{code} {f.Id}: the words run into the code");
            }
        }
        Loc.Use("en");
    }

    /// <summary>(6): on the small office labels (5160 and 5163) a long powder name and a long bullet name
    /// are what gives way, never the charge or the bullet's weight.</summary>
    [Fact]
    public void A_long_powder_or_bullet_name_never_cuts_the_charge_or_the_weight()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var load = PaperLoad.Of(s, UnitSet.Imperial);
        load = load with
        {
            Id = load.Id with { Powder = "Shooters World Match Rifle (D073-06)", Bullet = "Berger Long Range Hybrid Target Match Grade" },
        };
        Assert.NotEmpty(load.Charge);
        Assert.NotEmpty(load.Weight);
        var content = PaperFacts.Label(load, s.Title, "06/12/2026", "Lot 7", "Tikka T3x · Bartlein 26 in", "first box", true);
        foreach (var id in new[] { "letter-30", "letter-10" })
        {
            var (texts, n) = LabelsPdf.PageTexts(new LabelSheet(s.Title, LabelFormats.Find(id)!, content, 1, 0), 0);
            Assert.Equal(1, n);
            Assert.Contains(texts, t => t.Contains(load.Charge, StringComparison.Ordinal));
            Assert.Contains(texts, t => t.Contains(load.Weight, StringComparison.Ordinal));
        }
        Loc.Use("en");
    }

    [Fact]
    public void A_sheet_prints_the_labels_asked_for_from_the_label_chosen_and_never_a_model_figure()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var f = LabelFormats.Find("a4-21")!;
        var content = PaperFacts.Label(PaperLoad.Of(s, UnitSet.Metric), s.Title, "06/12/2026", "Lot 7", "Tikka", "first box", true);
        var sheet = new LabelSheet(s.Title, f, content, 25, 5);
        Assert.Equal(2, LabelsPdf.PageCount(sheet));
        var (texts0, n0) = LabelsPdf.PageTexts(sheet, 0);
        var (_, n1) = LabelsPdf.PageTexts(sheet, 1);
        Assert.Equal(16, n0);
        Assert.Equal(9, n1);
        Assert.Contains(texts0, t => t.Contains("Lot 7"));
        var sim = Simulation.Run(s.Doc.Snapshot(), s.Settings);
        string speed = Format.Velocity(sim.Result.MuzzleVelocity, UnitSet.Metric), pressure = Format.Pressure(sim.Result.MaxPressure, UnitSet.Metric);
        foreach (var t in texts0.Concat(content.QrLines.Select(l => l.Value)))
        {
            Assert.DoesNotContain(" m/s", t);
            Assert.DoesNotContain(" bar", t);
            Assert.DoesNotContain("GRT", t);
            Assert.DoesNotContain("CUP", t);
        }
        Assert.DoesNotContain(content.Lines, l => l.Contains(speed) && l.Contains(pressure));
        var pdf = LabelsPdf.ToBytes(sheet);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.True(LabelsPdf.PagePng(sheet, 0, 300, TestContext.Current.CancellationToken).Length > 1000);
        // a label printer page is the label's own size
        var roll = new LabelSheet(s.Title, LabelFormats.Find("roll-62x29")!, content, 3, 0);
        Assert.Equal(3, LabelsPdf.PageCount(roll));
        Assert.Equal(1, LabelsPdf.PageTexts(roll, 2).Labels);
    }

    // ── the workup report ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_reports_model_estimates_and_stats_are_GMPs_to_the_last_digit()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var (_, w) = WorkupOn(s);
        var snap = s.Doc.Snapshot();
        var models = WorkupReport.Models(snap, s.Settings, WorkupReport.Masses(w), TestContext.Current.CancellationToken);
        var r = WorkupReport.Build(s, w, models, UnitSet.Metric, "Tikka · Bartlein 26 in", "Ladder plan", false, "made");
        Assert.Equal(w.Strings.Count, r.Rows.Count);
        string pUnit = Format.Label(UnitSet.Metric.Result(Quantity.Pressure));
        for (int i = 0; i < w.Strings.Count; i++)
        {
            var direct = Simulation.RunAt(snap, s.Settings, w.Strings[i].MassKg);
            Assert.Equal(Format.Velocity(direct.Result.MuzzleVelocity, UnitSet.Metric) + " " + r.SpeedUnit, r.Rows[i].ModelSpeed);
            Assert.Equal(Format.Pressure(direct.Result.MaxPressure, UnitSet.Metric) + " " + pUnit, r.Rows[i].ModelPressure);
            Assert.Equal(Status.Of(direct).Text, r.Rows[i].Status);
        }
        // the logged stats are GMP's ChargeStats
        var str = w.Strings[0];
        var gmp = ChargeStats.For(new Charge("", str.MassKg, "", true, str.Shots.Select(x => new Shot("", x.VelocityMs!.Value, 0, "")).ToList()), null)!;
        Assert.Equal(Loc.F("Workup.Stats", 5, Format.Velocity(gmp.Velocity.Avg, UnitSet.Metric), Format.Number(gmp.Velocity.Sd!.Value, 1), Format.Number(gmp.Velocity.Es, 0), r.SpeedUnit), r.Rows[0].Logged);
        // the model estimate beside the measured mean
        var c0 = r.Compare.First(c => c.MeanShown != null);
        var d0 = Simulation.RunAt(snap, s.Settings, str.MassKg);
        Assert.Equal(d0.Result.MuzzleVelocity, c0.ModelShown);
        Assert.Equal(gmp.Velocity.Avg, c0.MeanShown);
        Assert.Contains(Loc.T("Paper.Report.FromLog"), c0.Measured);
        // the plan, the pressure signs and the model estimate are named as such
        Assert.Contains(r.Summary, p => p.Value == "Ladder plan");
        Assert.Contains(r.Summary, p => p.Value == "Tikka · Bartlein 26 in");
        Assert.Contains(r.Strings, x => x.Shots.Any(l => l.Contains(Loc.T("Workup.Primer.flattened"))));
        Assert.StartsWith("Model estimate", r.ModelNote);
        Assert.Contains("model estimate", Loc.T("Paper.Report.ColModelSpeed"));
    }

    [Fact]
    public void The_report_and_binder_pages_fit_A4_and_Letter_in_every_language()
    {
        using var s = OpenCopy();
        var (_, w) = WorkupOn(s, 9);
        for (int i = 0; i < w.Strings.Count; i++) w.Strings[i].Note = string.Join(" ", Enumerable.Repeat("a long note about the string", 6));
        var snap = s.Doc.Snapshot();
        var models = WorkupReport.Models(snap, s.Settings, WorkupReport.Masses(w), TestContext.Current.CancellationToken);
        var sim = Simulation.Run(snap, s.Settings);
        foreach (var code in new[] { "en", "de", "fi", "ru", "el", "ja" })
        {
            Loc.Use(code);
            var r = WorkupReport.Build(s, w, models, UnitSet.Imperial, "Rifle · Barrel", "Plan", true, "made");
            var page = Binder.Page(s.Doc, s.Path!, s.Title, sim, UnitSet.Imperial, "Tikka · Bartlein 26 in", "Ladder one", "Gordon's Reloading Tool");
            foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            {
                var pages = WorkupReportPdf.Texts(r, paper);
                Assert.Equal(WorkupReportPdf.PageCount(r, paper), pages.Count);
                Assert.True(pages.Count >= 2, $"{code} {paper}: nine steps and their shots fill more than a page");
                foreach (var (texts, bottom, h) in pages)
                {
                    Assert.True(bottom <= h - PaperPages.FooterRoom + 1e-6, $"{code} {paper}: {bottom} past {h - PaperPages.FooterRoom}");
                    Assert.Contains(texts, t => t.Contains(Loc.T("Card.Stamp")) || t.Contains(r.MadeLine));
                    Assert.DoesNotContain(texts, t => Regex.IsMatch(t, @"\bGRT\b") || t.Contains("CUP"));
                }
                var all = pages.SelectMany(p => p.Texts).ToList();
                foreach (var key in new[] { "Paper.Report.Ladder", "Paper.Report.Signs", "Paper.Report.SimVsMeasured", "Paper.Report.Status" })
                    Assert.Contains(Loc.T(key), all);
                var (bt, bb, bh) = BinderPdf.Texts(page, paper);
                Assert.True(bb <= bh - PaperPages.FooterRoom + 1e-6, $"binder {code} {paper}: {bb}");
                Assert.Contains(bt, t => t.Contains(Loc.T("Card.Stamp")));
                Assert.Contains(bt, t => t.Contains("Gordon's Reloading Tool"));
                Assert.DoesNotContain(bt, t => Regex.IsMatch(t, @"\bGRT\b") || t.Contains("CUP"));
            }
        }
        Loc.Use("en");
    }

    // ── binder pages ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_binder_pages_model_estimate_is_GMPs_to_the_last_digit_and_the_margin_is_clear_for_the_punch()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var snap = s.Doc.Snapshot();
        var (wf, w) = WorkupOn(s);
        w.PickedKg = w.Strings[0].MassKg;
        var pages = PaperFacts.BinderPages([new BinderSource("tab:0", s.Path!, s.Title, snap)], s.Settings, UnitSet.Metric, null, wf, "Gordon's Reloading Tool", TestContext.Current.CancellationToken);
        var p = Assert.Single(pages);
        var sim = Simulation.Run(snap, s.Settings);
        var u = UnitSet.Metric;
        string V(Quantity q) => " " + Format.Label(u.Result(q));
        Assert.Contains((Loc.T("Paper.Binder.Velocity"), Format.MuzzleVelocity(sim.Result.MuzzleVelocity, u) + V(Quantity.Velocity)), p.Results);
        Assert.Contains((Loc.T("Canvas.PeakPressure"), Format.Pressure(sim.Result.MaxPressure, u) + V(Quantity.Pressure)), p.Results);
        Assert.Contains((Loc.T("Paper.Binder.Energy"), Format.Energy(sim.Result.MuzzleEnergy, u) + V(Quantity.Energy)), p.Results);
        Assert.Contains((Loc.T("Canvas.BarrelTime"), Format.Milliseconds(sim.Result.MuzzleTime) + " ms"), p.Results);
        if (sim.MaxAllowedBar > 0) Assert.Contains((Loc.T("Paper.Binder.OfLimit"), Format.OfLimit(sim.PressureRatio) + " %"), p.Results);
        Assert.Equal(Status.Of(sim).Text, p.Status);
        Assert.Contains(Loc.T("Shell.Model"), p.ModelLine);
        Assert.Contains(p.Record, r => r.Value.Contains("Ladder one") && r.Value.Contains(Format.Charge(w.PickedKg!.Value, u)));
        Assert.Contains(p.Inputs, i => i.Value == PaperLoad.Of(s, u).Id.Powder);
        // the punch margin: 25 mm, holes inside it, at the common spacings, on the page
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            double per = PaperPages.PerMm(paper);
            Assert.Equal(Binder.PunchMarginMm * per, BinderPdf.Left(paper), 9);
            Assert.True((Binder.HoleInsetMm + Binder.HoleMm / 2) * per < BinderPdf.Left(paper) - 10);
            var holes = BinderPdf.Holes(paper);
            Assert.Equal(paper == CardPaper.Letter ? 3 : 2, holes.Count);
            Assert.All(holes, y => Assert.InRange(y, PaperPages.Margin, PaperPages.PageH(paper) - PaperPages.Margin));
            Assert.Equal(paper == CardPaper.Letter ? 108 : 80, (holes[1] - holes[0]) / per * (paper == CardPaper.Letter ? 1 : 1), 6);
        }
        var bytes = BinderPdf.ToBytes(pages, CardPaper.Letter);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        // a load that does not open is left out, the others print
        var two = PaperFacts.BinderPages([new BinderSource("file:x", Path.Combine(TestHome.NewFolder("paper-missing"), "gone.grtload"), "Gone", null),
            new BinderSource("file:" + s.Path, s.Path!, s.Title, null)], s.Settings, u, null, null, "Gordon's Reloading Tool", TestContext.Current.CancellationToken);
        Assert.Single(two);
        Assert.Throws<OperationCanceledException>(() => PaperFacts.BinderPages([new BinderSource("tab:0", s.Path!, s.Title, snap)], s.Settings, u, null, null, "m", new CancellationToken(true)));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_label_change_is_one_undo_step_kept_in_its_own_side_file()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        Assert.True(vm.CanKeep);
        Assert.Equal("1", vm.CopiesText);
        Assert.Equal(AmmoLabelText.Date(EntryDates.Stored(new DateTime(2026, 12, 6)), Loc.Culture), vm.DateText);
        Assert.False(File.Exists(sheet.Store.PathOf(AmmoLabels.Name)));
        vm.LotText = "Lot 7";
        vm.CopiesText = "50";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var l = Assert.Single(sheet.Stored.Loads);
        Assert.Equal(("Lot 7", 50, "2026-12-06"), (l.Lot, l.Copies, l.Date));
        Assert.Equal(50, vm.LabelsShown!.Count);
        vm.Undo();
        Assert.Empty(sheet.Stored.Loads);
        vm.Redo();
        Assert.Equal("Lot 7", sheet.Stored.Loads[0].Lot);
        // a copy count that does not read stays marked and keeps the sheet open
        vm.CopiesText = "lots";
        Assert.True(vm.CopiesBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.CopiesText = "2";
        vm.ChooseFormatCommand.Execute(vm.Formats.First(f => f.Id == "letter-30"));
        Assert.Equal("letter-30", sheet.Stored.Format);
        Assert.Equal(2, sheet.Stored.Loads[0].Copies);
        vm.WithQr = false;
        Assert.False(sheet.Stored.Qr);
        Assert.False(vm.LabelsShown!.Label.Qr);
        vm.Close();
        Assert.False(vm.IsOpen);
        // the load file itself is never written
        Assert.Equal(File.ReadAllBytes(GmpLoads.Path_(GmpLoads.Examples[0])), File.ReadAllBytes(sheet.Load!.Path!));
    }

    [Fact]
    public void The_lot_is_the_brass_lot_the_load_uses_on_the_labels_and_the_workup_report()
    {
        using var sheet = new Sheet(OpenCopy(), sync: true);
        var s = sheet.Load!;
        var link = LoadLinks.For(s)!;
        var brass = new BrassFile();
        var lot = new BrassLot { Id = BrassLots.NewId(), Name = "Lapua 2025 A", Count = 100 };
        brass.Lots.Add(lot);
        brass.Lots.Add(new BrassLot { Id = BrassLots.NewId(), Name = "Other brass", Count = 50 });
        BrassLots.Use(brass, lot.Id, link);
        sheet.Vm.BrassData = () => brass;
        var (wf, _) = WorkupOn(s);
        sheet.Workups = wf;
        sheet.Vm.Open(PaperKind.Labels, UnitSet.Metric, CardPaper.A4);
        Assert.Equal("Lapua 2025 A", sheet.Vm.LotText);
        Assert.Equal(Loc.T("Cases.PcdLot"), Loc.T("Paper.Labels.Lot"));
        Assert.Contains(sheet.Vm.LabelsShown!.Label.Lines, l => l.Contains("Lapua 2025 A"));
        sheet.Vm.Open(PaperKind.Report, UnitSet.Metric, CardPaper.A4);
        Assert.Contains((Loc.T("Paper.Labels.Lot"), "Lapua 2025 A"), sheet.Vm.ReportShown!.Summary);
        // a load with no brass lot: no lot line
        brass.Uses.Clear();
        sheet.Vm.Open(PaperKind.Report, UnitSet.Metric, CardPaper.A4);
        Assert.DoesNotContain(sheet.Vm.ReportShown!.Summary, p => p.Label == Loc.T("Paper.Labels.Lot"));
    }

    [Fact]
    public void Without_a_saved_load_the_labels_print_and_nothing_is_kept()
    {
        using (var none = new Sheet(null))
        {
            Assert.False(none.Vm.HasLoad);
            Assert.Equal(Loc.T("Paper.NoLoad"), none.Vm.LoadText);
            Assert.Null(none.Vm.LabelsShown);
        }
        using var unsaved = new Sheet(LoadSession.New());
        var vm = unsaved.Vm;
        Assert.True(vm.HasLoad);
        Assert.False(vm.CanKeep);
        Assert.Equal(Loc.T("Paper.LoadNotSaved"), vm.LoadText);
        vm.LotText = "Lot 9";
        vm.CopiesText = "4";
        Assert.True(vm.Commit());
        Assert.Equal(4, vm.LabelsShown!.Count);
        Assert.Contains(vm.LabelsShown.Label.Lines, l => l.Contains("Lot 9"));
        Assert.False(vm.HasDraft);
        vm.Close();
        Assert.False(File.Exists(unsaved.Store.PathOf(AmmoLabels.Name)));
    }

    [Fact]
    public void The_report_shows_the_newest_workup_and_the_binder_prints_the_loads_left_ticked()
    {
        var s = OpenCopy();
        using var sheet = new Sheet(s, PaperKind.Report);
        var (wf, _) = WorkupOn(s);
        var second = WorkupStore.Add(wf, LoadLinks.For(s)!, "Second", "2026-12-05", "", Ladder(s, 2));
        sheet.Workups = wf;
        var other = OpenCopy(GmpLoads.Examples[1]);
        sheet.Sources = [new BinderSource("tab:0", s.Path!, s.Title, s.Doc.Snapshot()), new BinderSource("file:" + other.Path, other.Path!, other.Title, null)];
        var vm = sheet.Vm;
        vm.Close();
        vm.Open(PaperKind.Report, UnitSet.Metric, CardPaper.A4);
        Assert.True(vm.HasWorkups);
        Assert.Equal(2, vm.WorkupChoices.Count);
        Assert.Equal(second.Id, vm.SelectedWorkup);
        Assert.Equal(Loc.F("Paper.Report.Heading", "Second"), vm.ReportShown!.Title);
        vm.ChooseWorkupCommand.Execute(vm.WorkupChoices[0]);
        Assert.Equal(Loc.F("Paper.Report.Heading", "Ladder one"), vm.ReportShown!.Title);
        Assert.True(vm.UsesPaper);
        vm.UseLetterCommand.Execute(null);
        Assert.Equal(CardPaper.Letter, vm.Paper);
        vm.ShowBinderCommand.Execute(null);
        Assert.Equal(2, vm.BinderShown.Count);
        vm.ToggleBinderCommand.Execute(vm.BinderChoices[1]);
        Assert.Single(vm.BinderShown);
        Assert.False(vm.BinderChoices[1].On);
        vm.ToggleBinderCommand.Execute(vm.BinderChoices[0]);
        Assert.Empty(vm.BinderShown);
        other.Dispose();
    }

    /// <summary>Runs the held work as the background would, after the sheet closed: closing cancels it, so it may throw.</summary>
    static void Finish(TaskCompletionSource<object?> gate, Func<object?> work)
    {
        try { gate.SetResult(work()); }
        catch (OperationCanceledException e) { gate.SetCanceled(e.CancellationToken); }
    }

    [Fact]
    public async Task A_late_model_estimate_or_preview_never_lands_in_a_closed_sheet()
    {
        var s = OpenCopy();
        var gate = new TaskCompletionSource<object?>();
        Func<object?>? pending = null;
        var posted = new List<Action>();
        using var sheet = new Sheet(s, PaperKind.Labels, sync: false);
        var vm = sheet.Vm;
        vm.Close();
        sheet.Workups = WorkupOn(s).File;
        sheet.Sources = [new BinderSource("tab:0", s.Path!, s.Title, s.Doc.Snapshot())];
        vm.RunWork = work => { pending = work; return gate.Task; };
        vm.Post = posted.Add;
        // the report: GMP's engine still running as the sheet closes
        vm.Open(PaperKind.Report, UnitSet.Metric, CardPaper.A4);
        Assert.NotNull(pending);
        Assert.Equal(Loc.T("Paper.Working"), vm.ReportText);
        vm.Close();
        Finish(gate, pending!);
        await vm.Building.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        foreach (var a in posted.ToList()) a();
        Assert.False(vm.IsOpen);
        Assert.Null(vm.ReportShown);
        Assert.Null(vm.PagePicture);
        // the binder, the same
        posted.Clear(); pending = null; gate = new TaskCompletionSource<object?>();
        vm.Open(PaperKind.Binder, UnitSet.Metric, CardPaper.A4);
        Assert.NotNull(pending);
        vm.Close();
        Finish(gate, pending!);
        await vm.Building.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        foreach (var a in posted.ToList()) a();
        Assert.Empty(vm.BinderShown);
        // a label preview drawn after the sheet closed
        posted.Clear();
        vm.Open(PaperKind.Labels, UnitSet.Metric, CardPaper.A4);
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        vm.Close();
        foreach (var a in posted.ToList()) a();
        Assert.Null(vm.PagePicture);
        // and drawn while open, it lands
        posted.Clear();
        vm.Open(PaperKind.Labels, UnitSet.Metric, CardPaper.A4);
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        foreach (var a in posted.ToList()) a();
        Assert.NotNull(vm.PagePicture);
        vm.Close();
    }

    [Fact]
    public void The_shell_lists_the_paper_sheets_and_closes_them_with_the_others()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        foreach (var key in new[] { "Paper.LabelsAction", "Paper.ReportAction", "Paper.BinderAction" })
        {
            shell.ShowPalette();
            shell.Palette.Query = Loc.T(key);
            shell.Palette.Items.First(i => i.Title == Loc.T(key)).Run();
            Assert.True(shell.PaperSheet.IsOpen, key);
            Assert.True(shell.AnyOverlay);
            Assert.True(shell.Escape());
            Assert.False(shell.PaperSheet.IsOpen, key);
        }
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_paper_words_give_no_advice_and_are_in_every_language()
    {
        var banned = new Regex(@"\b(safe|safely|best|recommend\w*|optimal|ideal|suggest\w*|should)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var mine = en.Where(e => e.Key.StartsWith("Paper.")).ToList();
        Assert.True(mine.Count > 100);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.False(Regex.IsMatch(v, @"\bGRT\b"), k);
        }
        Assert.Contains("not load advice", en["Paper.NotAdvice"]);
        Assert.Contains("model estimate", en["Paper.NotAdvice"]);
        Assert.Contains("model estimate", en["Paper.Report.ColModelSpeed"]);
        Assert.Contains("model estimate", en["Paper.Report.ColModelPressure"]);
        Assert.Equal("Model estimate", en["Paper.Binder.Model"]);
        Assert.Contains("plain text", en["Paper.Labels.Qr"]);
        Assert.Contains("never a link", en["Paper.Labels.QrTip"]);
        // the keys are one unbroken block (other blocks may follow it)
        var order = File.ReadAllLines(Path.Combine(dir, "en.json")).Select(l => Regex.Match(l, "^\\s*\"([^\"]+)\"").Groups[1].Value).Where(k => k.Length > 0).ToList();
        int first = order.FindIndex(k => k.StartsWith("Paper."));
        int end = order.IndexOf("Store.Kind." + AmmoLabels.Name);
        Assert.True(first >= 0 && end > first, "the Paper keys are there");
        Assert.True(order.Skip(first).Take(end - first + 1).All(k => k.StartsWith("Paper.") || k == "Store.Kind." + AmmoLabels.Name), "the Paper keys are one block");
        Assert.DoesNotContain(order.Skip(end + 1), k => k.StartsWith("Paper.", StringComparison.Ordinal));
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, v) in mine)
            {
                Assert.True(t.ContainsKey(k), $"{Path.GetFileName(file)}: {k}");
                Assert.False(Regex.IsMatch(t[k], @"\bGRT\b"), $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("CUP", t[k]);
                if (!file.EndsWith("en.json") && v.Length > 30) Assert.True(t[k] != v, $"{Path.GetFileName(file)}: {k} is not translated");
            }
            Assert.True(t.ContainsKey("Store.Kind." + AmmoLabels.Name), file);
        }
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
