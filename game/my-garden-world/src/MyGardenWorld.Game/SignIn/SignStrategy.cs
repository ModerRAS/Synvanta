using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Game.SignIn;

/// <summary>
/// Pure proposal source for the narrow sign slice. It proposes at most one action per tick because the
/// engine has one global action slot; after that action reaches a terminal state the next tick recomputes.
/// </summary>
public sealed class SignStrategy : IStrategy
{
    private readonly SignConfig _config;
    private readonly SignClaimSettings _settings;
    private readonly ISignBusinessCalendar _calendar;

    public SignStrategy(SignConfig config, SignClaimSettings settings, ISignBusinessCalendar calendar)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
    }

    public PolicyRef Policy => SignGameContracts.StrategyPolicy;

    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null
            || context.Projection.GameState is null
            || !SignGameStateMapper.TryToLedger(context.Projection.GameState, out var ledger)
            || context.Projection.LastObservationId is not { } observationId)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var plan = SignClaimPlanner.Plan(
            ledger,
            _config,
            _settings,
            _calendar.BusinessDayOf(context.Now),
            _calendar.BusinessDayOfUnixMilliseconds);
        if (plan.Commands.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var command = plan.Commands[0];
        var parameters = SignGameValues.CreateArguments(command);
        var proposal = new ActionProposal(
            SignGameValues.ActionTypeOf(command),
            parameters,
            observationId,
            context.Projection.Revision,
            [new Precondition(SignGameContracts.PreconditionContract, parameters)],
            SignGameValues.CreateExpectedEffects(command));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
