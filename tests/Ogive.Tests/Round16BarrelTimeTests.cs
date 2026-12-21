using System.Text.Json;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Explorer;
using Xunit;

namespace Ogive.Tests;

/// <summary>One barrel time across the Explorer. GMP has two: "Barrel time, total (BT)"
/// (<c>Result.MuzzleTime</c>, from shot start, the canvas's figure) and "Bullet lead time from 10% Pmax (BLT)"
/// (<c>Result.BulletLeadTime10Pmax</c>). GMP's OBT node table is defined against the second (Grt.App ObtViewModel.FillNodes:
/// <c>Obt.Nodes(xe, r.BulletLeadTime10Pmax, HalfNodes)</c>; Grt.Engine Solver.compute_OBT). So the Goal seek region's node
/// search and the Trade-off chart's barrel-time axis both use it, and both say so on screen.</summary>
public class Round16BarrelTimeTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static XDocument Xml(string name) => XDocument.Load(GmpLoads.Path_(name));
    static double Kg(XDocument load) => GrtLoad.Parse(load).P.mc;

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void GMPs_node_table_is_defined_against_the_lead_time_from_a_tenth_of_peak_pressure(string name)
    {
        var xml = Xml(name);
        foreach (bool half in new[] { false, true })
        {
            var r = Interior.Run(xml, new Settings { HalfNodes = half });
            double xe = GrtLoad.Parse(xml).W.xe;
            // the lead time is the muzzle time less the time of 10 % of peak pressure: not the total barrel time
            Assert.Equal(r.MuzzleTime - r.Pmax10Time, r.BulletLeadTime10Pmax);
            Assert.True(r.MuzzleTime - r.BulletLeadTime10Pmax > 0.01, $"{name}: the two barrel times differ");
            // GMP's own nearest node (compute_OBT) is the nearest of the table made with the lead time, not with BT
            var byLead = Obt.Nearest(Obt.Nodes(xe, r.BulletLeadTime10Pmax, half))!;
            Assert.Equal(r.OptimalBarrelTime, byLead.Time);
            Assert.Equal(r.OptimalBarrelTimeNode, byLead.Name);
            Assert.Equal(Obt.Nodes(xe, r.BulletLeadTime10Pmax, half).Select(n => n.Deviation),
                Obt.Nodes(xe, r.BulletLeadTime10Pmax, half).Select(n => 1 - r.BulletLeadTime10Pmax / n.Time));
        }
        // Ogive's canvas node panel and the batch row hold the same lead time
        var sim = Simulation.Run(xml, new Settings());
        Assert.Equal(sim.Result.BulletLeadTime10Pmax, BarrelTiming.Of(sim).LeadMs);
        var row = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar);
        Assert.Equal(sim.Result.BulletLeadTime10Pmax, row.LeadTimeMs);
        Assert.Equal(sim.Result.MuzzleTime, row.BarrelTimeMs);
    }

    [Fact]
    public void The_node_search_lands_on_GMPs_node_with_GMPs_lead_time_not_the_total_barrel_time()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var sim = Simulation.Run(xml, new Settings());
        var node = BarrelTiming.Of(sim).Nearest!.Node;
        var r = GoalSeek.SeatingFor(xml, new Settings(), node.Number, sim.MaxAllowedBar, UnitCatalog.Millimetre, ct: Ct);
        Assert.Equal(SeekOutcome.Reached, r.Outcome);
        var gmp = Interior.Run(GoalSeek.AtSeating(xml, r.SeatingM), new Settings());
        // the node time is GMP's table entry for this barrel; the time compared with it is GMP's lead time at the depth
        Assert.Equal(Obt.Nodes(GrtLoad.Parse(xml).W.xe, gmp.BulletLeadTime10Pmax, true).Single(n => n.Number == node.Number).Time, r.NodeTimeMs);
        Assert.Equal(gmp.BulletLeadTime10Pmax, r.LeadMs);
        Assert.Equal(gmp.BulletLeadTime10Pmax, r.Row.LeadTimeMs);
        Assert.True(Math.Abs(r.LeadMs - r.NodeTimeMs) < Math.Abs(gmp.MuzzleTime - r.NodeTimeMs));
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_trade_off_charts_barrel_time_is_GMPs_lead_time_for_each_point(string name)
    {
        var xml = Xml(name);
        double kg = Kg(xml);
        var charges = Tradeoff.Range(kg * 0.97, kg * 1.01, 3)!;
        var run = Tradeoff.Run(xml, new Settings(), [TradeLine.OfLoad(xml)], charges, 0, ct: Ct);
        for (int j = 0; j < charges.Count; j++)
        {
            var copy = new LoadDocument(new XDocument(xml));
            LoadEdit.SetBase(copy, Fields.Charge, charges[j]);
            var gmp = Interior.Run(copy.Snapshot(), new Settings());
            var row = run.Rows[0][j];
            Assert.Equal(gmp.BulletLeadTime10Pmax, Tradeoff.Shown(row, TradeAxis.BarrelTime, UnitSet.Metric));
            Assert.Equal(gmp.BulletLeadTime10Pmax, Tradeoff.Shown(row, TradeAxis.BarrelTime, UnitSet.Imperial));
            Assert.NotEqual(gmp.MuzzleTime, Tradeoff.Shown(row, TradeAxis.BarrelTime, UnitSet.Metric));
        }
        Assert.Equal("ms", Tradeoff.Unit(TradeAxis.BarrelTime, UnitSet.Metric));
    }

    [Fact]
    public void A_shot_starting_above_a_tenth_of_peak_pressure_has_no_lead_time_anywhere()
    {
        var doc = new LoadDocument(Xml(GmpLoads.Examples[0]));
        double peak = Interior.Run(doc.Snapshot(), new Settings()).MaxPressure;
        LoadEdit.SetBase(doc, Fields.StartPressure, peak * 0.2);
        var xml = doc.Snapshot();
        var sim = Simulation.Run(xml, new Settings());
        Assert.True(sim.HasNumbers);   // GMP still runs it: it only lists no nodes
        // GMP lists no nodes for it (ObtTool.ShotStartTooHigh), so the row has no lead time and the chart no point
        Assert.True(ObtTool.ShotStartTooHigh(xml, sim.Result));
        var row = BatchRow.Of(sim.Result, sim.ChargeKg, sim.ShotStartBar);
        Assert.True(double.IsNaN(row.LeadTimeMs));
        Assert.True(double.IsNaN(Tradeoff.Shown(row, TradeAxis.BarrelTime, UnitSet.Metric)));
        Assert.Equal(sim.Result.MuzzleTime, row.BarrelTimeMs);
        // the readout and the CSV say why, and never print "NaN"
        string readout = TradeoffViewModel.Readout("Own", row, false, UnitSet.Metric);
        Assert.Contains(Loc.T("Explorer.Trade.NoLeadTime"), readout);
        Assert.DoesNotContain("NaN", readout);
        Assert.Contains(Loc.T("Explorer.Trade.NoLeadTime"), TradeoffCsv.Note(row));
        var run = new TradeRun([TradeLine.OfLoad(xml)], [row.ChargeKg], [[row]], 0);
        string csv = TradeoffCsv.Csv(run, UnitSet.Metric, "T", "", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(Loc.T("Explorer.Trade.NoLeadTime"), csv);
        Assert.DoesNotContain("NaN", csv);
        // without a shot start the lead time is not claimed
        Assert.True(double.IsNaN(BatchRow.Of(Interior.Run(Xml(GmpLoads.Examples[0]), new Settings()), 0).LeadTimeMs));
    }

    [Fact]
    public void Each_explorer_barrel_time_is_labelled_as_GMPs_lead_time_in_every_language()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Ogive.sln"))) d = d.Parent;
        string dir = Path.Combine(d!.FullName, "src", "Ogive", "Lang");
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var lang = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string blt = lang["Assist.McBulletLeadTime"];   // GMP's Obt_Blt: "Bullet lead time from 10% Pmax (BLT)"
            Assert.Equal(blt, lang["Explorer.Seek.BarrelTime"]);
            Assert.Equal(blt, lang["Explorer.Trade.Axis.BarrelTime"]);
            // the canvas's total barrel time has a name of its own
            Assert.NotEqual(lang["Assist.McBarrelTime"], blt);
        }
    }

    [Fact]
    public void The_goal_seek_note_says_the_load_time_is_from_a_tenth_of_peak_pressure()
    {
        string path = Path.Combine(TestHome.NewFolder("bt-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var load = LoadSession.Open(path);
        var store = new SideStore(TestHome.NewFolder("bt-sheet"));
        var vm = new ExplorerViewModel
        {
            Store = () => store,
            CurrentLoad = () => load,
            PowderRows = () => [],
        };
        vm.Open(UnitSet.Metric);
        vm.Tab = ExplorerViewModel.SeekTab;   // the nodes are worked out for the tab that shows them
        var sim = Simulation.Run(load.Doc.Snapshot(), load.Settings);
        string lead = Loc.F("Canvas.BarrelTimeSpan", sim.Result.BulletLeadTime10Pmax.ToString("0.0000", Loc.Culture));
        Assert.Contains(lead, vm.NodesNote);
        Assert.DoesNotContain(sim.Result.MuzzleTime.ToString("0.0000", Loc.Culture), vm.NodesNote);
    }
}
