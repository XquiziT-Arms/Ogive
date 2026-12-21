using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Powder Calibration's Undo has a key on its sheet. The sheet is modal, so the window's
/// own Undo and the search box are shut while it is open.</summary>
public sealed class SturdyUiTests
{
    static void Settle() { for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); }

    static void Press(Window w, PhysicalKey key, RawInputModifiers mods)
    {
        w.KeyPressQwerty(key, mods);
        w.KeyReleaseQwerty(key, mods);
        Settle();
    }

    [Fact]
    public void The_command_key_with_Z_takes_back_the_calibration_sheets_last_Save_but_not_in_a_text_box()
    {
        HeadlessUi.Run(() =>
        {
            using var shell = TestHome.Shell();
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            window.Show();
            Settle();
            // the first load with measured charges, which opens the sheet itself (else a question offers load files)
            foreach (string path in Directory.GetFiles(GmpLoads.Folder, "*.grtload").Order(StringComparer.Ordinal))
            {
                if (!shell.OpenPath(path)) continue;
                Settle();
                shell.OpenCalibration();
                Settle();
                if (shell.Calib.IsOpen) break;
                if (shell.ConfirmOpen) shell.Answer("cancel");
                Settle();
            }
            if (!shell.Calib.IsOpen) { window.Close(); Assert.Skip("no load here opens the calibration sheet"); return; }
            // the system's own Undo key, as a text box has it (⌘ on a Mac; the headless platform says Ctrl)
            var undoKey = Avalonia.Application.Current!.PlatformSettings!.HotkeyConfiguration.Undo[0];
            Assert.Equal(Key.Z, undoKey.Key);
            var cmd = (undoKey.KeyModifiers.HasFlag(KeyModifiers.Meta) ? RawInputModifiers.Meta : 0) | (undoKey.KeyModifiers.HasFlag(KeyModifiers.Control) ? RawInputModifiers.Control : 0);
            int undone = 0;
            bool loadUndo = shell.Session!.CanUndo;
            shell.Calib.AddWrite(() => undone++);
            shell.Calib.AddWrite(() => undone++);
            var view = window.GetVisualDescendants().OfType<Ogive.Features.Calib.CalibView>().First();

            // the keys are in the sheet's first box (it takes them when it opens), with no typing of its own to take
            // back: the key takes back one Save at a time
            Assert.True(shell.Calib.CanUndo);
            Press(window, PhysicalKey.Z, cmd);
            Assert.Equal(1, undone);
            Press(window, PhysicalKey.Z, cmd | RawInputModifiers.Shift);   // not Redo, not Undo
            Assert.Equal(1, undone);

            // typing in the box: the key takes that back first, then the sheet's Save
            var box = Assert.IsType<TextBox>(window.FocusManager!.GetFocusedElement());
            string was = box.Text ?? "";
            window.KeyTextInput("7");
            Settle();
            Assert.NotEqual(was, box.Text);
            Press(window, PhysicalKey.Z, cmd);
            Assert.Equal(was, box.Text);
            Assert.Equal(1, undone);
            Press(window, PhysicalKey.Z, cmd);
            Assert.Equal(2, undone);
            Assert.False(shell.Calib.CanUndo);
            Press(window, PhysicalKey.Z, cmd);   // nothing left: nothing happens, and the load behind is not undone
            Assert.Equal(2, undone);
            Assert.True(shell.Calib.IsOpen);
            Assert.Equal(loadUndo, shell.Session.CanUndo);

            // Enter in a box takes what was typed, as leaving it does, and starts no fit
            Assert.True(box.IsFocused);
            string status = shell.Calib.Status;
            string Kept() => (string)box.DataContext!.GetType().GetProperty("Text")!.GetValue(box.DataContext)!;
            string before = Kept();
            window.KeyTextInput("7");
            Settle();
            Assert.Equal(before, Kept());   // not taken while typing
            Press(window, PhysicalKey.Enter, RawInputModifiers.None);
            Assert.False(shell.Calib.Busy);
            Assert.Equal(status, shell.Calib.Status);
            Assert.True(shell.Calib.IsOpen);
            Assert.NotEqual(before, Kept());
            _ = shell.Calib.Close();
            Settle();
            window.Close();
        });
    }
}
