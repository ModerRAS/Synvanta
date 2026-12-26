using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

internal sealed partial class RuntimeHealthMonitor : IRuntimeHealth
{
    private const string HostLifecycleCheckName = "host.lifecycle";

    private readonly object _gate = new();
    private readonly object _publishGate = new();
    private readonly IClock _clock;
    private readonly string _instanceName;
    private readonly ILogger<RuntimeHealthMonitor> _logger;
    private RuntimeHealthReport _current;

    public RuntimeHealthMonitor(IOptions<RuntimeOptions> options, IClock clock, ILogger<RuntimeHealthMonitor> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);

        _clock = clock;
        _logger = logger;
        _instanceName = options.Value.InstanceName;
        _current = RuntimeHealthReport.Create(
            _instanceName,
            RuntimeLifecycleState.Created,
            RuntimeHealthStatus.Unknown,
            _clock.UtcNow,
            [new RuntimeReadinessCheck(HostLifecycleCheckName, false, "Runtime has not started.")],
            "Runtime created.");
    }

    public RuntimeHealthReport Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event EventHandler<RuntimeHealthReport>? Updated;

    public void MarkStarting()
    {
        Publish(CreateLifecycleReport(RuntimeLifecycleState.Starting, RuntimeHealthStatus.Degraded, "Runtime is starting."));
    }

    public void MarkReady(string? reason = null)
    {
        Publish(CreateLifecycleReport(RuntimeLifecycleState.Ready, RuntimeHealthStatus.Healthy, reason ?? "Runtime host skeleton is ready."));
    }

    public void MarkRecovering(string? reason = null)
    {
        Publish(CreateLifecycleReport(RuntimeLifecycleState.Recovering, RuntimeHealthStatus.Degraded, reason ?? "Runtime is recovering and gated."));
    }

    public void MarkStopping()
    {
        Publish(CreateLifecycleReport(RuntimeLifecycleState.Stopping, RuntimeHealthStatus.Degraded, "Runtime is stopping."));
    }

    public void MarkStopped()
    {
        Publish(CreateLifecycleReport(RuntimeLifecycleState.Stopped, RuntimeHealthStatus.Unhealthy, "Runtime stopped."));
    }

    public void Heartbeat()
    {
        lock (_publishGate)
        {
            RuntimeHealthReport next;
            lock (_gate)
            {
                next = _current.WithObservedAt(_clock.UtcNow);
                _current = next;
            }

            RaiseUpdated(next);
        }
    }

    private RuntimeHealthReport CreateLifecycleReport(
        RuntimeLifecycleState state,
        RuntimeHealthStatus status,
        string reason)
    {
        var isReady = state == RuntimeLifecycleState.Ready;
        var detail = isReady ? "Host lifecycle is ready." : $"Host lifecycle is {state}.";
        return RuntimeHealthReport.Create(
            _instanceName,
            state,
            status,
            _clock.UtcNow,
            [new RuntimeReadinessCheck(HostLifecycleCheckName, isReady, detail)],
            reason);
    }

    private void Publish(RuntimeHealthReport report)
    {
        lock (_publishGate)
        {
            lock (_gate)
            {
                _current = report;
            }

            RaiseUpdated(report);
        }
    }

    private void RaiseUpdated(RuntimeHealthReport report)
    {
        var handlers = Updated;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((EventHandler<RuntimeHealthReport>)handler)(this, report);
            }
            catch (Exception exception)
            {
                LogHealthHandlerFailed(_logger, exception);
            }
        }
    }

    [LoggerMessage(
        EventId = 1006,
        EventName = "RuntimeHealthHandlerFailed",
        Level = LogLevel.Error,
        Message = "event=runtime.health-handler-failed")]
    private static partial void LogHealthHandlerFailed(ILogger logger, Exception exception);
}