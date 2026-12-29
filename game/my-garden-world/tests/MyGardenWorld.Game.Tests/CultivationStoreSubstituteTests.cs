using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Tests;

/// <summary>Substitute-backed coverage proving the cultivation coordinator/preflight run against the narrow ports
/// without a real file store: in-memory state plus a lease-busy fault flag.</summary>
public sealed class CultivationStoreSubstituteTests
{
    private sealed class SubstituteLease : ILedgerLease
    {
        public void Dispose() { }
    }

    private sealed class SubstituteCultivationAttemptStore : ICultivationAttemptStore
    {
        private CultivationAttemptState? _state;
        public bool Busy { get; set; }

        public CultivationAttemptFileRead Read() => _state is null
            ? new(CultivationAttemptFileStatus.Missing, null, null)
            : new(CultivationAttemptFileStatus.Valid, _state, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy) { errorMessage = "substitute-lease-busy"; return null; }
            errorMessage = null; return new SubstituteLease();
        }

        public void Write(CultivationAttemptState state) => _state = state;
    }

    [Fact]
    public void Coordinator_and_preflight_run_against_in_memory_substitute()
    {
        var store = new SubstituteCultivationAttemptStore();
        var coord = new CultivationAttemptCoordinator(store);
        var reserved = coord.Reserve(CultivationChainKind.Start, 1301);
        Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, reserved.Status);
        Assert.Equal(1301, reserved.State!.PendingFlowerId);

        var plain = CultivationAttemptReadOnlyPreflight.EvaluateStart(null, null, store);
        Assert.True(plain.Evaluated);
        Assert.Equal(CultivationChainKind.Start, plain.Chain);
        Assert.Equal(1301, plain.State!.PendingFlowerId);

        var underLease = CultivationAttemptReadOnlyPreflight.EvaluateStartUnderLease(null, null, store);
        Assert.True(underLease.Evaluated);
        Assert.Equal(1301, underLease.State!.PendingFlowerId);
    }

    [Fact]
    public void Lease_busy_maps_to_unavailable_and_lock_unavailable_in_preflight()
    {
        var store = new SubstituteCultivationAttemptStore { Busy = true };
        var coord = new CultivationAttemptCoordinator(store);
        var reserved = coord.Reserve(CultivationChainKind.Start, 1301);
        Assert.Equal(CultivationAttemptCoordinatorStatus.Unavailable, reserved.Status);
        Assert.Equal("substitute-lease-busy", reserved.Reason);
        Assert.Null(reserved.State);

        var underLease = CultivationAttemptReadOnlyPreflight.EvaluateStartUnderLease(null, null, store);
        Assert.False(underLease.Evaluated);
        Assert.Equal("substitute-lease-busy", underLease.Error);
    }
}