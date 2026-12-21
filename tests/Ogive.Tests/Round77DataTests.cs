using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Profiles;
using Ogive.Features.Typo;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>Nothing the user keeps is lost or left unsealed without a word. A locked profile too big
/// to seal is said and not called locked; a bundle carries the load's pressure traces; opening a bundle
/// names what it kept and left out and backs up first; an unsaved load's typo marks outlive its tab.</summary>
[Collection("Seal")]
public sealed class Round77DataTests
{
    static readonly DateTime Day = new(2026, 12, 9);
    static readonly string[] Keys = ["Data.Profiles.NotSealed", "Data.Profiles.NotSealedNote0", "Data.Bundle.ImportedCounts0123", "Data.Bundle.PartTraces0"];

    static string SaveLoad(string folder, string name)
    {
        using var s = LoadSession.New();
        s.Doc.Set("caliber", "CaliberName", "6.5 Test");
        s.Doc.Set("projectile", "mname", "Maker");
        s.Doc.Set("projectile", "pname", "B 140");
        s.Doc.Set("propellant", "mname", "Maker");
        s.Doc.Set("propellant", "pname", "P 1");
        s.SetBase(Fields.Charge, 0.0028);
        string path = Path.Combine(folder, name + ".grtload");
        s.Save(path);
        return path;
    }

    static TraceRecord Trace(string name, int samples = 40) => new()
    {
        Id = PressureTraces.NewId(), Name = name, Source = name + ".csv", Imported = "2026-12-09", ChargeKg = 0.0028,
        TimeMs = Enumerable.Range(0, samples).Select(i => i * 0.01).ToList(),
        Reading = Enumerable.Range(0, samples).Select(i => 100.0 + i).ToList(),
    };

    static WeatherLog Log(string name, int minute) => new()
    {
        Id = WeatherLogs.NewId(), Name = name, Imported = "2026-12-01",
        Readings = [new WeatherReading { At = $"2026-12-01T10:{minute / 60 % 60:00}:{minute % 60:00}", AirTempC = 18 }],
    };

    // ── A locked profile too big to seal ──────────────────────────────────────────────────────────────────

    [Fact]
    public void GA01_a_locked_profile_over_the_cap_is_not_sealed_and_the_sheet_says_so_instead_of_locked()
    {
        Loc.Use("en");
        var (root, _) = Round67ProfilesTests.ExistingUser("r77-cap");
        var svc = new ProfileService(root) { Today = () => Day };
        var bob = svc.Create("Bob", new Prefs(), Day);
        Assert.True(Rifles.Open(new SideStore(svc.FolderOf(bob.Id))).Change(f => f.Rifles.Add(new Rifle { Id = "r", Name = "Bob's rifle" }), out _));
        Assert.True(svc.SetPassword(bob.Id, "", null, Round67ProfilesTests.Password, out var problem), problem);
        Assert.True(svc.Unseal(bob.Id, Round67ProfilesTests.Password, out problem), problem);
        Assert.True(Directory.Exists(svc.FolderOf(bob.Id)));

        // under the cap: in use (open by design) it is not called unsealed (out of use with its plain
        // folder still there, it is)
        Assert.False(svc.OverCap(bob.Id));
        Assert.False(svc.List(bob.Id).Single(p => p.Id == bob.Id).NotSealed);

        // a cap the profile is over: no seal takes it, the folder stays, and the list and the start say so
        var small = new ProfileService(root) { Today = () => Day, Cap = 16 };
        Assert.True(small.OverCap(bob.Id));
        Assert.False(small.Seal(bob.Id));
        Assert.True(Directory.Exists(small.FolderOf(bob.Id)));
        Assert.True(small.List("").Single(p => p.Id == bob.Id).NotSealed);
        Assert.Equal([bob.Id], small.Start(null).NotSealed);

        var vm = new ProfilesViewModel { Service = () => small, InUse = () => "" };
        Assert.True(vm.TellNotSealed([bob.Id]));
        var row = vm.Rows.Single(r => r.Id == bob.Id);
        Assert.Contains(Loc.T("Data.Profiles.NotSealed"), row.Detail);
        Assert.DoesNotContain(Loc.T("Profiles.Locked"), row.Detail.Split(" · "));
        Assert.True(row.NotSealed);
        Assert.False(row.Sealed);
        Assert.Equal(Loc.F("Data.Profiles.NotSealedNote0", "Bob"), vm.Notice);
        Assert.False(vm.TellNotSealed([bob.Id]));   // already open

        // the default cap seals it again; nothing is left open
        Assert.True(svc.Seal(bob.Id));
        Assert.False(Directory.Exists(svc.FolderOf(bob.Id)));
        var again = new ProfilesViewModel { Service = () => svc, InUse = () => "" };
        again.Open();
        var sealedRow = again.Rows.Single(r => r.Id == bob.Id);
        Assert.Contains(Loc.T("Profiles.Locked"), sealedRow.Detail.Split(" · "));
        Assert.True(sealedRow.Sealed);
        Assert.Equal("", again.Notice);
        Assert.False(new ProfilesViewModel { Service = () => svc, InUse = () => "" }.TellNotSealed([]));
    }

    // ── A bundle carries the load's traces ────────────────────────────────────────────────────────────────

    [Fact]
    public void GA06_a_bundle_carries_the_loads_traces_and_they_come_back_linked_to_the_imported_load()
    {
        var src = new SideStore(TestHome.NewFolder("r77-traces-src"));
        string path = SaveLoad(TestHome.NewFolder("r77-traces-loads"), "Traced");
        var id = LoadLinks.Read(path)!;
        var link = LoadLinks.Of(path, id);
        var other = new LoadLink { Path = Path.Combine(Path.GetDirectoryName(path)!, "other.grtload"), FileName = "other", Fingerprint = "r77-other" };
        Assert.True(PressureTraces.Open(src).Change(f =>
        {
            f.Loads.Add(new LoadTraces { Load = link, Traces = [Trace("first"), Trace("second", 60)] });
            f.Loads.Add(new LoadTraces { Load = other, Traces = [Trace("not this load")] });
        }, out _));

        var c = Bundles.Gather(src, File.ReadAllBytes(path), path, id);
        var gathered = Assert.Single(c.Traces.Loads);
        Assert.Equal("Traced.grtload", gathered.Load.Path);   // the bare name, as every other link in a bundle
        Assert.Contains(PressureTraces.Name, Bundles.Parts);

        string bundle = Path.Combine(TestHome.NewFolder("r77-traces-bundle"), "Traced" + Bundles.Extension);
        Bundles.Write(c, bundle);
        var read = Bundles.Read(bundle, TestHome.NewFolder("r77-traces-scratch"), out var problem)!;
        Assert.True(read != null, problem);
        Assert.Equal(["first", "second"], Assert.Single(read.Traces.Loads).Traces.Select(t => t.Name));

        var dst = new SideStore(TestHome.NewFolder("r77-traces-dst"));
        string dest = Path.Combine(TestHome.NewFolder("r77-traces-dest"), read.FileName);
        Bundles.Import(dst, read, dest, out var counts);
        Assert.Equal(new BundleCounts(0, 0), counts);
        var back = Assert.Single(PressureTraces.Open(dst).Data.Loads);
        Assert.Equal(Path.GetFullPath(dest), back.Load.Path);
        var original = src.Peek(PressureTraces.Kind).Data.Loads.Single(l => l.Load.Path == link.Path).Traces;
        Assert.Equal(JsonSerializer.Serialize(original, SideStore.Json), JsonSerializer.Serialize(back.Traces, SideStore.Json));

        // a load with no traces writes no traces part
        string plain = SaveLoad(TestHome.NewFolder("r77-traces-loads"), "Plain");
        Assert.Empty(Bundles.Gather(src, File.ReadAllBytes(plain), plain, LoadLinks.Read(plain)!).Traces.Loads);
    }

    [Fact]
    public void GA06_traces_that_do_not_fit_beside_the_others_are_counted_as_left_out()
    {
        var src = new SideStore(TestHome.NewFolder("r77-tcap-src"));
        string path = SaveLoad(TestHome.NewFolder("r77-tcap-loads"), "Full");
        var id = LoadLinks.Read(path)!;
        Assert.True(PressureTraces.Open(src).Change(f => f.Loads.Add(new LoadTraces { Load = LoadLinks.Of(path, id), Traces = [Trace("one"), Trace("two")] }), out _));
        var c = Bundles.Gather(src, File.ReadAllBytes(path), path, id);

        // the file here one short of its cap: one of the two fits
        var dst = new SideStore(TestHome.NewFolder("r77-tcap-dst"));
        string folder = TestHome.NewFolder("r77-tcap-others");
        Assert.True(PressureTraces.Open(dst).Change(f =>
        {
            for (int l = 0; f.Loads.Sum(x => x.Traces.Count) < PressureTraces.MaxInFile - 1; l++)
            {
                var load = new LoadTraces { Load = new LoadLink { Path = Path.Combine(folder, $"o{l}.grtload"), FileName = $"o{l}", Fingerprint = $"r77-o{l}" } };
                while (load.Traces.Count < PressureTraces.MaxPerLoad && f.Loads.Sum(x => x.Traces.Count) + load.Traces.Count < PressureTraces.MaxInFile - 1)
                    load.Traces.Add(Trace("o"));
                f.Loads.Add(load);
            }
        }, out _));
        string dest = Path.Combine(TestHome.NewFolder("r77-tcap-dest"), c.FileName);
        Assert.Equal(new BundleCounts(0, 1), Bundles.Preview(dst, c, dest));
        Bundles.Import(dst, c, dest, out var counts);
        Assert.Equal(new BundleCounts(0, 1), counts);
        var data = PressureTraces.Open(dst).Data;
        Assert.Equal(PressureTraces.MaxInFile, PressureTraces.Count(data));
        Assert.Equal(["one"], data.Loads.Single(l => l.Load.Path == Path.GetFullPath(dest)).Traces.Select(t => t.Name));
    }

    // ── A bundle near the caps says what it kept and left out, and backs up first ────────────────────────

    [Fact]
    public async Task GB01_a_bundle_near_the_caps_names_kept_and_left_out_counts_and_leaves_a_backup()
    {
        Loc.Use("en");
        var src = new SideStore(TestHome.NewFolder("r77-caps-src"));
        string path = SaveLoad(TestHome.NewFolder("r77-caps-loads"), "Near");
        var c = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        c.Weather.Logs.Add(Log("bundle one", 3000));
        c.Weather.Logs.Add(Log("bundle two", 3001));
        c.Rifles.Rifles.Add(new Rifle { Id = "r1", Name = "Bundle rifle" });
        string bundle = Path.Combine(TestHome.NewFolder("r77-caps-bundle"), "Near" + Bundles.Extension);
        Bundles.Write(c, bundle);

        var store = new SideStore(TestHome.NewFolder("r77-caps-here"));
        Assert.True(WeatherLogs.Open(store).Change(f => { for (int i = 0; i < WeatherLogs.MaxLogs; i++) f.Logs.Add(Log($"mine {i}", i)); }, out _));
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle { Id = "r1", Name = "My rifle" }), out _));
        byte[] weatherBefore = File.ReadAllBytes(store.PathOf(WeatherLogs.Name));

        var said = new List<string>();
        var problems = new List<string>();
        string folder = TestHome.NewFolder("r77-caps-dest");
        var vm = new YourDataViewModel
        {
            Store = () => store, Say = said.Add, SayProblem = (t, _) => problems.Add(t),
            Confirm = (_, _, _, _, _, _) => Task.FromResult("cancel"), FileReplaced = _ => { }, OpenLoad = _ => { },
            CurrentLoad = () => null, OpenLoads = () => [], FileWork = work => Task.FromResult(work()),
            PickOpen = (_, _, _) => Task.FromResult<string?>(bundle), PickFolder = _ => Task.FromResult<string?>(folder),
        };
        vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        await vm.ImportBundleCommand.ExecuteAsync(null);
        Assert.Empty(problems);

        // the rifle here is kept as it is; two of the oldest logs went to stay within the cap
        Assert.Equal("My rifle", Rifles.Open(store).Data.Rifles.Single(r => r.Id == "r1").Name);
        var logs = WeatherLogs.Open(store).Data.Logs;
        Assert.Equal(WeatherLogs.MaxLogs, logs.Count);
        Assert.Contains(logs, l => l.Name == "bundle two");
        Assert.DoesNotContain(logs, l => l.Name == "mine 0");

        // a backup of the side files as they were, named in the line with the counts
        var backup = Assert.Single(Backups.List(store));
        var parts = Backups.Check(backup.Path, out _)!;
        Assert.Equal(weatherBefore, parts.Single(p => p.Name == WeatherLogs.Name + ".json").Bytes);
        Assert.Equal(Loc.F("Data.Bundle.ImportedCounts0123", "Near.grtload", 1, 2, Path.GetFileName(backup.Path)), Assert.Single(said));
    }

    [Fact]
    public void GB01_a_bundle_that_keeps_and_drops_nothing_counts_nothing()
    {
        var src = new SideStore(TestHome.NewFolder("r77-none-src"));
        string path = SaveLoad(TestHome.NewFolder("r77-none-loads"), "None");
        var c = Bundles.Gather(src, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        c.Rifles.Rifles.Add(new Rifle { Id = "r1", Name = "Same rifle" });
        var store = new SideStore(TestHome.NewFolder("r77-none-here"));
        Assert.True(Rifles.Open(store).Change(f => f.Rifles.Add(new Rifle { Id = "r1", Name = "Same rifle" }), out _));
        string dest = Path.Combine(TestHome.NewFolder("r77-none-dest"), c.FileName);
        Assert.False(Bundles.Preview(store, c, dest).Any);
        Bundles.Import(store, c, dest, out var counts);
        Assert.False(counts.Any);
    }

    // ── An unsaved load's typo marks outlive its tab ──────────────────────────────────────────────────────

    static LoadSession Slipped()
    {
        var doc = new LoadDocument(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])).Snapshot());
        LoadEdit.SetBase(doc, Fields.CaseLength, LoadEdit.GetBase(doc, Fields.CaseLength) / 10);
        return new LoadSession(doc, live: false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GA02_an_unsaved_loads_mark_is_written_when_it_is_saved_and_shows_when_it_is_opened_again(bool shellTells)
    {
        var store = new SideStore(TestHome.NewFolder("r77-typo-store"));
        string path = Path.Combine(TestHome.NewFolder("r77-typo-load"), "typo.grtload");
        using (var s = Slipped())
        {
            var vm = new TypoViewModel { CurrentLoad = () => s, Store = () => store, Today = () => new DateOnly(2026, 12, 9) };
            vm.Refresh();
            Assert.True(vm.Unsaved);
            vm.Mark(Assert.Single(vm.Open), true);
            Assert.False(File.Exists(store.PathOf(TypoChecks.Name)));

            s.Save(path);
            if (shellTells) vm.Saved(s);   // the shell's save
            else vm.Refresh();             // else the sheet's next look
            Assert.False(vm.Unsaved);
            Assert.Single(vm.Checked);
            Assert.True(File.Exists(store.PathOf(TypoChecks.Name)));
        }

        // the tab is gone; the load opened again keeps its mark
        using var again = LoadSession.Open(path);
        var later = new TypoViewModel { CurrentLoad = () => again, Store = () => store };
        later.Refresh();
        Assert.Equal(0, later.Count);
        Assert.Single(later.Checked);
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_block_is_at_the_end_of_every_language_file_in_the_same_order_with_its_own_words()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        var files = Directory.GetFiles(Path.Combine(d!.FullName, "src", "Ogive", "Lang"), "*.json");
        Assert.Equal(27, files.Length);
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(files.Single(f => Path.GetFileName(f) == "en.json")))!;
        foreach (var file in files)
        {
            var keys = new List<string>();
            var reader = new Utf8JsonReader(File.ReadAllBytes(file));
            while (reader.Read()) if (reader.TokenType == JsonTokenType.PropertyName) keys.Add(reader.GetString()!);
            int at = keys.IndexOf(Keys[0]);
            Assert.True(at > 0, file);
            Assert.Equal(Keys, keys.Skip(at).Take(Keys.Length));
            var words = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            if (Path.GetFileName(file) != "en.json")
                foreach (var k in Keys) Assert.NotEqual(en[k], words[k]);
        }
    }
}
