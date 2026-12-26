using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Scheduling;

public readonly record struct ScheduleId(Guid Value)
{
    public static ScheduleId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct OccurrenceId(Guid Value)
{
    public static OccurrenceId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public enum ScheduleKind { OneShot = 0, FixedInterval = 1, ConditionWatch = 2 }

public enum ScheduleState { Active = 0, Paused = 1, Completed = 2, Cancelled = 3 }

public enum ScheduleOccurrenceStatus { Claimed = 0, Completed = 1, Skipped = 2, Expired = 3 }

public enum ConditionTruth { True = 0, False = 1, Unknown = 2 }

public sealed record TriggerCondition(DomainContractRef Contract, DomainObject Arguments);

public sealed record ScheduleDefinition(
    ScheduleId Id,
    string Name,
    ScheduleKind Kind,
    UtcInstant CreatedAt,
    UtcInstant? RunAt,
    TimeSpan? Interval,
    TriggerCondition? Condition,
    bool Enabled,
    ScheduleState State,
    bool Armed,
    UtcInstant? NextDueAt,
    long RowVersion)
{
    /// <summary>Highest ingest sequence observed when ConditionWatch last evaluated; re-evaluation needs a newer committed observation.</summary>
    public long EvaluationWatermarkSequence { get; init; }
}

public sealed record ScheduleOccurrence(
    OccurrenceId Id,
    ScheduleId ScheduleId,
    UtcInstant ScheduledFor,
    long WatermarkIngestSequence,
    ScheduleOccurrenceStatus Status,
    UtcInstant ClaimedAt,
    UtcInstant? ResolvedAt,
    string? ReasonCode,
    ObservationId? RefreshObservationId,
    IReadOnlyList<DecisionId> DecisionIds);

public sealed record TriggerInfo(OccurrenceId OccurrenceId, ScheduleId ScheduleId, UtcInstant ScheduledFor, ObservationId RefreshObservationId);

public interface ITriggerConditionEvaluator
{
    DomainContractRef Contract { get; }

    ConditionTruth Evaluate(DomainObject arguments, StateProjection projection);
}

public interface IScheduler
{
    ValueTask<ScheduleDefinition> AddAsync(ScheduleDefinition definition, CancellationToken cancellationToken = default);

    ValueTask<ScheduleDefinition?> GetScheduleAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ScheduleDefinition>> ListSchedulesAsync(CancellationToken cancellationToken = default);

    ValueTask<bool> SetEnabledAsync(ScheduleId scheduleId, bool enabled, UtcInstant now, CancellationToken cancellationToken = default);

    ValueTask<bool> CancelAsync(ScheduleId scheduleId, UtcInstant now, CancellationToken cancellationToken = default);

    ValueTask<bool> ResumeAsync(ScheduleId scheduleId, UtcInstant now, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ScheduleOccurrence>> ListOccurrencesAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default);

    /// <summary>Claims due schedules (one durable occurrence per schedule/time), then refreshes observations and evaluates them. Returns the number of occurrences newly claimed by this call; reevaluation alone does not count.</summary>
    ValueTask<int> RunAsync(UtcInstant now, CancellationToken cancellationToken = default);

    /// <summary>R6: expires unresolved claims, advances fixed schedules past missed times without catch-up, and preserves condition arming metadata. Returns the number of repaired claims or schedules, not the number of triggers executed (R6 never triggers).</summary>
    ValueTask<int> RecoverAsync(UtcInstant now, CancellationToken cancellationToken = default);
}
