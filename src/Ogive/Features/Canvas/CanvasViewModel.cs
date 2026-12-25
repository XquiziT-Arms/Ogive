using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Canvas;

/// <summary>A pinned variant of the load: its result kept as it was, drawn dashed over the live curves and compared
/// with the live numbers.</summary>
public sealed partial class PinViewModel(string name, int colorIndex, Simulation sim, string summary, Action<PinViewModel> remove) : ObservableObject
{
    public string Name => name;
    public int ColorIndex => colorIndex;
    public Simulation Sim => sim;
    public string Summary => summary;
    public string Tone => "pin" + colorIndex;
    [ObservableProperty] string _velocityText = "";
    [ObservableProperty] string _pressureText = "";
    [ObservableProperty] string _deltaVelocity = "";
    [ObservableProperty] string _deltaPressure = "";
    /// <summary>The model the pin was run with, shown only when it is not the model the load runs with now: its
    /// deltas are then partly the other model, not only the load. Empty when the models are the same.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasModelTag))] string _modelTag = "";
    [ObservableProperty] string _modelTagTip = "";
    public bool HasModelTag => ModelTag.Length > 0;
    [RelayCommand] void Remove() => remove(this);
    /// <summary>The load and the settings the pin was made with: what "what changed" compares the load now against.</summary>
    public System.Xml.Linq.XDocument? Load { get; init; }
    public Grt.Engine.Settings? Settings { get; init; }
    public Action<PinViewModel> AskExplain { get; init; } = _ => { };
    [RelayCommand] void Explain() => AskExplain(this);
    public string ExplainSpoken => Loc.F("Explain.Spoken", name);
    /// <summary>What the two deltas on the chip are: the load now against this pin.</summary>
    public string NowVs => Loc.F("Canvas.NowVsPin", name);
}

/// <summary>One line of "what changed": an input, its two values, and what changing it alone does.</summary>
public sealed record ExplainRow(string Name, string Change, string Velocity, string Pressure)
{
    /// <summary>The line for what the single changes do not add up to.</summary>
    public bool Rest { get; init; }
    public bool HasChange => Change.Length > 0;
}

public sealed record NoticeViewModel(string Text, string Icon, string Tone);

/// <summary>What the space under the big numbers shows.</summary>
public enum ResultView { Curves, Burn, Timing, Sense }

/// <summary>One barrel-time node in the timing view's list.</summary>
public sealed record TimingRowViewModel(string Name, string Time, string Deviation, string Hint, string Tone, bool Nearest)
{
    /// <summary>An icon in front of the hint ("lock" for a node past the limit); empty for none.</summary>
    public string Icon { get; init; } = "";
    public bool HasIcon => Icon.Length > 0;
    public string? Tip { get; init; }
}

/// <summary>The load as a canvas: inputs on the left, the result as a few big numbers and two curves, the charge
/// as a slider under them. Everything shown is formatted from the session's newest <see cref="Simulation"/>.</summary>
public sealed partial class CanvasViewModel : ObservableObject
{
    LoadSession? _session;
    UnitSet _units = UnitSet.Imperial;
    Simulation? _sim;
    long _zoneRun;
    IDisposable? _sliderGroup;

    public ObservableCollection<GroupViewModel> Groups { get; } = [];
    /// <summary>The rest of GMP's inputs, shown when <see cref="ShowAll"/> is on.</summary>
    public ObservableCollection<MoreGroupViewModel> MoreGroups { get; } = [];
    [ObservableProperty] bool _showAll;
    [RelayCommand] void ToggleAll() => ShowAll = !ShowAll;

    /// <summary>The yellow caution line: up at every start, gone for the session once its × is clicked (never saved).</summary>
    [ObservableProperty] bool _cautionShown = true;
    [RelayCommand] void CloseCaution() => CautionShown = false;

    public string AllInputsTip => ShowAll ? Loc.T("Canvas.HideTheRestOfThe") : Loc.T("Canvas.PowderConstantsBoreTailRifle");
    /// <summary>Told when "All inputs" opens or closes, so the shell can remember it.</summary>
    public Action<bool> ShowAllChanged { get; set; } = _ => { };
    partial void OnShowAllChanged(bool value)
    {
        OnPropertyChanged(nameof(AllInputsTip));
        ShowAllChanged(value);
    }
    // ── GMP's "User verified" marks ─────────────────────────────────────────────────────────────────
    /// <summary>GMP's "Not verified yet: …" for the load shown; "" once all eleven inputs are verified.</summary>
    [ObservableProperty] string _verifyNote = "";
    [ObservableProperty] bool _hasVerifyNote;
    /// <summary>GMP's legend: "Red: unverified · Orange: user entered · Green: user verified".</summary>
    public string VerifyLegend => Loc.T("Verify.Legend").Replace("\n", " · ");
    public string VerifyRowTip => VerifyNote + "\n\n" + Loc.T("Verify.Legend");
    public string VerifyUnverifiedWord => Verify.Word(Grt.Core.MeasureState.Unverified);
    public string VerifyEnteredWord => Verify.Word(Grt.Core.MeasureState.Entered);
    public string VerifyVerifiedWord => Verify.Word(Grt.Core.MeasureState.Verified);
    /// <summary>The note near the result goes to the first input left to verify (opening "All inputs" for CBTO and BBTO).</summary>
    [RelayCommand]
    void ShowVerify()
    {
        if (_session is { } s && Verify.NotVerified(s.Doc) is { Count: > 0 } left) FocusField(left[0]);
    }

    void ShowVerifyNote()
    {
        VerifyNote = _session is { } s ? Verify.Note(s.Doc) : "";
        HasVerifyNote = VerifyNote.Length > 0;
        OnPropertyChanged(nameof(VerifyRowTip));
    }

    public ObservableCollection<PinViewModel> Pins { get; } = [];
    public ObservableCollection<NoticeViewModel> Notices { get; } = [];
    /// <summary>The footer's one line: the most serious notice. The rest wait behind <see cref="MoreNoticesText"/>,
    /// so the footer keeps its height whatever the engine has to say.</summary>
    [ObservableProperty] string _noticeText = "";
    [ObservableProperty] string _noticeIcon = "info";
    [ObservableProperty] string _noticeTone = "muted";
    [ObservableProperty] bool _hasNotice;
    [ObservableProperty] string _moreNoticesText = "";
    [ObservableProperty] bool _hasMoreNotices;
    /// <summary>The load has a charge to slide (a blank load has not).</summary>
    [ObservableProperty] bool _hasCharge;

    void ShowNotices(IEnumerable<NoticeViewModel> notices)
    {
        Notices.Clear();
        foreach (var n in notices.OrderBy(n => n.Tone == "danger" ? 0 : n.Tone == "warn" ? 1 : 2)) Notices.Add(n);
        HasNotice = Notices.Count > 0;
        (NoticeText, NoticeIcon, NoticeTone) = HasNotice ? (Notices[0].Text, Notices[0].Icon, Notices[0].Tone) : ("", "info", "muted");
        HasMoreNotices = Notices.Count > 1;
        MoreNoticesText = HasMoreNotices ? "+" + (Notices.Count - 1).ToString(Loc.Culture) : "";
    }
    public ObservableCollection<TimingRowViewModel> TimingRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCurves), nameof(IsBurn), nameof(IsTiming), nameof(IsSense))]
    ResultView _view;
    public bool IsSense => View == ResultView.Sense;
    [RelayCommand] void ShowSense() => View = ResultView.Sense;
    partial void OnViewChanged(ResultView value) { if (value == ResultView.Sense) RefreshSense(); }
    public bool IsCurves => View == ResultView.Curves;
    public bool IsBurn => View == ResultView.Burn;
    public bool IsTiming => View == ResultView.Timing;
    [RelayCommand] void ShowCurves() => View = ResultView.Curves;
    [RelayCommand] void ShowBurn() => View = ResultView.Burn;
    [RelayCommand] void ShowTiming() => View = ResultView.Timing;

    /// <summary>Asks the shell to open the picker for a database table.</summary>
    public Action<string> Pick { get; set; } = _ => { };

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ResultOpacity))] bool _hasResult;
    public double ResultOpacity => HasResult ? 1 : 0;
    [ObservableProperty] bool _hasLoad;
    [ObservableProperty] string _velocityText = "–";
    [ObservableProperty] string _velocityUnit = "";
    [ObservableProperty] string _energyText = "";
    [ObservableProperty] string _pressureText = "–";
    [ObservableProperty] string _pressureUnit = "";
    [ObservableProperty] double _pressureRatio;
    [ObservableProperty] PressureLevel _level;
    [ObservableProperty] string _levelText = "";
    /// <summary>The model behind the result, when it is not the model of Gordon's Reloading Tool.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasModelText))] string _modelText = "";
    public bool HasModelText => ModelText.Length > 0;
    [ObservableProperty] string _levelIcon = "check";
    [ObservableProperty] string _levelTone = "ok";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PressureSpoken))] string _percentText = "";
    public string PressureSpoken => Loc.F("Canvas.Spoken.Pressure", PercentText);
    public string FillSpoken => Loc.F("Canvas.Spoken.Fill", FillText);
    public string BurntSpoken => Loc.F("Canvas.Spoken.Burnt", BurntText);
    [ObservableProperty] string _limitText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FillSpoken))] string _fillText = "–";
    [ObservableProperty] double _fillRatio;
    [ObservableProperty] string _fillNote = "";
    /// <summary>A load ratio over 100 % (compressed, or GMP's too-high flag) is said beside the load ratio
    /// in the warning colour, not only inside "Trust in this result".</summary>
    [ObservableProperty] bool _fillCompressed;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BurntSpoken))] string _burntText = "–";
    [ObservableProperty] double _burntRatio;
    [ObservableProperty] string _burntNote = "";
    [ObservableProperty] string _barrelTimeText = "–";
    [ObservableProperty] string _muzzlePressureText = "";
    // The rest of GMP's default result list, for the tiles the user may add (Make it yours).
    // Each value is written with GMP's mask (Grt.App ResultView): efficiency 0.0 %, outflow 0.0, spin 0.0 krpm (none
    // without a twist), recoil energy 0.00 (none without the rifle weight), IPSC and MIP factors 0.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EfficiencySpoken))] string _efficiencyText = "–";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OutflowSpoken))] string _outflowText = "–";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SpinSpoken))] string _spinText = "–";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RecoilSpoken))] string _recoilText = "–";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FactorsSpoken))] string _factorsText = "–";
    [ObservableProperty] string _energyUnit = "";
    [ObservableProperty] string _spinNote = "";
    [ObservableProperty] string _recoilNote = "";
    public string EfficiencySpoken => Loc.F("Canvas.Spoken.Tile", Loc.T("Result.Efficiency"), EfficiencyText, "%");
    public string OutflowSpoken => Loc.F("Canvas.Spoken.Tile", Loc.T("Result.Outflow"), OutflowText, VelocityUnit);
    public string SpinSpoken => Loc.F("Canvas.Spoken.Tile", Loc.T("Result.Spin"), SpinText, "krpm");
    public string RecoilSpoken => Loc.F("Canvas.Spoken.Tile", Loc.T("Result.RecoilEnergy"), RecoilText, EnergyUnit);
    public string FactorsSpoken => Loc.F("Canvas.Spoken.Tile", Loc.T("Result.IpscMip"), FactorsText, "");
    /// <summary>True while a number or the charge slider is being dragged: the charts keep the curve the drag
    /// started from as a ghost.</summary>
    [ObservableProperty] bool _scrubbing;
    [ObservableProperty] ChartModel _pressureChart = ChartModel.Empty;
    [ObservableProperty] ChartModel _velocityChart = ChartModel.Empty;
    [ObservableProperty] string _pressureChartCaption = "";
    [ObservableProperty] string _velocityChartCaption = "";
    [ObservableProperty] ChartModel _burnChart = ChartModel.Empty;
    [ObservableProperty] ChartModel _travelChart = ChartModel.Empty;
    [ObservableProperty] string _travelChartCaption = "";
    [ObservableProperty] StripModel _strip = StripModel.Empty;
    [ObservableProperty] string _timingHeadline = "";
    [ObservableProperty] string _timingDetail = "";
    [ObservableProperty] string _timingNote = "";
    [ObservableProperty] bool _hasTiming;
    /// <summary>Said under the node list when a node cannot be reached under the limit.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReachNote))] string _reachNote = "";
    public bool HasReachNote => ReachNote.Length > 0;
    /// <summary>The slider's sweep over the charge: where the limit is, and what the barrel time is there.</summary>
    LadderSweep? _zones;
    /// <summary>The sweep is from before the last change of the load and a new one is on its way. Until it lands
    /// nothing is read off the old one: the node list says no more than the load's own level allows, and the
    /// slider's zones are drawn faint.</summary>
    [ObservableProperty] bool _zonesStale;

    void MarkZonesStale()
    {
        if (ZonesStale) return;
        ZonesStale = true;
        if (_timed is { HasNumbers: true } timed) ShowTimingOf(BarrelTiming.Of(timed, HalfNodes));
    }
    [ObservableProperty] string _emptyTitle = "";
    [ObservableProperty] string _emptyText = "";

    [ObservableProperty] double _sliderMin;
    [ObservableProperty] double _sliderMax = 1;
    [ObservableProperty] double _sliderValue;
    [ObservableProperty] double _sliderNearAt = double.NaN;
    [ObservableProperty] double _sliderLimitAt = double.NaN;
    /// <summary>The charges (display unit) where the pressure colours change on the slider: ten times the shot start
    /// (at most Pmax −30 %), −25 %, −15 %, −10 % and −5 %; NaN past the slider's end. Empty until the sweep is in.</summary>
    [ObservableProperty] double[] _sliderBandAt = [];
    [ObservableProperty] double _sliderTick = 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChargeSpoken))] string _chargeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChargeSpoken))] string _chargeUnit = "";
    /// <summary>The slider as a screen reader says it.</summary>
    /// <summary>The slider's name for a screen reader; its value and unit come from the slider's own peer.</summary>
    public string ChargeName => Fields.Charge.Label;
    public string ChargeSpoken => Loc.F("Canvas.ChargeSpoken", ChargeText, ChargeUnit).TrimEnd();
    [ObservableProperty] string _headroomText = "";
    [ObservableProperty] bool _hasPins;

    /// <summary>Opens the sheet that saves a group's entry to the user's database (the shell's).</summary>
    public Action<string> Keep { get; set; } = _ => { };
    /// <summary>Opens the warning in front of the primer jump.</summary>
    public Action UnlockJump { get; set; } = () => { };
    /// <summary>Opens the bore cross-section calculator.</summary>
    public Action OpenBore { get; set; } = () => { };
    /// <summary>Opens the assistant behind a field's ★ (the shell's; see <see cref="Features.Assist.Assistants"/>).</summary>
    public Action<FieldDef> OpenAssist { get; set; } = _ => { };
    /// <summary>The powder's BNP1 burn rate in a few words while BNP1 is on, null otherwise; and its sheet.</summary>
    public Func<LoadSession, string?> BurnRateText { get; set; } = _ => null;
    public Action OpenBurnRate { get; set; } = () => { };
    /// <summary>How a group's entry stands to the user's database (the shell's).</summary>
    public Func<string, LoadSession, EntryState> EntryState { get; set; } = (_, _) => Core.EntryState.None;

    /// <summary>A click on a field's unit switches that field's unit alone (the shell keeps it); null: units are plain text.</summary>
    public Action<FieldDef>? SwitchUnit { get; set; }

    /// <summary>Shows a load (null: none). <paramref name="pins"/> are the variants pinned when the load was last
    /// shown, so a tab comes back as it was left.</summary>
    public void Attach(LoadSession? session, UnitSet units, IEnumerable<PinViewModel>? pins = null)
    {
        if (!ReferenceEquals(_session, session)) { _zones = null; _zoneRun++; ZonesStale = false; }   // another load: its own sweep, or none yet
        StopSense();   // A sweep still running for the load shown before never lands on this one
        _session = session;
        _units = units;
        _sim = null;
        Groups.Clear();
        MoreGroups.Clear();
        Pins.Clear();
        if (session != null && pins != null) foreach (var p in pins) Pins.Add(p);
        HasPins = Pins.Count > 0;
        HasLoad = session != null;
        if (session == null) { ShowVerifyNote(); return; }
        EditWatch.For(session);   // From now on the load's last edit is kept for "Why it changed"
        foreach (var g in Fields.Groups)
            Groups.Add(new()
            {
                Title = g.Title, Icon = g.Icon, Table = g.Table, Pick = t => Pick(t), Keep = t => Keep(t),
                Fields = g.Fields.Select(f => new FieldViewModel(f, session, units)
                {
                    Refused = t => Refused(t), Scrubbing = on => Scrubbing = on, BlankWhenZero = f.Quantity != Quantity.Temperature,
                    SwitchUnitTo = SwitchUnit,
                    Assist = Features.Assist.Assistants.TitleKey(f) != null ? () => OpenAssist(f) : null,
                    AssistTip = Features.Assist.Assistants.Tip(f),
                }).ToList(),
                ExtraLabel = g.Table == "propellant" ? Loc.T("Canvas.Bnp1BurnRate") : "", Extra = () => OpenBurnRate(),
                Placeholder = g.Table switch { "caliber" => Loc.T("Canvas.ChooseACartridge"), "projectile" => Loc.T("Canvas.ChooseABullet"), "propellant" => Loc.T("Canvas.ChooseAPowder"), _ => "" },
            });
        foreach (var g in Fields.More)
            MoreGroups.Add(new()
            {
                Title = g.Title, Icon = g.Icon,
                Fields = g.Fields.Select(f => new FieldViewModel(f, session, units)
                {
                    AskUnlock = () => UnlockJump(),
                    Refused = t => Refused(t),
                    SwitchUnitTo = SwitchUnit,
                    Scrubbing = on => Scrubbing = on,
                    Assist = f == Fields.BoreArea ? () => OpenBore() : Features.Assist.Assistants.TitleKey(f) != null ? () => OpenAssist(f) : null,
                    AssistTip = f == Fields.BoreArea ? Loc.T("Canvas.WorkItOutFromThe") : Features.Assist.Assistants.Tip(f),
                    AssistIcon = f == Fields.BoreArea ? "ruler" : "star",
                }).ToList(),
                Texts = g.Texts.Select(t => new TextFieldViewModel(t, session)).ToList(),
            });
        RefreshInputs();
        ResetSliderRange();
    }

    /// <summary>The language changed: the groups, their rows and the result are made again in it.</summary>
    public void Relocalize()
    {
        var sim = _sim;
        Attach(_session, _units, Pins.ToList());
        if (sim != null) Show(sim);
        RefreshZones();
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
    }

    public void SetUnits(UnitSet units)
    {
        _units = units;
        foreach (var g in Groups) foreach (var f in g.Fields) f.SetUnits(units);
        foreach (var g in MoreGroups) foreach (var f in g.Fields) f.SetUnits(units);
        ResetSliderRange();
        if (_sim != null) Show(_sim);
        RefreshZones();
    }

    /// <summary>An input changed: re-read the rows and names.</summary>
    public void RefreshInputs()
    {
        if (_session is not { } s) return;
        foreach (var g in Groups)
        {
            foreach (var f in g.Fields) f.Refresh();
            g.Name = g.Table switch
            {
                "caliber" => s.Text("caliber", "CaliberName"),
                "projectile" => Join(s.Text("projectile", "mname"), s.Text("projectile", "pname")),
                "propellant" => Join(s.Text("propellant", "mname"), s.Text("propellant", "pname")),
                _ => s.Text("gun", "GunName"),
            };
        }
        // only the next thing to choose is lit; the ones after it wait
        var next = Groups.FirstOrDefault(g => g.CanPick && !g.HasName);
        foreach (var g in Groups) { g.IsNext = ReferenceEquals(g, next); g.IsLater = g.CanPick && !g.HasName && !g.IsNext; }
        RefreshBurnRate();
        foreach (var g in MoreGroups)
        {
            foreach (var f in g.Fields)
            {
                f.Refresh();
                if (f.Def != Fields.PrimerJump) continue;
                // GMP's lock: closed until its warning was read, and not counted for a case that is not straight-wall
                f.IsLocked = PrimerJump.Locked(s.Doc);
                f.LockNote = PrimerJump.Counts(s.Doc) ? Loc.T("Canvas.ReadItsWarningToUnlock") : Loc.T("Canvas.StraightWallCasesOnlyUnlock");
            }
            foreach (var t in g.Texts) t.Refresh();
        }
        ShowEntryStates();
        ShowCharge();
        ShowVerifyNote();
    }

    /// <summary>Marks the groups whose entry is in the user's own database.</summary>
    public void ShowEntryStates()
    {
        if (_session is not { } s) return;
        foreach (var g in Groups.Where(g => g.CanPick))
        {
            var state = EntryState(g.Table, s);
            g.Badge = state switch { Core.EntryState.Saved => Loc.T("Canvas.Yours"), Core.EntryState.Differs => Loc.T("Canvas.YoursChanged"), _ => "" };
            g.KeepTip = state switch
            {
                Core.EntryState.Saved => Loc.T("Canvas.InYourDatabaseSaveIt"),
                Core.EntryState.Differs => Loc.T("Canvas.TheValuesDifferFromYour"),
                _ => Loc.T("Canvas.SaveToYourDatabase"),
            };
        }
    }

    static string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));

    // ── the result ───────────────────────────────────────────────────────────────────────────────────────────

    public void Show(Simulation sim)
    {
        _sim = sim;
        var r = sim.Result;
        var pu = _units.Result(Quantity.Pressure);
        var vu = _units.Result(Quantity.Velocity);
        var lu = _units.Result(Quantity.Length);
        HasResult = sim.HasNumbers;
        VelocityUnit = Format.Label(vu);
        PressureUnit = Format.Label(pu);
        ModelText = sim.ModelText;
        // "near the limit" is the badge's to say; the line below is for what the badge does not
        ShowNotices(sim.Notices().Where(n => !n.RepeatsBadge).Select(n => new NoticeViewModel(n.Text, n.Serious ? "stop" : "alert", n.Serious ? "danger" : "warn")));

        if (!sim.HasNumbers)
        {
            StopSense();   // N2: the sweep of the result before has nothing to land on now
            VelocityText = PressureText = FillText = BurntText = BarrelTimeText = "–";
            EfficiencyText = OutflowText = SpinText = RecoilText = FactorsText = "–";
            EnergyText = MuzzlePressureText = PercentText = FillNote = BurntNote = SpinNote = RecoilNote = "";
            FillCompressed = false;
            PressureRatio = FillRatio = BurntRatio = 0;
            Level = PressureLevel.Unknown;
            LevelText = Loc.T("Canvas.NoResultYet");
            LevelIcon = "info";
            LevelTone = "muted";
            LimitText = "";
            PressureChart = VelocityChart = BurnChart = TravelChart = ChartModel.Empty;
            _timed = null;
            ShowTimingOf(BarrelTiming.None);
            bool blank = Groups.Where(g => g.CanPick).Any(g => !g.HasName);
            EmptyTitle = blank ? Loc.T("Canvas.BuildYourLoad") : Loc.T("Canvas.ThisLoadCantBeSimulated");
            EmptyText = blank
                ? Loc.T("Canvas.ChooseACartridgeABullet")
                : Notices.FirstOrDefault()?.Text ?? Loc.T("Canvas.CheckTheInputsOnThe");
            // a fresh load has done nothing wrong: what to do next, said plainly, and no red
            if (blank) ShowNotices([new(Loc.T("Canvas.ChooseToStart"), "info", "muted")]);
            UpdatePins();
            return;
        }

        VelocityText = Format.MuzzleVelocity(r.MuzzleVelocity, _units);
        EnergyText = Loc.F("Canvas.AtTheMuzzle", Format.Energy(r.MuzzleEnergy, _units), Format.Label(_units.Result(Quantity.Energy)));
        PressureText = Format.Pressure(r.MaxPressure, _units);
        MuzzlePressureText = Loc.F("Canvas.MuzzlePressureValue", Format.Pressure(r.MuzzlePressure, _units), Format.Label(pu));
        PressureRatio = sim.PressureRatio;
        Level = sim.Level;
        (LevelText, LevelIcon, LevelTone) = Status.Of(sim);
        PercentText = sim.MaxAllowedBar > 0 ? Loc.F("Common.Percent", Format.OfLimit(sim.PressureRatio)) : "";
        LimitText = sim.MaxAllowedBar > 0 ? Loc.F("Canvas.OfTheLimitValue", Format.Pressure(sim.MaxAllowedBar, _units), Format.Label(pu)) : "";
        FillText = Format.Percent(r.LoadRatio, 1);
        FillRatio = Math.Clamp(r.LoadRatio, 0, 1.15);
        // No bands of Ogive's own; GMP's flags, or what the number is. Compressed from GMP's 1.03 (its
        // "compressed charge" note); a charge too small or too high has no numbers in Gordon's model, so no fill note
        FillNote = r.PropellantChargeTooHigh ? Loc.T("Canvas.LoadRatioTooHigh")
            : r.LoadRatio > Simulation.CompressedLoadRatio ? Loc.T("Canvas.LoadRatioCompressed103")
            : r.PropellantChargeTooSmall ? Loc.T("Canvas.LoadRatioTooSmall")
            : Loc.T("Canvas.LoadRatioMeans");
        FillCompressed = r.PropellantChargeTooHigh || r.LoadRatio > Simulation.CompressedLoadRatio;
        BurntText = Format.Percent(r.z, 1);
        BurntRatio = Math.Clamp(r.z, 0, 1);
        BurntNote = r.BurnoutInBarrel ? Loc.T("Canvas.AllBurntInBarrel") : Loc.T("Canvas.StillBurningAtTheMuzzle");
        BarrelTimeText = Format.Milliseconds(r.MuzzleTime);
        var eu = _units.Result(Quantity.Energy);
        EnergyUnit = Format.Label(eu);
        EfficiencyText = Format.Percent(r.Efficiency, 1);
        OutflowText = Format.In(r.OutflowVelocity, vu, 1);
        SpinText = r.MuzzleRPM > 0 ? Format.Number(r.MuzzleRPM / 1000, 1) : "–";
        SpinNote = r.MuzzleRPM > 0 ? "" : Loc.T("Canvas.SpinNeedsTwist");
        RecoilText = r.RecoilEnergy > 0 ? Format.In(r.RecoilEnergy, eu, 2) : "–";
        RecoilNote = r.RecoilEnergy > 0 ? "" : Loc.T("Canvas.RecoilNeedsWeight");
        FactorsText = Format.Number(r.IPSCFaktor, 0) + ", " + Format.Number(r.MIPFaktor, 0);

        var pins = Pins.Select(x => (x.Name, x.Sim, x.ColorIndex)).ToList();
        if (sim.Gordon is { } other) pins.Insert(0, ("Gordon's", other, ChartOverlay.Other));
        PressureChart = new(sim.TimeMs, sim.PressureBar.Select(pu.FromBase).ToArray(), ChartTone.Pressure, "ms", Format.Label(pu))
        {
            Limit = sim.MaxAllowedBar > 0 ? pu.FromBase(sim.MaxAllowedBar) : null, ShotStart = sim.ShotStartBar > 0 ? pu.FromBase(sim.ShotStartBar) : null,
            LimitLabel = Loc.T("Canvas.Limit"), MarkPeak = true, XDecimals = 3,
            Overlays = pins.Select(x => new ChartOverlay(x.Name, x.Sim.TimeMs, x.Sim.PressureBar.Select(pu.FromBase).ToArray(), x.ColorIndex)).ToList(),
        };
        VelocityChart = new(sim.TravelM.Select(lu.FromBase).ToArray(), sim.VelocityMs.Select(vu.FromBase).ToArray(), ChartTone.Velocity,
            Format.Label(lu), Format.Label(vu))
        {
            XDecimals = lu.Symbol == "in" ? 2 : 0, YDecimals = 0,
            Overlays = pins.Select(x => new ChartOverlay(x.Name, x.Sim.TravelM.Select(lu.FromBase).ToArray(), x.Sim.VelocityMs.Select(vu.FromBase).ToArray(), x.ColorIndex)).ToList(),
        };
        var burnMarks = new List<ChartMark>();
        var travelMarks = new List<ChartMark>();
        void Mark(int index, string label, bool alongBarrel = false)
        {
            if (index < 0 || index >= sim.TimeMs.Length) return;
            burnMarks.Add(new(sim.TimeMs[index], label));
            if (alongBarrel) travelMarks.Add(new(lu.FromBase(sim.TravelM[index]), label));
        }
        Mark(r.PointIdxPmax, Loc.T("Canvas.PeakPressure"));
        Mark(r.PointIdxZ1, "z1");
        Mark(r.PointIdxZ2, "z2");
        if (r.BurnoutInBarrel) Mark(r.PointIdxBurnout, Loc.T("Canvas.AllBurnt"), alongBarrel: true);
        BurnChart = new(sim.TimeMs, sim.Burnt.Select(z => z * 100).ToArray(), ChartTone.Burn, "ms", Loc.T("Canvas.Burnt"))
        {
            XDecimals = 3, YDecimals = 1, YMax = 100, Marks = burnMarks,
            Overlays = pins.Select(x => new ChartOverlay(x.Name, x.Sim.TimeMs, x.Sim.Burnt.Select(z => z * 100).ToArray(), x.ColorIndex)).ToList(),
        };
        TravelChart = new(sim.TravelM.Select(lu.FromBase).ToArray(), sim.PressureBar.Select(pu.FromBase).ToArray(), ChartTone.Pressure,
            Format.Label(lu), Format.Label(pu))
        {
            Limit = sim.MaxAllowedBar > 0 ? pu.FromBase(sim.MaxAllowedBar) : null, ShotStart = sim.ShotStartBar > 0 ? pu.FromBase(sim.ShotStartBar) : null,
            LimitLabel = Loc.T("Canvas.Limit"), MarkPeak = true,
            XDecimals = lu.Symbol == "in" ? 2 : 0, Marks = travelMarks,
            Overlays = pins.Select(x => new ChartOverlay(x.Name, x.Sim.TravelM.Select(lu.FromBase).ToArray(), x.Sim.PressureBar.Select(pu.FromBase).ToArray(), x.ColorIndex)).ToList(),
        };
        TravelChartCaption = Loc.F("Canvas.AlongTheBarrel", Format.Label(pu));
        _timed = sim;
        ShowTimingOf(BarrelTiming.Of(sim, HalfNodes));
        RefreshSense();
        PressureChartCaption = Loc.F("Canvas.OverTimeValue", Format.Label(pu));
        VelocityChartCaption = Loc.F("Canvas.AlongTheBarrel", Format.Label(vu));
        UpdatePins();
        ShowCharge();
    }

    // ── sensitivity: temperature and small input errors ─────────────────────────────────────────────────────

    /// <summary>One line of the sensitivity chart, for the quantity picked: what 1 % more and 1 % less of the input
    /// do to it (fractions), the fraction that fills half the bar, and the step-up answer as text.</summary>
    public sealed record SenseLine(string Name, double Up, double Down, double Scale, string Text, string Spoken);

    public ObservableCollection<SenseLine> SenseLines { get; } = [];
    [ObservableProperty] ChartModel _senseChart = ChartModel.Empty;
    [ObservableProperty] string _senseChartCaption = "";
    [ObservableProperty] string _senseVelocityPer = "";
    [ObservableProperty] string _sensePressurePer = "";
    [ObservableProperty] string _senseLimitText = "";
    [ObservableProperty] string _senseLimitTone = "muted";
    [ObservableProperty] bool _hasSense;
    /// <summary>Which result the sensitivity bars (and the pair's table) show.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SenseOfPressure), nameof(SenseOfVelocity), nameof(SenseOfBarrelTime))]
    SenseQuantity _senseOf = SenseQuantity.Pressure;
    public bool SenseOfPressure => SenseOf == SenseQuantity.Pressure;
    public bool SenseOfVelocity => SenseOf == SenseQuantity.Velocity;
    public bool SenseOfBarrelTime => SenseOf == SenseQuantity.BarrelTime;
    [RelayCommand] void SensePressure() => SenseOf = SenseQuantity.Pressure;
    [RelayCommand] void SenseVelocity() => SenseOf = SenseQuantity.Velocity;
    [RelayCommand] void SenseBarrelTime() => SenseOf = SenseQuantity.BarrelTime;
    partial void OnSenseOfChanged(SenseQuantity value) { if (_sense != null) ShowSense(_sense); ShowPair(); }
    /// <summary>The background job behind the sensitivity view (awaited by the tests and the screenshots).</summary>
    public Task Sensing { get; private set; } = Task.CompletedTask;
    Sensitivity? _sense;
    Simulation? _senseFor;
    UnitSet? _senseUnits;
    CancellationTokenSource? _senseCancel;
    long _senseRun;

    /// <summary>The temperatures the sweep runs at, in the field's base unit: 0 to 120 °F or −20 to 50 °C, widened
    /// to hold the load's own.</summary>
    IReadOnlyList<double> SenseTemperatures(double own)
    {
        var unit = Format.UnitOf(Fields.Temperature, _units);
        bool f = unit.FromBase(100) - unit.FromBase(0) > 150;
        double step = f ? 10 : 5, from = f ? 0 : -20, to = f ? 120 : 50, shown = unit.FromBase(own);
        from = Math.Min(from, Math.Floor(shown / step) * step);
        to = Math.Max(to, Math.Ceiling(shown / step) * step);
        var list = new List<double>();
        if (!double.IsFinite(from) || !double.IsFinite(to)) return list;
        // counted, not added up: a huge temperature made t += step stand still
        for (int k = 0; k < 200; k++)
        {
            double t = from + k * step;
            if (t > to + 1e-9) break;
            list.Add(unit.ToBase(t));
        }
        return list;
    }

    /// <summary>Runs the sensitivity job for the result on screen, off the UI thread; only while its view is open,
    /// and the newest request wins.</summary>
    void RefreshSense()
    {
        if (!IsSense && _senseWatchers == 0) return;
        RefreshPair();
        if (_session is not { } s || _sim is not { HasNumbers: true } now)
        {
            _sense = null; _senseFor = null; HasSense = false; SenseLines.Clear(); SenseChart = ChartModel.Empty;
            return;
        }
        if (ReferenceEquals(_senseFor, now) && ReferenceEquals(_senseUnits, _units) && _sense != null) { ShowSense(_sense); return; }
        long run = ++_senseRun;
        _senseCancel?.Cancel();
        var cancel = _senseCancel = new CancellationTokenSource();
        var load = s.Doc.Snapshot();
        var settings = s.Settings;
        var units = _units;
        var temperatures = SenseTemperatures(s.GetBase(Fields.Temperature));
        Sensing = Task.Run(() =>
        {
            Sensitivity? result = null;
            try { result = Sensitivity.Of(load, now, settings, temperatures, cancel.Token); }
            catch (OperationCanceledException) { }
            catch (Exception x) when (x is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive sensitivity failed: {x}"); }
            Post(() =>
            {
                // only the newest request lands, and only on the load and result it was asked for (as the pair's)
                if (run != _senseRun || result == null || cancel.IsCancellationRequested || !ReferenceEquals(s, _session) || !ReferenceEquals(now, _sim)) return;
                _sense = result; _senseFor = now; _senseUnits = units;
                ShowSense(result);
            });
        });
    }

    int _senseWatchers;

    /// <summary>A popped-out window or the wall shows the sensitivity (its sense tiles), so
    /// the sweep runs for the result on screen while it is open, as it does while the canvas shows its own view. The
    /// sweep stops when the last window closes and the canvas is not on it.</summary>
    public IDisposable WatchSense()
    {
        _senseWatchers++;
        RefreshSense();
        bool done = false;
        return new Watch(() =>
        {
            if (done) return;
            done = true;
            if (--_senseWatchers == 0 && !IsSense) StopSense();
        });
    }

    sealed class Watch(Action end) : IDisposable { public void Dispose() => end(); }

    /// <summary>Drops the sweep that is running, if any: its answer is for a load or result no longer shown.</summary>
    void StopSense()
    {
        ++_senseRun;
        _senseCancel?.Cancel();
    }

    internal void ShowSense(Sensitivity e)
    {
        var tu = Format.UnitOf(Fields.Temperature, _units);
        var pu = _units.Result(Quantity.Pressure);
        var vu = _units.Result(Quantity.Velocity);
        string degree = Format.Label(tu);
        HasSense = true;

        var points = e.Temperature.Where(p => p.Valid).ToList();
        SenseChart = points.Count < 2 ? ChartModel.Empty
            : new(points.Select(p => tu.FromBase(p.Value)).ToArray(), points.Select(p => pu.FromBase(p.PressureBar)).ToArray(), ChartTone.Pressure, degree, Format.Label(pu))
            {
                Limit = e.MaxAllowedBar > 0 ? pu.FromBase(e.MaxAllowedBar) : null, LimitLabel = Loc.T("Canvas.Limit"), XDecimals = 0,
                Marks = [new(tu.FromBase(e.LoadTemperature), Loc.T("Chart.ThisLoad"))],
            };
        SenseChartCaption = Loc.F("Sense.PeakPressureIn", Format.Label(pu));
        double perDegree = tu.FromBase(1) - tu.FromBase(0);
        if (e.TemperatureMatters && e.PerDegree is { } slope && perDegree > 0)
        {
            string Per(double value, UnitDef unit, int decimals) =>
                Loc.F("Sense.Per", Format.Signed(value.ToString((decimals == 0 ? "+#,##0;-#,##0;0" : "+0.0;-0.0;0.0"), Loc.Culture)) + " " + Format.Label(unit), degree);
            SenseVelocityPer = Per((vu.FromBase(slope.VelocityMs) - vu.FromBase(0)) / perDegree, vu, 1);
            SensePressurePer = Per((pu.FromBase(slope.PressureBar) - pu.FromBase(0)) / perDegree, pu, 0);
        }
        else SenseVelocityPer = SensePressurePer = "–";
        string At(double t) => Format.Number(tu.FromBase(t), 0);
        (SenseLimitText, SenseLimitTone) =
            !e.TemperatureMatters ? (Loc.T("Sense.NoTemperatureData"), "muted")
            : e.OverThroughout ? (Loc.T("Sense.OverThroughout"), "danger")
            : e.LimitTemperature is { } wall ? (Loc.F("Sense.ReachesTheLimitNear", At(wall), degree), "warn")
            // the same rule as the load's own status: from 90 % of the limit on it is "near", never a calm "under"
            : e.Highest is { Sim.Level: PressureLevel.Over } ? (Loc.T("Sim.PeakPressureIsAtOr"), "danger")
            : e.Highest is { Sim.Level: PressureLevel.Near } hot ? (Loc.F("Sense.NearTheLimitAt", At(hot.Value), degree), "warn")
            : points.Count > 1 && e.MaxAllowedBar > 0 ? (Loc.F("Sense.UnderTheLimitFromTo", At(points[0].Value), At(points[^1].Value), degree), "muted")
            : ("", "muted");

        SenseLines.Clear();
        double Size(SenseRow r) => SenseOf switch { SenseQuantity.Velocity => r.Velocity, SenseQuantity.BarrelTime => r.BarrelTime, _ => r.Pressure };
        var rows = e.Rows.OrderByDescending(Size).Take(8).ToList();
        double scale = rows.Count == 0 ? 1 : Math.Max(1e-4, rows.Max(Size));
        string Percent(double fraction) => Loc.F("Common.Percent", Format.Signed((fraction * 100).ToString("+0.0;-0.0;0.0", Loc.Culture)));
        foreach (var r in rows)
        {
            var (up, down) = SenseOf switch
            {
                SenseQuantity.Velocity => (r.VelocityUp, r.VelocityDown),
                SenseQuantity.BarrelTime => (r.BarrelTimeUp, r.BarrelTimeDown),
                _ => (r.PressureUp, r.PressureDown),
            };
            SenseLines.Add(new(r.Field.FullLabel, up, down, scale, Percent(up), Loc.F("Sense.Spoken", r.Field.FullLabel, Percent(up), Percent(down))));
        }
    }

    /// <summary>Half nodes are listed with the full ones (GMP's default for its barrel-time window). Remembered by
    /// the shell (<see cref="HalfNodesChanged"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullNodesOnly))]
    bool _halfNodes = true;
    public bool FullNodesOnly => !HalfNodes;
    public Action<bool> HalfNodesChanged { get; set; } = _ => { };
    Simulation? _timed;
    [RelayCommand] void UseHalfNodes() => HalfNodes = true;
    [RelayCommand] void UseFullNodes() => HalfNodes = false;

    partial void OnHalfNodesChanged(bool value)
    {
        ShowTimingOf(_timed is { HasNumbers: true } sim ? BarrelTiming.Of(sim, value) : BarrelTiming.None);
        HalfNodesChanged(value);
    }

    /// <summary>What a field says when typed text is not a number it can take (the shell shows it).</summary>
    public Action<string> Refused { get; set; } = _ => { };

    /// <summary>The timing view: the barrel's nodes against this load's barrel time, all from GMP's own node code.</summary>
    void ShowTimingOf(BarrelTiming t)
    {
        TimingRows.Clear();
        HasTiming = t.Nodes.Count > 0;
        if (!HasTiming)
        {
            Strip = StripModel.Empty;
            TimingHeadline = Loc.T("Canvas.NoBarrelTimeNodesFor");
            TimingDetail = TimingNote = "";
            return;
        }
        static NodeTone Tone(ObtTool.NodeLevel l) => l switch { ObtTool.NodeLevel.Unreliable => NodeTone.Unreliable, ObtTool.NodeLevel.Doubtful => NodeTone.Doubtful, _ => NodeTone.Normal };
        Strip = new(t.LeadMs, t.Nodes.Select(n => new StripNode(n.Name, n.TimeMs, n.Nearest, Tone(n.Level))).ToList());
        bool past = false;
        foreach (var n in t.Nodes)
        {
            // more powder is only ever named for a node that stays clear of the limit
            var reach = _timed is { } sim ? BarrelTiming.Reach(n, sim, ZonesStale ? null : _zones) : NodeReach.Open;
            past |= reach == NodeReach.PastLimit;
            var (hint, tone, icon) = n.Level switch
            {
                ObtTool.NodeLevel.Unreliable => (Loc.T("Canvas.Unreliable"), "danger", ""),
                ObtTool.NodeLevel.Doubtful => (Loc.T("Canvas.Doubtful"), "warn", ""),
                _ => n.Toward switch
                {
                    ObtTool.Powder.Less => (Loc.T("Canvas.LessPowder"), "muted", ""),
                    ObtTool.Powder.Same => (Loc.T("Canvas.Nearest"), "accent", ""),
                    _ => reach switch
                    {
                        NodeReach.PastLimit => (Loc.T("Canvas.PastTheLimit"), "faint", "lock"),
                        NodeReach.NearLimit => (Loc.T("Canvas.NearTheLimit"), "warn", "alert"),
                        NodeReach.Unknown => ("–", "faint", ""),
                        _ => (Loc.T("Canvas.MorePowder"), "muted", ""),
                    },
                },
            };
            TimingRows.Add(new(n.Name, Format.Milliseconds(n.TimeMs), Format.Signed(n.Deviation), hint, tone, n.Nearest)
            {
                Icon = icon,
                Tip = n.Level != ObtTool.NodeLevel.Normal ? Loc.T("Canvas.HighNodesTip")
                    : reach == NodeReach.PastLimit ? Loc.T("Canvas.PastTheLimitTip") : reach == NodeReach.NearLimit && n.Toward == ObtTool.Powder.More ? Loc.T("Canvas.NearTheLimitTip") : null,
            });
        }
        ReachNote = past ? Loc.T("Canvas.PastTheLimitNote") : "";
        if (t.Nearest is { } near)
        {
            double off = near.Node.Deviation * 100;
            TimingHeadline = Loc.F("Canvas.NodeName", near.Name);
            TimingDetail = Loc.F("Canvas.NodeTiming", Format.Milliseconds(t.LeadMs), Format.Milliseconds(near.TimeMs))
                + (Math.Abs(off) < 0.005 ? Loc.T("Canvas.OnTheNode") : Loc.F(off > 0 ? "Canvas.BeforeTheNode" : "Canvas.AfterTheNode", Math.Abs(off).ToString("0.00", Loc.Culture)));
        }
        else
        {
            TimingHeadline = Loc.T("Canvas.NoNodeCloseBy");
            TimingDetail = Loc.F("Canvas.BarrelTimeSpan", Format.Milliseconds(t.LeadMs));
        }
        TimingNote = t.ShotStartTooHigh
            ? Loc.T("Canvas.TheShotStartsAbove10")
            : Loc.T("Canvas.ChristopherLongsOptimalBarrelTimes");
    }

    /// <summary>The powder group's burn-rate row: shown while BNP1 is on, re-read after every result (a seed
    /// follows the load).</summary>
    public void RefreshBurnRate()
    {
        if (Groups.FirstOrDefault(g => g.Table == "propellant") is not { } g) return;
        var text = _session is { } s ? BurnRateText(s) : null;
        g.ExtraValue = text ?? "";
        g.HasExtra = text != null;
    }

    // ── the other model, while BNP1 runs with "compare" on ───────────────────────────────────────────────────

    [ObservableProperty] bool _hasGordon;
    [ObservableProperty] string _gordonVelocity = "";
    [ObservableProperty] string _gordonPressure = "";
    [ObservableProperty] string _gordonBurnt = "";
    [ObservableProperty] string _gordonDeltaVelocity = "";
    [ObservableProperty] string _gordonDeltaPressure = "";

    // ── compare ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Pins the load as it is now (up to three); the canvas keeps comparing against it.</summary>
    public bool PinCurrent()
    {
        if (_sim is not { HasNumbers: true } sim || _session is not { } s || Pins.Count >= 3) return false;
        int index = Enumerable.Range(0, 3).First(i => Pins.All(p => p.ColorIndex != i));
        string name = ((char)('A' + index)).ToString();
        string summary = $"{Format.Charge(sim.ChargeKg, _units)} {Format.Label(Format.ChargeUnit(_units))} {Join(s.Text("propellant", "pname"))}".Trim();
        Pins.Add(new(name, index, sim, summary, p => { Pins.Remove(p); HasPins = Pins.Count > 0; if (_sim != null) Show(_sim); })
        {
            Load = s.Doc.Snapshot(), Settings = s.Settings, AskExplain = ToggleExplain,
        });
        HasPins = true;
        Show(sim);
        return true;
    }

    // ── what changed ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The pin whose differences from the load now are listed; null when the card is closed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasExplain))] PinViewModel? _explained;
    public bool HasExplain => Explained != null;
    public ObservableCollection<ExplainRow> ExplainRows { get; } = [];
    [ObservableProperty] string _explainTitle = "";
    [ObservableProperty] string _explainUnits = "";
    [ObservableProperty] bool _explainEmpty;
    long _explainRun;
    /// <summary>The run of single changes that is going (tests wait on it).</summary>
    public Task Explaining { get; private set; } = Task.CompletedTask;
    public Action<Action> Post { get; set; } = UiJobs.Post;
    public const int ExplainLines = 8;

    [RelayCommand] void CloseExplain() => Explained = null;

    /// <summary>Opens the card for a pin, or closes it when it is that pin's already.</summary>
    public void ToggleExplain(PinViewModel pin)
    {
        if (ReferenceEquals(Explained, pin)) { Explained = null; return; }
        Explained = pin;
        ExplainRows.Clear();
        RefreshExplain(atOnce: true);
    }

    /// <summary>How long a re-run waits after the load last changed, so a value that is being dragged does not
    /// start a run of the engine per input for every step on the way (tests set it to nothing).</summary>
    public TimeSpan ExplainDelay { get; set; } = TimeSpan.FromMilliseconds(200);
    CancellationTokenSource? _explainCancel;
    /// <summary>The pin was made with another model or other options than the load runs with now: the lines only
    /// cover the inputs, and the card says so.</summary>
    [ObservableProperty] bool _explainModelChanged;

    partial void OnExplainedChanged(PinViewModel? value) { if (value == null) StopExplain(); }

    void StopExplain()
    {
        _explainRun++;
        _explainCancel?.Cancel();
        _explainCancel = null;
    }

    static bool SameModel(Grt.Engine.Settings a, Grt.Engine.Settings b) =>
        a.Model == b.Model && (a.Model != Grt.Engine.InteriorModel.Bnp1 || a.Bnp1HeatLoss == b.Bnp1HeatLoss && a.Bnp1Covolume == b.Bnp1Covolume);

    /// <summary>Runs each changed input alone on the pinned load, off the UI thread. The newest request wins: the
    /// one before it is cancelled (it stops between two runs of the engine), and so is the one going when the card
    /// closes. A request that follows a change of the load waits <see cref="ExplainDelay"/> first.</summary>
    void RefreshExplain(bool atOnce = false)
    {
        StopExplain();
        long run = _explainRun;
        if (Explained is not { Load: { } then, Settings: { } settings } pin || _session is not { } s || _sim is not { HasNumbers: true } now)
        {
            if (Explained != null && _sim is not { HasNumbers: true }) Explained = null;
            return;
        }
        var nowLoad = s.Doc.Snapshot();
        ExplainTitle = Loc.F("Explain.Title", pin.Name);
        ExplainModelChanged = !SameModel(settings, s.Settings);
        var token = (_explainCancel = new CancellationTokenSource()).Token;   // not disposed: a later request cancels it after its run ended
        var delay = atOnce ? TimeSpan.Zero : ExplainDelay;
        Explaining = Task.Run(async () =>
        {
            Explanation? e = null;
            try
            {
                if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
                e = Explain.Of(then, pin.Sim, nowLoad, now, settings, token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception x) when (x is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive explain failed: {x}"); }
            Post(() => { if (run == _explainRun && e != null && ReferenceEquals(Explained, pin)) ShowExplain(e); });
        });
    }

    void ShowExplain(Explanation e)
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        double V(double ms) => vu.FromBase(ms) - vu.FromBase(0);
        double P(double bar) => pu.FromBase(bar) - pu.FromBase(0);
        ExplainUnits = $"{Format.Label(vu)} · {Format.Label(pu)}";
        ExplainRows.Clear();
        ExplainEmpty = e.Shares.Count == 0;
        if (ExplainEmpty || Explained is not { } pin || _sim is not { } now) return;

        // the lines, in display units: the biggest shares, the others as one, and what they do not add up to
        var lines = e.Shares.Take(ExplainLines)
            .Select(x => (Name: x.Field.FullLabel, Change: Change(x), V: V(x.VelocityMs), P: P(x.PressureBar), IsRest: false)).ToList();
        var more = e.Shares.Skip(ExplainLines).ToList();
        if (more.Count > 0) lines.Add((Loc.F("Explain.MoreInputs", more.Count), "", V(more.Sum(x => x.VelocityMs)), P(more.Sum(x => x.PressureBar)), false));
        if (Math.Abs(V(e.RestVelocityMs)) >= 0.5 || Math.Abs(P(e.RestPressureBar)) >= 0.5)
            lines.Add((Loc.T(e.Shares.Count > 1 ? "Explain.Together" : "Explain.Rest"), "", V(e.RestVelocityMs), P(e.RestPressureBar), true));
        // whole numbers that add up to the chip's own (the difference of the two numbers as they are shown)
        var r = pin.Sim.Result;
        var v = Allot(lines.Select(l => l.V).ToList(), Whole(vu.FromBase(now.Result.MuzzleVelocity)) - Whole(vu.FromBase(r.MuzzleVelocity)));
        var p = Allot(lines.Select(l => l.P).ToList(), Whole(pu.FromBase(now.Result.MaxPressure)) - Whole(pu.FromBase(r.MaxPressure)));
        for (int i = 0; i < lines.Count; i++)
            ExplainRows.Add(new(lines[i].Name, lines[i].Change, Delta(v[i]), Delta(p[i])) { Rest = lines[i].IsRest });
    }

    string Change(ChangeShare share)
    {
        var (from, unit) = FieldViewModel.Shown(share.Field, share.From, _units);
        var (to, _) = FieldViewModel.Shown(share.Field, share.To, _units);
        return $"{from} → {to} {unit}".TrimEnd();
    }

    static double Whole(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>The values as whole numbers that add up to a whole total: each is rounded, and where the sum is
    /// then off, the ones that were rounded the furthest give way first.</summary>
    public static IReadOnlyList<double> Allot(IReadOnlyList<double> values, double total)
    {
        var whole = values.Select(Whole).ToArray();
        if (whole.Length == 0) return whole;
        int off = (int)Math.Round(total - whole.Sum());
        // more off than there are values (it takes a total that is not the values' own): everyone takes an equal part first
        int each = off / whole.Length;
        for (int i = 0; each != 0 && i < whole.Length; i++) whole[i] += each;
        off -= each * whole.Length;
        int sign = Math.Sign(off);
        foreach (int i in Enumerable.Range(0, whole.Length).OrderByDescending(i => sign * (values[i] - whole[i])).Take(Math.Abs(off)))
            whole[i] += sign;
        return whole;
    }

    /// <summary>A share as it is shown: "+61", "−3", "0" (whole display units).</summary>
    public static string Delta(double v)
    {
        v = Math.Round(v, MidpointRounding.AwayFromZero);
        return v == 0 ? "0" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("N0", Loc.Culture);
    }

    void UpdatePins()
    {
        var vu = _units.Result(Quantity.Velocity);
        var pu = _units.Result(Quantity.Pressure);
        foreach (var pin in Pins)
        {
            var r = pin.Sim.Result;
            pin.VelocityText = $"{Format.MuzzleVelocity(r.MuzzleVelocity, _units)} {Format.Label(vu)}";
            pin.PressureText = $"{Format.Pressure(r.MaxPressure, _units)} {Format.Label(pu)}";
            if (_sim is { HasNumbers: true } now)
            {
                pin.DeltaVelocity = Signed(vu.FromBase(now.Result.MuzzleVelocity), vu.FromBase(r.MuzzleVelocity), Format.Label(vu));
                pin.DeltaPressure = Signed(pu.FromBase(now.Result.MaxPressure), pu.FromBase(r.MaxPressure), Format.Label(pu));
            }
            else pin.DeltaVelocity = pin.DeltaPressure = "";
            bool otherModel = pin.Settings is { } made && _session is { } open && made.Model != open.Settings.Model;
            (pin.ModelTag, pin.ModelTagTip) = !otherModel ? ("", "")
                : pin.Settings!.Model == Grt.Engine.InteriorModel.Bnp1
                    ? (Loc.T("Canvas.PinTagBnp1"), Loc.T("Canvas.PinMadeWithBnp1"))
                    : (Loc.T("Canvas.PinTagGordons"), Loc.T("Canvas.PinMadeWithGordons"));
        }
        if (_sim is { HasNumbers: true, Gordon: { } other } bnp1)
        {
            var g = other.Result;
            HasGordon = true;
            GordonVelocity = $"{Format.MuzzleVelocity(g.MuzzleVelocity, _units)} {Format.Label(vu)}";
            GordonPressure = $"{Format.Pressure(g.MaxPressure, _units)} {Format.Label(pu)}";
            GordonBurnt = Loc.F("Canvas.PercentBurnt", Format.Percent(g.z, 1));
            GordonDeltaVelocity = Signed(vu.FromBase(bnp1.Result.MuzzleVelocity), vu.FromBase(g.MuzzleVelocity), Format.Label(vu));
            GordonDeltaPressure = Signed(pu.FromBase(bnp1.Result.MaxPressure), pu.FromBase(g.MaxPressure), Format.Label(pu));
        }
        else HasGordon = false;
        RefreshBurnRate();
        if (Explained != null && !Pins.Contains(Explained)) Explained = null;
        if (Explained != null) RefreshExplain();
    }

    /// <summary>How the live load differs from a pin: "+38 ft/s". The difference of the two numbers as they are
    /// shown (whole units), so it always agrees with what is on screen.</summary>
    public static string Signed(double now, double then, string unit)
    {
        double v = Math.Round(now, MidpointRounding.AwayFromZero) - Math.Round(then, MidpointRounding.AwayFromZero);
        return v == 0 ? "±0 " + unit : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("N0", Loc.Culture) + " " + unit;
    }

    // ── the charge slider ────────────────────────────────────────────────────────────────────────────────────

    UnitDef ChargeUnitDef => Format.ChargeUnit(_units);

    void ShowCharge()
    {
        if (_session is not { } s) return;
        double kg = s.GetBase(Fields.Charge), shown = ChargeUnitDef.FromBase(kg);
        ChargeText = kg > 0 ? Format.Charge(kg, _units) : "–";
        HasCharge = kg > 0;
        ChargeUnit = Format.Label(ChargeUnitDef);
        if (shown > 0 && (shown < SliderMin || shown > SliderMax)) ResetSliderRange();
        SliderValue = shown;
        // where the load stands, never how far there is still to go
        HeadroomText = _sim is { HasNumbers: true, MaxAllowedBar: > 0 } sim ? Loc.F("Canvas.PercentOfLimit", Format.OfLimit(sim.PressureRatio)) : "";
    }

    /// <summary>The slider's range: a window around the charge, on round numbers of the display unit.</summary>
    void ResetSliderRange()
    {
        if (_session is not { } s) return;
        double shown = ChargeUnitDef.FromBase(s.GetBase(Fields.Charge));
        if (!(shown > 0)) { SliderMin = 0; SliderMax = ChargeUnitDef.Symbol == "grain" ? 60 : 4; SliderTick = ChargeUnitDef.Symbol == "grain" ? 5 : 0.5; return; }
        double tick = Draw.NiceStep(shown * 0.36, 9);
        SliderTick = tick;
        SliderMin = Math.Floor(shown * 0.80 / tick) * tick;
        SliderMax = Math.Ceiling(shown * 1.14 / tick) * tick;
        RefreshZones();
    }

    /// <summary>Finds, off the UI thread, where along the slider the load comes near the limit and where it crosses
    /// it: GMP's ladder step at a row of charges. Run again whenever another input changes.</summary>
    public void RefreshZonesSoon()
    {
        MarkZonesStale();
        _zoneTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(140), DispatcherPriority.Background, (_, _) => { _zoneTimer!.Stop(); RefreshZones(); });
        _zoneTimer.Stop();
        _zoneTimer.Start();
    }

    DispatcherTimer? _zoneTimer;
    /// <summary>The zone refresh running, cancelled by the next one.</summary>
    CancellationTokenSource? _zoneCancel;

    /// <summary>The shell is going: a waiting zone refresh is dropped, so the dispatcher's timer list lets go of
    /// this canvas.</summary>
    public void StopTimers()
    {
        _zoneTimer?.Stop();
        _zoneCancel?.Cancel();   // And the zone steps still to run
    }

    /// <summary>The zone refresh running in the background, if any.</summary>
    Task? _zoning;

    /// <summary>Tests: a waiting or running zone refresh is dropped and waited out, so its result never replaces a sweep
    /// the test shows itself and its runs are not going on beside the test's own.</summary>
    internal void DropZoneSweep()
    {
        ++_zoneRun;
        _zoneTimer?.Stop();
        _zoneCancel?.Cancel();
        try { _zoning?.Wait(); } catch (AggregateException) { }
    }

    public void RefreshZones()
    {
        if (_session is not { } s || !(SliderMax > SliderMin)) return;
        var unit = ChargeUnitDef;
        double from = unit.ToBase(SliderMin), to = unit.ToBase(SliderMax);
        var snapshot = s.Doc.Snapshot();
        var settings = s.Settings;
        long run = ++_zoneRun;
        MarkZonesStale();
        if (from <= 0) from = to / 50;
        // A newer refresh (the load changed) stops this one's steps still to run; its result was dropped anyway
        _zoneCancel?.Cancel();
        var cancel = _zoneCancel = new CancellationTokenSource();
        var token = cancel.Token;
        _zoning = Task.Run(() =>
        {
            LadderSweep? sweep = null, beyond = null;
            try
            {
                sweep = LadderSweep.Run(snapshot, settings, from, to, 24, token);
                // the node list looks further than the slider does: on to where the limit is, if it is there
                beyond = LadderSweep.Run(snapshot, settings, to, to * 1.5, 16, token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is not OutOfMemoryException) { System.Diagnostics.Trace.TraceError($"Ogive zones failed: {e}"); }
            UiJobs.Post(() =>
            {
                if (run != _zoneRun) return;
                ShowZones(sweep, beyond);
            });
        });
    }

    /// <summary>Takes the charge sweep: the slider's zones from the part it covers, and the node list's "can this be
    /// reached under the limit" from all of it. Between a change of the load and this call the sweep before it is
    /// stale (<see cref="ZonesStale"/>) and not read.</summary>
    public void ShowZones(LadderSweep? sweep, LadderSweep? beyond = null)
    {
        _zones = sweep == null ? null : beyond == null ? sweep : sweep with { Points = [.. sweep.Points, .. beyond.Points.Skip(1)] };
        ZonesStale = false;
        if (sweep != null)
        {
            var unit = ChargeUnitDef;
            SliderLimitAt = sweep.CrossingKg(1.0) is { } l ? unit.FromBase(l) : sweep.StartsAbove(1.0) ? SliderMin : double.NaN;
            SliderNearAt = sweep.CrossingKg(0.9) is { } n ? unit.FromBase(n) : sweep.StartsAbove(0.9) ? SliderMin : double.NaN;
            SliderBandAt = BandCharges(sweep).Select(c => double.IsNaN(c) ? c : unit.FromBase(c)).ToArray();
        }
        ShowCharge();
        if (_timed is { HasNumbers: true } timed) ShowTimingOf(BarrelTiming.Of(timed, HalfNodes));
    }

    /// <summary>The charges (kg) of a sweep where peak pressure reaches the start of the pressure colours and Pmax −25,
    /// −15, −10 and −5 %; the lowest charge when even it is over, NaN when the sweep never gets there. The start is ten
    /// times the shot-start pressure, at most Pmax −30 %, as the charts draw it.</summary>
    internal static double[] BandCharges(LadderSweep sweep)
    {
        if (!(sweep.MaxAllowedBar > 0) || sweep.Points.FirstOrDefault(x => x.Valid) is not { } first) return [];
        var bands = PressureBands.Of(sweep.MaxAllowedBar, first.Sim.ShotStartBar)!;
        double lowest = first.ChargeKg;
        return new[] { bands.Start / bands.Limit, PressureBands.Low, PressureBands.High, PressureBands.OrangeFrom, PressureBands.OrangeTo }
            .Select(f => sweep.CrossingKg(f) is { } c ? c : sweep.StartsAbove(f) ? lowest : double.NaN).ToArray();
    }

    public void SliderDragStarted() { _sliderGroup = _session?.UndoStep(); Scrubbing = true; }
    public void SliderDragEnded() { _sliderGroup?.Dispose(); _sliderGroup = null; Scrubbing = false; }

    public void RequestCharge(double shown)
    {
        if (_session is not { } s) return;
        var unit = ChargeUnitDef;
        double grid = unit.Symbol == "grain" ? 0.1 : 0.01;
        shown = Math.Round(Math.Clamp(shown, SliderMin, SliderMax) / grid) * grid;
        if (shown <= 0 || Math.Abs(shown - SliderValue) < grid / 2) return;
        s.SetTyped(Fields.Charge, unit.ToBase(Math.Round(shown, 4)));   // Set by hand, the charge is the user's own ("User entered")
    }
}
