using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Equipment sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="EquipmentActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Equipment.EquipmentViewModel Equipment { get; } = new();

    /// <summary>Opens Equipment on one of its regions (the one last shown when none is named). The side file is read the
    /// first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenEquipment(string? tab = null)
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Equipment.Say = Say;
        Equipment.SayProblem = (text, e) => SayProblem(text, e);
        Equipment.CurrentLoad = () => Session;
        Equipment.Open(Units, tab is { Length: > 0 } ? tab : null);
    }

    /// <summary>The search box's actions for it: open Equipment, and each of its regions.</summary>
    IEnumerable<PaletteItem> EquipmentActions(string g)
    {
        yield return new("sliders", Loc.T("Equip.Title"), Loc.T("Equip.Detail"), "", g, () => OpenEquipment());
        yield return new("check", Loc.T("Equip.Action.Scale"), Loc.T("Equip.Action.ScaleDetail"), "", g, () => OpenEquipment(Features.Equipment.EquipmentViewModel.ScaleTab));
        yield return new("powder", Loc.T("Equip.Action.Thrower"), Loc.T("Equip.Action.ThrowerDetail"), "", g, () => OpenEquipment(Features.Equipment.EquipmentViewModel.ThrowerTab));
        yield return new("wave", Loc.T("Equip.Action.Chrono"), Loc.T("Equip.Action.ChronoDetail"), "", g, () => OpenEquipment(Features.Equipment.EquipmentViewModel.ChronoTab));
        yield return new("cartridge", Loc.T("Equip.Action.Dies"), Loc.T("Equip.Action.DiesDetail"), "", g, () => OpenEquipment(Features.Equipment.EquipmentViewModel.DiesTab));
        yield return new("clock", Loc.T("Equip.Action.Upkeep"), Loc.T("Equip.Action.UpkeepDetail"), "", g, () => OpenEquipment(Features.Equipment.EquipmentViewModel.UpkeepTab));
    }
}
