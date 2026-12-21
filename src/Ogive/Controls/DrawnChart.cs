using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;

namespace Ogive.Controls;

/// <summary>What every chart Ogive draws itself shares. It can show its data as a table in
/// place of the drawing (its context menu, or the Accessibility page's "Charts as tables" for every chart), and a
/// screen reader hears it described in words and can walk its rows; both the table and the words are built from the
/// chart's own model (<see cref="BuildTable"/>), never written by hand. The table is made only while it is shown, so a
/// chart that shows its drawing adds nothing to the window.</summary>
public abstract class DrawnChart : Control
{
    static bool _always;

    /// <summary>The Accessibility page's switch: every chart shows its table (a chart's own choice still wins).</summary>
    public static bool TablesAlways
    {
        get => _always;
        set
        {
            if (_always == value) return;
            _always = value;
            TablesAlwaysChanged?.Invoke();
        }
    }

    public static event Action? TablesAlwaysChanged;

    bool? _own;
    bool _attached;
    Border? _panel;
    ChartTable? _table;
    object? _tableFor;
    string? _tableLang;
    readonly MenuItem _menuItem = new();
    Button? _hide;
    ScrollViewer? _scroll;

    protected DrawnChart()
    {
        _menuItem.Click += (_, _) => ShowTable = !ShowTable;
        var menu = new ContextMenu();
        menu.Items.Add(_menuItem);
        menu.Opening += (_, _) => NameMenu();
        ContextMenu = menu;
    }

    /// <summary>How the table's control had the keys when they went to the chart's menu (Shift+F10 on
    /// it); null when they are anywhere else. Its "Show as chart" takes the table away while the menu has them.</summary>
    NavigationMethod? _menuFromTable;
    NavigationMethod _tableHow;

    bool KeysInMenu() => ContextMenu is { IsOpen: true } m && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual f
        && (ReferenceEquals(f, m) || m.IsVisualAncestorOf(f) || f.FindLogicalAncestorOfType<ContextMenu>() == m);

    /// <summary>What the table and the words are built from (the chart's model): a new one builds them again.</summary>
    protected abstract object? DataKey { get; }

    /// <summary>Whether a property is part of the chart's data (its <c>Model</c>, unless the chart says otherwise).</summary>
    protected virtual bool IsData(AvaloniaProperty property) => property.Name == "Model";

    /// <summary>The chart's data as a table and in words, from its model.</summary>
    protected abstract ChartTable BuildTable();

    public ChartTable Table
    {
        get
        {
            var key = DataKey;
            if (_table == null || !Equals(_tableFor, key) || _tableLang != Loc.Language)
            {
                _tableFor = key;
                _tableLang = Loc.Language;
                try { _table = BuildTable(); }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or IndexOutOfRangeException or FormatException)
                {
                    _table = ChartTable.Empty;
                }
            }
            return _table;
        }
    }

    /// <summary>Whether the chart shows its table: its own choice, else the Accessibility page's switch.</summary>
    public bool ShowTable
    {
        get => _own ?? TablesAlways;
        set
        {
            _own = value == TablesAlways ? null : value;
            Refresh();
        }
    }

    /// <summary>The panel over the chart while its table is shown (tests look at it).</summary>
    public Control? TablePanel => _panel;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (IsData(change.Property))
        {
            if (_panel != null) Refresh(rebuild: true);
            else PeerChanged();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        TablesAlwaysChanged += OnAlways;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        TablesAlwaysChanged -= OnAlways;
        _attached = false;
        base.OnDetachedFromVisualTree(e);
    }

    void OnAlways()
    {
        if (_own == TablesAlways) _own = null;
        Refresh();
    }

    void NameMenu() => _menuItem.Header = Loc.T(ShowTable ? "Access.Table.Hide" : "Access.Table.Show");

    void Refresh(bool rebuild = false)
    {
        NameMenu();
        bool want = _attached && ShowTable;
        bool had = false;
        if (!want || rebuild)
        {
            if (_panel != null)
            {
                had = _panel.IsKeyboardFocusWithin;
                // The table going while it has the keys hands them on before it goes: to the next stop
                // after the chart (as Tab would), with the ring when the control that had them showed one; from its
                // menu, once the menu has closed and only if nothing else took them
                var menu = ContextMenu is { IsOpen: true } m ? m : null;
                var fromMenu = !want && menu != null ? _menuFromTable : null;
                bool hand = !want && (had || fromMenu != null);
                var (next, how) = hand ? NextStop(_panel) : (null, NavigationMethod.Unspecified);
                if (!had && fromMenu is { } menuHow) how = menuHow;
                VisualChildren.Remove(_panel);
                LogicalChildren.Remove(_panel);
                _panel = null;
                if (had && !want) TakeKeysAfter(next, how);
                if (hand && menu != null)
                {
                    // the menu gives the keys back to where they were when it opened, which has gone: once it has
                    // closed, they go on as above if nothing else holds them
                    void Closed(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
                    {
                        menu.Closed -= Closed;
                        Dispatcher.UIThread.Post(() =>
                        {
                            var now = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
                            if (now == null || !now.IsEffectivelyVisible || !now.IsAttachedToVisualTree() || now is TopLevel || now is MenuItem || now.FindLogicalAncestorOfType<ContextMenu>() != null)
                                TakeKeysAfter(next, how);
                        }, DispatcherPriority.Input);
                    }
                    menu.Closed += Closed;
                }
            }
        }
        if (want && _panel == null)
        {
            _panel = MakePanel(Table);
            VisualChildren.Add(_panel);
            LogicalChildren.Add(_panel);
            // new data while the keys were on the table (a box committed as Tab left it): they move to the new table's
            // button, not stay on the old one, which is gone and would take Tab nowhere
            if (had) _hide?.Focus(NavigationMethod.Tab);
        }
        PeerChanged();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>The stop Tab would go to after <paramref name="panel"/>'s last one, outside the panel; null when there is none.</summary>
    (IInputElement? Next, NavigationMethod How) NextStop(Border panel)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var how = focused is Visual v ? SheetFocus.HowFocused(v) : NavigationMethod.Unspecified;
        IInputElement? last = _scroll ?? (IInputElement?)_hide;
        if (last == null) return (null, how);
        var next = SheetFocus.TabFrom(last, NavigationDirection.Next);
        for (int i = 0; i < 2 && next is Visual nv && (ReferenceEquals(nv, panel) || panel.IsVisualAncestorOf(nv)); i++)
            next = SheetFocus.TabFrom(next, NavigationDirection.Next);
        if (next is Visual n && (ReferenceEquals(n, panel) || panel.IsVisualAncestorOf(n) || ReferenceEquals(n, this))) next = null;
        return (next, how);
    }

    /// <summary>Gives the keys to <paramref name="next"/>; with no stop after the chart, the chart takes them itself
    /// for as long as it holds them, so they are never left nowhere.</summary>
    void TakeKeysAfter(IInputElement? next, NavigationMethod how)
    {
        if (next is InputElement { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } stop && stop.Focus(how)) return;
        Focusable = true;
        void Lost(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            LostFocus -= Lost;
            Focusable = false;
        }
        LostFocus += Lost;
        if (!Focus(how)) { LostFocus -= Lost; Focusable = false; }
    }

    Border MakePanel(ChartTable t)
    {
        var hide = new Button
        {
            Content = new TextBlock { Text = Loc.T("Access.Table.Hide"), TextTrimming = TextTrimming.CharacterEllipsis },
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        hide.Classes.Add("o");
        hide.Classes.Add("chart-table-hide");
        _hide = hide;
        AutomationProperties.SetName(hide, Loc.T("Access.Table.Hide"));
        ToolTip.SetTip(hide, Loc.T("Access.Table.Hide"));
        hide.Click += (_, _) => ShowTable = false;

        var body = new StackPanel { Spacing = 8 };
        var words = new HyphenText { Text = t.Description, TextWrapping = TextWrapping.Wrap };   // The words carry the headings' soft hyphens (hu "Csúcsnyomás"), so a line that breaks there shows its hyphen
        words.Classes.Add("chart-table-words");
        body.Children.Add(words);

        if (!t.IsEmpty)
        {
            var grid = new Grid();
            for (int c = 0; c < t.Columns.Count; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            for (int r = 0; r <= t.Rows.Count; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int c = 0; c < t.Columns.Count; c++) grid.Children.Add(Cell(t.Columns[c], 0, c, head: true));
            for (int r = 0; r < t.Rows.Count; r++)
                for (int c = 0; c < t.Columns.Count && c < t.Rows[r].Count; c++)
                    grid.Children.Add(Cell(t.Rows[r][c], r + 1, c, head: false));
            body.Children.Add(grid);
        }

        // The table scrolls from the keys: Tab reaches it, it shows its ring, and the arrows, Page Up and
        // Page Down, Home and End scroll it, as the keyboard sheet's list does
        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = true,
            IsTabStop = true,
        };
        scroll.Classes.Add("chart-table-scroll");
        AutomationProperties.SetName(scroll, Loc.T("Chart.TableScroll"));
        AutomationProperties.SetHelpText(scroll, Loc.T("Keys.ListKeys"));
        scroll.KeyDown += (_, e) => { if (Ogive.Features.Shell.ShortcutsView.Scroll(scroll, e.Key, e.KeyModifiers)) e.Handled = true; };
        _scroll = scroll;
        var dock = new DockPanel();
        DockPanel.SetDock(hide, Dock.Top);
        dock.Children.Add(hide);
        dock.Children.Add(scroll);
        var panel = new Border { Child = dock };
        panel.Classes.Add("chart-table");
        AutomationProperties.SetName(panel, Loc.T("Access.Table.Name"));
        // The keys leaving the table for the chart's menu are remembered until they land elsewhere
        panel.GotFocus += (_, e) => { _menuFromTable = null; _tableHow = e.Source is Visual v ? SheetFocus.HowFocused(v) : NavigationMethod.Unspecified; };
        panel.LostFocus += (_, _) =>
        {
            var how = _tableHow;
            Dispatcher.UIThread.Post(() => _menuFromTable = KeysInMenu() ? how : null, DispatcherPriority.Input);
        };
        return panel;
    }

    static TextBlock Cell(string text, int row, int col, bool head)
    {
        var tb = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        tb.Classes.Add(head ? "chart-table-head" : "chart-table-cell");
        if (text.Length > 0) ToolTip.SetTip(tb, text);
        Grid.SetRow(tb, row);
        Grid.SetColumn(tb, col);
        return tb;
    }

    protected sealed override Size MeasureOverride(Size availableSize)
    {
        var own = MeasureChart(availableSize);
        _panel?.Measure(new Size(Fin(availableSize.Width, own.Width), Fin(availableSize.Height, own.Height)));
        return own;
    }

    static double Fin(double avail, double own) => double.IsFinite(avail) ? avail : Math.Max(own, 0);

    /// <summary>The chart's own desired size (a chart's height is mostly set where it is used: none by default).</summary>
    protected virtual Size MeasureChart(Size availableSize) => default;

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_panel != null)
        {
            _panel.Measure(finalSize);
            _panel.Arrange(new Rect(finalSize));
        }
        return finalSize;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ChartPeer(this);

    /// <summary>The table panel came or went, or the data changed: a chart with its own peer tells it here.</summary>
    protected virtual void PeerChanged()
    {
        if (ControlAutomationPeer.FromElement(this) is ChartPeer peer) peer.DataChanged();
    }

    /// <summary>The help text a screen reader hears: what was set on the chart, then its words.</summary>
    internal static string? Help(string? own, ChartTable t)
    {
        string words = t.Description;
        if (string.IsNullOrWhiteSpace(own)) return words.Length == 0 ? null : words;
        return words.Length == 0 ? own : $"{own} {words}";
    }
}

/// <summary>What a screen reader sees of a <see cref="DrawnChart"/>: a table named as the chart is, described in words
/// (its help text), whose items are its rows, each named "column: value, …". While the chart shows its table panel,
/// the panel's own controls are its children instead.</summary>
internal sealed class ChartPeer(DrawnChart owner) : ControlAutomationPeer(owner)
{
    readonly DrawnChart _chart = owner;
    List<ChartRowPeer> _rows = [];
    ChartTable? _for;

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        _chart.Table.IsEmpty ? AutomationControlType.Image : AutomationControlType.Table;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override string? GetHelpTextCore() => DrawnChart.Help(base.GetHelpTextCore(), _chart.Table);

    protected override string? GetNameCore()
    {
        string? own = base.GetNameCore();
        return string.IsNullOrWhiteSpace(own) ? _chart.Table.Words.FirstOrDefault() : own;
    }

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        if (_chart.TablePanel != null) return base.GetChildrenCore();
        var t = _chart.Table;
        if (!ReferenceEquals(_for, t))
        {
            _for = t;
            _rows = Enumerable.Range(0, t.Rows.Count).Select(i => new ChartRowPeer(_chart, this, t, i)).ToList();
        }
        return _rows;
    }

    internal void DataChanged() => InvalidateChildren();
}

/// <summary>One row of a chart's table as a screen reader sees it; it names nothing once the chart shows other data.</summary>
internal sealed class ChartRowPeer(DrawnChart chart, ChartPeer parent, ChartTable table, int index) : UnrealizedElementAutomationPeer
{
    bool Live => ReferenceEquals(chart.Table, table);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;
    protected override string GetNameCore() => Live ? table.Spoken(index) : "";
    protected override string? GetHelpTextCore() => null;
    protected override string? GetAcceleratorKeyCore() => null;
    protected override string? GetAccessKeyCore() => null;
    protected override string? GetAutomationIdCore() => null;
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override AutomationPeer GetParentCore() => parent;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => Live && chart.IsEffectivelyEnabled;
    protected override bool IsKeyboardFocusableCore() => false;
    protected override bool HasKeyboardFocusCore() => false;
    protected override string GetClassNameCore() => "ChartRow";
    protected override bool IsOffscreenCore() => !chart.IsEffectivelyVisible;
    protected override Rect GetBoundingRectangleCore() => parent.GetBoundingRectangle();
    protected override void SetFocusCore() { }
}
