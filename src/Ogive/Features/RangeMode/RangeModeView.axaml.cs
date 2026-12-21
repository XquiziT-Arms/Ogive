using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Design;

namespace Ogive.Features.RangeMode;

/// <summary>Range mode's screen. The sunlight theme is a theme of its own (<see cref="Palette.SunlightVariant"/>)
/// on this screen only; a keyboard works the keypad too (digits, the decimal key, Backspace, Delete, Enter).
/// It fits every window down to the least one (U2, A1: the "compact" and "tiny" sizes), Enter with a velocity
/// typed always adds the shot (U1), Tab stays inside it (A2), and the keys go to Add shot once it shows (A8).</summary>
public sealed partial class RangeModeView : UserControl
{
    RangeModeViewModel? _vm;
    // The cool-down's clock, running only while range mode is open
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Below these sizes (device-independent pixels) range mode uses its smaller type and targets.</summary>
    internal const double CompactHeight = 860, CompactWidth = 1240, TinyHeight = 640, TinyWidth = 1100;

    /// <summary>Below this height the keys lie 4 × 3 (three rows), so they keep their size with the stop banner up.</summary>
    internal const double WideKeysHeight = 720;

    public RangeModeView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Bubble);
        _clock.Tick += (_, _) => _vm?.Tick();
        DetachedFromVisualTree += (_, _) => _clock.Stop();
        // Enter with a velocity typed adds the shot before a focused sign button sees it (it pressed the
        // button again, which took the ejector mark off the shot); Space still presses the focused button
        AddHandler(KeyDownEvent, OnEnterFirst, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) _vm.PropertyChanged -= OnChanged;
            _vm = DataContext as RangeModeViewModel;
            if (_vm != null) _vm.PropertyChanged += OnChanged;
            ApplyTheme();
        };
        SizeChanged += (_, e) => Fit(e.NewSize);
        // the keys fill the room left; below their least height they scroll
        KeysScroll.SizeChanged += (_, e) => Keys.MinHeight = Math.Max(0, e.NewSize.Height - Keys.Margin.Top - Keys.Margin.Bottom);
        // Undo never takes more than its share of the row from Add shot (a long word in a narrow window)
        Keypad.SizeChanged += (_, e) => UndoButton.MaxWidth = Math.Max(0, e.NewSize.Width * 0.5);
        LayKeys(tiny: false);
    }

    /// <summary>The size class for a window: "tiny" at the least windows, "compact" on a laptop screen, else none.</summary>
    internal static string SizeOf(Size s) =>
        s.Height < TinyHeight || s.Width < TinyWidth ? "tiny" : s.Height < CompactHeight || s.Width < CompactWidth ? "compact" : "";

    void Fit(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        string c = SizeOf(size);
        Root.Classes.Set("tiny", c == "tiny");
        Root.Classes.Set("compact", c == "compact");
        Frame.Margin = c switch { "tiny" => new Thickness(12, 8, 12, 8), "compact" => new Thickness(18, 10, 18, 10), _ => new Thickness(22, 16, 22, 14) };
        var gap = c switch { "tiny" => 6.0, "compact" => 8.0, _ => 12.0 };
        TabsRow.Margin = Banners.Margin = Middle.Margin = new Thickness(0, gap, 0, 0);
        Footer.Margin = new Thickness(0, c == "" ? 10 : gap, 0, 0);
        LayKeys(c == "tiny" || size.Height < WideKeysHeight);
    }

    // the keys as a phone has them (3 × 4); on a low window 4 × 3, so all twelve keep their size with Add shot below
    static readonly (int Row, int Col)[] WideAt = [(0, 0), (0, 1), (0, 2), (1, 0), (1, 1), (1, 2), (2, 0), (2, 1), (2, 2), (1, 3), (2, 3), (0, 3)];   // 7 8 9 back / 4 5 6 . / 1 2 3 0
    bool? _tinyKeys;

    void LayKeys(bool tiny)
    {
        if (_tinyKeys == tiny) return;
        _tinyKeys = tiny;
        Keys.ColumnDefinitions = new ColumnDefinitions(tiny ? "*,*,*,*" : "*,*,*");
        Keys.RowDefinitions = new RowDefinitions(tiny ? "*,*,*" : "*,*,*,*");
        for (int i = 0; i < Keys.Children.Count; i++)
        {
            var key = Keys.Children[i];
            var (row, col) = tiny ? WideAt[i] : (i / 3, i % 3);   // 7 8 9 / 4 5 6 / 1 2 3 / . 0 back
            Grid.SetRow(key, row);
            Grid.SetColumn(key, col);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // The keys go to Add shot once the screen shows (the first time it is built hidden, then shown),
        // with the ring when it was opened from the keyboard
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>()) FocusEntrySoon();
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RangeModeViewModel.Sunlight)) ApplyTheme();
        else if (e.PropertyName == nameof(RangeModeViewModel.IsOpen))
        {
            if (_vm is { IsOpen: true })
            {
                _clock.Start();   // The cool-down's clock
                FocusEntrySoon();
            }
            else _clock.Stop();
        }
    }

    void FocusEntrySoon() => Dispatcher.UIThread.Post(() =>
    {
        if (_vm is { IsOpen: true } && IsEffectivelyVisible && EnterButton.IsEffectivelyVisible) EnterButton.Focus(SheetFocus.ShowMethod(this));
    }, DispatcherPriority.Input);

    // null follows the window's own theme
    void ApplyTheme()
    {
        Scope.RequestedThemeVariant = _vm is { Sunlight: true } ? Ogive.Design.Palette.SunlightVariant : null;
        Root.Classes.Set("sun", _vm is { Sunlight: true });
    }

    void OnEnterFirst(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Handled || e.KeyModifiers != KeyModifiers.None || _vm is not { IsOpen: true } vm || vm.Entry.Trim().Length == 0) return;
        vm.Enter();
        e.Handled = true;
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (_vm is not { IsOpen: true } vm || e.Handled || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != KeyModifiers.None) return;
        if ((e.KeyModifiers & KeyModifiers.Alt) != KeyModifiers.None)
        {
            // only a number pad's or pedal's key (Hands-free range) is held with Alt
            if (vm.Press(Ogive.Features.RangeHands.RangeHandsView.KeyName(e.Key), Ogive.Features.RangeHands.RangeHandsView.ModsOf(e.KeyModifiers))) e.Handled = true;
            return;
        }
        string? digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9 when e.KeyModifiers == KeyModifiers.None => ((int)(e.Key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(e.Key - Key.NumPad0)).ToString(),
            Key.OemPeriod or Key.OemComma or Key.Decimal => vm.DecimalKey,
            _ => null,
        };
        if (digit != null) { vm.Key(digit); e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.Back: vm.Back(); e.Handled = true; break;
            case Key.Delete: vm.ClearEntry(); e.Handled = true; break;
            // Enter with nothing typed presses the focused button (a sign, a tab); on the keypad it adds the shot
            case Key.Enter when FocusIsKeypad(): vm.Enter(); e.Handled = true; break;
            case Key.Enter: break;
            // A key the Hands-free range sheet gave an action (a number pad's + − * /, a foot pedal)
            case var k when vm.Press(Ogive.Features.RangeHands.RangeHandsView.KeyName(k), Ogive.Features.RangeHands.RangeHandsView.ModsOf(e.KeyModifiers)): e.Handled = true; break;
            case Key.PageDown: vm.NextString(); e.Handled = true; break;
            case Key.PageUp: vm.PrevString(); e.Handled = true; break;
        }
    }

    bool FocusIsKeypad() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Button b || ReferenceEquals(b, EnterButton) || b.Classes.Contains("key");
}
