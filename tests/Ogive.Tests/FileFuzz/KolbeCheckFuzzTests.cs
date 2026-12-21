using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Bnp1List;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A checked file brought back into the Kolbe powders list (Import checked file…) is
/// untrusted. Whatever it holds, reading it either says it is not a check file or gives changes GMP's checks allow (known
/// powders only, a Ba that is a finite positive number, a base that is single or double), applying them never throws and
/// leaves a store and a base table that read back, and the sheet never throws. Numbers are compared, never shown.</summary>
public class KolbeCheckFuzzTests
{
    static readonly PowderName[] Extra = [new("Nobody", "Ogive fuzz A"), new("Nobody", "Ogive fuzz B ünï, \"quoted\"")];

    static IReadOnlyList<(PowderName Powder, double Qex)> Powders() =>
        [.. Bnp1BaseTable.Shipped().Rows.Select(r => r.Powder).Distinct().Take(60).Select((p, i) => (p, i % 2 == 0 ? 3600.0 : 4300.0)),
         .. Extra.Select(p => (p, 3800.0))];

    static Bnp1PowderStore NewStore()
    {
        var folder = TestHome.NewFolder("kolbe-fuzz");
        var store = Bnp1PowderStore.Load(Path.Combine(folder, "bnp1-powders.json"));
        store.BaseTable = Bnp1BaseTable.Load(Path.Combine(folder, Bnp1BaseTable.FileName));
        return store;
    }

    static byte[] Good(Bnp1ListSource source, Bnp1PowderStore store) =>
        [.. Bnp1BaseCheck.Encoding.GetPreamble(), .. Bnp1BaseCheck.Encoding.GetBytes(Bnp1BaseCheck.Export(Bnp1Powders.CheckRows(source, store)))];

    /// <summary>Damage to the check file's cells: bases and numbers that are not, separators, quotes, headers.</summary>
    static IEnumerable<(string Name, byte[] Bytes)> Cells(byte[] good)
    {
        var rng = new Random(Corpus.Seed + 79);
        string text = Encoding.UTF8.GetString(good).TrimStart('﻿');
        var lines = text.Split("\r\n");
        string[] bad = ["NaN", "Infinity", "-1", "0", "1e999", "1e-320", "", " ", "Triple", "single base", "DOUBLE", "d", "1,5", "٣٫٥", "\"", "\"\"\"", "a\nb", "=cmd|' /C calc'!A0", new string('x', 70_000)];
        foreach (var b in bad)
        {
            // every Ba, every a tester's base, every base: one bad value each
            yield return ($"every Ba = '{Short(b)}'", Bytes(Map(lines, (cells, _) => Set(cells, 3, b))));
            yield return ($"every Charlie's base = '{Short(b)}'", Bytes(Map(lines, (cells, _) => Set(cells, 6, b))));
            yield return ($"every base = '{Short(b)}'", Bytes(Map(lines, (cells, _) => Set(cells, 2, b))));
            yield return ($"every Charlie's note = '{Short(b)}'", Bytes(Map(lines, (cells, _) => Set(cells, 7, b))));
        }
        for (int i = 0; i < 40; i++)
        {
            var copy = Map(lines, (cells, _) =>
            {
                if (rng.Next(4) != 0) return cells;
                int c = rng.Next(cells.Count + 2);
                return Set(cells, c, bad[rng.Next(bad.Length)]);
            });
            yield return ($"random cells #{i}", Bytes(copy));
        }
        yield return ("semicolons", Encoding.UTF8.GetBytes(text.Replace(',', ';')));
        yield return ("tabs", Encoding.UTF8.GetBytes(text.Replace(',', '\t')));
        yield return ("only the header", Encoding.UTF8.GetBytes(lines[0] + "\r\n"));
        yield return ("no header", Encoding.UTF8.GetBytes(string.Join("\r\n", lines.Skip(1))));
        yield return ("header twice", Encoding.UTF8.GetBytes(lines[0] + "\r\n" + text));
        yield return ("columns shuffled", Bytes(Map(lines, (cells, _) => cells.AsEnumerable().Reverse().ToList())));
        yield return ("short rows", Bytes(Map(lines, (cells, n) => n == 0 ? cells : cells.Take(rng.Next(cells.Count)).ToList())));
        yield return ("an unclosed quote", Encoding.UTF8.GetBytes(text.Insert(text.Length / 2, "\"")));
        yield return ("LF only", Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")));
        yield return ("CR only", Encoding.UTF8.GetBytes(text.Replace("\r\n", "\r")));
        yield return ("every row 20 times", Encoding.UTF8.GetBytes(lines[0] + "\r\n" + string.Concat(Enumerable.Repeat(string.Join("\r\n", lines.Skip(1)) + "\r\n", 20))));
        yield return ("every Charlie's base flipped", Bytes(Map(lines, (cells, n) => n == 0 || cells.Count < 3 ? cells : Set(cells, 6, cells[2] == "Single" ? "Double" : "Single"))));
        yield return ("every Ba doubled", Bytes(Map(lines, (cells, n) => n == 0 || cells.Count < 4 || !CsvText.TryNumber(cells[3], out var v) ? cells : Set(cells, 3, Bnp1BaseCheck.ShowBa(v * 2)))));
    }

    static string Short(string s) => s.Length > 12 ? s[..12] + "…" : s.Replace("\n", "\\n");

    static List<List<string>> Map(string[] lines, Func<List<string>, int, List<string>> f)
    {
        var rows = new List<List<string>>();
        int n = 0;
        foreach (var line in lines)
        {
            var cells = CsvText.Records(line).FirstOrDefault()?.ToList() ?? [];
            rows.Add(n == 0 ? cells : f(cells, n));
            n++;
        }
        return rows;
    }

    static List<string> Set(List<string> cells, int at, string value)
    {
        var copy = cells.ToList();
        while (copy.Count <= at) copy.Add("");
        copy[at] = value;
        return copy;
    }

    static byte[] Bytes(List<List<string>> rows) =>
        Encoding.UTF8.GetBytes(string.Join("\r\n", rows.Select(r => string.Join(',', r.Select(CsvText.Quote)))) + "\r\n");

    [Fact]
    public void A_damaged_check_file_is_refused_or_gives_only_changes_GMPs_checks_allow()
    {
        var powders = Powders();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var good = Good(source, NewStore());
        var folder = TestHome.NewFolder("kolbe-fuzz-files");
        int refused = 0, read = 0, applied = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Cells(good)))
        {
            var store = NewStore();
            var rows = Bnp1Powders.CheckRows(source, store);
            var known = rows.Select(r => r.Powder).ToHashSet();
            var path = Path.Combine(folder, "check.csv");
            File.WriteAllBytes(path, bytes);
            IReadOnlyList<Bnp1CheckChange> changes;
            try { changes = Bnp1Powders.ReadImport(path, source, store); }
            catch (FormatException) { refused++; continue; }
            read++;
            foreach (var c in changes)
            {
                Assert.True(known.Contains(c.Powder), name);
                Assert.True(c.NewBa is null || double.IsFinite(c.NewBa.Value) && c.NewBa.Value > 0, name);
                Assert.True(c.NewBase is null || c.NewBase != c.OldBase, name);
                Assert.True(c.Row is null || Enum.IsDefined(c.Row.Base), name);
                Assert.True(c.Row is not null || c.NewBa is not null, name);
                Assert.False(string.IsNullOrWhiteSpace(Bnp1Powders.Describe(c)), name);
            }
            if (changes.Count == 0) continue;
            Bnp1Powders.Apply(store, changes);
            applied++;
            // what was written reads back: the base table, the store, and a check file of the list as it is now
            var table = Bnp1BaseTable.Load(store.BaseTable.UserFile!);
            Assert.All(changes.Where(c => c.Row is not null), c => Assert.True(table.Find(c.Powder)?.Base == c.Row!.Base, name));
            var again = Bnp1PowderStore.Load(Path.Combine(Path.GetDirectoryName(store.BaseTable.UserFile!)!, "bnp1-powders.json"));
            Assert.All(changes.Where(c => c.NewBa is not null), c =>
                Assert.True(again.Default(c.Powder) is { Source: Bnp1Entry.EditedSource } e && Math.Abs(e.Ba - c.NewBa!.Value) < 1e-12, name));
            again.BaseTable = table;
            Assert.NotEmpty(Bnp1Powders.CheckRows(source, again));
        }
        Assert.True(refused > 0 && read > 0 && applied > 0);
    }

    [Fact]
    public async Task The_sheet_never_throws_on_a_damaged_check_file()
    {
        var powders = Powders();
        var source = new Bnp1ListSource(powders, powders, new Dictionary<string, DbItem>());
        var good = Good(source, NewStore());
        var folder = TestHome.NewFolder("kolbe-fuzz-sheet");
        foreach (var (name, bytes) in Corpus.Bytes(good, 8).Concat(Cells(good).Take(30)))
        {
            var store = NewStore();
            var path = Path.Combine(folder, "check.csv");
            File.WriteAllBytes(path, bytes);
            var vm = new Bnp1ListViewModel { Post = a => a(), Store = store, Source = () => source, PickOpen = () => Task.FromResult<string?>(path) };
            vm.Reread = _ => Bnp1Powders.Rows(source, store, null);
            vm.Open(null!, Bnp1Powders.Rows(source, store, null));
            bool asked = false, said = false;
            vm.Ask = (_, _, _, _) => { asked = true; return Task.FromResult(true); };
            vm.Say = _ => said = true;
            await vm.Import();
            Assert.True(vm.HasError || asked || said, name);
            Assert.Equal(powders.Count, vm.Rows.Count);
        }
    }
}
