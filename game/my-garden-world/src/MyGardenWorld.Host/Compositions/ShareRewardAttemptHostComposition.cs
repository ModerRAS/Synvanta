using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ShareRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only share-reward attempt ledger.</summary>
public sealed record ShareRewardAttemptHostConfiguration(string AttemptStorePath);

public static class ShareRewardAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no share-reward request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldShareRewardAttempt(this IServiceCollection services,
        ShareRewardAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ShareRewardAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}