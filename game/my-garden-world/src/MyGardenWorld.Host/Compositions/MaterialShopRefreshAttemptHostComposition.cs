using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the material-shop refresh attempt ledger.</summary>
public sealed record MaterialShopRefreshAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!MaterialShopRefreshAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        if (string.IsNullOrWhiteSpace(AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.");
        var fullPath = Path.GetFullPath(AttemptStorePath);
        var directory = Path.GetDirectoryName(fullPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(fullPath) + "-archive-" + monthKey + Path.GetExtension(fullPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}

public static class MaterialShopRefreshAttemptHostComposition
{
    /// <summary>
    /// Registers the live file store, coordinator, per-month archive resolver (built from the
    /// singleton <see cref="IAtomicLedgerStorage"/>) and the manual local entry. The local entry
    /// is never invoked automatically; archiving and checked reservation stay explicit-only.
    /// </summary>
    public static IServiceCollection AddMaterialShopRefreshAttempt(this IServiceCollection services, string attemptStorePath)
        => AddMaterialShopRefreshAttempt(services, new MaterialShopRefreshAttemptHostConfiguration(attemptStorePath));

    public static IServiceCollection AddMaterialShopRefreshAttempt(this IServiceCollection services, MaterialShopRefreshAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MaterialShopRefreshAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        if (!services.Any(d => d.ServiceType == typeof(MaterialShopRefreshAttemptCoordinator)))
            services.AddSingleton(sp => new MaterialShopRefreshAttemptCoordinator(sp.GetRequiredService<MaterialShopRefreshAttemptFileStore>()));
        services.AddSingleton<IMaterialShopRefreshAttemptArchiveResolver>(sp =>
            new MaterialShopRefreshAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new MaterialShopRefreshAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new MaterialShopRefreshAttemptLocalEntry(
            sp.GetRequiredService<MaterialShopRefreshAttemptFileStore>(),
            sp.GetRequiredService<IMaterialShopRefreshAttemptArchiveResolver>()));
        return services;
    }
}