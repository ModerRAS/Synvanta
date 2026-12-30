using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only pearl daily-free attempt ledger.</summary>
public sealed record PearlDailyFreeAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!PearlDailyFreeAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var fullPath = Path.GetFullPath(AttemptStorePath);
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(fullPath) + "-archive-" + monthKey + Path.GetExtension(fullPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class PearlDailyFreeAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store, its monthly archive resolver and the
    /// default-off local entry. Deliberately does not register IStrategy, an executor, transport
    /// or receipt sender: reservation, pending, confirmation, unknown lock and rejection stay local
    /// and no daily-free claim request is ever dispatched. Registration never reads, writes or
    /// reserves anything; archive and reserve actions happen only when a caller invokes them.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldPearlDailyFreeAttempt(this IServiceCollection services,
        PearlDailyFreeAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new PearlDailyFreeAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IPearlDailyFreeAttemptArchiveResolver>(sp =>
            new PearlDailyFreeAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new PearlDailyFreeAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new PearlDailyFreeAttemptLocalEntry(
            sp.GetRequiredService<PearlDailyFreeAttemptFileStore>(),
            sp.GetRequiredService<IPearlDailyFreeAttemptArchiveResolver>()));
        return services;
    }
}