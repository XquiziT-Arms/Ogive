using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Notes;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Picking a note keeps the keyboard on its row (the rows are not rebuilt), and when the
/// control with the keys goes away (Move up at the top, a note deleted) the keys go to the chosen note.</summary>
public sealed class NotesUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    static (MainWindow Window, ShellViewModel Shell, NotesView View) Start()
    {
        Loc.Use("en");
        var shell = TestHome.Shell();
        string path = Path.Combine(TestHome.NewFolder("notes-ui"), "notes.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        Assert.True(shell.OpenPath(path));
        var doc = shell.Session!.Doc;
        foreach (var t in new[] { "Alpha", "Bravo", "Charlie" }) Notes.Add(doc, t, new DateOnly(2026, 12, 5));
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        Settle();
        shell.OpenNotes();
        Settle();
        var view = window.GetVisualDescendants().OfType<NotesView>().First(v => v.IsEffectivelyVisible);
        return (window, shell, view);
    }

    static List<SegButton> RowButtons(NotesView view) =>
        view.GetVisualDescendants().OfType<SegButton>().Where(b => b.IsEffectivelyVisible && b.DataContext is NoteRow).ToList();

    static Control? Focused(Window w) => w.FocusManager?.GetFocusedElement() as Control;

    [Fact]
    public void Picking_a_note_with_the_keyboard_keeps_the_focus_on_its_row_and_the_row_is_the_same_control()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, view) = Start();
            using var _ = shell;
            var rows = RowButtons(view);
            var bravo = rows.Single(b => ((NoteRow)b.DataContext!).Title == "Bravo");
            bravo.Focus(NavigationMethod.Tab);
            Settle();
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Settle();
            Assert.Equal("Bravo", shell.Notes.TitleText);
            Assert.True(bravo.IsOn);
            Assert.Same(bravo, RowButtons(view).Single(b => ((NoteRow)b.DataContext!).Title == "Bravo"));   // not rebuilt
            Assert.Same(bravo, Focused(window));

            // a title typed, then another note picked: the edit is written and the rows are the same controls
            shell.Notes.TitleText = "Bravo two";
            var charlie = RowButtons(view).Single(b => ((NoteRow)b.DataContext!).Title == "Charlie");
            shell.Notes.SelectCommand.Execute(charlie.DataContext);
            Settle();
            Assert.Equal("Charlie", shell.Notes.TitleText);
            Assert.Same(bravo, RowButtons(view).Single(b => ((NoteRow)b.DataContext!).Title == "Bravo two"));
            shell.Notes.Close();
            Settle();
        });
    }

    [Fact]
    public void Move_up_to_the_top_and_deleting_the_last_note_put_the_keys_on_the_chosen_note_or_on_Add()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, view) = Start();
            using var _ = shell;
            var notes = shell.Notes;
            // the second of the user's notes, moved up until it is first among them
            int first = notes.Rows.ToList().FindIndex(r => r.Title == "Alpha");
            notes.SelectCommand.Execute(notes.Rows.Single(r => r.Title == "Bravo"));
            Settle();
            var up = view.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Command == notes.MoveUpCommand);
            while (notes.Rows.ToList().FindIndex(r => r.Title == "Bravo") > 0)
            {
                up.Focus(NavigationMethod.Tab);
                notes.MoveUpCommand.Execute(null);
                Settle();
            }
            Assert.False(notes.CanMoveUp);
            var focused = Focused(window);
            Assert.NotNull(focused);
            Assert.Equal("Bravo", (focused!.DataContext as NoteRow)?.Title);
            Assert.True(first >= 0);

            // every note deleted with the Delete button: the last one hides it, and the keys go to Add
            var delete = view.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Command == notes.DeleteCommand);
            while (notes.HasNotes)
            {
                delete.Focus(NavigationMethod.Tab);
                notes.DeleteCommand.Execute(null);
                Settle();
            }
            Assert.Equal("AddButton", Focused(window)?.Name);
            notes.Close();
            Settle();
        });
    }
}
