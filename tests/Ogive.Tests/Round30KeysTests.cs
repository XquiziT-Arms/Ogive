using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Features.Assist;
using Ogive.Features.Cases;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>The words the keyboard fixes added, in every language and as one block at the end of
/// each file; and the names and notes they make, without a window.</summary>
[Collection("Language")]
public sealed partial class Round30KeysTests
{
    internal static readonly string[] Block =
    [
        "Common.RowName", "Keys.ListName", "Keys.ListKeys", "Batch.TableKeys", "Manual.Editing", "Yours.MovedTo",
        "Yours.ChangeKeysNow", "Spreads.SdName", "Cases.WidthBad", "Cases.WidthBadPlain",
    ];

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\b(safe|safer|safely|best|recommend\w*|optimal|optimum|CUP|GRT)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Banned();

    static string LangDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    [Fact]
    public void The_r30_keys_block_is_in_all_27_languages_whole_at_the_end_with_the_same_placeholders()
    {
        var files = Directory.GetFiles(LangDir(), "*.json");
        Assert.Equal(27, files.Length);
        var en = Review170WordsTests.Languages()["en"];
        foreach (var file in files)
        {
            string lang = Path.GetFileNameWithoutExtension(file);
            // the keys in file order: the block is ten keys, unbroken. It was the last ten; since the the later
            // builders' blocks (help, results, data) follow it.
            var keys = Regex.Matches(File.ReadAllText(file), "^  \"([^\"]+)\":", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
            int start = keys.IndexOf(Block[0]);
            Assert.True(start >= 0, $"{lang}: {Block[0]} missing");
            Assert.Equal(Block, keys.Skip(start).Take(Block.Length));
            var texts = Review170WordsTests.Languages()[lang];
            foreach (string k in Block)
            {
                Assert.True(texts.TryGetValue(k, out var v) && v.Trim().Length > 0, $"{lang} {k} missing");
                Assert.Equal(Placeholder().Matches(en[k]).Select(m => m.Value).Order(), Placeholder().Matches(v!).Select(m => m.Value).Order());
                if (lang != "en" && Placeholder().Replace(en[k], "").Count(char.IsLetter) > 3)
                    Assert.True(v != en[k], $"{lang} {k} is still English");
            }
        }
        foreach (string k in Block) Assert.False(Banned().IsMatch(en[k]), $"{k}: {Banned().Match(en[k]).Value}");
    }

    [Fact]
    public void A_width_that_does_not_read_gets_a_note_in_words_and_it_is_said_once_the_box_is_left()
    {
        Loc.Use("en");
        var said = new List<string>();
        var vm = new CasesViewModel { Say = said.Add };
        vm.SayWidthBad();
        Assert.Empty(said);                                      // nothing typed: nothing said
        vm.WidthText = "abc";
        Assert.True(vm.WidthBad);
        Assert.Equal(Loc.T("Cases.WidthBadPlain"), vm.WidthNote); // no data yet: no width to show as an example
        vm.WidthHint = "0.2";
        vm.SortUnit = "gr";
        Assert.Equal("Not a number. Type a width such as 0.2 gr, or leave the box empty.", vm.WidthNote);
        vm.SayWidthBad();
        Assert.Equal([vm.WidthNote], said);
        vm.WidthText = "0.3";
        Assert.Equal("", vm.WidthNote);
        vm.SayWidthBad();
        Assert.Single(said);
    }

    [Fact]
    public void Manual_row_buttons_and_the_temperature_boxes_have_names_of_their_own()
    {
        Loc.Use("en");
        var line = new ManualLine("1", "Made-up manual", "N140", "41.0 gr", "", "", "", "", "", "", "", true, "");
        Assert.Equal("Made-up manual, N140, 41.0 gr", line.Named);
        Assert.Equal("Change this published load: Made-up manual, N140, 41.0 gr", line.EditName);
        Assert.Equal("Delete this published load: Made-up manual, N140, 41.0 gr", line.DeleteName);
        Assert.Equal("Made-up manual", new ManualLine("2", "Made-up manual", "—", "", "", "", "", "", "", "", "", true, "").Named);

        var temp = new TempCoeffViewModel();
        string[] names = [temp.ColdTempName, temp.ColdVName, temp.NormalVName, temp.HotTempName, temp.HotVName];
        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.Equal("Hot: Temperature", temp.HotTempName);
        Assert.Equal("Hot: Velocity", temp.HotVName);
    }
}
