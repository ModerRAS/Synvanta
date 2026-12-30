using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only weekly-reward claim attempt ledger.</summary>
public sealed record WeeklyRewardClaimAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForPeriod(string periodKey)
    {
        if (!WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey))
            throw new ArgumentException("A 1..64 UTF-8 byte period key is required.", nameof(periodKey));
        var directory = Path.GetDirectoryName(AttemptStorePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(AttemptStorePath) + "-archive-"
            + WeeklyRewardClaimAttemptArchiveFileResolver.EncodePeriodKey(periodKey) + Path.GetExtension(AttemptStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class WeeklyRewardClaimAttemptHostComposition
{
    /// <summary>
    /// Registers the local attempt file store, its per-week archive resolver and the
    /// default-off local entry. Deliberately does not register IStrategy, an executor,
    /// transport or receipt sender: reservation, pending, confirmation, unknown lock,
    /// rejection and archiving stay local and no claim request is ever dispatched.
    /// Registration never reads, writes or reserves anything; archive and reserve
    /// actions happen only when a caller invokes them.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldWeeklyRewardClaimAttempt(this IServiceCollection services,
        WeeklyRewardClaimAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new WeeklyRewardClaimAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IWeeklyRewardClaimAttemptArchiveResolver>(sp =>
            new WeeklyRewardClaimAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new WeeklyRewardClaimAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new WeeklyRewardClaimAttemptLocalEntry(
            sp.GetRequiredService<WeeklyRewardClaimAttemptFileStore>(),
            sp.GetRequiredService<IWeeklyRewardClaimAttemptArchiveResolver>()));
        return services;
    }
}