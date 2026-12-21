using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;
using Avalonia.Input;

namespace Ogive.Tests.Journeys;

/// <summary>Journey 2: someone who has used GMP for years opens their own load. Every number on the canvas is GMP's
/// engine's number for the same file; a 7-step ladder, the card PDF and the ladder CSV; saved, the file reads in GMP's
/// reader with nothing different but the edits.</summary>
public class LongTimeUserJourney
{
    static XDocument Xml(string path) => GrtLoadFile.Open(path).Snapshot();

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void Every_number_on_the_canvas_is_GMPs_for_the_same_file(string name) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string file = home.CopyExample(name);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        var s = shell.Session!;
        var r = Interior.Run(Xml(file), new Settings());
        var imperial = Format.Units(shell.Imperial);
        var c = shell.Canvas;
        bool ShowsTheFile() => c.VelocityText == Format.MuzzleVelocity(r.MuzzleVelocity, imperial)
            && c.PressureText == Format.Pressure(r.MaxPressure, imperial);
        void Check()
        {
            Assert.Equal(Format.MuzzleVelocity(r.MuzzleVelocity, imperial), c.VelocityText);
            Assert.Equal(Format.Pressure(r.MaxPressure, imperial), c.PressureText);
            Assert.Equal(Format.Percent(r.LoadRatio, 1), c.FillText);
            Assert.Equal(Format.Percent(r.z, 1), c.BurntText);
            Assert.Equal(Format.Milliseconds(r.MuzzleTime), c.BarrelTimeText);
            Assert.Contains(Format.Energy(r.MuzzleEnergy, imperial), c.EnergyText);
        }
        Check();                                       // first paint: the result on screen is the engine's for this file

        // a step of the charge by its key, then undo: both runs go in the background, and each one reaches the canvas
        // by itself (nothing here runs or shows the load)
        var charge = run.Find<Ogive.Controls.ScrubField>(f => f.Field is FieldViewModel v && v.Def == Fields.Charge, "the charge row");
        charge.Focus();
        var first = s.Latest;
        run.Press(PhysicalKey.ArrowUp);
        await run.Until(() => !ReferenceEquals(s.Latest, first) && !ShowsTheFile(), "the stepped charge to reach the canvas");
        var stepped = s.Latest;
        run.Chord(PhysicalKey.Z);
        await run.Until(() => !ReferenceEquals(s.Latest, stepped) && ShowsTheFile(), "the undone charge to reach the canvas");
        Check();

        // every input the inspector shows is the file's own value in the unit chosen
        var original = GrtLoadFile.Open(file);
        int checkedRows = 0;
        foreach (var f in c.Groups.SelectMany(g => g.Fields).Concat(c.MoreGroups.SelectMany(g => g.Fields)))
        {
            var def = f.Def;
            if (def.Choices != null || def.Quantity is null || f.IsLocked) continue;
            double raw = LoadEdit.GetBase(original, def);
            if (raw == 0 && (def.Standard != null || f.Text == FieldViewModel.Blank)) continue;
            var unit = Format.UnitOf(def, imperial);
            Assert.Equal(Format.Number(unit.FromBase(raw), unit.Decimals), f.Text);
            Assert.Equal(Format.Label(unit), f.UnitLabel);
            checkedRows++;
        }
        Assert.True(checkedRows >= 15, $"only {checkedRows} rows were checked");
        Assert.False(s.Changed);                       // reading changes nothing
    });

    [Fact]
    public void A_ladder_the_card_and_a_save_keep_GMPs_file_intact() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        string name = GmpLoads.Examples[0];
        string file = home.CopyExample(name);
        string pristine = home.CopyExample(name, Directory.CreateDirectory(Path.Combine(home.Root, "pristine")).FullName);
        using var run = home.Start();
        var shell = run.Shell;
        Assert.True(shell.OpenPath(file));
        await run.Computed();
        var s = shell.Session!;

        // ── a 7-step ladder around the load's own charge, in the shown unit
        shell.Page = Page.Ladder;
        run.Settle();
        var ladder = shell.Ladder;
        Assert.Equal(LadderAxis.Charge, ladder.Axis);
        double kg = s.GetBase(Fields.Charge);
        var unit = Format.ChargeUnit(shell.Units);
        double lo = Math.Round(unit.FromBase(kg * 0.94) * 10) / 10, step = Math.Round(unit.FromBase(kg * 0.02) * 10) / 10;
        Assert.True(ladder.From.Commit(lo.ToString("F1", Loc.Culture)));
        Assert.True(ladder.Step.Commit(step.ToString("F1", Loc.Culture)));
        Assert.True(ladder.To.Commit((lo + 6 * step).ToString("F1", Loc.Culture)));
        ladder.RefreshNow();
        var sweep = ladder.Sweep!;
        var steps = sweep.Points.Where(p => Math.Abs(p.ChargeKg - kg) > 1e-12).ToList();   // the load's own step is one of the rows
        Assert.True(sweep.Points.Count >= 7);
        Assert.Equal(sweep.Points.Count, ladder.Rows.Count);
        // each row is GMP's run of the same file at that charge
        var xml = s.Doc.Snapshot();
        foreach (var p in sweep.Points)
        {
            var gmp = LadderDriver.RunAt(xml, new Settings(), p.ChargeKg);
            Assert.Equal(gmp.MuzzleVelocity, p.VelocityMs);
            Assert.Equal(gmp.MaxPressure, p.PressureBar);
        }
        for (int i = 1; i < sweep.Points.Count; i++) Assert.True(sweep.Points[i].ChargeKg > sweep.Points[i - 1].ChargeKg);

        // ── the ladder as a CSV, where the person said
        string csv = Path.Combine(home.Out, "ladder.csv");
        run.Host.TableAnswers.Enqueue(csv);
        await shell.ExportLadderAsync();
        run.Settle();
        Assert.True(File.Exists(csv));
        var bytes = File.ReadAllBytes(csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);   // a spreadsheet opens it right
        string text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal(ladder.Csv(), text);
        Assert.True(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length >= 7 + 1);

        // ── the card as a PDF
        shell.Page = Page.Canvas;
        run.Settle();
        string pdf = Path.Combine(home.Out, "card.pdf");
        run.Host.CardAnswers.Enqueue(pdf);
        await shell.SaveCardAsync();
        if (shell.CardExtra.IsOpen) shell.CardExtra.SaveCommand.Execute(null);
        await shell.CardWork;
        run.Settle();
        Assert.True(File.Exists(pdf), "the card was not written: toast=" + shell.Toast + " asked=" + string.Join(",", run.Host.Asked));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf)[..4]));
        Assert.False(shell.CardExtra.IsOpen);

        // ── the edits, saved
        await run.Recomputed(() => { s.SetBase(Fields.Charge, kg * 1.01); s.SetBase(Fields.SeatingDepth, s.GetBase(Fields.SeatingDepth) + 0.0005); });
        await shell.SaveAsync();
        run.Settle();
        Assert.False(s.Changed);
        Assert.Empty(Directory.GetFiles(home.Loads, "*.tmp*"));        // no litter beside the file

        // GMP's reader opens it; what differs from the original is the edit and what GMP links to it, nothing else
        var before = Flat(Xml(pristine));
        var after = Flat(Xml(file));
        const string In = "GordonsReloadingTool/InnerBallistikInput/";
        // (This tab only, the default): the load also keeps its own model, GMP's four inputs and nothing more
        Assert.Empty(before.Keys.Except(after.Keys));
        var kept = after.Keys.Except(before.Keys).Select(k => k[..k.IndexOf(']')]).Distinct().OrderBy(k => k, StringComparer.Ordinal);
        Assert.Equal(new[] { LoadModel.CompareName, LoadModel.CovolumeName, LoadModel.HeatLossName, LoadModel.ModelName }
            .Select(n => In + "propellant/input[" + n).OrderBy(k => k, StringComparer.Ordinal), kept);
        Assert.NotNull(s.KeptModel);
        Assert.Equal(s.KeptModel, LoadModel.Read(Xml(file)));
        var changed = before.Keys.Where(k => before[k] != after[k]).OrderBy(k => k, StringComparer.Ordinal).ToList();
        // the charge, the seating depth, and the overall length GMP keeps in step with the depth: nothing else
        Assert.Equal([In + "caliber/input[oal]/value", In + "projectile/input[gdepth]/value", In + "propellant/input[mc]/value"], changed);
        // and reads back to the same result the screen showed
        var read = Interior.Run(Xml(file), new Settings());
        Assert.Equal(read.MuzzleVelocity, s.Latest!.Result.MuzzleVelocity);
        Assert.Equal(read.MaxPressure, s.Latest.Result.MaxPressure);
        Assert.True(await run.QuitAsync());
    });

    static Dictionary<string, string> Flat(XDocument d) =>
        d.Descendants().SelectMany(e => e.Attributes().Select(a => (Key: Path_(e) + "/" + a.Name.LocalName, a.Value)))
         .Concat(d.Descendants().Where(e => !e.HasElements).Select(e => (Key: Path_(e) + "#text", Value: e.Value)))
         .GroupBy(x => x.Key).ToDictionary(g => g.Key, g => string.Join("|", g.Select(x => x.Value)));

    static string Path_(XElement e) => string.Join("/", e.AncestorsAndSelf().Reverse().Select(x => x.Name.LocalName + (x.Attribute("name") is { } n ? "[" + n.Value + "]" : "")));
}
