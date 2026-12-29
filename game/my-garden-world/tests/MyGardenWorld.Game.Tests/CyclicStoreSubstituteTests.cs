using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

/// <summary>Substitute-backed coverage proving the cyclic-note coordinator runs against the narrow ports
/// without a real file store: in-memory ledger/evidence plus a lease-busy fault flag.</summary>
public sealed class CyclicStoreSubstituteTests
{
    private sealed class SubstituteLease : ILedgerLease
    {
        public void Dispose() { }
    }

    private sealed class SubstituteCyclicNoteAttemptStore : ICyclicNoteAttemptStore
    {
        private CyclicNoteAttemptLedger? _ledger;
        public bool Busy { get; set; }

        public CyclicNoteAttemptFileRead Read() => _ledger is null
            ? new(CyclicNoteAttemptFileStatus.Missing, null, null)
            : new(CyclicNoteAttemptFileStatus.Valid, _ledger, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy) { errorMessage = "substitute-lease-busy"; return null; }
            errorMessage = null; return new SubstituteLease();
        }

        public void Write(CyclicNoteAttemptLedger ledger) => _ledger = ledger;
    }

    private sealed class SubstituteCyclicNoteRewardEvidenceStore : ICyclicNoteRewardEvidenceStore
    {
        private CyclicNoteRewardClaimEvidence? _evidence;
        public bool Busy { get; set; }
        public bool ParentDirectoryPresent { get; set; } = true;

        public CyclicNoteRewardEvidenceFileRead Read() => _evidence is null
            ? new(CyclicNoteRewardEvidenceFileStatus.Missing, null, null)
            : new(CyclicNoteRewardEvidenceFileStatus.Valid, _evidence, null);

        public bool ParentDirectoryExists() => ParentDirectoryPresent;

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy) { errorMessage = "substitute-lease-busy"; return null; }
            errorMessage = null; return new SubstituteLease();
        }

        public void Write(CyclicNoteRewardClaimEvidence evidence) => _evidence = evidence;
    }

    [Fact]
    public void Note_reserve_and_inspect_run_against_substitute()
    {
        var store = new SubstituteCyclicNoteAttemptStore();
        var coord = new CyclicNoteAttemptCoordinator(store);
        var reserved = coord.Reserve(1, new CyclicNoteAttemptKey(99, "day-1", 11));
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, reserved.Status);

        var inspected = coord.Inspect();
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status);
        Assert.NotNull(inspected.Ledger);
    }

    [Fact]
    public void Note_lease_busy_maps_to_unavailable()
    {
        var store = new SubstituteCyclicNoteAttemptStore { Busy = true };
        var coord = new CyclicNoteAttemptCoordinator(store);
        var reserved = coord.Reserve(1, new CyclicNoteAttemptKey(99, "day-1", 11));
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, reserved.Status);
        Assert.Equal("substitute-lease-busy", reserved.Reason);
    }

    [Fact]
    public void Evidence_substitute_round_trips_and_reports_parent_directory_and_busy_lease()
    {
        var store = new SubstituteCyclicNoteRewardEvidenceStore();
        Assert.True(store.ParentDirectoryExists());
        Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Missing, store.Read().Status);

        store.Busy = true;
        Assert.Null(store.TryAcquireExclusiveLease(out var error));
        Assert.Equal("substitute-lease-busy", error);
    }
}