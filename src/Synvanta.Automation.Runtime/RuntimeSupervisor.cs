using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

/// <summary>Owns lifecycle transitions, recovery gating, heartbeat, and cooperative cancellation.</summary>
internal sealed partial class RuntimeSupervisor : BackgroundService
{
    private readonly RuntimeOptions _options;
    private readonly IClock _clock;
    private readonly RuntimeHealthMonitor _health;
    private readonly RuntimeGate _gate;
    private readonly IRecoveryManager _recovery;
    private readonly RecoveryOptions _recoveryOptions;
    private readonly ILogger<RuntimeSupervisor> _logger;
    private readonly object _retrySync = new();
    private CancellationTokenSource? _retryCts;
    private Task? _retryTask;
    private int _started;
    private int _stopping;
    private int _stopped;

    public RuntimeSupervisor(
        IOptions<RuntimeOptions> options,
        IClock clock,
        RuntimeHealthMonitor health,
        RuntimeGate gate,
        IRecoveryManager recovery,
        IOptions<RecoveryOptions> recoveryOptions,
        ILogger<RuntimeSupervisor> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(recovery);
        ArgumentNullException.ThrowIfNull(recoveryOptions);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _clock = clock;
        _health = health;
        _gate = gate;
        _recovery = recovery;
        _recoveryOptions = recoveryOptions.Value;
        _logger = logger;
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The runtime supervisor has already been started.");
        }

        _gate.BeginRecovery();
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

        if (await TryBecomeReadyAsync("initial", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        StartRetryLoop(cancellationToken);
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
            _gate.MarkRecovering();
            LogStopping(_logger, _options.InstanceName);
        }

        Task? retryTask;
        lock (_retrySync)
        {
            _retryCts?.Cancel();
            retryTask = _retryTask;
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        if (retryTask is not null)
        {
            try
            {
                await retryTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
            {
            }
        }

        MarkStoppedOnce();
    }

    private async Task<bool> TryBecomeReadyAsync(string attempt, CancellationToken cancellationToken)
    {
        try
        {
            var ready = await _recovery.TryRecoverAsync(cancellationToken).ConfigureAwait(false);
            if (ready)
            {
                _gate.MarkReady();
                _health.MarkReady("Recovery phases R0-R7 completed; runtime is ready.");
                LogReady(_logger, _options.InstanceName);
                return true;
            }

            _gate.MarkRecovering();
            _health.MarkRecovering("Recovery did not reach a consistent ready state; retrying at Recovery:RetryInterval.");
            LogRecovering(_logger, _options.InstanceName, attempt);
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _gate.MarkRecovering();
            _health.MarkRecovering("Recovery attempt failed; retaining Recovering state and retrying.");
            LogRecoveryFailed(_logger, _options.InstanceName, attempt, exception);
            return false;
        }
    }

    private void StartRetryLoop(CancellationToken startupToken)
    {
        lock (_retrySync)
        {
            if (_retryTask is not null || _stopping != 0)
            {
                return;
            }

            _retryCts = CancellationTokenSource.CreateLinkedTokenSource(startupToken);
            var token = _retryCts.Token;
            _retryTask = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested && Volatile.Read(ref _stopping) == 0)
                {
                    try
                    {
                        await _clock.DelayAsync(_recoveryOptions.RetryInterval, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        break;
                    }

                    try
                    {
                        if (await TryBecomeReadyAsync("retry", token).ConfigureAwait(false))
                        {
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }, CancellationToken.None);
        }
    }

    private void MarkStoppedOnce()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            _health.MarkStopped();
            LogStopped(_logger, _options.InstanceName);
        }
    }

    [LoggerMessage(EventId = 1000, EventName = "RuntimeStarting", Level = LogLevel.Information, Message = "event=runtime.starting instance={InstanceName}")]
    private static partial void LogStarting(ILogger logger, string instanceName);

    [LoggerMessage(EventId = 1001, EventName = "RuntimeReady", Level = LogLevel.Information, Message = "event=runtime.ready instance={InstanceName} readiness=recovered")]
    private static partial void LogReady(ILogger logger, string instanceName);

    [LoggerMessage(EventId = 1002, EventName = "RuntimeStopping", Level = LogLevel.Information, Message = "event=runtime.stopping instance={InstanceName}")]
    private static partial void LogStopping(ILogger logger, string instanceName);

    [LoggerMessage(EventId = 1003, EventName = "RuntimeStopped", Level = LogLevel.Information, Message = "event=runtime.stopped instance={InstanceName}")]
    private static partial void LogStopped(ILogger logger, string instanceName);

    [LoggerMessage(EventId = 1005, EventName = "RuntimeHeartbeat", Level = LogLevel.Debug, Message = "event=runtime.heartbeat state={State}")]
    private static partial void LogHeartbeat(ILogger logger, RuntimeLifecycleState state);

    [LoggerMessage(EventId = 1006, EventName = "RuntimeRecovering", Level = LogLevel.Warning, Message = "event=runtime.recovering instance={InstanceName} attempt={Attempt} recovery remains gated")]
    private static partial void LogRecovering(ILogger logger, string instanceName, string attempt);

    [LoggerMessage(EventId = 1008, EventName = "RuntimeRecoveryFailed", Level = LogLevel.Error, Message = "event=runtime.recovery-failed instance={InstanceName} attempt={Attempt}")]
    private static partial void LogRecoveryFailed(ILogger logger, string instanceName, string attempt, Exception exception);

    [LoggerMessage(EventId = 1007, EventName = "RuntimeStartFailed", Level = LogLevel.Error, Message = "event=runtime.start-failed instance={InstanceName}")]
    private static partial void LogStartFailed(ILogger logger, string instanceName, Exception exception);
}
