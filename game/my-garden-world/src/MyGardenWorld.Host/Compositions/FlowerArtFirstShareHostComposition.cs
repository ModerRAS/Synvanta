using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only flower-art first-share ledger.</summary>
public sealed record FlowerArtFirstShareHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!FlowerArtFirstShareRules.IsValidMonthKey(monthKey))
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

public static class FlowerArtFirstShareHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store, the archive resolver and the local entry point.
    /// Deliberately does not register IStrategy, an executor, transport or receipt sender, and the
    /// local entry is never invoked automatically: reservation, pending and confirmation stay local
    /// and the share is never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerArtFirstShare(this IServiceCollection services,
        FlowerArtFirstShareHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerArtFirstShareFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IFlowerArtFirstShareArchiveResolver>(sp =>
            new FlowerArtFirstShareArchiveFileResolver(
                configuration.AttemptStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new FlowerArtFirstShareArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new FlowerArtFirstShareLocalEntry(
            sp.GetRequiredService<FlowerArtFirstShareFileStore>(),
            sp.GetRequiredService<IFlowerArtFirstShareArchiveResolver>()));
        return services;
    }
}
