using System.Text.Json.Nodes;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Substitute-backed tests proving the YzCall coordinator, preflight and receipt evaluator depend only on
/// the consumer-owned narrow store ports (IYzCallAttemptStore / IYzCallAttemptLeasedReadStore /
/// IYzCallAttemptReadStore), not on YzCallAttemptFileStore. The in-memory substitute reproduces the file
/// store's read/lease/write contract, including busy-lease and write-failure behaviour.
/// </summary>
public sealed class YzCallAttemptStoreSubstituteTests
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private static readonly long NowMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private sealed class InMemoryYzCallAttemptStore : IYzCallAttemptStore
    {
        private YzCallAttemptLedger? _ledger;
        private bool _leaseHeld;

        public bool FailWrite { get; set; }

        public YzCallAttemptFileRead Read() => _ledger is null
            ? new(YzCallAttemptFileStatus.Missing, null, null)
            : new(YzCallAttemptFileStatus.Valid, _ledger, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld)
            {
                errorMessage = "substitute-lease-busy";
                return null;
            }
            _leaseHeld = true;
            errorMessage = null;
            return new MemoryLease(this);
        }

        public void Write(YzCallAttemptLedger ledger)
        {
            if (FailWrite) throw new IOException("substitute-write-failure");
            _ledger = ledger;
        }

        private sealed class MemoryLease(InMemoryYzCallAttemptStore owner) : ILedgerLease
        {
            private bool _released;

            public void Dispose()
            {
                if (_released) return;
                _released = true;
                owner._leaseHeld = false;
            }
        }
    }

    private static JsonObject OneActive(long batchId = 11001)
    {
        JsonObject Row(double bms, double ems, long id) => new() { ["tmpType"] = 5801L, ["bms"] = bms, ["ems"] = ems, ["batchId"] = id };
        return new()
        {
            ["actTot"] = new JsonObject
            {
                ["map"] = new JsonObject
                {
                    ["unrelated-batch-key"] = Row(NowMs - 1000, NowMs + 1000, batchId),
                    ["3"] = Row(NowMs - 2000, NowMs - 1, 3),
                    ["4"] = Row(NowMs + 1, NowMs + 2000, 4),
                }
            }
        };
    }

    [Fact]
    public void Coordinator_reserves_and_marks_attempted_through_substitute_store()
    {
        var store = new InMemoryYzCallAttemptStore();

        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted,
            YzCallAttemptCoordinator.MarkAttempted(store, 1));

        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        var entry = Assert.Single(read.Ledger!.Entries);
        Assert.Equal(new YzCallAttemptKey(11001, Period), entry.Key);
        Assert.Equal(YzCallAttemptPhase.Attempted, entry.Phase);
    }

    [Fact]
    public void Held_lease_maps_reserve_to_unavailable_through_substitute_store()
    {
        var store = new InMemoryYzCallAttemptStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.Equal(YzCallAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void Write_failure_maps_reserve_to_unavailable_through_substitute_store()
    {
        var store = new InMemoryYzCallAttemptStore { FailWrite = true };

        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));
        Assert.Equal(YzCallAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void Preflight_read_only_role_sees_reserved_attempt_through_substitute_store()
    {
        var store = new InMemoryYzCallAttemptStore();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            YzCallAttemptCoordinator.Reserve(store, 1, 11001, Period));

        // Only the read-only role is passed here: no Write or lease surface is exposed.
        IYzCallAttemptReadStore readOnly = store;
        var result = YzCallDailyPreflight.Evaluate(readOnly, OneActive(), NowMs, Period, new YzCallDailyPolicy(true));
        Assert.Equal(YzCallAttemptState.Attempted, result.AttemptState);
        Assert.False(result.Decision.CanPlanSingleRequest);
    }

    [Fact]
    public void Receipt_evaluator_maps_busy_lease_to_indeterminate_through_substitute_store()
    {
        var store = new InMemoryYzCallAttemptStore();
        var receiptJson = YzCallReceiptRules.SerializeReceipt(
            new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.GrantedOutcome, "r-1"));
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        IYzCallAttemptLeasedReadStore leasedRead = store;
        var result = YzCallReceiptEvaluator.Evaluate(leasedRead, receiptJson);
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, result.Verdict);
        Assert.Equal("substitute-lease-busy", result.Error);
    }
}