using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The two-input ladder's cells with the keyboard and a screen reader, on the real
/// <see cref="LadderGridView"/> bound to a shell. The arrow keys move the chosen cell, Enter applies it through the
/// shell's own command (the over-limit question included), and every cell is an item a screen reader can name.</summary>
public sealed class GridKeyTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    const string Load = "000 6.5 CM 144 H4350.grtload";

    sealed class Page : IDisposable
    {
        public readonly ShellViewModel Shell = TestHome.Shell();
        public readonly LadderGridView View;
        public readonly Window Window;
        public HeatGrid Cells => View.FindControl<HeatGrid>("Cells")!;
        public LadderGridViewModel Grid => Shell.Ladder.TwoWay;
        public LoadSession Session => Shell.Session!;

        public Page(GridAcross across = GridAcross.Charge, GridDown down = GridDown.SeatingDepth)
        {
            Assert.True(Shell.OpenPath(GmpLoads.Path_(Load)));
            Shell.Ladder.Post = Ogive.Tests.Grids.Dropped;   // the grid comes from RefreshNow only: no run lands on a pool thread mid-test
            Shell.Page = Ogive.Features.Shell.Page.Ladder;
            Shell.Ladder.TwoInputs = true;
            Grid.SetPair(across, down);
            Grid.RefreshNow();
            Assert.True(Grid.HasCells);
            View = new LadderGridView { DataContext = Shell };
            Window = new Window { Content = View };
            Window.Show();
        }

        public void Press(Key key, KeyModifiers mods = KeyModifiers.None) =>
            Cells.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = mods, Source = Cells });

        public int Columns => Grid.Grid!.Across.Count;

        public void Dispose()
        {
            Window.Close();
            Shell.Dispose();
        }
    }

    [Fact]
    public void The_arrow_keys_move_the_chosen_cell_from_the_loads_own()
    {
        OnUi(() =>
        {
            using var p = new Page();
            Assert.True(p.Cells.Focusable);
            p.Grid.Selected = -1;                                 // nothing chosen yet
            int load = p.Grid.Chart.LoadCell, cols = p.Columns, count = p.Grid.Chart.Cells.Count;
            Assert.True(load >= 0);
            p.Press(Key.Right);                                   // the first key lands on the load's own cell
            Assert.Equal(load, p.Grid.Selected);
            Assert.Equal(load, p.Cells.Selected);
            Assert.True(p.Grid.HasSelection);
            int r = load / cols, c = load % cols;
            p.Press(Key.Right);
            Assert.Equal(r * cols + Math.Min(cols - 1, c + 1), p.Grid.Selected);
            p.Press(Key.Down);
            Assert.Equal(Math.Min(p.Grid.Grid!.Downs.Count - 1, r + 1) * cols + Math.Min(cols - 1, c + 1), p.Grid.Selected);
            p.Press(Key.Home);
            Assert.Equal(Math.Min(p.Grid.Grid.Downs.Count - 1, r + 1) * cols, p.Grid.Selected);
            p.Press(Key.Left);                                    // the edge holds
            Assert.Equal(Math.Min(p.Grid.Grid.Downs.Count - 1, r + 1) * cols, p.Grid.Selected);
            p.Press(Key.End, KeyModifiers.Control);
            Assert.Equal(count - 1, p.Grid.Selected);
            p.Press(Key.Home, KeyModifiers.Control);
            Assert.Equal(0, p.Grid.Selected);
            p.Press(Key.Up);
            Assert.Equal(0, p.Grid.Selected);
        });
    }

    [Theory]
    [InlineData(GridAcross.Charge, GridDown.SeatingDepth)]
    [InlineData(GridAcross.Charge, GridDown.Temperature)]
    [InlineData(GridAcross.SeatingDepth, GridDown.BarrelLength)]
    public void Every_cell_is_named_by_its_row_its_column_its_result_and_the_limit(GridAcross across, GridDown down)
    {
        OnUi(() =>
        {
            using var p = new Page(across, down);
            var peer = ControlAutomationPeer.CreatePeerForElement(p.Cells);
            Assert.Equal(AutomationControlType.Table, peer.GetAutomationControlType());
            var cells = peer.GetChildren();
            var model = p.Grid.Chart;
            Assert.Equal(model.Cells.Count, cells.Count);
            int cols = model.Columns.Count;
            for (int i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                string name = cell.GetName();
                Assert.Equal(AutomationControlType.DataItem, cell.GetAutomationControlType());
                Assert.Same(peer, cell.GetParent());
                Assert.StartsWith(p.Grid.DownName + " " + model.Rows[i / cols], name);              // the row
                Assert.Contains(p.Grid.AcrossName + " " + model.Columns[i % cols], name);            // the column
                var point = p.Grid.Grid!.Cell(i / cols, i % cols)!;
                Assert.Contains(Format.Pressure(point.PressureBar, p.Shell.Units), name); // the result
                var (status, _, _) = Status.Of(point.Sim);
                if (status.Length > 0) Assert.EndsWith(status, name);                                // the limit
                Assert.True(cell.GetBoundingRectangle().Width > 0 || !p.Cells.IsArrangeValid);
            }
            // the table's name says the chosen cell, so the arrow keys are heard
            p.Press(Key.Right);
            Assert.EndsWith(model.Cells[p.Grid.Selected].Spoken, peer.GetName());
            Assert.StartsWith(p.Grid.Title, peer.GetName());
        });
    }

    [Fact]
    public void Enter_applies_a_cell_under_the_limit_as_one_undo_step()
    {
        OnUi(() =>
        {
            using var p = new Page();
            var g = p.Grid.Grid!;
            double charge = p.Session.GetBase(Fields.Charge);
            string before = p.Session.Doc.Snapshot().ToString();
            p.Press(Key.Right);                                   // the load's own cell
            p.Press(Key.Left);                                    // a lower charge: under the limit
            var step = p.Grid.Picked()!;
            Assert.False(step.OverLimit);
            Assert.NotEqual(charge, step.AcrossValue);
            p.Press(Key.Enter);
            Assert.False(p.Shell.ConfirmOpen);
            Assert.Equal(step.AcrossValue, p.Session.GetBase(Fields.Charge), 9);
            Assert.Equal(step.DownValue, p.Session.GetBase(Fields.SeatingDepth), 9);
            p.Session.Undo();
            Assert.Equal(before, p.Session.Doc.Snapshot().ToString());
        });
    }

    [Fact]
    public void Enter_on_a_cell_over_the_limit_asks_first_and_a_screen_readers_invoke_does_the_same()
    {
        OnUi(() =>
        {
            using var p = new Page();
            for (int i = 0; i < 12 && !p.Grid.Chart.Cells.Any(c => c.Over); i++)
            {
                double to = double.Parse(p.Grid.AcrossTo.Text, Loc.Culture);
                Assert.True(p.Grid.AcrossTo.Commit((to * 1.05).ToString(Loc.Culture)));
                p.Grid.RefreshNow();
            }
            int over = p.Grid.Chart.Cells.ToList().FindIndex(c => c.Over);
            Assert.True(over >= 0);
            double charge = p.Session.GetBase(Fields.Charge);

            p.Grid.Select(over);
            p.Press(Key.Enter);
            Assert.True(p.Shell.ConfirmOpen);                     // asked, nothing written yet
            Assert.Equal(charge, p.Session.GetBase(Fields.Charge));
            p.Shell.Answer("cancel");
            Assert.Equal(charge, p.Session.GetBase(Fields.Charge));

            var cell = (IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(p.Cells).GetChildren()[over];
            cell.Invoke();
            Assert.True(p.Shell.ConfirmOpen);
            Assert.Equal(charge, p.Session.GetBase(Fields.Charge));
            p.Shell.Answer("secondary");                          // set it anyway
            Assert.Equal(p.Grid.Grid!.Across[over % p.Columns], p.Session.GetBase(Fields.Charge), 9);
        });
    }

    [Fact]
    public void Behind_a_sheet_the_keys_and_a_screen_reader_choose_and_apply_nothing()
    {
        OnUi(() =>
        {
            using var p = new Page();
            string before = p.Session.Doc.Snapshot().ToString();
            var peer = ControlAutomationPeer.CreatePeerForElement(p.Cells);
            var cell = peer.GetChildren()[0];
            Assert.True(cell.IsEnabled());
            p.View.IsEnabled = false;                            // a sheet holds the load
            Assert.False(cell.IsEnabled());
            Assert.False(cell.IsKeyboardFocusable());
            int chosen = p.Grid.Selected;
            p.Press(Key.Right);
            p.Press(Key.Down);
            Assert.Equal(chosen, p.Grid.Selected);
            p.Grid.Select(0);
            p.Press(Key.Enter);
            ((IInvokeProvider)cell).Invoke();
            cell.SetFocus();
            Assert.False(p.Shell.ConfirmOpen);
            Assert.Equal(before, p.Session.Doc.Snapshot().ToString());
            Assert.False(p.Session.CanUndo);
        });
    }

    [Fact]
    public void A_cell_peer_of_a_grid_run_again_is_made_again()
    {
        OnUi(() =>
        {
            using var p = new Page();
            var peer = ControlAutomationPeer.CreatePeerForElement(p.Cells);
            var first = peer.GetChildren();
            p.Grid.Down = GridDown.Temperature;
            p.Grid.RefreshNow();
            var again = peer.GetChildren();
            Assert.NotSame(first[0], again[0]);
            Assert.StartsWith(p.Grid.DownName, again[0].GetName());
            Assert.Equal(p.Grid.Chart.Cells.Count, again.Count);
        });
    }

    /// <summary>A cell peer a screen reader still holds after the grid changed size names
    /// nothing and applies nothing (it never stands for whatever new cell took its index).</summary>
    [Fact]
    public void A_cell_peer_held_past_a_new_grid_names_and_applies_nothing()
    {
        OnUi(() =>
        {
            using var p = new Page();
            string before = p.Session.Doc.Snapshot().ToString();
            var peer = ControlAutomationPeer.CreatePeerForElement(p.Cells);
            var old = peer.GetChildren()[0];
            Assert.NotEqual("", old.GetName());
            p.Grid.Down = GridDown.Temperature;
            p.Grid.RefreshNow();
            Assert.Equal("", old.GetName());
            Assert.False(old.IsEnabled());
            ((IInvokeProvider)old).Invoke();
            old.SetFocus();
            Assert.False(p.Shell.ConfirmOpen);
            Assert.Equal(before, p.Session.Doc.Snapshot().ToString());
            Assert.False(p.Session.CanUndo);
        });
    }
}
