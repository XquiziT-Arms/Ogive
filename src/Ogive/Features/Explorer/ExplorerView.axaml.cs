using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Ogive.Features.Explorer;

public sealed partial class ExplorerView : UserControl
{
    public ExplorerView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as ExplorerViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // the ceiling is written when its box is left (one undo step)
        CeilingBox.AddHandler(LostFocusEvent, (_, _) => (DataContext as ExplorerViewModel)?.Commit(), RoutingStrategies.Bubble);
        // and when Enter is pressed in it (as the seek target box and the Distribution ceiling)
        CeilingText.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is ExplorerViewModel vm) { vm.Commit(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        // Enter on a row of the finder opens it as a new load, as its + button does (the row with the keys,
        // which Tab into the list does not select)
        Table.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Enter || DataContext is not ExplorerViewModel vm) return;
            var row = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as FinderLine ?? Table.SelectedItem as FinderLine;
            if (row == null) return;
            vm.OpenRow(row);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);   // before the list takes Enter for its selection
    }
}
