using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Batch;
using Ogive.Features.Cases;
using Ogive.Features.Manual;
using Ogive.Features.Shell;
using Ogive.Features.Yours;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>The keyboard walk of. The
/// keys stay in the sheet when the control holding them turns off or goes away, the shortcut list and the batch table
/// scroll by keys, row buttons and paired boxes have names of their own, and what changes is said.</summary>
public sealed class Round30KeysUiTests
{
    static PhysicalKey Physical(Key key) => key switch
    {
        Key.Down => PhysicalKey.ArrowDown,
        Key.Up => PhysicalKey.ArrowUp,
        Key.Left => PhysicalKey.ArrowLeft,
        Key.Right => PhysicalKey.ArrowRight,
        Key.Home => PhysicalKey.Home,
        Key.End => PhysicalKey.End,
        Key.PageDown => PhysicalKey.PageDown,
        Key.PageUp => PhysicalKey.PageUp,
        Key.Enter => PhysicalKey.Enter,
        Key.Tab => PhysicalKey.Tab,
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    static void Hit(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(Physical(key), mods);
        w.KeyReleaseQwerty(Physical(key), mods);
        Settle();
    }

    static object? Focused(Window w) => w.FocusManager!.GetFocusedElement();

    static void Pump(Task task)
    {
        for (int i = 0; i < 2000 && !task.IsCompleted; i++) { Settle(); Thread.Sleep(5); }
        Assert.True(task.IsCompleted, "the task did not finish");
        Settle();
    }

    static Button? ButtonOf(ItemsControl list, int row, int column) =>
        RowOf(list, row)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Grid.GetColumn(b) == column);

    /// <summary>The row's control; the Manual check and Batch rows are virtual, so a row out of view is
    /// brought into view first, as Tab would.</summary>
    static Control? RowOf(ItemsControl list, int row)
    {
        if (row >= 0 && row < list.ItemCount && list.ContainerFromIndex(row) == null) { list.ScrollIntoView(row); Settle(); }
        return list.ContainerFromIndex(row);
    }

    /// <summary>The names said for the focusable controls the user can reach in <paramref name="view"/>, with the ones
    /// said more than once.</summary>
    static List<string> SameNames(Control view) => view.GetVisualDescendants().OfType<Control>()
        .Where(c => c.Focusable && c.IsEffectivelyVisible && c is TextBox or CheckBox or Button or Slider or ComboBox)
        .Select(AutomationProperties.GetName).OfType<string>().Where(n => n.Length > 0)
        .GroupBy(n => n).Where(g => g.Count() > 1).Select(g => $"\"{g.Key}\"x{g.Count()}").ToList();

    // ── K1, K5: Batch ────────────────────────────────────────────────────────────────────────────────────────────

    const string Variations = "name,temperature [°C]\ncold,-10\ncool,0\nmild,10\nwarm,20\nhot,30\n";

    [Fact]
    public void K1_Batch_keeps_the_keys_when_Run_turns_off_Cancel_hides_and_the_recipe_is_deleted()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("batch", window, shell);
            Settle();
            var vm = shell.Batch;
            var v = (BatchView)view()!;
            var gate = new TaskCompletionSource();
            vm.RunWork = async work => { await gate.Task; return work(); };
            vm.VariationsText = Variations;
            var run = v.FindControl<Button>("RunButton")!;
            var cancel = v.FindControl<Button>("CancelButton")!;
            run.Focus(NavigationMethod.Tab);
            Settle();
            Assert.Same(run, Focused(window));

            // Run turns off while the run goes: the keys go to Cancel
            var running = vm.RunCommand.ExecuteAsync(null);
            Settle();
            Assert.True(vm.Running);
            Assert.True(Same(cancel, window), "after Run: " + Focused(window));

            // Cancel hides when the run ends: the keys go back to Run
            gate.SetResult();
            Pump(running);
            Assert.False(vm.Running);
            Assert.True(vm.HasTable);
            Assert.True(Same(run, window), "after the run: " + Focused(window));

            // Delete recipe turns off with the recipe: the keys go to the recipe list
            vm.RecipeName = "made-up recipe";
            vm.SaveRecipe();
            Assert.True(vm.HasRecipe);
            Settle();
            var delete = v.FindControl<Button>("DeleteRecipeButton")!;
            delete.Focus(NavigationMethod.Tab);
            Settle();
            delete.Command!.Execute(null);
            Settle();
            // Delete recipe asks first; the keys come back once the question closes
            Assert.True(shell.ConfirmOpen);
            shell.Answer("primary");
            Settle();
            Assert.False(vm.HasRecipe);
            Assert.True(Same(v.FindControl<ComboBox>("RecipeBox")!, window), "after Delete recipe: " + Focused(window));
            window.Close();
        });
    }

    static bool Same(Control c, Window w) => ReferenceEquals(c, Focused(w));

    [Fact]
    public void K5_the_batch_table_takes_one_Tab_and_the_arrows_move_rows_scroll_columns_and_say_the_row()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("batch", window, shell);
            Settle();
            var vm = shell.Batch;
            var v = (BatchView)view()!;
            vm.RunWork = work => Task.FromResult(work());
            vm.VariationsText = Variations;
            Pump(vm.RunCommand.ExecuteAsync(null));
            Assert.Equal(5, vm.Lines.Count);
            var scroll = v.FindControl<ScrollViewer>("TableScroll")!;
            var rowText = v.FindControl<TextBlock>("RowText")!;
            Assert.True(scroll.Extent.Width > scroll.Viewport.Width + 100, $"the table fits ({scroll.Extent.Width} in {scroll.Viewport.Width}): nothing to scroll");

            // Tab from Run reaches the first row, and one more Tab leaves the table (one stop, not one per row)
            var first = v.Row(0)!;
            Assert.True(first.Focusable && first.IsTabStop);
            first.Focus(NavigationMethod.Tab);
            Settle();
            Assert.Same(first, Focused(window));
            Assert.True(rowText.IsVisible);
            Assert.Equal(vm.Lines[0].Spoken, rowText.Text);
            Assert.Equal(vm.Lines[0].Spoken, AutomationProperties.GetName(first));

            Hit(window, Key.Down);
            Assert.Same(v.Row(1), Focused(window));
            Assert.Equal(vm.Lines[1].Spoken, rowText.Text);
            Hit(window, Key.End);
            Assert.Same(v.Row(4), Focused(window));
            Hit(window, Key.Home);
            Assert.Same(v.Row(0), Focused(window));

            Hit(window, Key.Right);
            Assert.Equal(BatchViewModel.CellWidth, scroll.Offset.X, 3);
            Hit(window, Key.Down);   // a row down keeps the columns where they were
            Assert.Equal(BatchViewModel.CellWidth, scroll.Offset.X, 3);
            for (int i = 0; i < 40; i++) Hit(window, Key.Right);
            Assert.Equal(scroll.Extent.Width - scroll.Viewport.Width, scroll.Offset.X, 1);
            for (int i = 0; i < 40; i++) Hit(window, Key.Left);
            Assert.Equal(0, scroll.Offset.X, 3);

            Hit(window, Key.Tab);
            Assert.False(Focused(window) is Control { DataContext: BatchLine }, "Tab stayed in the rows");
            Assert.True(Inside(window, v));
            Assert.False(rowText.IsVisible);
            window.Close();
        });
    }

    /// <summary>Another text size remakes the rows' panel; Tab remembered the row that was gone and stopped at
    /// Export CSV (the shots tool's pop-up passes at a 1080p screen's 250 % found it).</summary>
    [Fact]
    public void K5_Tab_still_reaches_the_batch_table_after_the_text_size_changes()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("batch", window, shell);
            Settle();
            var vm = shell.Batch;
            var v = (BatchView)view()!;
            vm.RunWork = work => Task.FromResult(work());
            vm.VariationsText = Variations;
            Pump(vm.RunCommand.ExecuteAsync(null));
            (window.Width, window.Height) = (1440, 900);   // room for a larger size
            Settle();
            v.Row(0)!.Focus(NavigationMethod.Tab);
            Settle();
            Hit(window, Key.Tab);
            shell.SetTextScale(2);
            Settle();
            Assert.True(window.DrawnScale > 1);
            shell.SetTextScale(1);
            Settle();
            v.FindControl<Button>("RunButton")!.Focus(NavigationMethod.Tab);
            Settle();
            Hit(window, Key.Tab);   // Export CSV
            Hit(window, Key.Tab);
            Assert.True(Focused(window) is Control { DataContext: BatchLine }, "Tab after Export CSV: " + Focused(window));
            window.Close();
        });
    }

    // ── K2, K6, K12: Manual check ────────────────────────────────────────────────────────────────────────────────

    static (ManualView View, ManualViewModel Vm) ManualWithRows(MainWindow window, ShellViewModel shell, int rows)
    {
        var (_, _, view) = OpenSheet("manual", window, shell);
        Settle();
        var vm = shell.Manual;
        vm.RunWork = work => Task.FromResult(work());
        double kg = LoadEdit.GetBase(shell.Session!.Doc, Fields.Charge);
        for (int i = 0; i < rows; i++)
        {
            vm.SourceText = "Made-up source " + (char)('A' + i);
            vm.ChargeText = Format.ChargeUnit(shell.Units).FromBase(kg * (0.97 + 0.01 * i)).ToString("0.00", Loc.Culture);
            vm.VelocityText = (790 + 10 * i).ToString(Loc.Culture);
            vm.SaveRow();
        }
        Settle();
        Assert.Equal(rows, vm.Lines.Count(l => l.Mine));
        return ((ManualView)view()!, vm);
    }

    [Fact]
    public void K2_Manual_check_keeps_the_keys_after_Delete_Cancel_edit_and_Undo_or_Redo_at_the_end()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (v, vm) = ManualWithRows(window, shell, 3);
            var list = v.FindControl<ItemsControl>("LineList")!;
            Button Delete(int row) => RowOf(list, row)!.GetVisualDescendants().OfType<Button>().ElementAt(1);

            // Delete on the second row: the keys go to the Delete of the row now second
            var doomed = Delete(1);
            var gone = (ManualLine)doomed.DataContext!;
            doomed.Focus(NavigationMethod.Tab);
            Settle();
            doomed.Command!.Execute(doomed.CommandParameter);
            Settle();
            Assert.DoesNotContain(vm.Lines, l => l.Id == gone.Id);
            Assert.True(Same(Delete(1), window), "after Delete: " + Focused(window));
            Assert.Equal(Loc.T("Manual.Deleted"), shell.Toast);

            // Delete on the last row: the keys go to the row above it
            var last = Delete(vm.Lines.Count - 1);
            last.Focus(NavigationMethod.Tab);
            Settle();
            last.Command!.Execute(last.CommandParameter);
            Settle();
            Assert.True(Same(Delete(vm.Lines.Count - 1), window), "after Delete on the last row: " + Focused(window));

            // Undo until it turns off: the keys go to Redo; Redo until it turns off: back to Undo
            var undo = v.FindControl<Button>("UndoButton")!;
            var redo = v.FindControl<Button>("RedoButton")!;
            undo.Focus(NavigationMethod.Tab);
            Settle();
            for (int i = 0; i < 20 && undo.IsEffectivelyEnabled; i++) { undo.Command!.Execute(null); Settle(); Assert.True(Inside(window, v), "Undo " + i + ": " + Focused(window)); }
            Assert.False(undo.IsEffectivelyEnabled);
            Assert.True(Same(redo, window), "after the last Undo: " + Focused(window));
            for (int i = 0; i < 20 && redo.IsEffectivelyEnabled; i++) { redo.Command!.Execute(null); Settle(); Assert.True(Inside(window, v), "Redo " + i + ": " + Focused(window)); }
            Assert.True(Same(undo, window), "after the last Redo: " + Focused(window));

            // Cancel edit hides itself: the keys go to Source
            var edit = RowOf(list, 0)!.GetVisualDescendants().OfType<Button>().First();
            edit.Command!.Execute(edit.CommandParameter);
            Settle();
            Assert.True(vm.IsEditing);
            var cancel = v.GetVisualDescendants().OfType<Button>().Single(b => ReferenceEquals(b.Command, vm.CancelEditCommand));
            cancel.Focus(NavigationMethod.Tab);
            Settle();
            cancel.Command!.Execute(null);
            Settle();
            Assert.False(vm.IsEditing);
            Assert.True(Same(v.FindControl<TextBox>("SourceBox")!, window), "after Cancel edit: " + Focused(window));
            window.Close();
        });
    }

    /// <summary>After a Delete the keys are on the next row's Delete, and Delete asks nothing, so a
    /// held Enter (the key repeating) deletes one row only; a new press deletes the next.</summary>
    [Fact]
    public void Review400_N1_a_held_Enter_on_Delete_in_Manual_check_deletes_one_row()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (v, vm) = ManualWithRows(window, shell, 4);
            var list = v.FindControl<ItemsControl>("LineList")!;
            Button Delete(int row) => RowOf(list, row)!.GetVisualDescendants().OfType<Button>().ElementAt(1);
            int mine = vm.Lines.Count(l => l.Mine);
            Delete(0).Focus(NavigationMethod.Tab);
            Settle();
            // held: the key goes down three times and comes up once
            for (int i = 0; i < 3; i++) { window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); Settle(); }
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Settle();
            Assert.Equal(mine - 1, vm.Lines.Count(l => l.Mine));
            Assert.True(Same(Delete(0), window), "after Delete: " + Focused(window));
            // a press of its own deletes the next row
            Hit(window, Key.Enter);
            Assert.Equal(mine - 2, vm.Lines.Count(l => l.Mine));
            window.Close();
        });
    }

    [Fact]
    public void K12_Edit_says_which_row_is_in_the_form_and_moves_the_keys_to_Source()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (v, vm) = ManualWithRows(window, shell, 2);
            var list = v.FindControl<ItemsControl>("LineList")!;
            var edit = RowOf(list, 1)!.GetVisualDescendants().OfType<Button>().First();
            var line = (ManualLine)edit.DataContext!;
            edit.Focus(NavigationMethod.Tab);
            Settle();
            Hit(window, Key.Enter);
            Assert.True(vm.IsEditing);
            var source = v.FindControl<TextBox>("SourceBox")!;
            Assert.Same(source, Focused(window));
            Assert.Equal(line.Source, source.Text);
            Assert.Equal(Loc.F("Manual.Editing", line.Named), shell.Toast);
            Assert.Contains(line.Source, shell.Toast);
            window.Close();
        });
    }

    [Fact]
    public void K6_every_row_button_in_Manual_check_and_Cases_says_its_row()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (v, vm) = ManualWithRows(window, shell, 3);
            Assert.Empty(SameNames(v));
            var list = v.FindControl<ItemsControl>("LineList")!;
            var buttons = RowOf(list, 0)!.GetVisualDescendants().OfType<Button>().ToList();
            var line = (ManualLine)buttons[0].DataContext!;
            Assert.Equal(line.EditName, AutomationProperties.GetName(buttons[0]));
            Assert.Equal(line.DeleteName, AutomationProperties.GetName(buttons[1]));
            Assert.StartsWith(Loc.T("Manual.Edit"), line.EditName);
            Assert.Contains(line.Source, line.EditName);
            vm.Close();
            Settle();

            var cases = CasesOpen(window, shell);
            Assert.Empty(SameNames(cases));
            var delete = cases.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is CaseRow && b.IsEffectivelyVisible).ToList();
            Assert.Equal(shell.Cases.Cases.Count, delete.Count);
            Assert.Equal(Loc.F("Common.RowName", Loc.T("Cases.DeleteCase"), Loc.F("Cases.CaseNumber", shell.Cases.Cases[3].NumberText)),
                AutomationProperties.GetName(delete[3]));
            window.Close();
        });
    }

    const double Grain = 6.479891e-5;

    /// <summary>The Cases sheet on a made-up lot with ten cases weighed.</summary>
    static CasesView CasesOpen(MainWindow window, ShellViewModel shell)
    {
        var brass = new BrassFile { Schema = BrassLots.Schema };
        brass.Lots.Add(new BrassLot { Id = "lot0", Name = "Made-up lot", Cartridge = "6.5 Creedmoor" });
        var (_, _, view) = OpenSheet("cases", window, shell);
        shell.Cases.BrassData = () => brass;
        shell.Cases.Close();
        Settle();
        shell.Cases.Book().Change(f =>
        {
            double[] empty = [180.12, 180.31, 180.35, 180.42, 180.47, 180.51, 180.55, 180.58, 180.66, 180.71];
            BrassCases.Keep(f, "lot0", new WeighSet
            {
                Id = "s1", Date = "2026-12-01",
                Cases = empty.Select((g, i) => new CaseWeight { Number = i + 1, EmptyKg = g * Grain, WaterKg = (g + 52 + i * 0.1) * Grain }).ToList(),
            });
        });
        shell.OpenCases();
        Settle();
        Assert.True(shell.Cases.IsOpen);
        Assert.Equal(10, shell.Cases.Cases.Count);
        return (CasesView)view()!;
    }

    // ── K13: Cases width ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void K13_a_width_that_does_not_read_is_told_in_words_and_said_when_the_box_loses_the_keys()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var v = CasesOpen(window, shell);
            var vm = shell.Cases;
            vm.ChoosePart(vm.Parts.First(p => p.Key == CasesViewModel.Sorting));
            Settle();
            Assert.True(vm.HasSorted);
            var box = v.FindControl<TextBox>("WidthBox")!;
            var note = v.FindControl<TextBlock>("WidthNoteText")!;
            Assert.False(note.IsVisible);
            box.Focus(NavigationMethod.Tab);
            Settle();
            box.Text = "abc";
            Settle();
            Assert.True(vm.WidthBad);
            Assert.True(note.IsVisible);
            Assert.Equal(Loc.F("Cases.WidthBad", vm.WidthHint, vm.SortUnit), note.Text);
            Assert.NotEqual("", vm.WidthHint);
            Hit(window, Key.Tab);
            Assert.Equal(vm.WidthNote, shell.Toast);

            // a width that reads takes the note away, and leaving the box then says nothing new
            shell.Say("-");
            box.Focus(NavigationMethod.Tab);
            Settle();
            box.Text = "0.2";
            Settle();
            Assert.False(note.IsVisible);
            Assert.Equal("", vm.WidthNote);
            Hit(window, Key.Tab);
            Assert.Equal("-", shell.Toast);
            window.Close();
        });
    }

    // ── K3, K9, K10, K11: Make it yours ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void K3_Make_it_yours_keeps_the_keys_on_a_moved_row_and_after_Reset_and_Reset_all_keys()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("yours", window, shell);
            Settle();
            var vm = shell.Yours;
            var v = (YoursView)view()!;
            var tiles = v.FindControl<ItemsControl>("TileList")!;
            var panels = v.FindControl<ItemsControl>("PanelList")!;
            var keys = v.FindControl<ItemsControl>("KeyList")!;
            Assert.True(vm.Tiles.Count >= 4 && vm.Panels.Count >= 3);

            // Down on a middle tile: the keys stay on that tile's Down, and where it went is said
            var row = vm.Tiles[1];
            var down = ButtonOf(tiles, 1, 2)!;
            down.Focus(NavigationMethod.Tab);
            Settle();
            down.Command!.Execute(null);
            Settle();
            Assert.Same(row, vm.Tiles[2]);
            Assert.True(Same(ButtonOf(tiles, 2, 2)!, window), "after Down: " + Focused(window));
            Assert.Same(row, ((Control)Focused(window)!).DataContext);
            Assert.Equal(Loc.F("Yours.MovedTo", row.Label, "3", vm.Tiles.Count.ToString(Loc.Culture)), shell.Toast);

            // Down on the next-to-last panel: at the end Down turns off, so the keys go to its Up
            int n = vm.Panels.Count;
            var panel = vm.Panels[n - 2];
            var pdown = ButtonOf(panels, n - 2, 2)!;
            pdown.Focus(NavigationMethod.Tab);
            Settle();
            pdown.Command!.Execute(null);
            Settle();
            Assert.Same(panel, vm.Panels[n - 1]);
            Assert.True(Same(ButtonOf(panels, n - 1, 1)!, window), "after Down to the end: " + Focused(window));

            // Reset on a changed key: Reset turns off, the keys go to that row's Change
            int at = 2;
            var key = vm.KeyRows[at];
            key.ChangeCommand.Execute(null);
            Assert.True(vm.CaptureKey(Key.J, true, false, true));
            Settle();
            Assert.True(key.IsChanged);
            var reset = ButtonOf(keys, at, 3)!;
            reset.Focus(NavigationMethod.Tab);
            Settle();
            reset.Command!.Execute(null);
            Settle();
            Assert.False(key.IsChanged);
            Assert.True(Same(ButtonOf(keys, at, 2)!, window), "after Reset: " + Focused(window));

            // Reset all keys (asked first): Reset all turns off, the keys go to the first Change
            key.ChangeCommand.Execute(null);
            Assert.True(vm.CaptureKey(Key.J, true, false, true));
            Settle();
            var all = v.FindControl<Button>("ResetAllButton")!;
            Assert.True(all.IsEffectivelyEnabled);
            all.Focus(NavigationMethod.Tab);
            Settle();
            all.Command!.Execute(null);
            Settle();
            Assert.True(shell.ConfirmOpen);
            shell.Answer("primary");
            Settle();
            Assert.False(vm.AnyKeyChanged);
            Assert.True(Same(ButtonOf(keys, 0, 2)!, window), "after Reset all keys: " + Focused(window));
            window.Close();
        });
    }

    [Fact]
    public void K9_K10_K11_Make_it_yours_opens_on_the_text_size_in_percent_and_Change_says_the_keys()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (_, _, view) = OpenSheet("yours", window, shell);
            Settle();
            var vm = shell.Yours;
            var v = (YoursView)view()!;
            var slider = v.FindControl<Slider>("First")!;
            Assert.Same(slider, Focused(window));   // K9: the top of the sheet, not Layout name halfway down
            Assert.Equal(100, slider.Minimum);      // K10: whole percents, as the screen shows them
            Assert.Equal(200, slider.Maximum);
            Assert.Equal(Math.Round(shell.TextScale * 100), slider.Value);
            double before = shell.TextScale;
            try
            {
                Hit(window, Key.Right);
                Assert.Equal(slider.Value / 100, shell.TextScale, 6);
                Assert.True(shell.TextScale > before);
            }
            finally { shell.SetTextScale(before); Settle(); }

            // K11: each Change button says the keys it has now, or that it has none
            var keys = v.FindControl<ItemsControl>("KeyList")!;
            var row = vm.KeyRows.First(r => r.KeysText.Length > 0 && r.KeysText != Loc.T("Yours.NoKeys"));
            int at = vm.KeyRows.IndexOf(row);
            string name = AutomationProperties.GetName(ButtonOf(keys, at, 2)!)!;
            Assert.Equal(row.ChangeName, name);
            Assert.StartsWith(Loc.F("Yours.ChangeKeysOf", row.Label), name);
            Assert.NotEqual(Loc.F("Yours.ChangeKeysOf", row.Label), name);
            row.ChangeCommand.Execute(null);
            Assert.True(vm.CaptureKey(Key.Back, false, false, false));
            Settle();
            Assert.Equal(Loc.F("Yours.ChangeKeysNow", Loc.F("Yours.ChangeKeysOf", row.Label), Loc.T("Yours.NoKeys")), AutomationProperties.GetName(ButtonOf(keys, at, 2)!));
            shell.ResetKeys();
            window.Close();
        });
    }

    // ── K4: the shortcut list ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void K4_the_shortcut_list_takes_the_keys_and_scrolls_by_them_in_German_at_150_percent()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("de");
            try
            {
                var (window, shell, _) = Start();
                using var _shell = shell;
                double before = shell.TextScale;
                try
                {
                    shell.SetTextScale(1.5);
                    Settle();
                    var (_, _, view) = OpenSheet("shortcuts", window, shell);
                    Settle();
                    var v = view()!;
                    var list = v.FindControl<ScrollViewer>("First")!;
                    Assert.Same(list, Focused(window));
                    Assert.Equal(Loc.T("Keys.ListName"), AutomationProperties.GetName(list));
                    Assert.True(list.Extent.Height > list.Viewport.Height, $"the list fits ({list.Extent.Height} in {list.Viewport.Height}): nothing to scroll");
                    // the card stays inside the window
                    var bottom = list.TranslatePoint(new Point(0, list.Bounds.Height), window)!.Value.Y;
                    Assert.True(bottom <= window.Bounds.Height + 0.5, $"the list ends at {bottom}, past the window ({window.Bounds.Height})");

                    Hit(window, Key.Down);
                    Assert.True(list.Offset.Y > 0);
                    Hit(window, Key.End);
                    Assert.Equal(list.Extent.Height - list.Viewport.Height, list.Offset.Y, 1);
                    Hit(window, Key.Home);
                    Assert.Equal(0, list.Offset.Y, 3);
                    Hit(window, Key.PageDown);
                    Assert.True(list.Offset.Y > 0);
                    Hit(window, Key.PageUp);
                    Assert.Equal(0, list.Offset.Y, 3);
                }
                finally { shell.SetTextScale(before); }
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }

    // ── K7: paired boxes ─────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("spreads")]
    [InlineData("assist-temp")]
    public void K7_each_box_in_Spreads_and_the_temperature_assistant_has_a_name_of_its_own(string which)
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (open, _, view) = OpenSheet(which, window, shell);
            Settle();
            Assert.True(open());
            var v = view()!;
            Assert.Empty(SameNames(v));
            var named = v.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible).Select(AutomationProperties.GetName).ToList();
            if (which == "assist-temp")
            {
                Assert.Contains(Loc.F("Common.RowName", Loc.T("Assist.PtHot"), Loc.T("Assist.PtTemperature")), named);
                Assert.Contains(Loc.F("Common.RowName", Loc.T("Assist.PtHot"), Loc.T("Assist.PtVelocity")), named);
                Assert.Contains(Loc.F("Common.RowName", Loc.T("Assist.PtCold"), Loc.T("Assist.PtVelocity")), named);
            }
            else Assert.Contains(Loc.F("Spreads.SdName", shell.Spreads.Rows[0].Title), named);
            window.Close();
        });
    }
}
