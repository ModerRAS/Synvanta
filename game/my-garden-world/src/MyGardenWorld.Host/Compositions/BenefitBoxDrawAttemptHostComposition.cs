using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only benefit-box draw attempt ledger.</summary>
public sealed record BenefitBoxDrawAttemptHostConfiguration(string AttemptStorePath);

public static class BenefitBoxDrawAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no benefit-box draw request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldBenefitBoxDrawAttempt(this IServiceCollection services,
        BenefitBoxDrawAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new BenefitBoxDrawAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
