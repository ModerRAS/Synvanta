using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the evaluation-only cyclic-note ledger adapters.</summary>
public sealed record CyclicNoteEvaluationHostConfiguration(
    CyclicNoteRewardPolicy Policy,
    CyclicNoteRewardReadModel Model,
    string PeriodKey);

public static class CyclicNoteEvaluationHostComposition
{
    /// <summary>
    /// Registers evaluation-only cyclic-note adapters. Deliberately does not register IStrategy,
    /// an executor, transport, attempt coordinator, or file storage: the registered action type
    /// can be catalogued, precondition-evaluated and verifier-evaluated, but never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCyclicNoteEvaluationAdapters(
        this IServiceCollection services,
        CyclicNoteEvaluationHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configuration.Policy);
        ArgumentNullException.ThrowIfNull(configuration.Model);
        if (string.IsNullOrWhiteSpace(configuration.PeriodKey))
            throw new ArgumentException("Period key must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.AddSingleton<IGameStateSchema, CyclicNoteEvaluationGameSchema>();
        services.AddSingleton<IObservationNormalizer, CyclicNoteReceiptNormalizer>();
        services.AddSingleton<IObservationNormalizer, CyclicNoteObservationNormalizer>();
        services.AddSingleton<IActionCatalog, CyclicNoteActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator>(_ => new CyclicNotePreconditionEvaluator(
            configuration.Policy, configuration.Model, configuration.PeriodKey));
        services.AddSingleton<IActionVerifier, CyclicNoteVerifier>();
        return services;
    }
}
