using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Suppressor;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged suppressors.json never stops Ogive and is never written over. Whatever is
/// on disk, the store reads something usable (no nulls, ids of their own, lengths, weights, shifts, reminders and round
/// counts in range, tags only to cans that are there, one record per load), keeps the damaged file renamed beside it, the
/// Suppressor sheet opens on it, and what it then writes reads back as a good file.</summary>
public class SuppressorFuzzTests
{
    const double Gr = 0.00006479891;

    static SuppressorFile Good()
    {
        var f = new SuppressorFile { Schema = Suppressors.Schema };
        for (int i = 0; i < 3; i++)
            f.Cans.Add(new Can
            {
                Id = "can" + i, Name = "Can ünï " + i, Rifle = "Rifle " + (i % 2), Mount = "direct thread", LengthM = 0.15 + 0.01 * i,
                WeightKg = 0.4, RemindRounds = i == 0 ? null : 300, Notes = "notes",
                Events = Enumerable.Range(0, 4).Select(e => new CanEvent
                {
                    Id = $"e{i}{e}", Kind = CanEvent.Kinds[e % CanEvent.Kinds.Count], Date = $"2026-11-0{e + 1}",
                    Rounds = e % 3 == 0 ? 20 * e : null, State = e % 3 == 2 ? CanEvent.Cold : "",
                    VelocityMs = e % 3 == 2 ? 3.5 : null, UpMil = e % 3 == 2 ? 0.2 : null, RightMil = e % 3 == 2 ? -0.1 : null, Note = "n",
                }).ToList(),
            });
        for (int i = 0; i < 2; i++)
            f.Loads.Add(new LoadCanTags
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load ünï " + i)),
                Strings = Enumerable.Range(0, 3).Select(c => new StringTag { Sheet = "Day ünï", Charge = c, MassKg = (40 + 0.3 * c) * Gr, Can = c == 2 ? Suppressors.Off : "can" + c }).ToList(),
                Groups = [new GroupTag { Sheet = "Groups", Group = 0, Can = "can1" }],
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(SuppressorFile f, string what)
    {
        Assert.NotNull(f.Cans); Assert.NotNull(f.Loads);
        Assert.True(f.Cans.Count <= Suppressors.MaxCans, what);
        Assert.Equal(f.Cans.Count, f.Cans.Select(c => c.Id).Distinct().Count());
        var ids = f.Cans.Select(c => c.Id).Append(Suppressors.Off).ToHashSet();
        foreach (var c in f.Cans)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), what);
            Assert.NotNull(c.Name); Assert.NotNull(c.Rifle); Assert.NotNull(c.Mount); Assert.NotNull(c.Notes); Assert.NotNull(c.Events);
            if (c.LengthM is { } m) Assert.True(double.IsFinite(m) && m > 0 && m <= Suppressors.MaxLengthM, $"{what}: {m}");
            if (c.WeightKg is { } w) Assert.True(double.IsFinite(w) && w > 0 && w <= Suppressors.MaxWeightKg, $"{what}: {w}");
            if (c.RemindRounds is { } r) Assert.InRange(r, 1, Suppressors.MaxRounds);
            Assert.Equal(c.Events.Count, c.Events.Select(e => e.Id).Distinct().Count());
            foreach (var e in c.Events)
            {
                Assert.NotNull(e); Assert.NotNull(e.Kind); Assert.NotNull(e.Date); Assert.NotNull(e.State); Assert.NotNull(e.Note); Assert.NotNull(e.Tag);
                if (e.Rounds is { } n) Assert.InRange(n, 0, Suppressors.MaxRounds);
                if (e.VelocityMs is { } v) Assert.True(double.IsFinite(v) && Math.Abs(v) <= Suppressors.MaxShiftMs, what);
                if (e.UpMil is { } u) Assert.True(double.IsFinite(u) && Math.Abs(u) <= Suppressors.MaxShiftMil, what);
                if (e.RightMil is { } x) Assert.True(double.IsFinite(x) && Math.Abs(x) <= Suppressors.MaxShiftMil, what);
            }
            // the counts it shows never overflow or throw
            Assert.InRange(Suppressors.Rounds(c), 0, long.MaxValue);
            Assert.InRange(Suppressors.RoundsSinceCleaned(c), 0, Suppressors.Rounds(c));
            _ = Suppressors.CleaningDue(c);
            _ = Suppressors.Log(c);
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.True(l.Strings.Count + l.Groups.Count > 0, what);
            foreach (var s in l.Strings)
            {
                Assert.Contains(s.Can, ids);
                Assert.True(s.Charge >= 0 && s.TitleIndex >= 0, what);
                Assert.True(double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg, what);
            }
            foreach (var g in l.Groups) { Assert.Contains(g.Can, ids); Assert.True(g.Group >= 0 && g.TitleIndex >= 0, what); }
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("suppressor-fuzz"));
            string file = store.PathOf(Suppressors.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<SuppressorFile> book;
            try { book = Suppressors.Open(store); }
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
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f =>
            {
                f.Cans.Add(new Can { Id = "after", Name = "after" });
                Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, "after", 5, "2026-12-06");
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(Suppressors.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Equal("after", Suppressors.TagOf(back.Data, link, "S", 0, 1, 41 * Gr));
            Assert.Equal(5, Suppressors.Rounds(back.Data.Cans.Single(c => c.Id == "after")));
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
            var store = new SideStore(TestHome.NewFolder("suppressor-fuzz-bak"));
            string file = store.PathOf(Suppressors.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = Suppressors.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Cans.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_are_not_kept_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("suppressor-fuzz-range"));
        File.WriteAllText(store.PathOf(Suppressors.Name), """
            {"schema":1,"cans":[
              {"id":"a","name":"A","lengthM":"oops","weightKg":0.5,"events":[{"id":"1","kind":"rounds","rounds":"x"},{"id":"2","kind":"rounds","rounds":2000000000},{"id":"3","kind":"first","upMil":1e300}]},
              {"id":"b","name":null,"rifle":7,"remindRounds":-3},
              "not a can"
            ],"loads":[
              {"load":{"path":"/x.grtload"},"strings":[{"sheet":"S","charge":1,"massKg":1e300,"can":"a"},{"sheet":"S","charge":"two","can":"a"},{"sheet":"S","charge":3,"massKg":0.0026,"can":"b"}],"groups":"broken"},
              {"load":"broken","strings":[{"can":"a"}]}
            ]}
            """);
        var book = Suppressors.Open(store);
        AssertUsable(book.Data, "range");
        Assert.NotEqual(SideProblem.None, book.Problem);
        var a = book.Data.Cans.Single(c => c.Id == "a");
        Assert.Null(a.LengthM);
        Assert.Equal(0.5, a.WeightKg);
        Assert.Equal(["2", "3"], a.Events.Select(e => e.Id));
        Assert.Equal(Suppressors.MaxRounds, a.Events[0].Rounds);
        Assert.Null(a.Events[1].UpMil);
        var b = book.Data.Cans.Single(c => c.Id == "b");
        Assert.Equal("", b.Name);
        Assert.Null(b.RemindRounds);
        var l = Assert.Single(book.Data.Loads);
        Assert.Equal("/x.grtload", l.Load.Path);
        Assert.Equal(3, Assert.Single(l.Strings).Charge);
        Assert.Empty(l.Groups);
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("suppressor-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        long id = Measurements.NewSheet(session.Doc, "Day ünï");
        int c = Measurements.AddCharge(session.Doc, id);
        Assert.True(Measurements.SetChargeMass(session.Doc, id, c, 40 * Gr));
        Assert.True(Measurements.AddShots(session.Doc, id, c, [(800, null), (805, null), (811, null)]));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("suppressor-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(Suppressors.Name), bytes);
            var problems = new List<string>();
            var vm = new SuppressorViewModel { Store = () => store, CurrentLoad = () => session, Today = () => new DateOnly(2026, 12, 6), SayProblem = (t, _) => problems.Add(t) };
            try
            {
                vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); vm.Relocalize();
                foreach (var row in vm.Cans.ToList()) vm.SelectCommand.Execute(row);
                vm.NewCan();
                var s = Assert.Single(vm.Strings);
                s.Pick = s.Choices[^1];
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
