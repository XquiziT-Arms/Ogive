using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;

namespace Ogive.Features.GroupStats;

/// <summary>One row of the load ranking, as shown.</summary>
public sealed record RankLine(string Position, string Charge, string Shots, string VelocitySd, string Score, string Range,
    string Standing, string Flat, string Spoken)
{
    public string[] Cells => [Position, Charge, Shots, VelocitySd, Score, Range, Standing, Flat];
    public override string ToString() => Spoken;
}

/// <summary>The load ranking on the ladder target view: the ladder's charges ranked by how steady they shot (see
/// <see cref="LoadRanking"/>), at a target distance kept for the load, with weights that can be set by hand. Statistics only:
/// it ranks the loads tested and names no charge to load.</summary>
public sealed partial class GroupStatsViewModel
{
    static readonly UnitDef RankMetre = new(Quantity.Length, "m", 1, 0);
    static readonly UnitDef RankYard = new(Quantity.Length, "yd", Grt.Engine.Units.Yard, 0);

    SideBook<DownrangeFile>? _downrange;
    string _targetStored = "";
    readonly string[] _weightsStored = ["", "", "", ""];

    public ObservableCollection<RankLine> RankLines { get; } = [];

    [ObservableProperty] bool _hasRanking;
    [ObservableProperty] IReadOnlyList<string> _rankHeaders = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _targetText = "";
    [ObservableProperty] bool _targetBad;
    [ObservableProperty] string _targetPlaceholder = "";
    [ObservableProperty] string _targetUnit = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsDistanceScore))] bool _byWeights;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _weightMrText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _weightVerticalText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _weightVelocityText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDraft))] string _weightFlatText = "";
    [ObservableProperty] bool _weightsBad;
    [ObservableProperty] string _rankVerdict = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRankNote))] string _rankNote = "";
    [ObservableProperty] string _rankFlat = "";
    /// <summary>The ranking shown (tests; null: none).</summary>
    public Ranking? RankResult { get; private set; }
    public bool HasRankNote => RankNote.Length > 0;
    public bool ShowsDistanceScore => !ByWeights;

    UnitDef TargetUnitDef => Imperial ? RankYard : RankMetre;

    bool RankDraft => TargetText != _targetStored || WeightTexts().Where((t, i) => t != _weightsStored[i]).Any();

    string[] WeightTexts() => [WeightMrText, WeightVerticalText, WeightVelocityText, WeightFlatText];

    void RelabelRanking()
    {
        RankHeaders =
        [
            Loc.T("GroupStats.RankColPos"), Loc.F("GroupStats.ColCharge", Format.Label(ChargeUnitDef)), Loc.T("GroupStats.ColShots"),
            Loc.F("GroupStats.RankColVelSd", Format.Label(_units.Result(Quantity.Velocity))),
            Loc.T(ByWeights ? "GroupStats.RankColWeighted" : "GroupStats.RankColScore"), Loc.T("GroupStats.RankColRange"),
            Loc.T("GroupStats.RankColStanding"), Loc.T("GroupStats.RankColFlat"),
        ];
        TargetUnit = Format.Label(TargetUnitDef);
    }

    static string WeightText(double w) => Format.Editable(w.ToString("0.##", Loc.Culture));

    /// <summary>The target distance and weight boxes from the record.</summary>
    void FillRanking(LoadGroupStats r, bool force)
    {
        string target = r.RankTargetM is { } t ? Format.Editable(Format.Number(TargetUnitDef.FromBase(t), 0)) : "";
        if (force || TargetText == _targetStored || target != _targetStored) TargetText = target;
        _targetStored = target;
        TargetBad = false;
        ByWeights = r.RankWeights != null;
        var w = r.RankWeights;
        string[] texts = w == null ? ["", "", "", ""] : [WeightText(w.MeanRadius), WeightText(w.Vertical), WeightText(w.VelocitySd), WeightText(w.Flat)];
        var now = WeightTexts();
        var set = new Action<string>[] { v => WeightMrText = v, v => WeightVerticalText = v, v => WeightVelocityText = v, v => WeightFlatText = v };
        for (int i = 0; i < 4; i++)
        {
            if (force || now[i] == _weightsStored[i] || texts[i] != _weightsStored[i]) set[i](texts[i]);
            _weightsStored[i] = texts[i];
        }
        WeightsBad = false;
        RelabelRanking();
    }

    partial void OnTargetTextChanged(string value) => TargetBad = false;
    partial void OnWeightMrTextChanged(string value) => WeightsBad = false;
    partial void OnWeightVerticalTextChanged(string value) => WeightsBad = false;
    partial void OnWeightVelocityTextChanged(string value) => WeightsBad = false;
    partial void OnWeightFlatTextChanged(string value) => WeightsBad = false;

    /// <summary>The typed target distance (m): emptied, null (the default); else within <see cref="LoadRanking.MaxTargetM"/>.</summary>
    internal bool ReadTarget(string text, out double? m)
    {
        m = null;
        if (text.Trim().Length == 0) return true;
        if (!Format.TryParseShown(text, Loc.Culture, out double v)) return false;
        double b = TargetUnitDef.ToBase(v);
        if (!LoadRanking.TargetOk(b)) return false;
        m = b;
        return true;
    }

    /// <summary>The typed weights; null when one does not read, is out of range, or all are 0.</summary>
    internal static RankWeightSet? ReadWeights(string[] texts)
    {
        var v = new double[4];
        for (int i = 0; i < 4; i++)
        {
            string t = texts[i].Trim();
            if (t.Length == 0) v[i] = 0;
            else if (!Format.TryParseShown(t, Loc.Culture, out v[i])) return null;
        }
        var w = new RankWeightSet { MeanRadius = v[0], Vertical = v[1], VelocitySd = v[2], Flat = v[3] };
        return GroupStatsStore.WeightsOk(w) ? w : null;
    }

    /// <summary>Reads the ranking's typed boxes for <see cref="Commit"/>; false when one does not read (it is marked).</summary>
    bool ReadRankBoxes(out Action<LoadGroupStats>? write)
    {
        write = null;
        bool target = TargetText != _targetStored;
        bool weights = ByWeights && WeightTexts().Where((t, i) => t != _weightsStored[i]).Any();
        if (!target && !weights) return true;
        double? m = null;
        if (target && !ReadTarget(TargetText, out m)) { TargetBad = true; return false; }
        RankWeightSet? w = null;
        if (weights && (w = ReadWeights(WeightTexts())) == null) { WeightsBad = true; return false; }
        write = r =>
        {
            if (target) r.RankTargetM = m;
            if (w != null) r.RankWeights = w;
        };
        return true;
    }

    /// <summary>Puts back what the ranking's boxes hold (no load open).</summary>
    void ResetRankBoxes()
    {
        TargetText = _targetStored;
        WeightMrText = _weightsStored[0]; WeightVerticalText = _weightsStored[1];
        WeightVelocityText = _weightsStored[2]; WeightFlatText = _weightsStored[3];
    }

    [RelayCommand]
    void SetWeights()
    {
        if (!Commit()) return;
        Edit(r => r.RankWeights ??= new RankWeightSet { MeanRadius = 1, Vertical = 1, VelocitySd = 1, Flat = 1 });
    }

    [RelayCommand]
    void BackToDistance()
    {
        // the weight boxes are dropped with the weights; a target distance still typed is written first
        WeightMrText = _weightsStored[0]; WeightVerticalText = _weightsStored[1];
        WeightVelocityText = _weightsStored[2]; WeightFlatText = _weightsStored[3];
        if (!Commit()) return;
        Edit(r => r.RankWeights = null);
    }

    /// <summary>The target distance used (m): the one kept, else the Downrange sheet's farthest row for the load.</summary>
    double TargetOf(LoadGroupStats r, LoadDownrange dr) => r.RankTargetM ?? DownrangeStore.ToState(dr, Imperial).RangeMaxM;

    /// <summary>The load's Downrange record, else one from the defaults.</summary>
    LoadDownrange DownrangeOf()
    {
        _downrange ??= Store is { } st ? DownrangeStore.Open(st()) : null;
        var link = Link;
        return (link != null && _downrange != null ? DownrangeStore.LoadOf(_downrange.Data, link) : null)
            ?? DownrangeStore.FromState(DownrangeStore.Defaults(Imperial));
    }

    /// <summary>The shot the velocity figure is worked out for: the Downrange sheet's air, zero and drag for the load (a shape
    /// drag replaced by the load's own BC), the load's bullet weight; null without a BC or a weight.</summary>
    static DownrangeShot? RankShot(LoadSession s, LoadDownrange dr, bool imperial, out string bcNote)
    {
        bcNote = "";
        var snapshot = s.Doc.Snapshot();
        var bcs = LoadBc.Of(snapshot);
        var (kind, bc) = DownrangeViewModel.DragOf(dr, bcs);
        if (kind == DragKind.Shape)
        {
            kind = bcs.Auto;
            bc = bcs.Of(kind);
            bcNote = Loc.F("GroupStats.RankShapeBc", kind.ToString());
        }
        double mass = Core.Downrange.MassKg(snapshot);
        if (!(bc > 0) || !(mass > 0)) return null;
        var state = DownrangeStore.ToState(dr, imperial) with { AeroJump = false };
        return new DownrangeShot(state, kind, bc, 0, mass);
    }

    void ShowRanking()
    {
        RankLines.Clear();
        RankResult = null;
        RankVerdict = RankNote = RankFlat = "";
        HasRanking = false;
        if (!HasLadder || CurrentLoad() is not { } s) return;
        var r = Shown;
        var dr = DownrangeOf();
        double target = TargetOf(r, dr);
        TargetPlaceholder = Format.Editable(Format.Number(TargetUnitDef.FromBase(DownrangeStore.ToState(dr, Imperial).RangeMaxM), 0));

        // the chronograph: the measured sheet Flat spots reads, its velocities per charge and its flat stretches
        var sheet = FlatSpotStats.SheetFor(s);
        var charges = sheet?.Charges.Where(c => c.MassKg > 0).ToList() ?? [];
        FlatRead? flat = sheet != null ? FlatSpotStats.Of(sheet.Charges) : null;
        bool flatKnown = flat is { Verdict: FlatVerdict.Found or FlatVerdict.NoneLess };
        var (pooled, noCharge) = LoadRanking.Pool(Steps());
        var loads = pooled.Select(p => new RankLoad(
            string.Join(", ", p.Groups.Select(g => NameOf(g.Group))), p.ChargeKg, p.Groups,
            charges.Where(c => LoadRanking.SameCharge(c.MassKg, p.ChargeKg)).SelectMany(ShotStats.Velocities).ToList(),
            flatKnown ? flat!.Stretches.Any(w => w.FromKg <= p.ChargeKg * (1 + 1e-3) && p.ChargeKg <= w.ToKg * (1 + 1e-3)) : null)).ToList();

        var shot = RankShot(s, dr, Imperial, out string bcNote);
        RankWeights? weights = r.RankWeights is { } ws ? new RankWeights(ws.MeanRadius, ws.Vertical, ws.VelocitySd, ws.Flat) : null;
        Func<double, double?>? perV = shot == null ? null : v => LoadRanking.DropPerVelocity(shot, target, v);
        var ranking = LoadRanking.Of(loads, target, perV, weights, noCharge);
        if (ranking == null)
        {
            RankNote = Loc.T("GroupStats.RankNeeds");
            return;
        }
        RankResult = ranking;
        HasRanking = true;
        string targetText = Format.In(target, TargetUnitDef, 0) + " " + Format.Label(TargetUnitDef);
        string cu = Format.Label(ChargeUnitDef);
        string Mm(double m) => Len(m * 1000, GroupUnit.Mm, target, false);
        var vu = _units.Result(Quantity.Velocity);
        for (int i = 0; i < ranking.Rows.Count; i++)
        {
            var row = ranking.Rows[i];
            string pos = (i + 1).ToString(Loc.Culture);
            string charge = Format.Charge(row.Load.ChargeKg, _units);
            string shots = Loc.F("GroupStats.ShotsInGroups", row.Shots, row.Groups);
            string sdv = row.VelocitySdMs is { } e ? Format.In(e.Value, vu, 1) + Loc.F("GroupStats.RankOfShots", row.VelocityShots)
                : row.VelocityShots > 0 ? Loc.F("GroupStats.RankOfShots", row.VelocityShots).Trim() : "–";
            string score = ranking.ByWeights ? Format.Number(row.Score.Value, 2) : Mm(row.Score.Value);
            string range = row.Score.Low is { } lo && row.Score.High is { } hi ? Mm(lo) + " – " + Mm(hi) : "–";
            string standing = Loc.T(row.Standing switch
            {
                RankStanding.Steadiest => "GroupStats.RankSteadiest",
                RankStanding.CantTellApart => "GroupStats.RankCantTell",
                RankStanding.LessSteady => "GroupStats.RankLess",
                _ => "GroupStats.RankNoRange",
            });
            string inFlat = row.Load.InFlatStretch is { } f ? Loc.T(f ? "GroupStats.RankYes" : "GroupStats.RankNo") : "–";
            RankLines.Add(new RankLine(pos, charge, shots, sdv, score, range, standing, inFlat,
                Loc.F("GroupStats.RankSpoken", pos, charge, shots, sdv, score, range, standing, inFlat)));
        }

        RankVerdict = ranking.ByWeights ? Loc.T("GroupStats.RankWeightsNote")
            : ranking.Steadiest is { } top ? Loc.F("GroupStats.RankWinner", Format.Charge(top.Load.ChargeKg, _units) + " " + cu, targetText)
            : Loc.T("GroupStats.RankNoWinner");
        var notes = new List<string>();
        if (!ranking.ByWeights) notes.Add(Loc.F(ranking.VelocityUsed ? "GroupStats.RankScoreNote" : "GroupStats.RankScoreNoV", targetText));
        if (ranking.VelocityUsed && !ranking.ByWeights) { notes.Add(Loc.T("GroupStats.RankVelocityFrom")); if (bcNote.Length > 0) notes.Add(bcNote); }
        if (!ranking.VelocityUsed) notes.Add(Loc.T("GroupStats.RankNoVelocity"));
        if (ranking.ByWeights && !ranking.FlatUsed) notes.Add(Loc.T("GroupStats.RankNoFlat"));
        var few = ranking.Rows.Where(x => x.Few).Select(x => Format.Charge(x.Load.ChargeKg, _units)).ToList();
        if (few.Count > 0) notes.Add(Loc.F("GroupStats.RankFew", ShotStats.FewShots, string.Join(", ", few) + " " + cu));
        if (ranking.LeftOut > 0) notes.Add(Loc.F("GroupStats.RankLeftOut", ranking.LeftOut));
        if (ranking.NoCharge > 0) notes.Add(Loc.T("GroupStats.RankNoCharge"));
        RankNote = string.Join(" ", notes);
        RankFlat = flat == null ? "" : flat.Verdict switch
        {
            FlatVerdict.Found => Loc.F("GroupStats.RankFlatFound", string.Join(", ", flat.Stretches.Select(w =>
                Format.Charge(w.FromKg, _units) + " – " + Format.Charge(w.ToKg, _units))) + " " + cu),
            FlatVerdict.NoneLess => Loc.T("GroupStats.RankFlatNone"),
            _ => Loc.T("GroupStats.RankFlatThin"),
        };
    }
}
