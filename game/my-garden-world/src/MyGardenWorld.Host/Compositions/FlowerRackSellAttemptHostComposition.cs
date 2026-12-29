using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;

namespace MyGardenWorld.Host;

public sealed record FlowerRackSellAttemptHostConfiguration(string AttemptFilePath);

/// <summary>
/// Registers only the local flower-rack sell attempt file store and configuration. Deliberately does not
/// register any strategy, executor, transport, receipt sender or write path; no request is ever sent from here.
/// </summary>
public static class FlowerRackSellAttemptHostComposition
{
    public static IServiceCollection AddMyGardenWorldFlowerRackSellAttempt(this IServiceCollection services, FlowerRackSellAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptFilePath))
            throw new ArgumentException("A nonblank flower-rack sell attempt file path is required.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackSellAttemptFileStore(configuration.AttemptFilePath, storage), configuration.AttemptFilePath);
        return services;
    }
}
