using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only benefit-box draw attempt ledger.</summary>
public sealed record BenefitBoxDrawAttemptHostConfiguration(string AttemptStorePath)
{
    /// <summary>Archive ledger path derived from the live attempt store path. The parent
    /// directory is preserved (the path is made absolute first, then the directory is kept
    /// and only the file name gains the -archive suffix), so the archive lives beside the
    /// live ledger instead of in the process working directory. Same JSON v1 format.</summary>
    public string ArchiveStorePath => DeriveArchivePath(AttemptStorePath, "-archive");

    /// <summary>Per-month archive shard path for a yyyy-MM month key, beside the base archive
    /// file: <c>benefit-box-draw-attempts-archive-2026-12.json</c>. Monthly sharding keeps each
    /// month's archive under its own capacity, independent of the live ledger cap.</summary>
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!BenefitBoxDrawAttemptArchiveFileResolver.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        return DeriveArchivePath(AttemptStorePath, "-archive-" + monthKey);
    }

    private static string DeriveArchivePath(string attemptStorePath, string suffix)
    {
        if (string.IsNullOrWhiteSpace(attemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(attemptStorePath));
        var fullPath = Path.GetFullPath(attemptStorePath);
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(fullPath) + suffix + Path.GetExtension(fullPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class BenefitBoxDrawAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store, configuration, the single legacy archive
    /// store, a per-month archive resolver and the default-off local archive entry point.
    /// Deliberately does not register IStrategy, an executor, transport or receipt sender:
    /// reservation, pending, confirmation, unknown lock and rejection stay local and no
    /// benefit-box draw request is ever dispatched. The entry point is registered but never
    /// invoked automatically; a caller must call it explicitly to archive or reserve.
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
        services.RegisterFileStoreOnce(storage => new BenefitBoxDrawAttemptArchiveFileStore(configuration.ArchiveStorePath, storage), configuration.ArchiveStorePath);
        // Monthly shards are created per month on demand, so they cannot be singletons keyed
        // by store type; the resolver owns the month -> path mapping instead.
        services.AddSingleton<IBenefitBoxDrawAttemptArchiveResolver>(sp =>
            new BenefitBoxDrawAttemptArchiveFileResolver(
                configuration.ArchiveStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new BenefitBoxDrawAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new BenefitBoxDrawAttemptLocalEntry(
            sp.GetRequiredService<BenefitBoxDrawAttemptFileStore>(),
            sp.GetRequiredService<IBenefitBoxDrawAttemptArchiveResolver>()));
        return services;
    }
}
