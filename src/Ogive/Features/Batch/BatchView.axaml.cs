using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Controls;

namespace Ogive.Features.Batch;

public sealed partial class BatchView : UserControl
{
    public BatchView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as BatchViewModel)?.Close();
        SheetFocus.FocusFirstOnShow(this);
        // Run turns off while a run goes, Cancel hides when it ends and Delete recipe turns
        // off with the recipe: the keys go to Cancel, Run or the recipe list rather than to the window behind
        SheetFocus.Rehome(this, lost =>
            ReferenceEquals(lost, RunButton) ? SheetFocus.FirstLive(CancelButton, RecipeBox)
            : ReferenceEquals(lost, CancelButton) ? SheetFocus.FirstLive(RunButton, RecipeBox)
            : ReferenceEquals(lost, DeleteRecipeButton) ? SheetFocus.FirstLive(RecipeBox)
            : lost.DataContext is BatchLine ? SheetFocus.FirstLive(Row(0), RunButton, RecipeBox)
            : SheetFocus.FirstLive(RunButton, RecipeBox));
        // The results table by keyboard
        Rows.AddHandler(KeyDownEvent, OnRowKey, Avalonia.Interactivity.RoutingStrategies.Bubble);
        Rows.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is Control { DataContext: BatchLine line }) { RowText.Text = line.Spoken; RowText.IsVisible = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Bubble);
        Rows.AddHandler(LostFocusEvent, (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not Control { DataContext: BatchLine } now || !Rows.IsVisualAncestorOf(now))
                RowText.IsVisible = false;
        }), Avalonia.Interactivity.RoutingStrategies.Bubble);
    }

    /// <summary>The row of the results table at <paramref name="i"/>, as the control that takes the keys.</summary>
    internal Control? Row(int i)
    {
        if (i < 0 || i >= Rows.ItemCount) return null;
        // The rows are virtual: a row out of view has no control until it is brought into view
        if (Rows.ContainerFromIndex(i) == null) Rows.ScrollIntoView(i);
        return Rows.ContainerFromIndex(i) is { } c
            ? c as Border ?? c.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("batchrow"))
            : null;
    }

    void OnRowKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not Control { DataContext: BatchLine line } || e.KeyModifiers != KeyModifiers.None) return;
        int at = DataContext is BatchViewModel vm ? vm.Lines.IndexOf(line) : -1;
        int count = Rows.ItemCount;
        int to = e.Key switch
        {
            Key.Down => Math.Min(count - 1, at + 1),
            Key.Up => Math.Max(0, at - 1),
            Key.Home => 0,
            Key.End => count - 1,
            Key.PageDown => Math.Min(count - 1, at + 10),
            Key.PageUp => Math.Max(0, at - 10),
            _ => -1,
        };
        if (to >= 0)
        {
            if (to != at && Row(to) is { } row)
            {
                // the row is brought into view up and down only: the columns stay scrolled where they were
                double keep = TableScroll.Offset.X;
                row.Focus(NavigationMethod.Directional);
                TableScroll.Offset = TableScroll.Offset.WithX(keep);
            }
            e.Handled = true;
            return;
        }
        double x = TableScroll.Offset.X, room = Math.Max(0, TableScroll.Extent.Width - TableScroll.Viewport.Width);
        double? next = e.Key switch
        {
            Key.Right => Math.Min(room, x + BatchViewModel.CellWidth),
            Key.Left => Math.Max(0, x - BatchViewModel.CellWidth),
            _ => null,
        };
        if (next is { } nx)
        {
            TableScroll.Offset = TableScroll.Offset.WithX(nx);
            e.Handled = true;
        }
    }
}
