using Ogive.Core.Store;

namespace Ogive.Core.Privacy;

/// <summary>Where a line of the privacy page belongs.</summary>
public enum PrivacySection { Stored, ComesIn, GoesOut }

/// <summary>A line of the privacy page: its name and what happens (language keys), where it is kept (stored data only), and
/// the places in the shell's code that pick or write those files (<see cref="Sources"/>, so a test proves every import,
/// export and print is listed).</summary>
public sealed record PrivacyItem(string Id, PrivacySection Section, string NameKey, string WhatKey, Func<SideStore, string>? Where = null,
    params string[] Sources)
{
    /// <summary>The text said in portable mode when <see cref="WhatKey"/> would name the computer's own
    /// places (null: the same text in both modes).</summary>
    public string? PortableWhatKey { get; init; }

    /// <summary>The key of what happens, in portable mode or not.</summary>
    public string WhatKeyFor(bool portable) => portable && PortableWhatKey != null ? PortableWhatKey : WhatKey;
}

/// <summary>Everything Ogive keeps and where, and every way a file comes in or goes out. Nothing
/// here is ever sent anywhere; the only network use is the update check, which reads one small file and sends
/// nothing of the user's (a test reads the source for network calls and allows only Core/UpdateInfo.cs).</summary>
public static class PrivacyInventory
{
    const string PhotoIn = "Privacy.What.PhotoIn", ReadIn = "Privacy.What.ReadIn", Print = "Privacy.What.Print",
        PhotoPrint = "Privacy.What.PhotoPrint", Table = "Privacy.What.Table", Copy = "Privacy.What.Copy";

    public static readonly IReadOnlyList<PrivacyItem> Items =
    [
        // ── what Ogive keeps on this computer, and where ──
        new("side", PrivacySection.Stored, "Privacy.Stored.Side", "Privacy.Stored.SideWhat", s => s.Folder),
        new("history", PrivacySection.Stored, "Privacy.Stored.History", "Privacy.Stored.HistoryWhat", LoadHistory.BlobFolder),
        new("journal", PrivacySection.Stored, "Privacy.Stored.Journal", "Privacy.Stored.JournalWhat", RangeJournal.FolderOf),
        new("backups", PrivacySection.Stored, "YourData.Tab.Backups", "Privacy.Stored.BackupsWhat", Backups.Folder),
        new("prefs", PrivacySection.Stored, "Privacy.Stored.Prefs", "Privacy.Stored.PrefsWhat", _ => Prefs.DefaultFile),
        new("crash", PrivacySection.Stored, "Privacy.Stored.Crash", "Privacy.Stored.CrashWhat", _ => AppPaths.DataFolder),
        new("userdb", PrivacySection.Stored, "Privacy.Stored.UserDb", "Privacy.Stored.UserDbWhat", _ => UserEntries.Folder),
        // GMP's Kolbe store and the base table an imported check file writes, both beside the user database
        new("kolbe", PrivacySection.Stored, "KolbeList.Title", "PrivacyR79.KolbeStoredWhat", _ => UserEntries.Folder),
        new("loads", PrivacySection.Stored, "Privacy.Stored.Loads", "Privacy.Stored.LoadsWhat"),
        new("temp", PrivacySection.Stored, "Privacy.Stored.Temp", "Privacy.Stored.TempWhat", _ => EntryLink.TempRoot)
            { PortableWhatKey = "HelpR77.Privacy.TempWhatPortable" },   // The temp folder on the drive
        // Every print's PDF and Synthesis' browser copy, in the same folder (TempFiles)
        new("prints", PrivacySection.Stored, "PrivacyPage.Prints", "PrivacyPage.PrintsWhat", _ => EntryLink.TempRoot),
        // The profiles, each a folder (or, with a password, one sealed file) under profiles/
        new("profiles", PrivacySection.Stored, "Profiles.Title", "Privacy.Stored.ProfilesWhat", _ => System.IO.Path.Combine(AppPaths.Root, "profiles")),

        // ── what comes in ──
        new("photo-group", PrivacySection.ComesIn, "Group.PhotoAction", PhotoIn, null, "ShellViewModel.cs:Group.PickPhoto"),
        new("photo-entry", PrivacySection.ComesIn, "Privacy.In.EntryPicture", PhotoIn, null, "ShellViewModel.cs:Entries.PickPicture"),
        new("measurements", PrivacySection.ComesIn, "Import.Title", ReadIn, null, "ShellViewModel.Import.cs:Imports.Pick",
            "ShellViewModel.Import.cs:PickFolderAsync", "ShellViewModel.Import.cs:PickOpenFilesAsync"),
        // Group statistics' ShotMarker view reads one export and keeps it in memory only
        new("shotmarker-in", PrivacySection.ComesIn, "GroupStats.SmOpen", ReadIn, null,
            "ShellViewModel.GroupStats.cs:GroupStats.PickShotMarker", "ShellViewModel.GroupStats.cs:PickOpenFilesAsync"),
        new("traces", PrivacySection.ComesIn, "Traces.Title", ReadIn, null, "ShellViewModel.Traces.cs:Traces.PickOpen"),
        new("weather", PrivacySection.ComesIn, "Weather.ImportAction", ReadIn, null, "ShellViewModel.Weather.cs:Weather.PickOpen"),
        new("batch-in", PrivacySection.ComesIn, "Batch.ImportCsv", ReadIn, null, "ShellViewModel.Batch.cs:Batch.PickOpen"),
        // The Kolbe powders list's checked file (GMP's check file, read with GMP's checks)
        // Read, then (after one question) the user's own Ba values overwritten and the base table written
        new("kolbe-in", PrivacySection.ComesIn, "KolbeList.Import", "PrivacyR79.KolbeInWhat", null, "ShellViewModel.cs:Bnp1List.PickOpen"),
        new("brass-in", PrivacySection.ComesIn, "Brass.ImportTitle", ReadIn, null, "ShellViewModel.Brass.cs:Brass.PickOpen", "ShellViewModel.Brass.cs:Brass.PickFolder"),
        new("synth-in", PrivacySection.ComesIn, "Synth.Title", ReadIn, null, "ShellViewModel.CalSynth.cs:Synth.PickOpenConfig"),
        new("bundle-in", PrivacySection.ComesIn, "YourData.Tab.Bundles", "Privacy.In.BundleWhat", null,
            "ShellViewModel.YourData.cs:YourData.PickOpen", "ShellViewModel.YourData.cs:YourData.PickFolder"),
        new("movein", PrivacySection.ComesIn, "MoveIn.Title", "Privacy.In.MoveInWhat", null, "ShellViewModel.MoveIn.cs:MoveIn.PickFolder"),
        new("loads-in", PrivacySection.ComesIn, "Privacy.In.Loads", "Privacy.In.LoadsWhat", null,
            "ShellViewModel.cs:PickOpenAsync", "ShellViewModel.cs:PickFolderAsync", "ShellViewModel.CalSynth.cs:Calib.PickFiles",
            "ShellViewModel.Rifles.cs:Rifles.PickFolder", "ShellViewModel.Conditions.cs:Conditions.PickFolder", "ShellViewModel.Match.cs:Match.PickFolder"),
        // Open data's import and the database-change sheet's older database or update file
        new("open-in", PrivacySection.ComesIn, "YourData.Tab.Open", "PrivacyPage.OpenInWhat", null, "ShellViewModel.YourData.cs:YourData.PickFolder"),
        new("dbchange-in", PrivacySection.ComesIn, "DbChange.Title", ReadIn, null, "ShellViewModel.DbChange.cs:DbChange.PickOpen",
            "ShellViewModel.DbChange.cs:DbChange.PickFolder"),

        // ── what goes out ──
        new("bundle-out", PrivacySection.GoesOut, "YourData.Tab.Bundles", "Privacy.Out.BundleWhat", null, "ShellViewModel.YourData.cs:YourData.PickSave"),
        new("backup-out", PrivacySection.GoesOut, "YourData.Tab.Backups", "Privacy.Out.BackupWhat"),
        new("loads-out", PrivacySection.GoesOut, "Privacy.Out.Loads", "Privacy.Out.LoadsWhat", null, "ShellViewModel.cs:PickSaveAsync"),
        new("card", PrivacySection.GoesOut, "CardExtra.Title", PhotoPrint, null, "ShellViewModel.cs:PickSaveCardAsync"),
        new("paper", PrivacySection.GoesOut, "Paper.Title", PhotoPrint, null, "ShellViewModel.Paper.cs:p.PickSave"),
        new("labels", PrivacySection.GoesOut, "Paper.Labels", "Privacy.Out.LabelsWhat"),
        new("plan", PrivacySection.GoesOut, "Plan.Title", Print, null, "ShellViewModel.Plan.cs:Plan.PickSave"),
        new("checklists", PrivacySection.GoesOut, "Checklists.Title", Print, null, "ShellViewModel.Checklists.cs:Checklists.PickSave"),
        new("downrange", PrivacySection.GoesOut, "Downrange.Title", Print, null, "ShellViewModel.Downrange.cs:Downrange.PickSave"),
        new("explorer", PrivacySection.GoesOut, "Explorer.Title", Table, null, "ShellViewModel.Explorer.cs:Explorer.PickSave", "ShellViewModel.ExplorerTrade.cs:t.PickSave"),
        new("spreads", PrivacySection.GoesOut, "Spreads.Title", Table, null, "ShellViewModel.SpreadsDist.cs:d.PickSave"),
        new("batch-out", PrivacySection.GoesOut, "Batch.Title", Table, null, "ShellViewModel.Batch.cs:Batch.PickSave"),
        // GMP's check file holds the database powders' shipped values, never the user's own
        new("kolbe-out", PrivacySection.GoesOut, "KolbeList.Export", "PrivacyR79.KolbeOutWhat", null, "ShellViewModel.cs:Bnp1List.PickSave"),
        new("ladder", PrivacySection.GoesOut, "Shell.ExportTheLadder", Table, null, "ShellViewModel.cs:PickSaveTableAsync", "ShellViewModel.cs:CopyTextAsync"),
        new("synth-out", PrivacySection.GoesOut, "Synth.Title", Table, null, "ShellViewModel.CalSynth.cs:Synth.PickSaveConfig", "ShellViewModel.CalSynth.cs:Synth.PickSaveResults"),
        new("brass-out", PrivacySection.GoesOut, "Brass.ExportTitle", "Privacy.Out.BrassWhat", null, "ShellViewModel.Brass.cs:Brass.PickSave"),
        new("cases", PrivacySection.GoesOut, "Cases.CopyLabels", Copy, null, "ShellViewModel.Cases.cs:Cases.Copy"),
        // Open data's export everything (a folder of plain files as they are kept) and the
        // season summary's PDF
        new("open-out", PrivacySection.GoesOut, "YourData.Tab.Open", "PrivacyPage.OpenOutWhat", null, "ShellViewModel.YourData.cs:YourData.PickFolder"),
        new("season", PrivacySection.GoesOut, "Season.Title", Print, null, "ShellViewModel.Season.cs:Season.PickSave"),
        // A drawing's web link, handed to the browser only when the user opens it (EntryLink.Open);
        // no file seam in the shell, so no source
        new("link", PrivacySection.GoesOut, "PrivacyPage.Link", "PrivacyPage.LinkWhat"),
        // The move file both ways (a locked one only with its password), and the
        // portable copy, which takes the profile's data to the folder chosen
        new("transfer-in", PrivacySection.ComesIn, "Transfer.Title", "Transfer.OpenText", null, "ShellViewModel.Transfer.cs:Transfer.PickOpen"),
        new("transfer-out", PrivacySection.GoesOut, "Transfer.Title", "Transfer.PasswordNote", null, "ShellViewModel.Transfer.cs:Transfer.PickSave"),
        new("portable-copy", PrivacySection.GoesOut, "Transfer.Copy", "Transfer.CopyText", null, "ShellViewModel.Transfer.cs:Transfer.PickFolder"),
        // The keyboard sheet's Copy (its lines as text; its Print goes through the temp prints folder like the card's)
        new("keys-copy", PrivacySection.GoesOut, "Keys.Title", Copy, null, "ShellViewModel.KeysSheet.cs:CopyTextAsync"),
        // The update check (owner: Ogive matches GMP); it reads update.info and sends nothing of the
        // user's, but GitHub sees the visit, so it is listed with the link
        new("update", PrivacySection.GoesOut, "Update.PrivacyName", "Update.PrivacyWhat"),
    ];

    /// <summary>Every language key the page uses (a test checks each is in every language file).</summary>
    public static IEnumerable<string> Keys => Items.SelectMany(i => new[] { i.NameKey, i.WhatKey, i.PortableWhatKey }).OfType<string>().Distinct();
}
