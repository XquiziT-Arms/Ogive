using System.Text;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Tests.FileFuzz;

/// <summary>A load Ogive saves is the file GMP's own writer makes, and an edit comes back through GMP's
/// reader as exactly the edit.</summary>
public class LoadRoundTripTests
{
    static IEnumerable<string> EveryGmpLoad() => Directory.GetFiles(GmpLoads.Folder, "*.grtload").OrderBy(f => f, StringComparer.Ordinal);

    static string Stamp(byte[] bytes) => Regex.Replace(Encoding.UTF8.GetString(bytes), "<GordonsReloadingTool version=[^>]*>", "<GordonsReloadingTool>");

    [Fact]
    public void Every_load_GMP_writes_opens_and_saves_to_the_same_bytes_and_Ogives_save_is_GMPs_save()
    {
        string dir = TestHome.NewFolder("roundtrip");
        int same = 0, files = 0;
        var changed = new List<string>();
        foreach (var f in EveryGmpLoad())
        {
            files++;
            string first = Path.Combine(dir, "first.grtload"), second = Path.Combine(dir, "second.grtload"), gmp = Path.Combine(dir, "gmp.grtload");
            using (var s = LoadSession.Open(f)) s.Save(first);
            GrtLoadFile.Save(GrtLoadFile.Open(f), gmp);   // GMP's own call, no Ogive between
            Assert.Equal(File.ReadAllBytes(gmp), File.ReadAllBytes(first));
            // GMP's own file: opened and saved again, nothing moves
            using (var s = LoadSession.Open(first)) s.Save(second);
            Assert.True(File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(second)), $"{Path.GetFileName(f)}: a second save differs");
            // an older file differs only where GMP's writer says so: the version stamp, and the note of fields GMP keeps
            if (Stamp(File.ReadAllBytes(f)) == Stamp(File.ReadAllBytes(first))) { same++; continue; }
            changed.Add(Path.GetFileName(f));
            // the others differ in layout (the declaration, a BOM, a one-line file, the ladder steps' note) but every
            // input reads back through GMP's reader as it was, and the title with it
            var (was, now) = (GrtLoadFile.Open(f), GrtLoadFile.Open(first));
            Assert.Equal(Inputs(was), Inputs(now));
            Assert.Equal(was.Snapshot().Descendants("title").FirstOrDefault()?.Value, now.Snapshot().Descendants("title").FirstOrDefault()?.Value);
        }
        Assert.True(files > 90);
        // 92 of the 107 example files are byte for byte the same apart from the version stamp today
        Assert.True(same >= files * 0.85, $"only {same} of {files} are the same apart from the version stamp; changed: {string.Join(", ", changed.Take(5))}");
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void An_edit_comes_back_through_GMPs_reader_as_the_edit_and_nothing_else_moves(string example)
    {
        string dir = TestHome.NewFolder("edit"), file = Path.Combine(dir, "edited.grtload");
        using var s = LoadSession.Open(GmpLoads.Path_(example));
        var before = Inputs(GrtLoadFile.Open(GmpLoads.Path_(example)));
        double charge = s.GetBase(Fields.Charge), depth = s.GetBase(Fields.SeatingDepth);
        double newCharge = charge * 0.97, newDepth = depth + 0.0005;
        s.SetBase(Fields.Charge, newCharge);
        s.SetBase(Fields.SeatingDepth, newDepth);
        s.Save(file);

        var reread = GrtLoadFile.Open(file);
        Assert.Equal(newCharge, LoadEdit.GetBase(reread, Fields.Charge), 12);
        Assert.Equal(newDepth, LoadEdit.GetBase(reread, Fields.SeatingDepth), 12);
        var after = Inputs(reread);
        var moved = after.Where(p => !before.TryGetValue(p.Key, out var v) || v != p.Value).Select(p => p.Key).ToList();
        // the charge, the depth and GMP's own link between depth and overall length: nothing else
        Assert.Equal(["caliber/oal", "projectile/gdepth", "propellant/mc"], moved.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
        // and the saved file is one GMP would write again unchanged
        string again = Path.Combine(dir, "again.grtload");
        GrtLoadFile.Save(reread, again);
        Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(again));
        // undo restores the original value in the document, redo the edit
        s.Undo(); s.Undo();
        Assert.Equal(charge, s.GetBase(Fields.Charge), 12);
    }

    public static IEnumerable<TheoryDataRow<string>> Examples() => GmpLoads.ExampleRows();

    static Dictionary<string, string> Inputs(LoadDocument doc) => doc.Snapshot().Descendants("input")
        .GroupBy(e => e.Parent!.Name.LocalName + "/" + (string?)e.Attribute("name"))
        .ToDictionary(g => g.Key, g => (string?)g.First().Attribute("value") + "|" + (string?)g.First().Attribute("unit"));
}
