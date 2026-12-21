using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.Shell;

namespace Ogive.Shots;

/// <summary>The Edit history sheet, a "what if" scratch copy with its banner, the offer of the
/// last run's drafts, and the question before a save over a load another program changed.</summary>
static partial class Program
{
    static void EditingScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        using var shell = Shell(dark, _loads);
        shell.DraftsFolder = Path.Combine(_data, "shots-drafts-" + tag);
        shell.OpenPath(loads[0]);
        var win = Window(shell);
        Settle(400);
        var s = shell.Session!;
        double c0 = s.GetBase(Fields.Charge);
        s.SetBase(Fields.Charge, c0 * 0.99);
        s.SetBase(Fields.Oal, s.GetBase(Fields.Oal) - 2e-4);
        s.SetBase(Fields.Charge, c0 * 0.98);
        s.Undo();
        shell.ToastOpen = false;

        // the history: the load's steps, the one undone greyed, a what-if to start
        shell.OpenEditHistory();
        Settle(300);
        Save(win, $"editing-history-{tag}");
        Names(win, "editing-history");
        shell.EditHistory.Close();

        // a scratch copy: its banner over the canvas, Keep, Compare and Throw away
        shell.StartWhatIf();
        shell.Session!.SetBase(Fields.Charge, c0 * 0.96);
        shell.ToastOpen = false;
        Settle(400);
        Save(win, $"editing-whatif-{tag}");
        Names(win, "editing-whatif");
        shell.ThrowAwayWhatIf();
        Settle(200);

        // the load's file changed by another program: Save asks first
        File.AppendAllText(s.Path!, "\n");
        var saving = shell.SaveAsync();
        Settle(300);
        Save(win, $"editing-outside-{tag}");
        Names(win, "editing-outside");
        shell.Answer("cancel");
        saving.Wait(5000);

        // the last run's drafts, offered at the start
        Drafts.Write(new DraftInfo(Drafts.NewId(), s.Path!, s.Title, "", DateTime.UtcNow, false), s.Doc.Snapshot(), shell.DraftsFolder);
        shell.ReadLastRun();
        var offer = shell.OfferDraftsAsync();
        Settle(300);
        Save(win, $"editing-drafts-{tag}");
        Names(win, "editing-drafts");
        shell.Answer("secondary");
        offer.Wait(5000);
        s.Undo();
        s.Undo();
        win.Close();
    }
}
