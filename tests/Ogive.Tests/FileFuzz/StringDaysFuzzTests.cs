using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Spreads;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged string-days.json never stops Ogive and is never written over. Whatever is
/// on disk, the store reads something usable (no nulls, places, title indexes and masses in range (a record outside is
/// dropped), picks with a day, one record per load),
/// keeps the damaged file renamed beside it, the Spreads sheet's "Predicted and measured" section opens on it (and on
/// damaged range days and plans), and what it then writes reads back as a good file.</summary>
public class StringDaysFuzzTests
{
    const double Gr = 0.00006479891;

    static StringDaysFile Good()
    {
        var f = new StringDaysFile { Schema = StringDays.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new LoadStringDays
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load ünï " + i)),
                Strings = Enumerable.Range(0, 4).Select(c => new StringDay
                {
                    Sheet = c % 2 == 0 ? "Ladder ünï" : "", TitleIndex = c == 2 ? 1 : 0, Charge = c, MassKg = (40 + 0.3 * c) * Gr, Day = c == 3 ? StringDays.SheetTemperature : "day" + c,
                }).ToList(),
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(StringDaysFile f, string what)
    {
        Assert.NotNull(f.Loads);
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load); Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotNull(l.Strings); Assert.NotEmpty(l.Strings);
            Assert.True(l.Strings.Count <= StringDays.MaxStrings, what);
            Assert.Equal(l.Strings.Count, l.Strings.Select(s => (s.Sheet, s.TitleIndex, s.Charge, s.MassKg)).Distinct().Count());
            foreach (var s in l.Strings)
            {
                Assert.NotNull(s); Assert.NotNull(s.Sheet); Assert.False(string.IsNullOrEmpty(s.Day), what);
                Assert.InRange(s.Charge, 0, StringDays.MaxCharge);
                Assert.InRange(s.TitleIndex, 0, StringDays.MaxCharge);
                Assert.True(double.IsFinite(s.MassKg) && s.MassKg >= 0 && s.MassKg <= RangePlans.MaxMassKg, $"{what}: {s.MassKg}");
            }
            _ = LoadLinks.FingerprintOf(l.Load);
            _ = StringDays.PickOf(f, l.Load, "Ladder ünï", 1, 0, 40 * Gr);
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("string-days-fuzz"));
            string file = store.PathOf(StringDays.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<StringDaysFile> book;
            try { book = StringDays.Open(store); }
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
            Assert.True(book.Change(f => StringDays.Pick(f, link, "S", 1, 2, 41 * Gr, "dayX"), out var problem), $"{name}: {problem}");
            var back = store.Read(StringDays.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Equal("dayX", StringDays.PickOf(back.Data, link, "S", 1, 2, 41 * Gr));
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
            var store = new SideStore(TestHome.NewFolder("string-days-fuzz-bak"));
            string file = store.PathOf(StringDays.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = StringDays.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Loads.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_drop_their_record_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("string-days-fuzz-range"));
        File.WriteAllText(store.PathOf(StringDays.Name), """
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"strings":[{"sheet":null,"charge":-5,"massKg":1e300,"day":"d1"},{"sheet":"s","charge":99999999,"massKg":-1,"day":"d2"},{"day":""},null]},
              {"load":{"path":"/b.grtload"},"strings":[{"sheet":"s","charge":"oops","day":"d3"},{"sheet":"t","charge":1,"massKg":0.0025,"day":"d4"},
                {"sheet":"t","titleIndex":-1,"charge":2,"massKg":0.0025,"day":"d5"},{"sheet":"t","titleIndex":2,"charge":2,"massKg":0.0025,"day":"d6"}]},
              {"load":{"path":""},"strings":[{"day":"x"}]},
              {"load":{"path":"/c.grtload"},"strings":[]},
              null
            ]}
            """);
        var book = StringDays.Open(store);
        AssertUsable(book.Data, "range");
        // every string of /a is out of range (place or mass), so the load is gone with them: held in range, they could
        // take another string's pick
        Assert.DoesNotContain(book.Data.Loads, l => l.Load.Path == "/a.grtload");
        var b = Assert.Single(book.Data.Loads);
        Assert.Equal("/b.grtload", b.Load.Path);
        Assert.Equal(["d4", "d6"], b.Strings.Select(s => s.Day));
        Assert.Equal(0, b.Strings[0].TitleIndex);   // a record without the index is the first sheet of that title
        Assert.Equal(2, b.Strings[1].TitleIndex);
    }

    [Fact]
    public void The_section_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("string-days-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        long id = Measurements.NewSheet(session.Doc, "Ladder ünï");
        int c = Measurements.AddCharge(session.Doc, id);
        Assert.True(Measurements.SetChargeMass(session.Doc, id, c, 40 * Gr));
        Assert.True(Measurements.AddShots(session.Doc, id, c, [(800, null), (805, null), (811, null)]));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("string-days-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(StringDays.Name), bytes);
            // the range days and plans it reads, damaged the same way
            File.WriteAllBytes(store.PathOf(RangeDays.Name), bytes);
            File.WriteAllBytes(store.PathOf(RangePlans.Name), bytes);
            var problems = new List<string>();
            var vm = new SpreadsViewModel { Store = () => store, CurrentLoad = () => session, SayProblem = (t, _) => problems.Add(t) };
            try { vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); vm.Relocalize(); }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            var row = Assert.Single(vm.Measured.Rows);
            Assert.True(row.DayChoices.Count >= 1, name);
            row.DayPick = row.DayChoices[^1];
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
