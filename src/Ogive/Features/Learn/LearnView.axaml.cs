using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Learn;

public sealed partial class LearnView : UserControl
{
    LearnViewModel? _vm;

    public LearnView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as LearnViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        DataContextChanged += (_, _) =>
        {
            if (_vm != null) { _vm.ShowEntry -= Bring; _vm.FocusSearch -= FocusSearch; _vm.ShowBlock -= ShowBlock; }
            _vm = DataContext as LearnViewModel;
            if (_vm != null) { _vm.ShowEntry += Bring; _vm.FocusSearch += FocusSearch; _vm.ShowBlock += ShowBlock; }
        };
        // Enter in the search box opens the first hit, Down goes to the hits; Up and Down step through them
        HelpSearchBox.AddHandler(KeyDownEvent, OnSearchKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        HitList.AddHandler(KeyDownEvent, OnHitKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Brings the glossary entry an input's tip or card opened into sight, once its list is laid out.</summary>
    void Bring(GlossLine line) => Dispatcher.UIThread.Post(() =>
    {
        if (GlossList.ContainerFromItem(line) is Control c) { c.BringIntoView(); c.Focus(); }
    }, DispatcherPriority.Background);

    /// <summary>Ctrl+F (⌘F) or the palette's line: the keys go to the search box, its words selected.</summary>
    void FocusSearch() => Dispatcher.UIThread.Post(() =>
    {
        HelpSearchBox.Focus(NavigationMethod.Tab);
        HelpSearchBox.SelectAll();
    }, DispatcherPriority.Background);

    /// <summary>The paragraph a hit opened brought into sight (-1, or a glossary entry: the page's top).</summary>
    void ShowBlock(int block) => Dispatcher.UIThread.Post(() =>
    {
        if (block >= 0 && ParagraphList.ContainerFromIndex(block) is Control c) c.BringIntoView();
        else PageScroll.Offset = new Vector(PageScroll.Offset.X, 0);
    }, DispatcherPriority.Background);

    Button? HitButton(int i) => HitList.ContainerFromIndex(i) is Control c ? c as Button ?? c.FindDescendantOfType<Button>() : null;

    void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Enter) { if (_vm.OpenFirstHit()) e.Handled = true; }
        else if (e.Key == Key.Down && _vm.Hits.Count > 0)
        {
            HitButton(0)?.BringIntoView();
            HitButton(0)?.Focus(NavigationMethod.Directional);
            e.Handled = true;
        }
    }

    void OnHitKey(object? sender, KeyEventArgs e)
    {
        if (_vm == null || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down)) return;
        int at = -1;
        for (int i = 0; i < _vm.Hits.Count; i++)
            if (HitButton(i) is { IsKeyboardFocusWithin: true }) { at = i; break; }
        if (at < 0) return;
        int to = at + (e.Key == Key.Down ? 1 : -1);
        if (to < 0) HelpSearchBox.Focus(NavigationMethod.Directional);
        else if (to < _vm.Hits.Count && HitButton(to) is { } b) { b.BringIntoView(); b.Focus(NavigationMethod.Directional); }
        e.Handled = true;
    }
}
