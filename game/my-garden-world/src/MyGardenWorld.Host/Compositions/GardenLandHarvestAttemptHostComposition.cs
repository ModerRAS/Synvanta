using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only garden-land harvest attempt ledger.</summary>
public sealed record GardenLandHarvestAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!GardenLandHarvestAttemptRules.IsValidMonthKey(monthKey))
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

public static class GardenLandHarvestAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store, configuration, archive resolver and local entry.
    /// Deliberately does not register IStrategy, an executor, transport or receipt sender: reservation,
    /// pending, confirmation, unknown lock and rejection stay local and no harvest request is ever
    /// dispatched. The local entry is registered but never invoked automatically.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldGardenLandHarvestAttempt(this IServiceCollection services,
        GardenLandHarvestAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new GardenLandHarvestAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IGardenLandHarvestAttemptArchiveResolver>(sp =>
            new GardenLandHarvestAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new GardenLandHarvestAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new GardenLandHarvestAttemptLocalEntry(
            sp.GetRequiredService<GardenLandHarvestAttemptFileStore>(),
            sp.GetRequiredService<IGardenLandHarvestAttemptArchiveResolver>()));
        return services;
    }
}