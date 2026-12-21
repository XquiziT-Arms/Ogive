using System.Globalization;
using System.Text.RegularExpressions;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Drift guards for the rules Ogive copies from GMP's App, which it does not
/// compile, so no test can run GMP's own. Each guard reads both GMP's source and Ogive's and checks that the copied lines
/// still say the same thing (with Ogive's names put in): if GMP changes one, the guard fails and names the place to bring
/// Ogive in step. The bulk density maths is guarded by running GMP's own source (Round20DataSafetyTests, GmpPcd).</summary>
public class Round20GuardTests
{
    static string Gmp(params string[] parts) => File.ReadAllText(Path.Combine([GmpLoads.Root, "src", .. parts]));

    static string Ogive(params string[] parts)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        Assert.NotNull(d);
        return File.ReadAllText(Path.Combine([d!.FullName, "src", "Ogive", .. parts]));
    }

    /// <summary>The text with every run of white space made one space, so a reflowed line still matches.</summary>
    static string Flat(string s) => Regex.Replace(s, @"\s+", " ");

    static string Line(string flat, string start, string file)
    {
        int at = flat.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{file} no longer has \"{start}\"");
        Assert.True(flat.IndexOf(start, at + 1, StringComparison.Ordinal) < 0, $"{file} has \"{start}\" more than once");
        return flat[at..(flat.IndexOf(';', at) + 1)];
    }

    [Fact]
    public void The_BNP1_save_rule_is_still_GMPs_SaveBnp1()
    {
        const string gmpFile = "Grt.App/ViewModels/PowderCalibrationViewModel.cs", ogiveFile = "src/Ogive/Core/Fitting.cs";
        string gmp = Flat(Gmp("Grt.App", "ViewModels", "PowderCalibrationViewModel.cs"));
        int save = gmp.IndexOf("async Task SaveBnp1()", StringComparison.Ordinal);
        Assert.True(save >= 0, $"{gmpFile} has no SaveBnp1");
        int set = gmp.IndexOf("store.SetLine(powder.Key, entry);", save, StringComparison.Ordinal);
        Assert.True(set > save, $"{gmpFile}'s SaveBnp1 no longer writes the User line with store.SetLine(powder.Key, entry)");
        gmp = gmp[save..set];   // SaveBnp1 up to its write
        string ours = Flat(Ogive("Core", "Fitting.cs"));
        string Rename(string s) => s.Replace("_bnp1Loaded", "loaded").Replace("_bnp1FromFit", "fromFit")
            .Replace("Bnp1BaseKind", "kind").Replace("DateTime.UtcNow", "utcNow");

        // "edited": a changed Ba or base, or no entry loaded
        Assert.Equal(Rename(Line(gmp, "bool edited = ", gmpFile)), Line(ours, "bool edited = ", ogiveFile));
        // an unedited starting value, User line or seed is not written
        Assert.Equal(Rename(Line(gmp, "if (!_bnp1FromFit && !edited", gmpFile)).Replace("return;", "return null;"),
            Line(ours, "if (!fromFit && !edited", ogiveFile));
        // what is written: a User line, fitted or the user's own, with the settings it was calibrated with
        string entry = Rename(Line(gmp, "var entry = ", gmpFile));
        Assert.Contains("(fromFit ? new Bnp1Entry(kind, ba, \"fitted\", names, utcNow) : new Bnp1Entry(kind, ba, \"user\", null, utcNow)) with", entry);
        Assert.Contains("return (fromFit ? new Bnp1Entry(kind, ba, \"fitted\", names, utcNow) : new Bnp1Entry(kind, ba, \"user\", null, utcNow)) with", ours);
        // (GMP's comment between the two halves is left out: GMP's public copy words it differently)
        Assert.Contains("Id = before?.Id, Name = store.FreeName(powder.Key, name, before?.Id), Note = before?.Note, //", entry);
        Assert.Contains(" Covolume = _settings.Bnp1Covolume, HeatLoss = _settings.Bnp1HeatLoss,", entry);
        Assert.Contains("Id = before?.Id, Name = store.FreeName(powder, name, before?.Id), Note = before?.Note", ours);
        // what Undo puts back: the line whose name was kept, else nothing (a new line is taken out again)
        Assert.Equal(Line(gmp, "var before = ", gmpFile).Replace("var before", "before"),
            Line(ours, "before = line is not null", ogiveFile));
        // the names a fit records: the checked files' names, comma separated
        Assert.Contains("var names = string.Join(\", \", Checked().Select(f => System.IO.Path.GetFileName(f.Path)));", gmp);
        Assert.Contains("string.Join(\", \", paths.Select(Path.GetFileName))", ours);
    }

    [Fact]
    public void Photos_are_still_stored_as_GMPs_gallery_stores_them()
    {
        string gmp = Gmp("Grt.App", "Services", "GalleryImages.cs");
        long Const(string name)
        {
            var m = Regex.Match(gmp, $@"public const (?:int|long) {name} = ([0-9_]+)(?:L)?;");
            Assert.True(m.Success, $"GMP's GalleryImages has no constant {name}");
            return long.Parse(m.Groups[1].Value.Replace("_", ""), CultureInfo.InvariantCulture);
        }
        Assert.Equal(EntryPhotos.JpegQuality, Const("JpegQuality"));
        Assert.Equal(EntryPhotos.MaxPixels, Const("MaxPixels"));
        Assert.Contains("data.Length == 0 ? null : SKCodec.Create(new MemoryStream(data))", gmp);
        Assert.Contains("(long)codec.Info.Width * codec.Info.Height > MaxPixels", gmp);
        Assert.Contains("(long)codec.Info.Width * codec.Info.Height > MaxPixels", Ogive("Core", "EntryPhotos.cs"));
    }

    [Fact]
    public void Shot_group_figures_are_still_written_in_GMPs_formats()
    {
        string core = Flat(Gmp("Grt.Core", "ShotGroup.cs"));
        string app = Flat(Gmp("Grt.App", "ViewModels", "ShotGroupViewModel.cs"));
        string ours = Flat(Ogive("Core", "ShotGroups.cs"));
        (string Format, string Suffix) Of(string text, string pattern, string where)
        {
            var m = Regex.Match(text, pattern);
            Assert.True(m.Success, $"{where} no longer matches {pattern}");
            return (m.Groups["f"].Value, m.Groups["s"].Value);
        }
        const string F = "\\.ToString\\(\"(?<f>[0-9.#]+)\", ", S = " \\+ \"(?<s>[^\"]+)\"";
        // MOA and MIL: Grt.Core's MoaText/MilText against Ogive's ShotGroupText.Moa/Mil
        Assert.Equal(Of(core, "MoaText\\(double mm, double distanceM\\) => Moa\\(mm, distanceM\\)" + F + "CultureInfo\\.InvariantCulture\\)" + S, "Grt.Core/ShotGroup.cs"),
            Of(ours, "Moa\\(double mm, double distanceM\\) => ShotGroupUnits\\.Moa\\(mm, distanceM\\)" + F + "Loc\\.Culture\\)" + S, "ShotGroups.cs"));
        Assert.Equal(Of(core, "MilText\\(double mm, double distanceM\\) => Mil\\(mm, distanceM\\)" + F + "CultureInfo\\.InvariantCulture\\)" + S, "Grt.Core/ShotGroup.cs"),
            Of(ours, "Mil\\(double mm, double distanceM\\) => ShotGroupUnits\\.Mil\\(mm, distanceM\\)" + F + "Loc\\.Culture\\)" + S, "ShotGroups.cs"));
        // lengths: inches with three decimals, millimetres with two (GMP's ShotGroupViewModel.Length)
        Assert.Equal(Of(app, "\\(mm / 25\\.4\\)" + F + "Inv\\)" + S, "ShotGroupViewModel.Length"),
            Of(ours, "\\(mm / MmPerInch\\)" + F + "Loc\\.Culture\\) \\+ \\(unit \\? \"(?<s>[^\"]+)\"", "ShotGroupText.Length"));
        Assert.Equal(Of(app, ": mm" + F + "Inv\\)" + S, "ShotGroupViewModel.Length"),
            Of(ours, ": mm" + F + "Loc\\.Culture\\) \\+ \\(unit \\? \"(?<s>[^\"]+)\"", "ShotGroupText.Length"));
        Assert.Contains("const double MmPerInch = 25.4;", ours);
        // the extreme spread without a scale, in pixels
        Assert.Equal(Of(app, "st\\.EsPx" + F + "Inv\\)" + S, "ShotGroupViewModel"), Of(ours, "px" + F + "Loc\\.Culture\\)" + S, "ShotGroupText.Px"));
    }

    [Fact]
    public void The_UBCS_chart_still_writes_only_when_a_box_changed_as_GMPs_does()
    {
        string gmp = Flat(Gmp("Grt.App", "ViewModels", "UbcsViewModel.cs"));
        string ours = Flat(Ogive("Features", "Entries", "UbcsChartViewModel.cs"));
        foreach (string line in new[]
                 {
                     "public bool Changed => Code != _start;",
                     "public string Code => Ubcs.Format(Boxes.Select(b => b.Code).ToList());",
                     "_start = Code;",
                 })
        {
            Assert.Contains(line, gmp);
            Assert.Contains(line, ours);
        }
        Assert.Contains("while (await dialogs.ShowUbcsAsync(vm) && vm.Changed)", gmp);   // OK writes only a changed chart
        Assert.Contains("if (Chart is { Changed: true } chart && _chartFor != null) _chartFor.Text = chart.Code;",
            Flat(Ogive("Features", "Entries", "EntriesViewModel.cs")));
    }
}
