using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Ogive.Design;

namespace Ogive.Controls;

/// <summary>Which data colour a <see cref="HeatGrid"/> tints its cells with.</summary>
public enum HeatTone { Pressure, Velocity, Burn, Neutral }

/// <summary>One cell: the number behind its tint (null: no result), its text, whether its run is at or over the
/// pressure limit or near it, and what a screen reader says for it.</summary>
public sealed record HeatCell(double? Value, string Text, bool Over, bool Near, string Spoken);

/// <summary>What a <see cref="HeatGrid"/> shows: labels across and down, the cells row by row, and what each axis is
/// of. Diverging: the value is a signed change, tinted with the accent above 0 and the velocity blue below it, by its
/// size against the largest. Otherwise the cells are tinted with <see cref="Tone"/> from the lowest value to the
/// highest. Either way the tint shows a size, never a verdict: only the pressure marks (hatched red at or over the
/// limit, a yellow edge near it) say something about safety.</summary>
public sealed record HeatGridModel(IReadOnlyList<string> Columns, IReadOnlyList<string> Rows, IReadOnlyList<HeatCell> Cells, string RowTitle, string ColumnTitle)
{
    public bool Diverging { get; init; } = true;
    public HeatTone Tone { get; init; } = HeatTone.Neutral;
    /// <summary>The cell (row × columns + column) nearest the load as it is, marked with a dot; −1 for none.</summary>
    public int LoadCell { get; init; } = -1;
    public static readonly HeatGridModel Empty = new([], [], [], "", "");
}

/// <summary>A table of results drawn as tinted cells, for the two-input ladder and the sensitivity's pair. Point at
/// a cell to see it outlined, click to choose it. When <see cref="Pickable"/>, it takes the keyboard too: the arrow
/// keys (and Home, End) move the chosen cell, Enter or Space asks for it to be applied (<see cref="Activated"/>).
/// A screen reader sees every cell as its own item, named by its <see cref="HeatCell.Spoken"/> text.</summary>
public sealed partial class HeatGrid : Control
{
    HeatGridPeer? _peer;

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => _peer = new HeatGridPeer(this);

    public static readonly StyledProperty<HeatGridModel> ModelProperty =
        AvaloniaProperty.Register<HeatGrid, HeatGridModel>(nameof(Model), HeatGridModel.Empty);
    public static readonly StyledProperty<int> SelectedProperty = AvaloniaProperty.Register<HeatGrid, int>(nameof(Selected), -1);
    public static readonly StyledProperty<bool> PickableProperty = AvaloniaProperty.Register<HeatGrid, bool>(nameof(Pickable));
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<HeatGrid>();

    int _hover = -1;

    static HeatGrid() => AffectsRender<HeatGrid>(ModelProperty, SelectedProperty);

    public HeatGrid()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
    }

    public HeatGridModel Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public int Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    /// <summary>True: a click chooses a cell (the hand cursor shows it).</summary>
    public bool Pickable { get => GetValue(PickableProperty); set => SetValue(PickableProperty, value); }
    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>A cell was clicked or moved to with the keyboard (row × columns + column).</summary>
    public event Action<int>? Picked;
    /// <summary>Enter or Space on the chosen cell, or a screen reader's invoke of a cell: apply it. The listener
    /// decides what that means (the ladder asks first for a cell over the limit).</summary>
    public event Action<int>? Activated;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PickableProperty)
        {
            Cursor = Pickable ? new Cursor(StandardCursorType.Hand) : null;
            Focusable = Pickable;
        }
        else if (change.Property == ModelProperty)
        {
            Retip(change.GetOldValue<HeatGridModel>());
            _peer?.CellsChanged();
        }
        else if (change.Property == SelectedProperty) _peer?.SelectionChanged();
    }

    /// <summary>The number of cells that can be chosen.</summary>
    internal int CellCount => Math.Min(Model.Cells.Count, Model.Rows.Count * Model.Columns.Count);

    /// <summary>Chooses a cell as a click would; nothing when the grid cannot be picked or is disabled (a sheet over
    /// the page).</summary>
    internal bool Pick(int index)
    {
        if (!Pickable || !IsEffectivelyEnabled || index < 0 || index >= CellCount) return false;
        Picked?.Invoke(index);
        return true;
    }

    /// <summary>Asks for a cell to be applied: it is chosen first, so what is applied is what is shown.</summary>
    internal bool Activate(int index)
    {
        if (!Pick(index)) return false;
        Activated?.Invoke(index);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !Pickable || CellCount == 0) return;
        int cols = Model.Columns.Count, rows = (CellCount + cols - 1) / cols, at = Selected >= 0 && Selected < CellCount ? Selected : -1;
        int start = at >= 0 ? at : Model.LoadCell >= 0 && Model.LoadCell < CellCount ? Model.LoadCell : 0;
        int r = start / cols, c = start % cols;
        int? to = e.Key switch
        {
            Key.Left => at < 0 ? start : r * cols + Math.Max(0, c - 1),
            Key.Right => at < 0 ? start : r * cols + Math.Min(cols - 1, c + 1),
            Key.Up => at < 0 ? start : Math.Max(0, r - 1) * cols + c,
            Key.Down => at < 0 ? start : Math.Min(rows - 1, r + 1) * cols + c,
            Key.Home => e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 0 : r * cols,
            Key.End => e.KeyModifiers.HasFlag(KeyModifiers.Control) ? CellCount - 1 : r * cols + cols - 1,
            _ => null,
        };
        if (to is { } next)
        {
            Pick(Math.Min(next, CellCount - 1));
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space && at >= 0)
        {
            Activate(at);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }

    /// <summary>Where a cell is drawn, in the grid's own coordinates (empty for no such cell).</summary>
    internal Rect CellBounds(int index)
    {
        var m = Model;
        int rows = m.Rows.Count, cols = m.Columns.Count;
        if (rows == 0 || cols == 0 || index < 0 || index >= CellCount) return default;
        var (area, _) = Layout(m);
        return CellRect(area, rows, cols, index / cols, index % cols);
    }

    const double Gap = 3, LabelSize = 10.5, TitleHeight = 20, HeadHeight = 20;

    /// <summary>The room the cells take, and the width of the row labels.</summary>
    (Rect Cells, double LabelWidth) Layout(HeatGridModel m)
    {
        double labelWidth = 0;
        foreach (var r in m.Rows) labelWidth = Math.Max(labelWidth, Draw.Text(r, FontFamily, LabelSize, Brushes.Black).Width);
        labelWidth += 12;
        var cells = new Rect(labelWidth, TitleHeight + HeadHeight, Math.Max(10, Bounds.Width - labelWidth - 2), Math.Max(10, Bounds.Height - TitleHeight - HeadHeight - 2));
        return (cells, labelWidth);
    }

    Rect CellRect(Rect area, int rows, int cols, int r, int c)
    {
        double w = (area.Width + Gap) / cols, h = Math.Min(44, (area.Height + Gap) / rows);
        return new Rect(area.Left + c * w, area.Top + r * h, Math.Max(1, w - Gap), Math.Max(1, h - Gap));
    }

    public override void Render(DrawingContext ctx)
    {
        var p = Palette.Of(this);
        var m = Model;
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        int rows = m.Rows.Count, cols = m.Columns.Count;
        if (rows == 0 || cols == 0) return;
        var (area, labelWidth) = Layout(m);
        var muted = Palette.Brush(p.TextMuted);
        var faint = Palette.Brush(p.TextFaint);

        // what the axes are of
        var down = Draw.Text("↓ " + m.RowTitle, FontFamily, 11, muted, FontWeight.Medium);
        ctx.DrawText(down, new(0, 0));
        var across = Draw.Text(m.ColumnTitle + " →", FontFamily, 11, muted, FontWeight.Medium);
        ctx.DrawText(across, new(Math.Max(down.Width + 16, area.Left + area.Width / 2 - across.Width / 2), 0));

        // labels across: as many as fit without touching
        double lastRight = double.NegativeInfinity;
        for (int c = 0; c < cols; c++)
        {
            var cell = CellRect(area, rows, cols, 0, c);
            var t = Draw.Text(m.Columns[c], FontFamily, LabelSize, faint);
            double x = cell.Left + cell.Width / 2 - t.Width / 2;
            if (x < lastRight + 6) continue;
            ctx.DrawText(t, new(x, TitleHeight + 2));
            lastRight = x + t.Width;
        }

        double? lo = null, hi = null, big = null;
        foreach (var cell in m.Cells)
            if (cell.Value is { } v && double.IsFinite(v))
            {
                lo = Math.Min(lo ?? v, v); hi = Math.Max(hi ?? v, v); big = Math.Max(big ?? 0, Math.Abs(v));
            }
        Color tone = m.Tone switch { HeatTone.Pressure => p.Pressure, HeatTone.Velocity => p.Velocity, HeatTone.Burn => p.Burn, _ => p.TextMuted };

        for (int r = 0; r < rows; r++)
        {
            var first = CellRect(area, rows, cols, r, 0);
            var rl = Draw.Text(m.Rows[r], FontFamily, LabelSize, faint);
            ctx.DrawText(rl, new(labelWidth - 12 - rl.Width, first.Top + first.Height / 2 - rl.Height / 2));
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                if (i >= m.Cells.Count) break;
                var cell = m.Cells[i];
                var box = CellRect(area, rows, cols, r, c);
                var rounded = new RoundedRect(box, 5);
                Color fill;
                if (cell.Value is not { } v || !double.IsFinite(v)) fill = Palette.Mix(p.Text, 0.03);
                else if (m.Diverging)
                {
                    double share = big is > 0 ? Math.Abs(v) / big.Value : 0;
                    fill = Palette.Mix(v >= 0 ? p.Accent : p.Velocity, 0.06 + 0.40 * share);
                }
                else
                {
                    double share = hi > lo ? (v - lo!.Value) / (hi.Value - lo.Value) : 0.5;
                    fill = Palette.Mix(tone, 0.08 + 0.38 * share);
                }
                ctx.DrawRectangle(Palette.Brush(fill), null, rounded);
                if (cell.Over)
                {
                    ctx.DrawRectangle(Palette.Brush(p.DangerSoft), null, rounded);
                    using (ctx.PushClip(rounded))
                    {
                        var hatch = new Pen(Palette.Brush(Palette.Mix(p.Danger, 0.22)), 1);
                        for (double hx = box.Left - box.Height; hx < box.Right; hx += 7)
                            ctx.DrawLine(hatch, new(hx, box.Bottom), new(hx + box.Height, box.Top));
                    }
                    ctx.DrawRectangle(null, new Pen(Palette.Brush(p.Danger), 1.2), rounded);
                }
                else if (cell.Near) ctx.DrawRectangle(null, new Pen(Palette.Brush(p.Warn), 1.2), rounded);

                var ink = Palette.Brush(cell.Over ? p.Danger : cell.Value == null ? p.TextFaint : p.Text);
                foreach (double size in new[] { 12.0, 10.5, 9.5 })
                {
                    var t = Draw.Text(cell.Text, FontFamily, size, ink, FontWeight.Medium);
                    if (t.Width > box.Width - 4 || t.Height > box.Height) continue;
                    ctx.DrawText(t, new(box.Left + box.Width / 2 - t.Width / 2, box.Top + box.Height / 2 - t.Height / 2));
                    break;
                }
                if (i == m.LoadCell) ctx.DrawEllipse(Palette.Brush(p.Text), null, new Point(box.Right - 5, box.Top + 5), 2.5, 2.5);
                if (i == Selected)
                {
                    ctx.DrawRectangle(null, new Pen(Palette.Brush(p.Text), 2), new RoundedRect(box.Inflate(1), 6));
                    // the keyboard's place: a ring in the accent outside the chosen cell while the grid has the focus
                    if (IsFocused && Pickable) ctx.DrawRectangle(null, new Pen(Palette.Brush(p.Accent), 2), new RoundedRect(box.Inflate(3.5), 8));
                }
                else if (i == _hover && Pickable) ctx.DrawRectangle(null, new Pen(Palette.Brush(Palette.Mix(p.Text, 0.45)), 1.5), new RoundedRect(box.Inflate(0.5), 6));
            }
        }
    }

    int CellAt(Point at)
    {
        var m = Model;
        int rows = m.Rows.Count, cols = m.Columns.Count;
        if (rows == 0 || cols == 0) return -1;
        var (area, _) = Layout(m);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (CellRect(area, rows, cols, r, c).Inflate(Gap / 2).Contains(at)) return r * cols + c < m.Cells.Count ? r * cols + c : -1;
        return -1;
    }

    /// <summary>The cells changed under a resting pointer: the tip shows the new cell's text, or goes when the grid
    /// changed size (the same index is another cell then).</summary>
    void Retip(HeatGridModel? old)
    {
        if (_hover < 0) return;
        var m = Model;
        if (old == null || old.Rows.Count != m.Rows.Count || old.Columns.Count != m.Columns.Count || _hover >= m.Cells.Count)
        {
            _hover = -1;
            ToolTip.SetTip(this, null);
        }
        else ToolTip.SetTip(this, m.Cells[_hover].Spoken);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int h = CellAt(e.GetPosition(this));
        if (h == _hover) return;
        _hover = h;
        ToolTip.SetTip(this, h >= 0 && h < Model.Cells.Count ? Model.Cells[h].Spoken : null);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Pickable) return;
        int i = CellAt(e.GetPosition(this));
        if (i >= 0) Picked?.Invoke(i);
        Focus(NavigationMethod.Pointer);
    }
}
