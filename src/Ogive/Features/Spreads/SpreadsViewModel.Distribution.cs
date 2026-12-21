using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Spreads;

/// <summary>The Spreads sheet's Distribution region, kept in files of its own. Step A's file only
/// asks it whether its ceiling box holds a draft and has it write that box.</summary>
public sealed partial class SpreadsViewModel
{
    DistributionViewModel? _distribution;

    /// <summary>The Distribution region (made the first time it is asked for).</summary>
    public DistributionViewModel Distribution => _distribution ??= new DistributionViewModel(this);

    /// <summary>The Distribution region's PDF or CSV being written (done when the region was never made); quitting waits for it.</summary>
    public Task DistributionWriting => _distribution?.Writing ?? Task.CompletedTask;

    bool DistributionDraft => _distribution?.HasDraft == true;
    bool CommitDistribution() => _distribution?.CommitCeiling() ?? true;

    internal UnitSet DistUnits => _units;
    internal LoadSpreads? DistRecord => Current;
    internal bool DistEdit(Action<LoadSpreads> edit) => Edit(edit);
}
