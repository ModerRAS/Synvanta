using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Game.Tests;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Host.Tests;

public sealed class FlowerUpgradeGuardHostCompositionTests
{
    private sealed class NoState : IFlowerUpgradeGuardStateSource
    {
        public FlowerUpgradeGuardRuntimeState? Read() => null;
    }
    private sealed class Clock : IClock
    {
        public UtcInstant UtcNow { get; } = new(DateTimeOffset.Parse("2026-12-27T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private static FlowerUpgradeGuardHostAdapterConfiguration Configuration() => new(
        new FlowerUpgradeGuardEngineInputs(null, null, null, null, null, FlowerUpgradeGuardWhitelistParser.Parse("")), new NoState(), new Clock(), TimeZoneInfo.Utc);

    [Fact]
    public void Opt_in_registration_resolves_only_observation_and_readonly_evaluation_interfaces_without_strategy_or_dispatcher()
    {
        var services = new ServiceCollection(); var configuration = Configuration();
        Assert.Same(services, services.AddMyGardenWorldFlowerUpgradeGuardAdapters(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<FlowerUpgradeGuardHostAdapterConfiguration>());
        Assert.IsType<FlowerUpgradeGuardGameSchema>(provider.GetRequiredService<IGameStateSchema>());
        Assert.IsType<FlowerUpgradeGuardObservationNormalizer>(provider.GetRequiredService<IObservationNormalizer>());
        Assert.IsType<FlowerUpgradeGuardActionCatalog>(provider.GetRequiredService<IActionCatalog>());
        Assert.IsType<FlowerUpgradeGuardPreconditionEvaluator>(provider.GetRequiredService<IPreconditionEvaluator>());
        Assert.IsType<FlowerUpgradeGuardVerifier>(provider.GetRequiredService<IActionVerifier>());
        Assert.Same(provider.GetRequiredService<IPreconditionEvaluator>(), provider.GetRequiredService<IPreconditionEvaluator>());
        Assert.Empty(provider.GetServices<IStrategy>());
        var precondition = provider.GetRequiredService<IPreconditionEvaluator>();
        var args = FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001);
        var projection = new StateProjection(new ProjectionRevision(1), null, null, null, ConsistencyStatus.Uninitialized, null, null);
        var decision = precondition.Evaluate(args, projection);
        Assert.Equal(PreconditionStatus.Unsatisfied, decision.Status); Assert.Equal("FlowerUpgradeGuardPolicyDisabled", decision.Code);
        var catalog = provider.GetRequiredService<IActionCatalog>();
        Assert.True(catalog.TryValidateParameters(FlowerUpgradeGuardGameContracts.UpgradeAction, args, out var reason)); Assert.Null(reason);
        var normalizer = provider.GetRequiredService<IObservationNormalizer>();
        var normalized = normalizer.Normalize(new RawObservationEnvelope(FlowerUpgradeGuardGameContracts.Source,
            FlowerUpgradeGuardGameContracts.ProtocolVersion, null, null, null,
            new RawPayload(FlowerUpgradeGuardGameContracts.PayloadContentType, Encoding.UTF8.GetBytes("{}"))));
        Assert.Equal(FlowerUpgradeGuardGameContracts.StateSchema, normalized.Schema);
    }

    [Fact]
    public void Registration_rejects_null_services_configuration_or_required_dependencies_without_replacing_existing_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => FlowerUpgradeGuardHostComposition.AddMyGardenWorldFlowerUpgradeGuardAdapters(null!, Configuration()));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardAdapters(null!));
        var config = Configuration();
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardAdapters(config with { Inputs = null! }));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardAdapters(config with { StateSource = null! }));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardAdapters(config with { Clock = null! }));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardAdapters(config with { TimeZone = null! }));
        Assert.Empty(services);
    }
}
