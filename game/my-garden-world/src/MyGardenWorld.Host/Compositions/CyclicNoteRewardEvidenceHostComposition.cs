using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only cyclic-note reward evidence sidecar store.</summary>
public sealed record CyclicNoteRewardEvidenceHostConfiguration(string EvidenceStorePath);

public static class CyclicNoteRewardEvidenceHostComposition
{
    /// <summary>
    /// Registers only the local reward evidence sidecar file store and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: evidence is never decided,
    /// validated or used to confirm a claim.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCyclicNoteRewardEvidence(this IServiceCollection services,
        CyclicNoteRewardEvidenceHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.EvidenceStorePath))
            throw new ArgumentException("Evidence store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CyclicNoteRewardEvidenceFileStore(configuration.EvidenceStorePath, storage), configuration.EvidenceStorePath);
        return services;
    }
}
