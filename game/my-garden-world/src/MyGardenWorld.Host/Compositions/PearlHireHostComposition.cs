using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only pearl hire attempt ledger.</summary>
public sealed record PearlHireHostConfiguration(string AttemptStorePath);

public static class PearlHireHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: planning, reservation and confirmation stay local and the
    /// hire is never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldPearlHire(this IServiceCollection services,
        PearlHireHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new PearlHireAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}