using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Assist;
using Ogive.Features.Canvas;
using Xunit;

namespace Ogive.Tests;

/// <summary>What a screen reader is told by the drag numbers and the slider. These make real
/// controls on a headless Avalonia, so they live in their own test process (see <see cref="HeadlessUi"/>).</summary>
public sealed class PeerTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    const string Load = "000 6.5 CM 144 H4350.grtload";
    static LoadSession Open() => LoadSession.Open(GmpLoads.Path_(Load));

    // ── screen readers ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_drag_number_tells_a_screen_reader_its_name_value_and_unit_and_can_be_set()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new FieldViewModel(Fields.Charge, session, UnitSet.Imperial);
            vm.Refresh();
            var peer = ControlAutomationPeer.CreatePeerForElement(new ScrubField { Field = vm });
            Assert.IsNotType<ScrubFieldRangePeer>(peer);                 // a charge has no upper bound to give
            Assert.Equal(AutomationControlType.Edit, peer.GetAutomationControlType());
            Assert.Equal(Fields.Charge.Label, peer.GetName());
            var value = (IValueProvider)peer;
            Assert.Equal($"{vm.Text} {vm.UnitLabel}", value.Value);
            double before = session.GetBase(Fields.Charge);
            value.SetValue("40.5 " + vm.UnitLabel);                      // the unit read out may be said back
            Assert.Equal(40.5, vm.Number!.Value, 6);
            Assert.NotEqual(before, session.GetBase(Fields.Charge));
            session.Undo();
            Assert.Equal(before, session.GetBase(Fields.Charge));
        });
    }

    [Fact]
    public void A_bounded_drag_number_also_gives_its_range()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new FieldViewModel(Fields.Sebert, session, UnitSet.Metric);
            vm.Refresh();
            var peer = ControlAutomationPeer.CreatePeerForElement(new ScrubField { Field = vm });
            var range = (IRangeValueProvider)peer;
            Assert.Equal((0, 1), (range.Minimum, range.Maximum));
            Assert.Equal(vm.Number, range.Value);
            Assert.Equal(vm.Step, range.SmallChange);
            range.SetValue(0.25);
            Assert.Equal(0.25, vm.Number!.Value, 9);
            Assert.Equal(0.25, session.GetBase(Fields.Sebert), 9);
        });
    }

    [Fact]
    public void A_choice_is_read_and_set_as_text_without_a_range()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new FieldViewModel(Fields.TailType, session, UnitSet.Metric);
            vm.Refresh();
            var peer = ControlAutomationPeer.CreatePeerForElement(new ScrubField { Field = vm });
            Assert.IsNotType<ScrubFieldRangePeer>(peer);
            Assert.Null(vm.Number);
            var value = (IValueProvider)peer;
            Assert.Equal(vm.Text, value.Value);
            value.SetValue(vm.Def.Choices![2]);
            Assert.Equal(2, session.GetBase(Fields.TailType));
        });
    }

    [Fact]
    public void The_charge_slider_is_a_slider_with_range_and_a_value_with_its_unit()
    {
        OnUi(() =>
        {
            var slider = new ChargeSlider { Minimum = 10, Maximum = 60, Value = 41.5, TickStep = 5, UnitLabel = "grain" };
            var requested = new List<double>();
            slider.Requested += requested.Add;
            var peer = ControlAutomationPeer.CreatePeerForElement(slider);
            Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
            var range = (IRangeValueProvider)peer;
            Assert.Equal((10, 60, 41.5, 0.5, 5), (range.Minimum, range.Maximum, range.Value, range.SmallChange, range.LargeChange));
            Assert.Equal("41.5 grain", ((IValueProvider)peer).Value);
            range.SetValue(70);                                          // held to the track
            ((IValueProvider)peer).SetValue("30 grain");
            Assert.Equal([60.0, 30.0], requested);
            slider.IsEnabled = false;
            Assert.True(range.IsReadOnly);
            range.SetValue(20);
            Assert.Equal(2, requested.Count);
        });
    }

    // ── A value read out is set back as the same number, in the language it was read in ─────────

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("fr")]
    public void A_grouped_number_read_out_and_set_back_is_the_same_number(string code)
    {
        OnUi(() =>
        {
            Loc.Use(code);
            try
            {
                using var session = Open();
                session.SetBase(Fields.MaxPressure, 4300.4);              // a limit with a thousands separator and stored digits
                var vm = new FieldViewModel(Fields.MaxPressure, session, UnitSet.Metric);
                vm.Refresh();
                var value = (IValueProvider)ControlAutomationPeer.CreatePeerForElement(new ScrubField { Field = vm });
                string read = value.Value ?? "";
                Assert.DoesNotContain("4300", read);                     // shown with the language's thousands separator
                value.SetValue(read);                                     // said back as it was read: nothing changes
                Assert.Equal(4300.4, session.GetBase(Fields.MaxPressure), 9);
                // edited the way that language writes it
                value.SetValue(4400.0.ToString("N0", Loc.Culture) + " " + vm.UnitLabel);
                Assert.Equal(4400, session.GetBase(Fields.MaxPressure), 9);
                // a space-grouped number may come back with a plain space
                if (Loc.Culture.NumberFormat.NumberGroupSeparator.Trim().Length == 0)
                {
                    value.SetValue("4 500");
                    Assert.Equal(4500, session.GetBase(Fields.MaxPressure), 9);
                }
                // a number not written with groups is still read by the typing rules
                value.SetValue("4500,5");
                Assert.Equal(4500.5, session.GetBase(Fields.MaxPressure), 9);
            }
            finally { Loc.Use("en"); }
        });
    }

    [Fact]
    public void In_English_a_number_read_out_with_a_comma_is_set_back_too()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new FieldViewModel(Fields.StartPressure, session, UnitSet.Imperial);
            session.SetBase(Fields.StartPressure, Format.UnitOf(Fields.StartPressure, UnitSet.Imperial).ToBase(3626));
            vm.Refresh();
            var value = (IValueProvider)ControlAutomationPeer.CreatePeerForElement(new ScrubField { Field = vm });
            Assert.StartsWith("3,626", value.Value);
            double before = session.GetBase(Fields.StartPressure);
            value.SetValue(value.Value);
            Assert.Equal(before, session.GetBase(Fields.StartPressure));
            value.SetValue("4,100 psi");
            Assert.Equal(4100, Format.UnitOf(Fields.StartPressure, UnitSet.Imperial).FromBase(session.GetBase(Fields.StartPressure)), 6);
        });
    }

    // ── Nothing behind a sheet that holds the load can be set ──────────────────────────────────

    [Fact]
    public void A_drag_number_in_disabled_content_is_read_only_and_cannot_be_set()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new FieldViewModel(Fields.Sebert, session, UnitSet.Metric);
            vm.Refresh();
            var field = new ScrubField { Field = vm };
            var page = new Avalonia.Controls.Panel { Children = { field } };
            var window = new Avalonia.Controls.Window { Content = page };
            window.Show();
            var peer = ControlAutomationPeer.CreatePeerForElement(field);
            Assert.False(((IValueProvider)peer).IsReadOnly);
            double before = session.GetBase(Fields.Sebert);
            page.IsEnabled = false;                                       // a sheet holds the load
            Assert.True(((IValueProvider)peer).IsReadOnly);
            ((IValueProvider)peer).SetValue("0.25");
            ((IRangeValueProvider)peer).SetValue(0.3);
            Assert.Equal(before, session.GetBase(Fields.Sebert));
            Assert.False(session.CanUndo);
            window.Close();
        });
    }

    [Fact]
    public void The_charge_slider_in_disabled_content_is_read_only()
    {
        OnUi(() =>
        {
            var slider = new ChargeSlider { Minimum = 10, Maximum = 60, Value = 41.5, TickStep = 5, UnitLabel = "grain" };
            var requested = new List<double>();
            slider.Requested += requested.Add;
            var page = new Avalonia.Controls.Panel { Children = { slider } };
            var window = new Avalonia.Controls.Window { Content = page };
            window.Show();
            var peer = ControlAutomationPeer.CreatePeerForElement(slider);
            page.IsEnabled = false;
            Assert.True(((IRangeValueProvider)peer).IsReadOnly);
            ((IRangeValueProvider)peer).SetValue(30);
            ((IValueProvider)peer).SetValue("30 grain");
            Assert.Empty(requested);
            window.Close();
        });
    }

    [Fact]
    public void A_charge_is_said_to_its_hundredth()
    {
        OnUi(() => Assert.Equal("2.65 g", ChargeSliderPeer.Text(2.65, "g")));
    }

    [Fact]
    public void The_mc_slider_row_passes_the_drag_to_the_view_model_by_command()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new ChargeViewModel();
            vm.Open(session, UnitSet.Imperial, session.Settings);
            var ratio = vm.Rows.Single(r => r.Limit == ChargeLimit.LoadRatio);
            var slider = new ChargeSlider { Minimum = 0, Maximum = 150, RequestedCommand = ratio.RequestSliderCommand };
            ((IRangeValueProvider)ControlAutomationPeer.CreatePeerForElement(slider)).SetValue(62.3);
            Assert.Equal("62.3", ratio.Text);
        });
    }

    // ── The tick buttons ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_state_button_is_a_check_box_to_a_screen_reader_and_toggle_runs_its_command()
    {
        OnUi(() =>
        {
            var row = new Ogive.Features.AutoFit.AutoFitRow(2, "Charge 3", "40.0", "800", () => { }) { IsTicked = true };
            var button = new StateButton { Command = row.ToggleCommand, IsOn = row.IsTicked };
            button.SetValue(Avalonia.Automation.AutomationProperties.NameProperty, row.Name);
            var peer = ControlAutomationPeer.CreatePeerForElement(button);
            Assert.IsType<StateButtonPeer>(peer);
            Assert.Equal(AutomationControlType.CheckBox, peer.GetAutomationControlType());
            Assert.Equal("Charge 3", peer.GetName());
            var toggle = (IToggleProvider)peer;
            Assert.Equal(ToggleState.On, toggle.ToggleState);
            toggle.Toggle();                                   // does what a click does: the command writes the data
            Assert.False(row.IsTicked);
            button.IsOn = row.IsTicked;                        // the binding follows the data
            Assert.Equal(ToggleState.Off, toggle.ToggleState);
            toggle.Toggle();
            Assert.True(row.IsTicked);
            // a tick that cannot be changed does not toggle
            row.CanTick = false;
            button.IsEnabled = false;
            toggle.Toggle();
            Assert.True(row.IsTicked);
        });
    }

    [Fact]
    public void A_shot_rows_buttons_say_which_shot_and_whether_it_is_a_flyer()
    {
        OnUi(() =>
        {
            using var session = Open();
            var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
            vm.Open(session, false);
            vm.NewSheetCommand.Execute(null);
            vm.Pick(0.5, 0.5, remove: false);
            vm.Pick(0.6, 0.5, remove: false);
            if (!Avalonia.Application.Current!.Styles.OfType<Avalonia.Themes.Fluent.FluentTheme>().Any())
                Avalonia.Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());   // templates for the lists
            var view = new Ogive.Features.Group.GroupView { DataContext = vm };
            var window = new Avalonia.Controls.Window { Content = view, Width = 900, Height = 700 };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(vm.HasSheet && vm.Shots.Count == 2, "DBG " + vm.HasSheet + " " + vm.Shots.Count + " " + Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).Count());
            var buttons = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<StateButton>().ToList();
            Assert.Equal(2, buttons.Count);
            var peer = (StateButtonPeer)ControlAutomationPeer.CreatePeerForElement(buttons[1]);
            Assert.Equal(vm.Shots[1].FlyerName, peer.GetName());
            Assert.Equal(ToggleState.Off, peer.ToggleState);
            ((IToggleProvider)peer).Toggle();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            // the rows live on (set in place), so the same buttons now read the new state
            Assert.True(vm.Shots[1].Flyer);
            var again = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<StateButton>().ToList();
            Assert.Equal(ToggleState.On, ((StateButtonPeer)ControlAutomationPeer.CreatePeerForElement(again[1])).ToggleState);
            Assert.Equal(ToggleState.Off, ((StateButtonPeer)ControlAutomationPeer.CreatePeerForElement(again[0])).ToggleState);
            window.Close();
        });
    }
}
