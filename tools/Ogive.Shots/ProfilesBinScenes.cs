using Ogive.Core;
using Ogive.Features.Profiles;

namespace Ogive.Shots;

/// <summary>The Profiles sheet with deleted profiles in it: "Deleted profiles, kept 30 days" with its two
/// rows (one locked) and Bring back, then a profile whose name is taken, asked for a new one. Over its own scratch registry
/// (never the user's), made new for each theme so the bin is the same in every shot.</summary>
static partial class Program
{
    static void ProfilesBinScenes(Ogive.Features.Shell.ShellViewModel shell, Avalonia.Controls.Window win, string tag)
    {
        string folder = Path.Combine(_data, "shots-profiles-bin-" + tag);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        var svc = new Ogive.Core.Profiles.ProfileService(folder);
        var day = new DateTime(2026, 12, 7);
        var ann = svc.Create("Ann", new Prefs(), day);
        var bob = svc.Create("Bob", new Prefs(), day);
        var cy = svc.Create("Cy", new Prefs(), day);
        svc.SetPassword(cy.Id, "", null, "shots password 1", out _);
        svc.Delete(ann.Id, "", null, out _);
        svc.Delete(cy.Id, "", "shots password 1", out _);
        svc.Create("Ann", new Prefs(), day);   // Ann's name is taken again
        shell.Profiles.Service = () => svc;
        shell.OpenProfiles();
        Settle(300);
        Save(win, $"profiles-bin-{tag}");
        Names(win, "profiles-bin");
        shell.Profiles.BringBack(shell.Profiles.Bin.First(b => b.Title == "Ann"));
        Settle(300);
        Save(win, $"profiles-bin-taken-{tag}");
        Names(win, "profiles-bin-taken");
        shell.Profiles.Close();
        shell.Profiles.Service = () => _profiles ??= ShotsProfiles();
    }
}
