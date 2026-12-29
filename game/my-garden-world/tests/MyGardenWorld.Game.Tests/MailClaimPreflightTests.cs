using System.Text.Json.Nodes;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class MailClaimPreflightTests : IDisposable
{
    private const long NowMs = 1_700_000_000_000L;
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-mail-preflight-" + Guid.NewGuid().ToString("N"));

    private MailAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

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

    private static MailClaimPreflight.PreflightResult Evaluate(IReadOnlyMailAttemptStore store) =>
        MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);

    private static MailClaimPreflight.PreflightResult EvaluateUnderLease(IMailAttemptStore store) =>
        MailClaimPreflight.EvaluateUnderLease(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);

    [Fact]
    public void Fresh_store_proposes_all_claimable_mails_without_writing()
    {
        var store = Store();
        var result = Evaluate(store);
        Assert.Null(result.StoreError);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, result.Report.Phase);
        Assert.Equal(2, result.Report.ProposedRequests.Count);
        Assert.False(File.Exists(store.FullPath)); // read-only: preflight never writes a reservation
    }

    [Fact]
    public void Under_lease_fresh_store_proposes_all_and_leaves_no_lock_or_data_file()
    {
        var store = Store();
        var result = EvaluateUnderLease(store);
        Assert.Null(result.StoreError);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, result.Report.Phase);
        Assert.Equal(2, result.Report.ProposedRequests.Count);
        Assert.False(File.Exists(store.FullPath));
        Assert.True(MyGardenWorld.Game.Tests.PersistentLockReleasedProbe.IsReleased(store.FullPath));
    }

    [Fact]
    public void Under_lease_reserved_mail_is_dropped_and_file_is_unchanged()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 2, 0));
        var before = File.ReadAllText(store.FullPath);
        var result = EvaluateUnderLease(store);
        Assert.Null(result.StoreError);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, result.Report.Phase);
        Assert.Single(result.Report.ProposedRequests);
        Assert.Equal(1L, result.Report.ProposedRequests[0].MsId);
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.True(MyGardenWorld.Game.Tests.PersistentLockReleasedProbe.IsReleased(store.FullPath));
    }

    [Fact]
    public void Under_lease_busy_lock_fails_closed_and_recovers_after_release()
    {
        var store = Store();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var busy = EvaluateUnderLease(store);
        Assert.Equal("mail-attempt-file-lock-busy", busy.StoreError);
        Assert.Empty(busy.Report.ProposedRequests);
        Assert.Equal(MailClaimPreflightPlanner.PhaseIdle, busy.Report.Phase);
        held.Dispose();
        var after = EvaluateUnderLease(store);
        Assert.Null(after.StoreError);
        Assert.Equal(2, after.Report.ProposedRequests.Count);
    }

    [Fact]
    public void Reserved_mail_is_dropped_from_proposals_and_file_is_unchanged()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 2, 0));
        var before = File.ReadAllText(store.FullPath);
        var result = Evaluate(store);
        Assert.Null(result.StoreError);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, result.Report.Phase);
        Assert.Single(result.Report.ProposedRequests);
        Assert.Equal(1L, result.Report.ProposedRequests[0].MsId);
        Assert.Equal(before, File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void Corrupt_store_fails_closed_and_reports_error()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, "not-json");
        var result = Evaluate(store);
        Assert.NotNull(result.StoreError);
        Assert.Empty(result.Report.ProposedRequests);
        Assert.Equal(MailClaimPreflightPlanner.PhaseIdle, result.Report.Phase);
    }

    [Fact]
    public void Disabled_policy_stays_blocked_regardless_of_ledger()
    {
        var store = Store();
        var result = MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(false),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal(MailClaimPreflightPlanner.PhaseBlocked, result.Report.Phase);
        Assert.Empty(result.Report.ProposedRequests);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}