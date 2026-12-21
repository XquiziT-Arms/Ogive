using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged cast.json never stops Ogive and is never written over. Whatever is on disk, the
/// store reads something usable (the sizing, the rule of thumb and the notes of a load all work on it), keeps the damaged
/// file renamed beside it, and what it then writes reads back as a good file.</summary>
public class CastFuzzTests
{
    static readonly LoadLink Link = LoadLinks.Of("/loads/a ünï.grtload", new LoadIdentity(".45-70", "405 FN", "IMR 4198", "a ünï.grtload"));

    static CastFile Good()
    {
        var f = new CastFile { Schema = CastLog.Schema };
        for (int i = 0; i < 3; i++)
        {
            f.Slugs.Add(new CastSlug { Id = "s" + i, Name = $"Slug {i}", ThroatM = 0.01170 + i * 1e-5, GrooveM = 0.01163 + i * 1e-5, Date = "2026-11-0" + (i + 1) });
            f.Casts.Add(new CastEntry
            {
                Id = "c" + i, Mix = $"WW + {i} % tin ünï", Bhn = 12 + i, Cooling = CastEntry.Coolings[i], Date = "2026-11-1" + i,
                SizedM = 0.01168 + i * 1e-5, Slug = "s" + i, GasCheck = i % 2 == 0, Coat = CastEntry.Coats[i], CoatName = "lube " + i,
                BulletLot = "lot" + i, Notes = "a\nb",
            });
        }
        for (int i = 0; i < 4; i++)
            CastLog.AddNote(f, Link, new LeadingNote { Id = "n" + i, Date = "2026-12-0" + (i + 1), Level = LeadingNote.Levels[i % 3], Cast = "c" + (i % 3), Mix = "WW", Text = "note " + i }, _ => false);
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(CastFile f, string what)
    {
        Assert.NotNull(f.Casts); Assert.NotNull(f.Slugs); Assert.NotNull(f.Loads);
        Assert.Equal(f.Casts.Count, f.Casts.Select(c => c.Id).Distinct().Count());
        Assert.Equal(f.Slugs.Count, f.Slugs.Select(s => s.Id).Distinct().Count());
        foreach (var s in f.Slugs)
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Id), what);
            Assert.NotNull(s.Name); Assert.NotNull(s.Date);
            Assert.True(s.ThroatM is null || CastLog.DiameterOk(s.ThroatM.Value), what);
            Assert.True(s.GrooveM is null || CastLog.DiameterOk(s.GrooveM.Value), what);
        }
        foreach (var c in f.Casts)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), what);
            Assert.NotNull(c.Mix); Assert.NotNull(c.Date); Assert.NotNull(c.CoatName); Assert.NotNull(c.Notes); Assert.NotNull(c.BulletLot);
            Assert.Contains(c.Cooling, CastEntry.Coolings);
            Assert.Contains(c.Coat, CastEntry.Coats);
            Assert.True(c.Bhn is null || CastLog.BhnOk(c.Bhn.Value), what);
            Assert.True(c.SizedM is null || CastLog.DiameterOk(c.SizedM.Value), what);
            Assert.True(c.Slug.Length == 0 || CastLog.FindSlug(f, c.Slug) != null, what);
            var sizing = CastNotes.Sizing(c, CastLog.FindSlug(f, c.Slug));
            Assert.True(sizing.OverGrooveM is null || double.IsFinite(sizing.OverGrooveM.Value), what);
            if (c.Bhn is { } b) Assert.True(double.IsFinite(CastNotes.RuleOfThumbBar(b)), what);
        }
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l.Load); Assert.NotNull(l.Load.Path); Assert.NotEmpty(l.Notes);
            foreach (var n in l.Notes)
            {
                Assert.False(string.IsNullOrWhiteSpace(n.Id), what);
                Assert.Contains(n.Level, LeadingNote.Levels);
                Assert.NotNull(n.Text); Assert.NotNull(n.Mix); Assert.NotNull(n.Cast); Assert.NotNull(n.Date);
            }
            _ = CastLog.NotesOf(f, l.Load);
        }
        _ = CastLog.NotesOf(f, Link);
    }

    [Fact]
    public void Every_damaged_cast_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("cast-fuzz"));
            string file = store.PathOf(CastLog.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<CastFile> book;
            try { book = CastLog.Open(store); }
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
            Assert.True(book.Change(f =>
            {
                f.Casts.Add(new CastEntry { Id = CastLog.NewId(), Mix = "after", Bhn = 18 });
                CastLog.AddNote(f, Link, new LeadingNote { Id = CastLog.NewId(), Text = "after" }, _ => false);
            }, out var problem), $"{name}: {problem}");
            var back = store.Read(CastLog.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Casts, c => c.Mix == "after");
            Assert.Contains(CastLog.NotesOf(back.Data, Link), n => n.Text == "after");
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
            var store = new SideStore(TestHome.NewFolder("cast-fuzz-bak"));
            string file = store.PathOf(CastLog.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = CastLog.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Casts.Count);
            Assert.Equal(3, book.Data.Slugs.Count);
            Assert.Equal(4, CastLog.NotesOf(book.Data, Link).Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void A_salvaged_file_keeps_every_casting_value_slug_and_note_that_still_reads()
    {
        // one bad hardness, one bad slug, one bad note: the rest of the casting, the slugs and the load's notes are kept
        string json = """
        { "schema": 1,
          "casts": [ { "id": "c", "mix": "Kept", "bhn": "hard", "sizedM": 0.01168, "gasCheck": true, "coat": "powder", "slug": "s" }, 7,
                     { "id": "d", "mix": "Other", "cooling": "oil" } ],
          "slugs": [ { "id": "s", "name": "Sharps", "grooveM": 0.0116 }, { "id": "t", "throatM": "wide" } ],
          "loads": [ { "load": { "path": "/a.grtload", "caliber": "c" }, "notes": [ { "id": "n", "level": "heavy", "text": "kept" }, { "id": 5 }, "x" ] } ] }
        """;
        var store = new SideStore(TestHome.NewFolder("cast-salvage"));
        File.WriteAllText(store.PathOf(CastLog.Name), json);
        var book = CastLog.Open(store);
        Assert.Equal(SideProblem.Salvaged, book.Problem);
        Assert.Equal(2, book.Data.Casts.Count);
        var c = book.Data.Casts[0];
        Assert.Equal(("Kept", true, CastEntry.PowderCoat, "s"), (c.Mix, c.GasCheck, c.Coat, c.Slug));
        Assert.Null(c.Bhn);
        Assert.Equal(0.01168, c.SizedM!.Value, 12);
        Assert.Equal(CastEntry.NoCooling, book.Data.Casts[1].Cooling);
        var s = Assert.Single(book.Data.Slugs);
        Assert.Equal(("s", "Sharps"), (s.Id, s.Name));
        var l = Assert.Single(book.Data.Loads);
        Assert.Equal("/a.grtload", l.Load.Path);
        var n = Assert.Single(l.Notes);
        Assert.Equal((LeadingNote.Heavy, "kept"), (n.Level, n.Text));
        AssertUsable(book.Data, "salvaged");
    }
}
