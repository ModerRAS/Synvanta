using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Core.Decisions;

#pragma warning disable CA1873 // Diagnostic-only formatting is guarded by IsEnabled below.

namespace Synvanta.Automation.Runtime;

/// <summary>Asks a pure IStrategy for proposal data and submits it to the decision gate. It never sees IActionExecutor or any write repository.</summary>
public sealed partial class StrategyLoopService : BackgroundService
{
    private readonly IStrategy _strategy;
    private readonly IDecisionPipeline _decisions;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly ActionMaintenanceOptions _options;
    private readonly IRuntimeGate _gate;
    private readonly ILogger<StrategyLoopService> _logger;

    public StrategyLoopService(
        IStrategy strategy,
        IDecisionPipeline decisions,
        IUnitOfWork unitOfWork,
        IClock clock,
        IOptions<ActionMaintenanceOptions> options,
        IRuntimeGate gate,
        ILogger<StrategyLoopService> logger)
    {
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));
        _decisions = decisions ?? throw new ArgumentNullException(nameof(decisions));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.StrategyInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (!_gate.IsReady)
            {
                continue;
            }

            try
            {
                var state = await _unitOfWork.ReadAsync(async (context, token) =>
                {
                    var projection = await context.States.GetCurrentAsync(token).ConfigureAwait(false);
                    var holder = await context.Actions.GetSlotHolderAsync(token).ConfigureAwait(false);
                    return (Projection: projection, SlotBusy: holder is not null);
                }, stoppingToken).ConfigureAwait(false);

                if (state.SlotBusy || state.Projection is null || state.Projection.Consistency != Contracts.State.ConsistencyStatus.Consistent)
                {
                    continue;
                }

                var now = _clock.UtcNow;
                var proposals = await _strategy.ProposeAsync(new StrategyContext(state.Projection, now, DeterministicSeed: 0), stoppingToken).ConfigureAwait(false);
                foreach (var proposal in proposals)
                {
                    var decision = await _decisions.SubmitAsync(proposal, _strategy.Policy, deterministicSeed: 0, stoppingToken).ConfigureAwait(false);
                    if (decision.Outcome == DecisionGateOutcome.AcceptedForAction)
                    {
                        if (_logger.IsEnabled(LogLevel.Information))
                        {
                            LogAdmitted(_logger, decision.Id.ToString(), decision.ActionId?.ToString() ?? "none", proposal.ActionType.Value, decision.Policy.PolicyId);
                        }

                        break;
                    }

                    if (_logger.IsEnabled(LogLevel.Information))
                    {
                        var reasonList = string.Join(",", decision.Reasons.Select(static reason => reason.Code));
                        LogRejected(_logger, decision.Id.ToString(), proposal.ActionType.Value, reasonList);
                    }

                    if (decision.Reasons.Any(static reason => reason.Code == Contracts.Actions.ActionReasonCodes.ActionSlotBusy))
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogCycleFailed(_logger, exception);
            }
        }
    }

    [LoggerMessage(
        EventId = 3010,
        EventName = "StrategyCycleFailed",
        Level = LogLevel.Warning,
        Message = "event=strategy.cycle-failed")]
    private static partial void LogCycleFailed(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 3011,
        EventName = "DecisionAdmitted",
        Level = LogLevel.Information,
        Message = "event=decision.admitted decisionId={DecisionId} actionId={ActionId} actionType={ActionType} policy={Policy}")]
    private static partial void LogAdmitted(ILogger logger, string decisionId, string actionId, string actionType, string policy);

    [LoggerMessage(
        EventId = 3012,
        EventName = "DecisionRejected",
        Level = LogLevel.Information,
        Message = "event=decision.rejected decisionId={DecisionId} actionType={ActionType} reasons={Reasons}")]
    private static partial void LogRejected(ILogger logger, string decisionId, string actionType, string reasons);
}