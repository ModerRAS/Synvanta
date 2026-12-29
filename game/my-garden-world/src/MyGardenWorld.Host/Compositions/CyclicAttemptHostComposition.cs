using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only cyclic attempt ledger stores.</summary>
public sealed record CyclicAttemptHostConfiguration(
    string CyclicStoryAttemptStorePath,
    string CyclicNoteAttemptStorePath);

public static class CyclicAttemptHostComposition
{
    /// <summary>
    /// Registers only the local cyclic-story and cyclic-note attempt file stores and configuration.
    /// Deliberately does not register IStrategy, an executor, transport or any dispatcher: attempt
    /// ledgers are never dispatched, and receipt adoption still requires the bound-proof confirmation.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCyclicAttempts(this IServiceCollection services,
        CyclicAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.CyclicStoryAttemptStorePath)
            || string.IsNullOrWhiteSpace(configuration.CyclicNoteAttemptStorePath))
            throw new ArgumentException("All store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CyclicStoryAttemptFileStore(configuration.CyclicStoryAttemptStorePath, storage), configuration.CyclicStoryAttemptStorePath);
        services.RegisterFileStoreOnce(storage => new CyclicNoteAttemptFileStore(configuration.CyclicNoteAttemptStorePath, storage), configuration.CyclicNoteAttemptStorePath);
        return services;
    }
}