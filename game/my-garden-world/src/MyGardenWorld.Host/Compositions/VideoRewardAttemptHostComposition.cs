using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.VideoRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only video-reward attempt ledger.</summary>
public sealed record VideoRewardAttemptHostConfiguration(string AttemptStorePath);

public static class VideoRewardAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation and rejection stay local
    /// and no share request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldVideoRewardAttempt(this IServiceCollection services,
        VideoRewardAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new VideoRewardAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
