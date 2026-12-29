using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Game.WeeklyRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only share and weekly reward stores.</summary>
public sealed record ShareWeeklyRewardHostConfiguration(
    string ShareAttemptStorePath,
    string ShareCultivationCooldownStorePath,
    string WeeklyActionCooldownStorePath,
    string WeeklyRoundBudgetStorePath);

public static class ShareWeeklyRewardHostComposition
{
    /// <summary>
    /// Registers only the local attempt, cooldown and budget file stores and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: attempts are never dispatched and
    /// budgets never confirm a reward.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldShareWeeklyReward(this IServiceCollection services,
        ShareWeeklyRewardHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.ShareAttemptStorePath)
            || string.IsNullOrWhiteSpace(configuration.ShareCultivationCooldownStorePath)
            || string.IsNullOrWhiteSpace(configuration.WeeklyActionCooldownStorePath)
            || string.IsNullOrWhiteSpace(configuration.WeeklyRoundBudgetStorePath))
            throw new ArgumentException("All store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ShareRewardAttemptFileStore(configuration.ShareAttemptStorePath, storage), configuration.ShareAttemptStorePath);
        services.RegisterFileStoreOnce(storage => new ShareRewardCultivationCooldownFileStore(configuration.ShareCultivationCooldownStorePath, storage), configuration.ShareCultivationCooldownStorePath);
        services.RegisterFileStoreOnce(storage => new WeeklyRewardActionCooldownFileStore(configuration.WeeklyActionCooldownStorePath, storage), configuration.WeeklyActionCooldownStorePath);
        services.RegisterFileStoreOnce(storage => new WeeklyRewardRoundBudgetFileStore(configuration.WeeklyRoundBudgetStorePath, storage), configuration.WeeklyRoundBudgetStorePath);
        return services;
    }
}

