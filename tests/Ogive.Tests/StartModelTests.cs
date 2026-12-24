using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Ogive always starts in Gordon's model with Compare off. The two switches are
/// neither written nor read; Kolbe's heat loss and covolume and "This tab only" are kept.</summary>
public sealed class StartModelTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static ShellViewModel Start(Prefs prefs)
    {
        TestHome.Scope();
        return new(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
    }

    [Fact]
    public void A_file_an_older_Ogive_wrote_with_Kolbe_and_Compare_on_starts_in_Gordons()
    {
        string file = Path.Combine(TestHome.NewFolder("start-old"), "prefs.json");
        File.WriteAllText(file, """{"Theme":"light","Bnp1Model":true,"Bnp1HeatLoss":0.5,"Bnp1Covolume":false,"CompareGordon":true,"ModelPerTab":true}""");
        var prefs = Prefs.Load(file);
        Assert.Equal(PrefsProblem.None, prefs.Problem);
        Assert.False(prefs.Bnp1Model);
        Assert.False(prefs.CompareGordon);
        Assert.Equal("light", prefs.Theme);
        Assert.Equal(0.5, prefs.Bnp1HeatLoss);
        Assert.False(prefs.Bnp1Covolume);
        Assert.True(prefs.ModelPerTab);
        using var shell = Start(prefs);
        Assert.False(shell.Bnp1);
        Assert.Equal(InteriorModel.Grt, shell.Settings.Model);
        Assert.False(shell.Settings.CompareGrt);
    }

    [Fact]
    public void The_model_of_a_session_is_not_written_and_the_next_start_is_Gordons_with_Kolbes_options_kept()
    {
        string file = Path.Combine(TestHome.NewFolder("start-next"), "prefs.json");
        new Prefs { Bnp1Model = true, CompareGordon = true, Bnp1HeatLoss = 0.25, Bnp1Covolume = false }.Save(file);
        var json = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.False(json.ContainsKey("Bnp1Model"));
        Assert.False(json.ContainsKey("CompareGordon"));
        Assert.True(json.ContainsKey("Bnp1HeatLoss"));
        var next = Prefs.Load(file);
        using var shell = Start(next);
        Assert.False(shell.Bnp1);
        shell.Bnp1 = true;   // the options are there when Kolbe's is chosen again
        Assert.Equal(InteriorModel.Bnp1, shell.Settings.Model);
        Assert.Equal(0.25, shell.Settings.Bnp1HeatLoss);
        Assert.False(shell.Settings.Bnp1Covolume);
        Assert.False(shell.Settings.CompareGrt);
    }

    [Fact]
    public void A_new_profile_and_a_move_file_do_not_carry_the_model()
    {
        var start = ProfileService.StartPrefs(new Prefs { Bnp1Model = true, CompareGordon = true, Bnp1HeatLoss = 0.5 });
        Assert.False(start.Bnp1Model);
        Assert.False(start.CompareGordon);
        Assert.Equal(0.5, start.Bnp1HeatLoss);
        Assert.DoesNotContain("Bnp1Model", MoveFile.TravellingSettings);
        Assert.DoesNotContain("CompareGordon", MoveFile.TravellingSettings);
        Assert.Contains("Bnp1HeatLoss", MoveFile.TravellingSettings);
    }

    [Fact]
    public void The_command_line_runs_Gordons_model_whatever_the_settings_say_and_Kolbes_when_asked()
    {
        string dir = TestHome.NewFolder("start-cli");
        string load = Path.Combine(dir, "a.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), load);
        (int Code, string Error, string Output) Run(params string[] more)
        {
            var error = new StringWriter();
            var output = new StringWriter();
            int code = BatchCli.Run(["--run", load, "--out", "-", "--units", "metric", .. more], error, output, null,
                new SideStore(TestHome.NewFolder("start-cli-store")), new Prefs { Bnp1Model = true }, Ct);
            return (code, error.ToString(), output.ToString());
        }
        string Speed(string output) => output.Split("\r\n")[2].Split(',')[6];   // Model and limit columns first
        string Want(bool kolbe) => Interior.Run(XDocument.Load(load), new EngineModel().Build(kolbe, 1, true)).MuzzleVelocity.ToString("F1", CultureInfo.InvariantCulture);

        var plain = Run();
        Assert.True(plain.Code == BatchCli.Exit.AllRan, plain.Error);
        Assert.Equal(Want(false), Speed(plain.Output));
        Assert.Equal(plain.Output, Run("--model", "Gordon").Output);
        var kolbe = Run("--model", "kolbe");
        Assert.True(kolbe.Code == BatchCli.Exit.AllRan, kolbe.Error);
        Assert.Equal(Want(true), Speed(kolbe.Output));
        Assert.NotEqual(Speed(plain.Output), Speed(kolbe.Output));

        Assert.Equal(Loc.T("W79Model.GordonsModel"), plain.Output.Split("\r\n")[2].Split(',')[3]);
        Assert.Equal(Loc.T("Sim.Bnp1Model"), kolbe.Output.Split("\r\n")[2].Split(',')[3]);

        var wrong = Run("--model", "quickload");
        Assert.Equal(BatchCli.Exit.Usage, wrong.Code);
        Assert.Contains(Loc.F("Batch.Cli.BadModel", "quickload"), wrong.Error);
        Assert.Equal("", wrong.Output);
    }

    /// <summary>(4): --model, when given, is the model of every load, a load that Ogive saved with its
    /// own model included; without --model such a load runs in its own model (This tab only), and the file names it.</summary>
    [Fact]
    public void The_command_line_model_wins_over_a_load_saved_with_its_own_model()
    {
        string dir = TestHome.NewFolder("start-cli-own");
        string load = Path.Combine(dir, "own.grtload");
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        LoadModel.WriteQuiet(doc, new ModelChoice(InteriorModel.Bnp1, false, 1, true));
        GrtLoadFile.Write(doc.Snapshot(), load);
        (int Code, string Error, string[] Cells) Run(params string[] more)
        {
            var error = new StringWriter();
            var output = new StringWriter();
            int code = BatchCli.Run(["--run", load, "--out", "-", "--units", "metric", .. more], error, output, null,
                new SideStore(TestHome.NewFolder("start-cli-own-store")), new Prefs { ModelPerTab = true }, Ct);
            var lines = output.ToString().Split("\r\n");
            return (code, error.ToString(), lines.Length > 2 ? lines[2].Split(',') : []);
        }
        string Want(bool kolbe) => Interior.Run(XDocument.Load(load), new EngineModel().Build(kolbe, 1, true)).MuzzleVelocity.ToString("F1", CultureInfo.InvariantCulture);

        var own = Run();
        Assert.True(own.Code == BatchCli.Exit.AllRan, own.Error);
        Assert.Equal(Loc.T("Sim.Bnp1Model"), own.Cells[3]);
        Assert.Equal(Want(true), own.Cells[6]);
        var gordon = Run("--model", "gordon");
        Assert.True(gordon.Code == BatchCli.Exit.AllRan, gordon.Error);
        Assert.Equal(Loc.T("W79Model.GordonsModel"), gordon.Cells[3]);
        Assert.Equal(Want(false), gordon.Cells[6]);
        Assert.NotEqual(own.Cells[6], gordon.Cells[6]);
        Assert.Equal(Loc.T("Sim.Bnp1Model"), Run("--model", "kolbe").Cells[3]);
    }
}
