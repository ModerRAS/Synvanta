using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Verification;

namespace Synvanta.Automation.Runtime;

/// <summary>Periodically wakes the core action services. It holds no game rules and performs no I/O beyond the database ports.</summary>
public sealed partial class ActionMaintenanceService : BackgroundService
{
    private readonly IActionDispatcher _dispatcher;
    private readonly IVerificationCoordinator _verification;
    private readonly ActionMaintenanceOptions _options;
    private readonly IRuntimeGate _gate;
    private readonly ILogger<ActionMaintenanceService> _logger;

    public ActionMaintenanceService(
        IActionDispatcher dispatcher,
        IVerificationCoordinator verification,
        IOptions<ActionMaintenanceOptions> options,
        IRuntimeGate gate,
        ILogger<ActionMaintenanceService> logger)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _verification = verification ?? throw new ArgumentNullException(nameof(verification));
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
                await Task.Delay(_options.MaintenanceInterval, stoppingToken).ConfigureAwait(false);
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
                var dispatched = await _dispatcher.DispatchPendingAsync(stoppingToken).ConfigureAwait(false);
                var drained = await _dispatcher.DrainPendingInboundAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
                var due = await _verification.ProcessDueDeadlinesAsync(stoppingToken).ConfigureAwait(false);
                if (dispatched > 0 || drained > 0 || due > 0)
                {
                    LogCycle(_logger, dispatched, drained, due);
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
        EventId = 3000,
        EventName = "ActionCycleFailed",
        Level = LogLevel.Warning,
        Message = "event=action.cycle-failed")]
    private static partial void LogCycleFailed(ILogger logger, Exception exception);

    [LoggerMessage(
        EventId = 3001,
        EventName = "ActionCycle",
        Level = LogLevel.Information,
        Message = "event=action.cycle dispatched={Dispatched} drained={Drained} due={Due}")]
    private static partial void LogCycle(ILogger logger, int dispatched, int drained, int due);
}