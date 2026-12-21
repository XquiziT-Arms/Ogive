using System.Globalization;
using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using SkiaSharp;

namespace Ogive.Tests;

/// <summary>Your entries: a powder's two pictures stored the way GMP stores them, the UBCS chart, the
/// drawing link, dates in each language's short format, and the hover tips.</summary>
public class EntriesRound9Tests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static readonly DateTime Noon = new(2026, 12, 4, 12, 0, 0);
    static UserDb Fixed(string folder) => new(folder, () => Noon);

    static byte[] Png(int width = 40, int height = 30, byte alpha = 255)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(200, 30, 30, alpha));
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    static byte[] Jpeg(int width = 20, int height = 20)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    static UserDb WithPowder(string folder)
    {
        var user = Fixed(folder);
        user.Add("propellant", DbEntry.Blank("propellant").With("pname", "Powder").With("mname", "Maker"));
        return user;
    }

    static string Uuid(UserEntry e, string tag) => e.Get(PropellantPhoto.UuidVar(tag));

    [Fact]
    public void A_picture_Ogive_saves_is_the_bytes_GMPs_own_Set_writes_and_GMPs_reader_shows_it()
    {
        string a = TestHome.NewFolder("ogive"), b = TestHome.NewFolder("gmp");
        WithPowder(a);
        File.Copy(Path.Combine(a, Path.GetFileName(Fixed(a).PathOf("propellant"))), Path.Combine(b, Path.GetFileName(Fixed(a).PathOf("propellant"))));
        var ogive = Fixed(a);
        var gmp = Fixed(b);
        byte[] jpeg = Jpeg();

        var edit = new UserEntryEdit("propellant", Assert.Single(ogive.Entries("propellant")), clock: () => Noon);
        Assert.False(edit.Dirty);
        edit.SetPicture(PropellantPhoto.Picture, "powder.jpg", jpeg);
        edit.SetPicture(PropellantPhoto.Detail, "close.jpg", jpeg);
        Assert.True(edit.Dirty);
        var saved = edit.Save(ogive);

        // GMP's editor: Set on each tab, then Update
        var old = Assert.Single(gmp.Entries("propellant"));
        var next = PropellantPhoto.Set(PropellantPhoto.Set(old, PropellantPhoto.Picture, "powder.jpg", jpeg, Noon, UserDb.UserName), PropellantPhoto.Detail, "close.jpg", jpeg, Noon, UserDb.UserName);
        next = next.With(PropellantPhoto.UuidVar(PropellantPhoto.Picture), Uuid(saved, PropellantPhoto.Picture)).With(PropellantPhoto.UuidVar(PropellantPhoto.Detail), Uuid(saved, PropellantPhoto.Detail));
        gmp.Update("propellant", old, next);   // the uuids are random; everything else must match byte for byte
        Assert.Equal(File.ReadAllBytes(gmp.PathOf("propellant")), File.ReadAllBytes(ogive.PathOf("propellant")));

        // GMP's reader, from scratch, gets the picture back
        var read = Assert.Single(UserDbFile.Read(ogive.PathOf("propellant")), e => e.Table == "propellant").Entry;
        Assert.Equal(jpeg, PropellantPhoto.Get(read, PropellantPhoto.Picture, NoLibrary));
        Assert.Equal(jpeg, PropellantPhoto.Get(read, PropellantPhoto.Detail, NoLibrary));
        Assert.Equal("own", EntryPhotos.Source(read, PropellantPhoto.Picture));
    }

    [Fact]
    public void Removing_a_picture_clears_its_uuid_and_nested_entry_as_GMPs_Delete_does_and_one_undo_is_not_needed_when_nothing_changed()
    {
        var user = WithPowder(TestHome.NewFolder("userdb"));
        var first = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        first.SetPicture(PropellantPhoto.Picture, "p.jpg", Jpeg());
        first.Save(user);

        var edit = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        Assert.Equal("own", edit.PictureSource(PropellantPhoto.Picture));
        edit.RemovePicture(PropellantPhoto.Picture);
        Assert.True(edit.Dirty);
        var saved = edit.Save(user);
        Assert.Equal("", Uuid(saved, PropellantPhoto.Picture));
        Assert.Null(saved.Child(PropellantPhoto.Picture));
        Assert.Equal("none", EntryPhotos.Source(saved, PropellantPhoto.Picture));

        // set then remove again before saving leaves the entry as it was: not dirty
        var again = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        again.SetPicture(PropellantPhoto.Detail, "d.jpg", Jpeg());
        again.RemovePicture(PropellantPhoto.Detail);
        Assert.False(again.Dirty);
    }

    [Fact]
    public void Selecting_a_library_picture_stores_only_its_uuid_and_only_a_powder_has_pictures()
    {
        var user = WithPowder(TestHome.NewFolder("userdb"));
        var edit = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        edit.SelectPicture(PropellantPhoto.Picture, "abcdef0123456789");
        var saved = edit.Save(user);
        Assert.Equal("abcdef0123456789", Uuid(saved, PropellantPhoto.Picture));
        Assert.Null(saved.Child(PropellantPhoto.Picture));
        Assert.Equal("library", EntryPhotos.Source(saved, PropellantPhoto.Picture));
        Assert.False(new UserEntryEdit("projectile", DbEntry.Blank("projectile")).HasPictures);
        Assert.False(new UserEntryEdit("caliber", DbEntry.Blank("caliber")).HasPictures);
    }

    [Fact]
    public void A_PNG_becomes_a_JPEG_on_white_and_a_JPEG_is_kept_as_it_is_and_a_text_file_is_refused()
    {
        var (jpeg, error) = EntryPhotos.ToJpeg(Png(alpha: 0));   // fully transparent: white, as GMP's gallery does
        Assert.Null(error);
        Assert.Equal(0xFF, jpeg![0]);
        Assert.Equal(0xD8, jpeg[1]);
        using var decoded = SKBitmap.Decode(jpeg);
        var c = decoded.GetPixel(5, 5);
        Assert.True(c.Red > 240 && c.Green > 240 && c.Blue > 240);

        byte[] own = Jpeg();
        Assert.Equal(own, EntryPhotos.ToJpeg(own).Item1);
        Assert.Equal("Entries.Pic.NotAPicture", EntryPhotos.ToJpeg(Encoding.UTF8.GetBytes("not a picture")).Item2);
        Assert.Equal("Entries.Pic.NotAPicture", EntryPhotos.ToJpeg([]).Item2);
    }

    [Fact]
    public void A_picture_file_is_read_with_its_name_and_a_missing_or_huge_one_gives_a_message_key()
    {
        string folder = TestHome.NewFolder("pics");
        string path = Path.Combine(folder, "My powder.png");
        File.WriteAllBytes(path, Png());
        var (jpeg, name, error) = EntryPhotos.Read(path);
        Assert.Null(error);
        Assert.NotNull(jpeg);
        Assert.Equal("My powder.jpg", name);
        Assert.Equal("Entries.Pic.Unreadable", EntryPhotos.Read(Path.Combine(folder, "gone.png")).Item3);
    }

    [Fact]
    public void A_picture_that_would_push_the_powders_file_past_what_GMPs_reader_takes_is_refused()
    {
        string folder = TestHome.NewFolder("userdb");
        var user = WithPowder(folder);
        var edit = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        edit.SetPicture(PropellantPhoto.Picture, "small.jpg", Jpeg());
        Assert.Null(edit.Problem(user));

        // two pictures that together pass the budget (a real full file: Review090EntriesTests)
        var big = new UserEntryEdit("propellant", Assert.Single(user.Entries("propellant")), clock: () => Noon);
        big.SetPicture(PropellantPhoto.Picture, "huge.jpg", new byte[(int)(EntryPhotos.FileBudget / 2)]);
        big.SetPicture(PropellantPhoto.Detail, "huge2.jpg", new byte[(int)(EntryPhotos.FileBudget / 2)]);
        Assert.Equal(Loc.T("Entries.Pic.NoRoom"), big.Problem(user));
    }

    [Fact]
    public void The_UBCS_chart_round_trips_and_only_writes_when_a_box_changed()
    {
        var untouched = new UbcsChartViewModel("Maker Bullet", "this is not a code");
        Assert.False(untouched.Changed);
        Assert.Equal(10, untouched.Boxes.Count);

        var chart = new UbcsChartViewModel("Maker Bullet", "");
        Assert.Equal("", chart.Code);
        chart.Pick(1, Ubcs.Attributes[0].Choices[1].Code);
        chart.Pick(3, Ubcs.Attributes[2].Choices[0].Code);
        Assert.True(chart.Changed);
        string code = chart.Code;
        Assert.Equal(code, Ubcs.Format(Ubcs.Parse(code)));
        var again = new UbcsChartViewModel("x", code);
        Assert.Equal(code, again.Code);
        Assert.False(again.Changed);
        chart.ClearCommand.Execute(null);
        Assert.Equal("", chart.Code);
        Assert.All(chart.Boxes, b => Assert.Equal(Ubcs.Unset, b.Code));
    }

    [Fact]
    public void The_drawing_link_opens_only_web_addresses_and_launches_nothing_in_tests()
    {
        Assert.Equal("https://example.org/drawing.pdf", EntryLink.Target("https://example.org/drawing.pdf", "CIP"));
        Assert.Equal("http://example.org/a", EntryLink.Target("http://example.org/a", ""));
        Assert.Null(EntryLink.Target("", ""));
        Assert.Null(EntryLink.Target("ftp://example.org/a.pdf", ""));
        Assert.Null(EntryLink.Target("javascript:alert(1)", ""));
        Assert.Null(EntryLink.Target("file:///etc/passwd", ""));
        string cache = TestHome.NewFolder("cache");
        var was = EntryLink.CacheRoot;
        EntryLink.CacheRoot = () => cache;
        try { Assert.Null(EntryLink.Target("no-such-sheet.pdf", "CIP")); }
        finally { EntryLink.CacheRoot = was; }

        var startWas = EntryLink.Start;
        System.Diagnostics.ProcessStartInfo? got = null;
        EntryLink.Start = info => { got = info; return true; };
        try
        {
            Assert.True(EntryLink.Open("https://example.org/drawing.pdf"));
            Assert.NotNull(got);
            Assert.Contains("https://example.org/drawing.pdf", got!.UseShellExecute ? got.FileName : got.ArgumentList.Single());
        }
        finally { EntryLink.Start = startWas; }
    }

    [Fact]
    public void A_pictures_temp_file_gets_its_own_folder_and_a_safe_name()
    {
        string one = EntryLink.WriteTemp("a/b:c.png", Jpeg());
        string two = EntryLink.WriteTemp("a/b:c.png", Jpeg());
        Assert.NotEqual(one, two);
        Assert.EndsWith(".jpg", one);
        Assert.True(File.Exists(one) && File.Exists(two));
    }

    [Theory]
    [InlineData("en", "2026-12-31", "12/31/2026")]
    [InlineData("de", "2026-12-31", "31.12.2026")]
    [InlineData("fi", "2026-12-31", "31.12.2026")]
    [InlineData("ja", "2026-12-31", "2026/12/31")]
    [InlineData("sv", "2026-12-31", "2026-12-31")]
    [InlineData("fr", "2026-01-05", "05/01/2026")]
    public void Dates_show_in_the_languages_short_format_and_store_as_GMP_does(string lang, string stored, string shown)
    {
        var culture = CultureInfo.GetCultureInfo(lang == "en" ? "en-US" : lang);
        Assert.Equal(shown, EntryDates.Show(stored, culture));
        Assert.Equal(stored, EntryDates.Store(shown, culture));
        Assert.Equal(stored, EntryDates.Store(stored, culture));   // ISO is always accepted
    }

    [Fact]
    public void A_stored_text_that_is_not_a_date_stays_as_it_is_and_a_typed_non_date_is_not_stored_as_one()
    {
        var de = CultureInfo.GetCultureInfo("de");
        Assert.Equal("around 1998", EntryDates.Show("around 1998", de));
        Assert.Equal("", EntryDates.Show("", de));
        Assert.Null(EntryDates.Store("next week", de));
        Assert.Null(EntryDates.Store("2026-13-40", de));
        Assert.Equal("2026-12-31", EntryDates.Store(" 31.12.2026 ", de));
        Assert.Equal("2026-12-31", EntryDates.Stored(new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void A_date_column_of_a_cartridge_is_shown_in_the_language_and_an_untouched_entry_keeps_its_stored_text()
    {
        var user = Fixed(TestHome.NewFolder("userdb"));
        user.Add("caliber", DbEntry.Blank("caliber").With("cname", "Test").With("cipdate", "2020-03-04"));
        var edit = new UserEntryEdit("caliber", Assert.Single(user.Entries("caliber")), clock: () => Noon);
        var x = EntryExtras.Of("caliber").Single(e => e.Column == "cipdate");
        Assert.Equal("2020-03-04", edit.Extra("cipdate"));
        Assert.Equal("2020-03-04", EntryExtras.Store(x, EntryExtras.Show(x, "2020-03-04", UnitSet.Metric), UnitSet.Metric));
        Assert.False(edit.Dirty);
    }
}
