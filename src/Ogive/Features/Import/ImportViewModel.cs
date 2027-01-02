using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Core.Import;
using Ogive.Core;

namespace Ogive.Features.Import;

public sealed record ImportDeviceRow(ImportKind Kind, string Name);
public sealed record ImportTargetRow(long Id, string Title);

/// <summary>One line of the preview: a charge as it will be added, or a file that gave nothing.</summary>
public sealed record ImportPreviewRow(string Name, string Mass, string Shots, bool Warn, string Speed = "");

/// <summary>GMP's Measure "Import ▸" as a modal sheet. The device, the files (Browse, or dropped on the
/// window), then what will be added, shown before anything is written: each file's outcome and each charge with the name
/// and mass GMP's import gives it. Add writes it as one undo step into the chosen sheet or a new one; nothing is written
/// before that. A file that cannot be read gets a calm notice (<see cref="SayProblem"/>) and the others still read.
/// GMP's two unit questions are asked, never answered for the user: ProChrono's metric or imperial
/// before its files are read, and whether a Garmin Xero file's FPS speeds are really m/s when a file labels them FPS.
/// Add stays off until each question that applies is answered; each preview row shows its first shot's speed.</summary>
public sealed partial class ImportViewModel : ObservableObject
{
    LoadSession? _session;
    UnitSet _units = UnitSet.Imperial;
    long _epoch;
    IReadOnlyList<string> _files = [];
    ImportPlan? _plan;
    ImportPlan? _raw;   // as read, before it is filed under a test plan
    Core.Store.RangePlan? _rangePlan;
    bool _loading;
    bool _readMs;
    readonly HashSet<string> _told = [];

    public Action<Action> Post { get; set; } = UiJobs.Post;
    /// <summary>Runs the file reading: off the UI thread (tests run it in place).</summary>
    public Func<Func<ImportPlan>, Task<ImportPlan>> Work { get; set; } = f => Task.Run(f);
    /// <summary>Asks for files or a folder of a device; empty when cancelled.</summary>
    public Func<ImportKind, Task<IReadOnlyList<string>>>? Pick { get; set; }
    /// <summary>The chronograph chosen last time (the shell keeps it in the settings), and where a
    /// device the user chooses is told, so the next Import opens on it.</summary>
    public Func<ImportDevice?>? LastDevice { get; set; }
    public Action<ImportDevice>? DeviceChosen { get; set; }
    /// <summary>A problem to say calmly (the shell's notice), with the exception for its details and the log.</summary>
    public Action<string, Exception?>? Problem { get; set; }
    public Action<string>? Say { get; set; }
    /// <summary>Called after an import was written: the sheet it went into.</summary>
    public Action<long>? Added { get; set; }
    /// <summary>The newest read, its result shown or dropped included (tests wait on it).</summary>
    public Task Reading { get; private set; } = Task.CompletedTask;
    /// <summary>The load's newest test plan, offered to file the strings under (the shell asks Test plan).</summary>
    public Func<LoadSession, Core.Store.RangePlan?>? PlanFor { get; set; }

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] ImportDeviceRow? _device;
    [ObservableProperty] ImportTargetRow? _target;
    /// <summary>ProChrono's units: null until the user answers (GMP's AskImportUnitsAsync).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ProMetricOn), nameof(ProImperialOn), nameof(NeedsUnits), nameof(CanAdd))] bool? _proMetric;
    /// <summary>Whether a Garmin file's FPS-labelled speeds are m/s: null until the user answers (GMP's AskGarminUnitsAsync).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(GarminMsOn), nameof(GarminFpsOn), nameof(NeedsGarmin), nameof(CanAdd))] bool? _garminMs;
    [ObservableProperty] string _filesText = "";
    [ObservableProperty] string _summary = "";
    [ObservableProperty] string _hint = "";
    [ObservableProperty] bool _busy;
    /// <summary>The strings are filed under the test plan's charges, in plan order (off until ticked).</summary>
    [ObservableProperty] bool _usePlan;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPlanOffer))] string _planOffer = "";
    public bool HasPlanOffer => PlanOffer.Length > 0;

    public ObservableCollection<ImportDeviceRow> Devices { get; } = [];
    public ObservableCollection<ImportTargetRow> Targets { get; } = [];
    public ObservableCollection<ImportPreviewRow> Rows { get; } = [];
    public ObservableCollection<ImportPreviewRow> FileRows { get; } = [];

    public bool IsProChrono => Device?.Kind.Device == ImportDevice.ProChrono;
    public bool AsksGarmin => _plan?.AskGarmin == true;
    // Settable for the radio buttons (two-way); ticking one answers, nothing is ever ticked for the user (I2)
    public bool ProMetricOn { get => ProMetric == true; set { if (value) ProMetric = true; } }
    public bool ProImperialOn { get => ProMetric == false; set { if (value) ProMetric = false; } }
    public bool GarminMsOn { get => GarminMs == true; set { if (value) GarminMs = true; } }
    public bool GarminFpsOn { get => GarminMs == false; set { if (value) GarminMs = false; } }
    /// <summary>ProChrono files are waiting for their units: nothing is read until the user says.</summary>
    public bool NeedsUnits => IsProChrono && ProMetric == null;
    /// <summary>A Garmin file labels its speeds FPS and the user has not said whether they are: Add waits.</summary>
    public bool NeedsGarmin => AsksGarmin && GarminMs == null;
    public bool HasFiles => _files.Count > 0;
    public bool HasRows => Rows.Count > 0;
    public bool HasFileRows => FileRows.Count > 0;
    public bool HasHint => Hint.Length > 0;
    public bool CanAdd => _plan is { CanAdd: true } && Target != null && !Busy && !NeedsUnits && !NeedsGarmin && _session?.Doc.Locked == false;
    public ImportPlan? Plan => _plan;
    public IReadOnlyList<string> Files => _files;

    partial void OnHintChanged(string value) => OnPropertyChanged(nameof(HasHint));
    partial void OnBusyChanged(bool value) => OnPropertyChanged(nameof(CanAdd));
    partial void OnTargetChanged(ImportTargetRow? value) => OnPropertyChanged(nameof(CanAdd));
    partial void OnDeviceChanged(ImportDeviceRow? value)
    {
        OnPropertyChanged(nameof(IsProChrono));
        OnPropertyChanged(nameof(NeedsUnits));
        if (_loading) return;
        if (value is { } chosen) DeviceChosen?.Invoke(chosen.Kind.Device);
        // after a wrong guess the files are kept and read again as the new device, when they are its kind of file;
        // the questions start over (another device, another answer)
        var keep = value is { Kind.Folder: false } k ? _files.Where(f => k.Kind.Extensions.Contains(Path.GetExtension(f).TrimStart('.'), StringComparer.OrdinalIgnoreCase)).ToList() : [];
        SetFiles(keep.Count == _files.Count ? keep : []);
        if (_files.Count > 0) _ = ReadAgain();
    }
    partial void OnProMetricChanged(bool? value) { if (!_loading && IsProChrono && value != null) _ = ReadAgain(); }
    partial void OnGarminMsChanged(bool? value)
    {
        // the first read was as the files say (FPS), as GMP's is; only m/s reads the labelled files again
        if (!_loading && value != null && value != _readMs) { _ = ReadAgain(); return; }
        if (!_loading && value != null && _files.Count > 0) Hint = "";
        Notify();
    }

    /// <summary>Opens on the load's sheets: the device (when known) and its files (when dropped), the chosen sheet the
    /// target; a new sheet when the load has none.</summary>
    public void Open(LoadSession session, UnitSet units, long currentSheet, ImportDevice? device = null, IReadOnlyList<string>? files = null)
    {
        // Opened again on the same load after F1 (Park), with nothing new dropped, it reads the same
        // files as the same device, filed the same way
        var parked = _parked;
        _parked = null;
        if (parked is { } p && !ReferenceEquals(p.Session, session)) parked = null;
        if (device != null || files != null) parked = null;
        if (parked is { } back) (device, files, currentSheet) = (back.Device, back.Files, back.Target);
        // With nothing dropped, the sheet opens on the chronograph chosen last time, not always Caldwell
        device ??= files is { Count: > 0 } ? null : LastDevice?.Invoke();
        _session = session;
        _units = units;
        _epoch++;
        _loading = true;
        try
        {
            _rangePlan = null;
            try { _rangePlan = PlanFor?.Invoke(session); }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceWarning($"Ogive import: no test plan read: {e.Message}"); }
            UsePlan = false;
            PlanOffer = "";
            Devices.Clear();
            foreach (var k in MeasureImport.Kinds) Devices.Add(new(k, Loc.T(k.NameKey)));
            // dropped files whose device could not be told: no device is shown, and choosing one reads them
            Device = device is null && files is { Count: > 0 } ? null : Devices.FirstOrDefault(d => d.Kind.Device == (device ?? ImportDevice.Caldwell));
            Targets.Clear();
            var sheets = Measurements.Sheets(session.Doc);
            for (int i = 0; i < sheets.Count; i++)
                Targets.Add(new(sheets[i].Id, sheets[i].Title.Length > 0 ? sheets[i].Title : Loc.F("Measure.SheetN", i + 1)));
            Targets.Add(new(0, Loc.T("Import.NewSheet")));
            Target = Targets.FirstOrDefault(t => t.Id == currentSheet && t.Id != 0) ?? Targets[^1];
            SetFiles(files ?? []);
            if (parked is { } again) (ProMetric, GarminMs, UsePlan) = (again.ProMetric, again.GarminMs, again.UsePlan);
        }
        finally { _loading = false; }
        IsOpen = true;
        if (_files.Count > 0) _ = ReadAgain();
    }

    /// <summary>Closes the sheet for F1's help page, keeping what it was reading (the files, the device,
    /// the target sheet and the answers), so opening it again on the same load carries on. Any other close forgets them.</summary>
    public void Park()
    {
        if (!IsOpen || _session is not { } s || _files.Count == 0) { Close(); return; }
        var keep = new ParkedImport(s, Device?.Kind.Device, _files.ToList(), Target?.Id ?? 0, ProMetric, GarminMs, UsePlan);
        Close();
        _parked = keep;
    }

    sealed record ParkedImport(LoadSession Session, ImportDevice? Device, IReadOnlyList<string> Files, long Target, bool? ProMetric, bool? GarminMs, bool UsePlan);
    ParkedImport? _parked;

    public void Close()
    {
        _parked = null;
        _epoch++;   // a read still running never writes into a closed sheet
        IsOpen = false;
        _plan = null;
        _raw = null;
        _rangePlan = null;
        PlanOffer = "";
        Busy = false;
        Rows.Clear();
        FileRows.Clear();
    }

    [RelayCommand] void CloseSheet() => Close();
    [RelayCommand] void UseImperial() => ProMetric = false;
    [RelayCommand] void UseMetric() => ProMetric = true;
    [RelayCommand] void UseGarminFps() => GarminMs = false;
    [RelayCommand] void UseGarminMs() => GarminMs = true;

    /// <summary>A new set of files (or none): the preview and both questions start over.</summary>
    void SetFiles(IReadOnlyList<string> files)
    {
        _epoch++;   // a read of the old files never shows over the new ones
        Busy = false;
        _files = files;
        _plan = null;
        _raw = null;
        PlanOffer = "";
        _readMs = false;
        _told.Clear();
        bool was = _loading;
        _loading = true;
        try { ProMetric = null; GarminMs = null; }
        finally { _loading = was; }
        Rows.Clear();
        FileRows.Clear();
        Summary = "";
        Hint = files.Count == 0 ? Loc.T("Import.Choose") : Device is null ? Loc.T("Import.PickDevice") : "";
        FilesText = files.Count == 0 ? "" : string.Join(", ", files.Select(Path.GetFileName));
        Notify();
    }

    void Notify()
    {
        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(HasFileRows));
        OnPropertyChanged(nameof(AsksGarmin));
        OnPropertyChanged(nameof(NeedsUnits));
        OnPropertyChanged(nameof(NeedsGarmin));
        OnPropertyChanged(nameof(CanAdd));
    }

    [RelayCommand]
    async Task Browse()
    {
        if (Device is not { } d || Pick is null) return;
        long epoch = _epoch;
        var picked = await Pick(d.Kind);
        if (epoch != _epoch || !IsOpen || picked.Count == 0) return;
        var files = picked;
        if (d.Kind.Folder)
        {
            files = MeasureImport.FolderFiles(picked[0], out var problem);
            if (problem != null) { Problem?.Invoke(problem, null); if (files.Count == 0) return; }
        }
        SetFiles(files);
        await ReadAgain();
    }

    /// <summary>Files dropped on the open sheet: they replace the files, read as the device shown (its questions anew).
    /// Files of different kinds are refused with a word; files the device shown does not read (or no device shown)
    /// wait for a device to be chosen, as an unguessed drop does.</summary>
    public void Dropped(IReadOnlyList<string> files)
    {
        if (!IsOpen || files.Count == 0) return;
        if (MeasureImport.Mixed(files)) { Problem?.Invoke(Loc.T("Import.Mixed"), null); return; }
        if (Device is { } d && MeasureImport.Reads(d.Kind, files))
        {
            SetFiles(files);
            _ = ReadAgain();
            return;
        }
        bool was = _loading;
        _loading = true;
        try { Device = null; }
        finally { _loading = was; }
        SetFiles(files);   // says "choose the device", and choosing one reads them
    }

    /// <summary>Reads the files again with the choices made (units); the preview follows.</summary>
    public Task ReadAgain()
    {
        if (_session is not { } s || Device is not { } d || _files.Count == 0) return Reading = Task.CompletedTask;
        long epoch = ++_epoch;
        if (NeedsUnits)
        {
            // GMP asks ProChrono's units before it reads: nothing is read, nothing can be added, until they are chosen
            Busy = false;
            _plan = null;
            Rows.Clear();
            FileRows.Clear();
            Summary = "";
            Hint = Loc.T("Import.AnswerFirst");
            Notify();
            return Reading = Task.CompletedTask;
        }
        var files = _files;
        bool metric = ProMetric == true, ms = GarminMs == true;
        Busy = true;
        return Reading = Run(epoch, s, d, files, metric, ms);
    }

    async Task Run(long epoch, LoadSession s, ImportDeviceRow d, IReadOnlyList<string> files, bool metric, bool ms)
    {
        ImportPlan plan;
        try { plan = await Work(() => MeasureImport.Read(s.Doc, d.Kind.Device, files, metric, ms)); }
        catch (Exception e)
        {
            // Read says a bad file in its plan and never throws for one; anything else (GMP's masses, a fault) is still a
            // calm notice, logged, and the sheet is not left busy
            Trouble.Log("import", e);
            Post(() => { if (epoch == _epoch && IsOpen) { Busy = false; Notify(); Problem?.Invoke(Loc.F("Import.Failed", d.Name, Trouble.Reason(e)), e); } });
            return;
        }
        Post(() =>
        {
            if (epoch != _epoch || !IsOpen) return;   // a late result never writes into a closed sheet
            _readMs = ms;
            Show(plan);
        });
    }

    /// <summary>Ticked or not, the read is shown again, filed under the plan or as it was read. While a read is
    /// running (a Garmin file read again in m/s) the old read is not shown again: the new one, when it lands, is filed as
    /// the box then says.</summary>
    partial void OnUsePlanChanged(bool value)
    {
        if (!_loading && IsOpen && !Busy && _raw != null) Show(_raw);
    }

    /// <summary>The read as it will be added: filed under the load's test plan when that is ticked and the strings
    /// match it (<see cref="Core.Store.RangePlans.Match"/>), else as read. The offer says which way it files.</summary>
    ImportPlan Planned(ImportPlan raw)
    {
        PlanOffer = "";
        if (_rangePlan is not { } rp || !raw.CanAdd || Core.Store.RangePlans.Match(rp, raw.Rows.Select(r => r.Shots).ToList()) is not { } match) return raw;
        string name = rp.Name.Trim().Length > 0 ? rp.Name : Loc.T("Plan.Unnamed");
        string date = EntryDates.Show(rp.Created, Loc.Culture);
        PlanOffer = match.Kind == Core.Store.PlanMatchKind.ByShot
            ? Loc.F("Import.PlanByShot", name, date, raw.Shots, rp.Charges.Count)
            : Loc.F("Import.PlanByString", name, date, Math.Min(raw.Rows.Count, rp.Charges.Count))
              + (raw.Rows.Count > rp.Charges.Count ? " " + Loc.T("Import.PlanExtra") : "");
        if (!UsePlan) return raw;
        var unit = Format.Label(Format.ChargeUnit(_units));
        var names = rp.Charges.Select(c => Format.Charge(c.MassKg, _units) + " " + unit).ToList();
        try { return MeasureImport.WithCharges(raw, Core.Store.RangePlans.FileUnder(raw.Charges, rp, match, names)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Problem?.Invoke(Loc.T("Import.PlanFailed"), e);
            return raw;
        }
    }

    void Show(ImportPlan raw)
    {
        _raw = raw;
        var plan = Planned(raw);
        _plan = plan;
        Busy = false;
        Rows.Clear();
        FileRows.Clear();
        var speedUnit = Format.Label(_units.Result(Quantity.Velocity));
        foreach (var r in plan.Rows)
            Rows.Add(new(r.Name, r.MassKg > 0 ? Format.Charge(r.MassKg, _units) + " " + Format.Label(Format.ChargeUnit(_units)) : Loc.T("Import.NoMass"),
                r.Shots == 0 ? Loc.T("Import.NoShots") : r.Counted == r.Shots ? Loc.F("Import.ShotsN", r.Shots) : Loc.F("Import.ShotsCountN", r.Shots, r.Counted),
                r.Shots == 0 || r.MassKg <= 0,
                r.AverageMs is { } v ? Loc.F("Import.AverageSpeed", Format.Velocity(v, _units) + " " + speedUnit) : ""));
        foreach (var f in plan.Files.Where(f => f.Problem != null))
            FileRows.Add(new(f.Name, "", f.Problem!, true));
        Summary = plan.CanAdd ? Loc.F("Measure.ChargesAndShots", plan.Rows.Count, plan.Shots)
            + (plan.Groups.Count > 0 ? " · " + Loc.F("Import.GroupTabs", plan.Groups.Count) : "") : Loc.T("Import.Nothing");
        Hint = plan.AskGarmin && GarminMs == null ? Loc.T("Import.AnswerFirst") : "";
        Notify();
        // a file that could not be read at all gets a calm notice naming why, once for this set of files (a re-read for
        // another answer does not say it again); the others were still read
        if (plan.Files.Where(f => f.Unreadable).Select(f => f.Problem!).Where(_told.Add).ToList() is { Count: > 0 } bad) Problem?.Invoke(string.Join("\n", bad), null);
    }

    /// <summary>Writes the preview: one undo step, into the chosen sheet or a new one.</summary>
    [RelayCommand]
    public void Add()
    {
        if (_session is not { } s || _plan is not { CanAdd: true } plan || Target is not { } t || s.Doc.Locked || Busy) return;   // a read still running: its result is not in yet
        long id;
        if (t.Id == 0)
        {
            int n = Measurements.Sheets(s.Doc).Count + 1;
            id = MeasureImport.AddAsNewSheet(s.Doc, plan, Loc.F("Measure.SheetN", n));
        }
        else id = MeasureImport.AddTo(s.Doc, t.Id, plan) ? t.Id : 0;
        if (id == 0) { Problem?.Invoke(Loc.T("Import.SheetGone"), null); return; }
        int charges = plan.Rows.Count;
        Close();
        Added?.Invoke(id);
        Say?.Invoke(plan.Groups.Count > 0 ? Loc.F("Import.AddedWithGroups", charges, plan.Groups.Count) : Loc.F("Import.Added", charges));
    }
}
