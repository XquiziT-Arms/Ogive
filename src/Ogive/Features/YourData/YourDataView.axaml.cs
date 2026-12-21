using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Ogive.Features.YourData;

public sealed partial class YourDataView : UserControl
{
    /// <summary>A compare cell that differs from the first load's reads in semibold.</summary>
    public static readonly IValueConverter Weight = new FuncValueConverter<bool, FontWeight>(changed => changed ? FontWeight.SemiBold : FontWeight.Normal);

    public YourDataView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as YourDataViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // the keep-count is written when its box is left, and on Enter
        KeepBox.AddHandler(LostFocusEvent, (_, _) => (DataContext as YourDataViewModel)?.CommitKeep(), RoutingStrategies.Bubble);
        KeepText.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is YourDataViewModel vm) { vm.CommitKeep(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        // The password box takes the keys when it is asked for; Enter opens, Escape goes back (not the sheet)
        AskBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not YourDataViewModel vm) return;
            if (e.Key == Key.Enter) { vm.AskDone(); e.Handled = true; }
            else if (e.Key == Key.Escape) { vm.AskBack(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        AskPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && AskPanel.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(() => AskBox.Focus(NavigationMethod.Tab));
        };
    }
}
