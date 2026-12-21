namespace Ogive.Features.Explorer;

/// <summary>The Trade-off region's place in the sheet (<see cref="TradeoffViewModel"/>).</summary>
public sealed partial class ExplorerViewModel
{
    TradeoffViewModel? _tradeoff;

    /// <summary>The Trade-off region (made the first time it is asked for; it follows the sheet from then on).</summary>
    public TradeoffViewModel Tradeoff => _tradeoff ??= new(this);

    /// <summary>The trade-off's PDF or CSV being written (the quit waits for it).</summary>
    public Task TradeoffWriting => _tradeoff?.Writing ?? Task.CompletedTask;
}
