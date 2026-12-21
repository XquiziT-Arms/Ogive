using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Ogive.Features.Profiles;

public sealed partial class ProfilesView : UserControl
{
    ProfilesViewModel? _vm;

    public ProfilesView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as ProfilesViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        DataContextChanged += (_, _) => Watch(DataContext as ProfilesViewModel);
        Watch(DataContext as ProfilesViewModel);
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty || !IsVisible || _vm == null) return;
            if (_vm.PasswordFocusWanted) Want(nameof(ProfilesViewModel.PasswordFocusWanted));
            if (_vm.RestoreFocusWanted) Want(nameof(ProfilesViewModel.RestoreFocusWanted));
        };
    }

    void Watch(ProfilesViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = vm;
        if (vm == null) return;
        vm.PropertyChanged += Changed;
        if (vm.PasswordFocusWanted) Want(nameof(ProfilesViewModel.PasswordFocusWanted));
        if (vm.RestoreFocusWanted) Want(nameof(ProfilesViewModel.RestoreFocusWanted));
    }

    void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProfilesViewModel.PasswordFocusWanted) or nameof(ProfilesViewModel.RestoreFocusWanted)) Want(e.PropertyName);
    }

    /// <summary>The keys to the box the sheet asks for: the current password (opened on a locked
    /// profile, or after a switch to one failed) or the new name of a profile brought back. Posted after the sheet's own
    /// first-box focus (which runs at input priority when it shows), so this one is where the keys stay.</summary>
    void Want(string? which)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm is not { } vm) return;
            bool password = which == nameof(ProfilesViewModel.PasswordFocusWanted);
            if (password ? !vm.PasswordFocusWanted : !vm.RestoreFocusWanted) return;
            Control box = password ? CurrentPasswordBox : RestoreNameBox;
            if (!box.IsEffectivelyVisible || !box.IsEffectivelyEnabled) return;
            if (password) vm.PasswordFocusWanted = false;
            else vm.RestoreFocusWanted = false;
            box.Focus(NavigationMethod.Tab);
            (box as TextBox)?.SelectAll();
        }, DispatcherPriority.Background);
    }
}
