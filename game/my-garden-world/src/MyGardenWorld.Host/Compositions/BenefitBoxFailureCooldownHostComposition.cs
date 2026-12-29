using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only benefit-box failure cooldown store.</summary>
public sealed record BenefitBoxFailureCooldownHostConfiguration(string FailureCooldownStorePath);

public static class BenefitBoxFailureCooldownHostComposition
{
    /// <summary>
    /// Registers only the local failure cooldown file store and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: no claim is sent and no
    /// reward is confirmed.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldBenefitBoxFailureCooldown(this IServiceCollection services,
        BenefitBoxFailureCooldownHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.FailureCooldownStorePath))
            throw new ArgumentException("Failure cooldown store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new BenefitBoxFailureCooldownStore(configuration.FailureCooldownStorePath, storage), configuration.FailureCooldownStorePath);
        return services;
    }
}
