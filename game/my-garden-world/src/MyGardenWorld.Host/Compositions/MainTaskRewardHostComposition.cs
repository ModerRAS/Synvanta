using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only main-task reward attempt and round stores.</summary>
public sealed record MainTaskRewardHostConfiguration(string AttemptStorePath, string RoundStorePath);

public static class MainTaskRewardHostComposition
{
    /// <summary>
    /// Registers only the local attempt and round file stores and configuration. Deliberately does not register
    /// IStrategy, an executor, transport or any dispatcher: attempts are never dispatched and rounds never
    /// confirm a reward.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMainTaskReward(this IServiceCollection services,
        MainTaskRewardHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath) || string.IsNullOrWhiteSpace(configuration.RoundStorePath))
            throw new ArgumentException("Attempt and round store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(() => new MainTaskRewardAttemptFileStore(configuration.AttemptStorePath), configuration.AttemptStorePath);
        services.RegisterFileStoreOnce(() => new MainTaskRewardRoundFileStore(configuration.RoundStorePath), configuration.RoundStorePath);
        return services;
    }
}

