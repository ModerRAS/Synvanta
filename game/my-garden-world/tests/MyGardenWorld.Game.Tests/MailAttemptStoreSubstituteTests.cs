using System.Text.Json.Nodes;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Host.Tests;

/// <summary>Fault-injectable in-memory substitute for <see cref="IMailAttemptStore"/>: proves the
/// coordinator, preflight and receipt evaluator run against the narrow port without any file system.
/// It mirrors the real store's observable statuses and lock-busy error string.</summary>
public sealed class InMemoryMailAttemptStore : IMailAttemptStore
{
    private MailAttemptLedger? _ledger;
    private bool _leaseHeld;

    public bool ForceInvalid { get; set; }

    public MailAttemptFileRead Read()
    {
        if (ForceInvalid) return new(MailAttemptFileStatus.Invalid, null, "mail-attempt-file-invalid");
        return _ledger is null
            ? new(MailAttemptFileStatus.Missing, null, null)
            : new(MailAttemptFileStatus.Valid, _ledger, null);
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        if (_leaseHeld)
        {
            errorMessage = "mail-attempt-file-lock-busy";
            return null;
        }
        _leaseHeld = true;
        errorMessage = null;
        return new SubstituteLease(() => _leaseHeld = false);
    }

    public void Write(MailAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        _ledger = ledger;
    }

    private sealed class SubstituteLease(Action release) : ILedgerLease
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}

public sealed class MailAttemptStoreSubstituteTests
{
    private const long NowMs = 1_700_000_000_000L;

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
    public void Coordinator_reserve_mark_and_repeat_run_on_substitute()
    {
        var store = new InMemoryMailAttemptStore();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded, MailAttemptCoordinator.Reserve(store, 2, 42, 0));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Attempted, MailAttemptCoordinator.MarkAttempted(store, 1));
        var read = store.Read();
        Assert.Equal(MailAttemptFileStatus.Valid, read.Status);
        Assert.Equal(MailAttemptState.Attempted, MailAttemptRules.Lookup(read.Ledger, 42, 0));
    }

    [Fact]
    public void Held_lease_makes_coordinator_unavailable_and_release_recovers()
    {
        var store = new InMemoryMailAttemptStore();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        Assert.Equal(MailAttemptFileStatus.Missing, store.Read().Status);
        held.Dispose();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
    }

    [Fact]
    public void Read_only_preflight_drops_reserved_and_invalid_fails_closed_on_substitute()
    {
        var store = new InMemoryMailAttemptStore();
        var fresh = MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Null(fresh.StoreError);
        Assert.Equal(2, fresh.Report.ProposedRequests.Count);

        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 1, 0));
        var after = MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Single(after.Report.ProposedRequests);
        Assert.Equal(2L, after.Report.ProposedRequests[0].MsId);

        store.ForceInvalid = true;
        var invalid = MailClaimPreflight.Evaluate(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal("mail-attempt-file-invalid", invalid.StoreError);
        Assert.Empty(invalid.Report.ProposedRequests);
    }

    [Fact]
    public void Under_lease_preflight_maps_busy_lease_to_lock_error_on_substitute()
    {
        var store = new InMemoryMailAttemptStore();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var busy = MailClaimPreflight.EvaluateUnderLease(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal("mail-attempt-file-lock-busy", busy.StoreError);
        Assert.Empty(busy.Report.ProposedRequests);
        held.Dispose();
        var after = MailClaimPreflight.EvaluateUnderLease(store, Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Null(after.StoreError);
        Assert.Equal(2, after.Report.ProposedRequests.Count);
    }

    [Fact]
    public void Receipt_evaluator_confirms_and_maps_busy_lease_on_substitute_without_writing()
    {
        var store = new InMemoryMailAttemptStore();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        var before = store.Read().Ledger;
        var granted = MailReceiptRules.SerializeReceipt(new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1"));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed, MailReceiptEvaluator.Evaluate(store, granted).Verdict);

        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var busy = MailReceiptEvaluator.Evaluate(store, granted);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Indeterminate, busy.Verdict);
        Assert.Equal("mail-attempt-file-lock-busy", busy.Error);
        held.Dispose();
        Assert.Equal(before, store.Read().Ledger);
    }
}