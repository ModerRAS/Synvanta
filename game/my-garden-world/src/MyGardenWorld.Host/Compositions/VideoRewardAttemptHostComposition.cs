using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only video-reward attempt ledger.</summary>
public sealed record VideoRewardAttemptHostConfiguration(string AttemptStorePath)
{
    /// <summary>Monthly archive path beside the live store, preserving parent directory and extension.</summary>
    public string ArchiveStorePathForMonth(string monthKey)
    {
        if (!VideoRewardAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A canonical yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(AttemptStorePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(AttemptStorePath) + "-archive-" + monthKey + Path.GetExtension(AttemptStorePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
};

public static class VideoRewardAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation and rejection stay local
    /// and no share request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldVideoRewardAttempt(this IServiceCollection services,
        VideoRewardAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new VideoRewardAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        services.AddSingleton<IVideoRewardAttemptArchiveResolver>(sp => new VideoRewardAttemptArchiveFileResolver(
            configuration.AttemptStorePath, sp.GetRequiredService<IAtomicLedgerStorage>(),
            (path, storage) => new VideoRewardAttemptArchiveFileStore(path, storage)));
        services.AddSingleton(sp => new VideoRewardAttemptLocalEntry(
            sp.GetRequiredService<VideoRewardAttemptFileStore>(), sp.GetRequiredService<IVideoRewardAttemptArchiveResolver>()));
        return services;
    }
}
