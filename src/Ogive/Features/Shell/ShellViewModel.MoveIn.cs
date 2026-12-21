using Grt.Core;
using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The moving-in wizard's place in the shell. At the first run it looks for an existing
/// GMP or Gordon's Reloading Tool setup before the tour, and opens only when it found one; it opens again from search.
/// Using a setup goes through the shell's own "Choose database…" (<see cref="UseDatabase(string)"/>) and its settings
/// properties, so nothing new writes the user's preferences. The originals are only read.</summary>
public sealed partial class ShellViewModel
{
    public MoveIn.MoveInViewModel MoveIn { get; } = new();

    /// <summary>The places the wizard looks on this computer; set by the app only, so tests never look at real folders.
    /// Null: the wizard looks only where the user points it, and the first run skips it.</summary>
    public Func<IReadOnlyList<MoveInPlace>>? MoveInPlaces { get; set; }

    /// <summary>Ogive's own loads folder (copied loads go there); the loads folder given at start when not set.</summary>
    public string? OwnLoadsFolder { get; set; }

    bool _moveInWired;

    /// <summary>The first run's look, ended once the wizard is open or the tour has started (tests await it).</summary>
    public Task MoveInFirstRun { get; private set; } = Task.CompletedTask;

    void WireMoveIn()
    {
        if (_moveInWired) return;
        _moveInWired = true;
        // the user folder Ogive already uses (GMP's own, by default) is not offered again
        MoveIn.Places = () => (MoveInPlaces?.Invoke() ?? []).Where(p => !InUse(p)).ToList();
        MoveIn.PickFolder = title => Host?.PickFolderAsync(title) ?? Task.FromResult<string?>(null);
        MoveIn.LoadsTarget = () => OwnLoadsFolder ?? _loadsFolder;
        MoveIn.Use = UseMovedIn;
    }

    /// <summary>A place whose user folder is the one Ogive uses now.</summary>
    bool InUse(MoveInPlace place)
    {
        try
        {
            return BringBack.SameFolder(place.Folder, _userChoice.Folder)
                || BringBack.SameFolder(System.IO.Path.Combine(place.Folder, UserDb.PortableFolderName), _userChoice.Folder);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or System.IO.PathTooLongException) { return false; }
    }

    /// <summary>Opens the wizard from search; it looks again.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenMoveIn()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        WireMoveIn();
        MoveIn.Open();
    }

    /// <summary>The first run, before the tour: true when the wizard is looking (the tour then starts once it closes, or
    /// at once when nothing was found).</summary>
    bool MoveInFirst()
    {
        if (Prefs.MoveInDone || MoveInPlaces == null) return false;
        Prefs.MoveInDone = true;
        Prefs.Save();
        WireMoveIn();
        void Tour()
        {
            if (Prefs.TourDone || TourOpen) return;
            if (ConfirmOpen) _tourAfterNotice = true; else StartTour();
        }
        MoveIn.Closed = Tour;
        MoveInFirstRun = MoveIn.FirstRunAsync(() => { MoveIn.Closed = null; Tour(); });
        return true;
    }

    /// <summary>Uses what the wizard brought: the setup where it is, or the copy it made; then the settings. The report's
    /// done lines.</summary>
    IReadOnlyList<string> UseMovedIn(MoveInSetup setup, bool inPlace, MoveInChoice what, MoveInResult? copy)
    {
        var done = new List<string>();
        if (inPlace)
        {
            if ((what.Entries || what.Powders) && setup.CanUseInPlace)
            {
                string folder = Core.MoveIn.InPlaceFolder(setup);
                if (UseDatabase(folder)) done.Add(Loc.F("MoveIn.Done.InPlace", _userChoice.Folder));
                else done.Add(Loc.F("MoveIn.Done.InPlaceRefused", folder));
            }
            if (what.Loads && setup.Loads != null) UseLoadsFolder(setup.Loads, done, Loc.F("MoveIn.Done.LoadsInPlace", setup.Loads));
        }
        else if (copy != null)
        {
            if (copy.UserFolder != null)
            {
                if (UseDatabase(copy.UserFolder)) done.Add(Loc.F("MoveIn.Done.Copied", copy.Entries, copy.Powders, copy.UserFolder));
                else done.Add(Loc.F("MoveIn.Done.CopiedNotUsed", copy.UserFolder));
            }
            if (copy.Loads > 0)
            {
                string own = OwnLoadsFolder ?? _loadsFolder;
                UseLoadsFolder(own, done, Loc.F("MoveIn.Done.LoadsCopied", copy.Loads, own));
                Prefs.LoadsFolder = "";
                Prefs.Save();
            }
        }
        if (what.Settings) UseMovedInSettings(setup.Settings, done);
        if (what.Powders) done.Add(Loc.T("MoveIn.Done.NextStart"));   // the BNP1 store is read at start, with the database
        return done;
    }

    void UseLoadsFolder(string folder, List<string> done, string line)
    {
        bool own = OwnLoadsFolder is { } o && Core.Store.BrassLots.PathComparer.Equals(System.IO.Path.GetFullPath(o), System.IO.Path.GetFullPath(folder));
        Prefs.LoadsFolder = own ? "" : folder;
        Prefs.Save();
        _loadsFolder = folder;
        ShowLibrary();
        done.Add(line);
    }

    void UseMovedInSettings(MoveInSettings s, List<string> done)
    {
        var parts = new List<string>();
        if (s.Imperial is { } imperial)
        {
            SetAllUnits(imperial);
            parts.Add(Loc.T(imperial ? "MoveIn.Part.Imperial" : "MoveIn.Part.Metric"));
        }
        if (s.Language is { } code)
        {
            UseLanguage(code);
            parts.Add(Loc.Languages.First(l => l.Code == code).Name);
        }
        bool model = false;
        if (s.HeatLoss is { } heat) { HeatLoss = heat; model = true; }
        if (s.Covolume is { } covolume) { Covolume = covolume; model = true; }
        if (model) parts.Add(Loc.T("MoveIn.Part.Model"));
        if (s.ChronoDistanceM != null || s.HalfNodes != null)
        {
            if (s.ChronoDistanceM is { } d) Prefs.ChronoDistanceM = d;
            if (s.HalfNodes is { } half) { Prefs.HalfNodes = half; Canvas.HalfNodes = half; Ladder.HalfNodes = half; }
            Prefs.Save();
            parts.Add(Loc.T("MoveIn.Part.Obt"));
        }
        if (parts.Count > 0) done.Add(Loc.F("MoveIn.Done.Settings", string.Join(", ", parts)));
    }

    /// <summary>The search box's action for it.</summary>
    IEnumerable<PaletteItem> MoveInActions(string g)
    {
        yield return new("down", Loc.T("MoveIn.Action"), Loc.T("MoveIn.ActionDetail"), "", g, OpenMoveIn);
    }
}
