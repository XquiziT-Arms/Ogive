using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Group;
using Ogive.Tests.Journeys;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>The shot group sheet takes a pasted picture and a dropped picture file as its target
/// photo, through the real window, clipboard and drag and drop.</summary>
public sealed class Round95GroupPasteUiTests
{
    static string PictureFile(string folder)
    {
        using var bmp = new SKBitmap(400, 300);
        bmp.Erase(new SKColor(200, 190, 170));
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        string path = Path.Combine(folder, "target.png");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    static async Task<Run> Sheet(Home home, bool newSheet)
    {
        string load = home.CopyExample(GmpLoads.Examples[0]);
        home.Seed(p => p.TourDone = true);
        var run = home.Start(width: 1440, height: 900, file: load);
        await run.DatabaseReady;
        await run.Computed();
        run.Shell.OpenGroups();
        run.Settle();
        if (newSheet) run.Shell.Group.NewSheetCommand.Execute(null);
        Frame(run);
        return run;
    }

    static void Frame(Run run)
    {
        run.Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();   // hit testing needs a rendered frame
        run.Settle();
    }

    static async Task<IStorageFile> Storage(Run run, string path) => (await run.Window.StorageProvider.TryGetFileFromPathAsync(path))!;

    static async Task SetClipboard(Run run, DataTransferItem item)
    {
        var data = new DataTransfer();
        data.Add(item);
        await run.Window.Clipboard!.SetDataAsync(data);
    }

    static bool Photo(GroupViewModel vm) => vm.Sheet?.Picture is { Width: 400, Height: 300 };

    // a copied file only: the headless drawing here cannot encode a clipboard bitmap (its bytes are tested on the view model)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_picture_is_pasted_straight_after_the_sheet_opens_or_is_made(bool newSheet) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        using var run = await Sheet(home, newSheet);
        string path = PictureFile(home.Root);
        await SetClipboard(run, DataTransferItem.CreateFile(await Storage(run, path)));
        run.Chord(PhysicalKey.V);
        await run.Until(() => Photo(run.Shell.Group), "the pasted picture");
        Assert.Equal("png", run.Shell.Group.Sheet!.Picture!.Type);
        Assert.True(run.Shell.Group.ReferenceMode);
    });

    [Fact]
    public void Paste_in_a_text_box_leaves_the_picture() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        using var run = await Sheet(home, newSheet: true);
        var before = run.Shell.Group.Sheet!.Picture!.Data;
        await SetClipboard(run, DataTransferItem.CreateFile(await Storage(run, PictureFile(home.Root))));
        var box = run.Window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "DistanceBox");
        box.Focus();
        run.Chord(PhysicalKey.V);
        await Task.Delay(300);
        run.Settle();
        Assert.Equal(before, run.Shell.Group.Sheet!.Picture!.Data);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_picture_file_dropped_on_the_target_area_is_loaded(bool newSheet) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        using var run = await Sheet(home, newSheet);
        var area = run.Window.GetVisualDescendants().OfType<GroupView>().Single().FindControl<Control>(newSheet ? "TargetArea" : "NoSheetArea")!;
        var at = area.TranslatePoint(new Point(area.Bounds.Width / 2, area.Bounds.Height / 2), run.Window)!.Value;
        var accepted = DragDropEffects.None;
        run.Window.AddHandler(DragDrop.DragOverEvent, (_, e) => accepted = e.DragEffects, handledEventsToo: true);
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(await Storage(run, PictureFile(home.Root))));
        const DragDropEffects all = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
        run.Window.DragDrop(at, RawDragEventType.DragEnter, data, all, RawInputModifiers.None);
        run.Window.DragDrop(at, RawDragEventType.DragOver, data, all, RawInputModifiers.None);
        Assert.Equal(DragDropEffects.Copy, accepted);
        run.Window.DragDrop(at, RawDragEventType.Drop, data, all, RawInputModifiers.None);
        await run.Until(() => Photo(run.Shell.Group), "the dropped picture");
        Assert.False(run.Shell.DropOpen);
    });
}
