using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using Ogive.Features.Entry;

namespace Ogive.Tests;

/// <summary>The review of Your entries: the bullet tips (I3), Duplicate and the picture budget (I4), and typed
/// dates (I5).</summary>
public class Review090EntriesTests
{
    static readonly DateTime Noon = new(2026, 12, 4, 12, 0, 0);
    static UserDb Fixed(string folder) => new(folder, () => Noon);

    // ---- I3: the tips of the maker, name and lot boxes

    [Fact]
    public void Every_box_tip_of_every_table_is_real_text_and_never_a_key()
    {
        foreach (var table in UserEntries.Tables)
        {
            string[] boxes = table == "caliber" ? ["name"] : ["maker", "name", "lot"];
            foreach (var box in boxes)
            {
                string tip = EntryTips.Of(table, box);
                Assert.DoesNotContain("Entries.", tip);
                Assert.All(tip.Split('\n'), line => Assert.False(string.IsNullOrWhiteSpace(line), $"{table} {box}: {tip}"));
            }
            foreach (var x in EntryExtras.Of(table))
                Assert.DoesNotContain("Entries.", EntryTips.Of(x, UnitSet.Metric));
        }
        // the sheets themselves, on a bullet
        var entries = new EntriesViewModel { Table = "projectile" };
        var entry = new EntryViewModel { Table = "projectile" };
        foreach (var tip in new[] { entries.MakerTip, entries.NameTip, entries.LotTip, entry.MakerTip, entry.NameTip, entry.LotTip })
            Assert.DoesNotContain("Entries.", tip);
        Assert.Contains(Loc.T("Entries.Tip.Maker.bullet"), entries.MakerTip);
    }

    // ---- I4: Duplicate and the 64 MiB the powders file may hold

    /// <summary>A powder with two of the user's own pictures, written to a real powders file through the sheet's edit.</summary>
    static UserEntry PowderWithPictures(UserDb user, string name, int bytesEach)
    {
        var added = user.Add("propellant", DbEntry.Blank("propellant").With("pname", name).With("mname", "Maker"));
        var edit = new UserEntryEdit("propellant", added, clock: () => Noon);
        edit.SetPicture(PropellantPhoto.Picture, "one.jpg", new byte[bytesEach]);
        edit.SetPicture(PropellantPhoto.Detail, "two.jpg", new byte[bytesEach]);
        return edit.Save(user);
    }

    [Fact]
    public async Task Duplicate_refuses_a_copy_whose_pictures_would_make_the_powders_file_unreadable()
    {
        var user = Fixed(TestHome.NewFolder("userdb"));
        PowderWithPictures(user, "Big", 13_500_000);   // two pictures of about 18 MB each in the file: about 36 MB
        Assert.Single(user.Entries("propellant"));
        long before = new FileInfo(user.PathOf("propellant")).Length;

        var said = new List<string>();
        var view = new EntriesViewModel { Say = said.Add };
        view.Open(user, UnitSet.Metric, "propellant");
        await view.Duplicate();

        Assert.Equal(before, new FileInfo(user.PathOf("propellant")).Length);   // nothing written
        Assert.Single(user.Entries("propellant"));                             // and the file still reads
        Assert.Contains(Loc.T("Entries.Pic.NoRoomCopy"), said);
        Assert.Throws<ArgumentException>(() => UserEntries.Duplicate(user, "propellant", user.Entries("propellant")[0]));
    }

    [Fact]
    public async Task Duplicate_copies_small_pictures_with_the_entry()
    {
        var user = Fixed(TestHome.NewFolder("userdb"));
        var source = PowderWithPictures(user, "Small", 2000);
        var view = new EntriesViewModel();
        view.Open(user, UnitSet.Metric, "propellant");
        await view.Duplicate();
        var copy = Assert.Single(user.Entries("propellant"), e => e.Get("pname") != "Small");
        Assert.True(copy.Child(PropellantPhoto.Picture)!.SameAs(source.Child(PropellantPhoto.Picture)!));
        Assert.True(copy.Child(PropellantPhoto.Detail)!.SameAs(source.Child(PropellantPhoto.Detail)!));
    }

    [Fact]
    public void The_picture_budget_holds_on_a_real_powders_file_with_two_pictures()
    {
        var user = Fixed(TestHome.NewFolder("userdb"));
        PowderWithPictures(user, "Big", 13_500_000);
        var other = user.Add("propellant", DbEntry.Blank("propellant").With("pname", "Other").With("mname", "Maker"));
        Assert.Equal(2, user.Entries("propellant").Count);

        var small = new UserEntryEdit("propellant", other, clock: () => Noon);
        small.SetPicture(PropellantPhoto.Picture, "small.jpg", new byte[2_000_000]);
        Assert.Null(small.Problem(user));

        var big = new UserEntryEdit("propellant", other, clock: () => Noon);
        big.SetPicture(PropellantPhoto.Picture, "big.jpg", new byte[25_000_000]);
        Assert.Equal(Loc.T("Entries.Pic.NoRoom"), big.Problem(user));
        Assert.Throws<ArgumentException>(() => big.Save(user));
        Assert.Equal(2, user.Entries("propellant").Count);   // still GMP-readable
    }

    // ---- I5: typed dates

    /// <summary>The culture each shipped language formats with (Loc's own choice when the system does not speak it).</summary>
    static CultureInfo CultureOf(string code) => CultureInfo.GetCultureInfo(code switch
    {
        "pt-br" => "pt-BR", "pt" => "pt-PT", "es" => "es-ES", "zh" => "zh-CN", _ => code,
    });

    public static TheoryData<string> Codes => new(Loc.Languages.Select(l => l.Code));
    static readonly string[] Stored = ["2026-12-31", "2026-01-05", "2000-02-29", "1850-06-01", "2099-07-04"];

    [Theory, MemberData(nameof(Codes))]
    public void A_date_shown_in_each_language_is_stored_back_as_it_was(string code)
    {
        var culture = CultureOf(code);
        foreach (var s in Stored)
        {
            string shown = EntryDates.Show(s, culture);
            Assert.Contains(s[..4], shown);
            Assert.Equal(s, EntryDates.Store(shown, culture));
        }
        Assert.Equal("2026-12-31", EntryDates.Store(EntryDates.Example(culture), culture));
    }

    [Theory, MemberData(nameof(Codes))]
    public void A_two_digit_year_or_a_partial_date_is_never_guessed(string code)
    {
        var culture = CultureOf(code);
        var day = new DateTime(2026, 12, 31);
        string twoDigit = day.ToString(EntryDates.Pattern(culture).Replace("yyyy", "yy"), culture);
        Assert.Null(EntryDates.Store(twoDigit, culture));
        Assert.Null(EntryDates.Store("31.12.26", culture));
        Assert.Null(EntryDates.Store("12/31/26", culture));
        Assert.Null(EntryDates.Store(day.ToString(culture.DateTimeFormat.YearMonthPattern, culture), culture));
        Assert.Null(EntryDates.Store(day.ToString(culture.DateTimeFormat.MonthDayPattern, culture), culture));
        Assert.Null(EntryDates.Store("Dec 2026", culture));
        Assert.Null(EntryDates.Store("5 6 2026", culture));
    }

    public static TheoryData<string> Calendars => new("ar-SA", "th-TH", "fa-IR", "ja-JP:Japanese", "he-IL:Hebrew", "zh-TW:Taiwan");

    static CultureInfo WithCalendar(string spec)
    {
        var parts = spec.Split(':');
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(parts[0]).Clone();
        if (parts.Length > 1)
            culture.DateTimeFormat.Calendar = culture.OptionalCalendars.First(c => c.GetType().Name == parts[1] + "Calendar");
        return culture;
    }

    [Theory, MemberData(nameof(Calendars))]
    public void A_system_calendar_that_is_not_Gregorian_still_shows_and_stores_Gregorian_dates(string spec)
    {
        var culture = WithCalendar(spec);
        Assert.IsNotType<GregorianCalendar>(culture.DateTimeFormat.Calendar);
        foreach (var s in Stored.Append("1600-01-01").Append("0900-03-03"))
        {
            string shown = EntryDates.Show(s, culture);
            Assert.Contains(s[..4].TrimStart('0'), shown);
            Assert.Equal(s, EntryDates.Store(shown, culture));
        }
        Assert.Contains("2026", EntryDates.Example(culture));
    }

    // ---- the nits

    static (EntriesViewModel View, string File) PowderSheet()
    {
        var user = Fixed(TestHome.NewFolder("userdb"));
        user.Add("propellant", DbEntry.Blank("propellant").With("pname", "One").With("mname", "Maker"));
        string file = Path.Combine(TestHome.NewFolder("pics"), "pic.jpg");
        File.WriteAllBytes(file, [1, 2, 3]);
        var view = new EntriesViewModel { PickPicture = () => Task.FromResult<string?>(file) };
        view.Open(user, UnitSet.Metric, "propellant");
        return (view, file);
    }

    [Fact]
    public async Task While_a_picture_file_is_read_saving_and_the_other_picture_buttons_wait()   // nit 2
    {
        var (view, _) = PowderSheet();
        view.Name = "Renamed";
        Assert.True(view.CanSave);
        var started = new ManualResetEventSlim();
        var go = new ManualResetEventSlim();
        view.ReadPicture = path => { started.Set(); go.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken); return (new byte[] { 9, 9, 9 }, "pic.jpg", null); };
        var pending = view.SetPictureAsync(view.Pictures[0]);
        Assert.True(started.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.True(view.ReadingPicture);
        Assert.False(view.CanSave);
        Assert.All(view.Pictures, p => Assert.False(p.Idle));
        Assert.Equal(Loc.T("Entries.Pic.Reading"), view.Pictures[0].Caption);
        view.Save();                                   // refused: nothing written yet
        Assert.True(view.Dirty);
        await view.SetPictureAsync(view.Pictures[1]);   // a second read waits too
        Assert.False(view.Pictures[1].HasPicture);

        go.Set();
        await pending;
        Assert.False(view.ReadingPicture);
        Assert.True(view.CanSave);
        Assert.True(view.Pictures[0].HasPicture);
        Assert.All(view.Pictures, p => Assert.True(p.Idle));
    }

    [Fact]
    public async Task A_picture_whose_decoder_throws_is_said_and_the_sheet_carries_on()   // nit 7
    {
        var (view, file) = PowderSheet();
        view.ReadPicture = _ => throw new InvalidDataException("bad codec");
        await view.SetPictureAsync(view.Pictures[0]);
        Assert.Equal(Loc.F("Entries.Pic.Unreadable", Path.GetFileName(file)), view.PictureProblem);
        Assert.False(view.ReadingPicture);
        Assert.False(view.Pictures[0].HasPicture);
        Assert.NotEqual(Loc.T("Entries.Pic.Reading"), view.Pictures[0].Caption);
    }

    [Fact]
    public void The_library_chooser_starts_from_the_picture_as_edited_not_as_stored()   // nit 4
    {
        var stored = DbEntry.Blank("propellant").With("pname", "One").With(PropellantPhoto.UuidVar(PropellantPhoto.Picture), "lib-1");
        var edit = new UserEntryEdit("propellant", stored, clock: () => Noon);
        Assert.Equal("lib-1", edit.PictureUuid(PropellantPhoto.Picture));
        edit.SelectPicture(PropellantPhoto.Picture, "lib-2");
        Assert.Equal("lib-2", edit.PictureUuid(PropellantPhoto.Picture));
        edit.RemovePicture(PropellantPhoto.Picture);
        Assert.Equal("", edit.PictureUuid(PropellantPhoto.Picture));
        Assert.Equal("lib-1", edit.Entry.Get(PropellantPhoto.UuidVar(PropellantPhoto.Picture)));
    }

    [Fact]
    public void A_picture_opened_in_the_viewer_is_named_and_written_as_GMP_does()   // nit 3
    {
        Assert.Equal("Mine.jpg", EntryLink.PictureName("Mine.jpg", "Maker", "Powder", PropellantPhoto.Picture));
        Assert.Equal("Maker Powder S.jpg", EntryLink.PictureName("", "Maker", "Powder", PropellantPhoto.Picture));
        Assert.Equal("Maker Powder D.jpg", EntryLink.PictureName("", "Maker", "Powder", PropellantPhoto.Detail));
        Assert.Equal("Powder S.jpg", EntryLink.PictureName(" ", "", "Powder", PropellantPhoto.Picture));

        string old = EntryLink.TempRoot;
        string root = TestHome.NewFolder("viewer");
        try
        {
            EntryLink.TempRoot = root;
            var ended = Directory.CreateDirectory(Path.Combine(root, int.MaxValue.ToString(CultureInfo.InvariantCulture)));   // no such process
            File.WriteAllBytes(Path.Combine(ended.FullName, "left.jpg"), [1]);
            var stray = Directory.CreateDirectory(Path.Combine(root, "not-a-session"));

            using var bitmap = new SkiaSharp.SKBitmap(8, 8);
            using var png = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            string a = EntryLink.WriteTemp("Maker Powder S.jpg", png.ToArray());
            string b = EntryLink.WriteTemp("Maker Powder S.jpg", png.ToArray());
            Assert.Equal("Maker Powder S.jpg", Path.GetFileName(a));
            Assert.NotEqual(a, b);                                         // a second never overwrites one the viewer has open
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(a)[..2]);   // a PNG goes to the viewer as a JPEG
            Assert.StartsWith(Path.Combine(root, Environment.ProcessId.ToString(CultureInfo.InvariantCulture)), a);
            Assert.False(Directory.Exists(ended.FullName));                // a crashed session's folder is gone
            Assert.True(Directory.Exists(stray.FullName));                 // what is not a session is left alone
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(a)!));
            Assert.Equal("picture.jpg", Path.GetFileName(EntryLink.WriteTemp("../", [1, 2])));
        }
        finally { EntryLink.TempRoot = old; }
    }

    [Theory]
    [InlineData(800, 600, null)]
    [InlineData(1280, 1280, null)]
    [InlineData(2560, 1920, 1280)]
    [InlineData(1000, 4000, 320)]     // tall and narrow: by its height
    [InlineData(6000, 100, 1280)]
    public void A_picture_is_decoded_at_most_1280_either_way_and_never_scaled_up(int width, int height, int? decoded)   // nit 5
    {
        Assert.Equal(decoded, Ogive.Controls.BytesImage.DecodeWidth(width, height));
        if (decoded is { } w) Assert.True(Math.Round((double)height * w / width) <= Ogive.Controls.BytesImage.MaxSide);
    }

    [Fact]
    public void A_datasheet_beside_the_app_opens_when_the_cache_has_none()   // nit 6
    {
        var old = EntryLink.AppRoot;
        string root = TestHome.NewFolder("datasheet");
        try
        {
            EntryLink.AppRoot = () => root;
            string name = "ogive-test-" + Guid.NewGuid().ToString("N") + ".pdf";
            Assert.Null(EntryLink.Target(name, "CIP"));
            string path = Datasheet.CachePath(root, "CIP", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1]);
            Assert.Equal(path, EntryLink.Target(name, "CIP"));
        }
        finally { EntryLink.AppRoot = old; }
    }
}

/// <summary>Your entries after a language change (review nit 1): runs alone, as the language is one setting.</summary>
[Collection("Language")]
public class Review090EntriesLanguageTests
{
    [Fact]
    public void A_language_change_with_the_sheet_open_rebuilds_the_date_boxes_in_the_new_form()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"), () => new DateTime(2026, 12, 4));
        user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "Test").With("cipdate", "2026-06-05"));
        try
        {
            Loc.Use("en");
            var view = new EntriesViewModel();
            view.Open(user, UnitSet.Metric, "caliber");
            var date = view.Extras.Single(x => x.Extra.Column == "cipdate");
            Assert.Equal(EntryDates.Show("2026-06-05", Loc.Culture), date.Text);

            Loc.Use("de");
            view.Relocalize();
            var now = view.Extras.Single(x => x.Extra.Column == "cipdate");
            Assert.Equal("05.06.2026", now.Text);
            Assert.Contains("31.12.2026", now.Tip);
            Assert.False(view.Dirty);
            now.Text = now.Text;   // put back as shown: still 5 June
            Assert.False(view.Dirty);
        }
        finally { Loc.Use("en"); }
    }
}
