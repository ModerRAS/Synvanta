using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only garden-land action attempt ledger.</summary>
public sealed record GardenLandActionAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!GardenLandActionAttemptRules.IsValidMonthKey(monthKey))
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

public static class GardenLandActionAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no water/plant/speedup request is ever dispatched. The archive resolver and local entry
    /// are registered for explicit caller use only; registration never archives or reserves anything.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldGardenLandActionAttempt(this IServiceCollection services,
        GardenLandActionAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new GardenLandActionAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IGardenLandActionAttemptArchiveResolver>(sp =>
            new GardenLandActionAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new GardenLandActionAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new GardenLandActionAttemptLocalEntry(
            sp.GetRequiredService<GardenLandActionAttemptFileStore>(),
            sp.GetRequiredService<IGardenLandActionAttemptArchiveResolver>()));
        return services;
    }
}
