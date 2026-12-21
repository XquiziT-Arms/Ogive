using Ogive.Core;

namespace Ogive.Features.Shell;

public sealed partial class ShellViewModel
{
    /// <summary>Takes a load off Recent loads. The file stays, and so does its tab when it is open; a load in
    /// the Loads folder is then listed there. Opening or saving it puts it back.</summary>
    public void RemoveFromRecent(string path)
    {
        if (AnyOverlay) return;
        int place = Library.Recent.ToList().FindIndex(c => c.Path == path);
        if (!Prefs.Forget(path)) return;
        Prefs.Save();
        RecentChanged?.Invoke();
        ShowLibrary();
        Say(Loc.F("Library.Removed0FromRecent", System.IO.Path.GetFileNameWithoutExtension(path)), here: true);
        Library.TellRemoved(Math.Max(0, place));
    }
}
