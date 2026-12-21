using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeHands;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>range-hands.json, the voice, keys and cool-down settings. Whatever is on disk, the file
/// opens with settings in range and keys an action may have, the sheet opens and works on it, and a key then set reads
/// back.</summary>
[Collection("Language")]
public class RangeHandsFuzzTests
{
    static byte[] GoodBytes()
    {
        var f = new RangeHandsFile { Schema = RangeHandsStore.Schema, Voice = true, SayStats = false, Rate = RangeHandsStore.Fast, CoolShotS = 90, CoolStringS = 300 };
        RangeHandsStore.SetBindings(f, RangeKeys.With(RangeKeys.Defaults, HandsActions.Prev, "PageUp", HandsMods.Shift));
        return JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
    }

    static void AssertSettings(RangeHandsFile f, string what)
    {
        Assert.True(f.Rate is RangeHandsStore.Slow or 0 or RangeHandsStore.Fast, $"{what}: rate {f.Rate}");
        Assert.InRange(f.CoolShotS, 0, CoolDown.MaxShotS);
        Assert.InRange(f.CoolStringS, 0, CoolDown.MaxStringS);
        Assert.NotNull(f.Keys);
        foreach (var k in f.Keys)
        {
            Assert.True(HandsActions.Known(k.Action), $"{what}: action {k.Action}");
            Assert.Equal(KeyRefusal.None, RangeKeys.Refusal(k.Key, k.Mods));
        }
        Assert.Equal(f.Keys.Count, f.Keys.Select(k => k.Action).Distinct().Count());
        Assert.Equal(f.Keys.Count, f.Keys.Select(k => (k.Key, k.Mods)).Distinct().Count());
    }

    [Fact]
    public void Every_damaged_file_opens_with_settings_in_range_and_a_key_set_reads_back()
    {
        var good = GoodBytes();
        Assert.Contains("\"coolShotS\"", System.Text.Encoding.UTF8.GetString(good));
        int count = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("hands-fuzz"));
            File.WriteAllBytes(store.PathOf(RangeHandsStore.Name), bytes);
            SideBook<RangeHandsFile> book;
            try { book = RangeHandsStore.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertSettings(book.Data, name);
            Assert.True(book.Change(f => RangeHandsStore.SetBindings(f, RangeKeys.With(RangeHandsStore.Bindings(f), HandsActions.Save, "F12")), out var problem), $"{name}: {problem}");
            var back = store.Read(RangeHandsStore.Kind);
            Assert.Equal(SideProblem.None, back.Problem);
            AssertSettings(back.Data, name);
            Assert.Equal(HandsActions.Save, RangeKeys.Resolve(RangeHandsStore.Bindings(back.Data), "F12", HandsMods.None));
            count++;
        }
        Assert.True(count > 40, $"{count} cases");
    }

    [Fact]
    public void Settings_of_the_wrong_kind_are_dropped_one_by_one_and_the_rest_kept()
    {
        var store = new SideStore(TestHome.NewFolder("hands-fuzz-range"));
        File.WriteAllText(store.PathOf(RangeHandsStore.Name), """
            {"schema":1,"voice":"yes","sayShots":false,"rate":1e99,"coolShotS":45,"coolStringS":-9,"keysSet":true,
             "keys":[{"action":"next","key":"F8"},{"action":"undo","key":7},null,{"action":"say","key":"Tab"},{"action":"enter","key":"Return","mods":2}]}
            """);
        var book = RangeHandsStore.Open(store);
        AssertSettings(book.Data, "range");
        Assert.False(book.Data.Voice);
        Assert.False(book.Data.SayShots);
        Assert.Equal((45, 0), (book.Data.CoolShotS, book.Data.CoolStringS));
        Assert.Equal([(HandsActions.Enter, "Enter", HandsMods.Alt), (HandsActions.Next, "F8", HandsMods.None)],
            book.Data.Keys.Select(k => (k.Action, k.Key, k.Mods)));
    }

    [Fact]
    public void The_sheet_opens_and_works_on_every_damaged_file()
    {
        foreach (var (name, bytes) in Corpus.Json(GoodBytes()).Take(30))
        {
            Loc.Use("en");
            var store = new SideStore(TestHome.NewFolder("hands-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(RangeHandsStore.Name), bytes);
            var voice = new FakeVoice();
            var vm = new RangeHandsViewModel { Store = () => store, MakeVoice = () => voice, SayProblem = (_, _) => { }, Say = _ => { } };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.Tab = RangeHandsViewModel.KeysTab;
                vm.SetKey(vm.KeyRows[0]);
                vm.Press("F11", HandsMods.None);
                vm.ToggleTest();
                vm.Press("F11", HandsMods.None);
                if (!vm.ReadOnly) Assert.Equal(Loc.F("RangeHands.TestHit", "F11", vm.KeyRows[0].Title), vm.TestLine);
                vm.Speaking = true;
                vm.TestVoice();
                vm.Tick();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
