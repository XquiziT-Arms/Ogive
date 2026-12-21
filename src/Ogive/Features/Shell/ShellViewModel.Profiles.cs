using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Profiles sheet's place in the shell. Kept apart from the shell's main file, which
/// only lists the sheet with the others and calls <see cref="ProfilesActions"/>. Every other sheet follows the profile
/// through <see cref="AppPaths.DataFolder"/> (its side files) and the loads folder the app hands in; nothing here holds
/// another profile's data.</summary>
public sealed partial class ShellViewModel
{
    public Profiles.ProfilesViewModel Profiles { get; } = new();

    /// <summary>The default profile's loads folder (beside the app); the app sets it, tests may.</summary>
    public string? AppLoadsFolder { get; set; }

    bool _profilesWired;

    void WireProfiles()
    {
        if (_profilesWired) return;
        _profilesWired = true;
        Profiles.Settings = () => Prefs;
        Profiles.LoadsOf = ProfileLoads;
        Profiles.Leave = async () => !MustAskToQuit || await CanQuitAsync();
        Profiles.Restart = ticket =>
        {
            ProfileSession.RestartTicket = ticket;
            if (Host is { } host) host.Restart();
        };
        Profiles.Ask = async (title, text, yes) => await ConfirmAsync(title, text, yes, "", null, danger: true) == "primary";
        Profiles.CopiedIn = ShowLibrary;
    }

    /// <summary>A profile's loads folder: the one in use is the shell's own (a moved-in folder too).</summary>
    string ProfileLoads(string id)
    {
        var service = Profiles.Service();
        if (id == Profiles.InUse()) return _loadsFolder;
        return service.LoadsOf(id, AppLoadsFolder ?? System.IO.Path.Combine(service.Root, "Loads"));
    }

    /// <summary>Opens the Profiles sheet.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenProfiles()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireProfiles();
        Profiles.Open();
    }

    /// <summary>At the start: the profile last in use has a password and this start did not open it, so Ogive is in the
    /// default profile and the sheet asks for the password (nothing of the locked one was opened).</summary>
    public void AskProfileUnlock()
    {
        if (ProfileSession.AskUnlock.Length == 0) return;
        WireProfiles();
        Profiles.OpenToUnlock(ProfileSession.AskUnlock);
        ProfileSession.AskUnlock = "";
    }

    /// <summary>At the start, locked profiles the start found too big to seal (their files
    /// are open on disk) open the sheet, whose note names them. Nothing happens when there are none, or when the sheet is
    /// already open (the unlock question opened it; its note names them too).</summary>
    public void TellProfilesNotSealed()
    {
        if (ProfileSession.NotSealed.Count == 0) return;
        WireProfiles();
        Profiles.TellNotSealed();
    }

    /// <summary>The search box's actions: the sheet, and a quick switch to each other profile.</summary>
    IEnumerable<PaletteItem> ProfilesActions(string g)
    {
        yield return new("swap", Loc.T("Profiles.Title"), Loc.T("Profiles.Detail"), "", g, OpenProfiles);
        var service = Profiles.Service();
        if (!service.Any) yield break;
        foreach (var p in service.List(Profiles.InUse()).Where(p => !p.Active))
        {
            var info = p;
            string name = p.IsDefault && p.Name.Length == 0 ? Loc.T("Profiles.DefaultName") : p.Name;
            yield return new("swap", Loc.F("Profiles.SwitchTo", name), p.Locked ? Loc.T("Profiles.SwitchLockedDetail") : Loc.T("Profiles.SwitchDetail"), "", g, () => SwitchProfile(info))
            {
                // one id per profile in every language (the recent list keeps it), found by "switch profile" too
                Id = "profile:" + p.Name,
                Aliases = ["switch profile", "profile " + name],
            };
        }
    }

    /// <summary>A quick switch from search: straight away for a profile without a password; the sheet asks for a locked one's.</summary>
    void SwitchProfile(ProfileInfo info)
    {
        OpenProfiles();
        if (Profiles.Rows.FirstOrDefault(r => r.Id == info.Id) is not { } row) return;
        Profiles.Select(row);
        if (!info.Locked) _ = Profiles.SwitchAsync();
    }
}
