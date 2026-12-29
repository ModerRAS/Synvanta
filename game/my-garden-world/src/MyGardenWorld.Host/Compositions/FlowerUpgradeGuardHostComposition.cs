using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host;

/// <summary>Explicit dependencies for optional flower-upgrade observation/evaluation adapters. There is no strategy or dispatcher.</summary>
public sealed record FlowerUpgradeGuardHostAdapterConfiguration(
    FlowerUpgradeGuardEngineInputs Inputs,
    IFlowerUpgradeGuardStateSource StateSource,
    IClock Clock,
    TimeZoneInfo TimeZone);

public static class FlowerUpgradeGuardHostComposition
{
    /// <summary>
    /// Registers evaluation-only flower-upgrade adapters. Deliberately does not register IStrategy, an executor,
    /// transport, ledger writes, cooldown recording, or any background service.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerUpgradeGuardAdapters(
        this IServiceCollection services,
        FlowerUpgradeGuardHostAdapterConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configuration.Inputs);
        ArgumentNullException.ThrowIfNull(configuration.StateSource);
        ArgumentNullException.ThrowIfNull(configuration.Clock);
        ArgumentNullException.ThrowIfNull(configuration.TimeZone);
        services.AddSingleton(configuration);
        services.AddSingleton<IGameStateSchema, FlowerUpgradeGuardGameSchema>();
        services.AddSingleton<IObservationNormalizer, FlowerUpgradeGuardObservationNormalizer>();
        services.AddSingleton<IActionCatalog, FlowerUpgradeGuardActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator>(_ => new FlowerUpgradeGuardPreconditionEvaluator(
            configuration.Inputs, configuration.StateSource, configuration.Clock, configuration.TimeZone));
        services.AddSingleton<IActionVerifier, FlowerUpgradeGuardVerifier>();
        return services;
    }
}
