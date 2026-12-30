using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only resident-milestone attempt ledger.</summary>
public sealed record ResidentMilestoneAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!ResidentMilestoneAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(AttemptStorePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(AttemptStorePath) + "-archive-" + monthKey + Path.GetExtension(AttemptStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class ResidentMilestoneAttemptHostComposition
{
    /// <summary>
    /// Registers the local attempt file store, its monthly archive resolver and the default-off local
    /// entry. Deliberately does not register IStrategy, an executor, transport or receipt sender:
    /// reservation, pending, confirmation and rejection stay local and no milestone claim request is
    /// ever dispatched. Registration never reads, writes or reserves anything; archive and reserve
    /// actions happen only when a caller invokes them.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldResidentMilestoneAttempt(this IServiceCollection services,
        ResidentMilestoneAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ResidentMilestoneAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IResidentMilestoneAttemptArchiveResolver>(sp =>
            new ResidentMilestoneAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new ResidentMilestoneAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new ResidentMilestoneAttemptLocalEntry(
            sp.GetRequiredService<ResidentMilestoneAttemptFileStore>(),
            sp.GetRequiredService<IResidentMilestoneAttemptArchiveResolver>()));
        return services;
    }
}