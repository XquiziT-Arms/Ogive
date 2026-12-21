using System.Text;
using Grt.Core;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>The variation CSV, a file the user picks (or pastes). Whatever it holds, it reads without
/// throwing, within its limits, every value a finite number of a column it names, and every problem with its text.</summary>
public class BatchVariationsFuzzTests
{
    const string Good = "﻿name,charge [gr],seating [in],barrel [in],temperature [°C]\r\n" +
                        "\"low, cold\",40.5,0.25,24,-10\r\nmid,41.5,,,\r\nhigh,42.5,0.3,26,35\r\n";

    static void AssertRead(string? text, string what)
    {
        BatchVariations v;
        try { v = BatchVariations.Parse(text, UnitSet.Metric); }
        catch (Exception e) { Assert.Fail($"{what}: threw {e.GetType().Name}: {e.Message}"); return; }
        Assert.True(v.Rows.Count <= BatchVariations.MaxRows, what);
        Assert.True(v.Columns.Count <= BatchVariations.MaxColumns, what);
        Assert.True(v.Problems.Count <= BatchVariations.MaxProblems + 1, what);
        foreach (var r in v.Rows)
        {
            Assert.True(r.Name.Length <= BatchVariations.MaxLabel + 1, what);
            foreach (var (f, value) in r.Values)
            {
                Assert.True(double.IsFinite(value), $"{what}: {value}");
                Assert.Contains(v.Columns, c => c.Field == f);
            }
        }
        foreach (var p in v.Problems) Assert.False(string.IsNullOrWhiteSpace(p.Text), what);
    }

    [Fact]
    public void Every_damaged_variation_csv_reads_within_its_limits()
    {
        var good = Encoding.UTF8.GetBytes(Good);
        AssertRead(Good, "good");
        Assert.True(BatchVariations.Parse(Good, UnitSet.Metric).Ok);
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good, 80))
        {
            AssertRead(Encoding.UTF8.GetString(bytes), name);
            AssertRead(Encoding.Latin1.GetString(bytes), name + " (latin-1)");
            count++;
        }
        Assert.True(count > 80, $"{count} cases");
    }

    [Fact]
    public void Random_text_of_csv_characters_never_throws()
    {
        var rng = new Random(Corpus.Seed);
        string[] pieces = [",", ";", "\t", "\"", "\"\"", "\n", "\r\n", "\r", " ", "1", "41.5", "-", "e", "1e308", "NaN", "∞", "[gr]", "(in)",
            "charge", "seating", "barrel", "name", "temperature", "[", "]", "﻿", "\0", "😀", "\uD800", "=cmd", ",,,,", "0,5"];
        for (int i = 0; i < 2000; i++)
        {
            var sb = new StringBuilder();
            int n = rng.Next(0, 60);
            for (int j = 0; j < n; j++) sb.Append(pieces[rng.Next(pieces.Length)]);
            AssertRead(sb.ToString(), $"random {i}: {sb}");
        }
    }

    [Fact]
    public void Edge_inputs_hold_to_the_limits()
    {
        AssertRead(null, "null");
        AssertRead(new string('"', 100_000), "quotes");
        AssertRead("charge [gr]\n" + new string('1', 100_000), "long number");
        AssertRead(string.Join(",", Enumerable.Repeat("charge", 500)) + "\n1", "many same columns");
        AssertRead(string.Join(",", Enumerable.Range(0, 500).Select(i => "c" + i)) + "\n1", "many unknown columns");
        var wide = string.Join(",", Enumerable.Repeat("x", 10_000));
        AssertRead("charge [gr]\n" + wide, "many cells");
        var big = new StringBuilder("charge [gr]\n");
        while (big.Length <= BatchVariations.MaxChars) big.Append("41.5\n");
        var tooBig = BatchVariations.Parse(big.ToString(), UnitSet.Metric);
        Assert.Contains(tooBig.Problems, p => p.Error == CsvError.TooBig);
        Assert.Empty(tooBig.Rows);
        var lines = new StringBuilder("name,charge [gr]\n");
        for (int i = 0; i < 300; i++) lines.Append("x,bad\n");
        Assert.True(BatchVariations.Parse(lines.ToString(), UnitSet.Metric).Problems.Count <= BatchVariations.MaxProblems + 1);
    }
}
