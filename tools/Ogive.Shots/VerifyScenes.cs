using Grt.Core;
using Ogive.Core;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ogive.Shots;

/// <summary>GMP's "User verified" marks. One load with all three states on screen (case length
/// verified, case volume and OAL user entered, the rest unverified), the "Not verified yet" note in the inputs and under
/// the result numbers, and the rest of the inputs open so CBTO and BBTO show their marks too.</summary>
static partial class Program
{
    static void VerifyScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        using var shell = Shell(dark, _loads);
        shell.OpenPath(loads[0]);
        var win = Window(shell);
        Settle(400);
        var s = shell.Session!;
        foreach (var f in Verify.Inputs)
        {
            s.Doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            s.Doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
        }
        s.Confirm(Fields.CaseLength);
        s.Confirm(Fields.BulletDiameter);
        s.Enter(Fields.CaseVolume);
        s.Enter(Fields.Oal);
        shell.Canvas.RefreshInputs();
        Settle(400);
        Save(win, $"verify-marks-{tag}");
        Names(win, "verify-marks");

        shell.Canvas.ShowAll = true;
        Settle(300);
        // the inputs scrolled to the end, where "All inputs" puts CBTO and BBTO under the projectile
        if (win.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(v => v.Name == "Inspector") is { } inspector)
        {
            inspector.ScrollToEnd();
            Settle(300);
        }
        Save(win, $"verify-all-inputs-{tag}");
        Names(win, "verify-all-inputs");
        shell.Canvas.ShowAll = false;

        // The note that explains the marks, as a second load is opened with values left, and its switch on the
        // About page. The first example load has some of them verified, so the marks are taken off a copy
        string copy = Path.Combine(_loads, "Round 82 note.grtload");
        var doc = GrtLoadFile.Open(loads[1]);
        foreach (var f in Verify.Inputs)
        {
            doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
        }
        GrtLoadFile.Save(doc, copy);
        shell.VerifyNotice = true;
        shell.OpenPath(copy);
        Settle(400);
        Save(win, $"verify-note-{tag}");
        Names(win, "verify-note");
        shell.Answer("cancel");
        shell.RunCommand("about");
        Settle(400);
        Save(win, $"verify-about-{tag}");
        // The update pop-up, from a made-up file (the shots never go online)
        shell.UpdateCurrent = "13.21.0";
        shell.FetchUpdate = _ => Task.FromResult(new Ogive.Core.UpdateInfo("13.22.0", null,
            "- Shot notes: a note on each shot, shown in the table and on the card.\n"
            + "- Ladder chart: the limit band follows the chosen powder.\n"
            + "- Help: the update check, in About and on Help's page list.\n"
            + "- Fixed: the search box lost its corners at 250 %."));
        _ = shell.CheckForUpdatesAsync();
        Settle(400);
        Save(win, $"verify-update-{tag}");
        shell.CloseUpdateCommand.Execute(null);
        shell.VerifyNotice = false;
        File.Delete(copy);
        win.Close();
    }
}
