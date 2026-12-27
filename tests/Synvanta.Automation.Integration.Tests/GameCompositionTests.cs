using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Host;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

public sealed class GameCompositionTests
{
    [Fact]
    public void BuildWithGame_registers_exactly_the_game_ports_without_Fake_defaults()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.BuildWithGame(
            ["--database", database.Path],
            static builder =>
            {
                var services = builder.Services;
                services.AddSingleton<FakeExternalSystem>();
                services.AddSingleton<IObservationSource>(static provider => provider.GetRequiredService<FakeExternalSystem>());
                services.AddSingleton<IActionExecutor>(static provider => provider.GetRequiredService<FakeExternalSystem>());
                services.AddSingleton<FakeWorldSchema>();
                services.AddSingleton<IGameStateSchema>(static provider => provider.GetRequiredService<FakeWorldSchema>());
                services.AddSingleton<IObservationNormalizer, FakeWorldNormalizer>();
                services.AddSingleton<IActionCatalog>(static _ => new FakeActionCatalog(TimeSpan.FromSeconds(3)));
                services.AddSingleton<IPreconditionEvaluator, FakeBalanceAtLeastEvaluator>();
                services.AddSingleton<IActionVerifier, FakeGameVerifier>();
                services.AddSingleton<IStrategy, FakeGameStrategy>();
            });

        Assert.Single(host.Services.GetServices<IObservationSource>());
        Assert.Single(host.Services.GetServices<IActionExecutor>());
        Assert.Single(host.Services.GetServices<IGameStateSchema>());
        Assert.Single(host.Services.GetServices<IObservationNormalizer>());
        Assert.Single(host.Services.GetServices<IActionCatalog>());
        Assert.Single(host.Services.GetServices<IPreconditionEvaluator>());
        Assert.Single(host.Services.GetServices<IActionVerifier>());
        Assert.Single(host.Services.GetServices<IStrategy>());
        Assert.Empty(host.Services.GetServices<IDerivedStateProjector>());
        Assert.Empty(host.Services.GetServices<ITriggerConditionEvaluator>());
        Assert.NotNull(host.Services.GetService<IStateProjector>());
    }

    [Fact]
    public async Task BuildWithGame_host_starts_and_stops_with_only_game_ports_supplied()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.BuildWithGame(
            ["--database", database.Path, "--health-interval", "00:00:00.100"],
            static builder =>
            {
                var services = builder.Services;
                services.AddSingleton<FakeExternalSystem>();
                services.AddSingleton<IObservationSource>(static provider => provider.GetRequiredService<FakeExternalSystem>());
                services.AddSingleton<IActionExecutor>(static provider => provider.GetRequiredService<FakeExternalSystem>());
                services.AddSingleton<FakeWorldSchema>();
                services.AddSingleton<IGameStateSchema>(static provider => provider.GetRequiredService<FakeWorldSchema>());
                services.AddSingleton<IObservationNormalizer, FakeWorldNormalizer>();
                services.AddSingleton<IActionCatalog>(static _ => new FakeActionCatalog(TimeSpan.FromSeconds(3)));
                services.AddSingleton<IPreconditionEvaluator, FakeBalanceAtLeastEvaluator>();
                services.AddSingleton<IActionVerifier, FakeGameVerifier>();
                services.AddSingleton<IStrategy, FakeGameStrategy>();
            });

        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void BuildWithGame_rejects_null_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => HostApplication.BuildWithGame(null!, static _ => { }));
        Assert.Throws<ArgumentNullException>(() => HostApplication.BuildWithGame([], null!));
    }
}
