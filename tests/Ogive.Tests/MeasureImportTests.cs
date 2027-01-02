using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Import;
using Ogive.Core;
using Ogive.Features.Import;
using Ogive.Tests.FileFuzz;
using TestSupport;

namespace Ogive.Tests;

/// <summary>Ogive's Measure import gives the shots, charges and masses GMP's Measure tab gives, for
/// every sample file of GMP's tests (its fixtures, and the real exports in validation/ read in place, skipped when
/// absent), writes them as one undo step into a sheet or a new one, and meets a damaged file calmly.</summary>
public sealed class MeasureImportTests
{
    static readonly string Chrono = Path.Combine(GmpLoads.Root, "validation", "chrono");
    static readonly string Traces = Path.Combine(GmpLoads.Root, "validation", "traces");
    static string Load(int i = 0) => GmpLoads.Path_(GmpLoads.Examples[i]);
    static LoadDocument Doc(int i = 0) => GrtLoadFile.Open(Load(i));
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>GMP's fixtures written to files: (label, device, files).</summary>
    static List<(string Label, ImportDevice Device, string[] Files)> Fixtures()
    {
        string dir = TestHome.NewFolder("import-fixtures");
        string W(string name, string text) { string p = Path.Combine(dir, name); File.WriteAllText(p, text); return p; }
        string lbr = ImportFixtures.WriteLabradar(TestHome.NewFolder("import-labradar"));
        return
        [
            ("Caldwell", ImportDevice.Caldwell, [W("c.csv", ImportFixtures.Caldwell)]),
            ("MagnetoSpeed", ImportDevice.MagnetoSpeed, [W("m.csv", ImportFixtures.MagnetoSpeed)]),
            ("ProChrono", ImportDevice.ProChrono, [W("p.csv", ImportFixtures.ProChrono)]),
            ("GarminXero", ImportDevice.GarminXero, [W("g.csv", ImportFixtures.GarminXero)]),
            ("FxConnect", ImportDevice.FxConnect, [W("f.csv", ImportFixtures.FxConnect)]),
            ("LabradarFile", ImportDevice.LabradarFile, [Path.Combine(lbr, "SR0001", "SR0001 Report.csv")]),
            ("LabradarFolder", ImportDevice.LabradarFolder, [Path.Combine(lbr, "SR0001", "SR0001 Report.csv")]),
            ("GRTrace", ImportDevice.GRTrace, [W("t.grtrace", ImportFixtures.GRTrace)]),
            ("PressureTrace", ImportDevice.PressureTrace, [W("a.ptc", ImportFixtures.PressureTrace), W("b.ptc", ImportFixtures.PressureTrace)]),
            ("Caldwell twice", ImportDevice.Caldwell, [W("c1.csv", ImportFixtures.Caldwell), W("c2.csv", ImportFixtures.Caldwell)]),
        ];
    }

    /// <summary>GMP's real exports that are there.</summary>
    static List<(string Label, ImportDevice Device, string[] Files)> Real()
    {
        var all = new List<(string, ImportDevice, string[])>();
        var missing = new List<string>();
        void Add(ImportDevice d, params string[] parts)
        {
            string p = Path.Combine(parts);
            if (File.Exists(p)) all.Add((Path.GetFileName(p), d, [p]));
            else missing.Add(Path.GetFileName(p));
        }
        Add(ImportDevice.MagnetoSpeed, Chrono, "09-28-2023.CSV");
        Add(ImportDevice.ProChrono, Chrono, "ProChrono_.308_Win.csv");
        Add(ImportDevice.GarminXero, Chrono, "Garmin_XERO_Radar_Export_Sample.csv");
        Add(ImportDevice.GarminXero, Chrono, "session_1698441790.csv");
        Add(ImportDevice.FxConnect, Chrono, "FX Connect Federal 510 - Supersonic 22LR.csv");
        Add(ImportDevice.FxConnect, Chrono, "FX Connect S&B 22LR Subsonic.csv");
        Add(ImportDevice.LabradarFile, Chrono, "SR0005", "SR0005 Report.csv");
        Add(ImportDevice.LabradarFolder, Chrono, "SR0005", "SR0005 Report.csv");
        foreach (string sub in new[] { "Garmin C1", "Garmin C2" })
            if (Directory.Exists(Path.Combine(Chrono, sub)))
                foreach (string f in Directory.GetFiles(Path.Combine(Chrono, sub)).Order(StringComparer.Ordinal))
                    all.Add((sub + "/" + Path.GetFileName(f), ImportDevice.GarminXero, [f]));
        if (Directory.Exists(Path.Combine(Chrono, "Athlon")))
            foreach (string f in Directory.GetFiles(Path.Combine(Chrono, "Athlon"), "*.xlsx").Order(StringComparer.Ordinal))
                all.Add(("Athlon/" + Path.GetFileName(f), ImportDevice.Athlon, [f]));
        if (Directory.Exists(Traces))
        {
            var ptc = Directory.GetFiles(Traces, "*.ptc").Order(StringComparer.Ordinal).ToArray();
            if (ptc.Length > 0) all.Add(("all PressureTrace files", ImportDevice.PressureTrace, ptc));
            foreach (string f in Directory.GetFiles(Traces, "*.grtrace")) all.Add((Path.GetFileName(f), ImportDevice.GRTrace, [f]));
        }
        else missing.Add("validation/traces");
        // GMP's real exports are not on every machine: the gap shows as a skip, never as a pass over nothing
        if (missing.Count > 0) Assert.Skip("GMP's validation samples are missing here: " + string.Join(", ", missing));
        return all;
    }

    // GMP's Measure tab, MeasurementTabViewModel.ReadImportAsync. Its loop lives in Grt.App (GMP's window program, behind
    // its dialogs), so it cannot be called from here; instead its text is read from GMP's checkout. Every line of the
    // loop is pinned below (GmpsLoop), and the reference takes GMP's "keeps its own masses" devices from GMP's source,
    // so a change in GMP's rule fails these tests rather than passing a copy of the old one.
    static readonly string GmpTab = Path.Combine(GmpLoads.Root, "src", "Grt.App", "ViewModels", "MeasurementTabViewModel.cs");

    static string Squash(string code) => Regex.Replace(code, @"\s+", " ").Trim();

    /// <summary>GMP's ReadImportAsync and its ReadOne, whitespace folded.</summary>
    static string GmpsLoop()
    {
        string all = File.ReadAllText(GmpTab);
        int from = all.IndexOf("ReadImportAsync(IDialogs dialogs", StringComparison.Ordinal);
        int to = all.IndexOf("List<MeasurementRow> Build()", from, StringComparison.Ordinal);
        Assert.True(from > 0 && to > from, "GMP's ReadImportAsync was not found in " + GmpTab);
        return Squash(all[from..to]);
    }

    /// <summary>The devices GMP gives no ladder mass per file, as GMP's source lists them.</summary>
    static HashSet<ImportDevice> GmpKeepsOwnMasses()
    {
        var m = Regex.Match(GmpsLoop(), @"if \(device is not \(([^)]*)\)\) ImportMass\.Apply\(read, masses\);");
        Assert.True(m.Success, "GMP's per-file mass line changed");
        return m.Groups[1].Value.Split(" or ").Select(x => Enum.Parse<ImportDevice>(x.Trim().Replace("ImportDevice.", ""))).ToHashSet();
    }

    static List<XElement> Reference(LoadDocument doc, ImportDevice device, string[] files, bool metric = false)
    {
        var keeps = GmpKeepsOwnMasses();
        var masses = ImportMass.Masses(doc.Snapshot());
        var charges = new List<XElement>();
        foreach (string file in files)
        {
            var read = MeasurementImport.ReadFile(device, file, metric).Charges;
            if (!keeps.Contains(device)) ImportMass.Apply(read, masses);
            charges.AddRange(read);
        }
        if (device == ImportDevice.PressureTrace) ImportMass.Apply(charges, masses);
        return charges;
    }

    [Fact]
    public void GMPs_import_loop_is_still_the_one_Ogive_follows()
    {
        string gmp = GmpsLoop();
        // the order: ProChrono's units are asked before any file is read; Garmin's question after the first read
        string[] inOrder =
        [
            "var metric = false; if (device == ImportDevice.ProChrono) { if (await dialogs.AskImportUnitsAsync() is not { } m) return null; metric = m; }",
            "var results = files.Select(f => Read(f, false)).ToList();",
            "if (device == ImportDevice.GarminXero && results.Any(r => r.Result?.LabelledFps == true)) { if (await dialogs.AskGarminUnitsAsync() is not { } ms) return null;",
            "for (var i = 0; ms && i < results.Count; i++) if (results[i].Result?.LabelledFps == true) results[i] = Read(files[i], true);",
            "var masses = ImportMass.Masses(doc.Snapshot());",
            "if (result == null) { problems.Add(Strings.Format(\"Import_Failed\", name, error ?? \"\")); continue; }",
            "if (result.UnknownUnit is { } unit) problems.Add(Strings.Format(\"Import_UnknownUnit\", name, unit)); else if (read.Count == 0) problems.Add(Strings.Format(\"Import_NothingFound\", name));",
            ") ImportMass.Apply(read, masses); charges.AddRange(read); }",
            "if (device == ImportDevice.PressureTrace) ImportMass.Apply(charges, masses); return (charges, problems);",
            "catch (Exception e) when (e is InvalidDataException or FormatException or OverflowException) { return (name, null, Strings.Get(\"Import_Damaged\")); }",
            "catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { return (name, null, e.Message); }",
        ];
        int at = 0;
        foreach (string line in inOrder)
        {
            int i = gmp.IndexOf(line, at, StringComparison.Ordinal);
            Assert.True(i >= 0, "GMP's import loop changed here: " + line);
            at = i + line.Length;
        }
        // and Ogive's list of devices that keep their own masses is GMP's
        Assert.Equal(GmpKeepsOwnMasses().Order(), Enum.GetValues<ImportDevice>().Where(MeasureImport.KeepsOwnMasses).Order());
    }

    static string At(XElement e, string name) => e.Attribute(name)?.Value ?? "";

    static void SameAsGmp(string label, ImportDevice device, string[] files, int load = 0, bool metric = false)
    {
        var doc = Doc(load);
        var want = Reference(doc, device, files, metric);
        var plan = MeasureImport.Read(doc, device, files, metric);
        Assert.True(plan.Files.All(f => f.Problem == null || f.Charges == 0), label);
        Assert.Equal(want.Count, plan.Charges.Count);
        Assert.Equal(want.Count, plan.Rows.Count);
        for (int i = 0; i < want.Count; i++)
        {
            // the elements themselves: every attribute and every shot, as GMP reads them
            Assert.Equal(want[i].ToString(SaveOptions.DisableFormatting), plan.Charges[i].ToString(SaveOptions.DisableFormatting));
            // and what the preview says of them
            var shots = want[i].Elements().Where(e => e.Name.LocalName == "shot").ToList();
            Assert.Equal(shots.Count, plan.Rows[i].Shots);
            Assert.Equal(double.Parse(At(want[i], "value"), Inv), plan.Rows[i].MassKg, 12);
            if (At(want[i], "name").Length > 0) Assert.Equal(Uri.UnescapeDataString(At(want[i], "name")), plan.Rows[i].Name);
        }
        Assert.Equal(want.Sum(c => c.Elements().Count(e => e.Name.LocalName == "shot")), plan.Shots);
    }

    [Fact]
    public void The_menu_is_GMPs_devices_in_GMPs_order()
    {
        Assert.Equal([ImportDevice.Caldwell, ImportDevice.LabradarFile, ImportDevice.LabradarFolder, ImportDevice.MagnetoSpeed, ImportDevice.ProChrono,
            ImportDevice.GarminXero, ImportDevice.FxConnect, ImportDevice.Athlon, ImportDevice.ShotMarker, ImportDevice.GRTrace, ImportDevice.PressureTrace],
            MeasureImport.Kinds.Select(k => k.Device));
        Assert.All(MeasureImport.Kinds, k => Assert.True(Loc.Has(k.NameKey)));
        Assert.Equal(Enum.GetValues<ImportDevice>().Order(), MeasureImport.Kinds.Select(k => k.Device).Order());
    }

    [Fact]
    public void Every_fixture_of_GMPs_tests_gives_GMPs_charges_shots_and_masses()
    {
        var fixtures = Fixtures();
        Assert.True(fixtures.Count >= 10);
        foreach (var (label, device, files) in fixtures)
            foreach (int load in new[] { 0, 1 })   // the example loads differ in charge and ladder: the masses follow
                SameAsGmp(label, device, files, load);
    }

    [Fact]
    public void ProChrono_in_either_unit_and_Garmin_in_m_s_follow_GMP()
    {
        string dir = TestHome.NewFolder("import-units");
        string p = Path.Combine(dir, "p.csv"); File.WriteAllText(p, ImportFixtures.ProChrono);
        foreach (bool metric in new[] { false, true }) SameAsGmp("pro", ImportDevice.ProChrono, [p], 0, metric);
        string g = Path.Combine(dir, "g.csv"); File.WriteAllText(g, ImportFixtures.GarminXero);
        var doc = Doc();
        var fps = MeasureImport.Read(doc, ImportDevice.GarminXero, [g]);
        Assert.Equal(MeasurementImport.ReadFile(ImportDevice.GarminXero, g).LabelledFps, fps.AskGarmin);
        if (fps.AskGarmin)
        {
            var ms = MeasureImport.Read(doc, ImportDevice.GarminXero, [g], garminMs: true);
            var want = MeasurementImport.ReadFile(ImportDevice.GarminXero, g, false, true).Charges;
            ImportMass.Apply(want, ImportMass.Masses(doc.Snapshot()));
            Assert.Equal(want.Select(c => c.ToString()), ms.Charges.Select(c => c.ToString()));
            Assert.NotEqual(fps.Charges[0].ToString(), ms.Charges[0].ToString());
        }
    }

    [Fact]
    public void Every_real_export_gives_GMPs_charges_shots_and_masses()
    {
        var real = Real();
        foreach (var (label, device, files) in real)
        {
            var doc = Doc();
            var want = Reference(doc, device, files);
            var plan = MeasureImport.Read(doc, device, files);
            Assert.True(want.Count == plan.Charges.Count, label);
            for (int i = 0; i < want.Count; i++) Assert.True(want[i].ToString() == plan.Charges[i].ToString(), $"{label} #{i}");
            // a Garmin file that labels its speeds FPS asks once
            Assert.Equal(device == ImportDevice.GarminXero && files.Any(f => MeasurementImport.ReadFile(device, f).LabelledFps), plan.AskGarmin);
        }
    }

    [Fact]
    public void The_ladders_masses_are_given_per_file_except_for_Labradar_and_traces()
    {
        // a load with a ladder: the second file's first charge gets the first step's mass again (the index restarts), as in GMP
        var fix = Fixtures();
        var two = fix.Single(f => f.Label == "Caldwell twice");
        var doc = Doc();
        var plan = MeasureImport.Read(doc, two.Device, two.Files);
        int per = plan.Rows.Count / 2;
        Assert.True(per > 0);
        for (int i = 0; i < per; i++) Assert.Equal(plan.Rows[i].MassKg, plan.Rows[per + i].MassKg);
        // the traces' index goes on across files
        // (the traces' index goes on across files: SameAsGmp holds that against GMP's own pass, in the fixtures test)
    }

    // ── writing ────────────────────────────────────────────────────────────────────────────────────────────────

    static string Xml(LoadDocument d) => d.Snapshot().ToString(SaveOptions.DisableFormatting);

    [Fact]
    public void An_import_into_a_sheet_is_one_undo_step_and_undo_puts_the_load_back()
    {
        var doc = Doc();
        long id = Measurements.NewSheet(doc, "Day one");
        int c = Measurements.AddCharge(doc, id);
        Assert.True(Measurements.AddShots(doc, id, c, [(800.0, null)]));
        string before = Xml(doc);
        var f = Fixtures().First(x => x.Label == "Caldwell");
        var plan = MeasureImport.Read(doc, f.Device, f.Files);
        Assert.True(plan.CanAdd);
        Assert.True(MeasureImport.AddTo(doc, id, plan));
        var sheet = Measurements.Sheets(doc).Single(s => s.Id == id);
        Assert.Equal(1 + plan.Rows.Count, sheet.Charges.Count);
        Assert.Equal(plan.Shots, sheet.Charges.Skip(1).Sum(x => x.Shots.Count));
        Assert.Equal([800.0], sheet.Charges[0].Shots.Select(s => s.VelocityMs));   // what was there is kept
        doc.Undo();
        Assert.Equal(before, Xml(doc));   // one step: the load as it was
    }

    [Fact]
    public void An_import_as_a_new_sheet_is_one_undo_step()
    {
        var doc = Doc();
        string before = Xml(doc);
        int sheets = Measurements.Sheets(doc).Count;
        var f = Fixtures().First(x => x.Label == "MagnetoSpeed");
        var plan = MeasureImport.Read(doc, f.Device, f.Files);
        long id = MeasureImport.AddAsNewSheet(doc, plan, "Imported");
        Assert.NotEqual(0, id);
        Assert.Equal(sheets + 1, Measurements.Sheets(doc).Count);
        var sheet = Measurements.Sheets(doc).Single(s => s.Id == id);
        Assert.Equal("Imported", sheet.Title);
        Assert.Equal(plan.Rows.Count, sheet.Charges.Count);
        doc.Undo();
        Assert.Equal(before, Xml(doc));
    }

    [Fact]
    public void Reading_and_previewing_write_nothing_and_a_saved_load_without_an_import_is_byte_identical()
    {
        string src = Load();
        string dir = TestHome.NewFolder("import-bytes");
        string saved = Path.Combine(dir, "same.grtload"), plain = Path.Combine(dir, "plain.grtload");
        GrtLoadFile.Save(GrtLoadFile.Open(src), plain);   // GMP's own save of the load, untouched
        var doc = GrtLoadFile.Open(src);
        string xml = Xml(doc);
        foreach (var f in Fixtures()) _ = MeasureImport.Read(doc, f.Device, f.Files);
        Assert.Equal(xml, Xml(doc));
        Assert.False(doc.CanUndo);
        GrtLoadFile.Save(doc, saved);
        Assert.Equal(File.ReadAllBytes(plain), File.ReadAllBytes(saved));
    }

    [Fact]
    public void A_saved_import_opens_in_GMPs_reader_with_the_charges_as_read()
    {
        var doc = Doc();
        var f = Fixtures().First(x => x.Label == "Caldwell");
        var plan = MeasureImport.Read(doc, f.Device, f.Files);
        long id = MeasureImport.AddAsNewSheet(doc, plan, "Imported");
        string file = Path.Combine(TestHome.NewFolder("import-saved"), "imported.grtload");
        GrtLoadFile.Save(doc, file);
        var tab = LoadAppendix.Read(GrtLoadFile.Open(file)).OfType<MeasurementTab>().Single(t => t.Id == id);
        // the names the preview promised are the names GMP's reader gives the charges in the saved file
        Assert.Equal(plan.Rows.Count, tab.Charges.Count);
        Assert.Equal(plan.Rows.Select(r => r.Name), tab.Charges.Select((c, i) => Measurements.ChargeName(c, i)));
        Assert.Contains(tab.Charges, c => c.Name.Length > 0);   // the fixture names its strings: not only the made-up names
        Assert.Equal(plan.Rows.Select(r => r.Shots), tab.Charges.Select(c => c.Shots.Count));
        Assert.Equal(plan.Rows.Select(r => r.MassKg), tab.Charges.Select(c => c.MassKg));
        // The speed shown is the string's average, the Measured page's own reading
        Assert.Equal(plan.Rows.Select(r => r.AverageMs), tab.Charges.Select(c => Measurements.Summary(c).VelocityMs));
        Assert.Contains(tab.Charges, c => Measurements.Summary(c).VelocityMs != c.Shots.Select(c.Velocity).FirstOrDefault(v => v is > 0));   // not the first shot
    }

    [Fact]
    public void Nothing_is_added_when_nothing_was_read_and_a_locked_load_refuses()
    {
        var doc = Doc();
        var empty = new ImportPlan(ImportDevice.Caldwell, [], [], []);
        Assert.False(empty.CanAdd);
        Assert.Equal(0, MeasureImport.AddAsNewSheet(doc, empty, "x"));
        var plan = MeasureImport.Read(doc, ImportDevice.Caldwell, Fixtures().First().Files);
        Assert.True(plan.CanAdd);
        Assert.False(MeasureImport.AddTo(doc, 999_999, plan));   // a sheet that is gone
        long id = Measurements.NewSheet(doc, "Mine");
        string before = Xml(doc);
        doc.Locked = true;   // and a locked load: neither way writes
        try
        {
            Assert.False(MeasureImport.AddTo(doc, id, plan));
            Assert.Equal(0, MeasureImport.AddAsNewSheet(doc, plan, "x"));
        }
        finally { doc.Locked = false; }
        Assert.Equal(before, Xml(doc));
        Assert.True(MeasureImport.AddTo(doc, id, plan));   // unlocked, the same plan goes in
    }

    // ── a file that will not read ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_missing_file_a_wrong_file_and_a_damaged_workbook_are_calm_problems_and_the_others_still_read()
    {
        var doc = Doc();
        string dir = TestHome.NewFolder("import-bad");
        string good = Path.Combine(dir, "good.csv"); File.WriteAllText(good, ImportFixtures.Caldwell);
        string wrong = Path.Combine(dir, "wrong.csv"); File.WriteAllText(wrong, "this is not\na chronograph file\n");
        string missing = Path.Combine(dir, "missing.csv");
        var plan = MeasureImport.Read(doc, ImportDevice.Caldwell, [missing, wrong, good]);
        Assert.Equal(3, plan.Files.Count);
        Assert.True(plan.Files[0].Unreadable);
        Assert.Contains(Loc.T("Common.Trouble.Gone"), plan.Files[0].Problem);
        Assert.False(plan.Files[1].Unreadable);
        Assert.NotNull(plan.Files[1].Problem);   // nothing found
        Assert.Null(plan.Files[2].Problem);
        Assert.True(plan.CanAdd);

        string book = Path.Combine(dir, "book.xlsx"); File.WriteAllText(book, "not a zip");
        var xlsx = MeasureImport.Read(doc, ImportDevice.Athlon, [book]);
        Assert.NotNull(xlsx.Files[0].Problem);   // damaged, or nothing found: either way a calm line naming the file
        Assert.Contains("book.xlsx", xlsx.Files[0].Problem);
        Assert.False(xlsx.CanAdd);
    }

    [Fact]
    public void A_folder_without_reports_is_a_calm_problem()
    {
        string dir = TestHome.NewFolder("import-nofolder");
        Assert.Empty(MeasureImport.FolderFiles(dir, out var problem));
        Assert.NotNull(problem);
        Assert.Empty(MeasureImport.FolderFiles(Path.Combine(dir, "gone"), out var gone));
        Assert.NotNull(gone);
    }

    [Fact]
    public void A_dropped_file_finds_its_device()
    {
        var fix = Fixtures();
        Assert.Equal(ImportDevice.PressureTrace, MeasureImport.Guess(fix.Single(f => f.Label == "PressureTrace").Files));
        Assert.Equal(ImportDevice.GRTrace, MeasureImport.Guess(fix.Single(f => f.Label == "GRTrace").Files));
        Assert.Equal(ImportDevice.Caldwell, MeasureImport.Guess(fix.First(f => f.Label == "Caldwell").Files));
        Assert.Equal(ImportDevice.MagnetoSpeed, MeasureImport.Guess(fix.First(f => f.Label == "MagnetoSpeed").Files));
        string junk = Path.Combine(TestHome.NewFolder("import-junk"), "x.csv"); File.WriteAllText(junk, "a,b\n1,2\n");
        Assert.Null(MeasureImport.Guess([junk]));
        Assert.Null(MeasureImport.Guess([]));
        Assert.True(MeasureImport.Droppable("a.CSV") && MeasureImport.Droppable("a.ptc") && MeasureImport.Droppable("a.XLS"));
        Assert.False(MeasureImport.Droppable("a.grtload") || MeasureImport.Droppable("a.png"));
    }

    // ── fuzz: every format through the corpus ──────────────────────────────────────────────────────────────

    static void Fuzz(string label, ImportDevice device, string ext, byte[] good, bool xml = false)
    {
        var doc = Doc();
        string dir = TestHome.NewFolder("import-fuzz-" + label);
        string file = Path.Combine(dir, "damaged." + ext);
        var problems = new List<string>();
        int read = 0, refused = 0;
        foreach (var (what, data) in xml ? Corpus.Bytes(good).Concat(Corpus.Xml(good)) : Corpus.Bytes(good))
        {
            File.WriteAllBytes(file, data);
            try
            {
                var plan = MeasureImport.Read(doc, device, [file]);
                if (plan.CanAdd) read++; else refused++;
                Assert.Equal(plan.Charges.Count, plan.Rows.Count);
                if (plan.CanAdd) { var d = Doc(); Assert.True(MeasureImport.AddAsNewSheet(d, plan, "x") != 0); }   // whatever was read can be added
            }
            catch (Exception e) { problems.Add($"{what}: {e.GetType().Name}: {(e.Message.Length > 90 ? e.Message[..90] : e.Message)}"); }
        }
        Assert.True(problems.Count == 0, $"{label}: {read} read, {refused} refused, {problems.Count} problems:\n" + string.Join("\n", problems.Take(30)));
        Assert.True(refused > 5, label);
    }

    [Fact]
    public void Damaged_text_exports_are_never_a_crash() // Caldwell, MagnetoSpeed, ProChrono, Garmin csv, FX Connect, Labradar
    {
        foreach (var (label, device, files) in Fixtures().Where(f => f.Label is not ("PressureTrace" or "Caldwell twice" or "GRTrace" or "LabradarFolder")))
            Fuzz(label, device, "csv", File.ReadAllBytes(files[0]));
    }

    [Fact]
    public void Damaged_traces_are_never_a_crash()
    {
        var fix = Fixtures();
        Fuzz("ptc", ImportDevice.PressureTrace, "ptc", File.ReadAllBytes(fix.Single(f => f.Label == "PressureTrace").Files[0]), xml: true);
        Fuzz("grtrace", ImportDevice.GRTrace, "grtrace", File.ReadAllBytes(fix.Single(f => f.Label == "GRTrace").Files[0]), xml: true);
    }

    [Fact]
    public void Damaged_workbooks_are_never_a_crash()
    {
        var books = Real().Where(r => r.Files[0].EndsWith(".xlsx") || r.Files[0].EndsWith(".xls")).ToList();
        if (books.Count == 0) Assert.Skip("no workbook among GMP's validation samples");
        foreach (var (label, device, files) in books.GroupBy(b => Path.GetExtension(b.Files[0]) + b.Device).Select(g => g.First()))
            Fuzz("book-" + Path.GetExtension(files[0]).TrimStart('.') + "-" + device, device, Path.GetExtension(files[0]).TrimStart('.'), File.ReadAllBytes(files[0]));
    }

    [Fact]
    public void Damaged_real_exports_are_never_a_crash()
    {
        foreach (var (label, device, files) in Real().Where(r => r.Files.Length == 1 && r.Files[0].EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && r.Device != ImportDevice.LabradarFolder).Take(6))
            Fuzz("real-" + device, device, "csv", File.ReadAllBytes(files[0]));
    }

    // ── the sheet ───────────────────────────────────────────────────────────────────────────────────────────────

    static ImportViewModel Sheet(LoadSession s, List<string> problems, out List<string> said)
    {
        var said2 = new List<string>();
        said = said2;
        return new ImportViewModel { Post = a => a(), Work = f => Task.FromResult(f()), Problem = (t, _) => problems.Add(t), Say = said2.Add };
    }

    [Fact]
    public async Task The_sheet_previews_first_then_adds_one_undo_step_into_the_chosen_sheet()
    {
        using var s = LoadSession.Open(Load());
        long id = Measurements.NewSheet(s.Doc, "Mine");
        var problems = new List<string>();
        var vm = Sheet(s, problems, out var said);
        long added = 0;
        vm.Added = i => added = i;
        var f = Fixtures().First(x => x.Label == "Caldwell");
        string before = Xml(s.Doc);
        vm.Open(s, UnitSet.Imperial, id, f.Device, f.Files);
        await vm.Reading;
        Assert.True(vm.IsOpen && vm.HasRows && vm.CanAdd);
        Assert.Equal(before, Xml(s.Doc));   // the preview wrote nothing
        Assert.Equal(id, vm.Target!.Id);
        Assert.Equal(Measurements.Sheets(s.Doc).Count + 1, vm.Targets.Count);
        Assert.Equal(0, vm.Targets[^1].Id);
        Assert.Equal(vm.Plan!.Rows.Count, vm.Rows.Count);
        int rows = vm.Plan!.Rows.Count;
        vm.Add();
        Assert.False(vm.IsOpen);
        Assert.Equal(id, added);
        Assert.Equal(rows, Measurements.Sheets(s.Doc).Single(x => x.Id == id).Charges.Count);
        s.Undo();
        Assert.Equal(before, Xml(s.Doc));
        Assert.Empty(problems);
        Assert.Single(said);
    }

    [Fact]
    public async Task The_sheet_adds_a_new_sheet_when_asked_and_when_the_load_has_none()
    {
        using var s = LoadSession.Open(Load());
        var vm = Sheet(s, [], out _);
        var f = Fixtures().First(x => x.Label == "MagnetoSpeed");
        int sheets = Measurements.Sheets(s.Doc).Count;
        vm.Open(s, UnitSet.Metric, 0, f.Device, f.Files);
        await vm.Reading;
        Assert.Equal(0, vm.Target!.Id);   // no sheet chosen: a new one
        vm.Add();
        Assert.Equal(sheets + 1, Measurements.Sheets(s.Doc).Count);
        s.Undo();
        Assert.Equal(sheets, Measurements.Sheets(s.Doc).Count);
    }

    [Fact]
    public async Task A_file_with_nothing_in_it_is_named_with_why_and_adds_nothing()
    {
        using var s = LoadSession.Open(Load());
        var problems = new List<string>();
        var vm = Sheet(s, problems, out _);
        string bad = Path.Combine(TestHome.NewFolder("import-vm-bad"), "x.xlsx"); File.WriteAllText(bad, "no");
        vm.Open(s, UnitSet.Imperial, 0, ImportDevice.Athlon, [bad]);
        await vm.Reading;
        Assert.False(vm.CanAdd);
        Assert.Contains(vm.FileRows, r => r.Name == "x.xlsx" && r.Warn);   // named, with why
        // GMP's reader finds nothing in it rather than failing: the row says so, and there is no notice on top (that is
        // for a file that cannot be read at all, pinned by the damaged-workbook test)
        Assert.Equal(Loc.F("Import.NothingFound", "x.xlsx"), Assert.Single(vm.FileRows).Shots);
        Assert.Empty(problems);
        Assert.False(s.Doc.CanUndo);
    }

    [Fact]
    public async Task A_late_read_never_writes_into_a_closed_sheet()
    {
        using var s = LoadSession.Open(Load());
        var gate = new TaskCompletionSource();
        var queue = new List<Action>();
        var vm = new ImportViewModel { Post = queue.Add, Work = async f => { await gate.Task; return f(); } };
        var f = Fixtures().First(x => x.Label == "Caldwell");
        vm.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        vm.Close();
        gate.SetResult();
        await vm.Reading;
        foreach (var a in queue) a();
        Assert.False(vm.IsOpen);
        Assert.Empty(vm.Rows);
        Assert.Null(vm.Plan);
        Assert.False(vm.CanAdd);
        vm.Add();
        Assert.False(s.Doc.CanUndo);
    }

    [Fact]
    public async Task ProChrono_reads_nothing_until_its_units_are_chosen_and_each_row_shows_its_first_speed()
    {
        using var s = LoadSession.Open(Load());
        var vm = Sheet(s, [], out _);
        var f = Fixtures().First(x => x.Label == "ProChrono");
        vm.Open(s, UnitSet.Imperial, 0, f.Device, f.Files);
        await vm.Reading;
        // GMP asks before it reads: no answer is given for the user, nothing is read, Add is off
        Assert.True(vm.IsProChrono && vm.NeedsUnits);
        Assert.Null(vm.ProMetric);
        Assert.False(vm.ProMetricOn || vm.ProImperialOn);
        Assert.Null(vm.Plan);
        Assert.Empty(vm.Rows);
        Assert.False(vm.CanAdd);
        Assert.Equal(Loc.T("Import.AnswerFirst"), vm.Hint);
        vm.Add();
        Assert.False(s.Doc.CanUndo);

        vm.UseImperialCommand.Execute(null);
        await vm.Reading;
        Assert.True(vm.ProImperialOn && !vm.NeedsUnits && vm.CanAdd);
        Assert.Equal(MeasureImport.Read(s.Doc, f.Device, f.Files, false).Charges.Select(c => c.ToString()), vm.Plan!.Charges.Select(c => c.ToString()));
        Assert.All(vm.Rows.Where(r => !r.Shots.Equals(Loc.T("Import.NoShots"))), r => Assert.EndsWith(" ft/s", r.Speed));
        string imperial = vm.Plan!.Charges[0].ToString(), speed = vm.Rows[0].Speed;

        vm.UseMetricCommand.Execute(null);
        await vm.Reading;
        Assert.True(vm.ProMetricOn && vm.CanAdd);
        Assert.NotEqual(imperial, vm.Plan!.Charges[0].ToString());
        Assert.NotEqual(speed, vm.Rows[0].Speed);   // a wrong unit shows in the preview

        // new files: the question is asked again
        vm.Dropped(f.Files);
        await vm.Reading;
        Assert.True(vm.NeedsUnits);
        Assert.False(vm.CanAdd);
    }

    /// <summary>A Garmin Xero file that labels its speeds FPS (GMP's fixture or a real export).</summary>
    static string? LabelledGarmin() =>
        Fixtures().Where(x => x.Device == ImportDevice.GarminXero).Select(x => x.Files[0])
            .Concat(Directory.Exists(Chrono) ? Directory.GetFiles(Chrono, "*", SearchOption.AllDirectories).Where(p => p.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && p.Contains("armin", StringComparison.Ordinal)) : [])
            .FirstOrDefault(p => { try { return MeasurementImport.ReadFile(ImportDevice.GarminXero, p).LabelledFps; } catch (Exception) { return false; } });

    [Fact]
    public async Task A_Garmin_file_labelled_FPS_asks_whether_the_speeds_are_m_s_and_Add_waits_for_the_answer()
    {
        string g = LabelledGarmin() ?? throw new InvalidOperationException("no labelled-FPS Garmin sample");
        using var s = LoadSession.Open(Load());
        var vm = Sheet(s, [], out _);
        vm.Open(s, UnitSet.Metric, 0, ImportDevice.GarminXero, [g]);
        await vm.Reading;
        // read as the file says, as GMP's first read is, and shown, but not addable until the user answers
        Assert.True(vm.AsksGarmin && vm.NeedsGarmin);
        Assert.Null(vm.GarminMs);
        Assert.False(vm.GarminMsOn || vm.GarminFpsOn);
        Assert.True(vm.HasRows);
        Assert.False(vm.CanAdd);
        Assert.Equal(Loc.T("Import.AnswerFirst"), vm.Hint);
        var asRead = vm.Plan!;
        string fpsSpeed = vm.Rows[0].Speed;
        Assert.EndsWith(" m/s", fpsSpeed);

        vm.UseGarminFpsCommand.Execute(null);
        await vm.Reading;
        Assert.True(vm.GarminFpsOn && vm.CanAdd);
        Assert.Same(asRead, vm.Plan);   // the read as labelled is already the answer: not read again
        Assert.Equal("", vm.Hint);

        vm.UseGarminMsCommand.Execute(null);
        await vm.Reading;
        Assert.True(vm.GarminMsOn && vm.CanAdd);
        Assert.Equal(MeasureImport.Read(s.Doc, ImportDevice.GarminXero, [g], garminMs: true).Charges.Select(c => c.ToString()), vm.Plan!.Charges.Select(c => c.ToString()));
        Assert.NotEqual(fpsSpeed, vm.Rows[0].Speed);

        vm.Dropped([g]);   // new files: asked again
        await vm.Reading;
        Assert.True(vm.NeedsGarmin);
        Assert.False(vm.CanAdd);
    }

    /// <summary>A drop on the open sheet is never silent. Files of different kinds are
    /// refused with a word; files the device shown does not read wait for a device, as an unguessed drop does; files
    /// it reads are read.</summary>
    [Fact]
    public async Task Files_dropped_on_the_open_sheet_are_read_wait_for_a_device_or_are_refused_with_a_word()
    {
        using var s = LoadSession.Open(Load());
        var problems = new List<string>();
        var vm = Sheet(s, problems, out _);
        var mag = Fixtures().First(x => x.Label == "MagnetoSpeed");
        vm.Open(s, UnitSet.Imperial, 0, ImportDevice.Athlon);
        string dir = TestHome.NewFolder("import-drop-open");
        string book = Path.Combine(dir, "a.xlsx"), csv = Path.Combine(dir, "b.csv");
        File.WriteAllText(book, "x"); File.WriteAllText(csv, "x");

        vm.Dropped([book, csv]);
        Assert.Equal([Loc.T("Import.Mixed")], problems);
        Assert.Empty(vm.Files);

        vm.Dropped(mag.Files);   // CSV files with Athlon (a workbook reader) shown: no device, nothing read, a word
        await vm.Reading;
        Assert.Null(vm.Device);
        Assert.Equal(mag.Files, vm.Files);
        Assert.Equal(Loc.T("Import.PickDevice"), vm.Hint);
        Assert.Null(vm.Plan);
        vm.Device = vm.Devices.Single(d => d.Kind.Device == ImportDevice.MagnetoSpeed);
        await vm.Reading;
        Assert.True(vm.CanAdd);

        vm.Dropped(mag.Files);   // files the device shown reads: read again at once
        await vm.Reading;
        Assert.True(vm.CanAdd);
        Assert.Single(problems);
    }

    [Fact]
    public async Task Another_device_reads_the_same_files_again_and_unguessed_files_wait_for_a_device()
    {
        using var s = LoadSession.Open(Load());
        var vm = Sheet(s, [], out _);
        var mag = Fixtures().First(x => x.Label == "MagnetoSpeed");
        // dropped files no device was guessed for: kept, no device shown, nothing read
        vm.Open(s, UnitSet.Imperial, 0, null, mag.Files);
        await vm.Reading;
        Assert.Null(vm.Device);
        Assert.Equal(mag.Files, vm.Files);
        Assert.Equal(Loc.T("Import.PickDevice"), vm.Hint);
        Assert.Null(vm.Plan);
        // choosing the device reads them
        vm.Device = vm.Devices.Single(d => d.Kind.Device == ImportDevice.MagnetoSpeed);
        await vm.Reading;
        Assert.True(vm.CanAdd);
        int rows = vm.Rows.Count;
        // a wrong choice and back: the files stay
        vm.Device = vm.Devices.Single(d => d.Kind.Device == ImportDevice.Caldwell);
        await vm.Reading;
        Assert.Equal(mag.Files, vm.Files);
        vm.Device = vm.Devices.Single(d => d.Kind.Device == ImportDevice.MagnetoSpeed);
        await vm.Reading;
        Assert.Equal(rows, vm.Rows.Count);
        // a device that takes another kind of file: the files go
        vm.Device = vm.Devices.Single(d => d.Kind.Device == ImportDevice.Athlon);
        await vm.Reading;
        Assert.Empty(vm.Files);
        Assert.False(vm.CanAdd);
    }

    [Fact]
    public async Task An_unreadable_file_is_said_once_for_its_files_not_again_on_each_answer()
    {
        using var s = LoadSession.Open(Load());
        var problems = new List<string>();
        var vm = Sheet(s, problems, out _);
        string dir = TestHome.NewFolder("import-once");
        string good = Path.Combine(dir, "p.csv"); File.WriteAllText(good, ImportFixtures.ProChrono);
        string gone = Path.Combine(dir, "gone.csv");
        vm.Open(s, UnitSet.Imperial, 0, ImportDevice.ProChrono, [gone, good]);
        await vm.Reading;
        Assert.Empty(problems);   // nothing read yet: the units first
        vm.UseImperialCommand.Execute(null);
        await vm.Reading;
        vm.UseMetricCommand.Execute(null);
        await vm.Reading;
        vm.UseImperialCommand.Execute(null);
        await vm.Reading;
        Assert.Single(problems);
        Assert.Contains("gone.csv", problems[0]);
        Assert.True(vm.CanAdd);   // the other file still reads
    }

    [Fact]
    public void Files_of_different_kinds_dropped_together_are_refused_with_a_word()
    {
        var fix = Fixtures();
        var ptc = fix.Single(f => f.Label == "PressureTrace").Files[0];
        var csv = fix.First(f => f.Label == "Caldwell").Files[0];
        Assert.Null(MeasureImport.Guess([ptc, csv], out var problem));
        Assert.Equal(Loc.T("Import.Mixed"), problem);
        Assert.Equal(ImportDevice.PressureTrace, MeasureImport.Guess([ptc, ptc], out var none));
        Assert.Null(none);
        Assert.Null(MeasureImport.Guess([Path.Combine(TestHome.NewFolder("import-gone"), "gone.csv")], out var gone));
        Assert.Contains("gone.csv", gone);   // a file that cannot be read says why, not "unknown device"
    }

    /// <summary>The Caldwell app's newer .csv export (a header row naming its columns, no "#" rows) is read
    /// through GMP's Caldwell reader: dropped, it is found as Caldwell; read, one series per string, shots in shot
    /// number order, the MPS column (else FPS converted), an excluded shot kept but not counted. Made-up values.</summary>
    [Fact]
    public void The_Caldwell_app_csv_export_is_found_and_read()
    {
        const string header = "\"String Name\",\"Shot ID\",\"Shot Timestamp\",\"Device Type\",\"Shot Number\",\"Time\",\"Velocity (FPS)\",\"Velocity (MPS)\",\"Exclude Shot\",\"G1 BC\",\"Shot Notes\",\"Firearm Name\"";
        static string Row(string s, int n, string fps, string mps, bool ex = false) =>
            $"\"{s}\",\"id{n}\",\"1.7E9\",\"Velociradar\",\"{n}\",\"01/02/2027 10:0{n} AM\",\"{fps}\",\"{mps}\",\"{(ex ? "true" : "false")}\",\"0.3\",\"\",\"Test Rifle\"";
        string file = Path.Combine(TestHome.NewFolder("import-caldwell-app"), "Caldwell export.csv");
        File.WriteAllText(file, "\uFEFF" + string.Join("\r\n", header,
            Row("String A", 3, "2800", "853.4"), Row("String A", 2, "2790", "850.4", ex: true), Row("String A", 1, "2810", "856.5"),
            Row("Load B", 1, "2700", "")));

        Assert.Equal(ImportDevice.Caldwell, MeasureImport.Guess([file], out var problem));
        Assert.Null(problem);
        var plan = MeasureImport.Read(Doc(), ImportDevice.Caldwell, [file]);
        Assert.Equal(2, plan.Charges.Count);
        var a = plan.Charges[0].Elements().Select(s => double.Parse(s.Attribute("velocity")!.Value, Inv)).ToArray();
        Assert.Equal([856.5, 850.4, 853.4], a);
        Assert.Equal("true", plan.Charges[0].Elements().ElementAt(1).Attribute("excludefromsummary")?.Value);
        var b = Assert.Single(plan.Charges[1].Elements());
        Assert.Equal(2700 * 0.3048, double.Parse(b.Attribute("velocity")!.Value, Inv), 9);
        Assert.Equal([3, 1], plan.Rows.Select(r => r.Shots));
        Assert.Equal(2, plan.Rows[0].Counted);

        // the other chronographs' .csv files are still their own, not Caldwell's
        var fix = Fixtures();
        foreach (var label in new[] { "MagnetoSpeed", "ProChrono", "GarminXero", "FxConnect" })
            Assert.NotEqual(ImportDevice.Caldwell, MeasureImport.Guess(fix.First(f => f.Label == label).Files));
    }
}
