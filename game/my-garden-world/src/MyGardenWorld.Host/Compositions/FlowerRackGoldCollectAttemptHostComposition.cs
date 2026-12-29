using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host;

public sealed record FlowerRackGoldCollectAttemptHostConfiguration(string AttemptFilePath)
{
    /// <summary>Archive shard path for one yyyy-MM month: same parent directory and extension as the
    /// live store path, stem + "-archive-" + yyyy-MM.</summary>
    public static string ArchiveStorePathForMonth(string liveStorePath, string monthKey)
    {
        ArgumentNullException.ThrowIfNull(liveStorePath);
        if (string.IsNullOrWhiteSpace(liveStorePath))
            throw new ArgumentException("A nonblank flower-rack gold-collect attempt file path is required.", nameof(liveStorePath));
        if (!FlowerRackGoldCollectAttemptArchiveFileResolver.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(Path.GetFullPath(liveStorePath)) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(liveStorePath) + "-archive-" + monthKey + Path.GetExtension(liveStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

/// <summary>
/// Registers only the local flower-rack gold-collect attempt file store and configuration. Deliberately does not
/// register any strategy, executor, transport, receipt sender or write path; no request is ever sent from here.
/// </summary>
public static class FlowerRackGoldCollectAttemptHostComposition
{
    public static string ArchiveStorePathForMonth(string liveStorePath, string monthKey)
        => FlowerRackGoldCollectAttemptHostConfiguration.ArchiveStorePathForMonth(liveStorePath, monthKey);
    public static IServiceCollection AddMyGardenWorldFlowerRackGoldCollectAttempt(this IServiceCollection services, FlowerRackGoldCollectAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptFilePath))
            throw new ArgumentException("A nonblank flower-rack gold-collect attempt file path is required.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackGoldCollectAttemptFileStore(configuration.AttemptFilePath, storage), configuration.AttemptFilePath);
        // Archive shards are resolved per yyyy-MM from the same IAtomicLedgerStorage singleton that
        // backs the live store; the resolver never creates a concrete file store directly. The local
        // entry point is registered but never invoked automatically: no background task, no trigger.
        services.AddSingleton<IFlowerRackGoldCollectAttemptArchiveResolver>(sp => new FlowerRackGoldCollectAttemptArchiveFileResolver(
            configuration.AttemptFilePath,
            sp.GetRequiredService<IAtomicLedgerStorage>(),
            path => new FlowerRackGoldCollectAttemptFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton<FlowerRackGoldCollectAttemptLocalEntry>(sp => new FlowerRackGoldCollectAttemptLocalEntry(
            sp.GetRequiredService<FlowerRackGoldCollectAttemptFileStore>(),
            sp.GetRequiredService<IFlowerRackGoldCollectAttemptArchiveResolver>()));
        return services;
    }
}
