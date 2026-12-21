using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;

namespace Ogive.SelfTest;

/// <summary>GMP's engine on this computer against the same runs on the Mac: each example load Ogive carries is run
/// once and as a 7-step charge ladder, and the results are compared with the ones stored in
/// <c>SelfTest/engine-expected.json</c> (made on the Mac by a test). The report says only whether they are the same
/// to the bit, or how far apart they are at most: never the numbers.</summary>
public static class EngineCheck
{
    /// <summary>The largest relative difference that still passes: a different CPU or maths library may differ in
    /// the last bits, never in anything a handloader could see.</summary>
    public const double Tolerance = 1e-6;

    public static void Run(Context c)
    {
        Report.Section("Engine");
        if (c.Examples.Count == 0) { c.Add(Outcome.Skip, "engine", Examples_.Missing); return; }
        var expected = Expected();
        foreach (var (name, path) in Examples_.Names.Zip(c.Examples))
        {
            try
            {
                var now = Measure(path);
                // Ogive's own path to the numbers (the canvas) gives GMP's, to the bit
                using (var session = LoadSession.Open(path))
                {
                    var shown = session.RunNow();
                    double[] ogive = [shown.Result.MuzzleVelocity, shown.Result.MaxPressure, shown.Result.MuzzlePressure, shown.Result.MuzzleTime];
                    double[] gmp = [now.Single[0], now.Single[1], now.Single[2], now.Single[4]];
                    if (!ogive.SequenceEqual(gmp)) { c.Add(Outcome.Fail, $"engine: {name}", "Ogive's canvas does not give GMP's numbers for this load"); continue; }
                }
                if (expected?[name] is not JsonObject want) { c.Add(Outcome.Skip, $"engine: {name}", "no stored result for this load in this build"); continue; }
                var then = Result.From(want);
                double worst = Worst(then.Single, now.Single);
                worst = Math.Max(worst, Worst(then.Ladder, now.Ladder));
                bool same = then.Single.SequenceEqual(now.Single) && then.Ladder.SequenceEqual(now.Ladder) && then.CurveHash == now.CurveHash && then.Points == now.Points;
                bool ok = worst <= Tolerance && then.Single.Length == now.Single.Length && then.Ladder.Length == now.Ladder.Length && Math.Abs(then.Points - now.Points) <= 1;
                c.Add(ok ? Outcome.Pass : Outcome.Fail, $"engine: {name}", same
                    ? "one run and a 7-step ladder: the same as on the Mac, to the bit"
                    : $"one run and a 7-step ladder: largest difference from the Mac {worst:0.0e+0} of the value (limit {Tolerance:0e+0}); curve {(then.CurveHash == now.CurveHash ? "the same" : "differs in the last bits")}, {now.Points} points (Mac {then.Points})");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                c.Add(Outcome.Fail, $"engine: {name}", SelfTest.Short(e));
            }
        }
    }

    static double Worst(double[] a, double[] b)
    {
        if (a.Length != b.Length) return double.PositiveInfinity;
        double worst = 0;
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i]) continue;
            if (!double.IsFinite(a[i]) || !double.IsFinite(b[i])) return double.PositiveInfinity;
            worst = Math.Max(worst, Math.Abs(a[i] - b[i]) / Math.Max(Math.Abs(a[i]), Math.Abs(b[i])));
        }
        return worst;
    }

    /// <summary>The stored results, or null when this build carries none.</summary>
    static JsonObject? Expected()
    {
        using var stream = typeof(EngineCheck).Assembly.GetManifestResourceStream("Ogive.SelfTest.engine-expected.json");
        return stream == null ? null : JsonNode.Parse(stream) as JsonObject;
    }

    /// <summary>What is compared for one load: the run's single numbers, the hash of its whole curve and its length,
    /// and velocity and pressure at each ladder step.</summary>
    public sealed record Result(double[] Single, string CurveHash, int Points, double[] Ladder)
    {
        public JsonObject ToJson() => new()
        {
            ["single"] = new JsonArray([.. Single.Select(v => (JsonNode)JsonValue.Create(v))]),
            ["curve"] = CurveHash,
            ["points"] = Points,
            ["ladder"] = new JsonArray([.. Ladder.Select(v => (JsonNode)JsonValue.Create(v))]),
        };

        public static Result From(JsonObject o) => new(
            [.. o["single"]!.AsArray().Select(v => v!.GetValue<double>())], o["curve"]!.GetValue<string>(),
            o["points"]!.GetValue<int>(), [.. o["ladder"]!.AsArray().Select(v => v!.GetValue<double>())]);
    }

    /// <summary>One load through GMP's engine: <c>Interior.Run</c> and a 7-step ladder from 90 to 105 % of its charge.</summary>
    public static Result Measure(string path)
    {
        XDocument xml = GrtLoadFile.Open(path).Snapshot();
        var run = Interior.Run(xml, new Settings());
        double[] single = [run.MuzzleVelocity, run.MaxPressure, run.MuzzlePressure, run.MuzzleEnergy, run.MuzzleTime, run.LoadRatio, run.z, run.Efficiency];
        var bytes = new List<byte>();
        foreach (var p in run.Points)
            foreach (double v in new[] { p.pressure, p.velocity, p.time, p.xp })
                bytes.AddRange(BitConverter.GetBytes(v));
        string hash = Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..16].ToLowerInvariant();
        var (_, parsed) = GrtLoad.Parse(xml);
        var sweep = LadderSweep.Run(xml, new Settings(), parsed.mc * 0.9, parsed.mc * 1.05, 7, CancellationToken.None);
        double[] ladder = [.. sweep.Points.SelectMany(p => new[] { p.VelocityMs, p.PressureBar })];
        return new Result(single, hash, run.Points.Count, ladder);
    }

    /// <summary>The stored file's text for these example loads (the test that writes it calls this).</summary>
    public static string ExpectedJson(IEnumerable<(string Name, string Path)> loads)
    {
        var root = new JsonObject();
        foreach (var (name, path) in loads) root[name] = Measure(path).ToJson();
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n";
    }
}
