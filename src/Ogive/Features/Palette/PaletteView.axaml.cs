using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Palette;

public sealed partial class PaletteView : UserControl
{
    PaletteViewModel? _vm;

    public PaletteView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => _vm?.Dismiss();
        // The list follows the model's selection, set here rather than bound: a bound index was written before the
        // list had taken its new lines and came back as "nothing selected", so no row showed what Enter would run.
        List.SelectionChanged += (_, _) =>
        {
            if (_vm == null) return;
            if (List.SelectedIndex >= 0) _vm.SelectedIndex = List.SelectedIndex;
            else if (_vm.SelectedIndex >= 0) Dispatcher.UIThread.Post(Sync);
        };
        // a click on a line chooses it (the press has already selected it)
        List.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(true) != null
                && (e.Source as Avalonia.Visual)?.FindAncestorOfType<Button>(true)?.Classes.Contains("star") != true)   // The star is not the line
                _vm?.RunSelected();
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>The box fits the window. In a short one (the least window, 960×540, the whole 1080p
    /// screen at 200 %) it moves up and its list grows shorter, so the field, some lines and the keys always show.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Fit(e.NewSize);
    }

    internal void Fit(Avalonia.Size size)
    {
        if (size.Height <= 0) return;
        double top = size.Height < 720 ? Math.Max(12, Math.Round(size.Height * 0.06)) : 104;
        Card.Margin = new Avalonia.Thickness(0, top, 0, 0);
        Card.MaxHeight = Math.Max(200, Math.Min(520, size.Height - top - 16));
        Card.Width = Math.Max(320, Math.Min(660, size.Width - 32));
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = DataContext as PaletteViewModel;
        if (_vm != null) _vm.PropertyChanged += Changed;
        // The view is made on the palette's first opening, after IsOpen changed: the box takes the keys now
        if (_vm is { IsOpen: true }) Dispatcher.UIThread.Post(() => { Box.Focus(); Sync(); }, DispatcherPriority.Input);
    }

    void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm == null) return;
        if (e.PropertyName == nameof(PaletteViewModel.IsOpen) && _vm.IsOpen)
            Dispatcher.UIThread.Post(() => { Box.Focus(); Sync(); }, DispatcherPriority.Input);
        if (e.PropertyName is nameof(PaletteViewModel.SelectedIndex) or nameof(PaletteViewModel.IsEmpty))
        {
            Sync();
            Dispatcher.UIThread.Post(Sync);
        }
    }

    /// <summary>The row the model has selected is the row the list shows selected.</summary>
    void Sync()
    {
        if (_vm == null || _vm.SelectedIndex < 0 || _vm.SelectedIndex >= List.ItemCount) return;
        if (List.SelectedIndex != _vm.SelectedIndex) List.SelectedIndex = _vm.SelectedIndex;
        List.ScrollIntoView(_vm.SelectedIndex);
    }

    /// <summary>A line's star adds its powder or bullet to the favourites, or takes it away.</summary>
    void OnStar(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is PaletteItem item) item.ToggleStar();
        e.Handled = true;
    }

    /// <summary>For the checks: the row shown selected.</summary>
    public int ShownSelection => List.SelectedIndex;
}
