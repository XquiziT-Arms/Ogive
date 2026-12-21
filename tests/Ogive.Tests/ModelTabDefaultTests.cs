using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>"Model applies to" starts on This tab only. A file written before that (it always
/// holds "ModelPerTab": false) moves to This tab only too; only All load tabs, chosen again, is written.</summary>
public sealed class ModelTabDefaultTests
{
    [Fact]
    public void The_default_is_This_tab_only()
    {
        Assert.True(new Prefs().ModelPerTab);
        using var shell = TestHome.Shell();
        Assert.True(shell.ModelPerTab);
        Assert.False(shell.ModelAllTabs);
    }

    [Fact]
    public void An_older_file_with_ModelPerTab_false_gives_This_tab_only()
    {
        string file = Path.Combine(TestHome.NewFolder("old-prefs"), "prefs.json");
        File.WriteAllText(file, """{"Theme":"light","ModelPerTab":false}""");
        var prefs = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, prefs.Problem);
        Assert.True(prefs.ModelPerTab);
        Assert.Equal("light", prefs.Theme);
        prefs.Save(file);
        Assert.DoesNotContain("ModelPerTab", File.ReadAllText(file));
        Assert.True(Prefs.Load(file).ModelPerTab);
    }

    [Fact]
    public void All_load_tabs_survives_a_save_and_reload()
    {
        string file = Path.Combine(TestHome.NewFolder("all-prefs"), "prefs.json");
        var prefs = new Prefs { ModelPerTab = false };
        prefs.Save(file);
        Assert.False(Prefs.Load(file).ModelPerTab);
        var again = Prefs.Load(file);
        again.ModelPerTab = true;
        again.Save(file);
        Assert.True(Prefs.Load(file).ModelPerTab);
    }

    [Fact]
    public void A_load_saved_in_Kolbes_model_opens_in_it_next_to_two_Gordons_tabs_and_switching_changes_only_it()
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[2]));
        LoadModel.WriteQuiet(doc, new ModelChoice(InteriorModel.Bnp1, false, 1, true));
        string third = Path.Combine(TestHome.NewFolder("kolbe-third"), "load.grtload");
        GrtLoadFile.Save(doc, third);

        using var shell = TestHome.Shell();   // no choice made: the default
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[1])));
        Assert.True(shell.OpenPath(third));
        Assert.Equal(InteriorModel.Grt, shell.Tabs[0].Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[1].Session.Settings.Model);
        Assert.Equal(InteriorModel.Bnp1, shell.Tabs[2].Session.Settings.Model);
        Assert.True(shell.Bnp1);   // the panel shows the tab in front

        shell.Bnp1 = false;   // the switch on the third tab
        Assert.Equal(InteriorModel.Grt, shell.Tabs[2].Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[0].Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[1].Session.Settings.Model);
        shell.Bnp1 = true;
        Assert.Equal(InteriorModel.Bnp1, shell.Tabs[2].Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[0].Session.Settings.Model);
        Assert.Equal(InteriorModel.Grt, shell.Tabs[1].Session.Settings.Model);
    }
}
