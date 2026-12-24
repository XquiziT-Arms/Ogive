using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Batch;

/// <summary>A row of the results table as shown: its cells in the columns' order, already written in the units and the
/// language in use.</summary>
public sealed record BatchLine(IReadOnlyList<string> Cells, bool Quiet, string Spoken);

/// <summary>The Batch sheet. It runs the open load with every row of a variation CSV through GMP's
/// engine (<see cref="BatchTable"/>), shows the results table with the user's formula columns, and exports it as CSV that
/// Excel reads. A recipe (the variations and the formulas, under a name) is kept in batch-recipes.json through the side
/// store; the load is never changed and nothing is written into it. A late result never writes into a closed sheet or a
/// changed load (<see cref="RunGate"/>). Every number is labelled a model estimate.</summary>
public sealed partial class BatchViewModel : ObservableObject
{
    /// <summary>The most rows the sheet shows (the CSV holds them all).</summary>
    public const int MaxShown = 500;

    readonly RunGate _gate = new();
    SideBook<BatchRecipesFile>? _book;
    UnitSet _units = UnitSet.Metric;
    BatchTable? _table;
    BatchVariations _variations = BatchVariations.None;
    IReadOnlyList<BatchFormula> _formulas = [];
    bool _filling;

    /// <summary>Where the side files are; read when the sheet first opens (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();
    /// <summary>The load open now (null: none).</summary>
    public Func<LoadSession?> CurrentLoad { get; set; } = () => null;
    public Action<string>? Say { get; set; }
    public Action<string, Exception?>? SayProblem { get; set; }
    /// <summary>Asks where to save (title, file name, extension); null when cancelled.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>Asks for a CSV to import; null when cancelled.</summary>
    public Func<Task<string?>>? PickOpen { get; set; }
    /// <summary>Asks before a recipe is deleted (title, text, yes, no); true to go on. Unset: the recipe is
    /// not deleted.</summary>
    public Func<string, string, string, string, Task<bool>>? Ask { get; set; }
    /// <summary>How a run's work is started (tests run it in place).</summary>
    public Func<Func<BatchTable>, Task<BatchTable>> RunWork { get; set; } = work => Task.Run(work);
    /// <summary>The barrels of the Rifles sheet, offered to run the load in.</summary>
    public Func<IReadOnlyList<Ogive.Core.Store.BarrelSetup>> Barrels { get; set; } = () => [];
    /// <summary>The CSV being written (the app waits for it before quitting).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _readOnly;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFileNote))] string _fileNote = "";
    [ObservableProperty] string _loadTitle = "";
    /// <summary>The barrel to run in: the load's own first, then each barrel of the Rifles sheet.</summary>
    public ObservableCollection<Ogive.Core.Store.BarrelSetup> BarrelChoices { get; } = [];
    [ObservableProperty] Ogive.Core.Store.BarrelSetup? _barrelChoice;
    [ObservableProperty] bool _hasBarrelChoices;

    // recipes
    public ObservableCollection<string> RecipeNames { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRecipe))] string? _recipePick;
    [ObservableProperty] string _recipeName = "";

    // what to run
    [ObservableProperty] string _variationsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVariationsNote))] string _variationsNote = "";
    [ObservableProperty] bool _variationsBad;
    [ObservableProperty] string _formulasText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFormulasNote))] string _formulasNote = "";
    [ObservableProperty] bool _formulasBad;

    // the run
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRun))] bool _running;
    [ObservableProperty] double _progress;
    [ObservableProperty] string _progressText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRunNote))] string _runNote = "";

    // the table
    public ObservableCollection<string> Headings { get; } = [];
    public ObservableCollection<BatchLine> Lines { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTable), nameof(CanExport), nameof(HasStaleNote))] bool _shown;
    /// <summary>The boxes or the barrel changed after the table was worked out: it is from the last run, not
    /// from what is typed now. Export waits for a new run.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanExport), nameof(HasStaleNote))] bool _stale;
    [ObservableProperty] string _countsText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMoreNote))] string _moreNote = "";

    public bool HasFileNote => FileNote.Length > 0;
    public bool HasRecipe => RecipePick != null;
    public bool HasVariationsNote => VariationsNote.Length > 0;
    public bool HasFormulasNote => FormulasNote.Length > 0;
    public bool HasRunNote => RunNote.Length > 0;
    public bool HasTable => Shown;
    public bool CanExport => Shown && !Stale;
    public bool HasStaleNote => Shown && Stale;
    public bool HasMoreNote => MoreNote.Length > 0;
    public bool CanRun => IsOpen && !Running && CurrentLoad() != null;
    /// <summary>The column width of the table (each cell).</summary>
    public static double CellWidth => 150;   // Room for af, da and nb headings; 150 for sv "Laddningsförhållande"
    public string File => _book?.File ?? "";
    /// <summary>The recipes as they are now (tests).</summary>
    public BatchRecipesFile? Data => _book?.Data;
    /// <summary>The last table (tests).</summary>
    public BatchTable? Table => _table;

    partial void OnIsOpenChanged(bool value) => OnPropertyChanged(nameof(CanRun));

    // ── opening and closing ──────────────────────────────────────────────────────────────────────────────────────

    public void Open(UnitSet units)
    {
        // Back from F1's help page (Park) on the same load, as it was, in the same units: the run
        // goes on (or has finished) and its table is shown again. Anything else changed: the run and the table go.
        var parked = _parked;
        _parked = null;
        string? dropped = null;
        if (parked is { } p)
        {
            var now = CurrentLoad();
            if (!ReferenceEquals(p.Load, now)) dropped = "";
            else if (!ReferenceEquals(p.Units, units)) dropped = "Batch.UnitsChanged";
            else if (now == null || Stamp(now) != p.Stamp) dropped = "Batch.Changed";
            if (dropped != null) StopRun();
        }
        bool keep = parked != null && dropped == null;
        _units = units;
        if (_book == null)
        {
            _book = Store is { } st ? BatchRecipes.Open(st()) : null;
            ReadOnly = _book?.ReadOnly ?? false;
            FileNote = _book?.Notice ?? "";
            if (_book?.Notice is { } notice) SayProblem?.Invoke(notice, null);
        }
        LoadTitle = CurrentLoad()?.Title ?? "";
        int edits = _edits;
        bool stale = Stale;
        string barrel = BarrelChoice?.Id ?? "";
        FillBarrels();
        if (keep && (BarrelChoice?.Id ?? "") == barrel) (_edits, Stale) = (edits, stale);   // the same barrel picked again
        FillRecipes();
        ReadVariations();
        ReadFormulas();
        if (!keep)
        {
            ClearTable();
            RunNote = dropped is { Length: > 0 } why ? Loc.T(why) : "";
        }
        IsOpen = true;
    }

    /// <summary>Closes the sheet for F1's help page (or the Help button) and keeps its run and its
    /// table, as Import keeps its files (<see cref="Ogive.Features.Import.ImportViewModel.Park"/>): a run goes on, and opening the sheet
    /// again on the same load shows it going or finished. Any other close stops the run and lets the table go.</summary>
    public void Park()
    {
        if (!IsOpen) return;
        if (!Running && _table == null) { Close(); return; }
        _parked = CurrentLoad() is { } s ? new ParkedRun(s, _units, Stamp(s)) : null;
        if (_parked == null) { Close(); return; }
        IsOpen = false;
    }

    sealed record ParkedRun(LoadSession Load, UnitSet Units, string Stamp);
    ParkedRun? _parked;

    /// <summary>The sheet is open, or parked for the help with its run and table kept (a result may still be shown).</summary>
    bool Live => IsOpen || _parked != null;

    /// <summary>Parked for the help (tests).</summary>
    public bool IsParked => _parked != null;

    void StopRun()
    {
        _gate.Stop();
        Running = false;
        ProgressText = "";
        Progress = 0;
    }

    /// <summary>Closes the sheet. A run going on is cancelled; its result, should it come, is dropped. What is typed stays
    /// for the next time the sheet opens (it is kept only as a recipe). The table and its rows are let go,
    /// so a long run holds no memory while the sheet is shut (opening it clears them in any case).</summary>
    [RelayCommand]
    public void Close()
    {
        _parked = null;
        StopRun();
        IsOpen = false;
        ClearTable();
    }

    public void Relocalize()
    {
        ReadVariations();
        ReadFormulas();
        if (_table != null) ShowTable();
        LoadTitle = CurrentLoad()?.Title ?? "";
    }

    /// <summary>The units changed: the variations are read in the new ones, and a table worked out in the old ones is put
    /// away (its formulas used the old units).</summary>
    public void SetUnits(UnitSet units)
    {
        _units = units;
        if (!IsOpen) return;
        ReadVariations();
        ReadFormulas();
        if (_table != null)
        {
            ClearTable();
            RunNote = Loc.T("Batch.UnitsChanged");
        }
    }

    /// <summary>The barrels to pick from; the one picked stays picked when it is still there.</summary>
    void FillBarrels()
    {
        string keep = BarrelChoice?.Id ?? "";
        BarrelChoices.Clear();
        IReadOnlyList<Ogive.Core.Store.BarrelSetup> all;
        try { all = Barrels(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = []; }
        if (all.Count > 0)
        {
            BarrelChoices.Add(new("", Loc.T("Batch.BarrelOwn"), null, null));
            foreach (var b in all) BarrelChoices.Add(b);
        }
        HasBarrelChoices = BarrelChoices.Count > 0;
        BarrelChoice = BarrelChoices.FirstOrDefault(b => b.Id == keep) ?? BarrelChoices.FirstOrDefault();
    }

    // ── recipes ──────────────────────────────────────────────────────────────────────────────────────────────────

    void FillRecipes()
    {
        string? keep = RecipePick;
        _filling = true;
        RecipeNames.Clear();
        foreach (var r in _book?.Data.Recipes ?? []) RecipeNames.Add(r.Name);
        RecipePick = keep != null && RecipeNames.Contains(keep) ? keep : null;
        _filling = false;
        ShowSteps();   // Undo and Redo follow the recipes
    }

    partial void OnRecipePickChanged(string? value)
    {
        if (_filling || value == null || _book == null) return;
        if (BatchRecipes.Find(_book.Data, value) is not { } r) return;
        RecipeName = r.Name;
        VariationsText = r.Variations;
        FormulasText = r.Formulas;
        Say?.Invoke(Loc.F("Batch.RecipeLoaded", r.Name));
    }

    /// <summary>Saves what is typed as a recipe under the name typed (a recipe of that name is replaced).</summary>
    [RelayCommand]
    public void SaveRecipe()
    {
        if (_book == null || ReadOnly) return;
        string name = BatchRecipes.CleanName(RecipeName);
        if (name.Length == 0) { RunNote = Loc.T("Batch.NeedName"); Say?.Invoke(RunNote); return; }
        // What does not fit a recipe is never cut short; it is said and nothing is saved
        if (VariationsText.Length > BatchRecipes.MaxVariations || FormulasText.Length > BatchRecipes.MaxFormulas)
        {
            bool vary = VariationsText.Length > BatchRecipes.MaxVariations;
            RunNote = Loc.F(vary ? "Batch.RecipeVariationsTooLong" : "Batch.RecipeFormulasTooLong",
                Format.Number(vary ? VariationsText.Length : FormulasText.Length, 0), Format.Number(vary ? BatchRecipes.MaxVariations : BatchRecipes.MaxFormulas, 0));
            Say?.Invoke(RunNote);
            return;
        }
        bool ok = false;
        if (!_book.Change(f => ok = BatchRecipes.Put(f, name, VariationsText, FormulasText), out var problem))
        {
            // The recipes file would be past what Ogive reads back: nothing is written, the sheet says so
            if (problem is SideFileTooBigException) { RunNote = Loc.F("Batch.RecipesFull", Format.Number(SideStore.MaxBytes >> 20, 0)); Say?.Invoke(RunNote); return; }
            SayProblem?.Invoke(Loc.T("Batch.CouldntSaveRecipe"), problem);
            return;
        }
        if (!ok) { RunNote = Loc.F("Batch.TooManyRecipes", Format.Number(BatchRecipes.MaxRecipes, 0)); Say?.Invoke(RunNote); return; }
        FillRecipes();
        _filling = true;
        RecipePick = RecipeNames.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        _filling = false;
        RecipeName = RecipePick ?? name;
        RunNote = "";
        Say?.Invoke(Loc.F("Batch.RecipeSaved", RecipeName));
    }

    /// <summary>Deletes the recipe picked, once the user says yes.</summary>
    [RelayCommand]
    public async Task DeleteRecipe()
    {
        if (_book == null || ReadOnly || RecipePick is not { } name) return;
        if (Ask == null || !await Ask(Loc.F("Batch.DeleteRecipeAsk", name), Loc.T("Batch.DeleteRecipeText"), Loc.T("Entries.Delete"), Loc.T("Shell.KeepIt"))) return;
        if (_book == null || ReadOnly || RecipePick != name) return;   // changed while asking
        if (!_book.Change(f => BatchRecipes.Delete(f, name), out var problem))
        {
            SayProblem?.Invoke(Loc.T("Batch.CouldntSaveRecipe"), problem);
            return;
        }
        FillRecipes();
        RecipePick = null;
        Say?.Invoke(Loc.F("Batch.RecipeDeleted", name));
    }

    // ── what to run ──────────────────────────────────────────────────────────────────────────────────────────────

    partial void OnVariationsTextChanged(string value) { ReadVariations(); MarkStale(); }
    partial void OnFormulasTextChanged(string value) { ReadFormulas(); MarkStale(); }
    partial void OnBarrelChoiceChanged(Ogive.Core.Store.BarrelSetup? value) => MarkStale();

    /// <summary>A table held is from before this change.</summary>
    void MarkStale()
    {
        _edits++;
        if (_table != null) Stale = true;
    }

    /// <summary>Box and barrel changes so far: a run's table is stale when they changed while it ran.</summary>
    int _edits;

    void ReadVariations()
    {
        _variations = BatchVariations.Parse(VariationsText, _units);
        VariationsBad = !_variations.Ok;
        if (!_variations.Ok)
            VariationsNote = string.Join("\n", _variations.Problems.Take(5).Select(p => p.Text))
                + (_variations.Problems.Count > 5 ? "\n" + Loc.F("Batch.MoreProblems", Format.Number(_variations.Problems.Count - 5, 0)) : "");
        else if (_variations.Rows.Count == 0) VariationsNote = Loc.T("Batch.NoVariations");
        else VariationsNote = Loc.F("Batch.VariationsRead", Format.Number(_variations.Rows.Count, 0),
            string.Join(", ", _variations.Columns.Select(c => c.Field.FullLabel + (c.Unit is { } u ? " [" + Format.Label(u) + "]" : ""))));
    }

    void ReadFormulas()
    {
        _formulas = BatchFormula.ParseList(FormulasText, BatchTable.Names, out var problems, BatchCli.ReservedHeadings());
        FormulasBad = problems.Count > 0;
        FormulasNote = problems.Count > 0 ? string.Join("\n", problems.Take(5).Select(p => p.Text))
            : _formulas.Count > 0 ? Loc.F("Batch.FormulasRead", Format.Number(_formulas.Count, 0)) : "";
    }

    /// <summary>Reads a CSV file into the variations box.</summary>
    [RelayCommand]
    public async Task ImportCsv()
    {
        if (PickOpen == null || await PickOpen() is not { } path) return;
        string text;
        try { text = await Task.Run(() => Encoding.UTF8.GetString(BoundedFile.ReadAllBytes(path, BatchVariations.MaxChars * 4L))); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            SayProblem?.Invoke(Loc.F("Batch.CouldntRead", Path.GetFileName(path), Trouble.Reason(e)), e);
            return;
        }
        if (!IsOpen) return;
        VariationsText = text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
        Say?.Invoke(_variations.Ok ? VariationsNote : Loc.T("Batch.ImportProblems"));
    }

    // ── running ──────────────────────────────────────────────────────────────────────────────────────────────────

    static string Stamp(LoadSession s) => RunGate.StampOf(s.Doc.Snapshot());

    /// <summary>Runs the open load with every variation through GMP's engine on background threads. The load is not
    /// changed. The result is dropped when the sheet was closed, the run cancelled or replaced, or the load changed.</summary>
    [RelayCommand]
    public async Task Run()
    {
        if (Running || !IsOpen) return;
        if (CurrentLoad() is not { } s) return;
        if (!_variations.Ok) { RunNote = Loc.T("Batch.FixVariations"); Say?.Invoke(RunNote); return; }
        if (FormulasBad) { RunNote = Loc.T("Batch.FixFormulas"); Say?.Invoke(RunNote); return; }
        var barrel = BarrelChoice is { Id.Length: > 0 } b ? b : null;
        var loads = new[] { new BatchLoad(barrel is null ? s.Title : Loc.F("Batch.LoadInBarrel", s.Title, barrel.Title),
            BatchTable.OnBarrel(s.Doc.Snapshot(), barrel)) };
        var variations = _variations;
        var formulas = _formulas;
        var units = _units;
        var settings = s.Settings;
        int n = BatchTable.CountOf(loads, variations);
        int edits = _edits;
        var ticket = _gate.Start(s, Stamp(s));
        var token = ticket.Token;
        Running = true;
        RunNote = "";
        Progress = 0;
        ProgressText = Loc.F("Batch.Progress", Format.Number(0, 0), Format.Number(n, 0));
        BatchTable? result = null;
        try
        {
            result = await RunWork(() => BatchTable.Run(loads, variations, formulas, settings, units, done => UiJobs.Post(() =>
            {
                if (!_gate.Owns(ticket) || !Live) return;
                Progress = (double)done / n;
                ProgressText = Loc.F("Batch.Progress", Format.Number(done, 0), Format.Number(n, 0));
            }), token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is not OutOfMemoryException) { Trouble.Log("running a batch", e); }
        bool owned = _gate.Owns(ticket);
        bool current = _gate.Current(ticket, Live, CurrentLoad(), () => CurrentLoad() is { } now ? Stamp(now) : "");
        _gate.Done(ticket);
        if (owned) { Running = false; ProgressText = ""; Progress = 0; }
        if (!current)
        {
            if (Live && owned)
            {
                if (!ticket.Cancelled) ClearTable();
                RunNote = Loc.T(ticket.Cancelled ? "Batch.Cancelled" : "Batch.Changed");
                Say?.Invoke(RunNote);
            }
            return;
        }
        if (result == null) { ClearTable(); RunNote = Loc.T("Batch.NoResult"); Say?.Invoke(RunNote); return; }
        _table = result;
        Stale = _edits != edits;
        ShowTable();
        Say?.Invoke(CountsText);
    }

    [RelayCommand]
    public void Cancel()
    {
        _gate.Cancel();
    }

    void ClearTable()
    {
        _table = null;
        Stale = false;
        Headings.Clear();
        Lines.Clear();
        CountsText = MoreNote = "";
        Shown = false;
    }

    /// <summary>On screen a heading's unit goes on a line of its own, so the 150-wide column
    /// never breaks "[ft/s]" after its slash; the file and the spoken names keep the heading on one line.</summary>
    internal static string UnitBelow(string heading) => heading.LastIndexOf(" [", StringComparison.Ordinal) is var i and > 0 && heading.EndsWith(']')
        ? heading[..i] + "\n" + heading[(i + 1)..] : heading;

    internal void ShowTable()
    {
        if (_table is not { } t) return;
        Headings.Clear();
        var heads = BatchCsv.Headings(t);
        foreach (var h in heads) Headings.Add(UnitBelow(h));
        Lines.Clear();
        foreach (var r in t.Rows.Take(MaxShown))
        {
            var cells = Cells(t, r);
            Lines.Add(new BatchLine(cells, !r.Ran, string.Join(", ", heads.Zip(cells).Where(p => p.Second.Length > 0).Select(p => p.First + " " + p.Second))));
        }
        CountsText = Loc.F("Batch.Counts", Format.Number(t.Rows.Count, 0), Format.Number(t.Ran, 0), Format.Number(t.Refused, 0), Format.Number(t.OutOfRange, 0));
        MoreNote = t.Rows.Count > MaxShown ? Loc.F("Batch.MoreRows", Format.Number(MaxShown, 0), Format.Number(t.Rows.Count, 0)) : "";
        Shown = true;
    }

    /// <summary>A row's cells as the sheet shows them: in the units and the language in use, the units' own decimals.</summary>
    internal static IReadOnlyList<string> Cells(BatchTable t, BatchTableRow r)
    {
        var u = t.Units;
        var row = r.Row;
        bool ran = r.Ran;
        string Or(Func<string> show) => ran ? show() : "";
        var cells = new List<string>
        {
            r.Load, r.Variation, BatchCsv.Outcome(r), BatchCsv.Model(r), BatchCsv.Limit(r),
            double.IsFinite(row.ChargeKg) ? Format.Charge(row.ChargeKg, u) : "",
            Or(() => Format.MuzzleVelocity(row.VelocityMs, u)),
            Or(() => Format.Pressure(row.PressureBar, u)),
            Or(() => double.IsFinite(r.EnergyJ) ? Format.Energy(r.EnergyJ, u) : ""),
            Or(() => Format.Percent(row.LoadRatio, 1)),
            Or(() => Format.Percent(row.Burnt, 1)),
            Or(() => Format.Milliseconds(row.BarrelTimeMs)),
            Or(() => double.IsFinite(row.LeadTimeMs) ? Format.Milliseconds(row.LeadTimeMs) : ""),
            Or(() => row.BurnoutInBarrel ? Format.In(row.BurnoutM, BatchTable.LengthUnit(u)) : ""),
        };
        for (int i = 0; i < t.Varied.Count; i++)
        {
            double v = r.Inputs[i];
            var f = t.Varied[i];
            cells.Add(!double.IsFinite(v) ? "" : BatchInputs.ShownUnit(f, u) is { } unit ? Format.In(v, unit) : Format.Number(v, Math.Min(f.Decimals, 6)));
        }
        foreach (double v in r.Formulas) cells.Add(double.IsFinite(v) ? FormulaText(v) : ran ? BatchCsv.NoNumber : "");
        return cells;
    }

    /// <summary>A formula's value: up to four decimals, fewer when they are 0.</summary>
    static string FormulaText(double v) => BatchCsv.FormulaNumber(v, Loc.Culture, groups: true);

    // ── export ───────────────────────────────────────────────────────────────────────────────────────────────────

    string CsvName => Format.FileName(LoadTitle, "Load") + " batch.csv";

    /// <summary>The table as CSV (null when there is none).</summary>
    public string? Csv() => _table is { } t ? BatchCsv.Write(t) : null;

    [RelayCommand]
    public async Task ExportCsv()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Batch.StillWriting")); return; }
        if (Csv() is not { } text) { Say?.Invoke(Loc.T("Batch.NothingToSave")); return; }
        if (Stale) { RunNote = Loc.T("Batch.TableOld"); Say?.Invoke(RunNote); return; }
        if (PickSave == null || await PickSave(Loc.T("Batch.CsvTitle"), CsvName, "csv") is not { } path) return;
        try
        {
            Writing = Task.Run(() => AtomicFile.WriteAllText(path, text, new UTF8Encoding(true)));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }
}
