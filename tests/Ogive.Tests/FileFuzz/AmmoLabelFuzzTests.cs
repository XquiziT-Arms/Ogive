using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Paper;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged ammo-labels.json never stops Ogive and is never written over. Whatever is on disk,
/// the store reads something usable (a known label size or none, texts on one line and short, a copy count in range, one
/// record a load), keeps the damaged file renamed beside it, the sheet opens on it, and what it then writes reads back.</summary>
[Collection("Language")]
public class AmmoLabelFuzzTests
{
    static AmmoLabelFile Good(LoadLink? link = null)
    {
        var f = new AmmoLabelFile { Schema = AmmoLabels.Schema, Format = "letter-30", Qr = false };
        for (int i = 0; i < 4; i++)
            f.Loads.Add(new LoadLabel
            {
                Load = i == 0 && link != null ? link : LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                Date = "2026-12-0" + (i + 1), Lot = "Lot ünïcode " + i, Rifle = "Tikka · Bartlein", Note = "box " + i, Copies = 10 * (i + 1),
            });
        return f;
    }

    static byte[] GoodBytes(LoadLink? link = null) => JsonSerializer.SerializeToUtf8Bytes(Good(link), SideStore.Json);

    static void AssertUsable(AmmoLabelFile f, string what)
    {
        Assert.NotNull(f.Format);
        Assert.True(f.Format.Length == 0 || LabelFormats.Find(f.Format) != null, what);
        Assert.NotNull(f.Loads);
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load);
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.True(l.Date.Length == 0 || AmmoLabels.TidyDate(l.Date) == l.Date, what);
            foreach (var t in new[] { l.Lot, l.Rifle, l.Note })
            {
                Assert.NotNull(t);
                Assert.True(t.Length <= AmmoLabels.MaxText, what);
                Assert.DoesNotContain('\n', t);
            }
            Assert.InRange(l.Copies, 1, AmmoLabels.MaxCopies);
            _ = LoadLinks.FingerprintOf(l.Load);
        }
    }

    [Fact]
    public void Every_damaged_labels_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        Loc.Use("en");
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("labels-fuzz"));
            string file = store.PathOf(AmmoLabels.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<AmmoLabelFile> book;
            try { book = AmmoLabels.Open(store); }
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
            Assert.True(book.Change(f => { var l = AmmoLabels.For(f, new LoadLink { Path = "/after.grtload" }); l.Lot = "after"; l.Copies = 3; }, out var problem), $"{name}: {problem}");
            var back = store.Read(AmmoLabels.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Loads, l => l.Lot == "after" && l.Copies == 3);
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
            var store = new SideStore(TestHome.NewFolder("labels-fuzz-bak"));
            string file = store.PathOf(AmmoLabels.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = AmmoLabels.Open(store);
            if (book.Problem == SideProblem.None) continue;
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(4, book.Data.Loads.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        Loc.Use("en");
        string loadPath = Path.Combine(TestHome.NewFolder("labels-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), loadPath);
        using var load = LoadSession.Open(loadPath);
        var good = GoodBytes(LoadLinks.For(load));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("labels-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(AmmoLabels.Name), bytes);
            var problems = new List<string>();
            var vm = new PaperViewModel
            {
                Store = () => store, CurrentLoad = () => load, SayProblem = (t, _) => problems.Add(t),
                RunWork = work => Task.FromResult(work()), Post = a => a(), Today = () => new DateOnly(2026, 12, 6),
            };
            try
            {
                vm.Open(PaperKind.Labels, UnitSet.Metric, CardPaper.A4);
                vm.SetUnits(UnitSet.Imperial);
                _ = vm.LabelsShown;
                vm.LotText = "fuzz";
                vm.Commit();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            Assert.Equal("fuzz", vm.LotText);
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
