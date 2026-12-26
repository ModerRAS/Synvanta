using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;

namespace Synvanta.Automation.Runtime;

/// <summary>Polls due schedule candidates only after recovery has opened the runtime gate.</summary>
internal sealed partial class SchedulerLoopService : BackgroundService
{
    private readonly IScheduler _scheduler;
    private readonly IClock _clock;
    private readonly IRuntimeGate _gate;
    private readonly SchedulerOptions _options;
    private readonly ILogger<SchedulerLoopService> _logger;

    public SchedulerLoopService(
        IScheduler scheduler,
        IClock clock,
        IRuntimeGate gate,
        IOptions<SchedulerOptions> options,
        ILogger<SchedulerLoopService> logger)
    {
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _gate = gate ?? throw new ArgumentNullException(nameof(gate));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.PollInterval, stoppingToken).ConfigureAwait(false);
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
                var claimed = await _scheduler.RunAsync(_clock.UtcNow, stoppingToken).ConfigureAwait(false);
                if (claimed > 0)
                {
                    LogCycle(_logger, claimed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogFailed(_logger, exception);
            }
        }
    }

    [LoggerMessage(EventId = 4001, EventName = "SchedulerCycle", Level = LogLevel.Information, Message = "event=scheduler.cycle claimed={Claimed}")]
    private static partial void LogCycle(ILogger logger, int claimed);

    [LoggerMessage(EventId = 4002, EventName = "SchedulerFailed", Level = LogLevel.Error, Message = "event=scheduler.cycle-failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
