using System.Reflection;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ogive.Tests;

/// <summary>GMP's ballistic calculator's powder temperature step, run from GMP's own source. The step is
/// the private <c>BallisticViewModel.PowderTempDelta</c> in Grt.App, which cannot be referenced whole (an Avalonia app). So
/// at test time this reads GMP's BallisticViewModel.cs from its checkout, takes out with Roslyn, as they are written: the
/// method, the fields it uses, the constructor's lines that set them (<c>_load</c>, <c>_loadPtC</c>, <c>_simMs</c> and the
/// locals they need) and <c>ResultView.HasNumbers</c> from ResultView.cs; compiles them into a small class and runs GMP's
/// own code. Nothing is copied by hand: if GMP's step changes shape so it no longer compiles here, <see cref="Open"/>
/// throws with GMP's file, the compiler's errors and what to do, and the parity tests fail.</summary>
static class GmpCalculator
{
    public static string BallisticSource => Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "BallisticViewModel.cs");
    public static string ResultViewSource => Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "ResultView.cs");

    static readonly string[] Fields = ["_load", "_settings", "_loadPtC", "_simMs", "_ptDelta"];
    // the constructor's lines the step depends on: these locals declared, these fields set (GMP's own order kept)
    static readonly string[] Locals = ["snapshot", "p", "run"];
    static readonly string[] Assigned = ["_load", "_loadPtC", "_simMs"];

    static readonly Lazy<Type> Harness = new(Build);

    /// <summary>GMP's calculator opened on <paramref name="doc"/> as its constructor opens it (no ladder step). With
    /// <paramref name="rawSpeed"/> the load's own speed is taken as 0 after GMP has decided it is usable, so GMP's delta
    /// (its run's speed less that) is the speed of its run itself, every bit (x − 0.0 is x).</summary>
    public static Calc Open(LoadDocument doc, Settings settings, bool rawSpeed = false) =>
        new(Activator.CreateInstance(Harness.Value, doc, settings, (double?)null, rawSpeed)!);

    public sealed class Calc(object o)
    {
        readonly Type _t = o.GetType();
        T Get<T>(string name) => (T)_t.GetProperty(name)!.GetValue(o)!;

        /// <summary>GMP's PowderTempDelta(tempC): the change in muzzle speed against the load's own; 0 at the load's own
        /// temperature; null when a run has no result.</summary>
        public double? Delta(double tempC)
        {
            try { return (double?)_t.GetMethod("Delta")!.Invoke(o, [tempC]); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        /// <summary>GMP ran the engine for this temperature (its cache holds it): false for the load's own temperature.</summary>
        public bool Ran(double tempC) => (bool)_t.GetMethod("Ran")!.Invoke(o, [tempC])!;

        /// <summary>GMP's load's own speed, null when its run is not usable (GMP's _simMs).</summary>
        public double? SimMs => (double?)_t.GetProperty("SimMs")!.GetValue(o);
        public double LoadPtC => Get<double>("LoadPtC");
    }

    static Type Build()
    {
        string file = BallisticSource;
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.CSharp12), file);
        var root = tree.GetCompilationUnitRoot();
        var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == "BallisticViewModel")
            ?? throw Changed(file, "it has no class BallisticViewModel");
        var method = cls.Members.OfType<MethodDeclarationSyntax>().SingleOrDefault(m => m.Identifier.Text == "PowderTempDelta")
            ?? throw Changed(file, "BallisticViewModel has no single PowderTempDelta method");
        var fields = cls.Members.OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => Fields.Contains(v.Identifier.Text))).ToList();
        foreach (string f in Fields)
            if (!fields.Any(d => d.Declaration.Variables.Any(v => v.Identifier.Text == f))) throw Changed(file, $"BallisticViewModel has no field {f}");
        var ctor = cls.Members.OfType<ConstructorDeclarationSyntax>().SingleOrDefault(c => c.ParameterList.Parameters.Any(p => p.Identifier.Text == "stepKg"))
            ?? throw Changed(file, "BallisticViewModel has no single constructor taking stepKg");
        var lines = ctor.Body!.Statements.Where(s => Declares(s).Intersect(Locals).Any() || Assigns(s) is { } a && Assigned.Contains(a)).ToList();
        foreach (string l in Locals)
            if (!lines.Any(s => Declares(s).Contains(l))) throw Changed(file, $"its constructor no longer declares {l}");
        foreach (string a in Assigned)
            if (!lines.Any(s => Assigns(s) == a)) throw Changed(file, $"its constructor no longer sets {a}");

        string rvFile = ResultViewSource;
        var rv = CSharpSyntaxTree.ParseText(File.ReadAllText(rvFile), new CSharpParseOptions(LanguageVersion.CSharp12), rvFile).GetCompilationUnitRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>().SingleOrDefault(m => m.Identifier.Text == "HasNumbers")
            ?? throw Changed(rvFile, "ResultView has no single HasNumbers method");

        foreach (var n in fields.Cast<SyntaxNode>().Append(method).Concat(lines).Append(rv))
            if (n.ContainsDiagnostics) throw Changed(file, $"GMP's text does not parse here: {n}");

        // GMP's usings, less the app's own and its UI libraries (nothing the step uses), and GMP's implicit usings
        var usings = root.Usings.Select(u => u.ToString()).Where(u => !u.Contains("CommunityToolkit") && !u.Contains("Grt.App") && !u.Contains("Avalonia"));
        string[] implicitUsings = ["using System;", "using System.Collections.Generic;", "using System.IO;", "using System.Linq;", "using System.Threading;", "using System.Threading.Tasks;"];
        string source = string.Join("\n", implicitUsings.Concat(usings)) + $$"""

            namespace Grt.App.ViewModels.ParityHarness
            {
                public static class ResultView
                {
            {{rv.ToFullString()}}
                }

                public sealed class Calculator
                {
            {{string.Concat(fields.Select(f => f.ToFullString()))}}

                    public Calculator(LoadDocument doc, Settings settings, double? stepKg, bool rawSpeed)
                    {
                        _settings = settings;
            {{string.Concat(lines.Select(s => s.ToFullString()))}}
                        if (rawSpeed && _simMs != null) _simMs = 0.0;
                    }

                    public double? Delta(double tempC) => PowderTempDelta(tempC);
                    public bool Ran(double tempC) => _ptDelta.ContainsKey(tempC);
                    public double? SimMs => _simMs;
                    public double LoadPtC => _loadPtC;

            {{method.ToFullString()}}
                }
            }
            """;

        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(LoadDocument), typeof(Settings), typeof(ObtTool), typeof(XDocument) }.Select(t => t.Assembly.Location))
            .Where(p => p.Length > 0).DistinctBy(Path.GetFileName).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("GmpCalculatorHarness",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var dll = new MemoryStream();
        var emitted = compilation.Emit(dll);
        if (!emitted.Success)
            throw Changed(file, "it no longer compiles in the harness:\n" + string.Join("\n",
                emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())) + "\n--- harness source ---\n" + source);
        return Assembly.Load(dll.ToArray()).GetType("Grt.App.ViewModels.ParityHarness.Calculator")!;
    }

    static IEnumerable<string> Declares(StatementSyntax s) => s switch
    {
        LocalDeclarationStatementSyntax l => l.Declaration.Variables.Select(v => v.Identifier.Text),
        ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: DeclarationExpressionSyntax d } } =>
            d.Designation.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Select(v => v.Identifier.Text),
        _ => [],
    };

    static string? Assigns(StatementSyntax s) =>
        s is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax { Left: IdentifierNameSyntax id } } ? id.Identifier.Text : null;

    static Exception Changed(string file, string what) => new InvalidOperationException(
        $"GMP's ballistic calculator step (BallisticViewModel.PowderTempDelta in {file}) changed shape: {what}. The range-day " +
        "parity test runs GMP's own step and cannot any more. Read GMP's change, bring Ogive's RangeRun in step with it, then " +
        "this harness (tests/Ogive.Tests/GmpCalculator.cs).");
}
