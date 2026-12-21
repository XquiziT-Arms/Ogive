using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged locked file, photo, load or locked bundle or backup never stops Ogive. Whatever
/// the bytes, the lock says "wrong password or damaged" or opens, the photo strip hands back bytes, the share filter hands
/// back a load, and a bundle or backup reader names a problem instead of throwing.</summary>
public class PrivacyFuzzTests
{
    const string Password = "correct horse";

    static byte[] Locked(byte[] plain) => LockedFile.Lock(plain, Password, LockedFile.MinIterations);

    [Fact]
    public void A_damaged_locked_file_never_throws_and_never_opens_as_something_else()
    {
        var plain = Enumerable.Range(0, 3000).Select(i => (byte)(i * 13)).ToArray();
        foreach (var (name, bytes) in Corpus.Bytes(Locked(plain)))
        {
            var opened = LockedFile.Unlock(bytes, Password, out var problem);
            Assert.True(opened == null ? problem.Length > 0 : opened.AsSpan().SequenceEqual(plain), name);
            var data = bytes;
            bool ok = LockedFile.Open(ref data, Password, out _);
            Assert.True(ok || data == bytes, name);
            data = bytes;
            LockedFile.Open(ref data, null, out _);
        }
    }

    [Fact]
    public void A_damaged_photo_never_throws_in_the_strip_or_the_orientation_reader()
    {
        var jpeg = Round56PrivacyTests.CameraJpeg(6);
        foreach (var (name, bytes) in Corpus.Bytes(jpeg))
        {
            var clean = PhotoPrivacy.Strip(bytes);
            Assert.NotNull(clean);
            int o = PhotoPrivacy.Orientation(bytes);
            Assert.InRange(o, 1, 8);
            Assert.InRange(PhotoPrivacy.Orientation(clean), 1, 8);
        }
        // a damaged EXIF block inside a JPEG that is otherwise whole
        int at = jpeg.AsSpan().IndexOf("Exif"u8);
        foreach (var (name, block) in Corpus.Bytes(jpeg[at..(at + 200)], 12))
        {
            byte[] mixed = [.. jpeg[..at], .. block, .. jpeg[(at + 200)..]];
            Assert.NotNull(PhotoPrivacy.Strip(mixed));
            Assert.InRange(PhotoPrivacy.Orientation(mixed), 1, 8);
        }
    }

    [Fact]
    public void A_damaged_load_going_out_never_throws_and_leaves_no_scratch_files()
    {
        string folder = TestHome.NewFolder("w56-fuzz-load"), scratch = TestHome.NewFolder("w56-fuzz-scratch");
        var load = File.ReadAllBytes(Round56PrivacyTests.PersonalLoad(folder));
        foreach (var (name, bytes) in Corpus.Bytes(load).Concat(Corpus.Xml(load)))
        {
            Assert.NotNull(ShareFilter.LoadOut(bytes, ShareKeep.Nothing, scratch));
            Assert.NotNull(ShareFilter.LoadOut(bytes, null, scratch));
        }
        Assert.Empty(Directory.GetFiles(scratch));
    }

    [Fact]
    public void A_damaged_locked_bundle_or_backup_names_a_problem_instead_of_throwing()
    {
        string folder = TestHome.NewFolder("w56-fuzz-bundle"), scratch = TestHome.NewFolder("w56-fuzz-read");
        string plainBundle = Path.Combine(folder, "Plain" + Bundles.Extension);
        Bundles.Write(Round56PrivacyTests.Content(folder), plainBundle);
        var store = Round56PrivacyTests.StoreWithRecords();
        string plainBackup = Backups.Make(store, new DateTime(2026, 12, 3, 8, 0, 0))!;
        foreach (var (kind, good) in new[] { ("bundle", Locked(File.ReadAllBytes(plainBundle))), ("backup", Locked(File.ReadAllBytes(plainBackup))) })
            foreach (var (name, bytes) in Corpus.Bytes(good))
            {
                string path = Path.Combine(folder, "damaged" + (kind == "bundle" ? Bundles.Extension : Path.GetExtension(plainBackup)));
                File.WriteAllBytes(path, bytes);
                if (kind == "bundle")
                {
                    var read = Bundles.Read(path, scratch, out var problem, Password);
                    Assert.True(read != null || problem.Length > 0, $"{kind}: {name}");
                    Bundles.Read(path, scratch, out _);
                }
                else
                {
                    var read = Backups.Check(path, out var problem, Password);
                    Assert.True(read != null || problem.Length > 0, $"{kind}: {name}");
                    Backups.Check(path, out _);
                }
            }
    }
}
