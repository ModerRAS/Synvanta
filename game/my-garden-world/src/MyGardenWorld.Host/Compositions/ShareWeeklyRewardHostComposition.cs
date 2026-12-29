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
        services.RegisterFileStoreOnce(() => new ShareRewardAttemptFileStore(configuration.ShareAttemptStorePath), configuration.ShareAttemptStorePath);
        services.RegisterFileStoreOnce(() => new ShareRewardCultivationCooldownFileStore(configuration.ShareCultivationCooldownStorePath), configuration.ShareCultivationCooldownStorePath);
        services.RegisterFileStoreOnce(() => new WeeklyRewardActionCooldownFileStore(configuration.WeeklyActionCooldownStorePath), configuration.WeeklyActionCooldownStorePath);
        services.RegisterFileStoreOnce(() => new WeeklyRewardRoundBudgetFileStore(configuration.WeeklyRoundBudgetStorePath), configuration.WeeklyRoundBudgetStorePath);
        return services;
    }
}

