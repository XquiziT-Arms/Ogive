using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Avalonia;
using Grt.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>Merge charges and the shot chart on the Measured page, with GMP's own chart layout run beside Ogive's.</summary>
public sealed class MeasureMergeChartTests
{
    static LoadDocument Doc() => GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
    static readonly double Grain = 64.79891e-6;

    /// <summary>A sheet with the given charges (mass in grains, velocities in m/s).</summary>
    static long Sheet(LoadDocument doc, params (double Grains, double[] Ms)[] charges)
    {
        long id = Measurements.NewSheet(doc, "Merge test");
        foreach (var (gr, ms) in charges)
        {
            int c = Measurements.AddCharge(doc, id);
            Measurements.SetChargeMass(doc, id, c, gr * Grain);
            Measurements.AddShots(doc, id, c, ms.Select(v => (v, (double?)null)).ToList());
        }
        return id;
    }

    static MeasureSheet Read(LoadDocument doc, long id) => Measurements.Sheets(doc).Single(s => s.Id == id);
    static string Xml(LoadDocument doc) => doc.Snapshot().ToString();

    [Fact]
    public void Merging_puts_the_shots_into_the_first_charge_and_one_undo_takes_it_back()
    {
        var doc = Doc();
        long id = Sheet(doc, (41, [800, 802]), (41.5, [810]), (41, [806, 808]), (41, [812]));
        Measurements.SetShotExcluded(doc, id, 2, 1, true);
        string before = Xml(doc);
        Assert.True(Measurements.Merge(doc, id, [3, 0, 2]));
        var sheet = Read(doc, id);
        Assert.Equal(2, sheet.Charges.Count);
        Assert.Equal([800.0, 802, 806, 808, 812], sheet.Charges[0].Shots.Select(s => Math.Round(s.VelocityMs, 6)));
        Assert.Equal([810.0], sheet.Charges[1].Shots.Select(s => Math.Round(s.VelocityMs, 6)));
        var sum = Measurements.Summary(sheet.Charges[0]);
        Assert.Equal(4, sum.Shots);   // the left-out shot stays left out
        Assert.Equal((800 + 802 + 806 + 812) / 4.0, sum.VelocityMs!.Value, 6);

        string path = Path.Combine(TestHome.NewFolder("merge"), "merged.grtload");
        GrtLoadFile.Save(doc, path);
        var saved = Read(GrtLoadFile.Open(path), Measurements.Sheets(GrtLoadFile.Open(path))[^1].Id);
        Assert.Equal(sheet.Charges.Select(c => c.Shots.Count), saved.Charges.Select(c => c.Shots.Count));

        doc.Undo();
        Assert.Equal(before, Xml(doc));
    }

    [Fact]
    public void Only_two_or_more_charges_of_one_mass_can_merge()
    {
        var doc = Doc();
        long id = Sheet(doc, (41, [800]), (41.5, [810]), (41, [806]));
        var charges = Read(doc, id).Charges;
        Assert.Equal(MergeBlock.TooFew, Measurements.CanMerge(charges, [0]));
        Assert.Equal(MergeBlock.TooFew, Measurements.CanMerge(charges, [0, 0, 9]));
        Assert.Equal(MergeBlock.Masses, Measurements.CanMerge(charges, [0, 1]));
        Assert.Equal(MergeBlock.Masses, Measurements.CanMerge(charges, [0, 1, 2]));
        Assert.Equal(MergeBlock.None, Measurements.CanMerge(charges, [2, 0]));
        string before = Xml(doc);
        Assert.False(Measurements.Merge(doc, id, [0, 1]));
        Assert.Equal(before, Xml(doc));
    }

    [Fact]
    public void The_page_offers_the_merge_says_why_not_and_does_it()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        var doc = shell.Session!.Doc;
        long id = Sheet(doc, (41, [800]), (41.5, [810]), (41, [806]));
        var vm = shell.Measure;
        vm.Shown = true;
        vm.Select(id);
        vm.Pick([0]);
        Assert.False(vm.CanMerge);
        Assert.Equal("", vm.MergeWhy);
        Assert.Equal(Loc.T("Measure.Merge.Pick"), vm.MergeTip);
        vm.Pick([0, 1]);
        Assert.False(vm.CanMerge);
        Assert.Equal(Loc.T("Measure.Merge.Masses"), vm.MergeWhy);
        vm.Pick([0, 2]);
        Assert.True(vm.CanMerge);
        string? said = null;
        vm.Say = s => said = s;
        vm.MergeCommand.Execute(null);
        Assert.Equal(2, vm.Charges.Count);
        Assert.Equal("2", vm.Charges[0].Shots);
        Assert.Equal(0, vm.Selected);
        Assert.NotNull(said);
        Assert.False(vm.CanMerge);
        shell.Undo();
        Assert.Equal(3, Read(doc, id).Charges.Count);
    }

    // ── the shot chart ──

    static Charge Make(double grains, double[] ms, double[] bar) =>
        new("", grains * Grain, "", false, ms.Select((v, i) => new Shot("", v, bar.Length > i ? bar[i] : 0, "")).ToList());

    static (IReadOnlyList<Charge> Charges, LoadDocument Doc) Ladder()
    {
        var doc = Doc();
        long id = Sheet(doc, (41, [860.3, 866.1, 871.9, 869]), (41.4, [880, 884.2, 0, 877.7]), (42.1, [901.5, 899]));
        Measurements.SetShotPressure(doc, id, 0, 0, 3600);
        Measurements.SetShotPressure(doc, id, 0, 1, 3720);
        Measurements.SetShotExcluded(doc, id, 0, 2, true);
        return (Read(doc, id).Charges, doc);
    }

    static ShotChartModel Model(IReadOnlyList<Charge> charges, int focus, bool metric = false) => ShotChartModel.Of(charges, focus,
        metric ? UnitCatalog.Gram : UnitCatalog.Grain, metric ? Unit("m/s", Quantity.Velocity) : Unit("ft/s", Quantity.Velocity),
        metric ? Unit("bar", Quantity.Pressure) : Unit("psi", Quantity.Pressure));

    static UnitDef Unit(string symbol, Quantity kind) => UnitCatalog.For(kind).Single(u => u.Symbol == symbol);

    [Fact]
    public void Lines_join_each_sessions_shots_and_the_box_holds_the_average()
    {
        var (charges, _) = Ladder();
        var m = Model(charges, 0);
        var s = m.Focused!;
        // the left-out third shot is stepped over
        Assert.Equal([0, 1, 3], s.Line(d => d.Velocity).Select(p => p.Shot));
        Assert.Equal([0, 1], s.Line(d => d.Pressure).Select(p => p.Shot));
        double avg = (860.3 + 866.1 + 869) / 3 / 0.3048;
        Assert.Equal(avg, s.Average(d => d.Velocity)!.Value, 6);
        Assert.Equal(avg.ToString("N1", Loc.Culture) + " ft/s", m.AverageText(avg, false));
        Assert.Equal((0, 5.0), (m.X!.Min, m.X.Max));
        Assert.Equal(-1, Model(charges, -1).Focus);
        Assert.Equal(3, Model(charges, -1).Series.Count);
        // the value axes stay put from charge to charge
        Assert.Equal(Model(charges, -1).Velocity, m.Velocity);
        Assert.Null(Model(charges, 2).Pressure);
    }

    [Fact]
    public void Axes_are_round_numbers_with_room()
    {
        var v = ShotAxis.Velocity([2823, 2961], Unit("ft/s", Quantity.Velocity))!;
        Assert.Equal((2750.0, 3050.0, 50.0), (v.Min, v.Max, v.Step));
        var ms = ShotAxis.Velocity([861, 902], Unit("m/s", Quantity.Velocity))!;
        Assert.Equal((855.0, 910.0, 5.0), (ms.Min, ms.Max, ms.Step));
        Assert.Null(ShotAxis.Velocity([], Unit("m/s", Quantity.Velocity)));
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, -1)]
    [InlineData(true, 2)]
    public void Axes_lines_and_average_match_GMPs_own_chart(bool metric, int focus)
    {
        var (charges, _) = Ladder();
        var m = Model(charges, focus, metric);
        var (vel, pres, massUnit) = (metric ? Unit("m/s", Quantity.Velocity) : Unit("ft/s", Quantity.Velocity),
            metric ? Unit("bar", Quantity.Pressure) : Unit("psi", Quantity.Pressure), metric ? UnitCatalog.Gram : UnitCatalog.Grain);
        var gmp = GmpChart.Layout(charges, focus, vel, pres, massUnit);
        Same(gmp.Axis("X"), m.X);
        Same(gmp.Axis("Velocity"), m.Velocity);
        Same(gmp.Axis("Pressure"), m.Pressure);
        var shown = focus >= 0 ? [m.Focused!] : m.Series;
        var lines = shown.SelectMany(s => new[] { s.Line(d => d.Velocity), s.Line(d => d.Pressure) }).Count(l => l.Count > 1);
        Assert.Equal(gmp.Count("ShotLines"), lines);
        if (focus < 0) return;
        Assert.NotEmpty(gmp.Averages());
        foreach (var label in gmp.Averages())
        {
            double mine = m.Focused!.Average(d => label.Pressure ? d.Pressure : d.Velocity)!.Value;
            // GMP writes one decimal and the unit; Ogive the same number in the user's way of writing it
            Assert.Equal(label.Text.Split(' ')[0], mine.ToString("0.0", CultureInfo.InvariantCulture));
        }
    }

    static void Same((double Min, double Max, double Step)? gmp, ShotAxis? mine)
    {
        Assert.Equal(gmp.HasValue, mine != null);
        if (gmp is not { } g) return;
        Assert.Equal(g.Min, mine!.Min, 9);
        Assert.Equal(g.Max, mine.Max, 9);
        Assert.Equal(g.Step, mine.Step, 9);
    }
}

/// <summary>GMP's Measurement chart layout, compiled from GMP's own source at test time (Grt.App is an app and cannot be
/// referenced); only the two names it takes from elsewhere in the app are given here, ChargeNumber as GMP writes it.</summary>
static class GmpChart
{
    static readonly Lazy<Assembly> Built = new(Build);

    public sealed class Result(object layout)
    {
        object? Get(string name) => layout.GetType().GetProperty(name)!.GetValue(layout);
        public (double, double, double)? Axis(string name)
        {
            if (Get(name) is not { } a) return null;
            double D(string p) => (double)a.GetType().GetProperty(p)!.GetValue(a)!;
            return (D("Min"), D("Max"), D("Step"));
        }
        public int Count(string name) => ((System.Collections.IEnumerable)Get(name)!).Cast<object>().Count();
        public IEnumerable<(bool Pressure, string Text)> Averages() => ((System.Collections.IEnumerable)Get("AverageLabels")!).Cast<object>()
            .Select(l => ((bool)l.GetType().GetProperty("IsPressure")!.GetValue(l)!, (string)l.GetType().GetProperty("Text")!.GetValue(l)!));
    }

    public static Result Layout(IReadOnlyList<Charge> charges, int focus, UnitDef velocity, UnitDef pressure, UnitDef mass)
    {
        var a = Built.Value;
        var chargeType = a.GetType("Grt.App.ViewModels.ChartCharge")!;
        var list = Array.CreateInstance(chargeType, charges.Count);
        for (int i = 0; i < charges.Count; i++)
            list.SetValue(Activator.CreateInstance(chargeType, i, charges[i].MassKg, charges[i].ShotsInUse), i);
        var mode = Enum.Parse(a.GetType("Grt.App.ViewModels.ChartMode")!, "VSpreadP");
        var picture = Activator.CreateInstance(a.GetType("Grt.App.ViewModels.MeasurementChartPicture")!,
            "", list, mode, focus, velocity, pressure, mass)!;
        var of = a.GetType("Grt.App.Views.MeasurementChartLayout")!.GetMethod("Of")!;
        return new(of.Invoke(null, [picture, new Size(900, 500), null])!);
    }

    static Assembly Build()
    {
        string app = Path.Combine(GmpLoads.Root, "src", "Grt.App");
        var number = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(app, "ViewModels", "ResultView.cs"))).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "ChargeNumber");
        string stubs = $$"""
            using System.Globalization;
            using Grt.Core;
            namespace Grt.App { public static class Strings { public static string Get(string key) => key; } }
            namespace Grt.App.ViewModels
            {
                public static class ResultView
                {
                    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
                    {{number.ToFullString()}}
                }
            }
            """;
        const string usings = "global using System;\nglobal using System.Collections.Generic;\nglobal using System.Linq;\n";
        var options = new CSharpParseOptions(LanguageVersion.CSharp12);
        var trees = new[] { usings, stubs, File.ReadAllText(Path.Combine(app, "ViewModels", "MeasurementChartPicture.cs")),
            File.ReadAllText(Path.Combine(app, "Views", "MeasurementChartLayout.cs")) }.Select(s => CSharpSyntaxTree.ParseText(s, options));
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(LoadDocument), typeof(Point) }.Select(t => t.Assembly.Location))
            .Where(p => p.Length > 0).DistinctBy(Path.GetFileName).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("GmpChartHarness", trees, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var dll = new MemoryStream();
        var emitted = compilation.Emit(dll);
        if (!emitted.Success)
            throw new InvalidOperationException("GMP's MeasurementChartLayout no longer compiles here; bring ShotChart in step with it:\n"
                + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(dll.ToArray());
    }
}
