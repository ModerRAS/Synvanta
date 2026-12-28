using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ActivityRewards;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class YzCallActivityHostCompositionTests : IDisposable
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private static readonly long NowMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-yzcall-host-" + Guid.NewGuid().ToString("N"));

    private static JsonObject OneActive() => new()
    {
        ["actTot"] = new JsonObject
        {
            ["map"] = new JsonObject
            {
                ["unrelated"] = new JsonObject { ["tmpType"] = 5801L, ["bms"] = NowMs - 1000, ["ems"] = NowMs + 1000, ["batchId"] = 11001L },
            }
        }
    };

    [Fact]
    public void Registration_resolves_store_and_policy_without_strategy()
    {
        var path = Path.Combine(_directory, "attempts.json");
        var configuration = new YzCallActivityHostConfiguration(new YzCallDailyPolicy(true), path);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldYzCallActivity(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<YzCallActivityHostConfiguration>());
        var store = provider.GetRequiredService<YzCallAttemptFileStore>();
        Assert.Equal(Path.GetFullPath(path), store.FullPath);
        var preflight = YzCallDailyPreflight.Evaluate(store, OneActive(), NowMs, Period, configuration.Policy);
        Assert.True(preflight.Decision.CanPlanSingleRequest);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_path_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => YzCallActivityHostComposition.AddMyGardenWorldYzCallActivity(null!, new YzCallActivityHostConfiguration(new YzCallDailyPolicy(true), "x")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldYzCallActivity(null!));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldYzCallActivity(new YzCallActivityHostConfiguration(null!, "x")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldYzCallActivity(new YzCallActivityHostConfiguration(new YzCallDailyPolicy(true), "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
