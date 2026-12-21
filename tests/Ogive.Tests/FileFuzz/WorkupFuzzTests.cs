using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Workup;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged workups.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (every sign one the guide knows, every number in range or not there, no step
/// without a real charge), keeps the damaged file renamed beside it, the sheet opens on it, and what it then writes reads
/// back as a good file.</summary>
[Collection("Language")]
public class WorkupFuzzTests
{
    static WorkupFile Good(LoadLink? link = null)
    {
        var f = new WorkupFile { Schema = WorkupStore.Schema };
        for (int i = 0; i < 3; i++)
        {
            var w = new Workup
            {
                Id = "w" + i, Name = $"Workup {i} ünïcode", Created = "2026-12-0" + (i + 1), Plan = i == 0 ? "plan-1" : "", Barrel = i == 1 ? "barrel-1" : "",
                Load = link ?? LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Rules = new StopRules { Primer = i == 2 ? Signs.Off : Signs.Cratered, Ejector = i != 1, Bolt = Signs.Hard, ExpansionMaxM = 0.0127e-3, VelocityMaxMs = 880, ModelLimit = i != 2 },
                PickedKg = i == 0 ? 0.00262 : null, Checked = i == 0,
            };
            for (int s = 0; s < 4; s++)
            {
                var str = new WorkupString { Id = $"s{i}{s}", MassKg = 0.0025 + 0.0001 * s, Day = s == 0 ? "day-1" : "", Note = "a\nb", Confirm = s == 3 };
                for (int n = 0; n < 3; n++)
                    str.Shots.Add(new WorkupShot
                    {
                        VelocityMs = n == 2 ? null : 800 + 5 * s + n, Primer = Signs.PrimerLooks[n % 4], Ejector = n == 1,
                        Bolt = Signs.BoltLifts[n % 3], ExpansionM = n == 0 ? 0.008e-3 : null, Note = "shot " + n,
                    });
                w.Strings.Add(str);
            }
            f.Workups.Add(w);
        }
        return f;
    }

    static byte[] GoodBytes(LoadLink? link = null) => JsonSerializer.SerializeToUtf8Bytes(Good(link), SideStore.Json);

    static void AssertUsable(WorkupFile f, string what)
    {
        Assert.NotNull(f.Workups);
        Assert.Equal(f.Workups.Count, f.Workups.Select(w => w.Id).Distinct().Count());
        foreach (var w in f.Workups)
        {
            Assert.False(string.IsNullOrWhiteSpace(w.Id), what);
            Assert.NotNull(w.Name); Assert.NotNull(w.Created); Assert.NotNull(w.Plan); Assert.NotNull(w.Barrel); Assert.NotNull(w.Load); Assert.NotNull(w.Rules);
            Assert.True(w.Rules.Primer == Signs.Off || Signs.PrimerLevel(w.Rules.Primer) > 0, what);
            Assert.True(w.Rules.Bolt == Signs.Off || Signs.BoltLevel(w.Rules.Bolt) > 0, what);
            Assert.True(w.Rules.ExpansionMaxM is null || WorkupStore.ExpansionLimitOk(w.Rules.ExpansionMaxM.Value), what);
            Assert.True(w.Rules.VelocityMaxMs is null || WorkupStore.VelocityOk(w.Rules.VelocityMaxMs.Value), what);
            Assert.True(w.PickedKg is null || RangePlans.GoodMass(w.PickedKg.Value), what);
            Assert.True(w.Strings.Count <= WorkupStore.MaxStrings, what);
            Assert.Equal(w.Strings.Count, w.Strings.Select(s => s.Id).Distinct().Count());
            foreach (var s in w.Strings)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Id), what);
                Assert.True(RangePlans.GoodMass(s.MassKg), what);
                Assert.NotNull(s.Day); Assert.NotNull(s.Note);
                Assert.True(s.Shots.Count <= WorkupStore.MaxShots, what);
                foreach (var x in s.Shots)
                {
                    Assert.NotNull(x); Assert.NotNull(x.Note);
                    Assert.Contains(x.Primer, Signs.PrimerLooks);
                    Assert.Contains(x.Bolt, Signs.BoltLifts);
                    Assert.True(x.VelocityMs is null || WorkupStore.VelocityOk(x.VelocityMs.Value), what);
                    Assert.True(x.ExpansionM is null || WorkupStore.ExpansionOk(x.ExpansionM.Value), what);
                }
            }
            // the guide reads it without throwing
            var rows = WorkupGuide.Rows(w, _ => null, []);
            _ = WorkupGuide.States(w, rows);
            if (w.Load.Path.Length > 0) _ = LoadLinks.FingerprintOf(w.Load);
        }
    }

    [Fact]
    public void Every_damaged_workups_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        Loc.Use("en");
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("workup-fuzz"));
            string file = store.PathOf(WorkupStore.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<WorkupFile> book;
            try { book = WorkupStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None)
            {
                fine++;
                Assert.Empty(kept);
                Assert.Null(book.Notice);
            }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
                Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice, StringComparison.Ordinal);
            }
            Assert.True(book.Change(f => WorkupStore.Add(f, new LoadLink { Path = "/after.grtload" }, "after", "2026-12-06", "", [0.0026, 0.0027]), out var problem), $"{name}: {problem}");
            var back = store.Read(WorkupStore.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Workups, w => w.Name == "after" && w.Strings.Count == 2);
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_main_file_with_a_good_bak_always_opens_the_bak()
    {
        Loc.Use("en");
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("workup-fuzz-bak"));
            string file = store.PathOf(WorkupStore.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = WorkupStore.Open(store);
            if (book.Problem == SideProblem.None) continue;
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Workups.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        Loc.Use("en");
        string loadPath = Path.Combine(TestHome.NewFolder("workup-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), loadPath);
        using var load = LoadSession.Open(loadPath);
        var good = GoodBytes(LoadLinks.For(load));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("workup-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(WorkupStore.Name), bytes);
            var problems = new List<string>();
            var vm = new WorkupViewModel
            {
                Store = () => store, CurrentLoad = () => load, SayProblem = (t, _) => problems.Add(t),
                RunWork = work => Task.FromResult(work()), Today = () => new DateOnly(2026, 12, 6),
            };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                foreach (var w in vm.Workups.ToList()) { vm.SelectCommand.Execute(w); if (vm.Rows.Count > 0) vm.LogShots(vm.Rows[0]); }
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            vm.NewWorkup();
            Assert.True(vm.HasWorkup, name);
            vm.Close();
        }
    }
}
