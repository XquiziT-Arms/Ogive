using System.Text;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>The formula parser, which reads what the user types (and what a recipe file holds).
/// Whatever the text, it parses or names a problem, never throws, never recurses past its depth, and a formula that
/// parsed always gives a finite number or NaN.</summary>
public class BatchFormulaFuzzTests
{
    static readonly IReadOnlyDictionary<string, double> Values = BatchTable.Names.ToDictionary(n => n, n => 1.5 + n.Length);

    static void AssertParse(string? text, string what)
    {
        try
        {
            var f = BatchFormula.Parse(text, BatchTable.Names, out var problem);
            if (f == null)
            {
                Assert.NotNull(problem);
                Assert.False(string.IsNullOrWhiteSpace(problem!.Text), what);
                Assert.InRange(problem.Position, 0, (text ?? "").Length + 1);   // 1-based; one past the end for "expected more"
            }
            else
            {
                Assert.Null(problem);
                double v = f.Evaluate(Values);
                Assert.True(double.IsFinite(v) || double.IsNaN(v), what);
                Assert.All(f.Uses, u => Assert.Contains(u, BatchTable.Names));
                // what it reads back as parses the same way
                var again = BatchFormula.Parse(f.Expression, BatchTable.Names, out _);
                Assert.NotNull(again);
                Assert.Equal(v, again!.Evaluate(Values));
            }
            var list = BatchFormula.ParseList(text, BatchTable.Names, out var problems);
            Assert.True(list.Count <= BatchFormula.MaxFormulas, what);
            Assert.All(problems, p => Assert.False(string.IsNullOrWhiteSpace(p.Text)));
        }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException)
        {
            Assert.Fail($"{what}: threw {e.GetType().Name}: {e.Message}");
        }
    }

    [Fact]
    public void Random_formulas_parse_or_say_why_and_never_throw()
    {
        var rng = new Random(Corpus.Seed);
        string[] pieces = ["velocity", "charge", "pressure", "maxpressure", "burnout", "wind", "(", ")", "(", ")", "+", "-", "*", "/", "^", "×", "÷", "−",
            ",", "1", "2.5", "1e3", "1e999", "0", ".", "e", "abs(", "sqrt(", "min(", "max(", "round(", "ln(", "exp(", "system(", " ", "=", "#",
            "\n", "\0", "😀", "\uD800", "\"", "'", ";", "a.b", "_", "x1", "$", "{0}"];
        for (int i = 0; i < 5000; i++)
        {
            var sb = new StringBuilder();
            int n = rng.Next(0, 40);
            for (int j = 0; j < n; j++) sb.Append(pieces[rng.Next(pieces.Length)]);
            AssertParse(sb.ToString(), $"random {i}: {sb}");
        }
    }

    [Fact]
    public void Mutated_formulas_never_throw()
    {
        string[] good = ["velocity / charge", "round(maxpressure - pressure, 1)", "-(1 + 2) * 3 ^ 2 ^ 0.5", "max(velocity, 2900) / sqrt(abs(charge))"];
        var rng = new Random(Corpus.Seed + 1);
        foreach (var g in good)
            for (int i = 0; i < 500; i++)
            {
                var chars = g.ToCharArray().ToList();
                for (int k = rng.Next(1, 4); k > 0; k--)
                {
                    int at = rng.Next(chars.Count + 1);
                    switch (rng.Next(3))
                    {
                        case 0 when chars.Count > 0 && at < chars.Count: chars.RemoveAt(at); break;
                        case 1: chars.Insert(at, (char)rng.Next(0, 0x3000)); break;
                        default: if (chars.Count > 0) chars[Math.Min(at, chars.Count - 1)] = "()+-*/^,.e 0"[rng.Next(12)]; break;
                    }
                }
                AssertParse(new string(chars.ToArray()), $"{g} mutated {i}");
            }
    }

    [Fact]
    public void Deep_long_and_odd_inputs_stop_at_the_limits()
    {
        AssertParse(null, "null");
        AssertParse("", "empty");
        AssertParse(new string('(', 10_000) + "1" + new string(')', 10_000), "deep parentheses");
        AssertParse(string.Concat(Enumerable.Repeat("-", 10_000)) + "1", "many minus signs");
        AssertParse(string.Concat(Enumerable.Repeat("sqrt(", 400)) + "1" + new string(')', 400), "deep calls");
        AssertParse(string.Join("^", Enumerable.Repeat("2", 300)), "a long power tower");
        AssertParse(new string('9', 400), "a long number");
        AssertParse(string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"f{i} = {i}")), "many lines");
        Assert.Equal(FormulaError.TooDeep, Problem(new string('(', BatchFormula.MaxDepth + 1) + "1" + new string(')', BatchFormula.MaxDepth + 1)));
        Assert.Equal(FormulaError.TooDeep, Problem(string.Concat(Enumerable.Repeat("-", BatchFormula.MaxDepth + 1)) + "1"));
        Assert.NotNull(BatchFormula.Parse(new string('(', BatchFormula.MaxDepth - 2) + "1" + new string(')', BatchFormula.MaxDepth - 2), BatchTable.Names, out _));
    }

    static FormulaError Problem(string text)
    {
        Assert.Null(BatchFormula.Parse(text, BatchTable.Names, out var p));
        return p!.Error;
    }
}
