using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

/// <summary>A deterministic fictional strategy used for the runnable demo. It returns proposal data only.</summary>
public sealed class FakeGameStrategy : IStrategy
{
    public const long TargetItemCount = 5;
    public const long TargetPlayerLevel = 3;
    public const long MinimumBalanceToBuy = FakeActionContracts.BuyItemUnitPrice;

    public PolicyRef Policy { get; } = new("fake.game-strategy", 1);

    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(
        StrategyContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var projection = context.Projection;
        if (projection.Consistency != ConsistencyStatus.Consistent
            || projection.GameState is null
            || projection.GameState.Schema != FakeWorldNames.Schema
            || projection.LastObservationId is null)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        if (!FakeWorldStateReader.TryRead(projection.GameState, FakeWorldNames.AccountBalance, out var balance)
            || !FakeWorldStateReader.TryRead(projection.GameState, FakeWorldNames.ItemCount, out var itemCount)
            || !FakeWorldStateReader.TryRead(projection.GameState, FakeWorldNames.PlayerLevel, out var playerLevel))
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        if (itemCount < TargetItemCount && balance >= MinimumBalanceToBuy)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([FakeActionProposalFactory.CreateBuyItemProposal(projection, 1)]);
        }

        if (playerLevel < TargetPlayerLevel)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([FakeActionProposalFactory.CreateGainExperienceProposal(projection, 1)]);
        }

        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
    }
}
