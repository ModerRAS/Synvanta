using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Contracts.State;

public sealed record StateCheckpoint(
    CheckpointId Id,
    ProjectionRevision Revision,
    long ThroughIngestSequence,
    StateProjection Projection,
    string ContentSha256,
    UtcInstant CreatedAt,
    string Reason);

public interface IStateCheckpointRepository
{
    ValueTask AddAsync(StateCheckpoint checkpoint, CancellationToken cancellationToken = default);

    ValueTask<StateCheckpoint?> GetLatestAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<StateCheckpoint>> ListAsync(int limit = 100, CancellationToken cancellationToken = default);
}