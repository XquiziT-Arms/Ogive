using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Ogive.Core;

namespace Ogive.Features.Screens;

/// <summary>A popped-out tile or the wall view. The window only shows; <see cref="ScreenWindows"/> builds
/// it, places it, keeps it live with the load and saves where it was.</summary>
public sealed partial class ScreenWindow : Window
{
    public ScreenWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        PositionChanged += (_, _) => KeepNormal();
    }

    public ScreenWindowModel? Model => DataContext as ScreenWindowModel;

    /// <summary>The window id (a tile's id, or the wall's).</summary>
    public string Id => Model?.Id ?? "";

    /// <summary>Ctrl+F6 in this window (true: Shift held, the previous window).</summary>
    public Action<bool>? StepKeys { get; set; }

    /// <summary>What the window shows under its bar.</summary>
    public Control? Shown
    {
        get => Body.Content as Control;
        set => Body.Content = value;
    }

    /// <summary>The window's place while it was last neither full screen nor minimised: what is kept for it, so a
    /// window closed full screen comes back full screen over the screen it was on, and at its own size when it leaves.</summary>
    public WindowPlace NormalPlace { get; private set; } = new();

    public void Place(WindowPlace place)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(place.X, place.Y);
        Width = place.Width;
        Height = place.Height;
        NormalPlace = new WindowPlace { X = place.X, Y = place.Y, Width = place.Width, Height = place.Height };
    }

    /// <summary>The place to keep: the normal place, flagged full screen when the window is.</summary>
    public WindowPlace Kept()
    {
        var place = NormalPlace.Copy();
        place.FullScreen = WindowState == WindowState.FullScreen;
        return place;
    }

    public void ToggleFullScreen() => WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            if (Model is { } m) m.FullScreen = WindowState == WindowState.FullScreen;
            KeepNormal();
        }
        else if (change.Property == ClientSizeProperty) KeepNormal();
    }

    void KeepNormal()
    {
        if (WindowState != WindowState.Normal || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        NormalPlace = new WindowPlace { X = Position.X, Y = Position.Y, Width = ClientSize.Width, Height = ClientSize.Height };
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        // Ctrl+F6 is Control on the Mac too (Cmd+F6 is the system's); the same key as in the main window
        if (e.Key == Key.F6 && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { StepKeys?.Invoke(shift); e.Handled = true; }
        else if (e.Key == Key.F11 || (e.Key == Key.F && e.KeyModifiers.HasFlag(command) && e.KeyModifiers.HasFlag(KeyModifiers.Control) && OperatingSystem.IsMacOS()))
        { ToggleFullScreen(); e.Handled = true; }
        else if (e.Key == Key.Escape && WindowState == WindowState.FullScreen) { WindowState = WindowState.Normal; e.Handled = true; }
        else if (e.Key == Key.W && e.KeyModifiers == command) { Close(); e.Handled = true; }
    }
}
