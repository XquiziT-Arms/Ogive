using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Assist;

/// <summary>A brass lot to keep the weights in.</summary>
public sealed record PcdLotChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A set of weights kept in the lot, to put back in the boxes.</summary>
public sealed record PcdSetChoice(string Id, string Title)
{
    public override string ToString() => Title;
}

/// <summary>The assistant's weights kept per brass lot (the lots), in brass-cases.json
/// (<see cref="BrassCases"/>). Keep stores the weights in the boxes as they read; Fill puts a kept set back in the boxes.
/// Neither touches the sums: Pcd and the case volume are always worked out from the boxes, by <see cref="BulkDensity"/>,
/// exactly as GMP's assistant does. Each row gets the case's number in the lot (the next free numbers, or the set's own
/// when filled from one); keeping again after a fill replaces that set rather than adding a copy. Only a
/// Fill ties the boxes to a set. After a Keep the rows take the lot's next free numbers, so a second Keep makes a new set
/// and never writes over an earlier set's cases; the same boxes kept twice are not kept again.</summary>
public sealed partial class PcdViewModel
{
    /// <summary>The brass lots (the book; null: none to read).</summary>
    public Func<BrassFile?> BrassData { get; set; } = () => null;
    /// <summary>The kept weights' book, shared with the Cases sheet (null: none).</summary>
    public Func<SideBook<CasesFile>?> CasesBook { get; set; } = () => null;
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }

    public ObservableCollection<PcdLotChoice> Lots { get; } = [];
    public ObservableCollection<PcdSetChoice> Sets { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoLots))] bool _hasLots;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanKeep), nameof(CanFill))] PcdLotChoice? _lot;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanFill))] PcdSetChoice? _fillSet;
    [ObservableProperty] bool _hasSets;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanKeep))] bool _casesReadOnly;
    /// <summary>What the lot row last did, said on the sheet too ("Kept 7 cases in …").</summary>
    [ObservableProperty] string _lotNote = "";

    public bool NoLots => !HasLots;
    public bool CanKeep => Lot != null && !CasesReadOnly;
    public bool CanFill => Lot != null && FillSet != null;
    /// <summary>Fill wrote over boxes that held weights; Put back brings them back.</summary>
    public bool CanPutBack => _beforeFill != null;

    /// <summary>One row's boxes and case number, as they were.</summary>
    sealed record RowText(string Empty, string Powder, string Water, int LotNumber);

    /// <summary>What the boxes held before the first Fill over typed weights, with the set they were tied to (null: Fill
    /// wrote over nothing, or it was put back, kept or let go with the lot).</summary>
    (List<RowText> Rows, string SetId)? _beforeFill;
    /// <summary>What the last Fill wrote: a second Fill over it keeps the first one's Put back.</summary>
    List<RowText>? _filled;

    List<RowText> BoxesNow() => Cases.Select(r => new RowText(r.EmptyText, r.PowderFilledText, r.WaterFilledText, r.LotNumber)).ToList();

    void ForgetFill()
    {
        _beforeFill = null;
        _filled = null;
        _kept = null;
        OnPropertyChanged(nameof(CanPutBack));
    }

    /// <summary>The boxes as the last Keep kept them: the same boxes are not kept again as a new set.</summary>
    List<(string, string, string)>? _kept;

    List<(string, string, string)> TextsNow() => Cases.Select(r => (r.EmptyText.Trim(), r.PowderFilledText.Trim(), r.WaterFilledText.Trim())).ToList();

    /// <summary>The set the boxes were filled from (in the chosen lot), or the set kept last; "" for none.</summary>
    string _setId = "";

    /// <summary>Called as the assistant opens: the lots, the open load's lot chosen.</summary>
    void OpenLots(LoadSession session)
    {
        _setId = "";
        ForgetFill();
        LotNote = "";
        Lots.Clear();
        var brass = BrassData();
        var book = CasesBook();
        CasesReadOnly = book?.ReadOnly ?? true;
        if (brass != null)
            foreach (var l in brass.Lots)
                Lots.Add(new PcdLotChoice(l.Id, LotTitle(l)));
        HasLots = Lots.Count > 0;
        string? used = brass != null && LoadLinks.For(session) is { } link ? BrassLots.UseOf(brass, link)?.Lot : null;
        Lot = null;
        ShowSets();
        Lot = Lots.FirstOrDefault(l => l.Id == used);
    }

    static string LotTitle(BrassLot l)
    {
        string name = l.Name.Trim().Length > 0 ? l.Name.Trim() : Loc.T("Brass.Unnamed");
        return l.Cartridge.Trim().Length > 0 ? $"{name} · {l.Cartridge.Trim()}" : name;
    }

    partial void OnLotChanged(PcdLotChoice? value)
    {
        _setId = "";
        ForgetFill();
        LotNote = "";
        ShowSets();
        if (Cases.Count > 0) Recompute();   // Weights for sorting only apply with a lot
    }

    LotCases? ChosenLot() => Lot != null && CasesBook() is { } b ? BrassCases.Of(b.Data, Lot.Id) : null;

    /// <summary>The chosen lot's sets, newest first, and the rows' case numbers.</summary>
    void ShowSets()
    {
        var lot = ChosenLot();
        Sets.Clear();
        if (lot != null)
            for (int i = lot.Sets.Count - 1; i >= 0; i--)
            {
                var s = lot.Sets[i];
                Sets.Add(new PcdSetChoice(s.Id, Loc.F("Cases.SetTitle", EntryDates.Show(s.Date, Loc.Culture), CaseSort.Ranges(s.Cases.Select(c => c.Number), Loc.Culture))));
            }
        HasSets = Sets.Count > 0;
        FillSet = Sets.FirstOrDefault(s => s.Id == _setId) ?? Sets.FirstOrDefault();
        if (_setId.Length == 0) Number(lot);
    }

    /// <summary>The rows get the next free numbers in the lot (none without a lot: the row's own).</summary>
    void Number(LotCases? lot)
    {
        int next = Lot == null ? 0 : BrassCases.NextNumber(lot);
        for (int i = 0; i < Cases.Count; i++) Cases[i].LotNumber = next == 0 ? 0 : Math.Min(next + i, BrassCases.MaxNumber);
    }

    /// <summary>Keeps the weights in the boxes in the chosen lot (one undo step of the Cases sheet). A box typed in that is
    /// not a weight is not kept and is said; the sums are not touched.</summary>
    [RelayCommand] void Keep() => KeepInLot();

    public bool KeepInLot()
    {
        if (Lot is not { } lot || CasesBook() is not { } book || book.ReadOnly) return false;
        var cases = new List<CaseWeight>();
        foreach (var row in Cases)
        {
            bool e = row.EmptyText.Trim().Length > 0, p = row.PowderFilledText.Trim().Length > 0, w = row.WaterFilledText.Trim().Length > 0;
            if (!e && !p && !w) continue;
            var c = new CaseWeight { Number = row.LotNumber > 0 ? row.LotNumber : row.Number, EmptyKg = Kg(row.EmptyText), PowderKg = Kg(row.PowderFilledText), WaterKg = Kg(row.WaterFilledText) };
            if (e && c.EmptyKg == null || p && c.PowderKg == null || w && c.WaterKg == null)
            {
                Tell(Loc.F("Cases.KeepBadBox", row.NumberText));
                return false;
            }
            cases.Add(c);
        }
        if (cases.Count == 0) { Tell(Loc.T("Cases.KeepNothing")); return false; }
        if (_kept != null && _kept.SequenceEqual(TextsNow())) { Tell(Loc.T("Cases.KeptAlready")); return false; }
        string id = _setId.Length > 0 ? _setId : BrassCases.NewId();
        string lotId = lot.Id;
        // Keeping again over the set the boxes came from corrects the cases in the boxes and keeps
        // the set's other cases, so boxes emptied (or a slip) never cut the stored set down to what is left in them
        var kept = cases.ToList();
        if (_setId.Length > 0 && BrassCases.Of(book.Data, lotId)?.Sets.FirstOrDefault(s => s.Id == _setId) is { } old)
        {
            var numbers = cases.Select(c => c.Number).ToHashSet();
            kept.AddRange(old.Cases.Where(c => !numbers.Contains(c.Number)).Select(c => new CaseWeight { Number = c.Number, EmptyKg = c.EmptyKg, PowderKg = c.PowderKg, WaterKg = c.WaterKg }));
            kept = kept.OrderBy(c => c.Number).Take(BulkDensity.MaxCases).ToList();
        }
        var set = new WeighSet { Id = id, Date = EntryDates.Stored(Today().ToDateTime(TimeOnly.MinValue)), Cases = kept };
        if (!book.Change(f => BrassCases.Keep(f, lotId, set), out var problem))
        {
            if (problem != null) SayProblem?.Invoke(Loc.T("Cases.NotWritten"), problem);
            return false;
        }
        if (book.Notice is { } n) SayProblem?.Invoke(n, null);
        // The set is kept; the rows take the lot's next free numbers, so the next Keep makes a set of its
        // own (only a Fill ties the boxes to a set again)
        _setId = "";
        ForgetFill();
        ShowSets();
        _kept = TextsNow();
        string next = Cases.Count > 0 ? Cases[0].NumberText : "";
        Tell(Loc.F("Cases.Kept", cases.Count, lot.Title, CaseSort.Ranges(cases.Select(c => c.Number), Loc.Culture)) + " " + Loc.F("Cases.KeptNext", next));
        return true;
    }

    /// <summary>Puts the chosen set back in the boxes (the rows after it get the lot's next free numbers).</summary>
    [RelayCommand]
    public void FillFromLot()
    {
        if (FillSet is not { } pick || ChosenLot() is not { } lot || lot.Sets.FirstOrDefault(s => s.Id == pick.Id) is not { } set) return;
        // Boxes that hold weights are kept for Put back (a second Fill over the first one's boxes
        // keeps the first one's, so what was typed is still the one put back)
        var now = BoxesNow();
        bool typed = now.Any(r => (r.Empty + r.Powder + r.Water).Trim().Length > 0);
        if (_beforeFill == null || _filled == null || !_filled.SequenceEqual(now))
            _beforeFill = typed ? (now, _setId) : null;
        var cases = set.Cases.OrderBy(c => c.Number).ToList();
        int next = BrassCases.NextNumber(lot);
        for (int i = 0; i < Cases.Count; i++)
        {
            var row = Cases[i];
            var c = i < cases.Count ? cases[i] : null;
            row.EmptyText = Box(c?.EmptyKg);
            row.PowderFilledText = Box(c?.PowderKg);
            row.WaterFilledText = Box(c?.WaterKg);
            row.LotNumber = c?.Number ?? Math.Min(next + (i - cases.Count), BrassCases.MaxNumber);
        }
        _setId = set.Id;
        _filled = BoxesNow();
        _kept = null;
        OnPropertyChanged(nameof(CanPutBack));
        Tell(Loc.F(_beforeFill != null ? "Cases.FilledPutBack" : "Cases.Filled", pick.Title));
    }

    /// <summary>Puts back what the boxes held before Fill wrote over them, with the case numbers and the set they were
    /// tied to.</summary>
    [RelayCommand]
    public void PutBack()
    {
        if (_beforeFill is not { } before) return;
        for (int i = 0; i < Cases.Count && i < before.Rows.Count; i++)
        {
            var (row, was) = (Cases[i], before.Rows[i]);
            (row.EmptyText, row.PowderFilledText, row.WaterFilledText, row.LotNumber) = (was.Empty, was.Powder, was.Water, was.LotNumber);
        }
        _setId = before.SetId;
        ForgetFill();
        Tell(Loc.T("Cases.PutBackDone"));
    }

    /// <summary>A kept weight in the box: in the charge's unit, enough digits to read back as kept.</summary>
    string Box(double? kg) => kg is { } v ? Show(_mass.FromBase(v), 6) : "";

    void Tell(string text)
    {
        LotNote = text;
        Say?.Invoke(text);
    }
}

public sealed partial class PcdCaseViewModel
{
    /// <summary>The case's number in the chosen lot (0: no lot; the row's own number is shown).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NumberText), nameof(EmptyName), nameof(PowderName), nameof(WaterName))] int _lotNumber;
}
