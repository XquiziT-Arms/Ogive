using System.Text.Json;
using Grt.Core;
using Ogive.Core.Store;
using Ogive.Features.Match;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged matches.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (unique ids, every count and number in range or not there, a match's lot one
/// that is in the file), keeps the damaged file renamed beside it, the sheet opens on it, and what it then writes reads
/// back as a good file.</summary>
public class MatchFuzzTests
{
    static MatchFile Good()
    {
        var f = new MatchFile { Schema = MatchLog.Schema };
        for (int i = 0; i < 2; i++)
            f.Lots.Add(new AmmoLot
            {
                Id = "lot" + i, Name = $"Lot {i} ünïcode", Loaded = "2026-0" + (i + 3) + "-01", Rounds = 200 + i, Notes = "a\nb", BrassLot = i == 0 ? "brass-1" : "",
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
            });
        for (int i = 0; i < 3; i++)
            f.Matches.Add(new MatchEntry
            {
                Id = "m" + i, Date = "2026-1" + i + "-05", Place = $"Club {i}", Discipline = "F-Class", Rifle = "Rifle " + (i % 2), AmmoLot = "lot" + (i % 2),
                RoundsFired = 60 + i, AirTempC = -5.5 + 10 * i, HumidityPct = 40 + i, WindSpeedMs = 2.5, WindFromDeg = 90 * i, ConditionsNote = "mirage",
                Score = "592-38X", Notes = "n",
                Stages = [new MatchStage { Id = "s1", Name = "300 m", Score = "198-12X", Notes = "x", MissWind = i, MissMe = 1, MissAmmo = 0 },
                          new MatchStage { Id = "s2", Name = "600 m", Score = "195-8X", MissWind = 2 }],
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(MatchFile f, string what)
    {
        Assert.NotNull(f.Matches);
        Assert.NotNull(f.Lots);
        Assert.Equal(f.Matches.Count, f.Matches.Select(m => m.Id).Distinct().Count());
        Assert.Equal(f.Lots.Count, f.Lots.Select(l => l.Id).Distinct().Count());
        var lots = f.Lots.Select(l => l.Id).ToHashSet();
        foreach (var l in f.Lots)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Id), what);
            Assert.NotNull(l.Name); Assert.NotNull(l.Loaded); Assert.NotNull(l.Notes); Assert.NotNull(l.BrassLot);
            Assert.True(l.Rounds is null || MatchLog.RoundsOk(l.Rounds.Value), what);
            if (l.Load != null) { Assert.False(string.IsNullOrEmpty(l.Load.Path), what); _ = LoadLinks.FingerprintOf(l.Load); }
            var r = MatchLog.ResultOf(f, l.Id);
            Assert.True(r.Left is null || r.Left >= 0, what);
        }
        foreach (var m in f.Matches)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Id), what);
            Assert.NotNull(m.Date); Assert.NotNull(m.Place); Assert.NotNull(m.Discipline); Assert.NotNull(m.Rifle);
            Assert.NotNull(m.ConditionsNote); Assert.NotNull(m.Score); Assert.NotNull(m.Notes); Assert.NotNull(m.Stages);
            Assert.True(m.AmmoLot.Length == 0 || lots.Contains(m.AmmoLot), what);
            Assert.True(m.RoundsFired is null || MatchLog.RoundsOk(m.RoundsFired.Value), what);
            Assert.True(m.AirTempC is null || RangeDays.AirOk(m.AirTempC.Value), what);
            Assert.True(m.HumidityPct is null || RangeDays.HumidityOk(m.HumidityPct.Value), what);
            Assert.True(m.WindSpeedMs is null || RangeDays.WindOk(m.WindSpeedMs.Value), what);
            Assert.True(m.WindFromDeg is null || RangeDays.DirectionOk(m.WindFromDeg.Value), what);
            Assert.Equal(m.Stages.Count, m.Stages.Select(s => s.Id).Distinct().Count());
            foreach (var s in m.Stages)
            {
                Assert.False(string.IsNullOrWhiteSpace(s.Id), what);
                Assert.NotNull(s.Name); Assert.NotNull(s.Score); Assert.NotNull(s.Notes);
                Assert.True(MatchLog.MissesOk(s.MissWind) && MatchLog.MissesOk(s.MissMe) && MatchLog.MissesOk(s.MissAmmo), what);
            }
            _ = MatchLog.Misses(m);
        }
        _ = MatchLog.Ordered(f);
        _ = MatchLog.OrderedLots(f);
        _ = MatchLog.RoundsByRifle(f);
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("match-fuzz"));
            string file = store.PathOf(MatchLog.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<MatchFile> book;
            try { book = MatchLog.Open(store); }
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
            // whatever came out writes and reads back as a good file
            Assert.True(book.Change(f => f.Matches.Add(new MatchEntry { Id = "after", Place = "after", Stages = [new MatchStage { Id = "s", MissMe = 2 }] }), out var problem), $"{name}: {problem}");
            var back = store.Read(MatchLog.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Matches, m => m.Place == "after");
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_main_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("match-fuzz-bak"));
            string file = store.PathOf(MatchLog.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = MatchLog.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Matches.Count);
            Assert.Equal(2, book.Data.Lots.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("match-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(MatchLog.Name), bytes);
            var problems = new List<string>();
            var vm = new MatchViewModel { Store = () => store, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); vm.ShowLotList(); vm.ShowMatchList(); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            Assert.Equal(vm.Data!.Matches.Count, vm.Matches.Count);
            Assert.Equal(vm.Data!.Lots.Count, vm.Lots.Count);
            vm.NewMatch();
            Assert.True(vm.HasSelected, name);
            vm.AddStage();
            Assert.True(vm.HasStages, name);
            vm.NewLot();
            Assert.True(vm.HasLot, name);
            vm.Close();
        }
    }
}
