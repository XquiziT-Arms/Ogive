using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Features.Profiles;
using Ogive.Features.YourData;
using Xunit;

namespace Ogive.Tests;

/// <summary>Every password box masks what it tells a screen reader and refuses a value from it
/// (K3); a sheet opened to unlock a profile puts the keys in its password box and says why, and a wrong password puts
/// them back there (K4); Enter in the new profile's name makes it (K11).</summary>
public sealed class Round76ProfilesUiTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    const string Password = "correct horse battery";

    static Control? Focused(Window w) => w.FocusManager!.GetFocusedElement() as Control;

    static void Wait(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.True(task.IsCompleted, "the command did not finish");
        task.GetAwaiter().GetResult();
        FocusTests.Settle();
    }

    static (ProfileService Svc, string Bob) LockedBob(string name)
    {
        var svc = new ProfileService(TestHome.NewFolder(name));
        var bob = svc.Create("Bob", new Prefs(), DateTime.Today);
        Assert.True(svc.SetPassword(bob.Id, "", null, Password, out var p), p);
        return (svc, bob.Id);
    }

    static List<PasswordBox> Boxes(Control view) => view.GetLogicalDescendants().OfType<PasswordBox>().ToList();

    /// <summary>No box in the view shows dots without being a <see cref="PasswordBox"/>.</summary>
    static void NoPlainPasswordBox(Control view) =>
        Assert.DoesNotContain(view.GetLogicalDescendants().OfType<TextBox>(), t => t.PasswordChar != '\0' && t is not PasswordBox);

    static void AssertMasks(Window window, PasswordBox box, string typed)
    {
        box.Focus(NavigationMethod.Tab);
        FocusTests.Settle();
        box.Text = "";
        window.KeyTextInput(typed);
        FocusTests.Settle();
        Assert.Equal(typed, box.Text);
        var peer = ControlAutomationPeer.CreatePeerForElement(box);
        Assert.Equal(AutomationControlType.Edit, peer.GetAutomationControlType());
        Assert.Equal(nameof(PasswordBox), peer.GetClassName());
        Assert.DoesNotContain(typed, peer.GetName() ?? "");
        var value = Assert.IsAssignableFrom<IValueProvider>(peer);
        Assert.Equal(new string('•', typed.Length), value.Value);
        Assert.DoesNotContain(typed[..4], value.Value);
        value.SetValue("set from outside");
        Assert.Equal(typed, box.Text);   // refused
        Assert.Equal(TextInputContentType.Password, TextInputOptions.GetContentType(box));
        Assert.True(TextInputOptions.GetIsSensitive(box));
        Assert.Equal('•', box.PasswordChar);
        box.Text = "";
        Assert.Equal("", value.Value);
    }

    [Fact]
    public void Every_password_box_is_a_password_box_that_masks_its_value_and_refuses_one_set()
    {
        OnUi(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = FocusTests.Start();
            var (svc, bob) = LockedBob("r76-k3-profiles");
            shell.Profiles.Service = () => svc;
            shell.OpenProfiles();
            FocusTests.Settle();
            var profiles = FocusTests.Find<ProfilesView>(window)!;
            var inSheet = Boxes(profiles);
            Assert.Equal(3, inSheet.Count);
            NoPlainPasswordBox(profiles);
            Assert.Same(profiles.FindControl<PasswordBox>("CurrentPasswordBox"), inSheet[0]);
            shell.Profiles.Select(shell.Profiles.Rows.Single(r => r.Id == bob));
            FocusTests.Settle();
            AssertMasks(window, inSheet[0], "typed secret one");
            shell.Profiles.Close();
            FocusTests.Settle();

            shell.YourData.Store = () => new Ogive.Core.Store.SideStore(TestHome.NewFolder("r76-k3-yourdata"));
            shell.OpenYourData();
            FocusTests.Settle();
            var yours = FocusTests.Find<YourDataView>(window)!;
            var inYours = Boxes(yours);
            Assert.Equal(5, inYours.Count);
            NoPlainPasswordBox(yours);
            Assert.Contains(inYours, b => b.Name == "AskBox");
            Assert.Equal(8, inSheet.Count + inYours.Count);
            // each one's peer, shown or not, gives dots and refuses a value
            foreach (var box in inSheet.Concat(inYours))
            {
                box.Text = "hunter2 the secret";
                var value = (IValueProvider)ControlAutomationPeer.CreatePeerForElement(box);
                Assert.Equal(new string('•', 18), value.Value);
                value.SetValue("other");
                Assert.Equal("hunter2 the secret", box.Text);
                box.Text = "";
            }
            shell.YourData.Close();
            window.Close();
        });
    }

    [Fact]
    public void A_sheet_opened_to_unlock_puts_the_keys_in_the_password_box_and_a_wrong_password_puts_them_back()
    {
        OnUi(() =>
        {
            Loc.Use("en");
            var (window, shell, anchor) = FocusTests.Start();
            var (svc, bob) = LockedBob("r76-k4");
            shell.Profiles.Service = () => svc;
            string? restarted = null;
            ProfileSession.AskUnlock = bob;
            shell.AskProfileUnlock();
            shell.Profiles.Restart = t => restarted = t;   // after the shell wired its own
            FocusTests.Settle();
            var view = FocusTests.Find<ProfilesView>(window)!;
            var box = view.FindControl<PasswordBox>("CurrentPasswordBox")!;
            Assert.Same(box, Focused(window));
            // the note is said: a polite live line, and the box's help text read with it
            string note = Loc.F("Profiles.UnlockNote", "Bob");
            Assert.Equal(note, shell.Profiles.UnlockNote);
            var line = view.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == note);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
            Assert.Equal(note, ControlAutomationPeer.CreatePeerForElement(box).GetHelpText());

            window.KeyTextInput("wrong horse battery");
            FocusTests.Settle();
            Assert.Equal("wrong horse battery", shell.Profiles.Password);
            anchor.Focus(NavigationMethod.Tab);   // the keys elsewhere, as after pressing the switch button
            FocusTests.Settle();
            Wait(shell.Profiles.SwitchCommand.ExecuteAsync(null));
            Assert.Equal(Loc.T("Profiles.Wrong"), shell.Profiles.Notice);
            Assert.Null(restarted);
            Assert.Same(box, Focused(window));
            Assert.Equal("", box.Text);
            Assert.False(Directory.Exists(svc.FolderOf(bob)));
            shell.Profiles.Close();
            window.Close();
        });
    }

    [Fact]
    public void Enter_in_the_new_profiles_name_makes_it()
    {
        OnUi(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = FocusTests.Start();
            var svc = new ProfileService(TestHome.NewFolder("r76-k11"));
            shell.Profiles.Service = () => svc;
            shell.OpenProfiles();
            FocusTests.Settle();
            var view = FocusTests.Find<ProfilesView>(window)!;
            var name = view.FindControl<TextBox>("NewNameBox")!;
            name.Focus(NavigationMethod.Tab);
            FocusTests.Settle();
            window.KeyTextInput("Range day");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            FocusTests.Settle();
            Assert.Equal("Range day", Assert.Single(svc.Read().Profiles).Name);
            Assert.Contains(shell.Profiles.Rows, r => r.Title == "Range day");
            shell.Profiles.Close();
            window.Close();
        });
    }
}
