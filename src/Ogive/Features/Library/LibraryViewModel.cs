using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Library;

public sealed record LoadCard(string Path, string Title, string Caliber, string Detail, string Charge, string Velocity,
    string VelocityUnit, string Pressure, double[] Spark, string When, string Tone, string Share)
{
    public bool HasShare => Share.Length > 0;
    /// <summary>What a screen reader calls the card's × button.</summary>
    public string RemoveName => Loc.F("Library.Remove0FromRecent", Title);
}

/// <param name="Where">The folder inside the Loads folder, when the file is not at its top.</param>
public sealed record FolderLoad(string Path, string Name, string Where);

/// <summary>One of the Library's collapsible sections under "Your database": a header (chevron, name, how
/// many tiles, one line of what is inside) and the tiles behind it. Open or closed is the user's, kept in the prefs.</summary>
public sealed partial class LibrarySection : ObservableObject
{
    readonly Action<LibrarySection> _changed;
    public LibrarySection(string id, string nameKey, string insideKey, string[] commands, Action<LibrarySection> changed)
    {
        Id = id; NameKey = nameKey; InsideKey = insideKey; Commands = commands; _changed = changed;
        _count = commands.Length;
    }

    public string Id { get; }
    public string NameKey { get; }
    public string InsideKey { get; }
    /// <summary>The tiles' commands on the shell, in the order they show (the XAML's, which a test holds to this list).</summary>
    public string[] Commands { get; }
    public string Name => Loc.T(NameKey);
    public string Inside => Loc.T(InsideKey);
    /// <summary>How many tiles the section shows (the database help on the last one comes and goes).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CountText))] int _count;
    public string CountText => Count.ToString(Loc.Culture);
    [ObservableProperty] bool _isOpen;

    partial void OnIsOpenChanged(bool value) => _changed(this);
    [RelayCommand] void Toggle() => IsOpen = !IsOpen;
    internal void Refresh() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Inside)); OnPropertyChanged(nameof(CountText)); }
}

/// <summary>Home: recent loads as cards, the loads in the Loads folder beside the app, and the ways to start.</summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    public ObservableCollection<LoadCard> Recent { get; } = [];
    public ObservableCollection<FolderLoad> Folder { get; } = [];

    // "Your database" in six sections, closed at the first run; Setup and learning first
    public LibrarySection Records { get; }
    public LibrarySection Components { get; }
    public LibrarySection Gear { get; }
    public LibrarySection Range { get; }
    public LibrarySection Model { get; }
    public LibrarySection Setup { get; }
    /// <summary>The sections in the order they show.</summary>
    public IReadOnlyList<LibrarySection> Sections { get; }
    Prefs? _prefs;
    bool _loadingOpen;

    public LibraryViewModel()
    {
        LibrarySection S(string id, string key, string[] commands) => new(id, $"Library.Sect.{key}.Name", $"Library.Sect.{key}.Inside", commands, SectionChanged);
        Records = S("records", "Records", ["OpenEntriesCommand", "OpenFindCommand", "OpenYourDataCommand", "OpenInsightsCommand", "OpenSeasonCommand", "OpenDbChangeCommand"]);
        Components = S("components", "Components", ["OpenBrassCommand", "OpenAllCasesCommand", "OpenBulletsCommand", "OpenLotsCommand", "OpenStockCommand", "OpenCastCommand"]);
        Gear = S("gear", "Gear", ["OpenRiflesCommand", "OpenHandgunsCommand", "OpenOpticsCommand", "OpenSuppressorCommand", "OpenEquipmentCommand"]);
        Range = S("range", "Range", ["OpenConditionsCommand", "OpenWeatherCommand", "OpenRangeHandsCommand", "OpenWorkupCommand", "OpenMatchesCommand", "OpenChecklistsCommand", "OpenPaperSheetCommand"]);
        Model = S("model", "Model", ["OpenBarrelTileCommand", "OpenSecondOpinionTileCommand", "OpenManualCommand", "OpenWildcatCommand", "OpenBulletDragCommand"]);
        Setup = S("setup", "Setup", ["OpenMoveInCommand", "OpenTransferCommand", "OpenProfilesCommand", "OpenPrivacyCommand", "ShowAccessCommand", "ShowLessonsCommand"]);
        Sections = [Setup, Records, Components, Gear, Range, Model];
    }

    void SectionChanged(LibrarySection _)
    {
        if (_loadingOpen || _prefs is not { } prefs) return;
        prefs.LibraryOpen = Sections.Where(s => s.IsOpen).Select(s => s.Id).ToList();
        prefs.Save();
    }

    [RelayCommand] void OpenAllSections() => SetAll(true);
    [RelayCommand] void CloseAllSections() => SetAll(false);

    void SetAll(bool open)
    {
        _loadingOpen = true;
        try { foreach (var s in Sections) s.IsOpen = open; }
        finally { _loadingOpen = false; }
        SectionChanged(Records);
    }

    /// <summary>Opens the section a tile is in, so a tile reached from code is on screen. False when no section has it.</summary>
    public bool Reveal(string command)
    {
        var section = Sections.FirstOrDefault(s => s.Commands.Contains(command, StringComparer.Ordinal));
        if (section == null) return false;
        section.IsOpen = true;
        return true;
    }

    /// <summary>The words follow the language; the open sections follow the profile's prefs.</summary>
    void ReadOpen(Prefs prefs)
    {
        _prefs = prefs;
        _loadingOpen = true;
        try { foreach (var s in Sections) s.IsOpen = prefs.LibraryOpen.Contains(s.Id, StringComparer.Ordinal); }
        finally { _loadingOpen = false; }
        foreach (var s in Sections) s.Refresh();
    }

    [ObservableProperty] bool _hasRecent;
    [ObservableProperty] bool _hasFolder;
    [ObservableProperty] string _folderPath = "";
    [ObservableProperty] string _folderCount = "";
    /// <summary>Whether the Loads folder list shows its loads or only its heading.</summary>
    [ObservableProperty] bool _folderOpen = true;

    /// <summary>Up to this many loads the Loads folder starts open; with more it starts closed, until the user picks.</summary>
    public const int FolderOpenUpTo = 12;

    [RelayCommand]
    void ToggleFolder()
    {
        FolderOpen = !FolderOpen;
        if (_prefs is not { } prefs) return;
        prefs.LoadsFolderOpen = FolderOpen;
        prefs.Save();
    }
    [ObservableProperty] bool _databaseFound;
    [ObservableProperty] string _databaseText = "";
    [ObservableProperty] string _greeting = "";
    /// <summary>How many cartridges, bullets and powders of their own the user has.</summary>
    [ObservableProperty] string _ownText = "";

    /// <summary>Told when the loads folder is there but could not be read, so an empty list is
    /// never silent about why.</summary>
    public Action<Exception>? FolderUnread { get; set; }

    /// <summary>A load was taken off Recent loads (its place there), so the view can put the keys on the one
    /// that moved up.</summary>
    public event Action<int>? Removed;

    internal void TellRemoved(int index) => Removed?.Invoke(index);

    public void Show(Prefs prefs, UnitSet units, string loadsFolder, bool dbFound)
    {
        ReadOpen(prefs);
        Recent.Clear();
        var vu = Format.Label(units.Result(Quantity.Velocity));
        var pu = Format.Label(units.Result(Quantity.Pressure));
        var cu = Format.Label(Format.ChargeUnit(units));
        foreach (var r in prefs.Recent)
        {
            if (!File.Exists(r.Path)) continue;
            string tone = r.MaxAllowedBar <= 0 || r.PressureBar <= 0 ? "muted"
                : r.PressureBar >= r.MaxAllowedBar ? "danger" : r.PressureBar > 0.9 * r.MaxAllowedBar ? "warn" : "ok";
            Recent.Add(new(r.Path, r.Title, r.Caliber.Length > 0 ? r.Caliber : Loc.T("Library.NoCartridge"),
                string.Join("  ·  ", new[] { r.Bullet, r.Powder }.Where(x => x.Length > 0)),
                string.Join("  ·  ", new[] { r.ChargeKg > 0 ? $"{Format.Charge(r.ChargeKg, units)} {cu}" : "",
                    r.PressureBar > 0 ? $"{Format.Pressure(r.PressureBar, units)} {pu}" : "" }.Where(x => x.Length > 0)),
                r.VelocityMs > 0 ? Format.Velocity(r.VelocityMs, units) : "–", vu,
                r.PressureBar > 0 ? $"{Format.Pressure(r.PressureBar, units)} {pu}" : "", r.Spark, Ago(r.Opened), tone,
                r.MaxAllowedBar > 0 && r.PressureBar > 0 ? Loc.F("Canvas.PercentOfLimit", Format.OfLimit(r.PressureBar / r.MaxAllowedBar)) : ""));
        }
        HasRecent = Recent.Count > 0;
        Greeting = HasRecent ? Loc.T("Library.PickUpWhereYouLeft") : Loc.T("Library.WelcomeToOgive");

        Folder.Clear();
        FolderPath = loadsFolder;
        // a load already shown under Recent loads is not listed a second time
        var shownAbove = Recent.Select(r => System.IO.Path.GetFullPath(r.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Directory.Exists(loadsFolder))
                foreach (var f in Directory.EnumerateFiles(loadsFolder, "*.grtload", SearchOption.AllDirectories)
                             .Where(f => !shownAbove.Contains(System.IO.Path.GetFullPath(f)))
                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(300))
                    Folder.Add(new(f, System.IO.Path.GetFileNameWithoutExtension(f),
                        System.IO.Path.GetRelativePath(loadsFolder, System.IO.Path.GetDirectoryName(f) ?? loadsFolder) is var w && w != "." ? w : ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { FolderUnread?.Invoke(e); }
        HasFolder = Folder.Count > 0;
        FolderOpen = prefs.LoadsFolderOpen ?? Folder.Count <= FolderOpenUpTo;
        FolderCount = Folder.Count == 1 ? Loc.T("Library.OneLoad") : Loc.F("Library.LoadCount", Folder.Count);
        ShowDatabase(dbFound);
    }

    /// <summary>Only the database's line: the database landing after the window shows must not rebuild the lists, or
    /// the keys on one of their buttons would be lost.</summary>
    public void ShowDatabase(bool dbFound)
    {
        DatabaseFound = dbFound;
        Setup.Count = Setup.Commands.Length + (dbFound ? 0 : 1);   // the help for no database is a tile of Setup and learning
        DatabaseText = dbFound
            ? Loc.T("Library.CartridgesBulletsAndPowdersCome")
            : Loc.T("Library.NoDatabaseFoundPutYour");
    }

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 2 ? Loc.T("Library.JustNow") : d.TotalHours < 1 ? Loc.F("Library.MinutesAgo", (int)d.TotalMinutes)
            : d.TotalHours < 24 ? Loc.F("Library.HoursAgo", (int)d.TotalHours) : d.TotalDays < 2 ? Loc.T("Library.Yesterday")
            : d.TotalDays < 30 ? Loc.F("Library.DaysAgo", (int)d.TotalDays) : t.ToString(Loc.T("Library.DateFormat"), Loc.Culture);
    }
}
