using System.Reflection;
using Grt.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ogive.Tests;

/// <summary>GMP's ★ on the bulk density (Pcd) row, run from GMP's own source. Ogive's
/// <c>Ogive.Core.BulkDensity</c> is a copy of the maths in GMP's App (PcdViewModel.Recompute and PcdCase), which Ogive
/// does not compile. So at test time this reads GMP's PcdViewModel.cs, takes out with Roslyn, as written: WaterDensity,
/// WaterVolumePerKg, Recompute and ToKg from PcdViewModel, and Read, IsBlank, Powder, Water, IsComplete and IsBad from
/// PcdCase; and compiles them with small stand-ins for the UI parts (the text properties, the averages' texts, the
/// number parse, which reads the plain "1234.5" form only). If GMP's maths changes shape so it no longer compiles here,
/// <see cref="Open"/> throws with GMP's file, the compiler's errors and what to do, and the drift guard fails.</summary>
static class GmpPcd
{
    public static string Source => Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "PcdViewModel.cs");

    static readonly string[] OwnerMembers = ["WaterDensity", "WaterVolumePerKg", "Recompute", "ToKg"];
    static readonly string[] CaseMembers = ["Read", "IsBlank", "Powder", "Water", "IsComplete", "IsBad"];

    static readonly Lazy<Type> Harness = new(Build);

    /// <summary>GMP's assistant with its weights in <paramref name="mass"/> (the charge's display unit).</summary>
    public static Pcd Open(UnitDef mass) => new(Activator.CreateInstance(Harness.Value, mass)!);

    public sealed class Pcd(object o)
    {
        readonly Type _t = o.GetType();

        /// <summary>Types the three boxes of case <paramref name="i"/> (0-based) and recomputes, as GMP's boxes do.</summary>
        public void Type(int i, string empty, string powder, string water)
        {
            try { _t.GetMethod("Type")!.Invoke(o, [i, empty, powder, water]); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }

        public double? Result => (double?)_t.GetProperty("Result")!.GetValue(o);
        public double? CaseVolume => (double?)_t.GetProperty("CaseVolume")!.GetValue(o);
        public bool AnyBad => (bool)_t.GetProperty("AnyBad")!.GetValue(o)!;
        public int Complete => (int)_t.GetProperty("Complete")!.GetValue(o)!;
        public double? Powder(int i) => (double?)_t.GetMethod("PowderOf")!.Invoke(o, [i]);
        public double? Water(int i) => (double?)_t.GetMethod("WaterOf")!.Invoke(o, [i]);
    }

    static Type Build()
    {
        string file = Source;
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.CSharp12), file).GetCompilationUnitRoot();
        var owner = Class(root, file, "PcdViewModel");
        var pcdCase = Class(root, file, "PcdCase");
        var ownerMembers = Take(owner, file, OwnerMembers);
        var caseMembers = Take(pcdCase, file, CaseMembers);
        foreach (var n in ownerMembers.Concat(caseMembers))
            if (n.ContainsDiagnostics) throw Changed(file, $"GMP's text does not parse here: {n}");

        var usings = root.Usings.Select(u => u.ToString()).Where(u => !u.Contains("CommunityToolkit") && !u.Contains("Grt.App") && !u.Contains("Avalonia"));
        string[] implicitUsings = ["using System;", "using System.Collections.Generic;", "using System.IO;", "using System.Linq;", "using System.Globalization;"];
        string source = string.Join("\n", implicitUsings.Concat(usings).Distinct()) + $$"""

            namespace Grt.App.ViewModels.ParityHarness
            {
                static class Strings { public static string Format(string key, params object[] args) => key; }

                static class FieldViewModel
                {
                    // stand-in: the plain invariant form only (the tests type nothing else)
                    internal static bool TryParse(string text, out double v) =>
                        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
                }

                public sealed class PcdViewModel
                {
                    readonly UnitDef _mass;
                    public PcdViewModel(UnitDef mass)
                    {
                        _mass = mass;
                        Cases = Enumerable.Range(1, 10).Select(_ => new PcdCase(this)).ToList();
                    }
                    public List<PcdCase> Cases { get; }
                    string PowderText { get; set; } = "";
                    string WaterText { get; set; } = "";
                    string ResultText { get; set; } = "";
                    string CaseVolumeText { get; set; } = "";
                    string CountText { get; set; } = "";
                    string? Error { get; set; }
                    public double? Result { get; private set; }
                    public double? CaseVolume { get; private set; }
                    void UpdateCanApply() { }
                    internal string ShowMass(double kg) => "";
                    string ShowDensity(double v) => "";
                    string ShowVolume(double v) => "";

                    public void Type(int i, string empty, string powder, string water)
                    {
                        (Cases[i].EmptyText, Cases[i].PowderFilledText, Cases[i].WaterFilledText) = (empty, powder, water);
                        Recompute();
                    }
                    public bool AnyBad => Cases.Any(c => c.IsBad);
                    public int Complete => Cases.Count(c => c.IsComplete);
                    public double? PowderOf(int i) => Cases[i].Powder;
                    public double? WaterOf(int i) => Cases[i].Water;

            {{string.Concat(ownerMembers.Select(m => m.ToFullString()))}}
                }

                public sealed class PcdCase
                {
                    readonly PcdViewModel _owner;
                    internal PcdCase(PcdViewModel owner) => _owner = owner;
                    public string EmptyText { get; set; } = "";
                    public string PowderFilledText { get; set; } = "";
                    public string WaterFilledText { get; set; } = "";

            {{string.Concat(caseMembers.Select(m => m.ToFullString()))}}
                }
            }
            """;

        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[] { typeof(UnitDef), typeof(Grt.Engine.Units) }.Select(t => t.Assembly.Location))
            .Where(p => p.Length > 0).DistinctBy(Path.GetFileName).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("GmpPcdHarness",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var dll = new MemoryStream();
        var emitted = compilation.Emit(dll);
        if (!emitted.Success)
            throw Changed(file, "it no longer compiles in the harness:\n" + string.Join("\n",
                emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString())) + "\n--- harness source ---\n" + source);
        return Assembly.Load(dll.ToArray()).GetType("Grt.App.ViewModels.ParityHarness.PcdViewModel")!;
    }

    static ClassDeclarationSyntax Class(CompilationUnitSyntax root, string file, string name) =>
        root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.Text == name)
        ?? throw Changed(file, $"it has no class {name}");

    /// <summary>The named members of <paramref name="cls"/>, each exactly once (a field, a property or a method).</summary>
    static List<MemberDeclarationSyntax> Take(ClassDeclarationSyntax cls, string file, string[] names)
    {
        var list = new List<MemberDeclarationSyntax>();
        foreach (string n in names)
        {
            var found = cls.Members.Where(m => Name(m) == n).ToList();
            if (found.Count != 1) throw Changed(file, $"{cls.Identifier.Text} has {found.Count} members named {n}, not one");
            list.Add(found[0]);
        }
        return list;
    }

    static string? Name(MemberDeclarationSyntax m) => m switch
    {
        MethodDeclarationSyntax x => x.Identifier.Text,
        PropertyDeclarationSyntax x => x.Identifier.Text,
        FieldDeclarationSyntax x when x.Declaration.Variables.Count == 1 => x.Declaration.Variables[0].Identifier.Text,
        _ => null,
    };

    static Exception Changed(string file, string what) => new InvalidOperationException(
        $"GMP's bulk density assistant (PcdViewModel in {file}) changed shape: {what}. The drift guard runs GMP's own maths " +
        "and cannot any more. Read GMP's change, bring Ogive's BulkDensity (src/Ogive/Core/BulkDensity.cs) and its " +
        "PcdViewModel in step with it, then this harness (tests/Ogive.Tests/GmpPcd.cs).");
}
