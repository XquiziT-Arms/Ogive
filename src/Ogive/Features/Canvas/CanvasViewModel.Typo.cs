using Grt.Core;

namespace Ogive.Features.Canvas;

/// <summary>A typo flag's link to its field. The view finds the field's box and focuses it; a
/// field among the rest of the inputs opens them first.</summary>
public sealed partial class CanvasViewModel
{
    public event Action<FieldDef>? FocusRequested;

    /// <summary>True when the field has a box among the main groups (else it is among the rest of the inputs).</summary>
    public bool InMainGroups(FieldDef f) => Groups.Any(g => g.Fields.Any(x => x.Def == f));

    public void FocusField(FieldDef f)
    {
        if (!InMainGroups(f) && MoreGroups.Any(g => g.Fields.Any(x => x.Def == f))) ShowAll = true;
        FocusRequested?.Invoke(f);
    }
}
