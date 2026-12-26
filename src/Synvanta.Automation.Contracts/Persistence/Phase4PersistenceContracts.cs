using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Persistence;

public interface IScheduleRepository
{
    ValueTask AddAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default);
    ValueTask<ScheduleDefinition?> GetAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ScheduleDefinition>> ListAsync(CancellationToken cancellationToken = default);
    ValueTask SaveAsync(ScheduleDefinition expected, ScheduleDefinition updated, CancellationToken cancellationToken = default);
    /// <summary>Returns false when an occurrence for the same schedule/time already exists.</summary>
    ValueTask<bool> TryAddOccurrenceAsync(ScheduleOccurrence occurrence, CancellationToken cancellationToken = default);
    ValueTask<ScheduleOccurrence?> GetOccurrenceAsync(ScheduleId scheduleId, UtcInstant scheduledFor, CancellationToken cancellationToken = default);
    ValueTask SaveOccurrenceAsync(ScheduleOccurrence expected, ScheduleOccurrence updated, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ScheduleOccurrence>> ListUnresolvedOccurrencesAsync(CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ScheduleOccurrence>> ListOccurrencesAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default);
}