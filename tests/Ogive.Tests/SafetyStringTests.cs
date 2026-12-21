using Ogive.Core;

namespace Ogive.Tests;

/// <summary>The texts that carry a safety meaning, in every language: the wordings the final review found to read
/// weaker than the English stay out, and (each text with its back-translation, for a native
/// speaker to check) lists what the app really shows.</summary>
[Collection("Language")]
public class SafetyStringTests
{
    public static readonly string[] Keys =
    [
        "About.ASimulationIsNotLoad", "BurnRate.ASimulationNotLoadData", "Canvas.LessPowder", "Canvas.MorePowder",
        "Canvas.Limit", "Canvas.NearTheLimit", "Canvas.NoPressureLimitSet", "Canvas.OfLimit",
        "Canvas.OverTheLimit", "Canvas.SimulationNotLoadDataStart", "Canvas.Spoken.Pressure", "Canvas.StraightWallCasesOnlyUnlock",
        "Canvas.WithinTheLimit", "Canvas.AtTheLimit", "Canvas.PastTheLimit", "Canvas.PastTheLimitTip",
        "Canvas.NearTheLimitTip", "Canvas.PastTheLimitNote", "Canvas.HighNodesTip", "Canvas.PercentOfLimit",
        "Canvas.ToReachItCaps", "Canvas.ReadItsWarningToUnlock", "Entries.TheseValuesFeedASimulation", "Entry.Note.caliber",
        "Fields.PressureLimit", "Jump.APrimerJumpLowersThe", "Jump.ItIsForTheCase", "Jump.ThePrimerAloneCanPush",
        "Jump.ThePrimerJumpIsMeant", "Jump.UseItAnywayAndUnlock", "Ladder.CsvHeader", "Ladder.EachStepIsASimulation",
        "Ladder.EveryStepOfThisLadder", "Ladder.NearTheLimit", "Ladder.NoLimit", "Ladder.NoLimitSet",
        "Ladder.OfLimitCaps", "Ladder.OfPressureLimit", "Ladder.OverTheLimit", "Ladder.ThisCartridgeHasNoPressure",
        "Ladder.WithinTheLimit", "Ladder.StepsUnderTheLimitCaps", "Ladder.CrossesBetween", "Ladder.NoStepReachesTheLimit",
        "Ladder.OverLimitTitle", "Ladder.OverLimitText", "Ladder.SetItAnyway", "Ladder.LimitValue",
        "Ladder.ApplyToTheLoad", "Ladder.StepsOverTheLimit", "Ladder.TheLadderChanged", "Library.OgiveSimulatesItDoesNot",
        "Shell.EitherWayThisIsA", "Shell.PrimerJumpUnlockedItLowers", "Shell.ReadItsWarningFirstStraight", "Shell.ThePrimerJumpIsUnlocked",
        "Shell.UnlockThePrimerJump", "Sim.PeakPressureIsAtOr", "Sim.PeakPressureIsWithin10", "Sim.TheBulletDidNotLeave",
        "Sim.TheChargeDoesNotFit", "Sim.TheSimulationDidNotProduce", "Sim.ThisPowderIsFasterThan", "Explain.Note",
        "Explain.ModelChanged", "Sense.OverThroughout", "Sense.ReachesTheLimitNear", "Sense.UnderTheLimitFromTo",
        "Sense.NearTheLimitAt", "Sense.Note", "Card.Stamp", "Card.PressureLimitCaps",
        "Card.TheCartridgesLimit", "Tour.IUnderstand", "BurnRate.StartingValueFittedToHodgdons", "BurnRate.StartingValueFittedToVihtavuoris",
        "Fields.BurnLimitZ1", "Fields.BurnLimitZ2", "Fields.BurntFractionSecondLimit", "Fields.BurntFractionWhereTheBurn",
        "Jump.PrimerJump", "Ladder.StepSpoken", "Card.Detail", "Canvas.ChristopherLongsOptimalBarrelTimes",
        "Canvas.TheShotStartsAbove10", "Sim.SomeInputsAreMissingOr", "Sense.NoTemperatureData", "Fields.TheCartridgesMaximumAllowedPressure",
        "Canvas.ThisLoadCantBeSimulated", "Library.NoDatabaseFoundPutYour", "Synth.RepWarnTitle", "Synth.RepWarnText",
        "Canvas.Caution",
    ];

    public static TheoryData<string> Codes => new(Loc.Languages.Select(l => l.Code).Where(c => c != "en"));

    static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Ogive.sln"))) return dir.FullName;
        throw new InvalidOperationException("no Ogive.sln above the tests");
    }

    static readonly Lazy<string> Sheet = new(() => File.ReadAllText(Path.Combine(Root(), "docs", "safety-strings.md")));

    [Theory]
    [MemberData(nameof(Codes))]
    public void The_checked_in_table_shows_each_safety_text_as_the_app_has_it(string code)
    {
        var texts = Loc.Texts(code);
        foreach (var key in Keys)
        {
            Assert.True(texts.ContainsKey(key), $"{code} lacks {key}");
            string row = $"| {code} | {texts[key].Replace("|", "\\|").Replace("\n", " ")} | ";
            Assert.True(Sheet.Value.Contains(row, StringComparison.Ordinal), $"docs/safety-strings.md: {code} {key} is not the app's text");
        }
        Assert.Contains("## `Sim.PeakPressureIsWithin10`", Sheet.Value);
    }

    /// <summary>"Within 10 % of the limit" must not read as "at most 10 % of the limit" .</summary>
    [Theory]
    [InlineData("ja", "の 10% 以内")]
    [InlineData("ko", "의 10% 이내")]
    [InlineData("zh", "的 10% 以内")]
    [InlineData("zh", "10% 以内")]
    [InlineData("cs", "do 10 %")]
    [InlineData("sk", "do 10 %")]
    [InlineData("hr", "unutar 10 %")]
    [InlineData("sl", "znotraj 10 %")]
    [InlineData("pl", "w granicach 10 %")]
    [InlineData("hu", "10 %-án belül")]
    [InlineData("it", "entro 10 %")]
    [InlineData("el", "εντός 10 %")]
    public void Near_the_limit_does_not_read_as_a_tenth_of_the_limit(string code, string wrong)
    {
        var texts = Loc.Texts(code);
        Assert.DoesNotContain(wrong, texts["Sim.PeakPressureIsWithin10"]);
        Assert.DoesNotContain(wrong, texts["Canvas.NearTheLimitTip"]);
    }

    [Fact]
    public void The_reviews_other_wordings_stay_out()
    {
        var fi = Loc.Texts("fi");
        Assert.Equal("Paineraja", fi["Fields.PressureLimit"]);
        Assert.DoesNotContain(fi.Values, v => v.Contains("painoraja", StringComparison.OrdinalIgnoreCase));
        foreach (var code in new[] { "ru", "uk" })
            foreach (var key in new[] { "Canvas.WithinTheLimit", "Ladder.WithinTheLimit" })
                Assert.DoesNotContain("норм", Loc.Texts(code)[key], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Loc.Texts("cs").Values, v => v.Contains("jen v nouzi"));
        Assert.DoesNotContain(Loc.Texts("ro").Values, v => v.Contains("o dată de încărcare"));
        Assert.DoesNotContain(Loc.Texts("de").Values, v => v.Contains("steigern Sie sich"));
        Assert.DoesNotContain(Loc.Texts("el").Values, v => v.Contains("primer jump", StringComparison.OrdinalIgnoreCase));
        // a description of where the node lies, not an order to add powder
        Assert.Equal("火薬量 多め", Loc.Texts("ja")["Canvas.MorePowder"]);
        Assert.Equal("화약 더 많음", Loc.Texts("ko")["Canvas.MorePowder"]);
        Assert.Equal("药量更多", Loc.Texts("zh")["Canvas.MorePowder"]);
        // "no limit set" is "nobody entered one", never "unlimited"
        Assert.Equal("kein Limit eingetragen", Loc.Texts("de")["Ladder.NoLimitSet"]);
        Assert.DoesNotContain("Sin límite", Loc.Texts("es")["Canvas.NoPressureLimitSet"]);
        Assert.DoesNotContain("Sem limite", Loc.Texts("pt")["Canvas.NoPressureLimitSet"]);
    }

    /// <summary>The primer-jump test seats the bullet at the lands: each file's lands word, never the grooves or the
    /// rifling (da "trækkene", and fr, it and ro).</summary>
    [Theory]
    [InlineData("da", "Jump.ItIsForTheCase", "felterne", "trækkene")]
    [InlineData("fr", "Jump.ItIsForTheCase", "cloisons", "champs")]
    [InlineData("it", "Jump.ItIsForTheCase", "pieni", "rigatura")]
    [InlineData("ro", "Jump.ItIsForTheCase", "câmpuri", "ghinturi")]
    [InlineData("fr", "Jump.ThePrimerAloneCanPush", "cloisons", "champs")]
    [InlineData("it", "Jump.ThePrimerAloneCanPush", "pieni", "rigatura")]
    [InlineData("ro", "Jump.ThePrimerAloneCanPush", "câmpuri", "ghinturi")]
    public void The_primer_jump_texts_name_the_lands(string code, string key, string lands, string wrong)
    {
        Assert.Contains(lands, Loc.Texts(code)[key], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(wrong, Loc.Texts(code)[key], StringComparison.OrdinalIgnoreCase);
    }
}
