using Ogive.Core;
using Ogive.Features.Lessons;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The lessons sheet's place in the shell. Kept apart from the shell's main file, which only
/// lists the sheet with the others, calls <see cref="WireLessons"/> and <see cref="LessonsActions"/>.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The lessons: twelve short guided lessons on a made-up sample, run through GMP's engine. It never reads
    /// or changes the load open; the only thing it keeps is which lessons are done (ids in the preferences).</summary>
    public LessonsViewModel Lessons { get; } = new();

    /// <summary>The sheet joins the others: modal, it holds the pages like they do, and its done marks go to the
    /// preferences.</summary>
    void WireLessons()
    {
        Lessons.Prefs = Prefs;
        Lessons.SaveProgress = () => Prefs.Save();
        Lessons.PropertyChanged += (who, e) =>
        {
            if (e.PropertyName is not ("IsOpen" or null or "")) return;
            OnPropertyChanged(nameof(SheetHoldsLoad));
            CrashLog.NoteSheet(Page.ToString(), who);
        };
    }

    /// <summary>Opens the sheet at a lesson (the first not done by default). Not under another sheet, a question or the
    /// tour.</summary>
    public void OpenLessons(string? lesson = null)
    {
        if (ConfirmOpen || TourOpen || (SheetHoldsLoad && !Lessons.IsOpen) || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Lessons.Open(Units, lesson);
    }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void ShowLessons() => OpenLessons();

    /// <summary>The search box's action: the lessons.</summary>
    IEnumerable<PaletteItem> LessonsActions(string g)
    {
        yield return new("star", Loc.T("Lessons.Title"), Loc.T("Lessons.ActionDetail"), "", g, () => OpenLessons());
    }
}
