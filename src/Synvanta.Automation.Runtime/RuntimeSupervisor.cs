using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

/// <summary>Owns the host skeleton lifecycle, heartbeat, and cooperative cancellation.</summary>
internal sealed partial class RuntimeSupervisor : BackgroundService
{
    private readonly RuntimeOptions _options;
    private readonly IClock _clock;
    private readonly RuntimeHealthMonitor _health;
    private readonly ILogger<RuntimeSupervisor> _logger;
    private int _started;
    private int _stopping;
    private int _stopped;

    public RuntimeSupervisor(
        IOptions<RuntimeOptions> options,
        IClock clock,
        RuntimeHealthMonitor health,
        ILogger<RuntimeSupervisor> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _clock = clock;
        _health = health;
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The runtime supervisor has already been started.");
        }

        _health.MarkStarting();
        LogStarting(_logger, _options.InstanceName);
        try
        {
            await base.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            MarkStoppedOnce();
            LogStartFailed(_logger, _options.InstanceName, exception);
            throw;
        }

        _health.MarkReady();
        LogReady(_logger, _options.InstanceName);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _clock.DelayAsync(_options.HealthCheckInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            _health.Heartbeat();
            LogHeartbeat(_logger, _health.Current.State);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopping, 1) == 0)
        {
            _health.MarkStopping();
            LogStopping(_logger, _options.InstanceName);
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        MarkStoppedOnce();
    }

    private void MarkStoppedOnce()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            _health.MarkStopped();
            LogStopped(_logger, _options.InstanceName);
        }
    }

    [LoggerMessage(
        EventId = 1000,
        EventName = "RuntimeStarting",
        Level = LogLevel.Information,
        Message = "event=runtime.starting instance={InstanceName}")]
    private static partial void LogStarting(ILogger logger, string instanceName);

    [LoggerMessage(
        EventId = 1001,
        EventName = "RuntimeReady",
        Level = LogLevel.Information,
        Message = "event=runtime.ready instance={InstanceName} readiness=host-skeleton")]
    private static partial void LogReady(ILogger logger, string instanceName);

    [LoggerMessage(
        EventId = 1002,
        EventName = "RuntimeStopping",
        Level = LogLevel.Information,
        Message = "event=runtime.stopping instance={InstanceName}")]
    private static partial void LogStopping(ILogger logger, string instanceName);

    [LoggerMessage(
        EventId = 1003,
        EventName = "RuntimeStopped",
        Level = LogLevel.Information,
        Message = "event=runtime.stopped instance={InstanceName}")]
    private static partial void LogStopped(ILogger logger, string instanceName);

    [LoggerMessage(
        EventId = 1005,
        EventName = "RuntimeHeartbeat",
        Level = LogLevel.Debug,
        Message = "event=runtime.heartbeat state={State}")]
    private static partial void LogHeartbeat(ILogger logger, RuntimeLifecycleState state);

    [LoggerMessage(
        EventId = 1007,
        EventName = "RuntimeStartFailed",
        Level = LogLevel.Error,
        Message = "event=runtime.start-failed instance={InstanceName}")]
    private static partial void LogStartFailed(ILogger logger, string instanceName, Exception exception);
}
