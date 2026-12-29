using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Cultivation;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only cultivation attempt and cooldown stores.</summary>
public sealed record CultivationActivityHostConfiguration(string AttemptStorePath, string CooldownStorePath);

public static class CultivationActivityHostComposition
{
    /// <summary>
    /// Registers only the local attempt and cooldown file stores and configuration. Deliberately does not register
    /// IStrategy, an executor, transport or any dispatcher: attempts are never dispatched and cooldowns never
    /// confirm a successful cultivation.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCultivationActivity(this IServiceCollection services,
        CultivationActivityHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath) || string.IsNullOrWhiteSpace(configuration.CooldownStorePath))
            throw new ArgumentException("Attempt and cooldown store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CultivationAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.RegisterFileStoreOnce(storage => new CultivationCooldownFileStore(configuration.CooldownStorePath, storage), configuration.CooldownStorePath);
        return services;
    }
}

