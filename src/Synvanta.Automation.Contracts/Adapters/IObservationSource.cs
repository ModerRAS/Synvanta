using Synvanta.Automation.Contracts.Observation;

namespace Synvanta.Automation.Contracts.Adapters;

/// <summary>Read-only observation source implemented by a game adapter or the fake external world.</summary>
public interface IObservationSource
{
    ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(
        RemotePosition? knownPosition, CancellationToken cancellationToken = default);

    ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken cancellationToken = default);
}
