using System.Text.Json;

namespace Ogive.Core.Store;

/// <summary>batch-recipes.json. The batch recipes the user saved: each a name, its variation CSV
/// text and its formula lines, as typed. No load and no result is kept (a recipe runs on whatever load it is given), and
/// nothing is ever written into a .grtload.</summary>
public sealed class BatchRecipesFile : SideDoc
{
    public List<BatchRecipe> Recipes { get; set; } = [];
}

/// <summary>One saved recipe.</summary>
public sealed class BatchRecipe : SideRecord
{
    public string Name { get; set; } = "";
    /// <summary>The variation CSV, as typed or imported (<see cref="BatchVariations"/>).</summary>
    public string Variations { get; set; } = "";
    /// <summary>The formula lines, <c>name = expression</c> each (<see cref="BatchFormula.ParseList"/>).</summary>
    public string Formulas { get; set; } = "";
}

public static class BatchRecipes
{
    public const string Name = "batch-recipes";
    public const int Schema = 1;
    public const int MaxRecipes = 200, MaxName = 80, MaxVariations = 1_000_000, MaxFormulas = 16_000;

    public static readonly SideKind<BatchRecipesFile> Kind = new(Name, Schema, Tidy, Salvage);

    public static SideBook<BatchRecipesFile> Open(SideStore store) => new(store, Kind);

    /// <summary>After every read: no nulls, names trimmed and without control characters, texts held to their caps, a
    /// recipe without a name dropped, one recipe per name (compared without case, the last kept), at most
    /// <see cref="MaxRecipes"/>, sorted by name.</summary>
    public static void Tidy(BatchRecipesFile f)
    {
        f.Recipes = (f.Recipes ?? []).Where(r => r != null).ToList();
        foreach (var r in f.Recipes)
        {
            r.Name = CleanName(r.Name);
            r.Variations = Cap(r.Variations ?? "", MaxVariations);
            r.Formulas = Cap(r.Formulas ?? "", MaxFormulas);
        }
        f.Recipes = f.Recipes.Where(r => r.Name.Length > 0)
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Last())
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Take(MaxRecipes).ToList();
    }

    /// <summary>A recipe's name as kept: trimmed, without control characters, at most <see cref="MaxName"/> characters.</summary>
    public static string CleanName(string? name)
    {
        var s = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return s.Length <= MaxName ? s : s[..MaxName].TrimEnd();
    }

    static string Cap(string s, int max)
    {
        if (s.Length <= max) return s;
        // never cut a surrogate pair in half
        int n = char.IsHighSurrogate(s[max - 1]) ? max - 1 : max;
        return s[..n];
    }

    /// <summary>The recipe of a name (without case); null when none.</summary>
    public static BatchRecipe? Find(BatchRecipesFile f, string? name)
    {
        string n = CleanName(name);
        return n.Length == 0 ? null : f.Recipes.FirstOrDefault(r => string.Equals(r.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Saves a recipe under its name (inside SideBook.Change): a recipe of the same name is replaced. False when
    /// the name is empty or the file already holds <see cref="MaxRecipes"/> others.</summary>
    public static bool Put(BatchRecipesFile f, string? name, string variations, string formulas)
    {
        string n = CleanName(name);
        if (n.Length == 0) return false;
        var old = Find(f, n);
        if (old == null && f.Recipes.Count >= MaxRecipes) return false;
        if (old != null) f.Recipes.Remove(old);
        f.Recipes.Add(new BatchRecipe { Name = n, Variations = Cap(variations ?? "", MaxVariations), Formulas = Cap(formulas ?? "", MaxFormulas), Extra = old?.Extra });
        Tidy(f);
        return true;
    }

    /// <summary>Deletes the recipe of a name; false when there is none.</summary>
    public static bool Delete(BatchRecipesFile f, string? name) => Find(f, name) is { } r && f.Recipes.Remove(r);

    /// <summary>A file that does not read as a whole: keeps every recipe that reads on its own (and of a recipe with a
    /// broken part, the parts that read).</summary>
    static BatchRecipesFile? Salvage(JsonElement root)
    {
        var f = new BatchRecipesFile();
        if (root.TryGetProperty("schema", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out int schema)) f.Schema = schema;
        if (!root.TryGetProperty("recipes", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (SalvageOne(item) is { } one) f.Recipes.Add(one);
        return f.Recipes.Count > 0 ? f : null;
    }

    static BatchRecipe? SalvageOne(JsonElement item)
    {
        try { return item.Deserialize<BatchRecipe>(SideStore.Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException) { }
        if (item.ValueKind != JsonValueKind.Object) return null;
        var r = new BatchRecipe();
        foreach (var p in item.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.String) continue;
            switch (p.Name)
            {
                case "name": r.Name = p.Value.GetString() ?? ""; break;
                case "variations": r.Variations = p.Value.GetString() ?? ""; break;
                case "formulas": r.Formulas = p.Value.GetString() ?? ""; break;
            }
        }
        return r;
    }
}
