using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>Every command of Ogive, registered once. The search box (Ctrl+K) lists them, the
/// window's keys and the toolbar's buttons run them by id, and the keyboard sheet reads their keys from
/// <see cref="CommandKeys"/>. A new feature adds one line here (or in its own partial file): <c>Add(...)</c> for a
/// command, <c>Commands.AddFeature(XActions)</c> for its palette lines.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The command registry: menus (Ogive has none: the box, the toolbar and the keys are its menus), the
    /// toolbar and the shortcut map all run commands from here.</summary>
    public CommandRegistry Commands { get; } = new();

    /// <summary>How many commands the box keeps as recent (in prefs.json's own "RecentCommands").</summary>
    public const int MaxRecentCommands = 8;
    const int RecentShown = 5;

    /// <summary>Runs a command by id (the toolbar and the keys). False when it cannot run now.</summary>
    public bool RunCommand(string id) => Commands.Run(id);

    void RememberCommand(string id)
    {
        var list = Prefs.RecentCommands;
        list.Remove(id);
        list.Insert(0, id);
        if (list.Count > MaxRecentCommands) list.RemoveRange(MaxRecentCommands, list.Count - MaxRecentCommands);
        Prefs.Save();
    }

    /// <summary>The box's command lines for a query: with no query the recent commands first (in their own group),
    /// then the rest in order; with one, the best matches, a recent command a little ahead.</summary>
    IEnumerable<PaletteItem> CommandLines(string query)
    {
        var recent = Prefs.RecentCommands;
        if (query.Length == 0)
        {
            var all = Commands.Match("").Select(x => x.Item).ToList();
            string group = Loc.T("Commands.Recent");
            var first = recent.Select(id => all.FirstOrDefault(i => i.Id == id)).OfType<PaletteItem>().Take(RecentShown).ToList();
            var ids = first.Select(i => i.Id).ToHashSet();
            return first.Select(i => i with { Group = group }).Concat(all.Where(i => !ids.Contains(i.Id)).Take(20));
        }
        return Commands.Match(query, id => recent.IndexOf(id) is var at and >= 0 ? 3 - Math.Min(at, 2) : 0).Select(x => x.Item).Take(7);
    }

    /// <summary>The search box's commands, in the order it lists them (tests read them in every language).</summary>
    IEnumerable<PaletteItem> Actions() => Commands.Lines().Select(l => l.Item);

    AppCommand Add(string id, string titleKey, string icon, Action run, string? detail = null, Func<bool>? shown = null,
        Func<bool>? enabled = null, string[]? aliases = null, Func<bool>? ready = null) =>
        Commands.Add(new AppCommand(id, titleKey, icon, run)
        {
            DetailKey = detail, Shown = shown ?? (() => true), Enabled = enabled ?? (() => true), Aliases = aliases ?? [], Ready = ready ?? (() => true),
        });

    void RegisterCommands()
    {
        Commands.Ran = RememberCommand;
        // late integration: a key the user changed in Make it yours is the one the box shows
        Commands.KeyText = id => KeyMap.Command(id) != null && !Keys.IsDefault(id) ? KeyHint(id) : null;
        bool Load() => Session != null;
        bool Places() => !PlacesShut;

        Commands.Add(new AppCommand("palette", "Shell.SearchAndCommands", "search", () => { if (Palette.IsOpen) Palette.Dismiss(); else ShowPalette(); }) { InPalette = false });
        Add("new", "Library.NewLoad", "plus", () => _ = NewLoadAsync(), "Shell.StartFromACartridgeA", aliases: ["new load", "start a load"]);
        Add("open", "Library.OpenALoad", "folder", () => _ = OpenAsync(), "Shell.AGrtloadFileOfGordons", aliases: ["open file", "open load"]);
        Add("save", "Shell.Save", "save", () => _ = SaveAsync(), shown: Load);
        Add("saveAs", "Shell.SaveAs", "save", () => _ = SaveAsAsync(), shown: Load, aliases: ["save copy"]);
        Add("cartridge", "Shell.ChangeCartridge", "cartridge", () => ShowPalette("caliber"), enabled: Load, aliases: ["cartridge", "caliber"]);
        Add("bullet", "Shell.ChangeBullet", "bullet", () => ShowPalette("projectile"), enabled: Load, aliases: ["bullet", "projectile"]);
        Add("powder", "Shell.ChangePowder", "powder", () => ShowPalette("propellant"), enabled: Load, aliases: ["powder", "propellant"]);
        Commands.Add(new AppCommand("compare", "Shell.CompareWithGordonsReloadingTool", "swap", ToggleCompare)
        {
            Title = () => Compare ? Loc.T("Shell.StopComparingWithGordonsReloading") : Loc.T("Shell.CompareWithGordonsReloadingTool"),
            DetailKey = "Shell.TheSameLoadInBoth", Shown = () => Load() && Bnp1, Aliases = ["compare models"],
        });
        Add("pin", "Shell.PinThisVariantToCompare", "pin", PinVariant, "Shell.KeepsTheCurvesAsThey", shown: Load, aliases: ["pin variant"]);
        Add("canvas", "Shell.GoToCanvas", "canvas", () => Page = Page.Canvas, enabled: () => HasLoad, ready: Places, aliases: ["canvas", "curves"]);
        Add("ladder", "Shell.GoToLadder", "ladder", () => Page = Page.Ladder, "Canvas.VelocityAndPressureAcrossA",
            enabled: () => HasLoad, ready: Places, aliases: ["new ladder", "ladder test", "charge ladder"]);
        Add("ladderCharge", "Shell.LadderByCharge", "ladder", () => { Ladder.Axis = LadderAxis.Charge; Page = Page.Ladder; }, enabled: Load);
        Add("ladderSeating", "Shell.LadderBySeatingDepth", "ladder", () => { Ladder.Axis = LadderAxis.SeatingDepth; Page = Page.Ladder; }, "Shell.TheOverallLengthFollows",
            enabled: Load, aliases: ["seating depth ladder", "oal ladder"]);
        Add("ladderBarrel", "Shell.LadderByBarrelLength", "ladder", () => { Ladder.Axis = LadderAxis.BarrelLength; Page = Page.Ladder; }, enabled: Load);
        foreach (var (across, down) in LadderGridViewModel.Pairs)
            Commands.Add(new AppCommand($"ladderPair.{across}.{down}", "Ladder.PairAction", "ladder", () => { Ladder.TwoWay.SetPair(across, down); Ladder.TwoInputs = true; Page = Page.Ladder; })
            {
                Title = () => Loc.F("Ladder.PairAction", LadderExport.GridTitle(across, down)), DetailKey = "Ladder.EachCellIsASimulation", Enabled = Load,
                Aliases = ["two way ladder"],
            });
        Add("sensePair", "Sense.PairAction", "sliders", () => { Canvas.SenseTogether = true; Canvas.View = ResultView.Sense; Page = Page.Canvas; }, "Sense.TwoTogetherTip", enabled: Load);
        Add("senseBarrelTime", "Sense.BarrelTimeAction", "sliders", () => { Canvas.SenseTogether = false; Canvas.SenseOf = SenseQuantity.BarrelTime; Canvas.View = ResultView.Sense; Page = Page.Canvas; },
            "Sense.EachAloneTip", enabled: Load);
        Add("copyLadder", "Shell.CopyTheLadderTable", "copy", () => { Page = Page.Ladder; _ = CopyLadderAsync(); }, "Shell.PastesIntoASpreadsheet", enabled: Load);
        Add("exportLadder", "Shell.ExportTheLadderAsCsv", "export", () => { Page = Page.Ladder; _ = ExportLadderAsync(); }, enabled: Load, aliases: ["export ladder", "csv"]);
        Add("measured", "Measure.GoToMeasured", "target", () => Page = Page.Measured, "Measure.YourChronoStringsAndChrono",
            enabled: () => HasLoad, ready: Places, aliases: ["measured", "chrono", "chronograph"]);
        Feature(FitActions, Load);
        Feature(ImportActions, Load);
        Commands.Add(new AppCommand("allInputs", "Shell.ShowAllInputs", "sliders", () => { Canvas.ShowAll = !Canvas.ShowAll; Page = Page.Canvas; })
        {
            Title = () => Canvas.ShowAll ? Loc.T("Shell.HideAllInputs") : Loc.T("Shell.ShowAllInputs"), DetailKey = "Shell.PowderConstantsBoreTailRifle", Enabled = Load,
        });
        Add("primerJump", "Shell.UnlockThePrimerJump", "lock", AskPrimerJump, "Shell.ReadItsWarningFirstStraight", enabled: () => Session != null && PrimerJump.Locked(Session.Doc));
        Add("burnRate", "Shell.Bnp1BurnRateOfThis", "flame", OpenBurnRate, "Shell.ItsBaseAndBurnRate", enabled: () => Load() && Bnp1);
        Add("bnp1List", "Bnp1List.Open", "powder", OpenBnp1List, "Bnp1List.OpenHint", enabled: () => Load() && Bnp1);
        Add("bore", "Shell.BoreCrossSectionCalculator", "ruler", OpenBore, "Shell.FromGrooveAndLandDiameter", enabled: Load);
        foreach (var f in new[] { Fields.Charge, Fields.StartPressure, Fields.Temperature, Fields.BulkDensity, Fields.TailType })
            Commands.Add(new AppCommand("assist." + f, Assist.Assistants.TitleKey(f)!, "star", () => OpenAssist(f))
            {
                Detail = () => $"{Loc.T("Assist.FillIn")} · {FieldTips.Name(f)}", Enabled = Load,
            });
        Add("synth", "Synth.Title", "powder", OpenSynth, "Synth.Detail", enabled: Load);
        Feature(CalSynthActions, Load);
        Add("groups", "Group.Title", "target", OpenGroups, "Group.Detail", enabled: Load);
        Add("notes", "Notes.Title", "file", OpenNotes, "Notes.Detail", enabled: Load);
        Add("groupPhoto", "Group.PhotoAction", "target", () =>
        {
            OpenGroups();
            _ = Group.LoadPhotoCommand.ExecuteAsync(null);   // a sheet is made once a photo is picked
        }, "Group.PhotoActionDetail", enabled: Load);
        Add("curves", "Shell.ShowTheCurves", "canvas", () => { Canvas.View = ResultView.Curves; Page = Page.Canvas; }, "Canvas.PressureOverTimeVelocityAlong", enabled: Load);
        Add("burn", "Shell.ShowTheBurn", "flame", () => { Canvas.View = ResultView.Burn; Page = Page.Canvas; }, "Shell.PowderBurntOverTimePressure", enabled: Load);
        Add("barrelTime", "Shell.ShowBarrelTime", "wave", () => { Canvas.View = ResultView.Timing; Page = Page.Canvas; }, "Shell.ThisLoadAgainstTheBarrels", enabled: Load,
            aliases: ["optimal barrel time"]);   // GMP's OBT window
        Add("undo", "Shell.Undo", "undo", Undo, enabled: Load);
        Add("redo", "Shell.Redo", "redo", Redo, enabled: Load);
        Add("close", "Shell.CloseThisTab", "close", () => _ = CloseTabAsync(), shown: Load, enabled: () => HasTabs, aliases: ["close tab"]);
        foreach (var table in UserEntries.Tables)
            Add("keep." + table, "Shell.SaveKind." + table, "save", () => KeepEntry(table), "Shell.YourOwnEntriesSharedWith",
                enabled: () => Session != null && UserEntries.Names(table, Session.Doc).Name.Trim().Length > 0);
        Add("nextTab", "Shell.NextTab", "arrow", () => StepTab(1), shown: () => Load() && Tabs.Count > 1, aliases: ["next tab"], ready: () => !HoldsLoadOrEntry);
        Add("prevTab", "Shell.PreviousTab", "arrow", () => StepTab(-1), shown: () => Load() && Tabs.Count > 1, aliases: ["previous tab"], ready: () => !HoldsLoadOrEntry);
        Commands.Add(new AppCommand("moveTabRight", "Commands.MoveTabRight", "arrow", () => NudgeTab(1)) { InPalette = false });
        Commands.Add(new AppCommand("moveTabLeft", "Commands.MoveTabLeft", "arrow", () => NudgeTab(-1)) { InPalette = false });
        Add("library", "Shell.GoToLibrary", "library", () => Page = Page.Library, "Shell.RecentLoadsAndTheLoads", ready: Places, aliases: ["library", "recent loads"]);
        Add("entries", "Shell.YourEntries", "library", () => _ = OpenEntries(), "Shell.BrowseEditAndDeleteYour", aliases: ["your entries", "my entries"]);
        // GMP's Show caliber datasheet. A cartridge's datasheet link is the CIP drawing row of Your entries
        Add("datasheet", "Entries.Col.cippdf", "library", () => _ = OpenEntries("caliber"), "KeysR77.DatasheetDetail",
            aliases: ["datasheet", "caliber datasheet", "show caliber datasheet", "cartridge datasheet"]);
        Commands.AddFeature(BrassActions);
        Commands.AddFeature(BrassLifeActions);
        Commands.AddFeature(CasesActions);
        Commands.AddFeature(PlanActions);
        Commands.AddFeature(StockActions);
        Commands.AddFeature(ConditionsActions);
        Commands.AddFeature(EquipmentActions);
        Commands.AddFeature(SpreadsActions);
        Commands.AddFeature(ExplorerActions);
        Commands.AddFeature(DownrangeActions);
        Commands.AddFeature(LotsActions);
        Commands.AddFeature(InsightsActions);
        Commands.AddFeature(WeatherActions);
        Commands.AddFeature(BarrelActions);
        Commands.AddFeature(WorkupActions);
        Commands.AddFeature(PaperActions);
        Commands.AddFeature(RangeModeActions);
        Commands.AddFeature(TracesActions);
        Commands.AddFeature(HandgunsActions);
        Commands.AddFeature(FindActions);
        Commands.AddFeature(OpticsActions);
        Commands.AddFeature(PrivacyActions);
        Commands.AddFeature(ProfilesActions);
        Commands.AddFeature(BatchActions);
        Commands.AddFeature(ManualActions);
        Commands.AddFeature(YourDataActions);
        Commands.AddFeature(GroupStatsActions);
        Commands.AddFeature(FlatSpotsActions);
        Commands.AddFeature(LearnActions);
        Commands.AddFeature(ResultActions);   // The result tiles one search away
        Commands.AddFeature(RiflesActions);
        Commands.AddFeature(BulletsActions);
        Commands.AddFeature(YoursActions);    // Make it yours, the text size, layouts, favourites
        Commands.AddFeature(TypoActions);
        Commands.AddFeature(TrustActions);
        Commands.AddFeature(MoveInActions);
        Commands.AddFeature(EditingActions);  // The edit history and the what-if copy
        Commands.AddFeature(RangeHandsActions);
        Commands.AddFeature(CastActions);
        Commands.AddFeature(LessonsActions);
        Commands.AddFeature(AccessActions);
        Commands.AddFeature(SecondOpinionActions);
        Commands.AddFeature(ScreensActions);
        Commands.AddFeature(WildcatActions);
        Commands.AddFeature(BulletDragActions);
        Commands.AddFeature(ChecklistsActions);
        Commands.AddFeature(MatchActions);
        Commands.AddFeature(SuppressorActions);
        Commands.AddFeature(SeasonActions);
        Commands.AddFeature(DbChangeActions);
        // GMP's menu names, so a GMP user finds the same tool here by the name they know
        Commands.AliasFor("key:Downrange.Title", "ballistic calculator");
        Commands.AliasFor("key:Explorer.Title", "optimal barrel time");
        Commands.AliasFor("key:Paper.ReportAction", "report designer");
        // One file on a USB stick carries the data to another computer; a portable copy runs from it
        Add("transfer", "Transfer.Title", "swap", OpenTransfer, "Transfer.Detail", aliases: ["move to another PC", "portable", "USB stick", "move file", "portable copy"]);
        Add("powderPictures", "Entries.Action.PowderPictures", "library", () => _ = OpenEntries("propellant"), "Entries.Action.PowderPicturesDetail");
        Add("ubcsChart", "Entries.Action.UbcsChart", "library", () => _ = OpenEntries("projectile"), "Entries.Action.UbcsChartDetail");
        Add("newEntry", "Entry.NewEntry", "plus", () => _ = NewEntryAsync(), "Entry.NewEntryDetail", aliases: ["new entry", "add powder", "add bullet"]);
        Add("chooseDatabase", "Library.Choose", "library", () => _ = ChooseDatabaseAsync(), "Library.ChooseDetail", enabled: () => Host != null, aliases: ["database"]);
        Commands.Add(new AppCommand("units", "Keys.SwitchUnits", "ruler", () => SetAllUnits(!Imperial))
        {
            Title = () => Imperial ? Loc.T("Shell.SwitchToMetricUnits") : Loc.T("Shell.SwitchToImperialUnits"),
            Aliases = ["units", "metric", "imperial"],
        });
        Add("unitsEach", "Units.Button", "ruler", OpenUnitsPanel, "Units.Note", aliases: ["each unit", "units one by one", "case capacity unit"]);
        Commands.Add(new AppCommand("theme", "Keys.SwitchTheme", "moon", () => Dark = !Dark)
        {
            Title = () => Dark ? Loc.T("Shell.SwitchToTheLightTheme") : Loc.T("Shell.SwitchToTheDarkTheme"),
            Glyph = () => Dark ? "sun" : "moon", Aliases = ["dark theme", "light theme", "theme", "night mode"],
        });
        Commands.AddFeature(WindowsActions);  // Follow the system's theme
        Add("sense", "Sense.Show", "sliders", () => { Page = Page.Canvas; Canvas.View = ResultView.Sense; }, "Sense.Tip", enabled: Load);
        Add("card", "Card.Save", "file", () => _ = SaveCardAsync(), "Card.Detail", shown: Load, aliases: ["export card", "load card", "pdf"]);
        Add("printCard", "Card.Print", "file", () => _ = PrintCardAsync(), "Card.PrintDetail", enabled: Load, aliases: ["print card", "print"]);
        Commands.Add(new AppCommand("motion", "Shell.ReduceMotion", "wave", ToggleReduceMotion)
        {
            Title = () => ReduceMotion ? Loc.T("Shell.TurnMotionOn") : Loc.T("Shell.ReduceMotion"), DetailKey = "Shell.ReduceMotionDetail",
            Aliases = ["reduce motion", "animation"],
        });
        Commands.Add(new AppCommand("verifyNotice", "Verify.NoticeCmd", "check", ToggleVerifyNotice)
        {
            Glyph = () => VerifyNotice ? "check" : "alert",
            Aliases = ["user verified", "verify notice", "unverified values", "verified marks"],
        });
        Commands.Add(new AppCommand("model", "Shell.UseTheBnp1Model", "swap", () => Bnp1 = !Bnp1)
        {
            Title = () => Bnp1 ? Loc.T("Shell.UseTheModelOfGordons") : Loc.T("Shell.UseTheBnp1Model"),
            Detail = () => Bnp1 ? Loc.T("Shell.TheModelGordonsReloadingTool") : Loc.T("Shell.GmpsOtherInteriorBallisticsModel"),
            Aliases = ["switch model", "bnp1"],
        });
        Add("modelOptions", "Shell.ModelOptions", "sliders", () => ModelOpen = true, "Shell.TheModelBnp1HeatLoss", aliases: ["model options", "heat loss"]);
        Add("language", "Shell.Language", "info", () => ShowPalette("language"), "Shell.LanguageDetail", aliases: ["language", "switch language"]);
        Commands.Add(new AppCommand("keys", "Keys.Title", "info", ShowShortcuts)
        {
            DetailKey = "Keys.Detail", KeysText = "?", Aliases = ["keyboard shortcuts", "shortcuts", "keys"],
        });
        Add("about", "Shell.AboutOgive", "info", () => AboutOpen = true, aliases: ["about", "version"]);
        Add("checkUpdates", "Update.Check", "download", () => _ = CheckForUpdatesAsync(), "Update.CheckDetail", aliases: ["check for updates", "update", "new version", "download"]);
        Commands.Add(new AppCommand("updateAuto", "Update.Auto", "check", ToggleUpdateAuto)
        {
            Glyph = () => UpdateAuto ? "check" : "download",
            Aliases = ["check for updates at start", "update check", "automatic updates"],
        });
        Add("tour", "Tour.ShowAgain", "target", StartTour, aliases: ["tour", "help"]);
    }

    /// <summary>A feature's palette lines that are listed only while <paramref name="when"/> holds (with a load).</summary>
    void Feature(Func<string, IEnumerable<PaletteItem>> lines, Func<bool> when) => Commands.AddFeature(g => when() ? lines(g) : []);
}
