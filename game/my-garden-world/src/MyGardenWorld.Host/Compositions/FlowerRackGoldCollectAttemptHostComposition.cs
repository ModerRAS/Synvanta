using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;

namespace MyGardenWorld.Host;

public sealed record FlowerRackGoldCollectAttemptHostConfiguration(string AttemptFilePath);

/// <summary>
/// Registers only the local flower-rack gold-collect attempt file store and configuration. Deliberately does not
/// register any strategy, executor, transport, receipt sender or write path; no request is ever sent from here.
/// </summary>
public static class FlowerRackGoldCollectAttemptHostComposition
{
    public static IServiceCollection AddMyGardenWorldFlowerRackGoldCollectAttempt(this IServiceCollection services, FlowerRackGoldCollectAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptFilePath))
            throw new ArgumentException("A nonblank flower-rack gold-collect attempt file path is required.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackGoldCollectAttemptFileStore(configuration.AttemptFilePath, storage), configuration.AttemptFilePath);
        return services;
    }
}
