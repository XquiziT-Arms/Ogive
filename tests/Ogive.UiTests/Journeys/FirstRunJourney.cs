using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;
using Avalonia.Controls;
using Avalonia.Input;
using Ogive.Controls;
using Page = Ogive.Features.Shell.Page;

namespace Ogive.Tests.Journeys;

/// <summary>Journey 1: a first-time user. No settings; the tour; a sample load; a change of charge and seating depth;
/// the canvas read back; undo and redo; save; quit; start again and find everything as it was left.</summary>
public class FirstRunJourney
{
    internal static FieldViewModel Field(ShellViewModel shell, FieldDef def) =>
        shell.Canvas.Groups.SelectMany(g => g.Fields).First(f => f.Def == def);

    [Fact]
    public void A_first_run_is_taught_then_works_then_is_found_as_left_after_a_restart() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        // a GMP folder the user has: found by choosing it
        string gmp = Directory.CreateDirectory(Path.Combine(home.Root, "GMP")).FullName;
        File.WriteAllText(Path.Combine(gmp, "GRTMultiPlatform.exe"), "");
        string gmpUser = Directory.CreateDirectory(Path.Combine(gmp, UserDb.PortableFolderName)).FullName;
        File.WriteAllText(Path.Combine(gmpUser, "propellant.xml"), "<x/>");
        string sample = home.CopyExample(GmpLoads.Examples[0]);

        string saved;
        double charge0, depth0;
        string velocity0;
        using (var first = home.Start())
        {
            var shell = first.Shell;
            Assert.False(File.Exists(home.PrefsFile));             // no settings yet
            Assert.True(shell.TourOpen);                           // the first run teaches
            Assert.Equal(Page.Canvas, shell.Page);
            Assert.True(shell.HasLoad);

            // the tour, step by step with its own button, to its end, then Home ("Welcome to Ogive"): the empty load it
            // opened to point at is closed again
            Button TourButton() => first.Find<Button>(b => b.Name == "Next" && b.Command == shell.TourNextCommand, "the tour's Next button");
            int seen = 1;
            while (!shell.TourLast)
            {
                first.Click(TourButton(), "the tour's Next button");
                seen++;
                Assert.True(shell.TourOpen);
                Assert.True(seen <= ShellViewModel.TourAll.Length);
            }
            first.Click(TourButton(), "the tour's last button");   // "I understand"
            Assert.False(shell.TourOpen);
            Assert.Equal(ShellViewModel.TourAll.Length, seen);
            Assert.Equal(Page.Library, shell.Page);
            Assert.Empty(shell.Tabs);
            Assert.False(shell.HasLoad);
            Assert.Equal(Loc.T("Library.WelcomeToOgive"), shell.Library.Greeting);
            Assert.True(shell.Prefs.TourDone);
            Assert.True(Prefs.Load().TourDone);                    // written at once, not only at quitting

            // the database: Library, Your entries, Choose…, and the folder picked in the system's dialog
            first.Click(first.Find<Control>(c => c is Button { Command: var g } && g == shell.GoLibraryCommand, "the Library place"), "the Library place");
            Assert.Equal(Page.Library, shell.Page);
            // the sections start closed: open Records and search with its header, as a person would
            first.Click(first.Find<Button>(b => b.Command == shell.Library.Records.ToggleCommand, "the Records and search header"), "the Records and search header");
            first.Click(first.Find<Button>(b => b.Command == shell.OpenEntriesCommand, "the Your entries tile"), "the Your entries tile");
            await first.Until(() => shell.Entries.IsOpen, "Your entries to open");
            first.Host.FolderAnswers.Enqueue(gmp);
            first.Click(first.Find<Button>(b => b.Command == shell.Entries.ChooseDatabaseNowCommand, "Choose database"), "Choose database");
            await first.Until(() => Prefs.Load().ChosenDatabase == gmp, "the chosen folder to be remembered");
            Assert.Contains("folder", first.Host.Asked);
            Assert.Equal(gmp, shell.Prefs.ChosenDatabase);
            first.Press(PhysicalKey.Escape);
            Assert.False(shell.Entries.IsOpen);

            // the sample is in the Loads folder on the Library page; the tour's empty load is already gone
            Assert.Equal(Page.Library, shell.Page);
            Assert.Contains(shell.Library.Folder, f => f.Path == sample);
            Assert.Empty(shell.Tabs);
            first.Click(first.Find<Button>(b => b.Command == shell.OpenRecentCommand && Equals(b.CommandParameter, sample), "the sample in the Loads folder"), "the sample");
            await first.Until(() => shell.Session?.Path == sample, "the sample to open");
            await first.Computed();
            Assert.Equal(sample, shell.Session!.Path);
            Assert.False(shell.Session.Changed);
            velocity0 = shell.Canvas.VelocityText;
            Assert.NotEqual("", velocity0);
            Assert.False(shell.Session.CanUndo);

            // change charge and seating depth by dragging their rows in the inspector, as a person does
            var charge = Field(shell, Fields.Charge);
            var depth = Field(shell, Fields.SeatingDepth);
            ScrubField Row(FieldDef def) => first.Find<ScrubField>(f => f.Field is FieldViewModel v && v.Def == def, "the row of " + def.Name);
            charge0 = shell.Session.GetBase(Fields.Charge);
            depth0 = shell.Session.GetBase(Fields.SeatingDepth);
            string chargeShown0 = charge.Text, depthShown0 = depth.Text;
            await first.Recomputed(() => first.Drag(Row(Fields.Charge), 22, "the charge"));
            await first.Recomputed(() => first.Drag(Row(Fields.SeatingDepth), -14, "the seating depth"));
            Assert.IsNotType<TextBox>(first.Focused);              // a drag changes the number; it does not open the box for typing
            double charge1 = shell.Session.GetBase(Fields.Charge), depth1 = shell.Session.GetBase(Fields.SeatingDepth);
            Assert.True(charge1 > charge0);
            Assert.True(depth1 < depth0);
            Assert.NotEqual(chargeShown0, charge.Text);
            Assert.NotEqual(depthShown0, depth.Text);
            Assert.True(shell.Session.Changed);                    // a changed load says so
            Assert.True(shell.MustAskToQuit);                      // and quitting now would ask first
            string velocity1 = shell.Canvas.VelocityText;
            Assert.NotEqual(velocity0, velocity1);                 // more powder: faster

            // undo undoes the seating depth, then the charge (one drag, one step); redo brings both back: by keys
            await first.Recomputed(() => first.Chord(PhysicalKey.Z));
            Assert.Equal(depth0, shell.Session.GetBase(Fields.SeatingDepth), 9);
            Assert.Equal(charge1, shell.Session.GetBase(Fields.Charge), 9);
            await first.Recomputed(() => first.Chord(PhysicalKey.Z));
            Assert.Equal(charge0, shell.Session.GetBase(Fields.Charge), 9);
            Assert.False(shell.Session.CanUndo);
            Assert.True(shell.Session.CanRedo);
            Assert.Equal(velocity0, shell.Canvas.VelocityText);
            await first.Recomputed(() => { first.Chord(PhysicalKey.Z, RawInputModifiers.Shift); first.Chord(PhysicalKey.Z, RawInputModifiers.Shift); });
            Assert.Equal(charge1, shell.Session.GetBase(Fields.Charge), 9);
            Assert.Equal(depth1, shell.Session.GetBase(Fields.SeatingDepth), 9);
            Assert.Equal(velocity1, shell.Canvas.VelocityText);

            // units and theme are part of how it was left: the bar's own buttons
            bool imperial0 = shell.Imperial, dark0 = shell.Dark;
            var unitsButton = first.Find<SegButton>(b => b.Command == (imperial0 ? shell.UseMetricCommand : shell.UseImperialCommand), "the other units");
            first.Click(unitsButton, "the other units");
            Assert.NotEqual(imperial0, shell.Imperial);
            Assert.NotEqual(velocity1, shell.Canvas.VelocityText);   // the same speed, in the other unit
            first.Click(first.Find<Button>(b => b.Command == shell.ToggleThemeCommand, "light or dark"), "light or dark");
            Assert.NotEqual(dark0, shell.Dark);
            bool imperial = shell.Imperial, dark = shell.Dark;

            // saving: quiet success, file written, no longer changed
            first.Chord(PhysicalKey.S);
            await first.Until(() => !shell.Session.Changed, "the save");
            saved = shell.Session.Path!;
            Assert.Equal(sample, saved);
            var onDisk = GrtLoadFile.Open(saved);
            Assert.Equal(charge1, LoadEdit.GetBase(onDisk, Fields.Charge), 9);
            Assert.Equal(depth1, LoadEdit.GetBase(onDisk, Fields.SeatingDepth), 9);

            Assert.True(await first.QuitAsync());                  // nothing unsaved: no question
            var left = Prefs.Load();
            Assert.Equal(imperial, left.Imperial);
            Assert.Equal(dark ? "dark" : "light", left.Theme);
            Assert.True(left.TourDone);
        }

        // start again: everything as left
        using (var again = home.Start())
        {
            var shell = again.Shell;
            Assert.False(shell.TourOpen);                          // the tour is not shown twice
            Assert.False(shell.HasLoad);
            Assert.Equal(Page.Library, shell.Page);
            Assert.Equal(gmp, shell.Prefs.ChosenDatabase);
            Assert.Contains(shell.Library.Recent, c => c.Path == saved);
            again.Click(again.Find<Button>(b => b.Command == shell.OpenRecentCommand && Equals(b.CommandParameter, saved), "the saved load among the recent ones"), "the recent load");
            await again.Until(() => shell.Session?.Path == saved, "the recent load to open");
            await again.Computed();
            Assert.Equal(shell.Prefs.Imperial, shell.Imperial);
            Assert.Equal(GrtLoadFile.Open(saved).Get("propellant", "mc"), shell.Session!.Text("propellant", "mc"));
            Assert.True(charge0 < shell.Session.GetBase(Fields.Charge));
            Assert.False(shell.Session.Changed);
            Assert.True(await again.QuitAsync());
        }
    });
}
