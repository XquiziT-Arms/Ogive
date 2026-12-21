using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using WorkupRecord = Ogive.Core.Store.Workup;

namespace Ogive.Features.RangeMode;

/// <summary>One string of the workup as a big tab: its charge and how many shots it has.</summary>
public sealed partial class RangeStringItem(RangeModeViewModel owner, string id, double massKg, bool confirm) : ObservableObject
{
    public string Id { get; } = id;
    public double MassKg { get; } = massKg;
    public bool Confirm { get; } = confirm;
    [ObservableProperty] string _charge = "";
    [ObservableProperty] string _count = "";
    [ObservableProperty] bool _on;
    [ObservableProperty] bool _flagged;
    [ObservableProperty] bool _pastStop;
    /// <summary>What a screen reader hears for the tab: the charge, its shot count and the stop.</summary>
    [ObservableProperty] string _spoken = "";
    public RangeModeViewModel Owner { get; } = owner;
}

/// <summary>One shot of the string shown: its number, velocity and signs; Pending while it is only in the journal.</summary>
public sealed partial class RangeShotItem : ObservableObject
{
    [ObservableProperty] string _number = "";
    [ObservableProperty] string _velocity = "";
    [ObservableProperty] string _signs = "";
    [ObservableProperty] bool _pending;
    [ObservableProperty] bool _flagged;
}

/// <summary>A workup at the bench. Full screen, big type and a keypad: type each velocity off the
/// chronograph, tap what the case and the bolt showed, and watch the string's n, mean, SD and ES (GMP's ChargeStats)
/// as it grows. A stop rule met shows STOP AND CHECK across the screen; nothing here suggests a charge. Every shot and
/// every tap is written to the range journal (<see cref="RangeJournal"/>) and flushed to the disk before the tap
/// returns, so a crash or a flat battery loses nothing; leaving range mode lands the shots in workups.json as one
/// change, and only then is the journal removed. It needs no network.</summary>
public sealed partial class RangeModeViewModel : ObservableObject
{
    /// <summary>The workups file's book (the Workup sheet's own, so the two never hold different copies).</summary>
    public Func<SideBook<WorkupFile>?> Book { get; set; } = () => null;
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks the window to go full screen (true) or back (false).</summary>
    public Action<bool>? FullScreen { get; set; }
    /// <summary>The sunlight theme was turned on or off (the shell keeps it in the preferences).</summary>
    public Action<bool>? SunlightChanged { get; set; }
    /// <summary>Range mode closed (the shell goes back to the Workup sheet).</summary>
    public Action? Closed { get; set; }
    /// <summary>Writes one journal line; tests put a failing writer here.</summary>
    public Action<SideStore, RangeJournalState> Append { get; set; } = RangeJournal.Append;
    /// <summary>The settings (keys, voice, cool-downs) and the bench's waits, the Hands-free
    /// range sheet's own books; null leaves range mode as Ogive made it.</summary>
    public Func<SideBook<RangeHandsFile>?> Hands { get; set; } = () => null;
    public Func<SideBook<RangeWaitsFile>?> Waits { get; set; } = () => null;
    /// <summary>The voice (the Hands-free range sheet's; null: none).</summary>
    public Func<IVoice?> Voice { get; set; } = () => null;
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Range mode's own string keys in range-waits.json: "rm-" and the workup string's id, so they never meet
    /// the bench's "b1", "b2", ….</summary>
    public const string WaitKeyPrefix = "rm-";
    public static string WaitKey(string stringId) => WaitKeyPrefix + stringId;

    public ObservableCollection<RangeStringItem> Strings { get; } = [];
    public ObservableCollection<RangeShotItem> Shots { get; } = [];
    public IReadOnlyList<string> Keys { get; } = ["7", "8", "9", "4", "5", "6", "1", "2", "3"];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _sunlight = true;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _chargeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EntryShown))] string _entry = "";
    [ObservableProperty] bool _entryBad;
    [ObservableProperty] string _entryNote = "";
    [ObservableProperty] string _shotsText = "";
    [ObservableProperty] string _meanText = "";
    [ObservableProperty] string _sdText = "";
    [ObservableProperty] string _esText = "";
    [ObservableProperty] bool _stopped;
    [ObservableProperty] string _stopText = "";
    [ObservableProperty] string _pendingText = "";
    [ObservableProperty] bool _hasPending;
    [ObservableProperty] bool _journalFailed;
    [ObservableProperty] bool _canTap;
    [ObservableProperty] string _primer = Signs.Normal;
    [ObservableProperty] bool _ejector;
    [ObservableProperty] string _bolt = Signs.Normal;
    [ObservableProperty] string _speedUnit = "";
    [ObservableProperty] string _decimalKey = ".";
    [ObservableProperty] string _lastShotText = "";
    [ObservableProperty] string _coolText = "";
    [ObservableProperty] bool _coolRunning;

    public string EntryShown => Entry.Length > 0 ? Entry : "—";
    public bool PrimerNormal => Primer == Signs.Normal;
    public bool PrimerFlattened => Primer == Signs.Flattened;
    public bool PrimerCratered => Primer == Signs.Cratered;
    public bool PrimerPierced => Primer == Signs.Pierced;
    public bool BoltNormal => Bolt == Signs.Normal;
    public bool BoltSticky => Bolt == Signs.Sticky;
    public bool BoltHard => Bolt == Signs.Hard;

    partial void OnPrimerChanged(string value)
    {
        OnPropertyChanged(nameof(PrimerNormal)); OnPropertyChanged(nameof(PrimerFlattened));
        OnPropertyChanged(nameof(PrimerCratered)); OnPropertyChanged(nameof(PrimerPierced));
    }

    partial void OnBoltChanged(string value)
    {
        OnPropertyChanged(nameof(BoltNormal)); OnPropertyChanged(nameof(BoltSticky)); OnPropertyChanged(nameof(BoltHard));
    }

    UnitSet _units = UnitSet.Metric;
    RangeJournalState _state = new();
    string _string = "";
    StopRules _rules = new();
    readonly CoolDown _cool = new();

    /// <summary>The cool-down's seconds left (0: none running).</summary>
    public int CoolLeftS => _cool.LeftS(Now());

    UnitDef SpeedDef => _units.Result(Quantity.Velocity);

    /// <summary>The workup this range mode is on ("" when closed).</summary>
    public string WorkupId => IsOpen ? _state.Workup : "";
    /// <summary>The shots not yet in workups.json.</summary>
    public int PendingCount => RangeJournal.Count(_state);
    /// <summary>The state as the journal holds it (tests).</summary>
    public RangeJournalState State => _state;

    // ── open and close ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens range mode on a workup; false (and nothing opens) when there is no such workup or it has no steps.
    /// Shots a crash left in the workup's journal are taken up again, still not saved.</summary>
    public bool Open(string workupId, UnitSet units)
    {
        var book = Book();
        if (book == null || Workups.Find(book.Data, workupId) is not { } w) return false;
        if (book.ReadOnly) { SayProblem?.Invoke(Loc.T("RangeMode.ReadOnly"), null); return false; }
        if (w.Strings.Count == 0) { Say?.Invoke(Loc.T("RangeMode.NoSteps")); return false; }
        _units = units;
        var store = Store();
        var kept = RangeJournal.Read(RangeJournal.PathOf(store, w.Id), out var unread);
        // A journal that is there but does not read may hold shots; range mode would write over it and
        // remove it on Done, so it does not open on this workup until the file reads
        if (unread != null) { SayProblem?.Invoke(Loc.T("RangeMode.Unread"), unread); return false; }
        _state = kept ?? new RangeJournalState();
        _state.Workup = w.Id;   // the journal of this workup's file is this workup's, whatever id a damaged line holds
        _state.Name = w.Name;
        _state.Load = w.Load;
        _rules = w.Rules;
        JournalFailed = false;
        _cool.Stop();
        CoolText = "";
        CoolRunning = false;
        Entry = "";
        EntryBad = false;
        EntryNote = "";
        DecimalKey = Loc.Culture.NumberFormat.NumberDecimalSeparator;
        SpeedUnit = Format.Label(SpeedDef);
        Title = w.Name.Length > 0 ? w.Name : Loc.T("Workup.Unnamed");
        // the string to start on: where the shots not saved were taken, else the lowest step with no shot yet, else the last
        var order = Order(w);
        _string = order.LastOrDefault(s => PendingOf(s.Id) > 0)?.Id
            ?? order.FirstOrDefault(s => s.Shots.Count == 0)?.Id ?? order[^1].Id;
        IsOpen = true;
        FullScreen?.Invoke(true);
        Reload();
        if (RangeJournal.Count(kept) > 0) Say?.Invoke(Loc.F("RangeMode.Recovered", RangeJournal.Count(kept).ToString(Loc.Culture)));
        else Say?.Invoke(Loc.T("RangeMode.Opened"));
        return true;
    }

    /// <summary>Lands the shots in workups.json and leaves range mode. When they cannot be written they stay in the
    /// journal (and land the next time the Workup sheet or range mode opens). When the journal cannot
    /// be written either, the shots are only on this screen, so range mode stays open (and says so) until one of the two
    /// can be written; the caller sees <see cref="IsOpen"/> still set.</summary>
    [RelayCommand]
    public void Close()
    {
        if (!IsOpen) return;
        if (!Land() && JournalFailed) return;
        _cool.Stop();
        CoolRunning = false;
        Voice()?.Stop();
        IsOpen = false;
        FullScreen?.Invoke(false);
        Closed?.Invoke();
    }

    /// <summary>Lands the shots now and stays (one undo step of the side file). True when nothing is left pending.</summary>
    [RelayCommand]
    public void Save() => SaveShots();

    public bool SaveShots()
    {
        bool done = Land();
        Reload();
        return done;
    }

    bool Land()
    {
        int n = PendingCount;
        if (n == 0) { TryDelete(); return true; }
        var book = Book();
        string created = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue));
        var snapshot = Copy(_state);
        Exception? problem = null;
        if (book == null || book.ReadOnly || !book.Change(f => RangeJournal.Land(f, snapshot, created), out problem))
        {
            // "still kept on the disk" only when they are; the journal is tried once more first
            if (JournalFailed) Persist();
            SayProblem?.Invoke(Loc.T(JournalFailed ? "RangeMode.NotSavedMemory" : "RangeMode.NotSaved"), problem);
            return false;
        }
        // in workups.json now: the journal goes, and the shots on screen are the stored ones
        foreach (var s in _state.Strings) s.Shots.Clear();
        _state.Strings.RemoveAll(s => s.Shots.Count == 0);
        TryDelete();
        Say?.Invoke(Loc.F("RangeMode.Saved", n.ToString(Loc.Culture)));
        return true;
    }

    void TryDelete()
    {
        try { RangeJournal.Delete(Store(), _state.Workup); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // an old journal left behind only lands its shots again if it is read; write an empty state over it
            try { _state.Seq++; Append(Store(), _state); } catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { SayProblem?.Invoke(Loc.T("RangeMode.JournalFailed"), e); }
        }
    }

    static RangeJournalState Copy(RangeJournalState s) => new()
    {
        Seq = s.Seq, Workup = s.Workup, Name = s.Name, Load = s.Load,
        Strings = s.Strings.Select(x => new RangeJournalString { Id = x.Id, MassKg = x.MassKg, Confirm = x.Confirm, Shots = x.Shots.Select(RangeJournal.Copy).ToList() }).ToList(),
    };

    public void SetUnits(UnitSet units)
    {
        _units = units;
        SpeedUnit = Format.Label(SpeedDef);
        // Digits typed in the old units would be read in the new ones at Enter
        if (IsOpen && Entry.Length > 0)
        {
            Entry = "";
            EntryBad = false;
            EntryNote = Loc.F("RangeMode.EntryUnits", SpeedUnit);
        }
        if (IsOpen) Reload();
    }

    public void Relocalize()
    {
        DecimalKey = Loc.Culture.NumberFormat.NumberDecimalSeparator;
        if (IsOpen) Reload();
    }

    // ── the keypad ───────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void Key(string key)
    {
        if (!IsOpen) return;
        if (key == "." || key == DecimalKey)
        {
            if (!Entry.Contains(DecimalKey, StringComparison.Ordinal)) Entry = (Entry.Length == 0 ? "0" : Entry) + DecimalKey;
        }
        else if (key.Length == 1 && char.IsAsciiDigit(key[0]) && Entry.Length < 8) Entry += key;
        EntryBad = false;
        EntryNote = "";
    }

    [RelayCommand]
    public void Back()
    {
        if (Entry.Length > 0) Entry = Entry[..^1];
        EntryBad = false;
        EntryNote = "";
    }

    [RelayCommand]
    public void ClearEntry() { Entry = ""; EntryBad = false; EntryNote = ""; }

    /// <summary>Adds the typed velocity as the string's next shot (written to the journal before this returns).</summary>
    [RelayCommand]
    public void Enter()
    {
        if (!IsOpen || Current() is not { } str) return;
        if (!Format.TryParseShown(Entry, Loc.Culture, out double shown) || SpeedDef.ToBase(shown) is var ms && !Workups.VelocityOk(ms))
        {
            EntryBad = Entry.Length > 0;
            EntryNote = Entry.Length > 0 ? Loc.T("RangeMode.EntryBad") : Loc.T("RangeMode.EntryEmpty");
            return;
        }
        var pending = PendingString(str);
        if (str.Shots.Count + pending.Shots.Count >= Workups.MaxShots) { EntryNote = Loc.F("RangeMode.StringHolds", Workups.MaxShots.ToString(Loc.Culture)); return; }   // Names no other string
        double speedMs = SpeedDef.ToBase(shown);
        pending.Shots.Add(new WorkupShot { VelocityMs = speedMs });
        Entry = "";
        EntryBad = false;
        EntryNote = "";
        Persist();
        Reload();
        AfterShot(str, speedMs);
    }

    // ── Waits, the cool-down and the voice ─────────────────────────────────────────────────────────────

    /// <summary>After a shot: its time and wait go to range-waits.json under range mode's own key for the string, the
    /// cool-down set for shots starts, and the voice says the shot and the string's SD and ES (GMP's numbers).</summary>
    void AfterShot(WorkupString str, double speedMs)
    {
        var now = Now();
        if (Waits() is { ReadOnly: false } waits && _state.Load.Path.Length > 0)
        {
            string title = Strings.FirstOrDefault(i => i.Id == str.Id)?.Charge ?? "";
            if (!waits.Change(f => RangeWaitsStore.Log(f, _state.Load, WaitKey(str.Id), title, now, null, speedMs), out var problem) && problem != null)
                SayProblem?.Invoke(Loc.T("RangeHands.NotWritten"), problem);
        }
        if (Hands()?.Data is not { } h) return;
        if (h.CoolShotS > 0) { _cool.Start(now, h.CoolShotS); Tick(); }
        var speeds = Stored() is { } w ? Merged(w).Strings.FirstOrDefault(s => s.Id == str.Id)?.Shots.Select(x => x.VelocityMs).OfType<double>().ToList() ?? [] : [];
        Speak(h, Spoken.AfterShot(speeds, speeds.Count, speedMs, h.SayShots, h.SayStats, _units));
    }

    void Speak(RangeHandsFile h, string? text)
    {
        if (!h.Voice || text is not { Length: > 0 } || Voice() is not { } v || !v.Check(Loc.Culture).Ok) return;
        v.Speak(text, Loc.Culture, h.Rate);
    }

    /// <summary>A key of a USB number pad or a foot pedal (the Hands-free range sheet's keys): runs its action. True
    /// when the key was used.</summary>
    public bool Press(string key, HandsMods mods)
    {
        if (!IsOpen || Hands() is not { } hands) return false;
        switch (RangeKeys.Resolve(RangeHandsStore.Bindings(hands.Data), key, mods))
        {
            case HandsActions.Enter: Enter(); return true;
            case HandsActions.Undo: UndoShot(); return true;
            case HandsActions.Next: NextString(); return true;
            case HandsActions.Prev: PrevString(); return true;
            case HandsActions.Save: Save(); return true;
            case HandsActions.Cool: StartCool(); return true;
            case HandsActions.Say: SayStats(); return true;
            default: return false;
        }
    }

    /// <summary>Starts (or starts again) the cool-down between shots.</summary>
    [RelayCommand]
    public void StartCool()
    {
        int s = Hands()?.Data.CoolShotS ?? 0;
        if (s <= 0) { Say?.Invoke(Loc.T("RangeHands.NoCoolSet")); return; }
        _cool.Start(Now(), s);
        Tick();
    }

    [RelayCommand]
    public void StopCool() { _cool.Stop(); CoolText = ""; Tick(); }

    /// <summary>Says the string's SD and ES again (shown in the status line when the voice is off).</summary>
    public void SayStats()
    {
        if (!IsOpen || Stored() is not { } w) return;
        var speeds = Merged(w).Strings.FirstOrDefault(s => s.Id == _string)?.Shots.Select(x => x.VelocityMs).OfType<double>().ToList() ?? [];
        string text = Spoken.StatsLine(Spoken.Stats(speeds), _units) ?? Loc.T("RangeHands.NoStats");
        if (Hands()?.Data is { Voice: true } h && Voice() is { } v && v.Check(Loc.Culture).Ok) Speak(h, text);
        else Say?.Invoke(text);
    }

    /// <summary>The view's clock while range mode is open: the countdown, and the voice once it has run out.</summary>
    public void Tick()
    {
        var now = Now();
        if (_cool.Tick(now))
        {
            CoolRunning = false;
            CoolText = Loc.T("RangeHands.CoolDone");
            if (Hands()?.Data is { SayCoolDone: true } h) Speak(h, Loc.T("RangeHands.SayReady"));
            return;
        }
        CoolRunning = _cool.Running;
        if (_cool.Running) CoolText = Loc.F("RangeHands.CoolLeft", CoolDown.Show(_cool.LeftS(now)));
    }

    /// <summary>Takes back the last shot not yet saved in this string.</summary>
    [RelayCommand]
    public void UndoShot()
    {
        if (!IsOpen || Current() is not { } str) return;
        var pending = _state.Strings.FirstOrDefault(s => s.Id == str.Id);
        if (pending == null || pending.Shots.Count == 0) return;
        pending.Shots.RemoveAt(pending.Shots.Count - 1);
        Persist();
        if (Waits() is { ReadOnly: false } waits && _state.Load.Path.Length > 0)
            waits.Change(f => RangeWaitsStore.TakeBack(f, _state.Load, WaitKey(str.Id)), out _);
        Reload();
        Say?.Invoke(Loc.T("RangeMode.ShotUndone"));
    }

    // ── the sign taps (on the last shot taken, while it is not saved yet) ────────────────────────────────────────

    [RelayCommand] public void TapPrimer(string look) => Tap(x => { if (Signs.PrimerLooks.Contains(look)) x.Primer = look; });
    [RelayCommand] public void TapEjector() => Tap(x => x.Ejector = !x.Ejector);
    [RelayCommand] public void TapBolt(string lift) => Tap(x => { if (Signs.BoltLifts.Contains(lift)) x.Bolt = lift; });

    void Tap(Action<WorkupShot> edit)
    {
        if (!IsOpen || LastPending() is not { } shot) return;
        edit(shot);
        Persist();
        Reload();
    }

    WorkupShot? LastPending() =>
        Current() is { } str && _state.Strings.FirstOrDefault(s => s.Id == str.Id) is { Shots.Count: > 0 } p ? p.Shots[^1] : null;

    // ── strings ──────────────────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    public void Pick(RangeStringItem item)
    {
        if (!IsOpen || item.Id == _string) return;
        _string = item.Id;
        Entry = "";
        EntryNote = "";
        Reload();
    }

    /// <summary>The next string; the cool-down set for strings starts.</summary>
    [RelayCommand]
    public void NextString()
    {
        string was = _string;
        Step(+1);
        if (_string != was && Hands()?.Data.CoolStringS is int s && s > 0) { _cool.Start(Now(), s); Tick(); }
    }
    [RelayCommand] public void PrevString() => Step(-1);

    void Step(int by)
    {
        int i = Strings.ToList().FindIndex(s => s.Id == _string);
        int j = Math.Clamp(i + by, 0, Strings.Count - 1);
        if (i >= 0 && j != i) Pick(Strings[j]);
    }

    [RelayCommand]
    public void ToggleSunlight()
    {
        Sunlight = !Sunlight;
        SunlightChanged?.Invoke(Sunlight);
    }

    // ── the journal ──────────────────────────────────────────────────────────────────────────────────────────────

    void Persist()
    {
        _state.Seq++;
        try
        {
            Append(Store(), _state);
            if (JournalFailed) { JournalFailed = false; Say?.Invoke(Loc.T("RangeMode.JournalBack")); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // the shots stay on screen and in memory; the banner says to save now
            if (!JournalFailed) SayProblem?.Invoke(Loc.T("RangeMode.JournalFailed"), e);
            JournalFailed = true;
        }
    }

    RangeJournalString PendingString(WorkupString str)
    {
        var p = _state.Strings.FirstOrDefault(s => s.Id == str.Id);
        if (p == null)
        {
            p = new RangeJournalString { Id = str.Id, MassKg = str.MassKg, Confirm = str.Confirm };
            _state.Strings.Add(p);
        }
        return p;
    }

    int PendingOf(string id) => _state.Strings.FirstOrDefault(s => s.Id == id)?.Shots.Count ?? 0;

    // ── reading ──────────────────────────────────────────────────────────────────────────────────────────────────

    WorkupRecord? Stored() => Book() is { } b ? Workups.Find(b.Data, _state.Workup) : null;

    static List<WorkupString> Order(WorkupRecord w) => Workups.Steps(w).Concat(w.Strings.Where(s => s.Confirm)).ToList();

    WorkupString? Current() => Stored() is { } w ? w.Strings.FirstOrDefault(s => s.Id == _string) ?? Order(w).FirstOrDefault() : null;

    /// <summary>The workup as it will be once the pending shots land: the stored shots, then the journal's.</summary>
    WorkupRecord Merged(WorkupRecord w)
    {
        var copy = new WorkupRecord { Id = w.Id, Rules = w.Rules, Load = w.Load };
        foreach (var s in w.Strings)
            copy.Strings.Add(new WorkupString { Id = s.Id, MassKg = s.MassKg, Confirm = s.Confirm, Shots = s.Shots.Concat(_state.Strings.FirstOrDefault(p => p.Id == s.Id)?.Shots ?? []).ToList() });
        return copy;
    }

    void Reload()
    {
        if (Stored() is not { } w) return;
        if (w.Strings.All(s => s.Id != _string) && Order(w).FirstOrDefault() is { } first) _string = first.Id;
        _rules = w.Rules;
        var merged = Merged(w);
        var rows = WorkupGuide.Rows(merged, _ => null, []);
        double? stop = WorkupGuide.StopAt(rows);
        // the tabs
        var order = Order(merged);
        if (Strings.Count != order.Count || Strings.Zip(order).Any(z => z.First.Id != z.Second.Id || !Workups.Same(z.First.MassKg, z.Second.MassKg)))
        {
            Strings.Clear();
            foreach (var s in order) Strings.Add(new RangeStringItem(this, s.Id, s.MassKg, s.Confirm));
        }
        foreach (var item in Strings)
        {
            var s = order.First(x => x.Id == item.Id);
            var row = rows.FirstOrDefault(r => r.String.Id == s.Id);
            item.Charge = (s.Confirm ? Loc.T("RangeMode.ConfirmShort") + " " : "") + Format.Charge(s.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units));
            item.Count = Loc.F("RangeMode.ShotCount", s.Shots.Count.ToString(Loc.Culture));
            item.On = s.Id == _string;
            item.Flagged = row?.Flagged ?? false;
            item.PastStop = row?.PastStop ?? false;
            item.Spoken = Loc.F(item.Flagged || item.PastStop ? "RangeMode.TabSpokenStop" : "RangeMode.TabSpoken", item.Charge, s.Shots.Count.ToString(Loc.Culture));
        }
        // the string shown
        var cur = merged.Strings.First(s => s.Id == _string);
        var stored = w.Strings.First(s => s.Id == _string);
        ChargeText = Strings.First(i => i.Id == _string).Charge;
        var st = WorkupGuide.LoggedStats(cur);
        double k = SpeedDef.FromBase(1);
        ShotsText = st.Shots.ToString(Loc.Culture);
        MeanText = st.VelocityMs is { } mean ? Format.Velocity(mean, _units) : "—";
        SdText = st.SdMs is { } sd ? Format.Number(sd * k, 1) : "—";
        EsText = st.EsMs is { } es ? Format.Number(es * k, 0) : "—";
        Shots.Clear();
        for (int i = cur.Shots.Count - 1; i >= 0; i--)
        {
            var x = cur.Shots[i];
            Shots.Add(new RangeShotItem
            {
                Number = (i + 1).ToString(Loc.Culture),
                Velocity = x.VelocityMs is { } v ? Format.Velocity(v, _units) : "—",
                Signs = SignWords(x),
                Pending = i >= stored.Shots.Count,
                Flagged = WorkupGuide.ReasonsOf(_rules, x).Count > 0,
            });
        }
        // the last shot's signs, for the taps
        var last = LastPending();
        CanTap = last != null;
        (Primer, Ejector, Bolt) = last != null ? (last.Primer, last.Ejector, last.Bolt) : (Signs.Normal, false, Signs.Normal);
        LastShotText = last != null && last.VelocityMs is { } lv
            ? Loc.F("RangeMode.TapsFor", cur.Shots.Count.ToString(Loc.Culture), Format.Velocity(lv, _units), SpeedUnit)
            : Loc.T("RangeMode.TapsNone");
        // stop and check: this string at or past the lowest flagged charge
        Stopped = stop is { } kg && cur.MassKg >= kg - MeasuredSpread.SameMassKg;
        var flaggedRow = rows.Where(r => r.Flagged).OrderBy(r => r.String.MassKg).FirstOrDefault();
        StopText = Stopped && flaggedRow != null
            ? Loc.F("RangeMode.StopText", Format.Charge(flaggedRow.String.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units)), Ogive.Features.Workup.WorkupViewModel.ReasonsText(flaggedRow.Reasons))
            : "";
        // what is not saved yet
        int n = PendingCount;
        HasPending = n > 0;
        PendingText = n == 0 ? Loc.T("RangeMode.AllSaved")
            : JournalFailed ? Loc.F("RangeMode.PendingMemory", n.ToString(Loc.Culture))
            : Loc.F("RangeMode.PendingDisk", n.ToString(Loc.Culture));
    }

    static string SignWords(WorkupShot x)
    {
        var parts = new List<string>();
        if (x.Primer != Signs.Normal) parts.Add(Loc.T("RangeMode.PrimerWord") + " " + Loc.T("Workup.Primer." + x.Primer));
        if (x.Ejector) parts.Add(Loc.T("Workup.Reason.Ejector"));
        if (x.Bolt != Signs.Normal) parts.Add(Loc.T("RangeMode.BoltWord") + " " + Loc.T("Workup.Bolt." + x.Bolt));
        return parts.Count == 0 ? Loc.T("RangeMode.NoSigns") : string.Join(" · ", parts);
    }
}
