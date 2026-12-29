using System.Text.Json.Nodes;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

/// <summary>Local-only end-to-end flow: preflight, reserve, preflight drop and mark attempted.
/// Nothing is sent and no reward is confirmed by the real game.</summary>
public sealed class MailDailyLocalFlowTests : IDisposable
{
    private const long NowMs = 1_700_000_000_000L;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-mail-flow-" + Guid.NewGuid().ToString("N"));

    private MailAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    private static JsonObject Mail(long msId, double? cTimeSeconds = null)
    {
        var mail = new JsonObject
        {
            ["msId"] = msId,
            ["tmpId"] = 10L,
            ["tmpKey"] = "$normal",
            ["items"] = new JsonArray(new JsonArray(JsonValue.Create(2), JsonValue.Create(20))),
        };
        if (cTimeSeconds is not null) { mail["cTime"] = cTimeSeconds.Value; }
        return mail;
    }

    private static JsonObject Sync() => new()
    {
        ["mailTot"] = new JsonArray(
            Mail(1, cTimeSeconds: 1_700_000_000),
            Mail(2, cTimeSeconds: 1_700_000_100)),
    };

    private static MailTemplateConfig Config() => MailTemplateConfigReader.Create(
        [new JsonObject { ["id"] = 10, ["key"] = "$normal", ["hours"] = 24 }]);

    private static MailClaimPreflight.PreflightResult Preflight(IReadOnlyMailAttemptStore store) =>
        MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);

    [Fact]
    public void Local_flow_preflight_reserve_mark_then_idle_when_all_recorded()
    {
        var store = Store();
        var initial = Preflight(store);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, initial.Report.Phase);
        Assert.Equal(2, initial.Report.ProposedRequests.Count);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 1, 0));
        var afterReserve = Preflight(store);
        Assert.Single(afterReserve.Report.ProposedRequests);
        Assert.Equal(2L, afterReserve.Report.ProposedRequests[0].MsId);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Attempted, MailAttemptCoordinator.MarkAttempted(store, 1));
        var afterMark = Preflight(store);
        Assert.Single(afterMark.Report.ProposedRequests);
        Assert.Equal(2L, afterMark.Report.ProposedRequests[0].MsId);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 2, 2, 0));
        var exhausted = Preflight(store);
        Assert.Empty(exhausted.Report.ProposedRequests);
        Assert.Equal(MailClaimPreflightPlanner.PhaseIdle, exhausted.Report.Phase);
    }

    [Fact]
    public void Local_flow_repeated_reserve_is_already_recorded()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 1, 0));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded, MailAttemptCoordinator.Reserve(store, 2, 1, 0));
        var preflight = Preflight(store);
        Assert.Single(preflight.Report.ProposedRequests);
        Assert.Equal(2L, preflight.Report.ProposedRequests[0].MsId);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}