using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Profiles;
using Xunit;

namespace Ogive.Tests;

/// <summary>The should-fix findings that change what Ogive does (S1–S3, S6–S8); M1 is in the UI tests
/// (Review1310UiTests) and M2, S4 and S5 in Review1310ReleaseTests.</summary>
[Collection("Seal")]
public sealed class Review1310Tests
{
    static readonly DateTime Day = new(2026, 12, 9);

    static string LangFolder()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) return Path.Combine(d.FullName, "src", "Ogive", "Lang");
        throw new DirectoryNotFoundException("src/Ogive/Lang");
    }

    static Dictionary<string, Dictionary<string, string>> Langs() =>
        Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f),
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!);

    /// <summary>A profile "Bob" with a password, opened (its plain folder is on disk, as while in use).</summary>
    static (string Root, ProfileService Svc, ProfileEntry Bob) OpenLockedBob(string name)
    {
        var (root, _) = Round67ProfilesTests.ExistingUser(name);
        var svc = new ProfileService(root) { Today = () => Day };
        var bob = svc.Create("Bob", new Prefs(), Day);
        Assert.True(Rifles.Open(new SideStore(svc.FolderOf(bob.Id))).Change(f => f.Rifles.Add(new Rifle { Id = "r", Name = "Bob's rifle" }), out _));
        Assert.True(svc.SetPassword(bob.Id, "", null, Round67ProfilesTests.Password, out var problem), problem);
        Assert.True(svc.Unseal(bob.Id, Round67ProfilesTests.Password, out problem), problem);
        Assert.True(Directory.Exists(svc.FolderOf(bob.Id)));
        return (root, svc, bob);
    }

    // ── S1: a locked profile over the cap ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void S1_deleting_a_locked_profile_too_big_to_seal_says_too_big_and_changes_nothing()
    {
        var (root, svc, bob) = OpenLockedBob("r1310-s1");
        var small = new ProfileService(root) { Today = () => Day, Cap = 16 };
        var before = Round67ProfilesTests.Snapshot(root);
        Assert.False(small.Delete(bob.Id, "", Round67ProfilesTests.Password, out var problem));
        Assert.Equal("Profiles.Problem.TooBig", problem);   // not "could not be written"
        Assert.Equal(before, Round67ProfilesTests.Snapshot(root));
        Assert.Contains(small.List(""), p => p.Id == bob.Id);
        Assert.Empty(small.Deleted());
        // a wrong password is still said as one
        Assert.False(small.Delete(bob.Id, "", "wrong password", out problem));
        Assert.NotEqual("Profiles.Problem.TooBig", problem);
        // under the cap it is deleted as before, kept sealed for bringing back
        Assert.True(svc.Delete(bob.Id, "", Round67ProfilesTests.Password, out problem), problem);
        Assert.Single(svc.Deleted());
        Assert.True(svc.Deleted()[0].Locked);
    }

    // ── S2: "Locked" is not shown while the files are open ───────────────────────────────────────────────────────

    [Fact]
    public void S2_a_locked_profile_whose_seal_failed_for_another_reason_is_not_called_locked()
    {
        Loc.Use("en");
        var (_, svc, bob) = OpenLockedBob("r1310-s2");
        string key = Path.Combine(svc.FolderOf(bob.Id), ProfileService.KeyFile), aside = key + ".aside";
        File.Move(key, aside);   // no key beside the folder: no seal can take it, whatever its size
        try
        {
            Assert.False(svc.Seal(bob.Id));
            Assert.True(Directory.Exists(svc.FolderOf(bob.Id)));
            Assert.False(svc.OverCap(bob.Id));
            var info = svc.List("").Single(p => p.Id == bob.Id);
            Assert.True(info.NotSealed);
            Assert.False(info.TooBig);
            Assert.False(svc.List(bob.Id).Single(p => p.Id == bob.Id).NotSealed);   // in use: open by design
            Assert.Equal([bob.Id], svc.Start(null).NotSealed);   // a start that cannot seal it says so

            var vm = new ProfilesViewModel { Service = () => svc, InUse = () => "" };
            Assert.True(vm.TellNotSealed([bob.Id]));
            var row = vm.Rows.Single(r => r.Id == bob.Id);
            Assert.True(row.NotSealed);
            Assert.False(row.Sealed);
            Assert.Contains(Loc.T("Data.Profiles.NotSealedOther"), row.Detail.Split(" · "));
            Assert.DoesNotContain(Loc.T("Profiles.Locked"), row.Detail.Split(" · "));
            Assert.DoesNotContain(Loc.T("Data.Profiles.NotSealed"), row.Detail.Split(" · "));   // not "over 1 GB"
            Assert.Equal(Loc.F("Data.Profiles.NotSealedNoteOther0", "Bob"), vm.Notice);
        }
        finally { if (File.Exists(aside)) File.Move(aside, key); }

        // with its key back it seals, and reads as locked again
        Assert.True(svc.Seal(bob.Id));
        Assert.False(svc.List("").Single(p => p.Id == bob.Id).NotSealed);
        var again = new ProfilesViewModel { Service = () => svc, InUse = () => "" };
        again.Open();
        Assert.True(again.Rows.Single(r => r.Id == bob.Id).Sealed);
        Assert.Equal("", again.Notice);
    }

    [Fact]
    public void S2_the_new_not_sealed_words_are_in_every_language()
    {
        var langs = Langs();
        var en = langs["en"];
        foreach (var (lang, words) in langs)
            foreach (var k in new[] { "Data.Profiles.NotSealedOther", "Data.Profiles.NotSealedNoteOther0" })
            {
                Assert.True(words.TryGetValue(k, out var text) && text.Length > 0, $"{lang}: {k}");
                if (lang != "en") Assert.NotEqual(en[k], text);
                Assert.DoesNotContain("1 GB", text);   // these are the other reasons, not the size
            }
        foreach (var (lang, words) in langs) Assert.Contains("{0}", words["Data.Profiles.NotSealedNoteOther0"]);
    }

    // ── S3: a new load does not take another load's typo marks ───────────────────────────────────────────────────

    [Fact]
    public void S3_a_new_load_like_another_that_is_still_there_does_not_take_its_typo_marks()
    {
        string home = TestHome.NewFolder("r1310-s3");
        string first = Round67ProfilesTests.SaveLoad(Path.Combine(home, "A"), "same name");
        string second = Round67ProfilesTests.SaveLoad(Path.Combine(home, "B"), "same name");   // same caliber, bullet, powder, file name
        var a = LoadLinks.Of(first, LoadLinks.Read(first)!);
        var b = LoadLinks.Of(second, LoadLinks.Read(second)!);
        Assert.Equal(LoadLinks.FingerprintOf(a), LoadLinks.FingerprintOf(b));
        var f = new TypoChecksFile();
        f.Loads.Add(new TypoLoadChecks { Load = a, Marks = [new TypoMark { Kind = "k", Section = "s", Name = "n", Stamp = "1", Date = "2026-12-09" }] });

        Assert.Null(TypoChecks.LoadOf(f, b));   // the first is still where it was: its marks stay its own
        Assert.Empty(TypoChecks.MarksOf(f, b));
        Assert.Same(f.Loads[0], TypoChecks.LoadOf(f, a));
        // moved away (no longer at its path), it is found again by what it is, as before
        File.Delete(first);
        Assert.Same(f.Loads[0], TypoChecks.LoadOf(f, b));
    }

    // ── S6: the shot-group mean radius is named after the sheet that shows it ───────────────────────────────────

    [Fact]
    public void S6_the_second_mean_radius_is_named_after_the_shot_group_sheet_in_every_language()
    {
        // GMP's shot-group window shows no mean radius; Ogive's shot-group sheet shows this very figure (Group.MeanRadius)
        string[] window = ["venster", "okno", "vindue", "fenster", "παράθυρο", "ventana", "ikkuna", "fenêtre", "prozor", "ablak", "finestra",
            "ウィンドウ", "창", "vindu", "janela", "fereastr", "окно", "вікно", "fönst", "窗口", "window"];
        foreach (var (lang, words) in Langs())
        {
            string label = words["Numbers.GroupStats.FigWindowMeanRadius"], note = words["Numbers.GroupStats.CentreNote"];
            Assert.StartsWith(words["Group.MeanRadius"].Replace("\u00AD", ""), label);
            foreach (var w in window)
            {
                Assert.DoesNotContain(w, label, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(w, note, StringComparison.OrdinalIgnoreCase);
            }
        }
        Assert.Equal("Mean radius (shot-group sheet)", Langs()["en"]["Numbers.GroupStats.FigWindowMeanRadius"]);
        // review N4: el's live note had kept "flyer" (the el-12 fix went into the old GroupStats.CentreNote)
        Assert.DoesNotContain("flyer", Langs()["el"]["Numbers.GroupStats.CentreNote"]);
        Assert.Contains("αποκλίνουσες βολές", Langs()["el"]["Numbers.GroupStats.CentreNote"]);
    }

    // ── S8: words that said the wrong thing ─────────────────────────────────────────────────────────────────────

    /// <summary>The tile title keys of each Library section, in the order the tiles show (W1, W2).</summary>
    static readonly (string Section, string[] Titles)[] SectionTitles =
    [
        ("Records", ["Entries.YourEntries", "Find.Title", "YourData.Title", "Insights.Title", "Season.Title", "DbChange.Title"]),
        ("Components", ["Brass.Title", "Cases.Title", "Bullets.Title", "Lots.Title", "Stock.Title", "Cast.Title"]),
        ("Gear", ["Rifles.Title", "Handguns.Title", "Optics.Title", "Suppressor.Title", "Equip.Title"]),
        ("Range", ["RangeDay.Title", "Weather.Title", "RangeHands.Title", "Workup.Title", "Match.Title", "Checklists.Title", "Paper.Title"]),
        ("Model", ["BarrelPlan.Title", "Second.Title", "Manual.Title", "Wildcat.Title"]),
        ("Setup", ["MoveIn.Title", "Transfer.Title", "Profiles.Title", "Privacy.Title", "Access.Title", "Lessons.Title"]),
    ];

    [Fact]
    public void S8_W1_W2_each_section_line_lists_its_tiles_by_their_own_titles_in_every_language()
    {
        // the title keys are the tiles' own (the XAML shows each tile's title with them)
        string xaml = File.ReadAllText(Path.Combine(LangFolder(), "..", "Features", "Library", "LibraryView.axaml"));
        foreach (var (_, titles) in SectionTitles)
            foreach (var t in titles) Assert.Contains($"FontWeight=\"SemiBold\" Text=\"{{l:T {t}}}\"", xaml);
        foreach (var (lang, words) in Langs())
        {
            string sep = lang is "ja" or "zh" ? "、" : ", ";
            foreach (var (section, titles) in SectionTitles)
            {
                var items = words[$"Library.Sect.{section}.Inside"].Split(sep);
                Assert.Equal(titles.Length, items.Length);
                for (int i = 0; i < titles.Length; i++)
                {
                    string title = words[titles[i]];
                    // the same title; only its first letter may go small inside the list
                    Assert.True(items[i] == title || (i > 0 && items[i] == char.ToLowerInvariant(title[0]) + title[1..]), $"{lang} {section}: '{items[i]}' is not '{title}'");
                }
            }
            // W1: the Model line names the tile that compares with the published manuals
            Assert.Contains(words["Manual.Title"][1..], words["Library.Sect.Model.Inside"]);
        }
    }

    [Theory]
    [InlineData("fr", "Bullets.LandsFrom", "relevées le", "relevés le")]
    [InlineData("fr", "Bullets.JumpNeedsCbto", "ont été mesurées", "ont été mesurés ")]
    [InlineData("it", "Bullets.LandsFrom", "registrati il", "registrata il")]
    [InlineData("it", "Bullets.JumpNeedsCbto", "stati misurati", "stati misurata")]
    [InlineData("pt", "Bullets.LandsFrom", "registados em", "registado em")]
    [InlineData("pt", "Bullets.JumpNeedsCbto", "foram medidos", "foram medido ")]
    [InlineData("pt-br", "Bullets.LandsFrom", "registradas em", "registrado em")]
    [InlineData("el", "Bullets.LandsFrom", "καταγράφηκαν", "καταγράφηκε ")]
    [InlineData("ro", "Bullets.LandsFrom", "înregistrate", "înregistrat ")]
    public void S8_W3_the_lands_words_agree_with_the_plural_noun(string lang, string key, string now, string was)
    {
        string text = Langs()[lang][key];
        Assert.Contains(now, text);
        Assert.DoesNotContain(was, text);
    }
}
