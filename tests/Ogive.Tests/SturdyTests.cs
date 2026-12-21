using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Bnp1List;
using Ogive.Features.Card;
using Ogive.Features.CardExtra;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The 0.8 review leftovers.</summary>
public class SturdyFolderTests
{
    static string GrtFolderWithEntries()
    {
        string grt = TestHome.NewFolder("grt-user");
        File.WriteAllText(Path.Combine(grt, "caliber.xml"), "<test>caliber, as Gordon's Reloading Tool wrote it\r\n</test>");
        File.WriteAllBytes(Path.Combine(grt, "propellant.xml"), [0xEF, 0xBB, 0xBF, (byte)'<', (byte)'p', (byte)'/', (byte)'>', 0x0D, 0x0A]);
        return grt;
    }

    static string GmpFolderWithEmptyUserData()
    {
        string dir = TestHome.NewFolder("gmp");
        File.WriteAllText(Path.Combine(dir, "GRTMultiPlatform.exe"), "");
        Directory.CreateDirectory(Path.Combine(dir, UserDb.PortableFolderName));
        return dir;
    }

    [Theory]
    [InlineData(UserFolderSource.Chosen)]
    [InlineData(UserFolderSource.BesideOgive)]
    [InlineData(UserFolderSource.PortableGmp)]
    [InlineData(UserFolderSource.Installed)]
    public void An_empty_user_folder_is_seeded_from_Gordons_Reloading_Tool_as_GMP_does(UserFolderSource source)
    {
        string grt = GrtFolderWithEntries(), user = TestHome.NewFolder("user");
        Assert.Equal(2, UserFolders.Seed(new(user, source), grt));
        foreach (string table in new[] { "caliber", "propellant" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(grt, table + ".xml")), File.ReadAllBytes(Path.Combine(user, table + ".xml")));
        Assert.False(File.Exists(Path.Combine(user, "projectile.xml")));
        // GMP's own rule, on the same folders, does nothing more: the folder now has its tables
        Assert.Equal(0, new UserDb(user).SeedFrom(grt));
        Assert.Equal(0, UserFolders.Seed(new(user, source), grt));
    }

    [Fact]
    public void An_old_GMP_folder_is_renamed_before_the_installed_folder_is_seeded_and_never_otherwise()
    {
        string home = TestHome.NewFolder("appdata"), old = Path.Combine(home, "GRTNextGen"), now = Path.Combine(home, "GRTMultiPlatform");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "caliber.xml"), "<mine/>");
        foreach (var source in new[] { UserFolderSource.Explicit, UserFolderSource.Chosen, UserFolderSource.BesideOgive, UserFolderSource.PortableGmp })
            Assert.False(UserFolders.MoveOld(new(now, source), old, now));
        Assert.False(Directory.Exists(now));

        Assert.True(UserFolders.MoveOld(new(now, UserFolderSource.Installed), old, now));
        Assert.Equal("<mine/>", File.ReadAllText(Path.Combine(now, "caliber.xml")));   // the user's own entries came along
        Assert.False(Directory.Exists(old));
        Assert.Equal(0, UserFolders.Seed(new(now, UserFolderSource.Installed), GrtFolderWithEntries()));   // and nothing is seeded over them

        Directory.CreateDirectory(old);   // a GRTMultiPlatform already there is never touched, as GMP does it
        Assert.False(UserFolders.MoveOld(new(now, UserFolderSource.Installed), old, now));
        Assert.True(Directory.Exists(old));
    }

    [Fact]
    public void A_folder_named_outright_or_already_holding_a_table_is_never_seeded()
    {
        string grt = GrtFolderWithEntries();
        string named = TestHome.NewFolder("named");
        Assert.Equal(0, UserFolders.Seed(new(named, UserFolderSource.Explicit), grt));   // GMP: no seeding with --userdb
        Assert.Empty(Directory.GetFiles(named));

        string started = TestHome.NewFolder("started");
        new UserDb(started).Add("projectile", DbEntry.Blank("projectile").With("pname", "Ogive seed test"));
        Assert.Equal(0, UserFolders.Seed(new(started, UserFolderSource.Installed), grt));
        Assert.False(File.Exists(Path.Combine(started, "caliber.xml")));
        Assert.Equal(0, UserFolders.Seed(new(TestHome.NewFolder("nothing"), UserFolderSource.Installed), TestHome.NewFolder("grt-empty")));
    }

    [Fact]
    public void Choosing_a_GMP_whose_UserData_is_empty_seeds_it_before_Ogive_could_write_there()
    {
        using var shell = TestHome.Shell();
        shell.GrtUserFolder = GrtFolderWithEntries();
        string gmp = GmpFolderWithEmptyUserData();
        Assert.True(shell.UseDatabase(gmp));
        string data = Path.Combine(gmp, UserDb.PortableFolderName);
        Assert.Equal(data, shell.User.Folder);
        Assert.Equal(File.ReadAllBytes(Path.Combine(shell.GrtUserFolder, "caliber.xml")), File.ReadAllBytes(Path.Combine(data, "caliber.xml")));
    }

    [Fact]
    public void While_OGIVE_USERDB_names_the_folder_Choose_database_says_so_and_changes_nothing()
    {
        // TestHome sets OGIVE_USERDB for the whole test run, as a user starting Ogive with it would
        string named = Environment.GetEnvironmentVariable("OGIVE_USERDB")!;
        var model = new EngineModel(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        TestHome.Scope();
        using var shell = new ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), null, model);
        Assert.Equal(named, shell.User.Folder);
        string gmp = GmpFolderWithEmptyUserData();
        shell.GrtUserFolder = GrtFolderWithEntries();

        Assert.False(shell.UseDatabase(gmp));
        Assert.Contains(named, shell.Toast);
        Assert.Equal(named, shell.User.Folder);
        Assert.Equal("", shell.Prefs.ChosenDatabase);   // nothing remembered for the next start either
        Assert.Empty(Directory.GetFiles(Path.Combine(gmp, UserDb.PortableFolderName)));
    }
}

public class SturdyBnp1ListTests
{
    static DbItem Powder(string maker, string name, long id = 0) => new(id, maker, name, "", "");

    [Fact]
    public void The_list_shows_a_powder_once_when_GMPs_store_files_two_names_under_one_key()
    {
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        var entry = new Bnp1Entry(Bnp1Base.Single, 1.3, "user", null, new DateTime(2026, 12, 4));
        // the Kelvin sign lowers to "k" (GMP's key) but is not "K" under OrdinalIgnoreCase (the old dedupe)
        var user = Powder("Kelvin Powder Co ", " Ogive Key Test");
        var library = Powder("kelvin powder co", "OGIVE KEY TEST", 7);
        store.Set(new PowderName(library.Maker, library.Name), entry);
        // parity with GMP's internal KeyOf: both names read the one entry GMP saved
        var line = Assert.Single(store.Lines(new PowderName(user.Maker, user.Name)));   // GMP gives the line its Id
        Assert.Equal(entry, line with { Id = null, Name = entry.Name });
        Assert.Equal(line, store.Get(new PowderName(user.Maker, user.Name)));
        Assert.Equal(Bnp1Powders.KeyOf(new PowderName(user.Maker, user.Name)), Bnp1Powders.KeyOf(new PowderName(library.Maker, library.Name)));
        Assert.NotEqual(Bnp1Powders.KeyOf(new PowderName("Kelvin Powder Co", "Ogive Key Test 2")), Bnp1Powders.KeyOf(new PowderName(library.Maker, library.Name)));

        // The key equals the one GMP's own list rows show (Bnp1ListRow.Key, GMP's internal KeyOf)
        foreach (var name in new[] { new PowderName(user.Maker, user.Name), new PowderName(library.Maker, library.Name) })
            Assert.Equal(new Grt.Core.Bnp1ListRow(name, null, null, Bnp1Base.Single).Key, Bnp1Powders.KeyOf(name));

        var powder = new PowderName(library.Maker, library.Name);
        var source = new Bnp1ListSource([(powder, 0.0)], [(powder, 0.0)], Bnp1Powders.ItemsOf([user], [library]));
        var listed = Assert.Single(Bnp1Powders.Rows(source, store, null));
        Assert.Same(user, listed.Item);   // the user's own, first
    }

    static (Bnp1ListViewModel Vm, LoadSession Session) Sheet()
    {
        return (new Bnp1ListViewModel { Post = a => a() }, new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false));
    }

    static readonly Bnp1Entry Entry = new(Bnp1Base.Single, 1.1, "user", null, new DateTime(2026, 12, 4));

    static Bnp1ListPowder Listed(string maker, string name) => new(new Grt.Core.Bnp1ListRow(new PowderName(maker, name), Entry, null, Bnp1Base.Single), Powder(maker, name));

    [Fact]
    public async Task The_list_is_built_off_the_UI_thread_and_a_late_list_never_fills_a_closed_or_reopened_sheet()
    {
        var (vm, s) = Sheet();
        using var _ = s;
        var gate = new ManualResetEventSlim();
        // off the UI thread = not inside the Open call (a pool thread the test later gives back may run it)
        int caller = Environment.CurrentManagedThreadId;
        bool opening = true, insideOpen = false;
        vm.Open(s, () => { insideOpen = Volatile.Read(ref opening) && Environment.CurrentManagedThreadId == caller; gate.Wait(); return [Listed("A", "Late one")]; }, () => { });
        Volatile.Write(ref opening, false);
        Assert.True(vm.IsOpen);
        Assert.True(vm.Busy);
        Assert.Empty(vm.Rows);
        var late = vm.Listing;

        vm.Close();                                                             // closed before the list came back
        vm.Open(s, () => [Listed("B", "Second one")], () => { });   // and opened again
        await vm.Listing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.Equal("Second one", Assert.Single(vm.Rows).Powder.Name);

        gate.Set();
        await late.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.False(insideOpen);
        Assert.True(vm.IsOpen);
        Assert.False(vm.Busy);
        Assert.Equal("Second one", Assert.Single(vm.Rows).Powder.Name);   // the late list was dropped

        vm.Close();
        gate.Reset();
        vm.Open(s, () => { gate.Wait(); return [Listed("C", "After close")]; }, () => { });
        var closed = vm.Listing;
        vm.Close();
        gate.Set();
        await closed.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.False(vm.IsOpen);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task An_empty_list_closes_the_sheet_and_says_why()
    {
        var (vm, s) = Sheet();
        using var _ = s;
        bool said = false;
        vm.Open(s, () => [], () => said = true);
        await vm.Listing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.True(said);
        Assert.False(vm.IsOpen);
    }
}

/// <summary>The system's reduce-motion answer arrives late; it sets the app-wide tween switch, so run alone.</summary>
[Collection("Language")]
public class SturdyMotionTests
{
    [Fact]
    public void The_systems_motion_answer_is_followed_until_the_user_chooses_and_is_never_saved()
    {
        var prefs = new Prefs();
        using var shell = new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.SystemMotion(false);
        Assert.False(shell.ReduceMotion);
        Assert.Null(prefs.ReduceMotion);
        shell.SystemMotion(true);
        Assert.True(shell.ReduceMotion);
        Assert.False(Ogive.Design.Tokens.Motion);
        Assert.Null(prefs.ReduceMotion);

        shell.ToggleReduceMotion();   // the user's own choice from now on
        Assert.False(prefs.ReduceMotion);
        shell.SystemMotion(true);
        Assert.False(shell.ReduceMotion);
        Assert.True(Ogive.Design.Tokens.Motion);
    }

    [Fact]
    public async Task The_system_is_asked_once_off_the_calling_thread()
    {
        bool reduced = await OsMotion.ReadAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(reduced, OsMotion.Known);
        Assert.Equal(reduced, OsMotion.Reduced);
    }
}

/// <summary>(sturdy), card: the sheet's preview pages through every page of the PDF, and a large shot
/// group photo goes into the PDF at about 300 dpi of its printed size, so the PDF is smaller than the photo.</summary>
public class SturdyCardTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    /// <summary>A photo of noise (it does not compress), <paramref name="w"/> x <paramref name="h"/> px, as JPEG.</summary>
    static string NoisyPhoto(int w, int h)
    {
        var rng = new Random(10);
        using var bmp = new SkiaSharp.SKBitmap(w, h, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque);
        var px = new byte[w * h * 4];
        rng.NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        System.Runtime.InteropServices.Marshal.Copy(px, 0, bmp.GetPixels(), px.Length);
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        string path = Path.Combine(TestHome.NewFolder("photo"), "target.jpg");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    static async Task<Ogive.Features.Card.LoadCardModel> CardWithPhoto(ShellViewModel shell, string photo)
    {
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        vm.NewSheetCommand.Execute(null);
        vm.PickPhoto = () => Task.FromResult<string?>(photo);
        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.55, 0.52, remove: false);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Sheet!.Picture);
        Assert.True(ShotGroups.SetShowInReport(session.Doc, ShotGroups.Sheets(session.Doc)[0].Id, true));
        vm.Close();
        shell.Canvas.Show(session.RunNow());
        return shell.LoadCard(false, true)!;
    }

    /// <summary>The pixel width of each picture in the PDF.</summary>
    static List<int> ImageWidths(byte[] pdf)
    {
        string raw = System.Text.Encoding.Latin1.GetString(pdf);
        var widths = new List<int>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(raw, @"<<(?:(?!>>).)*?/Subtype\s*/Image(?:(?!>>).)*>>", System.Text.RegularExpressions.RegexOptions.Singleline))
            widths.Add(int.Parse(System.Text.RegularExpressions.Regex.Match(m.Value, @"/Width\s+(\d+)").Groups[1].Value));
        return widths;
    }

    [Theory]
    [InlineData(Ogive.Features.Card.CardPaper.A4)]
    [InlineData(Ogive.Features.Card.CardPaper.Letter)]
    public async Task A_large_photo_goes_into_the_PDF_at_about_300_dpi_so_the_PDF_is_smaller_than_the_photo(Ogive.Features.Card.CardPaper paper)
    {
        string photo = NoisyPhoto(3600, 2400);
        long photoBytes = new FileInfo(photo).Length;
        using var shell = TestHome.Shell();
        var card = await CardWithPhoto(shell, photo);
        byte[] pdf = Ogive.Features.Card.CardPdf.ToBytes(card, paper);
        Assert.True(pdf.Length < photoBytes, $"PDF {pdf.Length} bytes, photo {photoBytes}");
        // the target is 128 units square on a page scaled to fit (never larger): at most 128 pt, 1.78 in, so
        // 300 dpi of it is at most 534 px, against the photo's 3600
        int width = Assert.Single(ImageWidths(pdf));
        Assert.InRange(width, 450, (int)Math.Ceiling(128 * CardPdf.PrintDpi / 72));
    }

    [Fact]
    public async Task A_photo_no_larger_than_its_print_size_goes_in_as_its_own_bytes()
    {
        string photo = NoisyPhoto(600, 400);
        using var shell = TestHome.Shell();
        var card = await CardWithPhoto(shell, photo);
        byte[] pdf = Ogive.Features.Card.CardPdf.ToBytes(card, Ogive.Features.Card.CardPaper.A4);
        Assert.Equal(600, Assert.Single(ImageWidths(pdf)));
        byte[] own = File.ReadAllBytes(photo);
        Assert.True(pdf.AsSpan().IndexOf(own) >= 0);   // embedded as it is, not encoded again
    }

    [Fact]
    public void Making_a_photo_smaller_keeps_its_shape_and_a_broken_photo_is_none()
    {
        byte[] data = File.ReadAllBytes(NoisyPhoto(2000, 1000));
        using (var small = Ogive.Features.Card.CardPdf.PrintImagesMake(data, 500, out bool own)!)
        {
            Assert.False(own);
            Assert.Equal((500, 250), (small.Width, small.Height));
        }
        using (var same = Ogive.Features.Card.CardPdf.PrintImagesMake(data, 1900, out bool own)!)
        {
            Assert.True(own);
            Assert.Equal(2000, same.Width);
        }
        Assert.Null(Ogive.Features.Card.CardPdf.PrintImagesMake([1, 2, 3, 4], 500, out _));
    }

    /// <summary>A load whose measurements, all ticked, run to a second page.</summary>
    static ShellViewModel TwoPageLoad(out IReadOnlyList<CardChargeChoice> charges)
    {
        var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var tab = MeasurementEdit.NewTab();
        for (int c = 0; c < 10; c++)
        {
            tab = MeasurementEdit.AddCharge(tab, 0.0026 + c * 1e-5);
            for (int k = 0; k < 2; k++) { tab = MeasurementEdit.AddShot(tab, c); tab = MeasurementEdit.SetShotVelocity(tab, c, k, 800 + c + k); }
        }
        Measurements.SetShowInReport(session.Doc, session.Doc.AddAppendixTab(tab), true);
        shell.Canvas.Show(session.RunNow());
        charges = CardExtras.ChargeChoices(session.Doc, shell.Units);
        return shell;
    }

    static (int W, int H) PngSize(byte[] png)
    {
        using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(png));
        return (codec.Info.Width, codec.Info.Height);
    }

    [Fact]
    public async Task The_preview_pages_through_every_page_of_the_PDF()
    {
        using var shell = TwoPageLoad(out var charges);
        var vm = new Ogive.Features.CardExtra.CardExtraViewModel { Post = a => a() };
        vm.Open(charges, [], Ogive.Features.Card.CardPaper.A4, (_, _, _, _, _) => { }, (m, g, pick, _) => shell.LoadCard(m, g, pick));
        async Task Shown() => await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await Shown();
        Assert.True(vm.HasPreview);
        Assert.Equal(1, vm.PageCount);   // the default ticks: one page
        Assert.False(vm.CanPage);
        Assert.Equal((Ogive.Features.CardExtra.CardExtraViewModel.PreviewPixels, 566), PngSize(vm.PagePicture!));

        foreach (var row in vm.Charges) row.IsOn = true;   // every charge: the rest runs to a second page
        await Shown();
        var all = shell.LoadCard(true, false, new(new HashSet<string>(charges.Select(c => c.Key))))!;
        Assert.Equal(1 + Ogive.Features.Card.CardPdf.MorePages(all).Count, vm.PageCount);
        Assert.Equal(2, vm.PageCount);
        Assert.Equal(Loc.F("Sturdy.PageOf", 1, 2), vm.PageText);
        Assert.False(vm.PreviousPageCommand.CanExecute(null) && vm.CanGoBack);
        var first = vm.PagePicture!;

        vm.NextPageCommand.Execute(null);
        await Shown();
        Assert.Equal(1, vm.Page);
        Assert.Equal(Loc.F("Sturdy.PageOf", 2, 2), vm.PageText);
        Assert.False(vm.CanGoOn);
        Assert.NotEqual(first, vm.PagePicture);
        vm.NextPageCommand.Execute(null);   // no page after the last
        Assert.Equal(1, vm.Page);

        vm.UseLetterCommand.Execute(null);   // the paper changes the page's shape
        await Shown();
        Assert.Equal((Ogive.Features.CardExtra.CardExtraViewModel.PreviewPixels, 518), PngSize(vm.PagePicture!));
        Assert.Equal(1, vm.Page);

        foreach (var row in vm.Charges) row.IsOn = row.Default;   // back to one page: the preview follows
        await Shown();
        Assert.Equal(1, vm.PageCount);
        Assert.Equal(0, vm.Page);
        vm.Close();
        Assert.Null(vm.PagePicture);
    }

    [Fact]
    public async Task A_preview_page_that_comes_back_after_the_sheet_closed_or_reopened_is_dropped()
    {
        using var shell = TwoPageLoad(out var charges);
        var posted = new List<Action>();
        var vm = new Ogive.Features.CardExtra.CardExtraViewModel { Post = a => { lock (posted) posted.Add(a); } };
        Ogive.Features.Card.LoadCardModel? Make(bool m, bool g, CardPick pick, Ogive.Features.Card.CardPaper _) => shell.LoadCard(m, g, pick);
        vm.Open(charges, [], Ogive.Features.Card.CardPaper.A4, (_, _, _, _, _) => { }, Make);
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        vm.Close();
        Action late;
        lock (posted) late = Assert.Single(posted);
        late();
        Assert.Null(vm.PagePicture);   // closed

        vm.Open(charges, [], Ogive.Features.Card.CardPaper.A4, (_, _, _, _, _) => { }, Make);
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        vm.Close();
        vm.Open(charges, [], Ogive.Features.Card.CardPaper.Letter, (_, _, _, _, _) => { }, Make);
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Action stale, fresh;
        lock (posted) { Assert.Equal(3, posted.Count); (stale, fresh) = (posted[1], posted[2]); }
        stale();
        Assert.Null(vm.PagePicture);   // the A4 page from before the sheet was opened again
        fresh();
        Assert.Equal(518, PngSize(vm.PagePicture!).H);
        vm.Close();
    }

    // ---- Card preview photos and orientation ----

    static Ogive.Features.Card.LoadCardModel WithPhotoBytes(Ogive.Features.Card.LoadCardModel card, byte[] data) =>
        card with { ShotGroup = card.ShotGroup! with { Picture = card.ShotGroup.Picture with { Data = data } } };

    static Ogive.Features.CardExtra.CardExtraViewModel SheetFor(Ogive.Features.Card.LoadCardModel card, Action<Action>? post = null)
    {
        var vm = new Ogive.Features.CardExtra.CardExtraViewModel { Post = post ?? (a => a()) };
        vm.Open([], [new CardGroupChoice("g", "Group", true)], Ogive.Features.Card.CardPaper.A4, (_, _, _, _, _) => { }, (_, _, _, _) => card);
        return vm;
    }

    [Fact]
    public async Task An_open_sheet_decodes_its_photo_once_however_often_the_preview_is_drawn()
    {
        using var shell = TestHome.Shell();
        var card = await CardWithPhoto(shell, NoisyPhoto(3600, 2400));
        var vm = SheetFor(card);
        async Task Shown() => await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await Shown();
        var photos = vm.Photos!;
        Assert.Equal(1, photos.Decodes);
        for (int i = 0; i < 4; i++)
        {
            vm.UseLetterCommand.Execute(null);
            await Shown();
            vm.UseA4Command.Execute(null);
            await Shown();
        }
        // the card is made again for every preview, its photo a copy: found by its contents
        var again = WithPhotoBytes(card, card.ShotGroup!.Picture.Data.ToArray());
        Ogive.Features.Card.CardPdf.PagePng(again, Ogive.Features.Card.CardPaper.A4, 0, 400, photos, TestContext.Current.CancellationToken);
        Assert.Equal(1, photos.Decodes);
        Assert.Equal(0, photos.NotLoaded);
        Assert.NotNull(vm.PagePicture);
        vm.Close();
        Assert.Null(vm.Photos);
    }

    [Fact]
    public async Task Previews_asked_for_in_a_row_end_on_the_last_one_and_a_cancelled_page_decodes_nothing()
    {
        using var shell = TestHome.Shell();
        var card = await CardWithPhoto(shell, NoisyPhoto(2400, 1600));
        using (var photos = new Ogive.Features.Card.CardPdf.PrintImages(1))
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => { Ogive.Features.Card.CardPdf.PagePng(card, Ogive.Features.Card.CardPaper.A4, 0, 400, photos, cancelled.Token); });
            Assert.Equal(0, photos.Decodes);
        }
        var posted = new List<Action>();
        var vm = SheetFor(card, a => { lock (posted) posted.Add(a); });
        for (int i = 0; i < 9; i++) vm.IsLetter = !vm.IsLetter;   // ends on Letter
        await vm.Previewing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Action[] all;
        lock (posted) all = [.. posted];
        Assert.InRange(all.Length, 1, 10);
        foreach (var a in all) a();
        Assert.Equal(518, PngSize(vm.PagePicture!).H);   // the last page asked for is the one shown
        Assert.Equal(1, vm.Photos!.Decodes);
        vm.Close();
    }

    [Fact]
    public async Task A_photo_that_cannot_be_decoded_says_so_in_the_preview_and_in_the_PDF()
    {
        using var shell = TestHome.Shell();
        var good = await CardWithPhoto(shell, NoisyPhoto(600, 400));
        var broken = WithPhotoBytes(good, [0xFF, 0xD8, 0xFF, 1, 2, 3, 4]);
        var none = WithPhotoBytes(good, []);
        using var photos = new Ogive.Features.Card.CardPdf.PrintImages(1);
        byte[] said = Ogive.Features.Card.CardPdf.PagePng(broken, Ogive.Features.Card.CardPaper.A4, 0, 400, photos, TestContext.Current.CancellationToken);
        Assert.Equal(1, photos.NotLoaded);
        using var blank = new Ogive.Features.Card.CardPdf.PrintImages(1);
        byte[] plain = Ogive.Features.Card.CardPdf.PagePng(none, Ogive.Features.Card.CardPaper.A4, 0, 400, blank, TestContext.Current.CancellationToken);
        Assert.Equal(0, blank.NotLoaded);
        Assert.NotEqual(plain, said);   // the note is drawn in the box, not a plain blank
        Assert.NotEqual(Ogive.Features.Card.CardPdf.ToBytes(none, Ogive.Features.Card.CardPaper.A4).Length,
                        Ogive.Features.Card.CardPdf.ToBytes(broken, Ogive.Features.Card.CardPaper.A4).Length);
        Assert.Empty(ImageWidths(Ogive.Features.Card.CardPdf.ToBytes(broken, Ogive.Features.Card.CardPaper.A4)));
        Assert.All(Loc.Languages, l => Assert.False(string.IsNullOrWhiteSpace(Loc.Texts(l.Code)["Card.PhotoNotLoaded"])));
    }

    [Fact]
    public void A_large_PNG_is_made_small_row_by_row_and_keeps_its_picture()
    {
        int w = 3000, h = 2000;
        using var bmp = new SkiaSharp.SKBitmap(w, h, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque);
        using (var canvas = new SkiaSharp.SKCanvas(bmp))
        {
            canvas.Clear(new SkiaSharp.SKColor(200, 30, 30));
            using var blue = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(20, 40, 210) };
            canvas.DrawRect(w / 2, 0, w / 2, h, blue);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        byte[] png = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray();
        using var small = Ogive.Features.Card.CardPdf.PrintImagesMake(png, 300, out bool own)!;
        Assert.False(own);
        Assert.Equal((300, 200), (small.Width, small.Height));
        using var pixels = SkiaSharp.SKBitmap.FromImage(small);
        var left = pixels.GetPixel(40, 100);
        var right = pixels.GetPixel(260, 100);
        Assert.InRange(left.Red, 185, 215);
        Assert.InRange(left.Blue, 15, 45);
        Assert.InRange(right.Blue, 195, 225);
        Assert.InRange(right.Red, 5, 35);
    }

    /// <summary>A JPEG with an EXIF orientation of 6 (turn right): stored 200 wide and 100 high.</summary>
    static byte[] TurnedJpeg()
    {
        using var bmp = new SkiaSharp.SKBitmap(200, 100, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque);
        using (var canvas = new SkiaSharp.SKCanvas(bmp)) canvas.Clear(new SkiaSharp.SKColor(90, 120, 150));
        using var image = SkiaSharp.SKImage.FromBitmap(bmp);
        byte[] jpeg = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90).ToArray();
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01, 0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        byte[] turned = [.. jpeg.AsSpan(0, 2), .. exif, .. jpeg.AsSpan(2)];
        using var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKMemoryStream(turned));
        Assert.Equal(SkiaSharp.SKEncodedOrigin.RightTop, codec.EncodedOrigin);
        return turned;
    }

    [Theory]
    [InlineData(400)]   // no larger than its box: once kept as it was, and turned by the EXIF tag
    [InlineData(50)]    // made smaller: never turned
    public void A_photo_is_drawn_as_stored_at_every_size_its_EXIF_orientation_not_applied(int want)
    {
        using var made = Ogive.Features.Card.CardPdf.PrintImagesMake(TurnedJpeg(), want, out bool own)!;
        Assert.False(own);
        Assert.True(made.Width > made.Height, $"{made.Width} x {made.Height}");
        Assert.Equal(want >= 200 ? 200 : want, made.Width);
    }
}


/// <summary>The 0.9 clean-up of Show in browser's temp folders, confirmed on its own.</summary>
public class SturdyBrowserTempTests
{
    [Fact]
    public void Show_in_browser_folders_older_than_a_day_go_at_the_next_Show_and_newer_ones_stay()
    {
        string temp = Path.GetTempPath();
        var old = Directory.CreateTempSubdirectory("Ogive-browser-");
        File.WriteAllText(Path.Combine(old.FullName, "Old list.html"), "<p>old</p>");
        Directory.CreateDirectory(Path.Combine(old.FullName, "inner"));
        Directory.SetLastWriteTimeUtc(old.FullName, DateTime.UtcNow.AddDays(-1).AddMinutes(-5));
        var young = Directory.CreateTempSubdirectory("Ogive-browser-");
        File.WriteAllText(Path.Combine(young.FullName, "Open list.html"), "<p>still open</p>");
        Directory.SetLastWriteTimeUtc(young.FullName, DateTime.UtcNow.AddHours(-23));
        // not a browser folder: another name, and a file with the prefix
        var other = Directory.CreateTempSubdirectory("Ogive-other-");
        Directory.SetLastWriteTimeUtc(other.FullName, DateTime.UtcNow.AddDays(-5));
        string file = Path.Combine(temp, "Ogive-browser-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(file, "");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-5));
        string? made = null;
        try
        {
            made = Ogive.Features.Synth.SynthViewModel.BrowserPath("List.html");
            Assert.False(Directory.Exists(old.FullName));
            Assert.True(File.Exists(Path.Combine(young.FullName, "Open list.html")));
            Assert.True(Directory.Exists(other.FullName));
            Assert.True(File.Exists(file));
            Assert.False(File.Exists(made));   // a path to write to, in a new folder of its own
            Assert.True(Directory.Exists(Path.GetDirectoryName(made)));
            Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(made)!));
        }
        finally
        {
            foreach (var d in new[] { young.FullName, other.FullName, made is null ? null : Path.GetDirectoryName(made) })
                if (d != null && Directory.Exists(d)) Directory.Delete(d, true);
            File.Delete(file);
        }
    }
}

/// <summary>Powder Calibration's Undo has a key on its sheet, where the window's are shut.</summary>
public class SturdyCalibKeyTests
{
    [Fact]
    public void Without_the_systems_own_Undo_keys_the_sheets_is_the_command_key_with_Z_alone()
    {
        foreach (bool mac in new[] { false, true })
        {
            var cmd = mac ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
            var other = mac ? Avalonia.Input.KeyModifiers.Control : Avalonia.Input.KeyModifiers.Meta;
            Assert.True(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Z, cmd, mac));
            Assert.False(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Z, cmd | Avalonia.Input.KeyModifiers.Shift, mac));   // Redo elsewhere
            Assert.False(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Z, cmd | Avalonia.Input.KeyModifiers.Alt, mac));
            Assert.False(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Z, other, mac));
            Assert.False(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Z, Avalonia.Input.KeyModifiers.None, mac));
            Assert.False(Ogive.Features.Calib.CalibView.UndoKey(Avalonia.Input.Key.Y, cmd, mac));
        }
        // the keyboard sheet says what the key does there
        Assert.Contains(Shortcuts.Groups(false).SelectMany(g => g.Lines), l => l.Keys.SequenceEqual(["Ctrl", "Z"]) && l.Text == Loc.T("Sturdy.UndoKeys"));
    }
}
