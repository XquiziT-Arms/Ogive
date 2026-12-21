using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>Puts a control Ogive draws itself in front of a screen reader. A bare <see cref="Control"/> is left out of
/// the tree a screen reader walks; with this it is there as a chart, a meter or a slider, under the name set on it
/// (AutomationProperties.Name).</summary>
public sealed class DrawnPeer(Control owner, AutomationControlType type) : ControlAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => type;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
}
