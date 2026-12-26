namespace Synvanta.Automation.Contracts.Runtime;

/// <summary>An immutable health snapshot. Create instances through <see cref="Create"/>.</summary>
public sealed record RuntimeHealthReport
{
    private RuntimeHealthReport(
        string instanceName,
        RuntimeLifecycleState state,
        RuntimeHealthStatus status,
        bool isLive,
        bool isReady,
        UtcInstant observedAt,
        IReadOnlyList<RuntimeReadinessCheck> checks,
        string? reason)
    {
        InstanceName = instanceName;
        State = state;
        Status = status;
        IsLive = isLive;
        IsReady = isReady;
        ObservedAt = observedAt;
        Checks = checks;
        Reason = reason;
    }

    public string InstanceName { get; }

    public RuntimeLifecycleState State { get; }

    public RuntimeHealthStatus Status { get; }

    public bool IsLive { get; }

    public bool IsReady { get; }

    public UtcInstant ObservedAt { get; }

    public IReadOnlyList<RuntimeReadinessCheck> Checks { get; }

    public string? Reason { get; }

    public static RuntimeHealthReport Create(
        string instanceName,
        RuntimeLifecycleState state,
        RuntimeHealthStatus status,
        UtcInstant observedAt,
        IReadOnlyList<RuntimeReadinessCheck> checks,
        string? reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        ArgumentNullException.ThrowIfNull(checks);

        var snapshot = Array.AsReadOnly(checks.ToArray());
        var isLive = state is RuntimeLifecycleState.Starting
            or RuntimeLifecycleState.Recovering
            or RuntimeLifecycleState.Ready
            or RuntimeLifecycleState.Stopping;
        var isReady = isLive
            && state == RuntimeLifecycleState.Ready
            && status == RuntimeHealthStatus.Healthy
            && snapshot.Count > 0
            && snapshot.All(static check => check.IsReady);

        return new RuntimeHealthReport(
            instanceName,
            state,
            status,
            isLive,
            isReady,
            observedAt,
            snapshot,
            reason);
    }

    public RuntimeHealthReport WithObservedAt(UtcInstant observedAt)
    {
        return new RuntimeHealthReport(
            InstanceName,
            State,
            Status,
            IsLive,
            IsReady,
            observedAt,
            Checks,
            Reason);
    }

    public override string ToString() =>
        $"{InstanceName}: {State}/{Status} (live={IsLive}, ready={IsReady}) {Reason}";
}
