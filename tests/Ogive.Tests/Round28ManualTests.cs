using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Manual check sheet. Published loads the user types in are kept only in a private side
/// file (never in a load file, a bundle or the repository); each is one plain run of GMP's engine on a copy of the load, to
/// the last digit; bias and spread are the mean and sample deviation of model − published; pressure is optional; a powder
/// that is in no list, or a load that moved, is kept and not run; a late result never writes into a closed sheet.
/// Every published figure in this file is a MADE-UP TEST NUMBER, not from any manual.</summary>
[Collection("Language")]
public class Round28ManualTests
{
    static int _copies;

    /// <summary>A copy of GMP's example load, saved at its own path.</summary>
    static (string Path, LoadSession Session) OpenCopy(string folder = "")
    {
        string dir = folder.Length > 0 ? folder : TestHome.NewFolder("manual-load");
        string path = Path.Combine(dir, $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return (path, LoadSession.Open(path));
    }

    static double Kg(XDocument x) => LoadEdit.GetBase(new LoadDocument(new XDocument(x)), Fields.Charge);

    /// <summary>A published load: MADE-UP TEST NUMBERS.</summary>
    static PublishedLoad Row(double chargeKg, double velocityMs, double pressureBar = 0, string powder = "", bool user = false,
        double barrelM = 0, double oalM = 0, string source = "Test source (made up)") => new()
    {
        Id = ManualLoads.NewId(), Source = source, Powder = powder, PowderUser = user, ChargeKg = chargeKg,
        VelocityMs = velocityMs, PressureBar = pressureBar, BarrelM = barrelM, OalM = oalM,
    };

    sealed class Sheet
    {
        public readonly ManualViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Current;
        public IReadOnlyList<PowderRow> Powders = [];

        public Sheet(string? folder = null)
        {
            Store = new SideStore(folder ?? TestHome.NewFolder("manual"));
            Vm.Store = () => Store;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.CurrentLoad = () => Current;
            Vm.PowderRows = () => Powders;
            Vm.RunWork = work => Task.FromResult(work());
        }
    }

    // ── GMP's engine to the last digit ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_published_load_is_one_plain_run_of_GMPs_engine_to_the_last_digit()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var xml = session.Doc.Snapshot();
        double kg = Kg(xml);
        double barrel = LoadEdit.GetBase(session.Doc, Fields.BarrelLength), oal = LoadEdit.GetBase(session.Doc, Fields.Oal);
        var other = SynthSheetTests.Powder(session.Doc, "Other", 1.1, maker: "Alpha");
        var link = LoadLinks.For(session)!;
        // MADE-UP TEST NUMBERS: charges near the load's own, velocities and pressures invented
        var rows = new List<PublishedLoad>
        {
            Row(kg * 0.97, 800, 3000),
            Row(kg * 1.01, 820, 0, barrelM: barrel * 0.9),
            Row(kg * 0.98, 810, 3100, PowderSynth.Text(other), oalM: oal * 0.99),
            Row(kg * 0.99, 805, 0, PowderSynth.Text(other), barrelM: barrel * 1.05, oalM: oal * 1.005),
        };
        var results = ManualCheck.Run([new(link, xml, LinkState.Found, rows)], new Settings(), [other], 3, ct: TestContext.Current.CancellationToken);
        Assert.Equal(rows.Count, results.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var copy = new LoadDocument(r.Powder.Length > 0 ? PowderSynthesis.WithPropellant(new XDocument(xml), other.Get) : new XDocument(xml));
            LoadEdit.SetBase(copy, Fields.Charge, r.ChargeKg);
            if (r.BarrelM > 0) LoadEdit.SetBase(copy, Fields.BarrelLength, r.BarrelM);
            if (r.OalM > 0) LoadEdit.SetBase(copy, Fields.Oal, r.OalM);
            var gmp = Interior.Run(copy.Snapshot(), new Settings());
            Assert.Equal(ManualOutcome.Ran, results[i].Outcome);
            Assert.Equal(gmp.MuzzleVelocity, results[i].SimVelocityMs);
            Assert.Equal(gmp.MaxPressure, results[i].SimPressureBar);
            Assert.Equal(gmp.MuzzleVelocity - r.VelocityMs, results[i].VelocityDiffMs);
        }
        Assert.Equal(PowderSynth.Text(other), results[2].Powder);
        Assert.Equal(link.Caliber, results[0].Cartridge);
        // the load itself is not changed
        Assert.Equal(xml.ToString(), session.Doc.Snapshot().ToString());
    }

    [Fact]
    public void In_BNP1_mode_each_powder_is_resolved_once_from_the_load_at_its_own_charge_as_the_trade_off_does()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var xml = session.Doc.Snapshot();
        double kg = Kg(xml);
        var other = SynthSheetTests.Powder(session.Doc, "Other", 1.1, maker: "Alpha");
        var settings = new Settings { Model = InteriorModel.Bnp1 };
        // MADE-UP TEST NUMBERS
        var rows = new List<PublishedLoad> { Row(kg * 0.98, 800, powder: PowderSynth.Text(other)), Row(kg * 0.97, 790) };
        var results = ManualCheck.Run([new(LoadLinks.For(session)!, xml, LinkState.Found, rows)], settings, [other], 1, ct: TestContext.Current.CancellationToken);
        var line = TradeLine.Of(other);
        var trade = Tradeoff.Run(xml, settings, [line, TradeLine.OfLoad(xml)], [kg * 0.98, kg * 0.97], 4000, ct: TestContext.Current.CancellationToken);
        Assert.Equal(trade.Rows[0][0].VelocityMs, results[0].SimVelocityMs);
        Assert.Equal(trade.Rows[0][0].PressureBar, results[0].SimPressureBar);
        Assert.Equal(trade.Rows[1][1].VelocityMs, results[1].SimVelocityMs);
    }

    // ── bias, spread, pressure optional ────────────────────────────────────────────────────────────────────────────

    static ManualResult Result(double pub, double sim, double pubP = 0, double simP = 0, string powder = "P", string cartridge = "C",
        ManualOutcome outcome = ManualOutcome.Ran) =>
        new(Row(0.003, pub, pubP), new LoadLink(), cartridge, powder, outcome, sim, simP);

    [Fact]
    public void Bias_is_the_mean_of_model_minus_published_and_spread_its_sample_deviation()
    {
        // MADE-UP TEST NUMBERS: differences +10, −10, +30 (mean 10, sample deviation 20)
        var rs = new[] { Result(800, 810, 3000, 3150), Result(900, 890), Result(850, 880, 3200, 3100), Result(700, double.NaN, outcome: ManualOutcome.NoPowder) };
        var s = ManualCheck.Stats(rs);
        Assert.Equal(3, s.Count);
        Assert.Equal(10, s.BiasMs, 12);
        Assert.Equal(20, s.SpreadMs, 12);
        Assert.Equal((10.0 / 800 + -10.0 / 900 + 30.0 / 850) / 3 * 100, s.BiasPct, 12);
        // pressure: only the rows that give one (+150, −100)
        Assert.Equal(2, s.PressureCount);
        Assert.Equal(25, s.PressureBiasBar, 12);
        Assert.Equal(Math.Sqrt((125.0 * 125 + 125.0 * 125) / 1), s.PressureSpreadBar, 9);
        // under two values there is no spread
        Assert.True(double.IsNaN(ManualCheck.Stats([rs[0]]).SpreadMs));
        Assert.True(double.IsNaN(ManualCheck.Stats([]).BiasMs));
    }

    [Fact]
    public void Groups_by_powder_and_cartridge_each_have_their_own_numbers_in_name_order()
    {
        // MADE-UP TEST NUMBERS
        var rs = new[] { Result(800, 820, powder: "b-powder", cartridge: "X"), Result(800, 780, powder: "A-powder", cartridge: "X"),
            Result(800, 830, powder: "a-POWDER", cartridge: "Y") };
        var byPowder = ManualCheck.Groups(rs, r => r.Powder);
        Assert.Equal(2, byPowder.Count);
        Assert.Equal("A-powder", byPowder[0].Name);
        Assert.Equal(5, byPowder[0].Stats.BiasMs, 12);   // −20 and +30
        Assert.Equal(20, byPowder[1].Stats.BiasMs, 12);
        var byCartridge = ManualCheck.Groups(rs, r => r.Cartridge);
        Assert.Equal(["X", "Y"], byCartridge.Select(g => g.Name));
    }

    [Fact]
    public void Pressure_is_optional_and_a_row_without_one_gives_no_pressure_difference()
    {
        var a = Result(800, 810);
        Assert.False(a.HasPressure);
        Assert.True(double.IsNaN(a.PressureDiffBar));
        Assert.True(double.IsFinite(a.VelocityDiffMs));
        var b = Result(800, 810, 3000, 3300);   // MADE-UP TEST NUMBERS
        Assert.Equal(300, b.PressureDiffBar);
        Assert.Equal(10, b.PressureDiffPct, 12);
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_typed_published_load_is_kept_privately_run_and_shown_with_the_model_estimate()
    {
        var (path, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Vm.Open(UnitSet.Metric);
        Assert.Equal("", t.Vm.LoadNote);
        Assert.True(t.Vm.CanEdit);
        Assert.Empty(t.Vm.Lines);
        Assert.Equal(Loc.T("Manual.NoneYet"), t.Vm.ResultNote);
        double grains = Format.ChargeUnit(UnitSet.Metric).FromBase(Kg(session.Doc.Snapshot()) * 0.98);
        // MADE-UP TEST NUMBERS
        t.Vm.SourceText = "Made-up test source, p. 1";
        t.Vm.ChargeText = grains.ToString("0.00", Loc.Culture);
        t.Vm.VelocityText = "800";
        t.Vm.SaveRow();
        Assert.Equal("", t.Vm.FormNote);
        Assert.Contains(Loc.T("Manual.Added"), t.Said);
        Assert.False(t.Vm.HasDraft);
        var line = Assert.Single(t.Vm.Lines);
        Assert.True(line.Mine);
        Assert.NotEqual("—", line.Model);
        Assert.Equal("—", line.PublishedP);
        Assert.False(t.Vm.HasPressureChart);
        Assert.Single(t.Vm.VelocityChart.Points);
        Assert.NotEmpty(t.Vm.Summary);
        // kept in the side file, with the load's link; the load file is not touched
        var data = t.Store.Read(ManualLoads.Kind).Data;
        var set = Assert.Single(data.Loads);
        Assert.True(BrassLots.PathComparer.Equals(path, set.Load.Path));
        Assert.Equal(800, Assert.Single(set.Rows).VelocityMs);
        Assert.DoesNotContain("Made-up test source", File.ReadAllText(path));
        // change it, then undo and redo
        t.Vm.EditRow(line);
        Assert.Equal(800, double.Parse(t.Vm.VelocityText, Loc.Culture));
        t.Vm.VelocityText = "810";
        t.Vm.PressureText = "3000";
        t.Vm.SaveRow();
        Assert.Equal(810, t.Vm.Data!.Loads[0].Rows.Single().VelocityMs);
        Assert.Equal(3000, t.Vm.Data!.Loads[0].Rows.Single().PressureBar);
        Assert.True(t.Vm.HasPressureChart);
        t.Vm.Undo();
        Assert.Equal(800, t.Vm.Data!.Loads[0].Rows.Single().VelocityMs);
        t.Vm.Redo();
        Assert.Equal(810, t.Vm.Data!.Loads[0].Rows.Single().VelocityMs);
        t.Vm.DeleteRow(t.Vm.Lines[0]);
        Assert.Empty(t.Vm.Data!.Loads);
        Assert.Empty(t.Vm.Lines);
    }

    [Fact]
    public void What_does_not_read_is_said_and_nothing_is_kept()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Vm.Open(UnitSet.Metric);
        t.Vm.ChargeText = "x";
        t.Vm.VelocityText = "800";
        t.Vm.SaveRow();
        Assert.Equal(Loc.T("Manual.ChargeBad"), t.Vm.FormNote);
        t.Vm.ChargeText = "40";
        t.Vm.VelocityText = "0";
        t.Vm.SaveRow();
        Assert.Equal(Loc.T("Manual.VelocityBad"), t.Vm.FormNote);
        t.Vm.VelocityText = "99999";   // over what GMP's engine takes
        t.Vm.SaveRow();
        Assert.Equal(Loc.T("Manual.OutOfRangeTyped"), t.Vm.FormNote);
        t.Vm.VelocityText = "800";
        t.Vm.PressureText = "-3";
        t.Vm.SaveRow();
        Assert.Equal(Loc.T("Manual.PressureBad"), t.Vm.FormNote);
        Assert.Empty(t.Vm.Data!.Loads);
        Assert.True(t.Vm.HasDraft);
    }

    [Fact]
    public void A_powder_typed_must_match_one_powder_and_one_no_longer_listed_is_kept_and_not_run()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Powders = [SynthSheetTests.Powder(session.Doc, "Testpowder One", 1.05, maker: "Alpha"), SynthSheetTests.Powder(session.Doc, "Testpowder Two", 0.95, maker: "Alpha")];
        t.Vm.Open(UnitSet.Metric);
        double grains = Format.ChargeUnit(UnitSet.Metric).FromBase(Kg(session.Doc.Snapshot()));
        t.Vm.ChargeText = grains.ToString("0.0", Loc.Culture);
        t.Vm.VelocityText = "800";   // MADE-UP TEST NUMBER
        t.Vm.PowderText = "Nothing like it";
        t.Vm.SaveRow();
        Assert.Equal(Loc.F("Manual.PowderNoMatch", "Nothing like it"), t.Vm.FormNote);
        t.Vm.PowderText = "Testpowder";
        t.Vm.SaveRow();
        Assert.StartsWith(Loc.F("Manual.PowderManyMatch", "2", "Testpowder"), t.Vm.FormNote);
        t.Vm.PowderText = "testpowder two";
        t.Vm.SaveRow();
        Assert.Equal("", t.Vm.FormNote);
        string two = PowderSynth.Text(t.Powders[1]);
        Assert.Equal(two, t.Vm.Data!.Loads[0].Rows[0].Powder);
        Assert.Equal(ManualOutcome.Ran, t.Vm.Results.Single().Outcome);
        // the powder is gone from the lists: the row stays, not run, and says why
        t.Powders = [t.Powders[0]];
        t.Vm.UseAllLoadsCommand.Execute(null);
        var r = t.Vm.Results.Single();
        Assert.Equal(ManualOutcome.NoPowder, r.Outcome);
        Assert.Equal(Loc.F("Manual.NoPowder", two), t.Vm.Lines.Single().Note);
        Assert.Equal(Loc.F("Manual.NotRun", "1"), t.Vm.ResultNote);
        Assert.Empty(t.Vm.VelocityChart.Points);
    }

    [Fact]
    public void A_load_that_moved_keeps_its_published_loads_shown_and_not_run()
    {
        string folder = TestHome.NewFolder("manual-moved");
        var (pathA, a) = OpenCopy(folder);
        var (_, b) = OpenCopy(folder);
        using var _b = b;
        var t = new Sheet { Current = a };
        t.Vm.Open(UnitSet.Metric);
        t.Vm.ChargeText = Format.ChargeUnit(UnitSet.Metric).FromBase(Kg(a.Doc.Snapshot())).ToString("0.0", Loc.Culture);
        t.Vm.VelocityText = "800";   // MADE-UP TEST NUMBER
        t.Vm.SaveRow();
        t.Vm.Close();
        a.Dispose();
        File.Move(pathA, pathA + ".moved");
        t.Current = b;
        t.Vm.Open(UnitSet.Metric);
        Assert.Empty(t.Vm.Lines);   // this load has none
        t.Vm.UseAllLoadsCommand.Execute(null);
        var r = t.Vm.Results.Single();
        Assert.Equal(ManualOutcome.LoadMoved, r.Outcome);
        Assert.False(t.Vm.Lines.Single().Mine);
        Assert.Contains(Path.GetFileNameWithoutExtension(pathA), t.Vm.Lines.Single().Note);
        // and the core says the same for a case handed to it moved
        var moved = ManualCheck.Run([new(r.Link, null, LinkState.Moved, [Row(0.003, 800)])], new Settings(), [], ct: TestContext.Current.CancellationToken);
        Assert.Equal(ManualOutcome.LoadMoved, moved.Single().Outcome);
        var changed = ManualCheck.Run([new(r.Link, b.Doc.Snapshot(), LinkState.Changed, [Row(0.003, 800)])], new Settings(), [], ct: TestContext.Current.CancellationToken);
        Assert.Equal(ManualOutcome.LoadChanged, changed.Single().Outcome);
    }

    [Fact]
    public void An_unsaved_load_keeps_no_published_loads_and_says_to_save_first()
    {
        var t = new Sheet { Current = LoadSession.New() };
        t.Vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Manual.NotSaved"), t.Vm.LoadNote);
        Assert.False(t.Vm.CanEdit);
        t.Vm.ChargeText = "40";
        t.Vm.VelocityText = "800";
        t.Vm.SaveRow();
        Assert.Empty(t.Vm.Data!.Loads);
        t.Current = null;
        t.Vm.Close();
        t.Vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Manual.NoLoad"), t.Vm.LoadNote);
    }

    [Fact]
    public void A_late_result_never_writes_into_a_closed_sheet_or_over_a_newer_run()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Vm.Open(UnitSet.Metric);
        t.Vm.ChargeText = Format.ChargeUnit(UnitSet.Metric).FromBase(Kg(session.Doc.Snapshot())).ToString("0.0", Loc.Culture);
        t.Vm.VelocityText = "800";   // MADE-UP TEST NUMBER
        t.Vm.SaveRow();
        Assert.Single(t.Vm.Results);
        // runs held back until let go
        var held = new List<(TaskCompletionSource<IReadOnlyList<ManualResult>> Done, Func<IReadOnlyList<ManualResult>> Work)>();
        t.Vm.RunWork = work => { var tcs = new TaskCompletionSource<IReadOnlyList<ManualResult>>(); held.Add((tcs, work)); return tcs.Task; };
        t.Vm.UseAllLoadsCommand.Execute(null);
        t.Vm.UseThisLoadCommand.Execute(null);
        Assert.Equal(2, held.Count);
        Assert.True(t.Vm.Running);
        // the newer run ends first, then the older one: the older one is dropped
        held[1].Done.SetResult(held[1].Work());
        var shown = t.Vm.Results;
        held[0].Done.SetResult([]);
        Assert.Same(shown, t.Vm.Results);
        Assert.Single(t.Vm.Results);
        // a run that ends after the sheet closed writes nothing (Close lets the results go)
        t.Vm.Close();
        Assert.Empty(t.Vm.Results);
        t.Vm.Open(UnitSet.Metric);
        t.Vm.Close();
        Assert.Equal(3, held.Count);
        held[2].Done.SetResult(shown);
        Assert.False(t.Vm.Running);
        Assert.Empty(t.Vm.Results);
        Assert.Empty(t.Vm.Lines);
    }

    [Fact]
    public void Picking_a_group_draws_its_dots_strong_and_picking_it_again_lets_go()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Vm.Open(UnitSet.Metric);
        double grains = Format.ChargeUnit(UnitSet.Metric).FromBase(Kg(session.Doc.Snapshot()));
        foreach (var (k, v) in new[] { (0.98, "790"), (1.0, "805") })   // MADE-UP TEST NUMBERS
        {
            t.Vm.ChargeText = (grains * k).ToString("0.00", Loc.Culture);
            t.Vm.VelocityText = v;
            t.Vm.SaveRow();
        }
        var g = Assert.Single(t.Vm.PowderGroupLines);
        Assert.Equal(Loc.F("Manual.GroupCount", "2", "2"), g.Count);
        t.Vm.PickGroupCommand.Execute(g);
        Assert.True(g.On);
        Assert.All(t.Vm.VelocityChart.Points, p => Assert.True(p.Picked));
        t.Vm.PickGroupCommand.Execute(g);
        Assert.False(g.On);
        Assert.All(t.Vm.VelocityChart.Points, p => Assert.False(p.Picked));
    }

    [Fact]
    public void Imperial_units_read_and_show_in_the_users_units()
    {
        var (_, session) = OpenCopy();
        using var _s = session;
        var t = new Sheet { Current = session };
        t.Vm.Open(UnitSet.Imperial);
        double grains = Format.ChargeUnit(UnitSet.Imperial).FromBase(Kg(session.Doc.Snapshot()));
        t.Vm.ChargeText = grains.ToString("0.0", Loc.Culture);
        t.Vm.VelocityText = "2700";   // MADE-UP TEST NUMBERS, ft/s
        t.Vm.PressureText = "50000";  // psi
        t.Vm.SaveRow();
        var row = t.Vm.Data!.Loads[0].Rows[0];
        var fps = UnitSet.Imperial.Result(Quantity.Velocity);
        var psi = UnitSet.Imperial.Result(Quantity.Pressure);
        Assert.Equal(2700, fps.FromBase(row.VelocityMs), 6);
        Assert.Equal(50000, psi.FromBase(row.PressureBar), 6);
        Assert.Contains(Format.Label(psi), t.Vm.Headers[6]);
    }

    // ── the side file: private, never shipped, never in a bundle ───────────────────────────────────────────────────

    [Fact]
    public void A_new_store_opens_empty_and_unknown_fields_are_kept_on_a_round_trip()
    {
        var store = new SideStore(TestHome.NewFolder("manual-store"));
        var book = ManualLoads.Open(store);
        Assert.Empty(book.Data.Loads);
        Assert.Null(book.Notice);
        Assert.False(File.Exists(store.PathOf(ManualLoads.Name)));   // nothing written until something is typed in
        File.WriteAllText(store.PathOf(ManualLoads.Name), """
            {"schema":1,"later":"kept","loads":[{"load":{"path":"/a.grtload","caliber":"C"},"extra":7,
              "rows":[{"id":"r1","source":"made up","chargeKg":0.003,"velocityMs":800,"pressureBar":0,"newField":[1,2]}]}]}
            """);   // MADE-UP TEST NUMBERS
        book = ManualLoads.Open(store);
        var link = LoadLinks.Of("/b.grtload", new LoadIdentity("C", "B", "P", "b"));
        Assert.True(book.Change(f => ManualLoads.Put(f, link, Row(0.0031, 810)), out var problem), problem?.Message);
        string text = File.ReadAllText(store.PathOf(ManualLoads.Name));
        Assert.Contains("\"later\"", text);
        Assert.Contains("\"extra\"", text);
        Assert.Contains("\"newField\"", text);
        Assert.Equal(2, store.Read(ManualLoads.Kind).Data.Loads.Count);
    }

    [Fact]
    public void Bundles_never_carry_the_manual_check_file()
    {
        var (path, session) = OpenCopy();
        using var _s = session;
        var store = new SideStore(TestHome.NewFolder("manual-bundle"));
        var book = ManualLoads.Open(store);
        Assert.True(book.Change(f => ManualLoads.Put(f, LoadLinks.For(session)!, Row(0.003, 800, source: "MADE-UP-MARKER")), out _));
        string bundle = Path.Combine(TestHome.NewFolder("manual-bundle-out"), "out.ogivebundle");
        Bundles.Write(Bundles.Gather(store, File.ReadAllBytes(path), path, LoadLinks.Read(path)!), bundle);
        using var zip = ZipFile.OpenRead(bundle);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains(ManualLoads.Name, StringComparison.OrdinalIgnoreCase));
        foreach (var e in zip.Entries)
        {
            using var r = new StreamReader(e.Open());
            Assert.DoesNotContain("MADE-UP-MARKER", r.ReadToEnd());
        }
    }

    static string RepoRoot([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void No_manual_check_file_or_published_load_ships_with_Ogive()
    {
        string root = RepoRoot();
        Assert.True(File.Exists(Path.Combine(root, "Ogive.sln")));
        var sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}.git{sep}") && !f.Contains($"{sep}out{sep}")
                && !f.Contains($"{sep}.worktrees{sep}"))   // other branches checked out beside this one
            .ToList();
        // docs/formats/ describes the format (no load in it), so it is not a check file. That one file only (not anything
        // else in docs/formats), and it holds no published load.
        string formatDoc = Path.Combine(root, "docs", "formats", ManualLoads.Name + ".md");
        Assert.DoesNotContain(files, f => Path.GetFileName(f).StartsWith(ManualLoads.Name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(f, formatDoc, StringComparison.Ordinal));
        Assert.DoesNotContain("\"velocityMs\": ", File.ReadAllText(formatDoc).Replace("`velocityMs`", ""));
        // nothing in the app's own folder holds a published load: no file of the kind's shape is an asset
        foreach (var f in files.Where(f => f.StartsWith(Path.Combine(root, "src"), StringComparison.Ordinal) && f.EndsWith(".json", StringComparison.Ordinal)))
            Assert.DoesNotContain("\"velocityMs\"", File.ReadAllText(f));
        // the store writes the file into the user's data folder only
        Assert.Equal("manual-loads.json", Path.GetFileName(new SideStore(TestHome.NewFolder("manual-where")).PathOf(ManualLoads.Name)));
        // The package's must-not list names the three side files of 3.4, so a later change that
        // put one in the zip stops the package
        string package = File.ReadAllText(Path.Combine(root, "packaging", "package.sh"));
        var bad = System.Text.RegularExpressions.Regex.Match(package, @"bad=.*grep -i -E '([^']*)'").Groups[1].Value;
        Assert.NotEqual("", bad);
        foreach (var name in new[] { "manual-loads.json", "brass-cases.json", "batch-recipes.json" })
            Assert.Matches(new System.Text.RegularExpressions.Regex(bad, System.Text.RegularExpressions.RegexOptions.IgnoreCase), "Ogive/" + name);
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(bad, System.Text.RegularExpressions.RegexOptions.IgnoreCase), "Ogive/Ogive.runtimeconfig.json");
    }

    // ── wording ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_English_wording_carries_model_estimate_and_never_advice_words_or_crusher_units()
    {
        var english = Loc.Texts("en").Where(k => k.Key.StartsWith("Manual.", StringComparison.Ordinal)).ToList();
        Assert.True(english.Count > 80);
        Assert.Equal("Model estimate", Loc.Texts("en")["Manual.ModelEstimate"]);
        foreach (var (key, text) in english)
            Assert.False(Regex.IsMatch(text, @"\b(safe|safely|safety|best|recommended|recommend|optimal|optimum)\b", RegexOptions.IgnoreCase), key);
        foreach (var (code, _) in Loc.Languages)
            foreach (var (key, text) in Loc.Texts(code).Where(k => k.Key.StartsWith("Manual.", StringComparison.Ordinal)))
            {
                Assert.False(Regex.IsMatch(text, @"\bCUP\b|\bLUP\b|\bGRT\b"), $"{code} {key}");
                Assert.True(code == "en" || text != Loc.Texts("en")[key] || text.Length < 14 || key == "Manual.Stat", $"{code} {key} is not translated");
            }
        // the sheet says model estimate where it shows a model number
        Assert.Contains("model estimate", Loc.Texts("en")["Manual.RowSpoken"]);
        Assert.Contains("model estimate", Loc.Texts("en")["Manual.ModelNote"]);
    }
}
