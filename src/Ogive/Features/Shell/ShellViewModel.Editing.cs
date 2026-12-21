using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.Editing;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>Undo and redo for every edit with the Edit history sheet, the "what if" scratch copy,
/// the crash-recovery drafts, and no silent overwrite of a load changed outside Ogive. The shell's main file only lists
/// the sheet with the others and asks <see cref="MayWriteOverAsync"/> before a save.</summary>
public sealed partial class ShellViewModel
{
    public EditHistoryViewModel EditHistory { get; } = new();

    Action<string>? _outsideKept;

    void WireEditing()
    {
        EditHistory.Owners = EditOwners;
        EditHistory.Say = Say;
        EditHistory.HasLoad = () => Session != null;
        EditHistory.WhatIfOf = () => Session?.WhatIfOf?.Title;
        EditHistory.StartWhatIf = StartWhatIf;
        EditHistory.KeepWhatIf = KeepWhatIf;
        EditHistory.ThrowAwayWhatIf = ThrowAwayWhatIf;
        EditHistory.CompareWhatIf = CompareWhatIf;
        // a side file or the BNP1 powders changed outside Ogive: the copy kept is told (the store's own thread may say it)
        OutsideCopies.Kept += _outsideKept = text => Post(() => { if (!_disposed) Say(text); });
        WireYoursSteps();
        foreach (var (_, _, sheet, _) in DraftSheets())
            if (sheet is System.ComponentModel.INotifyPropertyChanged told)
                told.PropertyChanged += (_, _) => { if (_sheetsBack.Count > 0) PutSheetsBack(); };
    }

    // ── the owners of the steps ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Everything that keeps undo steps now, for the Edit history: the open loads (the active one first), each
    /// sheet's side file, Your data's settings, the barrel planner's lines and Make it yours.</summary>
    internal IReadOnlyList<EditOwner> EditOwners()
    {
        var list = new List<EditOwner>();
        foreach (var tab in Tabs.OrderBy(t => t != ActiveTab).ToList())
        {
            var s = tab.Session;
            if (tab != ActiveTab && s.DoneSteps.Count + s.UndoneSteps.Count == 0) continue;
            list.Add(new EditOwner("load:" + s.Doc.Handle, s.Title, () => s.DoneSteps, () => s.UndoneSteps,
                () => { s.Undo(); tab.Refresh(); ShowTitle(); }, () => { s.Redo(); tab.Refresh(); ShowTitle(); }));
        }
        Side("Batch.Title", Batch.EditSteps, Batch.IsOpen, Batch.Undo, Batch.Redo);
        Side("Cases.Title", Cases.EditSteps, Cases.IsOpen, Cases.Undo, Cases.Redo);
        Side("Manual.Title", Manual.EditSteps, Manual.IsOpen, Manual.Undo, Manual.Redo);
        Side("Bullets.Title", Bullets.EditSteps, Bullets.IsOpen, Bullets.Undo, Bullets.Redo);
        Side("Paper.Title", PaperSheet.EditSteps, PaperSheet.IsOpen, PaperSheet.Undo, PaperSheet.Redo);
        Side("Typo.Title", Typo.EditSteps, Typo.IsOpen, Typo.Undo, Typo.Redo);
        Side("Lots.Title", Lots.EditSteps, Lots.IsOpen, Lots.Undo, Lots.Redo);
        Side("Brass.Title", Brass.EditSteps, Brass.IsOpen, Brass.Undo, Brass.Redo);
        Side("Plan.Title", Plan.EditSteps, Plan.IsOpen, Plan.Undo, Plan.Redo);
        Side("Stock.Title", Stock.EditSteps, Stock.IsOpen, Stock.Undo, Stock.Redo);
        Side("RangeDay.Title", Conditions.EditSteps, Conditions.IsOpen, Conditions.Undo, Conditions.Redo);
        Side("Spreads.Title", Spreads.EditSteps, Spreads.IsOpen, Spreads.Undo, Spreads.Redo);
        Side("Measure.Measured", Spreads.Measured.EditSteps, true, Spreads.Measured.Undo, Spreads.Measured.Redo);
        Side("Explorer.Title", Explorer.EditSteps, Explorer.IsOpen, Explorer.Undo, Explorer.Redo);
        Side("Downrange.Title", Downrange.EditSteps, Downrange.IsOpen, Downrange.Undo, Downrange.Redo);
        Side("Workup.Title", Workup.EditSteps, Workup.IsOpen, Workup.Undo, Workup.Redo);
        Side("Rifles.Title", Rifles.EditSteps, Rifles.IsOpen, Rifles.Undo, Rifles.Redo);
        Side("YourData.Title", YourData.EditSteps, true, YourData.UndoSettings, YourData.RedoSettings);
        // Each sheet with a side file of its own (DbChange keeps its own undo, which puts a load file back)
        Side("Traces.Title", Traces.EditSteps, Traces.IsOpen, Traces.Undo, Traces.Redo);
        Side("GroupStats.Title", GroupStats.EditSteps, GroupStats.IsOpen, GroupStats.Undo, GroupStats.Redo);
        Side("Cast.Title", Cast.EditSteps, Cast.IsOpen, () => Cast.StepLog(true), () => Cast.StepLog(false));
        Side("Equip.Title", Equipment.EditSteps, Equipment.IsOpen, Equipment.Undo, Equipment.Redo);
        Side("Find.Title", Find.EditSteps, Find.IsOpen, Find.Undo, Find.Redo);
        Side("Handguns.Title", Handguns.EditSteps, Handguns.IsOpen, Handguns.Undo, Handguns.Redo);
        Side("Weather.Title", Weather.EditSteps, Weather.IsOpen, () => Weather.StepIn(true, true), () => Weather.StepIn(true, false));
        Side("Weather.Title", Weather.LogSteps, Weather.IsOpen, () => Weather.StepIn(false, true), () => Weather.StepIn(false, false), "Weather.TabLogs");
        Side("Optics.Title", Optics.EditSteps, Optics.IsOpen, Optics.Undo, Optics.Redo);
        Side("Checklists.Title", Checklists.EditSteps, Checklists.IsOpen, Checklists.Undo, Checklists.Redo);
        Side("Suppressor.Title", Suppressor.EditSteps, Suppressor.IsOpen, Suppressor.Undo, Suppressor.Redo);
        Side("Match.Title", Match.EditSteps, Match.IsOpen, Match.Undo, Match.Redo);
        if (Barrel.DoneSteps.Count + Barrel.UndoneSteps.Count > 0)
            list.Add(new EditOwner("barrel", Loc.T("BarrelPlan.Title"), () => Barrel.DoneSteps, () => Barrel.UndoneSteps, Barrel.Undo, Barrel.Redo));
        if (_yoursSteps.Done.Count + _yoursSteps.Undone.Count > 0)
            list.Add(new EditOwner("yours", Loc.T("Yours.Title"), () => _yoursSteps.Done, () => _yoursSteps.Undone, UndoYours, RedoYours));
        return list;

        // a sheet open on screen takes its own step (it shows it and keeps what it holds right); a closed one's file steps
        void Side(string titleKey, ISideSteps? book, bool open, Action undo, Action redo, string? partKey = null)
        {
            if (book == null || book.DoneSteps.Count + book.UndoneSteps.Count == 0) return;
            string title = partKey == null ? Loc.T(titleKey) : Loc.T(titleKey) + ": " + Loc.T(partKey);
            list.Add(new EditOwner("side:" + book.KindName, title, () => book.DoneSteps, () => book.UndoneSteps,
                () => { if (open) undo(); else book.Undo(); }, () => { if (open) redo(); else book.Redo(); }));
        }
    }

    /// <summary>Opens the Edit history sheet.</summary>
    public void OpenEditHistory()
    {
        if (SheetHoldsLoad || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        EditHistory.Open();
    }

    // ── what if ──────────────────────────────────────────────────────────────────────────────────────────────

    public bool IsWhatIf => Session?.WhatIfOf != null;
    public string WhatIfBanner => Session?.WhatIfOf is { } of ? Loc.F("WhatIf.Banner", of.Title) : "";

    /// <summary>Opens a scratch copy of the active load in a tab of its own. Nothing typed in it reaches the load until
    /// Keep; Throw away closes it without a question.</summary>
    [RelayCommand]
    public void StartWhatIf()
    {
        EditHistory.Close();
        if (Session is not { } s || HoldsLoadOrEntry) return;
        if (s.WhatIfOf != null) { Say(Loc.T("WhatIf.AlreadyOne")); return; }
        var start = s.Doc.Snapshot();
        var scratch = new LoadSession(new LoadDocument(new System.Xml.Linq.XDocument(start)), s.Settings, Post) { WhatIfOf = s, WhatIfBase = start };
        AddTab(scratch, Page == Page.Library ? Page.Canvas : Page);
        Say(Loc.F("WhatIf.Started", s.Title));
    }

    /// <summary>Puts the active scratch copy's inputs into its load as one undo step and closes the copy.</summary>
    [RelayCommand]
    public void KeepWhatIf()
    {
        EditHistory.Close();
        if (ActiveTab is not { Session.WhatIfOf: { } of } tab || HoldsLoadOrEntry) return;
        if (!KeepInto(tab.Session)) return;
        _ = CloseWithoutAsking(tab, of);
    }

    /// <summary>Closes the active scratch copy; its load is as it was.</summary>
    [RelayCommand]
    public void ThrowAwayWhatIf()
    {
        EditHistory.Close();
        if (ActiveTab is not { Session.WhatIfOf: { } of } tab || HoldsLoadOrEntry) return;
        _ = CloseWithoutAsking(tab, of);
        Say(Loc.F("WhatIf.ThrownAway", of.Title));
    }

    /// <summary>Opens the compare view on the load and its scratch copy, side by side.</summary>
    [RelayCommand]
    public void CompareWhatIf()
    {
        EditHistory.Close();
        if (ActiveTab is not { Session.WhatIfOf: { } of } tab || HoldsLoadOrEntry) return;
        OpenYourData(Features.YourData.YourDataViewModel.CompareTab);
        _ = YourData.CompareOpen(of, tab.Session);
    }

    /// <summary>The copy's inputs go into its load (one undo step there). False (and said) when the load is closed.</summary>
    bool KeepInto(LoadSession scratch)
    {
        if (scratch.WhatIfOf is not { } of) return false;
        if (Tabs.FirstOrDefault(t => t.Session == of) is not { } into) { scratch.WhatIfOf = null; ShowTitle(); Say(Loc.T("WhatIf.LoadGone")); return false; }
        bool changed = LoadMerge.Into(of.Doc, scratch.Doc.Snapshot(), scratch.WhatIfBase);
        // The load takes the model the copy was switched to; one the copy was not switched from stays its own
        if (ModelPerTab && (scratch.ModelUnsaved ? scratch.KeptModel : of.KeptModel) is { } m)
        {
            changed |= scratch.ModelUnsaved && of.KeptModel != m;
            TakeModel(into, m);
        }
        Say(changed ? Loc.F("WhatIf.Kept", of.Title) : Loc.F("WhatIf.NothingToKeep", of.Title));
        return true;
    }

    readonly HashSet<TabViewModel> _closeWithoutAsking = [];

    async Task CloseWithoutAsking(TabViewModel tab, LoadSession showAfter)
    {
        _closeWithoutAsking.Add(tab);
        try { await CloseTabAsync(tab); }
        finally { _closeWithoutAsking.Remove(tab); }
        if (Tabs.FirstOrDefault(t => t.Session == showAfter) is { } back) Activate(back);
    }

    /// <summary>A load closed: a scratch copy of it is an ordinary unsaved load from now on.</summary>
    void ForgetWhatIfOf(LoadSession closed)
    {
        foreach (var t in Tabs.Where(t => t.Session.WhatIfOf == closed)) { t.Session.WhatIfOf = null; t.Refresh(); }
    }

    /// <summary>Leaving a scratch copy with edits asks Keep (into its load) or Throw away. True when it may close.</summary>
    async Task<bool> LeaveWhatIfAsync(LoadSession s)
    {
        if (s.WhatIfOf is not { } of) return true;
        var answer = await ConfirmAsync(Loc.F("WhatIf.LeaveTitle", of.Title), Loc.T("WhatIf.LeaveText"), Loc.T("WhatIf.Keep"), Loc.T("WhatIf.ThrowAway"));
        if (answer == "secondary") return true;
        if (answer != "primary") return false;
        return KeepInto(s);
    }

    /// <summary>Save on a scratch copy: keep it in its load, or save it as a load of its own. True: go on with Save as.</summary>
    async Task<bool> SaveWhatIfAsync(LoadSession s)
    {
        if (s.WhatIfOf is not { } of) return true;
        var answer = await ConfirmAsync(Loc.F("WhatIf.SaveTitle", of.Title), Loc.T("WhatIf.SaveText"), Loc.T("WhatIf.Keep"), Loc.T("WhatIf.SaveNew"));
        if (answer == "secondary") return true;
        if (answer == "primary" && Tabs.FirstOrDefault(t => t.Session == s) is { } tab && KeepInto(s)) _ = CloseWithoutAsking(tab, of);
        return false;
    }

    // ── a load changed outside Ogive ─────────────────────────────────────────────────────────────────────────

    /// <summary>Notes the hash of the load's file as Ogive read or wrote it (the session keeps it; its every save notes it).</summary>
    static void NoteDisk(LoadSession s, string? hash = null) => s.NoteDisk(hash);

    /// <summary>Before a save over <paramref name="path"/>: when the file changed since Ogive read or wrote it (another
    /// program, another computer), asks Replace it (the outside version is kept in the load history first), Keep both
    /// (this load goes to a free name beside it) or Cancel. The path to write, or null for none.</summary>
    internal async Task<string?> MayWriteOverAsync(LoadSession s, string path)
    {
        if (s.DiskHash is not { } noted) return path;
        // gone (written again) or unchanged: nothing is lost. A file that is there but cannot be
        // hashed (locked, unreadable, grown past the limit) counts as changed, so the user is asked
        if (!OutsideCopies.Changed(path, noted, Core.Store.LoadHistory.MaxLoadBytes, out _)) return path;
        string name = System.IO.Path.GetFileName(path);
        var answer = await ConfirmAsync(Loc.F("Editing.OutsideLoadTitle", name), Loc.T("Editing.OutsideLoadText"),
            Loc.T("Editing.OutsideReplace"), Loc.T("Editing.OutsideKeepBoth"));
        if (answer == "secondary") return FreeName(path);
        if (answer != "primary") return null;
        try { WireYourData(); YourData.KeepOutsideVersion(path); }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException or InvalidDataException or JsonException)
        {
            Trouble.Log("keep outside version", e);
            try { OutsideCopies.Keep(path); }
            catch (Exception e2) when (Trouble.IsFileProblem(e2))
            {
                SayProblem(Loc.F("Editing.OutsideNotKept", name, Trouble.Reason(e2)), e2);
                return null;
            }
        }
        return path;
    }

    /// <summary>"name (2).grtload" beside <paramref name="path"/>, the first that is free.</summary>
    internal static string FreeName(string path)
    {
        string dir = System.IO.Path.GetDirectoryName(path) ?? "";
        string stem = System.IO.Path.GetFileNameWithoutExtension(path), ext = System.IO.Path.GetExtension(path);
        for (int i = 2; i < 1000; i++)
        {
            string next = System.IO.Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(next)) return next;
        }
        return System.IO.Path.Combine(dir, $"{stem} ({DateTime.Now:yyyyMMdd-HHmmss}){ext}");
    }

    // ── crash-recovery drafts ────────────────────────────────────────────────────────────────────────────────

    DispatcherTimer? _draftTimer;
    readonly Dictionary<LoadSession, (string Id, int Hash)> _drafts = [];
    IReadOnlyList<DraftInfo> _lastRunDrafts = [];
    IReadOnlyList<SheetDraft> _lastRunSheets = [];
    readonly Dictionary<string, SheetDraft> _sheetsBack = [];
    string _sheetsWritten = "";
    bool _sheetsHeld;   // the last run's boxes are not answered yet: this run writes none over them
    bool _draftsStarted;

    /// <summary>Reads what the last run left (before anything is written) and starts writing drafts every few seconds
    /// (App, once the window is up). Then offers the last run's drafts.</summary>
    public void StartDrafts()
    {
        if (_draftsStarted) return;
        ReadLastRun();
        _draftTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _draftTimer.Tick += (_, _) => WriteDraftsNow();
        _draftTimer.Start();
        if (_lastRunDrafts.Count > 0 || _lastRunSheets.Count > 0) _ = OfferDraftsAsync();
    }

    /// <summary>Where the drafts go; null: Ogive's data folder (<see cref="Drafts.Folder"/>). A seam for the tests.</summary>
    internal string? DraftsFolder { get; set; }

    /// <summary>What the last run left, read before this run writes anything.</summary>
    internal void ReadLastRun()
    {
        _draftsStarted = true;
        _lastRunDrafts = Drafts.List(DraftsFolder);
        _lastRunSheets = Drafts.ReadSheets(DraftsFolder);
        _sheetsHeld = _lastRunSheets.Count > 0;
    }

    /// <summary>Writes a draft of every load with unsaved changes that changed since its last draft, takes away the
    /// drafts of loads saved, discarded or closed, and keeps the sheets' boxes typed and not written.</summary>
    public void WriteDraftsNow()
    {
        if (_disposed || !_draftsStarted) return;
        try
        {
            foreach (var (s, d) in _drafts.ToList())
                if (!s.Changed || !Tabs.Any(t => t.Session == s)) { Drafts.Remove(d.Id, DraftsFolder); _drafts.Remove(s); }
            foreach (var s in Tabs.Select(t => t.Session).Where(s => s.Changed))
            {
                var xml = s.Doc.Snapshot();
                int hash = xml.ToString(System.Xml.Linq.SaveOptions.DisableFormatting).GetHashCode();
                string id = _drafts.TryGetValue(s, out var had) ? had.Id : Drafts.NewId();
                if (had.Hash == hash && had.Id != null) continue;
                string hashOnDisk = s.DiskHash ?? "";
                Drafts.Write(new DraftInfo(id, s.WhatIfOf?.Path ?? s.Path ?? "", s.Title, hashOnDisk, DateTime.UtcNow, s.WhatIfOf != null), xml, DraftsFolder);
                _drafts[s] = (id, hash);
            }
            if (!_sheetsHeld)
            {
                var sheets = SheetDraftsNow();
                string text = JsonSerializer.Serialize(sheets);
                if (text != _sheetsWritten) { Drafts.WriteSheets(sheets, DraftsFolder); _sheetsWritten = text; }
            }
        }
        catch (Exception e) when (Trouble.IsFileProblem(e))
        {
            Trouble.Log("draft write", e);   // a draft that cannot be written is not worth a message; the next tick tries again
        }
    }

    /// <summary>A clean quit: this run's drafts go (the last run's, not answered, stay for the next start).</summary>
    void StopDrafts()
    {
        _draftTimer?.Stop();
        if (!_draftsStarted) return;
        foreach (var d in _drafts.Values) Drafts.Remove(d.Id, DraftsFolder);
        _drafts.Clear();
        if (!_sheetsHeld && _sheetsWritten.Length > 0)
            try { Drafts.WriteSheets([], DraftsFolder); } catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("draft sheets", e); }
    }

    /// <summary>Offers what the last run left: Recover, Throw away, or Not now (asked again next time).</summary>
    internal async Task OfferDraftsAsync()
    {
        // one question at a time: the crash notice (or the tour) is answered first
        for (int i = 0; i < 1200 && (ConfirmOpen || TourOpen) && !_disposed; i++) await Task.Delay(250);
        if (_disposed) return;
        var loads = _lastRunDrafts;
        var sheets = _lastRunSheets;
        var parts = new List<string>();
        if (loads.Count > 0) parts.Add(Loc.F("Drafts.Loads", Format.Number(loads.Count, 0), string.Join(", ", loads.Take(4).Select(d => d.Title))));
        if (sheets.Count > 0) parts.Add(Loc.F("Drafts.Sheets", string.Join(", ", sheets.Select(d => SheetTitle(d.Sheet)).Distinct())));
        var answer = await ConfirmAsync(Loc.T("Drafts.Title"), string.Join(" ", parts), Loc.T("Drafts.Recover"), Loc.T("Drafts.ThrowAway"), Loc.T("Drafts.NotNow"));
        if (answer == "primary") RecoverDrafts(loads, sheets);
        else if (answer == "secondary")
        {
            foreach (var d in loads) Drafts.Remove(d.Id, DraftsFolder);
            if (sheets.Count > 0) { try { Drafts.WriteSheets([], DraftsFolder); } catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("draft sheets", e); } }
            _sheetsHeld = false;
            Say(Loc.T("Drafts.ThrownAway"));
        }
        _lastRunDrafts = [];
        _lastRunSheets = [];
    }

    /// <summary>Opens each draft as an unsaved load: over its file when it has one (the draft's inputs as one undo step,
    /// so Undo shows the file as it is), else as a new load. A draft whose file changed since is asked about on Save, as
    /// any outside change is. The boxes typed come back when their sheet opens on the same record.</summary>
    internal void RecoverDrafts(IReadOnlyList<DraftInfo> loads, IReadOnlyList<SheetDraft> sheets)
    {
        int back = 0;
        foreach (var info in loads.OrderBy(d => d.Saved))
        {
            try
            {
                var draft = Drafts.OpenLoad(info, DraftsFolder).Snapshot();
                TabViewModel? tab = null;
                if (!info.WhatIf && info.Path.Length > 0 && File.Exists(info.Path) && OpenPath(info.Path, quiet: true, tell: false))   // A restore is silent
                    tab = Tabs.FirstOrDefault(t => t.Session.Path is { } p && Core.Store.BrassLots.PathComparer.Equals(System.IO.Path.GetFullPath(p), System.IO.Path.GetFullPath(info.Path)));
                if (tab == null)
                {
                    AddTab(LoadSession.New(Settings, Post));
                    tab = ActiveTab;
                }
                if (tab == null) continue;
                LoadMerge.Into(tab.Session.Doc, draft);
                // The model the draft kept runs again
                if (ModelPerTab && LoadModel.Read(draft) is { } model) TakeModel(tab, model);
                ForgetNewLoad(tab.Session);   // A restored load is not a new one
                // A draft made when the file's hash could not be taken notes "not known", so the next
                // Save asks rather than take the file as it is now for the one the draft was made on
                if (tab.Session.Path != null) NoteDisk(tab.Session, info.Hash.Length > 0 ? info.Hash : OutsideCopies.NotKnown);
                tab.Refresh();
                Drafts.Remove(info.Id, DraftsFolder);
                back++;
            }
            catch (Exception e) when (Trouble.IsFileProblem(e) || e is System.Xml.XmlException or FileTooLargeException or InvalidDataException)
            {
                Trouble.Log("draft recover", e);
            }
        }
        foreach (var s in sheets) _sheetsBack[s.Sheet] = s;
        _sheetsHeld = false;
        try { Drafts.WriteSheets([], DraftsFolder); } catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("draft sheets", e); }
        ShowTitle();
        PutSheetsBack();
        Say(back == loads.Count ? Loc.F("Drafts.Recovered", Format.Number(back, 0)) : Loc.F("Drafts.SomeRecovered", Format.Number(back, 0), Format.Number(loads.Count, 0)));
    }

    /// <summary>The sheets whose boxes are kept in a draft, with the boxes (public text properties). A test checks every
    /// name here is a text property the sheet can be given back.</summary>
    internal IEnumerable<(string Key, string TitleKey, object Sheet, string[] Boxes)> DraftSheets()
    {
        yield return ("brass", "Brass.Title", Brass, ["Name", "Maker", "Cartridge", "CountText", "BoughtText", "NotesText"]);
        yield return ("lots", "Lots.Title", Lots, ["Product", "Number", "BoughtText", "OpenedText", "FinishedText", "AmountText", "NotesText"]);
        yield return ("plan", "Plan.Title", Plan, ["Name", "ChargesText", "ShotsText", "SeedText"]);
        yield return ("bullets", "Bullets.Title", Bullets, ["Name", "NotesText", "OffsetText", "MagazineText"]);
        yield return ("rifles", "Rifles.Title", Rifles, ["Name", "NotesText", "BarrelName", "LengthText", "TwistText", "ThroatText", "FittedText", "BeforeText", "BarrelNotes"]);
        yield return ("conditions", "RangeDay.Title", Conditions, ["DateText", "Place", "AirText", "PressureText", "HumidityText", "WindText", "FromText", "AmmoText", "NotesText"]);
        yield return ("stock", "Stock.Title", Stock, ["Name", "OnHandText", "PriceText", "SizeText", "LowText", "NotesText", "LotPriceText", "LotSizeText", "LotFiringsText", "LotLowText"]);
        yield return ("manual", "Manual.Title", Manual, ["SourceText", "PowderText", "ChargeText", "BarrelText", "OalText", "VelocityText", "PressureText"]);
        yield return ("paper", "Paper.Title", PaperSheet, ["DateText", "LotText", "RifleText", "NoteText", "CopiesText"]);
        yield return ("explorer", "Explorer.Title", Explorer, ["CeilingText", "SeekTargetText"]);
        yield return ("yourdata", "YourData.Title", YourData, ["KeepText"]);
        yield return ("workup", "Workup.Title", Workup, ["NameText", "ExpansionMaxText", "VelocityMaxText"]);
        yield return ("spreads", "Spreads.Title", Spreads, ["SamplesText"]);
        // (boxes in a list of rows, as Downrange's, are a Known gap)
        yield return ("traces", "Traces.Title", Traces, ["NameText", "ChargeText", "NoteText"]);
        yield return ("groupstats", "GroupStats.Title", GroupStats, ["ShotsText"]);
        yield return ("cast", "Cast.Title", Cast, ["Mix", "DateText", "BhnText", "SizedText", "CoatName", "NotesText"]);
        yield return ("handguns", "Handguns.Title", Handguns, ["GunName", "GunNotes"]);
        yield return ("weather", "Weather.Title", Weather, ["DateText", "FromText", "ToText", "AirText", "PressureText", "HumidityText", "WindText", "DirectionText", "AmmoText"]);
        yield return ("optics", "Optics.Title", Optics, ["NameText", "RifleText", "SightText", "ClickText", "NotesText"]);
        yield return ("checklists", "Checklists.Title", Checklists, ["Name"]);
        yield return ("suppressor", "Suppressor.Title", Suppressor, ["Name", "Rifle", "Mount", "LengthText", "WeightText", "RemindText", "NotesText"]);
        yield return ("match", "Match.Title", Match, ["DateText", "Place", "Discipline", "Rifle", "RoundsText", "AirText", "HumidityText", "WindText", "FromText", "ConditionsNote", "Score", "NotesText"]);
    }

    string SheetTitle(string key) => DraftSheets().FirstOrDefault(d => d.Key == key) is { TitleKey: { } t } ? Loc.T(t) : key;

    static string Selection(object sheet) =>
        sheet.GetType().GetProperty("SelectedId")?.GetValue(sheet) as string ?? "";

    /// <summary>The boxes of each open sheet that holds a draft now.</summary>
    internal List<SheetDraft> SheetDraftsNow()
    {
        var list = new List<SheetDraft>();
        foreach (var (key, _, sheet, boxes) in DraftSheets())
        {
            if (sheet.GetType().GetProperty("HasDraft")?.GetValue(sheet) is not true) continue;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var box in boxes)
                if (sheet.GetType().GetProperty(box)?.GetValue(sheet) is string v) values[box] = v;
            if (values.Count > 0) list.Add(new SheetDraft(key, Selection(sheet), values));
        }
        return list;
    }

    /// <summary>Gives the boxes kept back to each sheet that is open on the record they were typed for.</summary>
    void PutSheetsBack()
    {
        foreach (var (key, titleKey, sheet, boxes) in DraftSheets().ToList())
        {
            if (!_sheetsBack.TryGetValue(key, out var draft)) continue;
            if (sheet.GetType().GetProperty("IsOpen")?.GetValue(sheet) is not true || Selection(sheet) != draft.Selection) continue;
            _sheetsBack.Remove(key);
            foreach (var (box, value) in draft.Values)
                if (boxes.Contains(box) && sheet.GetType().GetProperty(box) is { CanWrite: true, PropertyType: var t } p && t == typeof(string))
                    p.SetValue(sheet, value);
            Say(Loc.F("Drafts.BoxesBack", Loc.T(titleKey)));
        }
    }

    // ── Make it yours ────────────────────────────────────────────────────────────────────────────────────────

    sealed record YoursState(double TextScale, List<string> ResultTiles, List<string> PanelOrder, List<string> HiddenPanels,
        bool InspectorRight, List<ScreenLayout> Layouts, Dictionary<string, string> KeyOverrides, List<string> FavPowders, List<string> FavBullets);

    readonly SnapshotUndo<string> _yoursSteps = new();
    string _yoursNow = "";
    bool _yoursRestoring;

    string YoursSnapshot() => JsonSerializer.Serialize(new YoursState(Prefs.TextScale, Prefs.ResultTiles, Prefs.PanelOrder, Prefs.HiddenPanels,
        Prefs.InspectorRight, Prefs.Layouts, Prefs.KeyOverrides, Prefs.FavPowders, Prefs.FavBullets));

    void WireYoursSteps()
    {
        _yoursNow = YoursSnapshot();
        Prefs.Saved += NoteYours;
        Yours.CanUndoStep = () => _yoursSteps.CanUndo;
        Yours.CanRedoStep = () => _yoursSteps.CanRedo;
        Yours.UndoStep = UndoYours;
        Yours.RedoStep = RedoYours;
    }

    /// <summary>The prefs were saved: a change to what Make it yours keeps is one undo step.</summary>
    void NoteYours()
    {
        if (_yoursRestoring) return;
        string now = YoursSnapshot();
        if (now == _yoursNow) return;
        _yoursSteps.Push(_yoursNow, YoursWords(_yoursNow, now));
        _yoursNow = now;
        Yours.ShowSteps();
    }

    static string YoursWords(string before, string after)
    {
        var a = JsonSerializer.Deserialize<YoursState>(before);
        var b = JsonSerializer.Deserialize<YoursState>(after);
        if (a == null || b == null) return Loc.T("Editing.Changed");
        static string J(object o) => JsonSerializer.Serialize(o);
        if (a.TextScale != b.TextScale) return Loc.T("Editing.YoursText");
        if (J(a.KeyOverrides) != J(b.KeyOverrides)) return Loc.T("Editing.YoursKeys");
        if (J(a.Layouts) != J(b.Layouts)) return Loc.T("Editing.YoursLayouts");
        if (J(a.FavPowders) != J(b.FavPowders) || J(a.FavBullets) != J(b.FavBullets)) return Loc.T("Editing.YoursFavourites");
        return Loc.T("Editing.YoursLayout");
    }

    void UndoYours() => StepYours(undo: true);
    void RedoYours() => StepYours(undo: false);

    void StepYours(bool undo)
    {
        string current = YoursSnapshot();
        if (!(undo ? _yoursSteps.TryUndo(current, out var state) : _yoursSteps.TryRedo(current, out state))) return;
        if (JsonSerializer.Deserialize<YoursState>(state) is not { } s) return;
        _yoursRestoring = true;
        try
        {
            Prefs.TextScale = Core.TextScale.Clean(s.TextScale);
            Prefs.ResultTiles = s.ResultTiles ?? [];
            Prefs.PanelOrder = s.PanelOrder ?? [];
            Prefs.HiddenPanels = s.HiddenPanels ?? [];
            Prefs.InspectorRight = s.InspectorRight;
            Prefs.Layouts = s.Layouts ?? [];
            Prefs.KeyOverrides = s.KeyOverrides ?? [];
            Prefs.FavPowders = s.FavPowders ?? [];
            Prefs.FavBullets = s.FavBullets ?? [];
            _yoursNow = YoursSnapshot();
            KeysChanged();   // saves the prefs
        }
        finally { _yoursRestoring = false; }
        OnPropertyChanged(nameof(TextScale));
        OnPropertyChanged(nameof(CanvasLayout));
        _favouriteItems.Clear();
        Yours.ShowScale();
        Yours.Reload();
        Yours.ShowSteps();
        Say(Loc.T(undo ? "Editing.Undone" : "Editing.Redone"));
    }

    // ── the search box ───────────────────────────────────────────────────────────────────────────────────────

    IEnumerable<PaletteItem> EditingActions(string g)
    {
        yield return new("undo", Loc.T("Editing.Action.History"), Loc.T("Editing.Action.HistoryDetail"), "", g, OpenEditHistory);
        if (Session is not { } s) yield break;
        if (s.WhatIfOf == null)
        {
            yield return new("copy", Loc.T("WhatIf.Start"), Loc.T("WhatIf.StartTip"), "", g, StartWhatIf);
            yield break;
        }
        yield return new("check", Loc.T("WhatIf.Keep"), Loc.T("WhatIf.KeepTip"), "", g, KeepWhatIf);
        yield return new("swap", Loc.T("WhatIf.Compare"), Loc.T("WhatIf.CompareTip"), "", g, CompareWhatIf);
        yield return new("trash", Loc.T("WhatIf.ThrowAway"), Loc.T("WhatIf.ThrowAwayTip"), "", g, ThrowAwayWhatIf);
    }

    void StopEditing()
    {
        StopDrafts();
        if (_outsideKept != null) OutsideCopies.Kept -= _outsideKept;
        Prefs.Saved -= NoteYours;
    }
}
