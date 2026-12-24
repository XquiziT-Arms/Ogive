using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core.Store;

namespace Ogive.Core;

/// <summary>The command line's batch run, with no window at all.
/// <c>Ogive.exe --run &lt;load|folder&gt; --out results.csv</c> runs each load (a folder: its load files, not its
/// subfolders, by name) with each variation through the engine the app uses, and writes the results table as CSV
/// (<see cref="BatchCsv"/>). Options: <c>--vary &lt;csv&gt;</c>, <c>--formula "name = expression"</c> (more than once),
/// <c>--recipe &lt;name&gt;</c> (a saved recipe's variations and formulas), <c>--units metric|imperial</c>,
/// <c>--lang &lt;code&gt;</c>, <c>--help</c>; <c>--out -</c> writes the CSV to standard output (without the BOM).
/// The model and its settings, the units and the language are the app's own (its preferences) unless given.
/// Exit codes: see <see cref="Exit"/>. Messages go to standard error in Ogive's language; they name files and counts,
/// never a value from the database.</summary>
public static class BatchCli
{
    /// <summary>The exit codes.</summary>
    public static class Exit
    {
        /// <summary>Every run gave numbers; the CSV is written.</summary>
        public const int AllRan = 0;
        /// <summary>The CSV is written, but some runs were refused by the engine, out of range, or a load did not read.</summary>
        public const int SomeDidNotRun = 1;
        /// <summary>The command line is wrong (an unknown option, a missing value).</summary>
        public const int Usage = 2;
        /// <summary>An input could not be read: a load, a folder without loads, the variation CSV, a formula or the recipe.</summary>
        public const int Input = 3;
        /// <summary>The CSV could not be written.</summary>
        public const int Output = 4;
        /// <summary>Something unexpected went wrong.</summary>
        public const int Unexpected = 5;
        /// <summary>Stopped with Ctrl+C before the end; nothing is written.</summary>
        public const int Stopped = 6;
    }

    /// <summary>Whether the command line asks for a batch run (or its help). Only before "--": everything after it is a
    /// file to open (the jump list starts Ogive with <c>-- "path"</c>), even a file named --run.
    /// The options are read without case, as --selftest is (--Run is --run).
    /// (7): "Ogive --help" (or -h, /?) prints the help and ends too, without a window, as the
    /// unknown-option message tells users to run it.</summary>
    public static bool Wanted(string[] args)
    {
        var before = args.TakeWhile(a => a != "--").ToList();
        return before.Contains("--run", StringComparer.OrdinalIgnoreCase) || before.Any(IsHelp);
    }

    static bool IsHelp(string a) => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a is "-h" or "-?" or "/?";

    /// <summary>What the command line says.</summary>
    public sealed class Options
    {
        public List<string> Runs { get; } = [];
        public string? Out { get; set; }
        public string? Vary { get; set; }
        public string? Recipe { get; set; }
        /// <summary>--db's database (Program.Files opens it; the output may not be it).</summary>
        public string? Db { get; set; }
        public List<string> Formulas { get; } = [];
        public bool? Imperial { get; set; }
        /// <summary>--model kolbe: Kolbe's model; Gordon's without it, as the app starts.</summary>
        public bool Kolbe { get; set; }
        /// <summary>(4): --model was given, so it is the model of every load, a load's own saved model
        /// included (that was silently ignored before).</summary>
        public bool ModelGiven { get; set; }
        public string? Language { get; set; }
        public bool Help { get; set; }
        /// <summary>The option that is wrong, as typed; null when the command line reads.</summary>
        public string? Wrong { get; set; }
        public string WrongKey { get; set; } = "";

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string? Value()
                {
                    if (i + 1 < args.Length && !(args[i + 1].StartsWith("--") && args[i + 1].Length > 2)) return args[++i];
                    o.Wrong ??= a; if (o.WrongKey.Length == 0) o.WrongKey = "Batch.Cli.NeedsValue";
                    return null;
                }
                switch (a.StartsWith('-') ? a.ToLowerInvariant() : a)   // Options without case
                {
                    case "--run": if (Value() is { } r) o.Runs.Add(r); break;
                    case "--out": if (Value() is { } p) o.Out = p; break;
                    case "--vary": if (Value() is { } v) o.Vary = v; break;
                    case "--recipe": if (Value() is { } n) o.Recipe = n; break;
                    case "--formula": if (Value() is { } f) o.Formulas.Add(f); break;
                    case "--lang": if (Value() is { } l) o.Language = l; break;
                    case "--db": if (Value() is { } d) o.Db = d; break;   // read by Program.Files
                    case "--units":
                        if (Value() is { } u)
                        {
                            if (u.Equals("metric", StringComparison.OrdinalIgnoreCase)) o.Imperial = false;
                            else if (u.Equals("imperial", StringComparison.OrdinalIgnoreCase)) o.Imperial = true;
                            else { o.Wrong ??= u; if (o.WrongKey.Length == 0) o.WrongKey = "Batch.Cli.BadUnits"; }
                        }
                        break;
                    case "--model":
                        if (Value() is { } m)
                        {
                            o.ModelGiven = true;
                            if (m.Equals("kolbe", StringComparison.OrdinalIgnoreCase)) o.Kolbe = true;
                            else if (m.Equals("gordon", StringComparison.OrdinalIgnoreCase)) o.Kolbe = false;
                            else { o.Wrong ??= m; if (o.WrongKey.Length == 0) o.WrongKey = "Batch.Cli.BadModel"; }
                        }
                        break;
                    case var h when IsHelp(h): o.Help = true; break;
                    default:
                        if (string.IsNullOrWhiteSpace(a)) break;
                        o.Wrong ??= a; if (o.WrongKey.Length == 0) o.WrongKey = "Batch.Cli.Unknown";
                        break;
                }
            }
            if (o.Wrong == null && !o.Help)
            {
                if (o.Runs.Count == 0) { o.Wrong = "--run"; o.WrongKey = "Batch.Cli.NeedsValue"; }
                else if (o.Out == null) { o.Wrong = "--out"; o.WrongKey = "Batch.Cli.NeedsOut"; }
            }
            return o;
        }
    }

    /// <summary>Runs the command line (Program.Main calls it before any window). <paramref name="error"/> and
    /// <paramref name="output"/> are standard error and output (tests give their own); <paramref name="settings"/> and
    /// <paramref name="store"/> default to the app's own.</summary>
    public static int Run(string[] args, TextWriter? error = null, TextWriter? output = null, Settings? settings = null, SideStore? store = null,
        Prefs? prefs = null, CancellationToken ct = default)
    {
        bool own = error == null;
        if (own) AttachToConsole();
        error ??= Console.Error;
        Options o;
        try
        {
            o = Options.Parse(args);
            prefs ??= LoadPrefs();
            if (own || o.Language != null) Loc.Use(o.Language ?? prefs.Language);
            if (o.Help) { error.WriteLine(Loc.T("Batch.Cli.Usage")); error.WriteLine(); error.WriteLine(Loc.T("Batch.Cli.Units")); return Exit.AllRan; }
            if (o.Wrong != null)
            {
                Say(error, Loc.F(o.WrongKey, o.Wrong));
                error.WriteLine(Loc.T("Batch.Cli.SeeHelp"));
                return Exit.Usage;
            }
            // --units sets every row (the case capacity in grains of water, as the units always gave it); without it, the
            // app's own rows (the Units panel)
            var units = o.Imperial is { } all ? Format.Units(all) : UnitRows.Build(prefs.Imperial, prefs.UnitChoices, prefs.UnitFields);
            settings ??= new EngineModel().Build(o.Kolbe, EngineModel.HeatLoss(prefs.Bnp1HeatLoss), prefs.Bnp1Covolume, halfNodes: prefs.HalfNodes);
            return Work(o, units, settings, store ?? new SideStore(), error, output, ct, prefs.ChosenDatabase, prefs.ModelPerTab && !o.ModelGiven);
        }
        catch (OperationCanceledException) { Say(error, Loc.T("Batch.Cli.Stopped")); return Exit.Stopped; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trouble.Log("the batch command line", e);
            Say(error, Loc.F("Batch.Cli.Unexpected", Trouble.Reason(e)));
            return Exit.Unexpected;
        }
    }

    static Prefs LoadPrefs()
    {
        try { return Prefs.Load(); }
        catch (Exception e) when (e is not OutOfMemoryException) { return new Prefs(); }
    }

    static void Say(TextWriter error, string text) => error.WriteLine("Ogive: " + text);

    /// <summary>Whether <paramref name="outPath"/> (full) is a file the run reads: --vary's CSV, --db's
    /// database, a load named with --run, or the recipes file (and its last copy). Or one Ogive keeps
    /// or finds by itself: the database where Ogive looks for it without --db (<see cref="Database.Candidates"/>, the
    /// plain files of a GMP folder too), and any file but a CSV in Ogive's data folder (the side files, their copies and
    /// set-asides, prefs).</summary>
    static bool IsInput(string outPath, Options o, SideStore store, string? chosenDatabase)
    {
        string recipes = store.PathOf(BatchRecipes.Name);
        if (new[] { o.Vary, o.Db, recipes, SideStore.BakOf(recipes) }.Concat(o.Runs).Any(p => Same(p, outPath))) return true;
        if (string.Equals(Path.GetFileName(outPath), Database.FileName, StringComparison.OrdinalIgnoreCase)) return true;
        string? folder = Path.GetDirectoryName(outPath);
        if (!string.Equals(Path.GetExtension(outPath), ".csv", StringComparison.OrdinalIgnoreCase)
            && (Same(store.Folder, folder ?? "") || Same(AppPaths.DataFolder, folder ?? ""))) return true;
        try
        {
            string? env = Environment.GetEnvironmentVariable("OGIVE_DB");
            foreach (var found in Database.Candidates(o.Db ?? (string.IsNullOrWhiteSpace(env) ? null : env), AppContext.BaseDirectory, null, chosenDatabase))
                if (Same(found, outPath) || folder != null && Directory.Exists(found) && Same(found, folder)) return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return false;
    }

    static bool Same(string? path, string full)
    {
        if (string.IsNullOrWhiteSpace(path) || full.Length == 0) return false;
        try { return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(full), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    static int Work(Options o, UnitSet units, Settings settings, SideStore store, TextWriter error, TextWriter? output, CancellationToken ct, string? chosenDatabase = null,
        bool ownModel = false)
    {
        // the output first: a wrong place is found before anything runs
        bool toStdout = o.Out == "-";
        string outPath = "";
        if (!toStdout)
        {
            try { outPath = Path.GetFullPath(o.Out!); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            { Say(error, Loc.F("Batch.Cli.NotAPath", o.Out)); return Exit.Usage; }
            if (GrtLoadFile.IsLoadPath(outPath) || Directory.Exists(outPath)) { Say(error, Loc.F("Batch.Cli.OutNotCsv", o.Out)); return Exit.Usage; }
            // Never written over one of the inputs: the variation CSV, the database, a load named, the recipes
            if (IsInput(outPath, o, store, chosenDatabase)) { Say(error, Loc.F("Batch.Cli.OutNotCsv", o.Out)); return Exit.Usage; }
        }

        // the recipe, then what the command line adds to it
        string varyText = "";
        var formulaLines = new List<string>();
        if (o.Recipe != null)
        {
            var read = store.Read(BatchRecipes.Kind);
            if (read.ReadOnly) { Say(error, Loc.F("Batch.Cli.RecipesUnreadable", Path.GetFileName(store.PathOf(BatchRecipes.Name)))); return Exit.Input; }
            if (BatchRecipes.Find(read.Data, o.Recipe) is not { } recipe) { Say(error, Loc.F("Batch.Cli.NoRecipe", o.Recipe)); return Exit.Input; }
            varyText = recipe.Variations;
            if (recipe.Formulas.Trim().Length > 0) formulaLines.Add(recipe.Formulas);
        }
        if (o.Vary != null)
        {
            try { varyText = Encoding.UTF8.GetString(BoundedFile.ReadAllBytes(o.Vary, BatchVariations.MaxChars * 4L)); }
            catch (Exception e) when (e is not OutOfMemoryException)
            { Say(error, Loc.F("Batch.Cli.CantRead", o.Vary, Trouble.Reason(e))); return Exit.Input; }
        }
        var variations = BatchVariations.Parse(varyText, units);
        if (!variations.Ok)
        {
            Say(error, Loc.F("Batch.Cli.VaryProblems", o.Vary ?? o.Recipe));
            foreach (var p in variations.Problems.Take(10)) error.WriteLine("  " + p.Text);
            return Exit.Input;
        }
        formulaLines.AddRange(o.Formulas);
        var formulas = BatchFormula.ParseList(string.Join("\n", formulaLines), BatchTable.Names, out var formulaProblems, ReservedHeadings());
        if (formulaProblems.Count > 0)
        {
            Say(error, Loc.T("Batch.Cli.FormulaProblems"));
            foreach (var p in formulaProblems.Take(10)) error.WriteLine("  " + p.Text);
            return Exit.Input;
        }

        // the loads
        var paths = new List<string>();
        foreach (var run in o.Runs)
        {
            if (Directory.Exists(run))
            {
                List<string> found;
                try
                {
                    found = Directory.EnumerateFiles(run).Where(GrtLoadFile.IsLoadPath)
                        .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
                }
                catch (Exception e) when (Trouble.IsFileProblem(e))
                { Say(error, Loc.F("Batch.Cli.CantRead", run, Trouble.Reason(e))); return Exit.Input; }
                if (found.Count == 0) { Say(error, Loc.F("Batch.Cli.NoLoads", run)); return Exit.Input; }
                paths.AddRange(found);
            }
            else if (File.Exists(run)) paths.Add(run);
            else { Say(error, Loc.F("Batch.Cli.NotFound", run)); return Exit.Input; }
        }
        var loads = new List<BatchLoad>();
        foreach (var path in paths)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            try { loads.Add(new BatchLoad(name, GrtLoadFile.Open(path).Snapshot())); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                string reason = Trouble.Reason(e);
                // one file named on its own must read; in a folder, a file that does not is a row of its own
                if (o.Runs.Contains(path)) { Say(error, Loc.F("Batch.Cli.CantRead", path, reason)); return Exit.Input; }
                Say(error, Loc.F("Batch.Cli.CantRead", path, reason));
                loads.Add(new BatchLoad(name, null, reason));
            }
        }
        if (!toStdout && paths.Any(p => string.Equals(Path.GetFullPath(p), outPath, StringComparison.OrdinalIgnoreCase)))
        { Say(error, Loc.F("Batch.Cli.OutNotCsv", o.Out)); return Exit.Usage; }

        // run
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        if (output == null) Console.CancelKeyPress += onCancel;
        BatchTable table;
        try { table = BatchTable.Run(loads, variations, formulas, settings, units, ct: stop.Token, ownModel: ownModel); }   // the load's own model
        finally { if (output == null) Console.CancelKeyPress -= onCancel; }

        // write
        string csv = BatchCsv.Write(table);
        if (toStdout)
        {
            var w = output ?? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            w.Write(csv);
            w.Flush();
        }
        else
        {
            try { AtomicFile.WriteAllText(outPath, csv, new UTF8Encoding(true)); }
            catch (Exception e) when (e is not OutOfMemoryException)
            { Say(error, Loc.F("Batch.Cli.CantWrite", o.Out, Trouble.Reason(e))); return Exit.Output; }
        }
        Say(error, Loc.F("Batch.Cli.Done", Format.Number(table.Rows.Count, 0), Format.Number(table.Ran, 0), Format.Number(table.Refused, 0),
            Format.Number(table.OutOfRange, 0), Format.Number(table.Unreadable, 0)));
        if (!toStdout) Say(error, Loc.F("Batch.Cli.Written", outPath));
        return table.AllRan ? Exit.AllRan : Exit.SomeDidNotRun;
    }

    /// <summary>The headings a formula column may not take: the table's own (in English and in the language in use).</summary>
    public static IReadOnlyCollection<string> ReservedHeadings() =>
        new[] { "load", "variation", "outcome" }.Concat(BatchTable.ResultNames)
            .Concat(new[] { "Batch.Col.Load", "Batch.Col.Variation", "Batch.Col.Outcome" }.Select(Loc.T)).ToList();

    // ── Windows: Ogive.exe is a window program; started from cmd.exe or PowerShell it borrows their console to write in ──

    static void AttachToConsole()
    {
        if (!OperatingSystem.IsWindows()) return;
        try { AttachConsole(AttachParentProcess); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    const int AttachParentProcess = -1;
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int processId);
}
