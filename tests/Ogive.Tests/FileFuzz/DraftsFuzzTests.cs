using System.Text;
using System.Xml;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged draft never stops Ogive starting. A draft's JSON or the sheets' boxes that do
/// not read are left out (never half shown, never thrown); a damaged draft load fails only in the ways recovery catches.</summary>
public class DraftsFuzzTests
{
    static readonly string Id = "0123456789abcdef0123456789abcdef";

    static byte[] GoodInfo()
    {
        string dir = TestHome.NewFolder("drafts-good");
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        Drafts.Write(new DraftInfo(Id, "/loads/ünïcode load.grtload", "Ünïcode load", "ab12", new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc), false), s.Doc.Snapshot(), dir);
        return File.ReadAllBytes(Path.Combine(dir, Id + ".json"));
    }

    static byte[] GoodSheets()
    {
        string dir = TestHome.NewFolder("drafts-sheets-good");
        Drafts.WriteSheets(
        [
            new SheetDraft("lots", "id1", new() { ["Product"] = "H4350", ["NotesText"] = "two\nlines" }),
            new SheetDraft("plan", "", new() { ["Name"] = "Ladder", ["ChargesText"] = "40, 40.3, 40.6" }),
        ], dir);
        return File.ReadAllBytes(Path.Combine(dir, "sheets.json"));
    }

    [Fact]
    public void Every_damaged_draft_info_reads_as_a_usable_draft_or_none()
    {
        var good = GoodInfo();
        Assert.NotNull(Drafts.ParseInfo(good));
        int none = 0, read = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            DraftInfo? info;
            try { info = Drafts.ParseInfo(bytes); }
            catch (Exception e) { Assert.Fail($"{name}: {e.GetType().Name} {e.Message}"); return; }
            if (info == null) { none++; continue; }
            read++;
            Assert.True(Drafts.IsId(info.Id), name);
            Assert.NotNull(info.Path); Assert.NotNull(info.Title); Assert.NotNull(info.Hash);
            Assert.True(info.Path.Length <= 4096 && info.Title.Length <= 400 && info.Hash.Length <= 128, name);
            Assert.Equal(1, info.Schema);
        }
        Assert.True(none > 0 && read > 0, $"none {none}, read {read}");
    }

    [Fact]
    public void Every_damaged_sheets_file_reads_as_usable_boxes_or_none()
    {
        var good = GoodSheets();
        Assert.Equal(2, Drafts.ParseSheets(good).Count);
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            IReadOnlyList<SheetDraft> sheets;
            try { sheets = Drafts.ParseSheets(bytes); }
            catch (Exception e) { Assert.Fail($"{name}: {e.GetType().Name} {e.Message}"); return; }
            Assert.True(sheets.Count <= Drafts.MaxSheets, name);
            foreach (var s in sheets)
            {
                Assert.False(string.IsNullOrEmpty(s.Sheet), name);
                Assert.NotNull(s.Selection);
                Assert.InRange(s.Values.Count, 1, Drafts.MaxValues);
                Assert.All(s.Values, kv => Assert.True(kv.Key.Length is > 0 and <= 64 && kv.Value != null && kv.Value.Length <= Drafts.MaxValueLength, name));
            }
        }
    }

    [Fact]
    public void A_folder_of_damaged_drafts_lists_only_the_good_ones()
    {
        string dir = TestHome.NewFolder("drafts-folder");
        var good = GoodInfo();
        using (var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0])))
            Drafts.Write(new DraftInfo(Id, "", "Good", "", DateTime.UtcNow, false), s.Doc.Snapshot(), dir);
        int i = 0;
        foreach (var (_, bytes) in Corpus.Bytes(good).Take(12))
        {
            string id = (i++).ToString("x32");
            File.WriteAllBytes(Path.Combine(dir, id + ".json"), bytes);
            File.WriteAllBytes(Path.Combine(dir, id + ".grtload"), bytes);
        }
        File.WriteAllText(Path.Combine(dir, "not-an-id.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "sheets.json"), "\0\0");
        var found = Assert.Single(Drafts.List(dir));
        Assert.Equal("Good", found.Title);
        Assert.Empty(Drafts.ReadSheets(dir));
    }

    [Fact]
    public void A_damaged_draft_load_fails_only_in_the_ways_recovery_catches()
    {
        string dir = TestHome.NewFolder("drafts-load");
        var info = new DraftInfo(Id, "", "Damaged", "", DateTime.UtcNow, false);
        byte[] good = File.ReadAllBytes(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Xml(good)))
        {
            File.WriteAllBytes(Path.Combine(dir, Id + ".grtload"), bytes);
            try { _ = Drafts.OpenLoad(info, dir).Snapshot(); }
            catch (Exception e) when (Trouble.IsFileProblem(e) || e is XmlException or FileTooLargeException or InvalidDataException) { }
            catch (Exception e) { Assert.Fail($"{name}: {e.GetType().Name} {e.Message}"); }
        }
    }
}
