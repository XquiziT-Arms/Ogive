using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ogive.Features.Jump;

/// <summary>The warning in front of the primer jump. The input opens only after the warning is ticked as read; for
/// a case that is not straight-wall the same sheet asks whether to count the jump anyway.</summary>
public sealed partial class JumpViewModel : ObservableObject
{
    Action? _unlock;

    [ObservableProperty] bool _isOpen;
    /// <summary>The load's case is not straight-wall: unlocking is also the choice to count the jump anyway.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Primary))] bool _otherCase;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotStraightText))] string _cartridge = "";
    public string NotStraightText => Loc.F("Jump.NotStraightWall", Cartridge);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUnlock))] bool _understood;

    public bool CanUnlock => Understood;
    public string Primary => OtherCase ? Loc.T("Jump.UseItAnywayAndUnlock") : Loc.T("Jump.Unlock");

    public void Open(bool otherCase, string cartridge, Action unlock)
    {
        (OtherCase, Cartridge, Understood, _unlock) = (otherCase, cartridge, false, unlock);
        IsOpen = true;
    }

    [RelayCommand] public void Close() { IsOpen = false; _unlock = null; }

    [RelayCommand]
    public void Unlock()
    {
        if (!Understood) return;
        var unlock = _unlock;
        Close();
        unlock?.Invoke();
    }
}
