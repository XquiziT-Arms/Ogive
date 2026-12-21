using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Library;
using Ogive.Tests.Journeys;
using Avalonia.VisualTree;

namespace Ogive.Tests;

/// <summary>Clicking into a value to read it and leaving commits nothing. The value stays
/// unverified, no undo step is added and the load is not changed (so nothing is saved). A real edit still marks the
/// value "User entered", and so does typing the same digits back over a changed text, as GMP does.</summary>
public sealed class Review1310UiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    /// <summary>A load with every mark taken off, so each test starts from "Unverified".</summary>
    static LoadSession Fresh()
    {
        var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (var f in Verify.Inputs)
        {
            s.Doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            s.Doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
        }
        return s;
    }

    sealed record Rig(LoadSession Session, FieldViewModel Row, ScrubField Field, TextBox Elsewhere, Window Window) : IDisposable
    {
        public void Dispose() { Window.Close(); Session.Dispose(); }

        /// <summary>Click in: the box opens with the shown value, as a click with no drag or Enter/F2 does.</summary>
        public void ClickIn() { Field.BeginEdit(); Settle(); Assert.True(Field.Box.IsVisible); Assert.True(Field.Box.IsFocused); }

        /// <summary>Click away: the box loses the focus.</summary>
        public void ClickOut() { Elsewhere.Focus(); Settle(); Assert.False(Field.Box.IsVisible); }
    }

    static Rig Make(FieldDef def)
    {
        var s = Fresh();
        var row = new FieldViewModel(def, s, UnitSet.Metric);
        row.Refresh();
        var field = new ScrubField { Field = row };
        var elsewhere = new TextBox();
        var window = new Window { Content = new StackPanel { Children = { field, elsewhere } }, Width = 400, Height = 200 };
        window.Show();
        Settle();
        Assert.True(row.IsUnverified);
        Assert.False(s.CanUndo);
        return new(s, row, field, elsewhere, window);
    }

    [Fact]
    public void M1_clicking_into_a_value_and_leaving_leaves_it_unverified_with_no_undo_step_and_nothing_to_save() => HeadlessUi.Run(() =>
    {
        foreach (var def in new[] { Fields.CaseVolume, Fields.Oal, Fields.Charge })
        {
            using var rig = Make(def);
            bool changed = rig.Session.Changed;
            string raw = rig.Session.Doc.Get(def.Section, def.Name)!;
            rig.ClickIn();
            rig.ClickOut();
            Assert.True(rig.Row.IsUnverified, def.Name + " was marked by a click in and out");
            Assert.False(rig.Session.CanUndo, def.Name + " got an undo step from a click in and out");
            Assert.Equal(changed, rig.Session.Changed);
            Assert.Null(rig.Session.Doc.Get(def.Section, def.Name + Measured.EnteredSuffix));
            Assert.Equal(raw, rig.Session.Doc.Get(def.Section, def.Name));

            // Enter on an untouched box is the same: nothing to commit
            rig.ClickIn();
            rig.Field.Box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Settle();
            Assert.False(rig.Field.Box.IsVisible);
            Assert.True(rig.Row.IsUnverified);
            Assert.False(rig.Session.CanUndo);
        }
    });

    [Fact]
    public void M1_a_real_edit_still_marks_the_value_user_entered() => HeadlessUi.Run(() =>
    {
        using var rig = Make(Fields.Oal);
        rig.ClickIn();
        rig.Field.Box.Text = "71.5";
        rig.ClickOut();
        Assert.True(rig.Row.IsEntered);
        Assert.True(rig.Session.CanUndo);
        Assert.Equal(71.5, Format.UnitOf(Fields.Oal, UnitSet.Metric).FromBase(rig.Session.GetBase(Fields.Oal)), 6);
    });

    [Fact]
    public void M1_typing_the_same_digits_back_over_a_changed_text_still_marks_it() => HeadlessUi.Run(() =>
    {
        using var rig = Make(Fields.CaseVolume);
        double before = rig.Session.GetBase(Fields.CaseVolume);
        rig.ClickIn();
        string shown = rig.Field.Box.Text!;
        rig.Field.Box.Text = "";       // the user wipes the box …
        rig.Field.Box.Text = shown;    // … and types the same digits again
        rig.ClickOut();
        Assert.True(rig.Row.IsEntered);
        Assert.Equal(before, rig.Session.GetBase(Fields.CaseVolume));   // the number itself is not touched
    });

    /// <summary>With no database, the button that helps is in sight at the start, beside the footer line
    /// that says there is none, while every section of the Library is still closed.</summary>
    [Fact]
    public void S7_with_no_database_the_help_button_shows_with_every_section_closed() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        Assert.False(run.Shell.HasDatabase);
        Assert.All(run.Shell.Library.Sections, x => Assert.False(x.IsOpen));
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        var help = library.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DatabaseHelpLink");
        Assert.True(help.IsEffectivelyVisible);
        Assert.Same(run.Shell.ShowDatabaseHelpCommand, help.Command);
    });
}
