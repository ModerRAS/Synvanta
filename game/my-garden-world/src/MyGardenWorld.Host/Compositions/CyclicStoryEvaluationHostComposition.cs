using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the evaluation-only cyclic-story ledger adapters.</summary>
public sealed record CyclicStoryEvaluationHostConfiguration(
    CyclicStoryOrderPolicy Policy,
    CyclicStoryOrderReadModel Model,
    string PeriodKey);

public static class CyclicStoryEvaluationHostComposition
{
    /// <summary>
    /// Registers evaluation-only cyclic-story adapters. Deliberately does not register IStrategy,
    /// an executor, transport, attempt coordinator, or file storage: the registered action type
    /// can be catalogued, precondition-evaluated and verifier-evaluated, but never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCyclicStoryEvaluationAdapters(
        this IServiceCollection services,
        CyclicStoryEvaluationHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configuration.Policy);
        ArgumentNullException.ThrowIfNull(configuration.Model);
        if (string.IsNullOrWhiteSpace(configuration.PeriodKey))
            throw new ArgumentException("Period key must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.AddSingleton<IGameStateSchema, CyclicStoryEvaluationGameSchema>();
        services.AddSingleton<IObservationNormalizer, CyclicStoryReceiptNormalizer>();
        services.AddSingleton<IObservationNormalizer, CyclicStoryObservationNormalizer>();
        services.AddSingleton<IActionCatalog, CyclicStoryActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator>(_ => new CyclicStoryPreconditionEvaluator(
            configuration.Policy, configuration.Model, configuration.PeriodKey));
        services.AddSingleton<IActionVerifier, CyclicStoryVerifier>();
        return services;
    }
}