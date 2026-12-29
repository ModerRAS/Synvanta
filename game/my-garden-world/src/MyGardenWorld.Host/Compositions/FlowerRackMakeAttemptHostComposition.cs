using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Host;

public sealed record FlowerRackMakeAttemptHostConfiguration(string AttemptStorePath)
{
    public string ArchiveStorePath => DeriveArchivePath(AttemptStorePath, "-archive");

    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!FlowerRackMakeAttemptRules.IsValidMonthKey(monthKey))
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

public static class FlowerRackMakeAttemptHostComposition
{
    public static IServiceCollection AddMyGardenWorldFlowerRackMakeAttempt(this IServiceCollection services,
        FlowerRackMakeAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackMakeAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IFlowerRackMakeAttemptArchiveResolver>(sp =>
            new FlowerRackMakeAttemptArchiveFileResolver(
                configuration.ArchiveStorePath,
                sp.GetRequiredService<IAtomicLedgerStorage>(),
                path => new FlowerRackMakeAttemptArchiveFileStore(path, sp.GetRequiredService<IAtomicLedgerStorage>())));
        services.AddSingleton(sp => new FlowerRackMakeAttemptLocalEntry(
            sp.GetRequiredService<FlowerRackMakeAttemptFileStore>(),
            sp.GetRequiredService<IFlowerRackMakeAttemptArchiveResolver>()));
        return services;
    }
}
