using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only material-shop purchase attempt ledger.</summary>
public sealed record MaterialShopPurchaseAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!MaterialShopPurchaseAttemptRules.IsValidMonthKey(monthKey))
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

public static class MaterialShopPurchaseAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store, configuration, month archive resolver and local entry.
    /// Deliberately does not register IStrategy, an executor, transport or receipt sender: reservation,
    /// pending, confirmation, unknown lock, rejection and monthly archiving stay local and no purchase
    /// request is ever dispatched. The local entry is never invoked automatically.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMaterialShopPurchaseAttempt(this IServiceCollection services,
        MaterialShopPurchaseAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MaterialShopPurchaseAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IMaterialShopPurchaseAttemptArchiveResolver>(sp =>
            new MaterialShopPurchaseAttemptArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new MaterialShopPurchaseAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new MaterialShopPurchaseAttemptLocalEntry(
            sp.GetRequiredService<MaterialShopPurchaseAttemptFileStore>(),
            sp.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>()));
        return services;
    }
}
