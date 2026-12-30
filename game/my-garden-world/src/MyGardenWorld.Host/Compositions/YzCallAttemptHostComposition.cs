using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only yz call attempt ledger.</summary>
public sealed record YzCallAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!YzCallAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(AttemptStorePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(AttemptStorePath) + "-archive-" + monthKey + Path.GetExtension(AttemptStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class YzCallAttemptHostComposition
{
    /// <summary>
    /// Registers the local attempt file store, its monthly archive resolver and the default-off
    /// local entry. Deliberately does not register IStrategy, an executor, transport or receipt
    /// sender: reservation, attempt marking and archiving stay local and no yz call request is
    /// ever dispatched. Registration never reads, writes or reserves anything; archive and
    /// reserve actions happen only when a caller invokes them.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldYzCallAttempt(this IServiceCollection services,
        YzCallAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new YzCallAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IYzCallAttemptArchiveResolver>(sp =>
            new YzCallAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new YzCallAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new YzCallAttemptLocalEntry(
            sp.GetRequiredService<YzCallAttemptFileStore>(),
            sp.GetRequiredService<IYzCallAttemptArchiveResolver>()));
        return services;
    }
}
