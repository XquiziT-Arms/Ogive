using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Ogive.Features.Bnp1List;

public sealed partial class Bnp1ListView : UserControl
{
    public Bnp1ListView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => Vm?.Close();
        List.DoubleTapped += (_, e) => { if ((e.Source as Avalonia.Visual)?.FindAncestorOfType<TextBox>(true) is null) Vm?.Choose(); };
        Box.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: Vm?.Move(1); e.Handled = true; break;
                case Key.Up: Vm?.Move(-1); e.Handled = true; break;
                case Key.Enter: Vm?.Choose(); e.Handled = true; break;
            }
        };
        // In a row's Ba, name or note box Enter saves what was typed (as leaving the box does) and Escape puts the shown text back;
        // neither reaches the list (Enter would pick the powder) or the sheet (Escape would close it)
        List.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Source is TextBox { DataContext: Bnp1ListRow row } box)
            {
                if (e.Key == Key.Enter)
                {
                    BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty)?.UpdateSource();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    box.Text = box.Name switch { "NameBox" => row.LineText, "NoteBox" => row.NoteText, _ => row.BaText };
                    e.Handled = true;
                }
                return;
            }
            if (e.Key == Key.Enter && e.Source is not ComboBox) { Vm?.Choose(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        List.SelectionChanged += (_, _) =>
        {
            if (Vm is { } vm) vm.Picked = List.SelectedItems?.OfType<Bnp1ListRow>().ToList() ?? [];
        };
        // the heads stand over their columns with and without the list's scroll bar, which takes its width from the rows only
        List.LayoutUpdated += (_, _) =>
        {
            if (List.FindDescendantOfType<ScrollViewer>() is not { Viewport.Width: > 0 } scroll) return;
            double right = 29 + Math.Max(0, scroll.Bounds.Width - scroll.Viewport.Width);
            if (Math.Abs(Heads.Margin.Right - right) > 0.5) Heads.Margin = new Avalonia.Thickness(40, 4, right, 6);
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => Box.Focus(), DispatcherPriority.Input);
        };
    }

    Bnp1ListViewModel? Vm => DataContext as Bnp1ListViewModel;
}
