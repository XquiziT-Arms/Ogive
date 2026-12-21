using Avalonia.Controls;
using Avalonia.Threading;

namespace Ogive.Features.Entry;

public sealed partial class EntryView : UserControl
{
    public EntryView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.GiveBack(this);
        Scrim.PointerPressed += (_, _) => (DataContext as EntryViewModel)?.Close();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
                Dispatcher.UIThread.Post(() => { NameBox.Focus(); NameBox.SelectAll(); }, DispatcherPriority.Input);
        };
    }
}
