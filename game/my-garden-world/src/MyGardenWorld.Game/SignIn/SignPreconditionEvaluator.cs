using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Re-checks current projection eligibility at decision time; the strategy's earlier calculation is not trusted.</summary>
public sealed class SignPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly SignConfig _config;
    private readonly SignClaimSettings _settings;
    private readonly ISignBusinessCalendar _calendar;
    private readonly IClock _clock;

    public SignPreconditionEvaluator(SignConfig config, SignClaimSettings settings, ISignBusinessCalendar calendar, IClock clock)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public DomainContractRef Contract => SignGameContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!SignGameValues.TryInferCommand(arguments, out var command, out _))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "SignInvalidArguments");
        }

        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "SignProjectionUnavailable");
        }

        if (!SignGameStateMapper.TryToLedger(projection.GameState, out var ledger))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "SignStateMalformed");
        }

        var businessDay = _calendar.BusinessDayOf(_clock.UtcNow);
        var plan = SignClaimPlanner.Plan(
            ledger,
            _config,
            _settings,
            businessDay,
            _calendar.BusinessDayOfUnixMilliseconds);
        if (command is not null && plan.Commands.Any(candidate => candidate == command))
        {
            return new PreconditionEvaluation(PreconditionStatus.Satisfied, "SignEligible");
        }

        var reasons = plan.Reasons.Count == 0 ? "NotPlanned" : string.Join(",", plan.Reasons);
        return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "SignNotEligible", reasons);
    }
}
