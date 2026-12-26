using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Decisions;

public sealed record PolicyRef(string PolicyId, int Version);

public enum DecisionGateOutcome
{
    AcceptedForAction = 0,
    Rejected = 1,
}

public sealed record DecisionReason(string Code, string Message);

public sealed record DecisionRecord(
    DecisionId Id,
    ActionProposal Proposal,
    PolicyRef Policy,
    int DeterministicSeed,
    DecisionGateOutcome Outcome,
    IReadOnlyList<DecisionReason> Reasons,
    UtcInstant DecidedAt,
    ActionId? ActionId);

public sealed record StrategyContext(
    StateProjection Projection,
    UtcInstant Now,
    int DeterministicSeed)
{
    public TriggerInfo? Trigger { get; init; }
}

public interface IStrategy
{
    PolicyRef Policy { get; }

    ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(
        StrategyContext context,
        CancellationToken cancellationToken = default);
}
