using System.Reflection;
using Avalonia.Controls;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Shots;

/// <summary>--kolbe shoots (or fit-checks) only the sheets that work with Kolbe defaults and User lines.</summary>
static partial class Program
{
    static void KolbeScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        // a load that has measured shots, so the calibration sheet has rows
        string gmp = Path.Combine(_loads, "measured.grtload");
        if (!File.Exists(gmp))
            foreach (string f in Directory.GetFiles(Path.Combine(typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GmpRoot").Value!, "validation", "loads"), "*.grtload"))
            {
                var doc = System.Xml.Linq.XDocument.Load(f);
                try { if (PowderCalibration.Read(f) is not { Charges.Count: > 2 } || !PowderCalibration.HasBc(doc)) continue; }
                catch (Exception e) when (e is InvalidDataException or IOException or FormatException) { continue; }
                File.Copy(f, gmp);
                break;
            }
        using var shell = Shell(dark, _loads);
        shell.OpenPath(File.Exists(gmp) ? gmp : loads[2]);
        shell.Bnp1 = true;
        var win = Window(shell);
        Settle(800);
        Save(win, $"kolbe-canvas-{tag}");

        var list = shell.Bnp1List;
        var answers = new Queue<string>(["Krieger barrel, Lapua 8.5T", "0.5", "Second barrel", "0.52"]);
        list.TextAsk.Override = (_, _, _) => Task.FromResult<string?>(answers.Dequeue());
        var key = PowderModel.From(shell.Session!.Doc.Snapshot()).Key;
        shell.OpenBurnRate();
        Settle(300);
        Save(win, $"kolbe-burn-rate-{tag}");
        shell.BurnRate.Close();

        shell.OpenBnp1List();
        Until(list.Listing, "the Kolbe powders list");
        Settle(300);
        list.Query = "";
        Settle(300);
        Save(win, $"kolbe-list-all-{tag}");
        list.Query = key.Name;
        Settle(300);
        for (int i = 0; i < 2; i++) { var add = list.AddLine(); Until(add, "a User line"); Settle(200); }
        list.Rows.First(r => r.IsOwn).NoteText = "Lot 7, kept dry";
        Settle(200);
        Save(win, $"kolbe-list-{tag}");

        // the question for a name
        list.TextAsk.Override = null;
        var asking = list.AddLine();
        Settle(300);
        Save(win, $"kolbe-name-{tag}");
        shell.Escape();
        Settle(200);

        // the tick list: the two lines exported, one of them changed here since
        string csv = Path.Combine(_loads, "User Kolbe lines.csv");
        list.PickSave = _ => Task.FromResult<string?>(csv);
        Until(list.ExportUser(), "the export");
        list.PickOpen = () => Task.FromResult<string?>(csv);
        File.WriteAllText(csv, File.ReadAllText(csv).Replace("Second barrel", "Third barrel", StringComparison.Ordinal).Replace("0.5,", "0.51,", StringComparison.Ordinal));
        var importing = list.Import();
        Settle(400);
        Save(win, $"kolbe-import-{tag}");
        shell.Escape();
        Settle(200);
        list.Close();
        Settle(200);

        shell.OpenBurnRate();
        Settle(300);
        Save(win, $"kolbe-burn-rate-lines-{tag}");
        shell.BurnRate.Close();

        shell.OpenCalibration();
        Until(() => shell.Calib.IsOpen && !shell.Calib.Computing && shell.Calib.Rows.Count > 0, 30_000);
        Settle(400);
        Save(win, $"kolbe-calibration-{tag}");
        _ = shell.Calib.FitCommand.ExecuteAsync(null);
        Until(() => !shell.Calib.Busy, 60_000);
        Settle(500);
        Save(win, $"kolbe-calibration-fitted-{tag}");
        win.Close();
    }
}
