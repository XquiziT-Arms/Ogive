using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>batch-recipes.json, the saved batch recipes. Whatever is on disk, the file opens with
/// recipes Ogive keeps (named, unique, held to their caps), a recipe's texts read without throwing, and a recipe then saved
/// reads back.</summary>
public class BatchRecipesFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new BatchRecipesFile { Schema = BatchRecipes.Schema };
        BatchRecipes.Put(f, "Charge ladder", "name,charge [gr]\nlow,40\nhigh,42\n", "per_grain = velocity / charge");
        BatchRecipes.Put(f, "Seating", "seating [in]\n0.2\n0.3\n", "");
        BatchRecipes.Put(f, "Cold day", "temperature [°C]\n-10\n0\n", "margin = maxpressure - pressure\nratio = velocity / pressure");
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertRecipes(BatchRecipesFile f, string what)
    {
        Assert.NotNull(f.Recipes);
        Assert.True(f.Recipes.Count <= BatchRecipes.MaxRecipes, what);
        foreach (var r in f.Recipes)
        {
            Assert.NotNull(r);
            Assert.True(r.Name.Length is > 0 and <= BatchRecipes.MaxName, $"{what}: name '{r.Name}'");
            Assert.Equal(BatchRecipes.CleanName(r.Name), r.Name);
            Assert.NotNull(r.Variations);
            Assert.NotNull(r.Formulas);
            Assert.True(r.Variations.Length <= BatchRecipes.MaxVariations && r.Formulas.Length <= BatchRecipes.MaxFormulas, what);
            // the texts read (well or with problems), never throw
            var v = BatchVariations.Parse(r.Variations, UnitSet.Metric);
            Assert.True(v.Rows.Count <= BatchVariations.MaxRows, what);
            var list = BatchFormula.ParseList(r.Formulas, BatchTable.Names, out var problems);
            Assert.True(list.Count + problems.Count <= BatchFormula.MaxFormulas + 1, what);
        }
        Assert.Equal(f.Recipes.Count, f.Recipes.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_recipes_Ogive_keeps_and_a_saved_one_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"variations\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("batch-recipes-fuzz"));
            File.WriteAllBytes(store.PathOf(BatchRecipes.Name), bytes);
            SideBook<BatchRecipesFile> book;
            try { book = BatchRecipes.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertRecipes(book.Data, name);
            if (book.ReadOnly) { count++; continue; }   // a newer schema: kept as it is, never written over
            Assert.True(book.Change(f => Assert.True(BatchRecipes.Put(f, "after", "charge [gr]\n41\n", "x = velocity * 2") || f.Recipes.Count >= BatchRecipes.MaxRecipes),
                out var problem), $"{name}: {problem}");
            var back = store.Read(BatchRecipes.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertRecipes(back.Data, name);
            if (BatchRecipes.Find(back.Data, "AFTER") is { } mine)
                Assert.Equal(("charge [gr]\n41\n", "x = velocity * 2"), (mine.Variations, mine.Formulas));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Recipes_of_the_wrong_kind_are_dropped_and_the_others_kept()
    {
        var store = new SideStore(TestHome.NewFolder("batch-recipes-fuzz-kind"));
        File.WriteAllText(store.PathOf(BatchRecipes.Name), """
            {"schema":1,"recipes":[
              {"name":"  a\u0001b  ","variations":"charge [gr]\n40\n","formulas":"f = 1"},
              {"name":7,"variations":"x"},
              {"name":"","variations":"x"},
              null,
              "a string",
              {"name":"Kept","variations":["not","text"],"formulas":"g = 2"},
              {"name":"AB","variations":"seating [in]\n0.3\n","formulas":null}
            ]}
            """);
        var book = BatchRecipes.Open(store);
        AssertRecipes(book.Data, "kind");
        Assert.Equal(["AB", "Kept"], book.Data.Recipes.Select(r => r.Name));   // "ab" once, the last kept; sorted
        Assert.Equal("seating [in]\n0.3\n", BatchRecipes.Find(book.Data, "ab")!.Variations);
        Assert.Equal(("", "g = 2"), (BatchRecipes.Find(book.Data, "kept")!.Variations, BatchRecipes.Find(book.Data, "kept")!.Formulas));
    }

    [Fact]
    public void A_huge_file_is_held_to_its_caps()
    {
        var f = new BatchRecipesFile { Schema = BatchRecipes.Schema };
        for (int i = 0; i < BatchRecipes.MaxRecipes + 50; i++)
            f.Recipes.Add(new BatchRecipe { Name = new string('r', 100) + i, Variations = i == 0 ? new string('9', BatchRecipes.MaxVariations + 10) : "", Formulas = i == 1 ? string.Concat(Enumerable.Repeat("😀", BatchRecipes.MaxFormulas)) : "" });
        var store = new SideStore(TestHome.NewFolder("batch-recipes-fuzz-huge"));
        File.WriteAllBytes(store.PathOf(BatchRecipes.Name), JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json));
        var book = BatchRecipes.Open(store);
        AssertRecipes(book.Data, "huge");
        Assert.Single(book.Data.Recipes.Select(r => r.Name).Distinct());   // every name cut to the same 80 characters
        foreach (var r in book.Data.Recipes) Assert.False(r.Formulas.Length > 0 && char.IsHighSurrogate(r.Formulas[^1]));
    }
}
