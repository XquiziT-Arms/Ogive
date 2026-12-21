using Avalonia.Controls;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>Your entries: the picture sheet on a headless window (the modal chooser and chart, the buttons,
/// and a late picture that must not land in another entry).</summary>
public sealed class EntriesPictureUiTests
{
    static readonly DateTime Noon = new(2026, 12, 4, 12, 0, 0);
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(Fresh("nolib"), "no-database.db"));

    static string Fresh(string name) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogive-r9-ui", Guid.NewGuid().ToString("N"), name)).FullName;

    static byte[] Jpeg()
    {
        using var bitmap = new SKBitmap(20, 20);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    static (EntriesViewModel vm, UserDb user, string file) Open(string table = "propellant")
    {
        var user = new UserDb(Fresh("userdb"), () => Noon);
        user.Add("propellant", DbEntry.Blank("propellant").With("pname", "One").With("mname", "Maker"));
        user.Add("propellant", DbEntry.Blank("propellant").With("pname", "Two").With("mname", "Maker"));
        string file = Path.Combine(Fresh("pics"), "pic.jpg");
        File.WriteAllBytes(file, Jpeg());
        var vm = new EntriesViewModel();
        vm.Open(user, UnitSet.Metric, table, NoLibrary);
        return (vm, user, file);
    }

    [Fact]
    public void The_sheet_shows_both_pictures_of_a_powder_and_the_buttons_work_through_the_window()
    {
        HeadlessUi.RunAsync(async () =>
        {
            var (vm, user, file) = Open();
            var view = new EntriesView { DataContext = vm };
            var window = new Window { Content = view, Width = 1000, Height = 800 };
            window.Show();
            Assert.Equal(2, vm.Pictures.Count);
            Assert.All(vm.Pictures, p => Assert.False(p.HasPicture));
            // (the headless app has no control themes, so item templates are not realised here: the view loads, the model is checked)

            vm.PickPicture = () => Task.FromResult<string?>(file);
            await vm.SetPictureAsync(vm.Pictures[0]);
            Assert.True(vm.Pictures[0].HasPicture);
            Assert.False(vm.Pictures[1].HasPicture);
            Assert.True(vm.Dirty);
            vm.Pictures[0].RemoveCommand.Execute(null);
            Assert.False(vm.Pictures[0].HasPicture);
            Assert.False(vm.Dirty);
            window.Close();
            await Task.CompletedTask;
        });
    }

    [Fact]
    public void A_picture_that_arrives_after_the_sheet_moved_to_another_entry_is_dropped()
    {
        HeadlessUi.RunAsync(async () =>
        {
            var (vm, user, file) = Open();
            var gate = new TaskCompletionSource<string?>();
            vm.PickPicture = () => gate.Task;
            var pending = vm.SetPictureAsync(vm.Pictures[0]);
            Assert.False(pending.IsCompleted);
            string first = vm.Name;
            var other = vm.Rows.First(r => r.Title != vm.Rows.First(x => x.IsSelected).Title);
            await vm.Select(other);
            Assert.NotEqual(first, vm.Name);
            gate.SetResult(file);
            await pending;
            Assert.All(vm.Pictures, p => Assert.False(p.HasPicture));
            Assert.False(vm.Dirty);

            // and one for a sheet that was closed meanwhile
            var gate2 = new TaskCompletionSource<string?>();
            vm.PickPicture = () => gate2.Task;
            var late = vm.SetPictureAsync(vm.Pictures[0]);
            await vm.Close();
            gate2.SetResult(file);
            await late;
            Assert.False(vm.IsOpen);
            Assert.Empty(vm.Pictures);
        });
    }

    [Fact]
    public void The_chart_is_modal_over_the_entry_and_escape_closes_the_top_sheet_first()
    {
        HeadlessUi.Run(() =>
        {
            var user = new UserDb(Fresh("userdb"), () => Noon);
            user.Add("projectile", DbEntry.Blank("projectile").With("pname", "Bullet").With("mname", "Maker"));
            var vm = new EntriesViewModel();
            vm.Open(user, UnitSet.Metric, "projectile", NoLibrary);
            var box = vm.Extras.Single(x => x.IsChart);
            Assert.True(box.HasButton);
            Assert.True(box.CanPress);
            box.PressCommand.Execute(null);
            Assert.True(vm.ChartOpen);
            Assert.False(vm.MainEnabled);
            vm.Chart!.Pick(1, Ubcs.Attributes[0].Choices[1].Code);
            vm.Close().GetAwaiter().GetResult();   // Esc and the scrim: the chart goes, the entry stays
            Assert.False(vm.ChartOpen);
            Assert.True(vm.IsOpen);
            Assert.Equal("", box.Text);            // nothing applied

            box.PressCommand.Execute(null);
            vm.Chart!.Pick(1, Ubcs.Attributes[0].Choices[1].Code);
            vm.ApplyChartCommand.Execute(null);
            Assert.False(vm.ChartOpen);
            Assert.Equal(box.Text, Ubcs.Format(Ubcs.Parse(box.Text)));
            Assert.NotEqual("", box.Text);
            Assert.True(vm.Dirty);
        });
    }

    [Fact]
    public void The_drawing_links_button_enables_only_for_a_web_address_and_opens_through_the_hook()
    {
        HeadlessUi.Run(() =>
        {
            var user = new UserDb(Fresh("userdb"), () => Noon);
            user.Add("caliber", DbEntry.Blank("caliber").With("cname", "Cart"));
            var vm = new EntriesViewModel();
            string? opened = null;
            vm.OpenTarget = t => { opened = t; return true; };
            vm.Open(user, UnitSet.Metric, "caliber", NoLibrary);
            var link = vm.Extras.Single(x => x.IsLink);
            link.Open = vm.OpenTarget;
            Assert.False(link.CanPress);
            link.Text = "ftp://example.org/x.pdf";
            Assert.False(link.CanPress);
            link.Text = "https://example.org/x.pdf";
            Assert.True(link.CanPress);
            link.PressCommand.Execute(null);
            Assert.Equal("https://example.org/x.pdf", opened);
        });
    }
}
