using Avalonia.Controls;

namespace Ogive.Features.Season;

/// <summary>The season summary sheet. A click on the scrim closes it.</summary>
public sealed partial class SeasonView : UserControl
{
    public SeasonView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as SeasonViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // While the summary is worked out Cancel is the only button that takes the keys; when the
        // work ends it hides, and the keys go to Refresh (enabled again) rather than out of the sheet
        Ogive.Controls.SheetFocus.HandOnHide(SeasonCancel, SeasonRefresh);
    }
}
