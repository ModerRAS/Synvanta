using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class MailActivityHostCompositionTests : IDisposable
{
    private const long NowMs = 1_700_000_000_000L;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-mail-host-" + Guid.NewGuid().ToString("N"));

    private static JsonObject Mail(long msId, long tmpId, double experience, double? cTimeSeconds = null)
    {
        var mail = new JsonObject
        {
            ["msId"] = msId,
            ["tmpId"] = tmpId,
            ["tmpKey"] = "$normal",
            ["items"] = new JsonArray(new JsonArray(JsonValue.Create(2), JsonValue.Create(experience))),
        };
        if (cTimeSeconds is not null) { mail["cTime"] = cTimeSeconds.Value; }
        return mail;
    }

    private static JsonObject Sync() => new()
    {
        ["mailTot"] = new JsonArray(
            Mail(1, 10, 20, cTimeSeconds: 1_700_000_000),
            Mail(2, 10, 20, cTimeSeconds: 1_700_000_100)),
    };

    private static MailTemplateConfig Config() => MailTemplateConfigReader.Create(
        [new JsonObject { ["id"] = 10, ["key"] = "$normal", ["hours"] = 24 }]);

    [Fact]
    public void Registered_store_and_policy_run_read_only_preflight_without_strategy()
    {
        var path = Path.Combine(_directory, "attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldMailActivity(new MailActivityHostConfiguration(new MailClaimPreflightPolicy(true), path));
        using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<MailAttemptFileStore>();
        Assert.Equal(path, store.FullPath);
        Assert.True(provider.GetRequiredService<MailActivityHostConfiguration>().Policy.Enabled);
        var result = MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, result.Report.Phase);
        Assert.Equal(2, result.Report.ProposedRequests.Count);
        Assert.False(File.Exists(path)); // preflight stays read-only
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Null_or_blank_path_is_rejected_and_registers_nothing()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldMailActivity(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldMailActivity(
            new MailActivityHostConfiguration(new MailClaimPreflightPolicy(true), "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}