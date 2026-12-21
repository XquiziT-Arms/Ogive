using System.Text;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Synth;

namespace Ogive.Tests.FileFuzz;

/// <summary>The other files Ogive reads: GMP's user database tables, GMP's BNP1 powder store, the
/// powder search configuration, photos, and a database that is not one.</summary>
public class OtherFilesFuzzTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static string Load() => GmpLoads.Path_(GmpLoads.Examples[0]);

    // ── GMP's user database ────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("propellant")]
    [InlineData("projectile")]
    [InlineData("caliber")]
    public void A_damaged_user_table_is_an_error_to_show_never_a_crash(string table)
    {
        string good = TestHome.NewFolder("userdb-good");
        using var session = LoadSession.Open(Load());
        var (maker, name, lot) = UserEntries.Names(table, session.Doc);
        UserEntries.Save(new UserDb(good), NoLibrary, table, session.Doc, maker, name, lot);
        var bytes = File.ReadAllBytes(new UserDb(good).PathOf(table));

        string dir = TestHome.NewFolder("userdb-fuzz");
        var user = new UserDb(dir);
        var cache = new UserEntryCache(user);
        var problems = new List<string>();
        int bad = 0, ok = 0;
        foreach (var (what, data) in Corpus.Bytes(bytes).Concat(Corpus.Xml(bytes)))
        {
            File.WriteAllBytes(user.PathOf(table), data);
            try
            {
                string? error = user.Error(table);
                if (error == null) ok++; else bad++;
                _ = user.Search(table, "");
                _ = user.Search(table, name);
                _ = cache.Entries(table);
                // the screens ask for the state of the load against the table; saving into a table that cannot be read says why
                try { _ = UserEntries.State(user, table, session.Doc); } catch (Exception e) when (UserEntries.IsFileError(e)) { }
                try { UserEntries.Save(user, NoLibrary, table, session.Doc, maker, name, lot); } catch (Exception e) when (UserEntries.IsFileError(e) || e is UserDbLiveFileException) { }
            }
            catch (Exception e) { problems.Add($"{what}: {e.GetType().Name}: {(e.Message.Length > 90 ? e.Message[..90] : e.Message)}"); }
        }
        Assert.True(problems.Count == 0, $"{ok} read, {bad} refused, {problems.Count} problems:\n" + string.Join("\n", problems.Take(30)));
        Assert.True(bad > 10);
    }

    [Fact]
    public void A_user_table_another_program_holds_open_is_an_error_to_show()
    {
        string dir = TestHome.NewFolder("userdb-locked");
        var user = new UserDb(dir);
        File.WriteAllText(user.PathOf("propellant"), "<x/>");
        using (new FileStream(user.PathOf("propellant"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.NotNull(user.Error("propellant"));
            Assert.Empty(user.Search("propellant", ""));
            Assert.Empty(new UserEntryCache(user).Entries("propellant"));
        }
    }

    // ── GMP's BNP1 powder store ────────────────────────────────────────────────────────────────────────────────

    const string GoodStore = """
        {"Version":1,"Powders":{"hodgdon|h4350":{"Base":"Single","Ba":1.25,"Source":"book","FittedFrom":null,"Date":"2026-12-01T08:30:00"},
        "alliant|reloder 16":{"Base":"Double","Ba":0.9,"Source":"fitted","FittedFrom":"a load","Date":"2026-12-02T08:30:00"}}}
        """;

    [Fact]
    public void A_damaged_BNP1_store_starts_empty_keeps_a_bad_copy_and_never_hands_out_a_wrong_powder()
    {
        string dir = TestHome.NewFolder("store");
        string file = Path.Combine(dir, "bnp1-powders.json");
        var good = Encoding.UTF8.GetBytes(GoodStore);
        File.WriteAllBytes(file, good);
        Assert.NotNull(new EngineModel(file).Store.Saved("hodgdon|h4350"));
        int usable = 0;
        foreach (var (what, data) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            File.WriteAllBytes(file, data);
            File.Delete(file + ".bad");
            Bnp1PowderStore store;
            try { store = new EngineModel(file).Store; }
            catch (Exception e) { Assert.Fail($"{what}: Load threw {e.GetType().Name}: {e.Message}"); return; }
            foreach (var key in new[] { "hodgdon|h4350", "alliant|reloder 16" })
                if (store.Saved(key) is { } entry)
                {
                    usable++;
                    Assert.True(double.IsFinite(entry.Ba) && entry.Ba > 0 && Enum.IsDefined(entry.Base), $"{what}: {key} is not a usable powder");
                }
        }
        Assert.True(usable > 20);
    }

    [Fact]
    public void A_BNP1_store_another_program_holds_open_leaves_the_file_alone()
    {
        string dir = TestHome.NewFolder("store-locked");
        string file = Path.Combine(dir, "bnp1-powders.json");
        File.WriteAllText(file, GoodStore);
        var before = File.ReadAllBytes(file);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var store = new EngineModel(file).Store;
            Assert.Null(store.Saved("hodgdon|h4350"));
            // saving a fit while the file could not be read is refused: what is in it is not ours to replace
            var fit = new Bnp1Entry(Bnp1Base.Single, 1.1, "fitted", "a load", new DateTime(2026, 12, 5));
            Assert.Throws<IOException>(() => store.Set(new PowderName("Maker", "Powder"), fit));
            Assert.Null(store.Saved("maker|powder"));
        }
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    // ── the powder search configuration (GMP's Open configuration) ─────────────────────────────────────────────

    [Fact]
    public async Task A_damaged_search_configuration_is_a_notice_on_the_sheet_never_a_crash()
    {
        var good = Encoding.UTF8.GetBytes(PowderSearchConfig.Default.ToXml());
        string dir = TestHome.NewFolder("config"), file = Path.Combine(dir, "search.xml");
        var problems = new List<string>();
        int shown = 0, applied = 0;
        foreach (var (what, data) in Corpus.Bytes(good).Concat(Corpus.Xml(good)))
        {
            File.WriteAllBytes(file, data);
            var vm = new SynthViewModel { PickOpenConfig = () => Task.FromResult<string?>(file) };
            try
            {
                await vm.OpenConfigCommand.ExecuteAsync(null);
                if (vm.HasProblem) shown++; else applied++;
            }
            catch (Exception e) { problems.Add($"{what}: {e.GetType().Name}: {(e.Message.Length > 90 ? e.Message[..90] : e.Message)}"); }
        }
        Assert.True(problems.Count == 0, $"{applied} applied, {shown} shown, {problems.Count} problems:\n" + string.Join("\n", problems.Take(30)));
        Assert.True(shown > 10);
    }

    // ── photos ─────────────────────────────────────────────────────────────────────────────────────────────────

    static byte[] Picture(SkiaSharp.SKEncodedImageFormat format)
    {
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var c = new SkiaSharp.SKCanvas(bitmap)) { c.Clear(SkiaSharp.SKColors.SteelBlue); c.DrawCircle(30, 20, 10, new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Orange }); }
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    [Theory]
    [InlineData(SkiaSharp.SKEncodedImageFormat.Jpeg)]
    [InlineData(SkiaSharp.SKEncodedImageFormat.Png)]
    public void A_damaged_photo_is_a_reason_to_show_never_a_crash_or_a_picture_that_cannot_be_drawn(SkiaSharp.SKEncodedImageFormat format)
    {
        var good = Picture(format);
        string dir = TestHome.NewFolder("photos"), file = Path.Combine(dir, "photo." + (format == SkiaSharp.SKEncodedImageFormat.Png ? "png" : "jpg"));
        var problems = new List<string>();
        int fine = 0, refused = 0;
        foreach (var (what, data) in Corpus.Bytes(good, 40))
        {
            File.WriteAllBytes(file, data);
            try
            {
                var (jpeg, _, error) = EntryPhotos.Read(file);
                var (pic, groupError) = ShotGroups.ReadPhoto(file);
                Assert.True((jpeg == null) == (error != null), what);
                Assert.True((pic == null) == (groupError != null), what);
                if (jpeg != null) Assert.True(DecodesWhole(jpeg), what + ": a JPEG was taken that does not decode");
                if (error != null) Assert.True(Loc.Has(error), what);
                if (groupError != null) Assert.True(Loc.Has(groupError), what);
                if (pic != null) { Assert.True(pic.Width > 0 && pic.Height > 0, what); fine++; } else refused++;
            }
            catch (Exception e) { problems.Add($"{what}: {e.GetType().Name}: {(e.Message.Length > 90 ? e.Message[..90] : e.Message)}"); }
        }
        Assert.True(problems.Count == 0, $"{fine} fine, {refused} refused, {problems.Count} problems:\n" + string.Join("\n", problems.Take(30)));
        Assert.True(refused > 10);
    }

    /// <summary>Every pixel of the bytes decodes, as a JPEG (what GMP stores).</summary>
    static bool DecodesWhole(byte[] jpeg)
    {
        using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(jpeg));
        if (codec == null || codec.EncodedFormat != SkiaSharp.SKEncodedImageFormat.Jpeg || codec.Info.Width <= 0 || codec.Info.Height <= 0) return false;
        var info = new SkiaSharp.SKImageInfo(codec.Info.Width, codec.Info.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul);
        using var bitmap = new SkiaSharp.SKBitmap(info);
        return codec.GetPixels(info, bitmap.GetPixels()) == SkiaSharp.SKCodecResult.Success;
    }

    [Fact]
    public void A_photo_that_is_a_folder_a_missing_file_a_locked_file_or_too_big_is_a_reason_to_show()
    {
        string dir = TestHome.NewFolder("photos-odd");
        Assert.NotNull(EntryPhotos.Read(Path.Combine(dir, "missing.jpg")).Error);
        Assert.NotNull(ShotGroups.ReadPhoto(Path.Combine(dir, "missing.jpg")).Error);
        Assert.NotNull(EntryPhotos.Read(dir).Error);
        Assert.NotNull(ShotGroups.ReadPhoto(dir).Error);
        string locked = Path.Combine(dir, "locked.jpg");
        File.WriteAllBytes(locked, Picture(SkiaSharp.SKEncodedImageFormat.Jpeg));
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.NotNull(EntryPhotos.Read(locked).Error);
            Assert.NotNull(ShotGroups.ReadPhoto(locked).Error);
        }
        string huge = Path.Combine(dir, "huge.jpg");
        using (var f = File.Create(huge)) f.SetLength(EntryPhotos.MaxFileBytes + ShotGroups.MaxPhotoBytes + 1);
        Assert.Equal("Entries.Pic.TooBig", EntryPhotos.Read(huge).Error);
        Assert.Equal("Group.PhotoTooBig", ShotGroups.ReadPhoto(huge).Error);
    }

    // ── a database that is not one ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_library_database_that_is_damaged_or_empty_is_a_database_that_is_not_there()
    {
        string dir = TestHome.NewFolder("library");
        var rng = new Random(Corpus.Seed + 9);
        var variants = new List<(string, byte[])>
        {
            ("empty", []), ("text", Encoding.UTF8.GetBytes("not a database")), ("zeros", new byte[5000]),
            ("random 1 KB", RandomBytes(rng, 1024)), ("random 300 KB", RandomBytes(rng, 300_000)), ("one byte", [1]),
        };
        foreach (var (what, data) in variants)
        {
            string file = Path.Combine(dir, "grt-db.bin");
            File.WriteAllBytes(file, data);
            try
            {
                using var db = ReloadingDb.Open(file);
                Assert.False(db.Available, what);
                _ = db.SearchPropellants("h4350");   // asking a library that is not there gives nothing, not a crash
            }
            catch (Exception e) { Assert.Fail($"{what}: {e.GetType().Name}: {e.Message}"); }
        }
        string held = Path.Combine(dir, "held.bin");
        File.WriteAllBytes(held, new byte[8192]);
        using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { using var locked = ReloadingDb.Open(held); Assert.False(locked.Available); }
        using var gone = ReloadingDb.Open(Path.Combine(dir, "nope", "grt-db.bin"));
        Assert.False(gone.Available);
    }

    static byte[] RandomBytes(Random rng, int n) { var b = new byte[n]; rng.NextBytes(b); return b; }
}
