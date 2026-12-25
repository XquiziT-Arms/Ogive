using Grt.App.Services;
using Ogive.Core;
using Ogive.Features.Group;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>A pasted or dropped picture passes the same checks as Load photo and is stored the
/// same way.</summary>
public sealed class Round95GroupPasteTests
{
    static byte[] Png()
    {
        using var bmp = new SKBitmap(300, 200);
        bmp.Erase(new SKColor(200, 190, 170));
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static GroupViewModel Open(LoadSession session, bool sheet)
    {
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, false);
        if (sheet) vm.NewSheetCommand.Execute(null);
        return vm;
    }

    static Task Paste(GroupViewModel vm, params (string Format, object? Data)[] clipboard) =>
        vm.PastePhotoAsync(clipboard.Select(c => c.Format), f => Task.FromResult(clipboard.First(c => c.Format == f).Data));

    static LoadSession Load() => LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));

    [Theory]
    [InlineData("public.png", false)]
    [InlineData(ClipboardImages.Bitmap, true)]
    public async Task Picture_bytes_become_the_photo_in_one_undo_step(string format, bool sheet)
    {
        using var session = Load();
        var vm = Open(session, sheet);
        var before = vm.Sheet?.Picture?.Data;
        await Paste(vm, ("public.utf8-plain-text", "x"u8.ToArray()), (format, Png()));
        Assert.Equal("", vm.Problem);
        Assert.Equal((300, 200), (vm.Sheet!.Picture!.Width, vm.Sheet.Picture.Height));
        Assert.Equal(Loc.T("Group.ClipboardName") + ".png", vm.Sheet.Picture.Name);
        Assert.True(vm.ReferenceMode);
        session.Undo();
        vm.Open(session, false);
        Assert.Equal(before, vm.Sheet?.Picture?.Data);
    }

    [Fact]
    public async Task A_bare_Windows_bitmap_is_read()
    {
        using var session = Load();
        var vm = Open(session, true);
        var dib = new byte[40 + 4 * 4];
        dib[0] = 40; dib[4] = 2; dib[8] = 2; dib[12] = 1; dib[14] = 32;
        await Paste(vm, ("CF_DIB", dib));
        Assert.Equal((2, 2), (vm.Sheet!.Picture!.Width, vm.Sheet.Picture.Height));
    }

    [Theory]
    [InlineData("public.png", "Group.PhotoUnreadable")]
    [InlineData("CF_DIB", "Group.PhotoUnreadable")]
    public async Task Bad_bytes_say_so_and_change_nothing(string format, string key)
    {
        using var session = Load();
        var vm = Open(session, true);
        var before = vm.Sheet!.Picture!.Data;
        await Paste(vm, (format, new byte[] { 1, 2, 3, 4 }));
        Assert.Equal(Loc.T(key), vm.Problem);
        Assert.Equal(before, vm.Sheet!.Picture!.Data);
    }

    [Fact]
    public async Task A_picture_over_the_size_limit_is_refused()
    {
        using var session = Load();
        var vm = Open(session, false);
        await Paste(vm, ("public.png", new byte[ShotGroups.MaxPhotoBytes + 1]));
        Assert.Equal(Loc.T("Group.PhotoTooBig"), vm.Problem);
        Assert.Null(vm.Sheet);
    }

    [Fact]
    public async Task A_clipboard_without_a_picture_does_nothing()
    {
        using var session = Load();
        var vm = Open(session, false);
        await Paste(vm, ("public.utf8-plain-text", "words"u8.ToArray()), ("public.html", null));
        Assert.Equal("", vm.Problem);
        Assert.Null(vm.Sheet);
    }

    [Fact]
    public async Task A_dropped_file_is_loaded_and_an_unreadable_one_says_so()
    {
        using var session = Load();
        var vm = Open(session, true);
        string dir = TestHome.NewFolder("drop"), good = Path.Combine(dir, "target.png"), bad = Path.Combine(dir, "bad.png");
        File.WriteAllBytes(good, Png());
        File.WriteAllText(bad, "no picture");
        await vm.DropPhotoAsync(good);
        Assert.Equal("target.png", vm.Sheet!.Picture!.Name);
        var stored = vm.Sheet.Picture.Data;
        await vm.DropPhotoAsync(bad);
        Assert.Equal(Loc.T("Group.PhotoUnreadable"), vm.Problem);
        Assert.Equal(stored, vm.Sheet!.Picture!.Data);
    }
}
