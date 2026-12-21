using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Bullets, Paper, the barrel length planner and Lots joined to the 3.4 sheets. Bundles
/// carry the new side files, the package never holds one, the count form and the fixed keys reach the new sheets, favourite
/// bullets pin in the bullet picker, and Batch's seating and barrel variations are the planners' numbers.</summary>
[Collection("Language")]
public class Wave31IntegTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    static string RepoRoot([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    // ── bundles ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_bundle_carries_the_bullet_lots_string_lots_and_label_texts_and_leaves_tools_label_size_and_QR_at_home()
    {
        var src = new SideStore(TestHome.NewFolder("w31-bundle"));
        string load = Path.Combine(TestHome.NewFolder("w31-bundle-load"), "Load.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        var link = LoadLinks.Of(load, LoadLinks.Read(load)!);
        Assert.True(link.Bullet.Trim().Length > 0);
        Assert.True(BulletLots.Open(src).Change(f =>
        {
            f.Lots.Add(new BulletLot { Id = "b1", Name = "Box 1", Bullet = link.Bullet.ToUpperInvariant(), Pieces = [new BulletPiece { No = 1, WeightKg = 0.0093 }] });
            f.Lots.Add(new BulletLot { Id = "b2", Name = "Other", Bullet = "Some other bullet" });
            f.Tools = new SeatingTools { ComparatorOffsetM = -0.02, MagazineM = 0.072 };
        }, out _));
        Assert.True(LotsData.Open(src).Change(f =>
        {
            f.Lots.Add(new Lot { Id = "p1", Kind = Lot.Powder, Product = "Powder", Number = "24-0815" });
            f.Lots.Add(new Lot
            {
                Id = "r1", Kind = Lot.Primer, Product = "Primers", Number = "L-1", Stock = "stock-7",
                Checks =
                [
                    new LotCheck { Id = "k1", Date = "2026-12-01", Load = link.FileName, OffsetMs = 2.5, Note = "this load" },
                    new LotCheck { Id = "k2", Date = "2026-12-02", Load = "Another load", OffsetMs = -4.0, Note = "private elsewhere" },
                ],
            });
            f.Lots.Add(new Lot { Id = "p9", Kind = Lot.Powder, Product = "Not used", Number = "9" });
            f.Loads.Add(new LoadLots { Load = link, Strings = [new StringLot { Sheet = "s", MassKg = 0.0028, Powder = "p1", Primer = "r1" }] });
        }, out _));
        Assert.True(AmmoLabels.Open(src).Change(f =>
        {
            f.Format = "a4-21";
            f.Qr = false;
            f.Loads.Add(new LoadLabel { Load = link, Date = "2026-12-06", Lot = "Lapua 2025 A", Rifle = "Rifle", Note = "Ladder pick", Copies = 25 });
        }, out _));

        var c = Bundles.Gather(src, File.ReadAllBytes(load), load, LoadLinks.Read(load)!);
        Assert.Equal("b1", Assert.Single(c.Bullets.Lots).Id);   // the load's bullet, by name, any case
        Assert.Null(c.Bullets.Tools.MagazineM);                  // the seating tools stay home
        Assert.Equal(["p1", "r1"], c.Lots.Lots.Select(l => l.Id).Order(StringComparer.Ordinal));
        // A lot carries this load's checks only and no stock item; the store's own file is not changed
        var r1 = c.Lots.Lots.Single(l => l.Id == "r1");
        Assert.Equal("k1", Assert.Single(r1.Checks).Id);
        Assert.Equal("", r1.Stock);
        var home = LotsData.Find(src.Read(LotsData.Kind).Data, "r1")!;
        Assert.Equal((2, "stock-7"), (home.Checks.Count, home.Stock));
        Assert.Equal("Load.grtload", Assert.Single(c.Lots.Loads).Load.Path);
        var label = Assert.Single(c.Labels.Loads);
        Assert.Equal(("Load.grtload", "Lapua 2025 A", 25), (label.Load.Path, label.Lot, label.Copies));

        string bundle = Path.Combine(TestHome.NewFolder("w31-bundles"), "B" + Bundles.Extension);
        Bundles.Write(c, bundle);
        // the store it goes into has its own tools, label size and QR choice, and a lot under p1's id already
        var dst = new SideStore(TestHome.NewFolder("w31-bundle-dst"));
        Assert.True(BulletLots.Open(dst).Change(f => f.Tools = new SeatingTools { MagazineM = 0.071 }, out _));
        Assert.True(LotsData.Open(dst).Change(f => f.Lots.Add(new Lot { Id = "p1", Kind = Lot.Powder, Product = "Mine", Number = "1" }), out _));
        Assert.True(AmmoLabels.Open(dst).Change(f => { f.Format = "letter-30"; f.Qr = true; }, out _));
        var read = Bundles.Read(bundle, dst.Folder, out var problem);
        Assert.True(read != null, problem);
        string dest = Path.Combine(TestHome.NewFolder("w31-imported"), read!.FileName);
        var changed = Bundles.Import(dst, read, dest);
        Assert.Contains(BulletLots.Name, changed);
        Assert.Contains(LotsData.Name, changed);
        Assert.Contains(AmmoLabels.Name, changed);

        var bullets = dst.Read(BulletLots.Kind).Data;
        Assert.Equal("b1", Assert.Single(bullets.Lots).Id);
        Assert.Equal(0.071, bullets.Tools.MagazineM);
        var lots = dst.Read(LotsData.Kind).Data;
        Assert.Equal("Mine", Assert.Single(lots.Lots, l => l.Id == "p1").Product);   // a lot already here is kept as it is
        Assert.Contains(lots.Lots, l => l.Id == "r1");
        Assert.Equal(Path.GetFullPath(dest), Assert.Single(lots.Loads).Load.Path);
        var labels = dst.Read(AmmoLabels.Kind).Data;
        Assert.Equal(("letter-30", true), (labels.Format, labels.Qr));
        var imported = Assert.Single(labels.Loads);
        Assert.Equal((Path.GetFullPath(dest), "Lapua 2025 A"), (imported.Load.Path, imported.Lot));
        Assert.True(Bundles.Taken(dst, dest));
    }

    // ── the package ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every side file Ogive keeps (each <c>SideKind</c> in the app) is on package.sh's must-not list, with its .bak.</summary>
    [Fact]
    public void Every_side_file_is_on_the_packages_must_not_list()
    {
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "packaging", "package.sh"));
        var line = script.Split('\n').First(l => l.Contains("brass-lots") && l.Contains("grep"));
        var pattern = Regex.Match(line, @"'([^']*brass-lots[^']*)'").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(pattern), line);
        var names = typeof(SideStore).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(SideKind<>))
            .Select(f => (string)f.FieldType.GetProperty("Name")!.GetValue(f.GetValue(null))!)
            .Distinct().ToList();
        Assert.True(names.Count >= 18, $"side kinds found: {names.Count}");
        var re = new Regex(pattern, RegexOptions.CultureInvariant);
        foreach (string n in names)
        {
            Assert.Matches(re, "Ogive/" + n + ".json");
            Assert.Matches(re, "Ogive/" + n + ".json.bak");
        }
        Assert.Matches(re, "Ogive/range-journal/w1.journal");
        Assert.DoesNotMatch(re, "Ogive/Lang/en.json");
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────────

    static HashSet<char> CountPlaceholders(string en)
    {
        var at = new HashSet<char>();
        foreach (Match m in Regex.Matches(en, @"\p{L}: \{(\d)\}(?: of \{(\d)\})?"))
            for (int g = 1; g < m.Groups.Count; g++)
                if (m.Groups[g].Success) at.Add(m.Groups[g].Value[0]);
        return at;
    }

    [Fact]
    public void Counts_in_Bullets_Paper_the_barrel_planner_and_Lots_are_in_the_colon_form_in_every_language()
    {
        var all = Review170WordsTests.Languages();
        string[] prefixes = ["Bullets.", "Paper.", "BarrelPlan.", "Lots."];
        var counts = all["en"].Where(e => prefixes.Any(p => e.Key.StartsWith(p, StringComparison.Ordinal)))
            .Select(e => (e.Key, At: CountPlaceholders(e.Value))).Where(e => e.At.Count > 0).ToList();
        Assert.NotEmpty(counts);
        var bad = new List<string>();
        foreach (var (lang, s) in all)
            foreach (var (k, at) in counts)
                foreach (var hit in Review170WordsTests.CountNouns(k, s[k]))
                    if (at.Contains(hit[1]))
                        bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The bundle page's new part lines read as the others do: the sheet's own name, the language's colon, the count.</summary>
    [Fact]
    public void The_bundle_page_names_the_new_parts_with_each_sheets_own_name()
    {
        foreach (var (lang, s) in Review170WordsTests.Languages())
        {
            string rifles = s["YourData.Bundle.PartRifles0"];
            Assert.StartsWith(s["Rifles.ListName"], rifles);
            string sep = rifles[s["Rifles.ListName"].Length..rifles.IndexOf("{0}", StringComparison.Ordinal)];
            Assert.Equal(s["Bullets.ListName"] + sep + "{0}", s["YourData.Bundle.PartBullets0"]);
            Assert.Equal(s["Lots.ListName"] + sep + "{0}", s["YourData.Bundle.PartLots0"]);
            Assert.Equal(s["Paper.Labels"] + sep + "{0}", s["YourData.Bundle.PartLabels0"]);
        }
    }

    // ── keys ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Enter that adds a row in the barrel planner (the typed powder) and in Bullets (a measured bullet) is in
    /// Wave26IntegTests' theory; Lots and Paper add no row with a key of their own.</summary>
    [Fact]
    public void Lots_and_Paper_have_no_add_row_key_to_list()
    {
        foreach (var (folder, view) in new[] { ("Lots", "LotsView.axaml"), ("Paper", "PaperView.axaml") })
        {
            string axaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ogive", "Features", folder, view));
            Assert.DoesNotContain("Gesture=\"Enter\"", axaml);
            string code = Path.Combine(RepoRoot(), "src", "Ogive", "Features", folder, view + ".cs");
            Assert.DoesNotContain("Key.Enter", File.Exists(code) ? File.ReadAllText(code) : "");
        }
        Assert.Contains(KeyMap.Fixed, k => k.Sheet == "Bullets.Title" && k.Label == "Yours.FixedAddRow");
    }

    // ── favourites ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Favourite_bullets_come_first_in_the_bullet_picker_once()
    {
        var user = new UserDb(TestHome.NewFolder("userdb-favb"));
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("prefs-favb"), "prefs.json"));
        using var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("loads"), user);
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        var (maker, _, lot) = UserEntries.Names("projectile", shell.Session!.Doc);
        UserEntries.Save(user, NoLibrary, "projectile", shell.Session.Doc, maker, "Alpha", lot);
        UserEntries.Save(user, NoLibrary, "projectile", shell.Session.Doc, maker, "Bravo", lot);
        shell.ShowPalette("projectile");
        var before = shell.Palette.Items.ToList();
        var bravo = before.First(i => i.Title.Contains("Bravo"));
        Assert.True(bravo.HasStar);
        bravo.ToggleStar();
        Assert.Single(prefs.FavBullets);
        var after = shell.Palette.Items.ToList();
        Assert.Contains("Bravo", after[0].Title);
        Assert.Equal(Loc.T("Yours.FavouritesGroup"), after[0].Group);
        Assert.True(after[0].Starred);
        Assert.Single(after, i => i.Title.Contains("Bravo"));
        Assert.Equal(before.Count, after.Count);
        shell.Palette.Close();
    }

    // ── Batch's variations and the planners ──────────────────────────────────────────────────────────────────────

    static string Mm(double m) => (m * 1000).ToString("R", CultureInfo.InvariantCulture);

    static void Same(double a, double b, string what) =>
        Assert.True(Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(a)), $"{what}: {a} vs {b}");

    /// <summary>Batch varies the seating depth and the barrel length already; the planners run the same copies
    /// through GMP's engine, so a Batch row with a step's value is the step's numbers.</summary>
    [Fact]
    public void A_Batch_row_with_a_planner_steps_seating_depth_or_barrel_length_is_that_steps_numbers()
    {
        var xml = XDocument.Load(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"));
        var settings = new Settings();
        var s = Seating.Read(xml);
        var plan = Seating.Plan(xml, settings, [s.OalM - 0.0010, s.OalM + 0.0005], new SeatingTools(), null, ct: Ct);
        var steps = plan.Steps.Where(x => !x.Own && x.Point.Valid).ToList();
        Assert.Equal(2, steps.Count);
        double own = GrtLoad.Parse(xml).W.xe;
        var lengths = new[] { own * 0.85, own * 0.95 };
        var run = BarrelPlan.Run(xml, settings, [new BarrelLine(TradeLine.OfLoad(xml), GrtLoad.Parse(xml).P.mc)], lengths, ct: Ct);

        string csv = "name,seating [mm],barrel [mm]\n" + string.Join("\n", steps.Select((x, i) => $"s{i},{Mm(x.DepthM)},"))
            + "\n" + string.Join("\n", lengths.Select((m, i) => $"b{i},,{Mm(m)}")) + "\n";
        var variations = BatchVariations.Parse(csv, UnitSet.Metric);
        Assert.True(variations.Ok, string.Join("; ", variations.Problems.Select(p => p.Text)));
        var table = BatchTable.Run([new BatchLoad("load", xml)], variations, [], settings, UnitSet.Metric, ct: Ct, workers: 2);
        Assert.True(table.AllRan);
        for (int i = 0; i < steps.Count; i++)
        {
            var r = table.Rows[i].Row;
            Same(steps[i].Point.Sim.Result.MuzzleVelocity, r.VelocityMs, $"seating step {i} velocity");
            Same(steps[i].Point.Sim.Result.MaxPressure, r.PressureBar, $"seating step {i} pressure");
        }
        for (int j = 0; j < lengths.Length; j++)
        {
            var r = table.Rows[steps.Count + j].Row;
            Same(run.Points[0][j].VelocityMs, r.VelocityMs, $"barrel {j} velocity");
            Same(run.Points[0][j].PressureBar, r.PressureBar, $"barrel {j} pressure");
        }
    }
}
