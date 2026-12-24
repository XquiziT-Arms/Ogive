using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;
using Ogive.Features.Trust;
using Xunit;

namespace Ogive.Tests;

/// <summary>The trust badge. Built only from the load's own measured sheets (GMP's Chrono vs Sim) and
/// plain checks of GMP's result, read as GMP gives them (<see cref="BatchRow.Of"/>); the load is never changed and nothing
/// is written. Measured sheets here are MADE UP.</summary>
[Collection("Language")]
public sealed class W51TrustTests
{
    const double Grain = 64.79891e-6;
    static int _copies;

    static LoadSession OpenCopy(string? example = null)
    {
        string path = Path.Combine(TestHome.NewFolder("trust-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example ?? GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    /// <summary>A measured sheet of charges at the given offsets (grains) from the load's own, five shots each, their mean
    /// the model's own velocity at that charge times <paramref name="scale"/>.</summary>
    static void AddSheet(LoadSession s, double[] offsetsGr, double scale = 1)
    {
        double loadKg = LoadEdit.GetBase(s.Doc, Fields.Charge);
        Assert.True(loadKg > 0);
        long id = Measurements.NewSheet(s.Doc, "W51 trust");
        foreach (double gr in offsetsGr)
        {
            double kg = loadKg + gr * Grain;
            double v = Simulation.RunAt(s.Doc.Snapshot(), s.Settings, kg).Result.MuzzleVelocity * scale;
            int c = Measurements.AddCharge(s.Doc, id);
            Assert.True(Measurements.SetChargeMass(s.Doc, id, c, kg));
            Assert.True(Measurements.AddShots(s.Doc, id, c, new[] { -1.0, -0.5, 0, 0.5, 1 }.Select(o => (v + o, (double?)null)).ToList()));
        }
    }

    static TrustReport Report(LoadSession s, TrustCalibration calibration = TrustCalibration.Unknown) =>
        TrustCheck.Run(s.Doc.Snapshot(), s.RunNow(), s.Settings, calibration, TestContext.Current.CancellationToken);

    static TrustReason Of(TrustReport r, TrustKind kind) => r.Reasons.Single(x => x.Kind == kind);

    // ── GMP first ───────────────────────────────────────────────────────────────────────────────────────────────

    public static IEnumerable<TheoryDataRow<string>> Loads() => GmpLoads.Examples.Select(n => new TheoryDataRow<string>(n));

    [Theory]
    [MemberData(nameof(Loads))]
    public void The_plain_checks_read_GMPs_result_as_GMP_gives_it(string name)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var settings = new Settings();
        var sim = Simulation.Run(doc, settings);
        var report = TrustCheck.Run(doc, sim, settings, TrustCalibration.Unknown, TestContext.Current.CancellationToken);
        if (!sim.HasNumbers || !(sim.Result.MuzzleVelocity > 0)) { Assert.Same(TrustReport.Empty, report); return; }

        var row = BatchRow.Of(sim.Result, sim.ChargeKg);
        Assert.Equal(sim.ChargeKg, report.ChargeKg);
        var fill = Of(report, TrustKind.Compressed);
        Assert.Equal(row.LoadRatio, fill.A);
        Assert.Equal(row.ChargeTooHigh ? "TooHigh" : row.LoadRatio > 1 ? "Yes" : "No", fill.Case);
        var unburnt = Of(report, TrustKind.Unburnt);
        Assert.Equal(row.Burnt, unburnt.A);
        Assert.Equal(row.BurnoutInBarrel ? "No" : "Yes", unburnt.Case);
        if (row.BurnoutInBarrel)
            Assert.Equal(row.BurnoutM / sim.Result.Points[^1].xp, Of(report, TrustKind.Burnout).A);
        else Assert.DoesNotContain(report.Reasons, x => x.Kind == TrustKind.Burnout);
        // the example's own measured sheets: without one it is not yet backed; the calibration is left out when unknown
        var charges = Measurements.Sheets(new LoadDocument(new XDocument(doc))).SelectMany(x => x.Charges).ToList();
        int rows = ChronoVsSim.Usable(charges) ? ChronoVsSim.Compute(doc, settings, charges, TestContext.Current.CancellationToken).Rows.Count : 0;
        Assert.Equal(rows == 0, report.Level == TrustLevel.NotYet);
        Assert.Equal(rows == 0 ? "None" : "Some", Of(report, TrustKind.Shots).Case);
        if (report.Level == TrustLevel.Backed) Assert.Equal(0, report.Weakening);
        Assert.DoesNotContain(report.Reasons, x => x.Kind == TrustKind.Calibration);
    }

    [Fact]
    public void The_model_speeds_are_GMPs_Chrono_vs_Sim_rows()
    {
        using var s = OpenCopy();
        AddSheet(s, [-1, 0, 1], scale: 1.004);
        var report = Report(s);
        var charges = Measurements.Sheets(s.Doc).SelectMany(x => x.Charges).ToList();
        var cvs = ChronoVsSim.Compute(s.Doc.Snapshot(), s.Settings, charges, TestContext.Current.CancellationToken);
        var nearest = cvs.Rows.MinBy(r => Math.Abs(r.ChargeKg - report.ChargeKg))!;
        var agree = Of(report, TrustKind.Agree);
        Assert.Equal(nearest.ChargeKg, agree.A);
        Assert.Equal(Math.Abs(nearest.DiffMs!.Value), agree.B);
        Assert.Equal(Math.Abs(nearest.DiffMs!.Value) / nearest.MeasuredMs, agree.C);
        Assert.Equal(cvs.Matched, agree.Count);
        var shots = Of(report, TrustKind.Shots);
        Assert.Equal(cvs.Rows.Count, shots.Count);
        Assert.Equal(cvs.Rows.Sum(r => r.Shots), shots.Count2);
        Assert.Equal(ObtAutoFit.TolerancePercent / 100, TrustCheck.CloseShare);
    }

    // ── levels and reasons ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Shots_at_the_charge_that_agree_back_the_estimate()
    {
        using var s = OpenCopy();
        AddSheet(s, [-0.5, 0, 0.5]);
        var report = Report(s, TrustCalibration.Calibrated);
        Assert.Equal("Near", Of(report, TrustKind.Distance).Case);
        Assert.Equal("Close", Of(report, TrustKind.Agree).Case);
        Assert.Equal(TrustTone.Backs, Of(report, TrustKind.Calibration).Tone);
        if (report.Weakening == 0) Assert.Equal(TrustLevel.Backed, report.Level);
        else Assert.Equal(TrustLevel.Partly, report.Level);   // a plain check of the example itself weakens it
    }

    [Fact]
    public void Far_or_disagreeing_shots_and_no_calibration_weaken_it()
    {
        using var s = OpenCopy();
        AddSheet(s, [-6, -5], scale: 0.97);
        var report = Report(s, TrustCalibration.None);
        Assert.Equal("Above", Of(report, TrustKind.Distance).Case);
        Assert.Equal(TrustTone.Weakens, Of(report, TrustKind.Distance).Tone);
        Assert.Equal("Faster", Of(report, TrustKind.Agree).Case);   // the model is faster than the chronograph
        Assert.Equal(TrustTone.Weakens, Of(report, TrustKind.Calibration).Tone);
        Assert.Equal(TrustLevel.Partly, report.Level);
        Assert.True(report.Weakening >= 3);

        using var t = OpenCopy();
        AddSheet(t, [4, 5], scale: 1.03);
        var high = Report(t);
        Assert.Equal("Below", Of(high, TrustKind.Distance).Case);
        Assert.Equal("Slower", Of(high, TrustKind.Agree).Case);

        using var g = OpenCopy();
        AddSheet(g, [-3, 3]);
        Assert.Equal("Gap", Of(Report(g), TrustKind.Distance).Case);
        using var b = OpenCopy();
        AddSheet(b, [-1.5, 3]);
        Assert.Equal("Between", Of(Report(b), TrustKind.Distance).Case);
    }

    [Fact]
    public void A_charge_without_a_speed_is_not_a_shot()
    {
        using var s = OpenCopy();
        long id = Measurements.NewSheet(s.Doc, "W51 empty");
        int c = Measurements.AddCharge(s.Doc, id);
        Measurements.SetChargeMass(s.Doc, id, c, LoadEdit.GetBase(s.Doc, Fields.Charge));
        var report = Report(s);
        Assert.Equal(TrustLevel.NotYet, report.Level);
        Assert.Equal(TrustTone.Weakens, Of(report, TrustKind.Shots).Tone);
        Assert.Equal(TrustLink.Measured, Of(report, TrustKind.Shots).Link);
    }

    [Fact]
    public void A_result_without_numbers_has_no_badge()
    {
        using var s = OpenCopy();
        LoadEdit.SetBase(s.Doc, Fields.Charge, 0);
        Assert.Same(TrustReport.Empty, Report(s));
        Assert.Equal(TrustLevel.None, TrustReport.Empty.Level);
    }

    [Fact]
    public void Each_calibration_case_has_its_tone_and_link()
    {
        using var s = OpenCopy();
        var expect = new Dictionary<TrustCalibration, (TrustTone, TrustLink)>
        {
            [TrustCalibration.Fitted] = (TrustTone.Backs, TrustLink.BurnRate),
            [TrustCalibration.Calibrated] = (TrustTone.Backs, TrustLink.Calibration),
            [TrustCalibration.OwnBa] = (TrustTone.Info, TrustLink.BurnRate),
            [TrustCalibration.OwnEntry] = (TrustTone.Info, TrustLink.Calibration),
            [TrustCalibration.Bnp1None] = (TrustTone.Weakens, TrustLink.BurnRate),
            [TrustCalibration.None] = (TrustTone.Weakens, TrustLink.Calibration),
        };
        var sim = s.RunNow();
        foreach (var (c, (tone, link)) in expect)
        {
            var r = Of(TrustCheck.Run(s.Doc.Snapshot(), sim, s.Settings, c, TestContext.Current.CancellationToken), TrustKind.Calibration);
            Assert.Equal((tone, link, c.ToString()), (r.Tone, r.Link, r.Case));
        }
    }

    [Fact]
    public void The_calibration_is_read_from_the_powders_name_the_user_database_and_BNP1s_store()
    {
        using var s = OpenCopy();
        var user = new UserDb(TestHome.NewFolder("trust-userdb"));
        Assert.Equal(TrustCalibration.None, TrustCheck.CalibrationOf(s.Doc, false, null, user));
        var powder = BurnRate.Powder(s.Doc)!;
        Assert.Equal(TrustCalibration.Calibrated, TrustCheck.CalibrationOf(Renamed(s, powder.Name + " (calibrated 2026-12-07)"), false, null, user));
        Assert.Equal(TrustCalibration.Calibrated, TrustCheck.CalibrationOf(Renamed(s, powder.Name + " (fitted 2026-12-07)"), false, null, user));
        // BNP1 without a store, or with a store that holds nothing of the user's
        Assert.Equal(TrustCalibration.Bnp1None, TrustCheck.CalibrationOf(s.Doc, true, null, user));
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("trust-store"), "bnp1-powders.json"));
        Assert.Equal(TrustCalibration.Bnp1None, TrustCheck.CalibrationOf(s.Doc, true, store, user));
        // a load without a powder
        Assert.Equal(TrustCalibration.Unknown, TrustCheck.CalibrationOf(Renamed(s, ""), false, null, user));
        Assert.Equal(TrustCalibration.Unknown, TrustCheck.CalibrationOf(Renamed(s, ""), true, null, user));
    }

    static LoadDocument Renamed(LoadSession s, string name)
    {
        var doc = new LoadDocument(s.Doc.Snapshot());
        doc.Set("propellant", "pname", name);
        return doc;
    }

    // ── read only ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_badge_never_changes_the_load_or_the_result()
    {
        using var s = OpenCopy();
        AddSheet(s, [-1, 0, 1]);
        var sim = s.RunNow();
        double v = sim.Result.MuzzleVelocity, p = sim.Result.MaxPressure;
        string before = s.Doc.Snapshot().ToString();
        bool changed = s.Doc.Changed;
        TrustCheck.Run(s.Doc.Snapshot(), sim, s.Settings, TrustCalibration.None, TestContext.Current.CancellationToken);
        TrustCheck.CalibrationOf(s.Doc, false, null, null);
        Assert.Equal(before, s.Doc.Snapshot().ToString());
        Assert.Equal(changed, s.Doc.Changed);
        Assert.Equal(v, sim.Result.MuzzleVelocity);
        Assert.Equal(p, sim.Result.MaxPressure);
    }

    [Fact]
    public async Task A_late_result_for_an_older_load_state_is_dropped()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var gate = new TaskCompletionSource<TrustReport>();
        var vm = new TrustViewModel { CurrentLoad = () => s, Store = () => null, User = () => null };
        vm.Work = _ => gate.Task;
        vm.Refresh(s.RunNow());
        var late = vm.Working;
        // the load changes before the first answer lands; the next run's answer is the one shown
        AddSheet(s, [0]);
        vm.Work = f => Task.FromResult(f());
        vm.Refresh(s.RunNow());
        var shown = vm.Report;
        Assert.NotEqual(TrustLevel.None, shown.Level);
        gate.SetResult(new TrustReport(TrustLevel.Backed, [], 1));
        await late;
        Assert.Same(shown, vm.Report);
    }

    [Fact]
    public async Task A_failed_check_shows_no_badge_and_never_throws()
    {
        Loc.Use("en");
        using var s = OpenCopy();
        var vm = new TrustViewModel { CurrentLoad = () => s, Store = () => null, User = () => null, Work = _ => Task.FromException<TrustReport>(new InvalidOperationException("test")) };
        vm.Refresh(s.RunNow());
        await vm.Working;
        Assert.False(vm.HasBadge);
    }

    // ── the sheet in the shell ──────────────────────────────────────────────────────────────────────────────────

    static ShellViewModel ShellWithLoad()
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        shell.Trust.Work = f => Task.FromResult(f());
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Session!.RunNow();
        return shell;
    }

    [Fact]
    public void The_sheet_opens_from_the_search_box_and_closes_with_Escape()
    {
        using var shell = ShellWithLoad();
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Trust.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Trust.Title")).Run();
        Assert.True(shell.Trust.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.Trust.HasBadge);
        Assert.Equal(TrustLevel.NotYet, shell.Trust.Level);
        Assert.Equal(Loc.T("Trust.Chip.NotYet"), shell.Trust.ChipText);
        Assert.NotEmpty(shell.Trust.Items);
        Assert.All(shell.Trust.Items, i => { Assert.NotEmpty(i.Title); Assert.NotEmpty(i.Why); Assert.DoesNotContain("{", i.Why); });
        Assert.True(shell.Escape());
        Assert.False(shell.Trust.IsOpen);
    }

    [Fact]
    public void Without_a_load_the_sheet_says_so()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.Trust.Work = f => Task.FromResult(f());
        if (shell.Session != null) return;   // the test home opened a load
        shell.OpenTrust();
        Assert.True(shell.Trust.IsOpen);
        Assert.False(shell.Trust.HasBadge);
        Assert.Equal(Loc.T("Trust.NoLoad"), shell.Trust.Status);
        shell.Trust.Close();
    }

    [Fact]
    public void Each_link_closes_the_sheet_and_goes_to_its_place()
    {
        using var shell = ShellWithLoad();
        shell.OpenTrust();
        var shots = shell.Trust.Items.First(i => i.Reason.Kind == TrustKind.Shots);
        Assert.True(shots.HasLink);
        Assert.Equal(Loc.T("Trust.Go.Measured"), shots.LinkText);
        shots.GoCommand.Execute(null);
        Assert.False(shell.Trust.IsOpen);
        Assert.Equal(Page.Measured, shell.Page);
        Assert.True(shell.Measure.ShowStats);

        shell.Page = Page.Canvas;
        shell.OpenTrust();
        var fill = shell.Trust.Items.First(i => i.Reason.Kind == TrustKind.Compressed);
        Assert.Equal(Loc.F("Trust.Go.Lesson", Loc.T("Lessons.fill.Title")), fill.LinkText);
        fill.GoCommand.Execute(null);
        Assert.False(shell.Trust.IsOpen);
        Assert.True(shell.Lessons.IsOpen);
        shell.Lessons.Close();
    }

    [Fact]
    public void A_run_of_the_load_updates_the_badge()
    {
        using var shell = ShellWithLoad();
        shell.OpenTrust();
        shell.Trust.Close();
        Assert.Equal(TrustLevel.NotYet, shell.Trust.Level);
        double kg = LoadEdit.GetBase(shell.Session!.Doc, Fields.Charge);
        long id = Measurements.NewSheet(shell.Session.Doc, "W51 shell");
        int c = Measurements.AddCharge(shell.Session.Doc, id);
        Measurements.SetChargeMass(shell.Session.Doc, id, c, kg);
        Measurements.AddShots(shell.Session.Doc, id, c, [(800, null), (801, null), (799, null)]);
        shell.Trust.Refresh(shell.Session.RunNow());
        Assert.NotEqual(TrustLevel.NotYet, shell.Trust.Level);
        Assert.Contains(shell.Trust.Report.Reasons, r => r.Kind == TrustKind.Distance && r.Case == "Near");
    }

    // ── the words ───────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_language_has_the_trust_words_in_one_block_with_the_same_placeholders_and_no_advice_CUP_or_GRT()
    {
        string dir = LangDir();
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(dir, "en.json")))!;
        static bool Mine(string k) => k.StartsWith("Trust.", StringComparison.Ordinal);
        var keys = en.Keys.SkipWhile(k => !Mine(k)).TakeWhile(Mine).ToList();
        Assert.Equal(59, keys.Count);
        Assert.DoesNotContain(en.Keys.SkipWhile(k => !Mine(k)).Skip(keys.Count), Mine);
        Assert.DoesNotContain(keys, k => Regex.IsMatch(en[k], @"\b(safe|unsafe|best|recommend\w*|optimal|ideal|should)\b", RegexOptions.IgnoreCase));
        Assert.Contains("model estimate", en["Trust.NotAdvice"], StringComparison.Ordinal);
        Assert.EndsWith(": {0}", en["Trust.ChipSpoken"], StringComparison.Ordinal);
        // every Trust key the code and the sheet use is there, and every case a reason can carry has its words
        string src = Path.GetDirectoryName(dir)!;
        var used = Directory.GetFiles(src, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\"(Trust\\.[A-Za-z.]+)\"").Select(m => m.Groups[1].Value)).Where(k => !k.EndsWith('.')).Distinct();
        Assert.All(used, k => Assert.True(en.ContainsKey(k), k));
        foreach (var kind in Enum.GetValues<TrustKind>()) Assert.True(en.ContainsKey($"Trust.{kind}.Title"), kind.ToString());
        foreach (var c in Enum.GetValues<TrustCalibration>().Where(c => c != TrustCalibration.Unknown)) Assert.True(en.ContainsKey($"Trust.Calibration.{c}"), c.ToString());
        foreach (var l in new[] { TrustLink.Measured, TrustLink.ChronoVsSim, TrustLink.Calibration, TrustLink.BurnRate }) Assert.True(en.ContainsKey($"Trust.Go.{l}"), l.ToString());
        foreach (var t in Enum.GetValues<TrustTone>()) Assert.True(en.ContainsKey($"Trust.Tone.{t}"), t.ToString());
        foreach (var l in Enum.GetValues<TrustLevel>().Where(l => l != TrustLevel.None))
            Assert.True(en.ContainsKey($"Trust.Level.{l}") && en.ContainsKey($"Trust.Chip.{l}") && en.ContainsKey($"Trust.Summary.{l}"), l.ToString());

        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            var order = lang.Keys.ToList();
            Assert.Equal(keys, order.Skip(order.IndexOf(keys[0])).Take(keys.Count));
            foreach (var k in keys)
            {
                Assert.Equal(Regex.Matches(en[k], @"\{\d\}").Select(m => m.Value).Order(), Regex.Matches(lang[k], @"\{\d\}").Select(m => m.Value).Order());
                Assert.False(Regex.IsMatch(lang[k], @"\b(GRT|CUP)\b"), $"{file} {k}");
            }
            if (!file.EndsWith("en.json", StringComparison.Ordinal))
            {
                Assert.NotEqual(en["Trust.Intro"], lang["Trust.Intro"]);
                Assert.NotEqual(en["Trust.NotAdvice"], lang["Trust.NotAdvice"]);
            }
        }
    }

    [Fact]
    public void Every_reason_reads_in_every_language_without_a_raw_key_or_placeholder()
    {
        using var s = OpenCopy();
        AddSheet(s, [-1, 0, 1], scale: 1.01);
        var report = Report(s, TrustCalibration.None);
        try
        {
            foreach (var code in Loc.Languages.Select(l => l.Code))
            {
                Loc.Use(code);
                foreach (var r in report.Reasons)
                {
                    string why = TrustWords.Why(r, UnitSet.Metric), title = TrustWords.Title(r);
                    Assert.DoesNotContain("{", why);
                    Assert.False(why.StartsWith("Trust.", StringComparison.Ordinal), $"{code} {r.Kind}.{r.Case}");
                    Assert.False(title.StartsWith("Trust.", StringComparison.Ordinal), $"{code} {r.Kind}");
                }
                Assert.False(TrustWords.Summary(report).StartsWith("Trust.", StringComparison.Ordinal), code);
            }
        }
        finally { Loc.Use("en"); }
    }

    // ── (10): the rifle well ahead of the model ─────────────────────────────────────────────────

    [Theory]
    [InlineData(1.06, true)]     // 6 % ahead (the reviewed 25 Sherman MEGA): the caution
    [InlineData(1.025, true)]    // just past 2 %
    [InlineData(1.015, false)]   // ahead, but by less than 2 %
    [InlineData(1.0, false)]     // the model agrees
    [InlineData(0.94, false)]    // the model is faster than the rifle
    public void A_rifle_well_ahead_of_the_model_is_said_beside_the_pressure(double scale, bool caution)
    {
        Loc.Use("en");
        using var s = OpenCopy();
        AddSheet(s, [-1, 0, 1], scale);
        var report = Report(s);
        Assert.Equal(caution, report.RifleAhead);
        // the same rows as Chrono vs Sim: the mean over the comparable charges
        var charges = Measurements.Sheets(s.Doc).SelectMany(x => x.Charges).ToList();
        var rows = ChronoVsSim.Compute(s.Doc.Snapshot(), s.Settings, charges, TestContext.Current.CancellationToken).Rows;
        var (ms, share) = TrustCheck.Ahead(rows, report.ChargeKg);
        Assert.Equal(1 - 1 / scale, share, 3);   // measured − model, over the measured
        if (caution) { Assert.Equal(ms, report.AheadMs, 9); Assert.Equal(share, report.AheadShareOf, 12); }

        var vm = new TrustViewModel { CurrentLoad = () => s, Store = () => null, User = () => null, Work = f => Task.FromResult(f()) };
        vm.SetUnits(UnitSet.Imperial);
        vm.Refresh(s.RunNow());
        Assert.Equal(caution, vm.HasAhead);
        if (!caution) { Assert.Equal("", vm.AheadText); return; }
        string speed = Format.Velocity(ms, UnitSet.Imperial) + " " + Format.Label(UnitSet.Imperial.Result(Quantity.Velocity));
        Assert.Equal(Loc.F("Canvas.Ahead.Gap", speed, Format.Percent(share, 1) + " %"), vm.AheadText);
        Assert.Contains("ft/s", vm.AheadText);
        // the caution leads to Powder calibration; the result itself is not changed
        TrustLink? went = null;
        vm.Follow = l => went = l;
        vm.CalibrateCommand.Execute(null);
        Assert.Equal(TrustLink.Calibration, went);
    }

    [Fact]
    public void Only_the_comparable_charges_count_and_the_nearest_when_none_is()
    {
        static ChronoVsSimRow Row(double kg, double measured, double sim) => new("x", kg, 5, measured, null, 0, sim);
        // near the charge (within 5 %) the rifle is 3 % ahead; far below it, 10 %
        IReadOnlyList<ChronoVsSimRow> rows = [Row(0.00300, 900, 900 / 1.10), Row(0.00400, 1000, 1000 / 1.03), Row(0.00405, 1010, 1010 / 1.03)];
        var (_, near) = TrustCheck.Ahead(rows, 0.00402);
        Assert.InRange(near, 0.028, 0.03);
        var (_, far) = TrustCheck.Ahead(rows, 0.00250);   // none within 5 %: the nearest charge's
        Assert.InRange(far, 0.09, 0.091);
        Assert.True(double.IsNaN(TrustCheck.Ahead([], 0.004).Share));
    }
}

/// <summary>Opening the badge and following a link writes nothing. Alone (no other test writes meanwhile):
/// every file under the test home is the same afterwards, and so is the load.</summary>
[Collection("Language")]
public sealed class W51TrustNoWritesTests
{
    static Dictionary<string, string> Files() =>
        Directory.EnumerateFiles(TestHome.Folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, f =>
        {
            try { return new FileInfo(f).Length == 0 ? "empty" : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "busy"; }
        });

    [Fact]
    public void The_badge_writes_nothing()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.Trust.Work = f => Task.FromResult(f());
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.Session!.RunNow();
        string load = shell.Session.Doc.Snapshot().ToString();
        var before = Files();
        shell.OpenTrust();
        shell.Trust.Refresh();
        foreach (var item in shell.Trust.Items) _ = item.Why;
        shell.Trust.Close();
        var after = Files();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (file, hash) in before) Assert.True(hash == after[file], file + " changed");
        Assert.Equal(load, shell.Session.Doc.Snapshot().ToString());
    }
}
