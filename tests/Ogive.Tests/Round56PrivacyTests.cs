using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;
using Ogive.Features.Privacy;
using Ogive.Features.YourData;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>Photos lose their GPS position and camera details on the way in and on every way out
/// (their orientation stays), a bundle made for sharing leaves out serial numbers, names, notes and places unless ticked,
/// bundles and backups can be locked with a password (AES-GCM, a key from PBKDF2-SHA256; plain files keep working), and
/// the privacy page lists everything Ogive keeps, every way a file comes in and every way one goes out.</summary>
public class Round56PrivacyTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "packaging", "console_exe.py"))) return d.FullName;
        throw new DirectoryNotFoundException("packaging/console_exe.py");
    }

    static string Src(params string[] parts) => Path.Combine([Root(), "src", "Ogive", .. parts]);

    // ── photos made here ─────────────────────────────────────────────────────────────────────────────────────────

    static SKBitmap Picture(int w = 40, int h = 24)
    {
        var bmp = new SKBitmap(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor((byte)(x * 6), (byte)(y * 10), (byte)((x + y) * 3)));
        return bmp;
    }

    static byte[] Encode(SKEncodedImageFormat format)
    {
        using var bmp = Picture();
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>A big-endian TIFF block like a camera writes: make, model, orientation, date and a GPS block with a latitude.</summary>
    static byte[] CameraTiff(int orientation)
    {
        byte[] make = Encoding.ASCII.GetBytes("TestCam\0"), model = Encoding.ASCII.GetBytes("Model X1\0"),
            date = Encoding.ASCII.GetBytes("2026:01:02 03:04:05\0");
        const int ifd0 = 8, entries0 = 5, entriesGps = 2;
        int data = ifd0 + 2 + entries0 * 12 + 4;
        int makeAt = data, modelAt = makeAt + make.Length, dateAt = modelAt + model.Length + (model.Length & 1), gpsAt = dateAt + date.Length;
        int latAt = gpsAt + 2 + entriesGps * 12 + 4, end = latAt + 24;
        var t = new byte[end];
        "MM"u8.CopyTo(t);
        BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(4), ifd0);
        int at = ifd0;
        void U16(int v) { BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(at), (ushort)v); at += 2; }
        void U32(int v) { BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(at), (uint)v); at += 4; }
        void Entry(int tag, int type, int count, int value, bool shortValue = false)
        {
            U16(tag); U16(type); U32(count);
            if (shortValue) { U16(value); U16(0); } else U32(value);
        }
        U16(entries0);
        Entry(0x010F, 2, make.Length, makeAt);
        Entry(0x0110, 2, model.Length, modelAt);
        Entry(0x0112, 3, 1, orientation, shortValue: true);
        Entry(0x0132, 2, date.Length, dateAt);
        Entry(0x8825, 4, 1, gpsAt);
        U32(0);
        make.CopyTo(t, makeAt);
        model.CopyTo(t, modelAt);
        date.CopyTo(t, dateAt);
        at = gpsAt;
        U16(entriesGps);
        U16(0x0001); U16(2); U32(2); t[at] = (byte)'N'; at += 4;   // GPSLatitudeRef "N"
        Entry(0x0002, 5, 3, latAt);   // GPSLatitude, three rationals
        U32(0);
        at = latAt;
        foreach (var (n, d) in new[] { (51, 1), (30, 1), (1234, 100) }) { U32(n); U32(d); }
        return t;
    }

    static byte[] Segment(byte marker, byte[] body) =>
        [0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2), .. body];

    /// <summary>A JPEG with a camera's EXIF block (GPS, make, model, date), an XMP block and a comment, after its JFIF block.</summary>
    internal static byte[] CameraJpeg(int orientation)
    {
        var plain = Encode(SKEncodedImageFormat.Jpeg);
        int after = 2;
        if (plain[2] == 0xFF && plain[3] == 0xE0) after = 4 + (plain[4] << 8 | plain[5]);
        byte[] exif = Segment(0xE1, [.. "Exif\0\0"u8, .. CameraTiff(orientation)]);
        byte[] xmp = Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. "<x:xmpmeta><GPSLatitude>51,30N</GPSLatitude></x:xmpmeta>"u8]);
        byte[] comment = Segment(0xFE, [.. "Shot at Bob's farm"u8]);
        return [.. plain[..after], .. exif, .. xmp, .. comment, .. plain[after..]];
    }

    static bool Holds(byte[] data, string text) => data.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    static SKColor[] Pixels(byte[] data)
    {
        using var bmp = SKBitmap.Decode(data);
        Assert.NotNull(bmp);
        return bmp.Pixels;
    }

    static readonly string[] Details = ["TestCam", "Model X1", "2026:01:02", "GPSLatitude", "xap/1.0", "Bob's farm"];

    [Fact]
    public void A_camera_JPEG_loses_its_GPS_and_camera_details_and_keeps_its_orientation_and_pixels()
    {
        var photo = CameraJpeg(6);
        Assert.Equal(6, PhotoPrivacy.Orientation(photo));
        Assert.True(PhotoPrivacy.HasDetails(photo));
        var clean = PhotoPrivacy.Strip(photo);
        foreach (var d in Details) Assert.False(Holds(clean, d), d);
        Assert.Equal(6, PhotoPrivacy.Orientation(clean));
        Assert.Equal(Pixels(photo), Pixels(clean));
        Assert.True(clean.Length < photo.Length);
        Assert.Same(clean, PhotoPrivacy.Strip(clean));   // a second pass changes nothing
        Assert.False(PhotoPrivacy.HasDetails(clean));
    }

    [Fact]
    public void An_upright_photo_keeps_no_EXIF_block_at_all_and_a_clean_one_keeps_its_bytes()
    {
        var clean = PhotoPrivacy.Strip(CameraJpeg(1));
        Assert.False(Holds(clean, "Exif"));
        Assert.Equal(1, PhotoPrivacy.Orientation(clean));
        var plain = Encode(SKEncodedImageFormat.Jpeg);
        Assert.Same(plain, PhotoPrivacy.Strip(plain));
        var png = Encode(SKEncodedImageFormat.Png);
        Assert.Same(png, PhotoPrivacy.Strip(png));
    }

    static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in bytes)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFF;
    }

    static byte[] Chunk(string type, byte[] body)
    {
        var c = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(c, (uint)body.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(c, 4);
        body.CopyTo(c, 8);
        BinaryPrimitives.WriteUInt32BigEndian(c.AsSpan(8 + body.Length), Crc(c.AsSpan(4, 4 + body.Length)));
        return c;
    }

    [Fact]
    public void A_PNG_loses_its_EXIF_and_text_chunks_and_keeps_its_orientation_and_pixels()
    {
        var plain = Encode(SKEncodedImageFormat.Png);
        int ihdrEnd = 8 + 12 + 13;
        byte[] photo = [.. plain[..ihdrEnd], .. Chunk("eXIf", CameraTiff(3)), .. Chunk("tEXt", [.. "Location\0Bob's farm"u8]),
            .. Chunk("tIME", [0x07, 0xEA, 1, 2, 3, 4, 5]), .. plain[ihdrEnd..]];
        Assert.Equal(3, PhotoPrivacy.Orientation(photo));
        var clean = PhotoPrivacy.Strip(photo);
        foreach (var d in Details) Assert.False(Holds(clean, d), d);
        Assert.False(Holds(clean, "tEXt"));
        Assert.False(Holds(clean, "tIME"));
        Assert.Equal(3, PhotoPrivacy.Orientation(clean));
        Assert.Equal(Pixels(photo), Pixels(clean));
        Assert.Same(clean, PhotoPrivacy.Strip(clean));
    }

    [Fact]
    public void A_photo_taken_in_for_a_shot_group_or_a_database_entry_is_stripped_on_the_way_in()
    {
        string folder = TestHome.NewFolder("w56-photos");
        string file = Path.Combine(folder, "camera.jpg");
        File.WriteAllBytes(file, CameraJpeg(8));
        var (pic, error) = ShotGroups.ReadPhoto(file);
        Assert.Null(error);
        foreach (var d in Details) Assert.False(Holds(pic!.Data, d), d);
        Assert.Equal(8, PhotoPrivacy.Orientation(pic!.Data));
        var (jpeg, _, error2) = EntryPhotos.Read(file);
        Assert.Null(error2);
        foreach (var d in Details) Assert.False(Holds(jpeg!, d), d);
    }

    [Fact]
    public void Every_way_a_photo_goes_out_or_is_shown_runs_through_the_strip()
    {
        // the card PDF (and with it Paper and the workup report), the picture copies a sheet shows, both readers, and the
        // bundle: each calls PhotoPrivacy.Strip (or ShareFilter, which does), so no path is left without it
        foreach (var (file, call) in new[]
        {
            ("Core/ShotGroups.cs", "PhotoPrivacy.Strip"), ("Core/EntryPhotos.cs", "PhotoPrivacy.Strip"), ("Core/EntryLink.cs", "PhotoPrivacy.Strip"),
            ("Features/Card/CardPdf.cs", "PhotoPrivacy.Strip"), ("Features/YourData/YourDataViewModel.Bundles.cs", "ShareFilter.Out"),
        })
            Assert.Contains(call, File.ReadAllText(Src(file.Split('/'))));
    }

    // ── locked files ─────────────────────────────────────────────────────────────────────────────────────────────

    static byte[] Plain(int n = 5000) => Enumerable.Range(0, n).Select(i => (byte)(i * 31 + 7)).ToArray();

    [Fact]
    public void A_locked_file_opens_with_its_password_and_with_nothing_else()
    {
        var plain = Plain();
        var locked = LockedFile.Lock(plain, "correct horse", LockedFile.MinIterations);
        Assert.True(LockedFile.IsLocked(locked));
        Assert.Equal(-1, locked.AsSpan(LockedFile.HeaderBytes).IndexOf(plain.AsSpan(0, 64)));   // the bytes are not in it as they are
        Assert.Equal(plain, LockedFile.Unlock(locked, "correct horse", out var problem));
        Assert.Equal("", problem);
        Assert.Null(LockedFile.Unlock(locked, "correct hors", out problem));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        Assert.Null(LockedFile.Unlock(locked, "", out problem));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        Assert.NotEqual(locked, LockedFile.Lock(plain, "correct horse", LockedFile.MinIterations));   // a new salt and nonce each time
    }

    [Fact]
    public void A_changed_or_cut_locked_file_does_not_open()
    {
        var locked = LockedFile.Lock(Plain(), "correct horse", LockedFile.MinIterations);
        foreach (int at in new[] { 8, 14, 13 + LockedFile.SaltBytes + 2, LockedFile.HeaderBytes + 3, LockedFile.HeaderBytes + LockedFile.TagBytes + 10, locked.Length - 1 })
        {
            var changed = (byte[])locked.Clone();
            changed[at] ^= 0x40;
            Assert.Null(LockedFile.Unlock(changed, "correct horse", out var problem));
            Assert.NotEqual("", problem);
        }
        Assert.Null(LockedFile.Unlock(locked[..^1], "correct horse", out _));
        Assert.Null(LockedFile.Unlock(locked[..20], "correct horse", out var cut));
        Assert.Equal(LockedFile.NotLocked, cut);
        var cheap = (byte[])locked.Clone();
        BinaryPrimitives.WriteInt32BigEndian(cheap.AsSpan(9), 1000);   // a count of rounds no file of Ogive's has
        Assert.Null(LockedFile.Unlock(cheap, "correct horse", out var rounds));
        Assert.Equal(LockedFile.NotLocked, rounds);
    }

    [Fact]
    public void A_new_lock_uses_the_slow_key_and_a_password_typed_either_way_in_Unicode_opens_it()
    {
        var locked = LockedFile.Lock(Plain(100), "café au lait");
        Assert.Equal(LockedFile.Iterations, BinaryPrimitives.ReadInt32BigEndian(locked.AsSpan(9)));
        Assert.True(LockedFile.Iterations >= 600_000);
        Assert.NotNull(LockedFile.Unlock(locked, "café au lait", out _));   // the same text, decomposed
    }

    [Fact]
    public void Open_passes_a_plain_file_through_and_asks_for_a_password_for_a_locked_one()
    {
        var plain = Plain(200);
        var data = plain;
        Assert.True(LockedFile.Open(ref data, null, out var problem));
        Assert.Same(plain, data);
        var locked = LockedFile.Lock(plain, "correct horse", LockedFile.MinIterations);
        data = locked;
        Assert.False(LockedFile.Open(ref data, null, out problem));
        Assert.Equal(LockedFile.Needed, problem);
        Assert.False(LockedFile.Open(ref data, "wrong one", out problem));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        Assert.True(LockedFile.Open(ref data, "correct horse", out _));
        Assert.Equal(plain, data);
    }

    // ── bundles and backups ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A load saved by GMP's own code with a rifle name, a note tab of the user's and a camera photo in a gallery.</summary>
    internal static string PersonalLoad(string folder, string name = "Personal", bool photo = true)
    {
        string path = Path.Combine(folder, name + GrtLoadFile.Extension);
        using (var s = LoadSession.New())
        {
            s.Doc.Set("caliber", "CaliberName", "6.5 Test");
            s.Doc.Set("projectile", "mname", "Maker");
            s.Doc.Set("projectile", "pname", "B 140");
            s.Doc.Set("propellant", "mname", "Maker");
            s.Doc.Set("propellant", "pname", "P 1");
            s.Doc.Set("gun", "GunName", "Bob's rifle");
            s.Doc.Set("propellant", "primer", "CCI 200");   // a GMP field, so the load has a "GMP fields" note
            s.SetBase(Fields.Charge, 0.0028);
            s.Save(path);
        }
        var xml = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        var input = xml.Root!.Element("InnerBallistikInput")!;
        var appendix = input.Element("appendix");
        if (appendix == null) input.Add(appendix = new XElement("appendix"));
        appendix.Add(new XElement("note", new XAttribute("title", Uri.EscapeDataString("Range")),
            new XAttribute("text", Uri.EscapeDataString("Shot at Bob's farm"))));
        if (photo)
            appendix.Add(new XElement("gallery", new XAttribute("title", "Photos"), GalleryEdit.Picture("target", 40, 24, CameraJpeg(6))));
        GrtLoadFile.Write(xml, path);
        return path;
    }

    static XDocument Xml(byte[] load) => XDocument.Load(new MemoryStream(load), LoadOptions.PreserveWhitespace);

    static string GunName(XDocument x) => x.Root!.Element("InnerBallistikInput")!.Elements("gun").Elements("input")
        .FirstOrDefault(i => (string?)i.Attribute("name") == "GunName")?.Attribute("value") is { } v ? Uri.UnescapeDataString(v.Value) : "";

    static IEnumerable<(string Title, string Text)> Notes(XDocument x) =>
        x.Root!.Element("InnerBallistikInput")!.Element("appendix")!.Elements("note")
            .Select(n => (Uri.UnescapeDataString((string?)n.Attribute("title") ?? ""), Uri.UnescapeDataString((string?)n.Attribute("text") ?? "")));

    static byte[] GalleryPhoto(XDocument x) => Convert.FromBase64String(Uri.UnescapeDataString(
        (string)x.Root!.Element("InnerBallistikInput")!.Element("appendix")!.Element("gallery")!.Element("picture")!.Attribute("data")!));

    [Fact]
    public void A_load_going_out_loses_its_photos_details_always_and_its_personal_fields_when_made_for_sharing()
    {
        string folder = TestHome.NewFolder("w56-load"), scratch = TestHome.NewFolder("w56-scratch");
        var bytes = File.ReadAllBytes(PersonalLoad(folder));
        Assert.Contains(Details, d => Holds(GalleryPhoto(Xml(bytes)), d));

        var plain = Xml(ShareFilter.LoadOut(bytes, null, scratch));
        foreach (var d in Details) Assert.False(Holds(GalleryPhoto(plain), d), d);
        Assert.Equal(6, PhotoPrivacy.Orientation(GalleryPhoto(plain)));
        Assert.Equal("Bob's rifle", GunName(plain));
        Assert.Contains(("Range", "Shot at Bob's farm"), Notes(plain));

        var shared = Xml(ShareFilter.LoadOut(bytes, ShareKeep.Nothing, scratch));
        Assert.Equal("", GunName(shared));
        Assert.Contains(("Range", ""), Notes(shared));
        Assert.Contains(Notes(shared), n => n.Title == GmpFields.NoteTitle && n.Text.Length > 0);   // GMP's own fields stay
        Assert.Equal(0.0028, LoadSession.Open(WriteOut(scratch, ShareFilter.LoadOut(bytes, ShareKeep.Nothing, scratch))).GetBase(Fields.Charge), 9);

        var kept = Xml(ShareFilter.LoadOut(bytes, ShareKeep.Nothing with { Names = true, Notes = true }, scratch));
        Assert.Equal("Bob's rifle", GunName(kept));
        Assert.Contains(("Range", "Shot at Bob's farm"), Notes(kept));
        Assert.DoesNotContain(Directory.GetFiles(scratch), f => Path.GetFileName(f).StartsWith(".ogive-share-", StringComparison.Ordinal));
    }

    static string WriteOut(string folder, byte[] load)
    {
        string path = Path.Combine(folder, "out-" + Guid.NewGuid().ToString("N")[..6] + GrtLoadFile.Extension);
        File.WriteAllBytes(path, load);
        return path;
    }

    [Fact]
    public void A_load_with_nothing_to_take_out_leaves_byte_for_byte()
    {
        var bytes = File.ReadAllBytes(PersonalLoad(TestHome.NewFolder("w56-clean"), photo: false));
        Assert.Same(bytes, ShareFilter.LoadOut(bytes, null, TestHome.NewFolder("w56-scratch")));
        Assert.Same(bytes, ShareFilter.LoadOut(bytes, ShareKeep.Everything, TestHome.NewFolder("w56-scratch")));
        byte[] junk = "not a load"u8.ToArray();
        Assert.Same(junk, ShareFilter.LoadOut(junk, ShareKeep.Nothing, TestHome.NewFolder("w56-scratch")));
    }

    [Fact]
    public void Side_records_made_for_sharing_leave_out_each_kind_unless_it_is_ticked()
    {
        JsonNode Record() => JsonNode.Parse("""
            { "schema": 1, "venue": "Club range", "guns": [ { "id": "g1", "name": "Bob's pistol", "serialNumber": "SN-123", "notes": "trigger job",
              "location": "safe at home", "barrelM": 0.1, "checks": [ { "comment": "ok", "lat": 51.5, "massKg": 0.01 } ] } ],
              "scopes": [ { "id": "s1", "rifle": "Bob's rifle", "clickValue": 0.1 } ], "lots": [ { "id": "l1", "name": "Lot 7" } ] }
            """)!;
        var gun = (JsonObject)ShareFilter.SideJson(Record(), ShareKeep.Nothing)!["guns"]![0]!;
        var none = ShareFilter.SideJson(Record(), ShareKeep.Nothing)!;
        Assert.Equal("", (string?)gun["name"]);
        Assert.Equal("", (string?)gun["serialNumber"]);
        Assert.Equal("", (string?)gun["notes"]);
        Assert.Equal("", (string?)gun["location"]);
        Assert.Equal("", (string?)gun["checks"]![0]!["comment"]);
        Assert.False(((JsonObject)gun["checks"]![0]!).ContainsKey("lat"));   // a number left out goes
        Assert.Equal(0.1, (double)gun["barrelM"]!);
        Assert.Equal("g1", (string?)gun["id"]);
        Assert.Equal("", (string?)none["venue"]);
        Assert.Equal("", (string?)none["scopes"]![0]!["rifle"]);
        Assert.Equal("Lot 7", (string?)none["lots"]![0]!["name"]);   // a lot's name is not a person's or a gun's

        var all = ShareFilter.SideJson(Record(), ShareKeep.Everything)!;
        Assert.True(JsonNode.DeepEquals(Record(), all));
        foreach (var (keep, field, value) in new[]
        {
            (ShareKeep.Nothing with { Serials = true }, "serialNumber", "SN-123"), (ShareKeep.Nothing with { Names = true }, "name", "Bob's pistol"),
            (ShareKeep.Nothing with { Notes = true }, "notes", "trigger job"), (ShareKeep.Nothing with { Places = true }, "location", "safe at home"),
        })
        {
            var g = ShareFilter.SideJson(Record(), keep)!["guns"]![0]!;
            Assert.Equal(value, (string?)g[field]);
            foreach (var other in new[] { "serialNumber", "name", "notes", "location" }.Where(f => f != field)) Assert.Equal("", (string?)g[other]);
        }
    }

    internal static BundleContent Content(string folder)
    {
        string path = PersonalLoad(folder, "Bundled", photo: false);
        var c = new BundleContent
        {
            Load = File.ReadAllBytes(path), FileName = Path.GetFileName(path),
            Handguns = new HandgunFile { Guns = [new Handgun { Id = "h1", Name = "Bob's pistol", Notes = "trigger job" }] },
            Optics = new OpticsFile { Scopes = [new ScopeRecord { Id = "s1", Name = "Bob's scope", Rifle = "Bob's rifle", Notes = "new rings" }] },
        };
        return c;
    }

    [Fact]
    public void A_bundle_made_for_sharing_leaves_out_the_side_records_fields_and_a_plain_one_is_the_same_bundle()
    {
        string folder = TestHome.NewFolder("w56-bundle");
        var c = Content(folder);
        Assert.Same(c, ShareFilter.Out(c, null, folder));
        Assert.Same(c, ShareFilter.Out(c, ShareKeep.Everything, folder));
        var shared = ShareFilter.Out(c, ShareKeep.Nothing, folder);
        Assert.Equal(("", ""), (shared.Handguns.Guns[0].Name, shared.Handguns.Guns[0].Notes));
        Assert.Equal(("", "", ""), (shared.Optics.Scopes[0].Name, shared.Optics.Scopes[0].Rifle, shared.Optics.Scopes[0].Notes));
        Assert.Equal("Bob's pistol", c.Handguns.Guns[0].Name);   // the user's own records are not touched
        Assert.Equal("", GunName(Xml(shared.Load)));
    }

    [Fact]
    public void A_locked_bundle_reads_back_with_its_password_only_and_a_plain_one_still_reads()
    {
        string folder = TestHome.NewFolder("w56-bundle"), scratch = TestHome.NewFolder("w56-read");
        var c = Content(folder);
        string locked = Path.Combine(folder, "Locked" + Bundles.Extension), plain = Path.Combine(folder, "Plain" + Bundles.Extension);
        Bundles.Write(c, locked, null, "correct horse");
        Bundles.Write(c, plain);
        Assert.True(LockedFile.IsLocked(locked));
        Assert.False(LockedFile.IsLocked(plain));
        Assert.False(Holds(File.ReadAllBytes(locked), "PK"[..2]) && File.ReadAllBytes(locked)[0] == (byte)'P');
        Assert.Null(Bundles.Read(locked, scratch, out var problem));
        Assert.Equal(LockedFile.Needed, problem);
        Assert.Null(Bundles.Read(locked, scratch, out problem, "wrong password"));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        var read = Bundles.Read(locked, scratch, out problem, "correct horse");
        Assert.NotNull(read);
        Assert.Equal(c.Load, read!.Load);
        Assert.Equal("Bob's pistol", read.Handguns.Guns[0].Name);
        Assert.Equal(c.Load, Bundles.Read(plain, scratch, out _)!.Load);
        Assert.Equal(c.Load, Bundles.Read(plain, scratch, out _, "a password not needed")!.Load);
    }

    internal static SideStore StoreWithRecords()
    {
        var store = new SideStore(TestHome.NewFolder("w56-side"));
        Assert.True(OpticsStore.Open(store).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Bob's scope" }), out _));
        return store;
    }

    [Fact]
    public void A_locked_backup_is_listed_checked_and_restored_with_its_password_and_a_plain_one_still_works()
    {
        var store = StoreWithRecords();
        string? locked = Backups.Make(store, new DateTime(2026, 12, 1, 8, 0, 0), "correct horse");
        string? plain = Backups.Make(store, new DateTime(2026, 12, 2, 8, 0, 0));
        Assert.NotNull(locked);
        Assert.NotNull(plain);
        Assert.True(LockedFile.IsLocked(locked!));
        Assert.False(LockedFile.IsLocked(plain!));
        Assert.Equal(2, Backups.List(store).Count);
        Assert.Null(Backups.Check(locked!, out var problem));
        Assert.Equal(LockedFile.Needed, problem);
        Assert.NotNull(Backups.Check(locked!, out _, "correct horse"));
        Assert.NotNull(Backups.Check(plain!, out _));

        Assert.True(OpticsStore.Open(store).Change(f => f.Scopes.Clear(), out _));
        Assert.Null(Backups.Restore(store, locked!, out problem, null, "wrong password"));
        Assert.Equal(LockedFile.WrongOrDamaged, problem);
        Assert.Empty(OpticsStore.Open(store).Data.Scopes);   // nothing changed
        Assert.NotNull(Backups.Restore(store, locked!, out _, null, "correct horse"));
        Assert.Equal("Bob's scope", Assert.Single(OpticsStore.Open(store).Data.Scopes).Name);
    }

    // ── the Your data sheet ──────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly YourDataViewModel Vm = new();
        public readonly SideStore Store = StoreWithRecords();
        public readonly List<string> Said = [], Problems = [], Asked = [];
        public string? Dest, Open, Folder, Password;

        public Sheet()
        {
            Vm.Store = () => Store;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Confirm = (_, _, _, _, _, _) => Task.FromResult("primary");
            Vm.FileWork = work => Task.FromResult(work());
            Vm.PickSave = (_, _, _, _) => Task.FromResult(Dest);
            Vm.PickOpen = (_, _, _) => Task.FromResult(Open);
            Vm.PickFolder = _ => Task.FromResult(Folder);
            Vm.AskPassword = file => { Asked.Add(file); return Task.FromResult(Password); };
            Vm.OpenLoad = _ => { };
            Vm.FileReplaced = _ => { };
            Vm.OpenLoads = () => [];
        }
    }

    [Fact]
    public void The_sheet_locks_a_bundle_only_with_two_matching_passwords_and_asks_for_it_when_one_comes_in()
    {
        var t = new Sheet();
        string folder = TestHome.NewFolder("w56-sheet");
        using var load = LoadSession.Open(PersonalLoad(folder, "Sheet", photo: false));
        t.Vm.CurrentLoad = () => load;
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        t.Dest = Path.Combine(folder, "Sheet" + Bundles.Extension);

        t.Vm.LockBundle = true;
        t.Vm.BundlePassword = "short";
        Assert.True(t.Vm.HasBundleLockNote);
        t.Vm.BundlePassword = "correct horse";
        t.Vm.BundlePasswordAgain = "correct hors";
        Assert.Equal(Loc.T("Privacy.Lock.NoMatch"), t.Vm.BundleLockNote);
        t.Vm.ExportBundleCommand.Execute(null);
        Assert.False(File.Exists(t.Dest));
        Assert.Contains(Loc.T("Privacy.Lock.NoMatch"), t.Problems);

        t.Vm.BundlePasswordAgain = "correct horse";
        t.Vm.ForSharing = true;
        t.Vm.ExportBundleCommand.Execute(null);
        Assert.True(LockedFile.IsLocked(t.Dest));
        Assert.Equal("", t.Vm.BundlePassword);   // forgotten once used
        Assert.Contains(t.Said, s => s == Loc.F("Privacy.Bundle.ExportedLocked0", Path.GetFileName(t.Dest)));
        var read = Bundles.Read(t.Dest, TestHome.NewFolder("w56-r"), out _, "correct horse")!;
        Assert.Equal("", GunName(Xml(read.Load)));   // made for sharing: the rifle's name left out

        t.Open = t.Dest;
        t.Folder = TestHome.NewFolder("w56-in");
        t.Password = null;   // goes back
        t.Vm.ImportBundleCommand.Execute(null);
        Assert.Equal([Path.GetFileName(t.Dest)], t.Asked);
        Assert.Empty(Directory.GetFiles(t.Folder));
        t.Password = "wrong password";
        t.Vm.ImportBundleCommand.Execute(null);
        Assert.Contains(Loc.T(LockedFile.WrongOrDamaged), t.Problems);
        t.Password = "correct horse";
        t.Vm.ImportBundleCommand.Execute(null);
        Assert.Single(Directory.GetFiles(t.Folder, "*" + GrtLoadFile.Extension));
    }

    [Fact]
    public void The_sheet_makes_a_locked_backup_marks_it_in_the_list_and_restores_it_after_asking()
    {
        var t = new Sheet();
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BackupsTab);
        t.Vm.LockBackup = true;
        t.Vm.BackupPassword = t.Vm.BackupPasswordAgain = "correct horse";
        t.Vm.BackUpNowCommand.Execute(null);
        Assert.Contains(Loc.T("Privacy.Backup.MadeLocked"), t.Said);
        var row = Assert.Single(t.Vm.BackupRows);
        Assert.True(row.Locked);
        Assert.Contains(Loc.T("Privacy.Lock.Locked"), row.Spoken);
        Assert.Equal("", t.Vm.BackupPassword);

        Assert.True(OpticsStore.Open(t.Store).Change(f => f.Scopes.Clear(), out _));
        t.Password = "correct horse";
        t.Vm.RestoreBackupCommand.Execute(row);
        Assert.Single(t.Asked);
        Assert.Single(OpticsStore.Open(t.Store).Data.Scopes);
    }

    [Fact]
    public void Closing_the_sheet_forgets_every_password_typed()
    {
        var t = new Sheet();
        t.Vm.Open(UnitSet.Metric, YourDataViewModel.BundlesTab);
        t.Vm.BundlePassword = t.Vm.BundlePasswordAgain = t.Vm.BackupPassword = t.Vm.BackupPasswordAgain = "correct horse";
        t.Vm.Close();
        Assert.Equal(("", "", "", ""), (t.Vm.BundlePassword, t.Vm.BundlePasswordAgain, t.Vm.BackupPassword, t.Vm.BackupPasswordAgain));
    }

    // ── the privacy page ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Seams in the shell that are not files: the BNP1 list's powder pick and the canvas's search.</summary>
    static readonly HashSet<string> NotFiles = ["Bnp1List.Pick", "Canvas.Pick"];

    [Fact]
    public void Every_import_export_print_and_copy_in_the_shell_is_on_the_privacy_page()
    {
        const string seam = @"\b(\w+)\.(Pick\w*|Copy)\s*=(?![=>])";
        var found = new HashSet<string>();
        foreach (var file in Directory.GetFiles(Src("Features", "Shell"), "*.cs"))
        {
            string text = File.ReadAllText(file), name = Path.GetFileName(file);
            foreach (Match m in Regex.Matches(text, seam))
                if (!NotFiles.Contains(m.Groups[1].Value + "." + m.Groups[2].Value)) found.Add($"{name}:{m.Groups[1].Value}.{m.Groups[2].Value}");
            foreach (Match m in Regex.Matches(text, @"\b[Hh]ost\??\.(Pick\w*|CopyTextAsync)\("))
            {
                // a host call inside a seam's own statement is that seam
                int start = Math.Max(text.LastIndexOf(';', m.Index), text.LastIndexOf("}\n", m.Index, StringComparison.Ordinal));
                if (Regex.IsMatch(text[Math.Max(start, 0)..m.Index], seam)) continue;
                found.Add($"{name}:{m.Groups[1].Value}");
            }
        }
        var listed = PrivacyInventory.Items.SelectMany(i => i.Sources).ToHashSet();
        Assert.True(found.Count > 30, $"found {found.Count}");
        foreach (var f in found) Assert.True(listed.Contains(f), $"{f} is not on the privacy page");
        foreach (var l in listed) Assert.True(found.Contains(l), $"{l} is on the privacy page but no longer in the shell");
    }

    [Fact]
    public void The_page_lists_each_thing_once_and_says_where_the_kept_ones_are()
    {
        Assert.Equal(PrivacyInventory.Items.Count, PrivacyInventory.Items.Select(i => i.Id).Distinct().Count());
        foreach (var id in new[] { "bundle-out", "backup-out", "card", "paper", "labels", "explorer", "spreads", "batch-out", "ladder", "cases",
                     "photo-group", "photo-entry", "bundle-in", "loads-in", "side", "backups", "prefs", "temp" })
            Assert.Contains(PrivacyInventory.Items, i => i.Id == id);
        var store = new SideStore(TestHome.NewFolder("w56-page"));
        var vm = new PrivacyViewModel { Store = () => store };
        vm.Open();
        Assert.True(vm.IsOpen);
        Assert.Equal(PrivacyInventory.Items.Count(i => i.Section == PrivacySection.Stored), vm.Stored.Count);
        Assert.Equal(PrivacyInventory.Items.Count(i => i.Section == PrivacySection.ComesIn), vm.ComesIn.Count);
        Assert.Equal(PrivacyInventory.Items.Count(i => i.Section == PrivacySection.GoesOut), vm.GoesOut.Count);
        Assert.All(vm.Stored, r => Assert.True(r.HasWhere, r.Id));
        Assert.Equal(store.Folder, vm.Stored.Single(r => r.Id == "side").Where);
        Assert.Equal(Backups.Folder(store), vm.Stored.Single(r => r.Id == "backups").Where);
        Assert.Equal(Loc.T("Privacy.Stored.LoadsWhere"), vm.Stored.Single(r => r.Id == "loads").Where);
        Assert.All(vm.GoesOut.Concat(vm.ComesIn), r => Assert.False(r.HasWhere, r.Id));
        Assert.All(vm.Stored.Concat(vm.ComesIn).Concat(vm.GoesOut), r => Assert.True(r.Name.Length > 0 && r.What.Length > 0 && !r.Name.Contains('.'), r.Id));
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void The_shell_opens_the_page_from_the_search_box_and_the_Library_has_a_tile_for_it()
    {
        using var shell = TestHome.Shell();
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Privacy.Title");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Privacy.Title"));
        shell.Palette.Close();
        shell.OpenPrivacy();
        Assert.True(shell.Privacy.IsOpen);
        Assert.True(shell.Escape());
        Assert.False(shell.Privacy.IsOpen);
        string library = File.ReadAllText(Src("Features", "Library", "LibraryView.axaml"));
        Assert.Contains("OpenPrivacyCommand", library);
        Assert.NotNull(item);
    }

    static Dictionary<string, Dictionary<string, string>> Languages() =>
        Directory.GetFiles(Src("Lang"), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f),
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);

    [Fact]
    public void Every_privacy_key_is_in_every_language_as_one_block_at_the_end_and_none_gives_advice()
    {
        var langs = Languages();
        Assert.Equal(27, langs.Count);
        var used = new HashSet<string>(PrivacyInventory.Keys);
        foreach (var file in Directory.GetFiles(Src(), "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".axaml")))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"(?:""|l:T )(Privacy\.[A-Za-z0-9.]+?)(?:""|\})"))
                if (!m.Groups[1].Value.StartsWith("Privacy.LockedFile", StringComparison.Ordinal)) used.Add(m.Groups[1].Value);
        var en = langs["en"];
        // one unbroken block (later rounds' blocks may follow it, so it need not be the very end)
        var block = en.Keys.SkipWhile(k => !k.StartsWith("Privacy.", StringComparison.Ordinal))
            .TakeWhile(k => k.StartsWith("Privacy.", StringComparison.Ordinal)).ToList();
        Assert.Equal(block, en.Keys.Where(k => k.StartsWith("Privacy.", StringComparison.Ordinal)).ToList());
        foreach (var key in used) Assert.True(en.ContainsKey(key), $"en has no {key}");
        foreach (var (lang, keys) in langs)
        {
            Assert.Equal(block, keys.Keys.Where(k => k.StartsWith("Privacy.", StringComparison.Ordinal)).ToList());
            var at = keys.Keys.SkipWhile(k => !k.StartsWith("Privacy.", StringComparison.Ordinal)).Take(block.Count).ToList();
            Assert.Equal(block, at);
            foreach (var k in block)
                Assert.True(Regex.Matches(keys[k], @"\{0\}").Count == Regex.Matches(en[k], @"\{0\}").Count, $"{lang}: {k}");
        }
        var banned = new Regex(@"\b(safe|best|recommend\w*|optimal|ideal|better|good)\b|CUP|GRT", RegexOptions.IgnoreCase);
        foreach (var k in block) Assert.False(banned.IsMatch(en[k]), $"en: {k} says \"{banned.Match(en[k]).Value}\"");
        Assert.Matches(@": \{0\}$", en["Privacy.Lock.MinLength"]);
        Assert.Contains("lost", en["Privacy.Lock.Lost"]);
    }

    [Fact]
    public void Nothing_in_round_56_reaches_the_network()
    {
        var files = new[] { "Core/Privacy/PhotoPrivacy.cs", "Core/Privacy/LockedFile.cs", "Core/Privacy/ShareFilter.cs", "Core/Privacy/PrivacyInventory.cs",
            "Features/Privacy/PrivacyViewModel.cs", "Features/Privacy/PrivacyView.axaml.cs", "Features/Shell/ShellViewModel.Privacy.cs",
            "Features/YourData/YourDataViewModel.Privacy.cs" };
        foreach (var f in files)
            Assert.DoesNotMatch(@"HttpClient|WebClient|System\.Net|Socket|WebRequest|https?://", File.ReadAllText(Src(f.Split('/'))));
    }

    /// <summary>The Kolbe lines say what happens: the store and its base table are listed under Stored
    /// (both file names), the import says it changes only the Kolbe defaults, writes the base table and adds only ticked User lines, the export says
    /// it holds the database powders' values and not yours; none uses the generic table or read-in text.</summary>
    [Fact]
    public void The_Kolbe_lines_say_what_the_check_file_holds_and_what_the_import_changes()
    {
        Loc.Use("en");
        var byId = PrivacyInventory.Items.ToDictionary(i => i.Id);
        var stored = byId["kolbe"];
        Assert.Equal(PrivacySection.Stored, stored.Section);
        Assert.Equal(UserEntries.Folder, stored.Where!(new SideStore(TestHome.NewFolder("r132-privacy"))));
        string what = Loc.T(stored.WhatKey);
        Assert.Contains("bnp1-powders.json", what);
        Assert.Contains(Bnp1BaseTable.FileName, what);
        Assert.Contains(Bnp1BaseTable.FileName, Loc.T(byId["kolbe-in"].WhatKey));
        Assert.Contains("changes only the Kolbe defaults", Loc.T(byId["kolbe-in"].WhatKey));
        Assert.Contains("only the lines you tick", Loc.T(byId["kolbe-in"].WhatKey));
        Assert.Contains("not in it", Loc.T(byId["kolbe-out"].WhatKey));
        Assert.NotEqual("Privacy.What.ReadIn", byId["kolbe-in"].WhatKey);
        Assert.NotEqual("Privacy.What.Table", byId["kolbe-out"].WhatKey);
        foreach (var code in Loc.Languages.Select(l => l.Code))   // read each file's texts; the language is never switched
        {
            var texts = Loc.Texts(code);
            foreach (var id in new[] { "kolbe", "kolbe-in" }) Assert.Contains(Bnp1BaseTable.FileName, texts[byId[id].WhatKey]);
        }
    }
}
