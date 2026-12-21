using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Features.Canvas;

/// <summary>The canvas laid out the user's way: the result tiles picked and ordered, the
/// panels ordered and hidden, the inspector hidden or on the right. Today's layout leaves the XAML exactly as it is.</summary>
public sealed partial class CanvasView
{
    ShellViewModel? _layoutShell;
    CanvasLayout? _arranged;   // null: the XAML as written (today's layout, never changed)
    readonly List<Border> _extraCards = [];
    readonly List<Grid> _heroLines = [];   // The tile lines when the cards take two

    /// <summary>The layout the canvas shows now (tests).</summary>
    public CanvasLayout Arranged => _arranged ?? CanvasLayout.Today;

    void FollowLayout()
    {
        DataContextChanged += (_, _) => Listen();
        AttachedToVisualTree += (_, _) => Listen();
        DetachedFromVisualTree += (_, _) => Listen(stop: true);
    }

    void Listen(bool stop = false)
    {
        if (_layoutShell != null) _layoutShell.PropertyChanged -= OnLayoutChanged;
        _layoutShell = stop ? null : DataContext as ShellViewModel;
        if (_layoutShell == null) return;
        _layoutShell.PropertyChanged += OnLayoutChanged;
        Arrange(_layoutShell.CanvasLayout);
    }

    void OnLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CanvasLayout) && sender is ShellViewModel shell) Arrange(shell.CanvasLayout);
    }

    /// <summary>Lays the canvas out after <paramref name="layout"/>.</summary>
    public void Arrange(CanvasLayout layout)
    {
        if (_arranged == null ? layout.IsToday : _arranged.Same(layout)) return;
        _arranged = layout;
        ArrangeTiles(layout.Tiles);
        ArrangePanels(layout);
        ArrangeInspector(layout);
    }

    // the tiles: one card for velocity and one for pressure, the small tiles side by side in a card while they stand
    // together (as fill, burnt and time do on today's canvas); more than three cards go on two lines
    void ArrangeTiles(IReadOnlyList<string> tiles)
    {
        HeroRow.Children.Clear();
        HeroRow.RowDefinitions.Clear();
        foreach (var line in _heroLines) line.Children.Clear();
        StatsGrid.Children.Clear();
        foreach (var extra in _extraCards) (extra.Child as Grid)?.Children.Clear();
        var cards = ResultTiles.Cards(tiles);
        int perLine = cards.Count > 3 ? (cards.Count + 1) / 2 : Math.Max(1, cards.Count);
        int lines = (cards.Count + perLine - 1) / perLine;
        var columns = new List<List<string>>();
        int extras = 0;
        bool statsUsed = false;
        for (int i = 0; i < cards.Count; i++)
        {
            int at = i / perLine, col = i % perLine;
            if (columns.Count == at) columns.Add([]);
            if (col > 0) columns[at].Add("16");
            columns[at].Add(cards[i].Weight.ToString("0.###", CultureInfo.InvariantCulture) + "*");
            Control card;
            if (!cards[i].IsSmall) card = cards[i].Tiles[0] == ResultTiles.Velocity ? VelocityCard : PressureCard;
            else
            {
                Grid inner;
                if (!statsUsed) { statsUsed = true; card = StatsCard; inner = StatsGrid; }
                else
                {
                    if (extras == _extraCards.Count) _extraCards.Add(new Border { Classes = { "card" }, Padding = new Thickness(18, 16, 18, 16), Child = new Grid() });
                    var b = _extraCards[extras++];
                    card = b;
                    inner = (Grid)b.Child!;
                }
                var small = cards[i].Tiles;
                inner.ColumnDefinitions = new ColumnDefinitions(string.Join(",16,", Enumerable.Repeat("*", small.Count)));
                for (int k = 0; k < small.Count; k++)
                {
                    var tile = Tile(small[k]);
                    Grid.SetColumn(tile, 2 * k);
                    inner.Children.Add(tile);
                }
            }
            Grid.SetColumn(card, 2 * col);
            (lines == 1 ? HeroRow : HeroLine(at)).Children.Add(card);
        }
        if (lines <= 1)
        {
            HeroRow.ColumnDefinitions = new ColumnDefinitions(string.Join(",", columns.Count > 0 ? columns[0] : ["*"]));
            return;
        }
        HeroRow.ColumnDefinitions = new ColumnDefinitions("*");
        HeroRow.RowDefinitions = new RowDefinitions(string.Join(",16,", Enumerable.Repeat("Auto", lines)));
        for (int l = 0; l < lines; l++)
        {
            var line = HeroLine(l);
            line.ColumnDefinitions = new ColumnDefinitions(string.Join(",", columns[l]));
            Grid.SetRow(line, 2 * l);
            HeroRow.Children.Add(line);
        }
    }

    Grid HeroLine(int i)
    {
        while (_heroLines.Count <= i) _heroLines.Add(new Grid());
        return _heroLines[i];
    }

    Control Tile(string id)
    {
        Control tile = id switch
        {
            ResultTiles.Fill => FillTile,
            ResultTiles.Burnt => BurntTile,
            ResultTiles.Efficiency => EfficiencyTile,
            ResultTiles.Outflow => OutflowTile,
            ResultTiles.Spin => SpinTile,
            ResultTiles.Recoil => RecoilTile,
            ResultTiles.Factors => FactorsTile,
            _ => TimeTile,
        };
        // An extra tile waits in SpareTiles until it is first shown; a control has one parent at a time
        if (tile.Parent is Panel spare) spare.Children.Remove(tile);
        return tile;
    }

    // the panels top to bottom in the user's order; the charts take the room left; the messages line stays at the foot
    void ArrangePanels(CanvasLayout layout)
    {
        var rows = new List<string>();
        bool first = true;
        for (int i = 0; i < layout.Panels.Count; i++)
        {
            string id = layout.Panels[i];
            var panel = Panel(id);
            Grid.SetRow(panel, rows.Count);
            rows.Add(id == CanvasPanels.Charts ? "*" : "Auto");
            bool shown = layout.Shows(id);
            if (id is CanvasPanels.Tiles or CanvasPanels.Charge) panel.IsVisible = shown;   // the views' row keeps its own binding
            double gap = first ? 0 : id switch { CanvasPanels.Views => 10, CanvasPanels.Charts => 8, _ => 16 };
            panel.Margin = new Thickness(0, gap, 0, 0);
            if (shown) first = false;
            if (id == CanvasPanels.Tiles) { Grid.SetRow(VerifyRow, rows.Count); rows.Add("Auto"); }   // "Not verified yet" under the numbers
        }
        if (!layout.Panels.Contains(CanvasPanels.Tiles)) { Grid.SetRow(VerifyRow, rows.Count); rows.Add("Auto"); }
        Grid.SetRow(MessageRow, rows.Count);
        rows.Add("Auto");
        ResultGrid.RowDefinitions = new RowDefinitions(string.Join(",", rows));
    }

    Control Panel(string id) => id switch
    {
        CanvasPanels.Tiles => HeroRow,
        CanvasPanels.Views => PinRow,
        CanvasPanels.Charts => ChartsRow,
        _ => ChargeCard,
    };

    // the inspector: shown on the left as today, on the right, or not at all (the result then takes the width)
    void ArrangeInspector(CanvasLayout layout)
    {
        bool shown = layout.Shows(CanvasPanels.Inspector), right = layout.InspectorRight;
        InspectorPane.IsVisible = shown;
        CanvasRoot.ColumnDefinitions = new ColumnDefinitions(!shown ? "0,*" : right ? "*,324" : "324,*");
        Grid.SetColumn(InspectorPane, right && shown ? 1 : 0);
        Grid.SetColumn(ResultGrid, right && shown ? 0 : 1);
        InspectorPane.BorderThickness = right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
    }
}
