using System.Runtime.CompilerServices;
using Avalonia.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Where the parts meet. The shell's save tells
/// the typo check, and the inputs page names the user's own undo and units keys.</summary>
[Collection("Language")]
public sealed class Round77IntegTests
{
    static string RepoRoot([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>GA-02 wiring: a typo mark made on a load with no file yet is written into typo-checks.json by the shell's
    /// own Save as, at once, with no run or sheet refresh in between.</summary>
    [Fact]
    public async Task The_shells_save_writes_a_mark_made_before_the_load_had_a_file()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        var store = new SideStore(TestHome.NewFolder("r77i-typo-store"));
        shell.Typo.Store = () => store;
        string folder = TestHome.NewFolder("r77i-typo-load");
        string flagged = Path.Combine(folder, "flagged.grtload");
        using (var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0])))
        {
            s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 10);   // one typo flag
            s.Save(flagged);
        }
        Assert.True(shell.OpenPath(flagged));
        shell.StartWhatIf();   // a scratch copy: the same load, with no file of its own
        Assert.True(shell.IsWhatIf);
        Assert.Null(shell.Session!.Path);
        shell.OpenTypo();
        Assert.True(shell.Typo.Unsaved);
        shell.Typo.Mark(Assert.Single(shell.Typo.Open), true);
        shell.Typo.Close();
        Assert.False(File.Exists(store.PathOf(TypoChecks.Name)));   // held with the tab

        string saved = Path.Combine(folder, "saved as.grtload");
        shell.Host = new SaveHost(saved);
        await shell.SaveAsAsync();
        Assert.True(File.Exists(saved));
        Assert.True(File.Exists(store.PathOf(TypoChecks.Name)));   // written by the save, not by a later look
        Assert.False(shell.Typo.Unsaved);
        Assert.Contains(TypoChecks.Open(store).Data.Loads, l => l.Marks.Count == 1);
    }

    /// <summary>W2: the inputs page fills its undo and units tokens with the keys the user has now, in every
    /// language, and never shows a token or the old fixed Ctrl+Z / Ctrl+U.</summary>
    [Fact]
    public void The_inputs_page_names_the_users_own_undo_and_units_keys()
    {
        foreach (var (code, _) in Loc.Languages)
        {
            string body = Loc.Texts(code)["Guide.inputs.Body"];
            Assert.Contains("{{key:undo}}", body);
            Assert.Contains("{{key:units}}", body);
            Assert.DoesNotContain("Ctrl+Z", body);
            Assert.DoesNotContain("Ctrl+U", body);
        }
        Assert.NotNull(KeyMap.Command("undo"));
        Assert.NotNull(KeyMap.Command("units"));
        try
        {
            Loc.Use("en");
            using var shell = TestHome.Shell();
            string undo = shell.KeyHint("undo"), units = shell.KeyHint("units");
            Assert.NotEqual("", undo);
            Assert.NotEqual("", units);
            shell.OpenHelp("inputs");
            Assert.Contains(shell.Learn.Paragraphs, p => p.Contains(undo));
            Assert.Contains(shell.Learn.Paragraphs, p => p.Contains(units));
            shell.Learn.Close();

            shell.SetKeys("units", [new KeyChord(Key.J, true)]);
            string rebound = shell.KeyHint("units");
            Assert.NotEqual(units, rebound);
            Assert.NotEqual("", rebound);
            shell.OpenHelp("inputs");
            Assert.Contains(shell.Learn.Paragraphs, p => p.Contains(rebound));
            Assert.DoesNotContain(shell.Learn.Paragraphs, p => p.Contains("{{") || p.Contains("{key:"));
            shell.Learn.Close();

            shell.SetKeys("undo", []);   // no key at all: the page says so, never the token
            shell.OpenHelp("inputs");
            Assert.Contains(shell.Learn.Paragraphs, p => p.Contains(Loc.T("HelpR77.NoKey")));
            shell.Learn.Close();
            shell.SetKeys("units", null);
            shell.SetKeys("undo", null);
        }
        finally { Loc.Use("en"); }
    }

    /// <summary>GA-01 wiring: the app's start tells of locked profiles too big to seal right after the unlock question.</summary>
    [Fact]
    public void The_start_tells_of_unsealed_profiles_after_the_unlock_question()
    {
        string app = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ogive", "App.axaml.cs"));
        int ask = app.IndexOf("shell.AskProfileUnlock();", StringComparison.Ordinal);
        int tell = app.IndexOf("shell.TellProfilesNotSealed();", StringComparison.Ordinal);
        Assert.True(ask > 0 && tell > ask, "TellProfilesNotSealed follows AskProfileUnlock at the start");
    }

    sealed class SaveHost(string path) : IShellHost
    {
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(path);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) { }
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }
}

/// <summary>Wave A: the shell's start opens the Profiles sheet on locked profiles too big to seal, and does nothing
/// when there are none.</summary>
[Collection("Seal")]
public sealed class Round77IntegProfilesTests
{
    static readonly DateTime Day = new(2026, 12, 9);

    [Fact]
    public void The_shell_opens_the_profiles_sheet_on_a_profile_too_big_to_seal()
    {
        Loc.Use("en");
        var (root, _) = Round67ProfilesTests.ExistingUser("r77i-cap");
        var svc = new ProfileService(root) { Today = () => Day };
        var bob = svc.Create("Bob", new Prefs(), Day);
        Assert.True(svc.SetPassword(bob.Id, "", null, Round67ProfilesTests.Password, out var problem), problem);
        Assert.True(svc.Unseal(bob.Id, Round67ProfilesTests.Password, out problem), problem);
        var small = new ProfileService(root) { Today = () => Day, Cap = 16 };
        Assert.True(small.OverCap(bob.Id));
        var before = ProfileSession.NotSealed;
        try
        {
            using (var quiet = TestHome.Shell())
            {
                quiet.Profiles.Service = () => small;
                quiet.Profiles.InUse = () => "";
                ProfileSession.NotSealed = [];
                quiet.TellProfilesNotSealed();
                Assert.False(quiet.Profiles.IsOpen);   // none found: nothing opens
            }

            using var shell = TestHome.Shell();
            shell.Profiles.Service = () => small;
            shell.Profiles.InUse = () => "";
            ProfileSession.NotSealed = [bob.Id];
            shell.TellProfilesNotSealed();
            Assert.True(shell.Profiles.IsOpen);
            Assert.Equal(Loc.F("Data.Profiles.NotSealedNote0", "Bob"), shell.Profiles.Notice);
            shell.Profiles.Close();
        }
        finally { ProfileSession.NotSealed = before; }
    }
}
