using Microsoft.Extensions.DependencyInjection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Replay;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Host;

/// <summary>Dedicated read-only replay composition. It contains no executor, adapter, unit of work, pipeline, action runtime, or scheduler.</summary>
public static class ReplayHost
{
    public static ServiceProvider Build(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var services = new ServiceCollection();
        var database = new SqliteDatabase(databasePath);
        services.AddSingleton(database);
        services.AddSingleton<IReplayDataSource>(provider => new SqliteReplayDataSource(provider.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<IGameStateSchema>(new FakeWorldSchema());
        services.AddSingleton<IDerivedStateProjector>(new PortfolioScoreProjector());
        services.AddSingleton<IStateProjector, StateProjector>();
        services.AddSingleton<IClock, ReplayClock>();
        services.AddSingleton<ReplayEngine>();
        return services.BuildServiceProvider();
    }

    private sealed class ReplayClock : IClock
    {
        public UtcInstant UtcNow => new(DateTimeOffset.UtcNow);

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.Delay(delay, cancellationToken);
    }
}