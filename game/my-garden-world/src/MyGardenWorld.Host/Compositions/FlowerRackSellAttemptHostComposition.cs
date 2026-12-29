using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host;

public sealed record FlowerRackSellAttemptHostConfiguration(string AttemptFilePath)
{
    /// <summary>Per-month archive shard path for a yyyy-MM month key, beside the live
    /// attempt file: <c>flower-rack-sell-attempts-archive-2026-12.json</c>. Monthly sharding
    /// keeps each month's archive under its own capacity, independent of the live ledger cap.
    /// The parent directory is preserved (the path is made absolute first, then the directory
    /// is kept and only the file name gains the -archive-yyyy-MM suffix), so the archive lives
    /// beside the live ledger instead of in the process working directory. Same JSON v1 format.</summary>
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!FlowerRackSellAttemptArchiveFileResolver.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        return DeriveArchivePath(AttemptFilePath, "-archive-" + monthKey);
    }

    private static string DeriveArchivePath(string attemptFilePath, string suffix)
    {
        if (string.IsNullOrWhiteSpace(attemptFilePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(attemptFilePath));
        var fullPath = Path.GetFullPath(attemptFilePath);
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(fullPath) + suffix + Path.GetExtension(fullPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
};

/// <summary>
/// Registers only the local flower-rack sell attempt file store, configuration, a per-month
/// archive resolver and the default-off local archive entry point. Deliberately does not
/// register any strategy, executor, transport, receipt sender or write path; no request is
/// ever sent from here. The entry point is registered but never invoked automatically; a
/// caller must call it explicitly to archive or reserve.
/// </summary>
public static class FlowerRackSellAttemptHostComposition
{
    public static IServiceCollection AddMyGardenWorldFlowerRackSellAttempt(this IServiceCollection services, FlowerRackSellAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptFilePath))
            throw new ArgumentException("A nonblank flower-rack sell attempt file path is required.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackSellAttemptFileStore(configuration.AttemptFilePath, storage), configuration.AttemptFilePath);
        // Monthly shards are created per month on demand, so they cannot be singletons keyed
        // by store type; the resolver owns the month -> path mapping instead. It is built from
        // the single IAtomicLedgerStorage instance and creates a fresh narrow-port store per
        // month on demand; no concrete file storage is constructed inside Game code.
        services.AddSingleton<IFlowerRackSellAttemptArchiveResolver>(sp =>
            new FlowerRackSellAttemptArchiveFileResolver(
                configuration.AttemptFilePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new FlowerRackSellAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new FlowerRackSellAttemptLocalEntry(
            sp.GetRequiredService<FlowerRackSellAttemptFileStore>(),
            sp.GetRequiredService<IFlowerRackSellAttemptArchiveResolver>()));
        return services;
    }
}