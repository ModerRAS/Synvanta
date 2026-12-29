using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ExperienceGuard;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only experience-guard follow state store.</summary>
public sealed record ExperienceGuardFollowStateHostConfiguration(string FollowStateStorePath);

public static class ExperienceGuardFollowStateHostComposition
{
    /// <summary>
    /// Registers only the local follow-state file store and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: no level observation
    /// and no action is sent.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldExperienceGuardFollowState(this IServiceCollection services,
        ExperienceGuardFollowStateHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.FollowStateStorePath))
            throw new ArgumentException("Follow state store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ExperienceGuardFollowStateStore(configuration.FollowStateStorePath, storage), configuration.FollowStateStorePath);
        return services;
    }
}
