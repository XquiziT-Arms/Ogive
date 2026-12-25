using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Shell;

public sealed partial class MainWindow : Window, IShellHost
{
    static FilePickerFileType LoadFiles => new(Loc.T("Shell.LoadFiles")) { Patterns = GrtLoadFile.Extensions.Select(x => "*" + x).ToArray() };
    bool _closing;
    TabViewModel? _pressedTab;
    Point _pressedAt;
    bool _draggingTab;

    /// <summary>The title bar to lay out: null for this system's own; "windows" or "mac" lays out that system's bar
    /// anywhere (the fit checks on a Mac: Windows' caption buttons take 150 of the bar's width, which cut the search
    /// box's words in 25 languages on Windows while the Mac's check passed).</summary>
    public static string? Chrome { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
        FollowScaling();   // A move to a screen with another scale
        BarGrid.LayoutUpdated += (_, _) => FitBar();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(ModelPanel);
        // Kolbe's options go with Kolbe's model; one that had the keys gives them to Gordon's
        ModelOptions.AddHandler(LostFocusEvent, (_, _) =>
        {
            if (!ModelOptions.IsVisible && Shell is { ModelOpen: true }) ModelGordon.Focus(Ogive.Controls.SheetFocus.ShowMethod(this));
        });
        string chrome = Chrome ?? (OperatingSystem.IsMacOS() ? "mac" : OperatingSystem.IsWindows() ? "windows" : "");
        if (chrome == "mac")
        {
            // the bar is the title bar: room for the traffic lights, and it drags the window
            _titleBar = chrome;
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = BarHeight;
            Lights.Width = 70;
            ModelCard.Margin = new Thickness(84, 52, 0, 0);
            TopBar.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        }
        else if (chrome == "windows") UseWindowsTitleBar();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // "?" sits on a different key in most layouts, so the typed character opens the sheet as well
        AddHandler(TextInputEvent, (_, e) =>
        {
            if (e.Text != "?" || Shell is not { ConfirmOpen: false } shell || FocusManager?.GetFocusedElement() is TextBox) return;
            if (Environment.TickCount64 - _sheetAt < 300) return;
            ToggleSheet(shell);
            e.Handled = true;
        });
        // text the controls draw themselves (chart labels) is drawn again in a new language
        Action redraw = () => { foreach (var v in this.GetVisualDescendants()) v.InvalidateVisual(); };
        Loc.Changed += redraw;
        Closed += (_, _) => Loc.Changed -= redraw;
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { if (Shell is { } s) { s.DropOpen = false; s.DropImport = false; } });
        AddHandler(DragDrop.DropEvent, OnDrop);
        TabStrip.AddHandler(PointerPressedEvent, OnTabPressed, RoutingStrategies.Tunnel);
        TabStrip.AddHandler(PointerMovedEvent, OnTabMoved, RoutingStrategies.Tunnel);
        TabStrip.AddHandler(PointerReleasedEvent, OnTabReleased, RoutingStrategies.Tunnel);
        TabStrip.PointerCaptureLost += (_, _) => EndTabDrag();
        ModelScrim.PointerPressed += (_, _) => { if (Shell is { } s) s.ModelOpen = false; };
        // The message waits while the pointer is on it or the window is in the background
        // (moved onto it, not merely lying where it came up; a click sends it away)
        ToastBox.PointerMoved += (_, _) => { _onToast = true; HoldToast(); };
        ToastBox.PointerPressed += (_, e) => { _onToast = false; Shell?.CloseToast(); e.Handled = true; };
        ToastBox.PointerExited += (_, _) => { _onToast = false; HoldToast(); };
        Activated += (_, _) => HoldToast();
        Deactivated += (_, _) => HoldToast();
        SizeChanged += (_, _) => PlaceToast();
        FollowTextScale();
        Closing += OnClosing;
    }

    // ---- files dropped on the window ----

    /// <summary>The load files among what is being dragged (by extension; GMP's own list).</summary>
    static List<string> DroppedLoads(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(GrtLoadFile.IsLoadPath).ToList();

    /// <summary>The chronograph and trace files among what is dragged, when the Measured page is showing.</summary>
    List<string> DroppedImports(DragEventArgs e) =>
        Shell is { Page: Page.Measured, CanDropImport: true } or { Imports.IsOpen: true } ? Importable(e) : [];

    static List<string> Importable(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().Where(p => !GrtLoadFile.IsLoadPath(p) && MeasureImport.Droppable(p)).ToList();

    void OnDragOver(object? sender, DragEventArgs e)
    {
        bool imports = DroppedImports(e).Count > 0;
        bool any = imports || (Shell is { ConfirmOpen: false, HoldsLoadOrEntry: false, TourOpen: false } && DroppedLoads(e).Count > 0);
        e.DragEffects = any ? DragDropEffects.Copy : DragDropEffects.None;
        if (Shell is { } shell) { shell.DropImport = imports; shell.DropOpen = any; }
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        if (Shell is not { } shell) return;
        shell.DropOpen = false; shell.DropImport = false;
        // files dropped on the open Import sheet are its files now (they were ignored)
        if (shell.Imports.IsOpen && !shell.ConfirmOpen && Importable(e) is { Count: > 0 } more)
        {
            shell.Imports.Dropped(more);
            Activate();
            e.Handled = true;
            return;
        }
        if (shell.ConfirmOpen || shell.HoldsLoadOrEntry || shell.TourOpen) return;
        if (DroppedImports(e) is { Count: > 0 } imports)
        {
            shell.ImportDropped(imports);
            Activate();
            e.Handled = true;
            return;
        }
        var paths = DroppedLoads(e);
        if (paths.Count == 0)
        {
            // a chronograph file dropped away from the Measured page: say where it goes, not that it is no load
            shell.Say(shell.Session != null && Importable(e).Count > 0 ? Loc.F("Import.OnMeasured", Loc.T("Measure.Measured")) : Loc.T("Shell.ThatIsntALoadFile"));
            return;
        }
        shell.OpenPaths(paths);
        Activate();
        e.Handled = true;
    }

    // ---- the tab strip: press shows a tab, dragging it sideways moves it, middle-click closes it ----

    static TabViewModel? TabAt(object? source)
    {
        for (var v = source as Visual; v != null; v = v.GetVisualParent())
        {
            if (v is Button) return null;
            if (v is Border { DataContext: TabViewModel tab } b && b.Classes.Contains("tab")) return tab;
        }
        return null;
    }

    void OnTabPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Shell is not { } shell || TabAt(e.Source) is not { } tab) return;
        var props = e.GetCurrentPoint(TabStrip).Properties;
        if (props.IsMiddleButtonPressed) { _ = shell.CloseTabAsync(tab); e.Handled = true; return; }
        if (!props.IsLeftButtonPressed) return;
        shell.Activate(tab, shell.Page == Page.Library ? Page.Canvas : null);
        _pressedTab = tab;
        _pressedAt = e.GetPosition(TabStrip);
        e.Pointer.Capture(TabStrip);
        e.Handled = true;
    }

    void OnTabMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedTab is not { } tab || Shell is not { } shell) return;
        var at = e.GetPosition(TabItems);
        if (!_draggingTab && Math.Abs(e.GetPosition(TabStrip).X - _pressedAt.X) < 8) return;
        if (!_draggingTab) { _draggingTab = true; SetDragging(tab, true); }
        // the place whose middle the pointer has passed
        int to = 0;
        for (int i = 0; i < shell.Tabs.Count; i++)
            if (TabItems.ContainerFromIndex(i) is { } c && at.X > c.Bounds.X + c.Bounds.Width / 2) to = i;
        int from = shell.Tabs.IndexOf(tab);
        if (TabItems.ContainerFromIndex(to) is { } target && to != from
            && (to > from ? at.X > target.Bounds.Right - Math.Min(target.Bounds.Width, WidthOf(from)) : at.X < target.Bounds.X + Math.Min(target.Bounds.Width, WidthOf(from))))
        {
            shell.MoveTab(tab, to);
            SetDragging(tab, true);
        }
        e.Handled = true;
    }

    double WidthOf(int index) => TabItems.ContainerFromIndex(index)?.Bounds.Width ?? 0;

    void OnTabReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressedTab == null) return;
        e.Pointer.Capture(null);
        EndTabDrag();
        e.Handled = true;
    }

    void EndTabDrag()
    {
        if (_pressedTab is { } tab) SetDragging(tab, false);
        _pressedTab = null;
        _draggingTab = false;
    }

    void SetDragging(TabViewModel tab, bool on)
    {
        if (Shell is not { } shell) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            int i = shell.Tabs.IndexOf(tab);
            if (i >= 0 && TabItems.ContainerFromIndex(i) is { } c && c.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("tab")) is { } border)
                border.Classes.Set("dragging", on && _draggingTab);
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Windows: the top bar is the title bar, as on the Mac. The client area runs to the top edge and the
    /// system keeps the frame, so resize edges, snap, shake and double-click to maximise are the system's own. The
    /// bar's height is given in device-independent units: Avalonia multiplies it by the monitor's scaling, so it is
    /// right at 100 %, 150 % and when the window moves between monitors. The window draws minimise, maximise and
    /// close at the right of the bar (they report as the real buttons, so Windows 11's snap layouts show on
    /// maximise); the bar leaves room for them. Buttons in the bar are marked as ours so they still take clicks.</summary>
    void UseWindowsTitleBar()
    {
        const double captionButton = 46;
        _titleBar = "windows";
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = BarHeight;
        Resources["CaptionButtonWidth"] = captionButton;
        Resources["CaptionButtonHeight"] = BarHeight;
        if (Application.Current is { } app)
        {
            app.Resources["CaptionButtonWidth"] = captionButton;
            app.Resources["CaptionButtonHeight"] = BarHeight;
        }
        BarGrid.Margin = new Thickness(14, 0, 0, 0);
        CaptionRoom.Width = 3 * captionButton + 2 * 2 + 8;
        // Avalonia 12 draws a fourth caption button, full screen, to the left of
        // minimise; it covered About, and full screen had no way back. The button is hidden (F11 and Esc do full
        // screen instead, as in Windows' own apps) and the bar's room is measured from the buttons actually drawn.
        LayoutUpdated += (_, _) => FitCaption(captionButton);
        WindowDecorationProperties.SetElementRole(TopBar, WindowDecorationsElementRole.TitleBar);
        foreach (var button in TopBar.GetLogicalDescendants().OfType<Button>())
            WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
    }

    /// <summary>The top bar's height in its own (scaled) units, as laid out in <c>Root</c>'s first row.</summary>
    const double BarHeight = 48;

    /// <summary>The title bar laid out: "windows", "mac" or empty (the system's own).</summary>
    string _titleBar = "";

    /// <summary>The height the system's title bar (its drag and caption-button area) and Windows' caption buttons
    /// take: the bar as drawn. The bar is in the scaled content, so below the least window (drawn at about 76 %) it is
    /// about 36.6 high; at 48 the caption buttons hung over the right end of the tab strip and took its clicks. It
    /// never grows above 48 with a larger text size, as before. Whole units, so a drag of the window's edge changes it
    /// (and the app's resources) only now and then.</summary>
    public static double TitleBarHeight(double scale) => Math.Floor(BarHeight * Math.Clamp(scale, 0.01, 1));

    /// <summary>Fits the system's title bar to the bar as drawn (<see cref="TitleBarHeight"/>).</summary>
    void FitTitleBar()
    {
        if (_titleBar.Length == 0) return;
        double h = TitleBarHeight(_scale);
        if (Math.Abs(ExtendClientAreaTitleBarHeightHint - h) > 0.01) ExtendClientAreaTitleBarHeightHint = h;
        if (_titleBar != "windows" || Resources.TryGetValue("CaptionButtonHeight", out var was) && was is double d && Math.Abs(d - h) < 0.01) return;
        Resources["CaptionButtonHeight"] = h;
        if (Application.Current is { } app) app.Resources["CaptionButtonHeight"] = h;
    }

    WindowState _beforeF11 = WindowState.Normal;

    /// <summary>F11 or Esc leaves full screen: to the state before range mode's full screen when range mode put it
    /// there, else to the state before F11.</summary>
    void LeaveFullScreen()
    {
        var was = _beforeFullScreen ?? _beforeF11;
        _beforeFullScreen = null;
        WindowState = was == WindowState.FullScreen ? WindowState.Normal : was;
    }

    /// <summary>The caption buttons the window draws (Windows): the full-screen one hidden, and the bar's room set from
    /// the left edge of the leftmost one still shown, so no caption button ever sits over a button of ours.</summary>
    void FitCaption(double captionButton)
    {
        Visual root = this;
        while (root.GetVisualParent() is { } up) root = up;
        double left = double.NaN;
        foreach (var b in Decorations(root, Content as Visual).OfType<Button>())
        {
            if (b.Name == "PART_FullScreenButton") { if (b.IsVisible) b.IsVisible = false; continue; }
            if (b.Name is not ("PART_MinimizeButton" or "PART_MaximizeButton" or "PART_CloseButton") || !b.IsEffectivelyVisible) continue;
            if (b.TranslatePoint(new Point(0, 0), this) is { } at && (double.IsNaN(left) || at.X < left)) left = at.X;
        }
        if (WindowState == WindowState.FullScreen) left = double.NaN;   // the bar shows no caption buttons then
        double room = double.IsNaN(left) ? (WindowState == WindowState.FullScreen ? 0 : 3 * captionButton + 2 * 2 + 8)
                                         : Math.Max(0, Bounds.Width - left) / _scale + 8;   // The bar is drawn scaled
        room = Math.Round(room);
        if (Math.Abs(CaptionRoom.Width - room) > 0.5) CaptionRoom.Width = room;
    }

    /// <summary>The visuals around the window's own content (its content is skipped: it is large, and holds no
    /// caption buttons).</summary>
    static IEnumerable<Visual> Decorations(Visual v, Visual? skip)
    {
        foreach (var child in v.GetVisualChildren())
        {
            if (ReferenceEquals(child, skip)) continue;
            yield return child;
            foreach (var d in Decorations(child, skip)) yield return d;
        }
    }

    double _searchKeyWidth;

    /// <summary>The search box is sized from its measured words, so they are never cut (on Windows the caption
    /// buttons left it too narrow for "Search or jump to…" in 25 languages). The places stay centred on the window when
    /// there is room; if not, they move left as far as the name and model allow, then the key chip gives up its room,
    /// and in a window too narrow even for the words the box shows its magnifier only (its tooltip and name still say
    /// what it does).</summary>
    void FitBar()
    {
        if (Places.Bounds.Width <= 0 || BarTools.Bounds.Width <= 0 || BarGrid.Bounds.Width <= 0) return;
        if (SearchKey.IsVisible && SearchKey.Bounds.Width > 0) _searchKeyWidth = SearchKey.Bounds.Width;
        var face = new Avalonia.Media.Typeface(SearchText.FontFamily, SearchText.FontStyle, SearchText.FontWeight, SearchText.FontStretch);
        double words = Math.Ceiling(new Avalonia.Media.TextFormatting.TextLayout(SearchText.Text ?? "", face, SearchText.FontSize, SearchText.Foreground).Width);
        var b = SearchButton;
        double bare = b.Padding.Left + b.Padding.Right + b.BorderThickness.Left + b.BorderThickness.Right + 14;   // the magnifier
        double text = bare + 8 + words + 1, full = text + 8 + _searchKeyWidth;
        double others = BarTools.Bounds.Width - b.Bounds.Width;
        // a narrow window (A5): when not even the magnifier fits beside the places with their words, or they would
        // reach the name, they show their icons only; decided on their width with words, so the bar does not flip
        if (!_placesNarrow) _placesWide = Places.Bounds.Width;
        double Room(double places) => BarTools.Bounds.Right - others - ((BarGrid.Bounds.Width - places) / 2 + places + 12);
        double Slack(double places) => Math.Max(0, (BarGrid.Bounds.Width - places) / 2 - (Brand.Bounds.Right + 12));
        // the ruler (each unit its own switch) counts as there while hidden, so the places go to icons before it goes
        if (UnitsButton.IsVisible && UnitsButton.Bounds.Width > 0) _unitsWidth = UnitsButton.Bounds.Width + BarTools.Spacing;
        double ruler = UnitsButton.IsVisible ? 0 : _unitsWidth;
        bool narrow = Room(_placesWide) - ruler + Slack(_placesWide) < bare
            || (BarGrid.Bounds.Width - _placesWide) / 2 < Brand.Bounds.Right + 12;   // centred, they would reach the name
        if (narrow != _placesNarrow) { NarrowPlaces(narrow); return; }
        // the least windows in the longest languages: no room for the ruler beside the bare search box; the Units
        // panel is then opened from the search box ("Choose each unit") and shows under the units switch
        double spare = Room(Places.Bounds.Width) + Slack(Places.Bounds.Width) - bare;
        bool rulerFits = UnitsButton.IsVisible ? spare >= -0.5 : spare >= _unitsWidth;
        if (rulerFits != UnitsButton.IsVisible) { UnitsButton.IsVisible = rulerFits; return; }
        double centred = (BarGrid.Bounds.Width - Places.Bounds.Width) / 2;
        double slack = Slack(Places.Bounds.Width);   // how far the places may move left
        double room = Room(Places.Bounds.Width);
        var (width, shift, showText, showKey) =
            room >= full ? (Math.Min(room, Math.Max(250, full)), 0.0, true, true)
            : room + slack >= full ? (full, full - room, true, true)
            : room + slack >= text ? (text, text - room, true, false)
            : (bare, Math.Clamp(bare - room, 0, slack), false, false);
        width = Math.Round(width);
        if (Math.Abs(width - b.Width) > 0.5) b.Width = width;
        var margin = new Thickness(0, 0, Math.Round(2 * shift), 0);
        if (Places.Margin != margin) Places.Margin = margin;
        if (SearchText.IsVisible != showText) SearchText.IsVisible = showText;
        if (SearchKey.IsVisible != showKey)
        {
            SearchKey.IsVisible = showKey;
            SearchText.Margin = showKey ? new Thickness(8, 0) : new Thickness(8, 0, 0, 0);
        }
    }

    /// <summary>How the search box fits the bar (tests): its words shown, its key chip shown, how far left the places
    /// moved from the centre.</summary>
    bool _placesNarrow;
    double _placesWide, _unitsWidth;

    /// <summary>The Units panel, from the ruler or from the search box: under the ruler, or under the units switch when
    /// the bar has no room for the ruler.</summary>
    void OpenUnitsPanel()
    {
        if (UnitsButton.Flyout is not { } panel) return;
        Control at = UnitsButton.IsEffectivelyVisible ? UnitsButton : UnitsSwitch;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => panel.ShowAt(at), Avalonia.Threading.DispatcherPriority.Input);   // after the search box has closed
    }

    /// <summary>Whether the ruler shows in the bar (tests).</summary>
    internal bool RulerShown => UnitsButton.IsVisible;
    readonly Dictionary<Button, IDisposable> _placeTips = [];

    /// <summary>The places with their icons only (their words move to the tooltip), or with their words again.</summary>
    void NarrowPlaces(bool narrow)
    {
        _placesNarrow = narrow;
        foreach (var button in Places.GetVisualDescendants().OfType<Button>())
        {
            var words = button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
            if (words == null) continue;
            words.IsVisible = !narrow;
            if (narrow && ToolTip.GetTip(button) == null) _placeTips[button] = button.Bind(ToolTip.TipProperty, words.GetObservable(TextBlock.TextProperty));
            else if (!narrow && _placeTips.Remove(button, out var tip)) tip.Dispose();
        }
    }

    /// <summary>Whether the places show their icons only (tests).</summary>
    public bool PlacesNarrow => _placesNarrow;

    public (bool Words, bool Key, double Shift) SearchFit => (SearchText.IsVisible, SearchKey.IsVisible, Places.Margin.Right / 2);

    ShellViewModel? Shell => DataContext as ShellViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // one listener on the shell shown: a new DataContext drops the old one's, which kept this window alive from it
        if (_heard != null) { _heard.PropertyChanged -= OnShellChanged; _heard.UnitsPanelAsked -= OpenUnitsPanel; }
        _heard = Shell;
        if (Shell is { } shell)
        {
            shell.Host = this;
            ApplyMotion(shell.MotionOn);
            ApplyAccess(shell.Access.Look);
            shell.PropertyChanged += OnShellChanged;
            shell.UnitsPanelAsked += OpenUnitsPanel;
            ApplyTextScale();
            shell.KeysHome = GiveKeysHome;
        }
        // One window service per shell shown; the old one's windows close with it
        if (_popOuts != null) { _popOuts.CloseAll(); _popOuts.Dispose(); _popOuts = null; }
        if (Shell is { } shown) shown.PopOuts = _popOuts = new Ogive.Features.Screens.ScreenWindows(this, shown);
    }

    Ogive.Features.Screens.ScreenWindows? _popOuts;
    /// <summary>The popped-out windows and the wall view (tests, the screenshots).</summary>
    public Ogive.Features.Screens.ScreenWindows? PopOuts => _popOuts;

    ShellViewModel? _heard;

    /// <summary>The keys to the window's anchor, the search box, when nothing live holds them (a question
    /// answered or a pick cancelled after its sheet closed); the ring only when the last press was a key.</summary>
    void GiveKeysHome() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (Shell is not { AnyOverlay: false } || FocusManager?.GetFocusedElement() is Visual { IsEffectivelyVisible: true } now && !ReferenceEquals(now, this)) return;
        SearchButton.Focus(Ogive.Controls.SheetFocus.ShowMethod(this));
    }, Avalonia.Threading.DispatcherPriority.Input);

    void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs p)
    {
        if (p.PropertyName == nameof(ShellViewModel.ConfirmOpen) && sender is ShellViewModel shell) OnConfirm(shell.ConfirmOpen);
        if (p.PropertyName == nameof(ShellViewModel.TextScale)) ApplyTextScale();
        if (p.PropertyName == nameof(ShellViewModel.ToastOpen) && Shell is { ToastOpen: false }) { _onToast = false; HoldToast(); }
        if (p.PropertyName is nameof(ShellViewModel.ToastOpen) or nameof(ShellViewModel.Toast) or nameof(ShellViewModel.SheetHoldsLoad) or nameof(ShellViewModel.ConfirmOpen))
            Avalonia.Threading.Dispatcher.UIThread.Post(PlaceToast, Avalonia.Threading.DispatcherPriority.Loaded);   // after the sheet that opened is laid out
    }

    /// <summary>2.0 access (A7): the message keeps off the sheet's card. Over an open sheet it sits in the scrim's margin
    /// under the card, else in the one above it (at the least size, 960 x 540, the cards leave 64 px above and 24 below);
    /// only when neither has room does it stay at its usual place, 28 px off the foot. Placed again on every new message,
    /// sheet and size; a message closing keeps its place, so it fades where it was.</summary>
    internal void PlaceToast()
    {
        if (Shell is not { ToastOpen: true }) return;
        double w = Root.Bounds.Width, h = Root.Bounds.Height;   // In the scaled content's own units
        if (!(w > 0) || !(h > 0)) return;
        ToastBox.Measure(new Size(w, h));
        var m = ToastBox.Margin;
        double tw = ToastBox.DesiredSize.Width - m.Left - m.Right, th = ToastBox.DesiredSize.Height - m.Top - m.Bottom;
        const double Foot = 28, Gap = 8;
        var usual = new Rect((w - tw) / 2, h - Foot - th, tw, th);
        double top = double.PositiveInfinity, bottom = double.NegativeInfinity;
        bool covers = false;
        foreach (var card in this.GetVisualDescendants().OfType<Border>())
        {
            if (!card.Classes.Contains("overlay") || !card.IsEffectivelyVisible || card.Bounds.Width <= 0 || card.TranslatePoint(default, Root) is not { } at) continue;
            var r = new Rect(at, card.Bounds.Size);
            if (r.Right <= usual.Left || r.Left >= usual.Right) continue;   // beside the message's column: no matter
            top = Math.Min(top, r.Top);
            bottom = Math.Max(bottom, r.Bottom);
            covers |= r.Intersects(usual);
        }
        if (!covers) { SetToast(VerticalAlignment.Bottom, Foot); return; }
        if (h - bottom >= th + Gap) SetToast(VerticalAlignment.Bottom, (h - bottom - th) / 2);
        else if (top >= th + Gap) SetToast(VerticalAlignment.Top, (top - th) / 2);
        else SetToast(VerticalAlignment.Bottom, Foot);
    }

    void SetToast(VerticalAlignment at, double margin)
    {
        ToastBox.VerticalAlignment = at;
        ToastBox.Margin = at == VerticalAlignment.Top ? new Thickness(0, margin, 0, 0) : new Thickness(0, 0, 0, margin);
    }

    bool _onToast;
    void HoldToast() { if (Shell is { } s) s.ToastHeld = _onToast || !IsActive; }

    IInputElement? _beforeConfirm;
    NavigationMethod _beforeConfirmHow;

    /// <summary>The question takes the keys when it opens (Cancel, never the button that goes on; the ring only when
    /// the last press was a key, U19), keeps Tab inside
    /// itself, and gives the keys back to where they were when it closes.</summary>
    void OnConfirm(bool open)
    {
        if (open)
        {
            ConfirmScroll.Offset = default;   // A long list starts at its top
            if (FocusManager?.GetFocusedElement() is { } now && !(now is Visual v && ConfirmBox.IsVisualAncestorOf(v))) { _beforeConfirm = now; _beforeConfirmHow = now is Visual n ? Ogive.Controls.SheetFocus.HowFocused(n) : NavigationMethod.Unspecified; }
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Shell is { ConfirmOpen: true }) ConfirmCancel.Focus(Ogive.Controls.SheetFocus.ShowMethod(this)); }, Avalonia.Threading.DispatcherPriority.Input);
        }
        else
        {
            var back = _beforeConfirm;
            var how = _beforeConfirmHow;
            _beforeConfirm = null;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (Shell is { ConfirmOpen: false } && back is Visual { IsEffectivelyVisible: true }) back.Focus(how); }, Avalonia.Threading.DispatcherPriority.Input);
        }
    }

    /// <summary>Whether the keys are inside the open question (tests).</summary>
    public bool ConfirmHasFocus => FocusManager?.GetFocusedElement() is Visual v && (ReferenceEquals(v, ConfirmBox) || ConfirmBox.IsVisualAncestorOf(v));

    /// <summary>Every transition in the styles hangs on this class: without it nothing animates.</summary>
    public void ApplyMotion(bool on) => Classes.Set("motion", on);

    /// <summary>The reading options hang on these classes (<c>Design/Access.axaml</c>).</summary>
    public void ApplyAccess(Features.Access.AccessLook look)
    {
        Classes.Set("easyread", look.EasyRead);
        Classes.Set("widespace", look.WideSpacing);
        Classes.Set("bigtargets", look.BigTargets);
        _popOuts?.ApplyLook();   // popped-out windows read the same way
    }

    // Full screen while it is open, then the window as it was
    WindowState? _beforeFullScreen;
    public void SetFullScreen(bool on)
    {
        if (on && _beforeFullScreen == null) { _beforeFullScreen = WindowState; WindowState = WindowState.FullScreen; }
        else if (!on && _beforeFullScreen is { } was) { _beforeFullScreen = null; WindowState = was; }
    }

    // A switch of profile; the sheet asked about unsaved work first, so the window just closes
    // and the app's Exit starts Ogive again in the other profile
    public void Restart()
    {
        Core.Profiles.ProfileSession.RestartWanted = true;
        _closing = true;
        Close();
    }

    public void ApplyTheme(bool dark)
    {
        // on the window, not the application: Avalonia's window adds a value it never removes at every change of the
        // application's theme; everything in the window, its tooltips and menus follow the window's
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    public async Task<IReadOnlyList<string>> PickOpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("Shell.OpenLoadsDialog"), AllowMultiple = true, FileTypeFilter = [LoadFiles, FilePickerFileTypes.All],
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickSaveAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Shell.SaveTheLoad"), SuggestedFileName = suggestedName, DefaultExtension = "grtload", FileTypeChoices = [LoadFiles],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveCardAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Card.Save"), SuggestedFileName = suggestedName, DefaultExtension = "pdf",
            FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }, new FilePickerFileType("PNG") { Patterns = ["*.png"] }],
        });
        return file?.TryGetLocalPath();
    }

    public void SaveCard(Features.Card.LoadCardModel card, string path, Features.Card.CardPaper paper) => Features.Card.LoadCard.Save(card, path, paper);

    public async Task<string?> PickSaveTableAsync(string suggestedName)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("Shell.ExportTheLadder"), SuggestedFileName = suggestedName, DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType(Loc.T("Shell.CommaSeparatedValues")) { Patterns = ["*.csv"] }],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickOpenFileAsync(string title, string kind, params string[] extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = extensions.Select(x => "*." + x).ToList() }, FilePickerFileTypes.All],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, string kind, params string[] extensions)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(kind) { Patterns = extensions.Select(x => "*." + x).ToList() }, FilePickerFileTypes.All],
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, params (string Kind, string Extension)[] kinds)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggestedName, DefaultExtension = kinds.Length > 0 ? kinds[0].Extension : null,
            FileTypeChoices = kinds.Select(k => new FilePickerFileType(k.Kind) { Patterns = ["*." + k.Extension] }).ToList(),
        });
        return file?.TryGetLocalPath();
    }

    public byte[]? DrawCharts(Controls.ChartModel pressure, Controls.ChartModel velocity, int width, int height) =>
        Features.Synth.SynthPicture.Draw(CardHost, pressure, velocity, width, height);

    public async Task CopyTextAsync(string text)
    {
        if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    /// <summary>The OS's quit (the Mac's Quit, Cmd+Q and the Dock; Windows log off, shut down or
    /// restart) asks as closing the window does, as GMP's App does: when there is something to ask about, the request
    /// is held (true) and the window's own close asks. Cancel leaves the window as it was; nothing is disposed here.</summary>
    public bool HoldShutdown()
    {
        if (_closing || Shell is not { MustAskToQuit: true }) return false;
        Close();
        return true;
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing || Shell is not { MustAskToQuit: true } shell) return;
        e.Cancel = true;
        if (!await shell.CanQuitAsync()) return;
        _closing = true;
        Close();
    }

    long _sheetAt;

    /// <summary>The glossary entry of the input whose hover tip is open, else of the input that has the keys;
    /// null when neither has one.</summary>
    GlossTerm? TipInput()
    {
        static GlossTerm? Of(Visual? v)
        {
            for (; v != null; v = v.GetVisualParent())
                if (v is StyledElement { DataContext: Ogive.Features.Canvas.FieldViewModel f }) return Glossary.For(f.Def);
            return null;
        }
        foreach (var c in this.GetVisualDescendants().OfType<Control>())
            if (ToolTip.GetIsOpen(c)) return Of(c);
        return Of(FocusManager?.GetFocusedElement() as Visual);
    }

    void ToggleSheet(ShellViewModel shell)
    {
        _sheetAt = Environment.TickCount64;
        if (shell.ShortcutsOpen) shell.ShortcutsOpen = false; else shell.ShowShortcuts();
    }

    async Task PastePhotoAsync(Ogive.Features.Group.GroupViewModel group)
    {
        if (Clipboard is not { } clip) return;
        (IReadOnlyList<string> Names, Func<string, Task<object?>> Read) data;
        try { data = await Grt.App.Services.ClipboardReader.OpenAsync(clip); }
        catch (Exception) { return; }   // the system could not read the clipboard: nothing to paste
        await group.PastePhotoAsync(data.Names, data.Read);
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (Shell is not { } shell) return;
        // A field being typed in takes its own Esc first (it drops the typing), so the sheet stays open
        if (e.Key == Key.Escape && FocusManager?.GetFocusedElement() is TextBox box && box.FindAncestorOfType<Ogive.Controls.ScrubField>() is { } field && field.Classes.Contains("editing")) return;
        // A command waiting for its new keys in Make it yours takes the press first
        if (shell.Yours.IsCapturing && !shell.ConfirmOpen
            && shell.Yours.CaptureKey(ShortcutKey(e.Key), e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control),
                e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
        {
            e.Handled = true;
            return;
        }
        // 2.0 access (A5): an open keyboard tip takes the Esc first; the sheet under it stays open
        if (e.Key == Key.Escape && Ogive.Controls.KeyboardTips.Dismiss(FocusManager?.GetFocusedElement())) { e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            e.Handled = shell.Escape();
            // Full screen always has a way out; Esc leaves it once nothing else is open
            if (!e.Handled && WindowState == WindowState.FullScreen) { LeaveFullScreen(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None)
        {
            if (WindowState == WindowState.FullScreen) LeaveFullScreen();
            else { _beforeF11 = WindowState; WindowState = WindowState.FullScreen; }
            e.Handled = true;
            return;
        }
        if (shell.TourOpen && !shell.ConfirmOpen)   // A question over the tour keeps the keys
        {
            // the tour takes the keys: arrows step through it and Esc ends it; Tab cycles inside its card
            // (TabNavigation="Cycle"), so Enter and Space work only the tour's own buttons
            if (e.Key == Key.Right && !shell.TourLast) shell.TourNext();
            else if (e.Key == Key.Left) shell.TourBack();
            else if (e.Key is Key.Enter or Key.Space or Key.Tab) return;
            e.Handled = true;
            return;
        }
        if (shell.Palette.IsOpen)
        {
            switch (e.Key)
            {
                case Key.Down: shell.Palette.Move(1); e.Handled = true; return;
                case Key.Up: shell.Palette.Move(-1); e.Handled = true; return;
                case Key.PageDown: shell.Palette.Move(8); e.Handled = true; return;
                case Key.PageUp: shell.Palette.Move(-8); e.Handled = true; return;
                case Key.Enter: shell.Palette.RunSelected(); e.Handled = true; return;
            }
            // The pin key stars the chosen line while the box is open (its footer shows it), and never
            // pins the variant behind the box, whether the line has a star or not
            var mod = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            var star = Ogive.Features.Palette.PaletteViewModel.StarChord;
            if (e.Key == star.Key && e.KeyModifiers == mod && !shell.ConfirmOpen)
            {
                shell.Palette.StarSelected();
                e.Handled = true;
                return;
            }
        }
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        // Ctrl+F6 gives the keys to the next Ogive window (Shift: the previous); Control on the Mac too
        if (e.Key == Key.F6 && e.KeyModifiers.HasFlag(KeyModifiers.Control) && !shell.ConfirmOpen && _popOuts is { Count: > 0 } pop)
        {
            pop.Step(this, shift);
            e.Handled = true;
            return;
        }
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        bool typing = FocusManager?.GetFocusedElement() is TextBox;
        // F1 while an input's tip shows (or an input has the keys) opens the glossary at that input's entry
        if (e.Key == Key.F1 && !shell.ConfirmOpen && !shell.HoldsLoadOrEntry && TipInput() is { } term)
        {
            shell.OpenGlossary(term.Id);
            e.Handled = true;
            return;
        }
        // F1 inside a sheet opens that sheet's help page
        if (e.Key == Key.F1 && !shell.ConfirmOpen && shell.OpenSheetHelpPage != null)
        {
            e.Handled = shell.OpenHelpFromSheet();
            return;
        }
        // Range mode covers the window; its keys are its own, and the window's (search, keys sheet, places,
        // undo of the load) do not run unseen behind it
        if (shell.RangeMode.IsOpen) return;
        if (Shortcuts.OpensSheet(e.Key, e.KeyModifiers.HasFlag(command), typing) && !shell.ConfirmOpen)
        {
            ToggleSheet(shell);
            e.Handled = true;
            return;
        }
        // Ctrl+V (⌘V) on the shot group sheet pastes a picture as the target photo; a text box keeps its own paste
        if (e.Key == Key.V && e.KeyModifiers == command && !typing && shell.Group.IsOpen
            && !(shell.ConfirmOpen || shell.Palette.IsOpen || shell.ShortcutsOpen || shell.Learn.IsOpen || shell.AboutOpen || shell.UpdateOpen))
        {
            e.Handled = true;
            _ = PastePhotoAsync(shell.Group);
            return;
        }
        // Ctrl+F (⌘F on the Mac) inside the help puts the keys in its search box,
        // inside the keyboard sheet in its filter box
        if (e.Key == Key.F && e.KeyModifiers == command && !shell.ConfirmOpen && (shell.Learn.IsOpen || shell.ShortcutsOpen))
        {
            if (shell.Learn.IsOpen) shell.SearchHelp();
            else shell.StartShortcutFilter();
            e.Handled = true;
            return;
        }
        // Ctrl+Tab is Control on the Mac too, as in every tabbed Mac app
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!e.KeyModifiers.HasFlag(command) && !control) return;
        if (shell.ConfirmOpen) return;
        // The keys are the user's own (Make it yours), laid over the defaults. A sheet that holds the load is
        // modal: only the commands that may run behind it (save, units, theme, the text size) do; while a text box has
        // the keys, only those about files, places and the text size run. Late integration: the Control-only lines of
        // the shortcut map (Ctrl+Tab, Control on the Mac too) are not the user's to change and run from the
        // command registry
        var hit = shell.Keys.Find(ShortcutKey(e.Key), shift, e.KeyModifiers.HasFlag(KeyModifiers.Alt), typing, shell.SheetHoldsLoad);
        if (hit != null)
        {
            // The pickers' keys (GMP's Ctrl+Shift+K, G, P) run the command registry's line, which
            // needs a load open
            // review, S3: through RunPressed, so the Mac menu's key equivalent for the same press does not run it again
            if (!shell.RunPressed(hit.Id, fromMenu: false)) return;
        }
        else if (Ogive.Features.Palette.CommandKeys.Find(e.Key, shift, control, e.KeyModifiers.HasFlag(command), typing, shell.SheetHoldsLoad) is { Chord.Control: true } line)
        {
            if (!shell.RunCommand(line.Id)) return;
        }
        else return;
        e.Handled = true;
    }
}
