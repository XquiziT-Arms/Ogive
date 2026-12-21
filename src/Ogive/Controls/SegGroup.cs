using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Ogive.Controls;

/// <summary>The box around a segmented control's <see cref="SegButton"/>s (styled as <c>Border.segments</c>): to a
/// screen reader a named group whose one selected item is the segment that is on, so a segment is heard as one radio
/// button of a group. The keys are the segments' own: one Tab stop for the group, the arrows,
/// Home and End move and choose.</summary>
public sealed class SegGroup : Border
{
    protected override Type StyleKeyOverride => typeof(Border);

    protected override AutomationPeer OnCreateAutomationPeer() => new SegGroupPeer(this);

    /// <summary>The segments in this group, in order, that are shown (a group may hide one, as Measured's does).</summary>
    internal IReadOnlyList<SegButton> Segments() =>
        this.GetVisualDescendants().OfType<SegButton>().Where(b => b.IsVisible && b.FindAncestorOfType<SegGroup>() == this).ToList();

    /// <summary>Only the segment that is on takes Tab (the first one shown when none is on), as a radio group does.</summary>
    internal void Restop()
    {
        var all = Segments();
        var stop = all.FirstOrDefault(b => b.IsOn && b.IsEffectivelyEnabled) ?? all.FirstOrDefault(b => b.IsEffectivelyEnabled);
        foreach (var b in all) b.IsTabStop = ReferenceEquals(b, stop);
    }
}

/// <summary>A group to a screen reader, its name from <c>AutomationProperties.Name</c>, with the segment that is on as
/// its selection (one at a time, one always chosen).</summary>
public sealed class SegGroupPeer(SegGroup owner) : ControlAutomationPeer(owner), ISelectionProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    public bool CanSelectMultiple => false;

    public bool IsSelectionRequired => true;

    public IReadOnlyList<AutomationPeer> GetSelection() =>
        ((SegGroup)Owner).Segments().Where(b => b.IsOn).Select(b => (AutomationPeer)CreatePeerForElement(b)).ToList();
}
