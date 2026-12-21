using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Ogive.Controls;

/// <summary>What a screen reader sees of a <see cref="HeatGrid"/>: a table whose items are its cells, each named by
/// its <see cref="HeatCell.Spoken"/> text (row value, column value, result and where it stands against the limit).
/// The table's own name ends with the chosen cell, so moving with the arrow keys is heard. A cell can be focused
/// (chosen) and invoked (applied) only while the grid can be picked and is enabled: never behind a sheet.</summary>
internal sealed class HeatGridPeer(HeatGrid owner) : ControlAutomationPeer(owner)
{
    readonly HeatGrid _grid = owner;
    List<HeatCellPeer> _cells = [];
    HeatGridModel? _for;
    string? _name;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Table;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    // The grid's words (its size, highest and lowest cells) after any help text set on it.
    protected override string? GetHelpTextCore() => DrawnChart.Help(base.GetHelpTextCore(), HeatGrid.Words(_grid.Model));

    protected override string? GetNameCore()
    {
        string? own = base.GetNameCore();
        int i = _grid.Selected;
        if (i < 0 || i >= _grid.CellCount) return own;
        string cell = _grid.Model.Cells[i].Spoken;
        return string.IsNullOrEmpty(own) ? cell : $"{own}. {cell}";
    }

    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        if (!ReferenceEquals(_for, _grid.Model))
        {
            var model = _for = _grid.Model;
            _cells = Enumerable.Range(0, _grid.CellCount).Select(i => new HeatCellPeer(_grid, this, i, model)).ToList();
        }
        return _cells;
    }

    /// <summary>The model changed: the cells are made again the next time they are asked for.</summary>
    internal void CellsChanged()
    {
        InvalidateChildren();
        NameChanged();
    }

    internal void SelectionChanged() => NameChanged();

    void NameChanged()
    {
        string? now = GetName();
        if (now == _name) return;
        RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, _name, now);
        _name = now;
    }
}

/// <summary>One drawn cell of a <see cref="HeatGrid"/> as a screen reader sees it: a cell of the model it was made
/// for. Once the grid shows another model (a new run, a new size), a peer the reader still holds names nothing and
/// can be neither chosen nor applied, so it never stands for whatever new cell took its index.</summary>
internal sealed class HeatCellPeer(HeatGrid grid, HeatGridPeer parent, int index, HeatGridModel model) : UnrealizedElementAutomationPeer, IInvokeProvider
{
    public int Index => index;
    bool Live => ReferenceEquals(grid.Model, model) && index < grid.CellCount;
    HeatCell? Cell => Live ? model.Cells[index] : null;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataItem;
    protected override string GetNameCore() => Cell?.Spoken ?? "";
    protected override string? GetHelpTextCore() => null;
    protected override string? GetAcceleratorKeyCore() => null;
    protected override string? GetAccessKeyCore() => null;
    protected override string? GetAutomationIdCore() => null;
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override AutomationPeer GetParentCore() => parent;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => Live && grid.IsEffectivelyEnabled;
    protected override bool IsKeyboardFocusableCore() => Live && grid.Pickable && grid.IsEffectivelyEnabled;
    protected override bool HasKeyboardFocusCore() => grid.IsFocused && grid.Selected == index;
    protected override string GetClassNameCore() => "HeatCell";
    protected override bool IsOffscreenCore() => !grid.IsEffectivelyVisible;

    protected override Rect GetBoundingRectangleCore()
    {
        var cell = Live ? grid.CellBounds(index) : default;
        var all = parent.GetBoundingRectangle();
        return cell == default ? default : new Rect(all.X + cell.X, all.Y + cell.Y, cell.Width, cell.Height);
    }

    protected override void SetFocusCore()
    {
        if (!Live || !grid.Pick(index)) return;
        grid.Focus();
    }

    /// <summary>Applies the cell as Enter does; nothing while the grid is disabled or cannot be picked, or once it
    /// shows another model.</summary>
    public void Invoke()
    {
        if (Live) grid.Activate(index);
    }
}
