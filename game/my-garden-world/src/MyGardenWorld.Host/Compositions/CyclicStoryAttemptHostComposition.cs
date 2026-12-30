using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only cyclic-story attempt ledger.</summary>
public sealed record CyclicStoryAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForPeriod(string periodKey)
    {
        if (!CyclicStoryAttemptRules.IsValidPeriodKey(periodKey))
            throw new ArgumentException("A 1..64 UTF-8 byte period key is required.", nameof(periodKey));
        var directory = Path.GetDirectoryName(AttemptStorePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(AttemptStorePath) + "-archive-"
            + CyclicStoryAttemptArchiveFileResolver.EncodePeriodKey(periodKey) + Path.GetExtension(AttemptStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class CyclicStoryAttemptHostComposition
{
    /// <summary>
    /// Registers the local attempt file store, its per-period archive resolver and the
    /// default-off local entry. Deliberately does not register IStrategy, an executor,
    /// transport, receipt sender or background worker: reservation, pending,
    /// confirmation, unknown handling and archiving stay local and no request is ever
    /// dispatched. Registration never reads, writes or reserves anything; archive and
    /// reserve actions happen only when a caller invokes them.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCyclicStoryAttempt(this IServiceCollection services,
        CyclicStoryAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CyclicStoryAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<ICyclicStoryAttemptArchiveResolver>(sp =>
            new CyclicStoryAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new CyclicStoryAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new CyclicStoryAttemptLocalEntry(
            sp.GetRequiredService<CyclicStoryAttemptFileStore>(),
            sp.GetRequiredService<ICyclicStoryAttemptArchiveResolver>()));
        return services;
    }
}
