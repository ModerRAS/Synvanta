using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Rules.BenefitBox;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class BenefitBoxFailureCooldownStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-benefitbox-cooldown-" + Guid.NewGuid().ToString("N"));

    private BenefitBoxFailureCooldownStore Store() => new(Path.Combine(_directory, "cooldown.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_blocked_and_empty_and_rejects_bad_shapes()
    {
        var blocked = new BenefitBoxFailureCooldown(1_700_000_600_000L);
        Assert.True(BenefitBoxFailureCooldownCodec.TryDeserialize(BenefitBoxFailureCooldownCodec.Serialize(blocked), out var back, out _));
        Assert.Equal(blocked, back);
        Assert.True(BenefitBoxFailureCooldownCodec.TryDeserialize(BenefitBoxFailureCooldownCodec.Serialize(BenefitBoxFailureCooldown.Empty), out var emptyBack, out _));
        Assert.Equal(BenefitBoxFailureCooldown.Empty, emptyBack);
        Assert.False(BenefitBoxFailureCooldownCodec.TryDeserialize(@"{""version"":2,""blockedUntilUnixMs"":null}", out _, out _));
        Assert.False(BenefitBoxFailureCooldownCodec.TryDeserialize(@"{""version"":1,""blockedUntilUnixMs"":-5}", out _, out _));
        Assert.False(BenefitBoxFailureCooldownCodec.TryDeserialize(@"{""version"":1,""blockedUntilUnixMs"":1.5}", out _, out _));
        Assert.False(BenefitBoxFailureCooldownCodec.TryDeserialize(@"{""version"":1,""blockedUntilUnixMs"":null,""extra"":1}", out _, out _));
    }

    [Fact]
    public void Failure_persists_blocked_until_and_authoritative_success_clears_it()
    {
        var store = Store();
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied, BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_700_000_000_000L));
        var read = store.Read();
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Valid, read.Status);
        Assert.Equal(1_700_000_600_000L, read.Cooldown!.BlockedUntilUnixMs);
        Assert.True(read.Cooldown.IsBlocked(1_700_000_300_000L));
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied, BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        Assert.Equal(BenefitBoxFailureCooldown.Empty, store.Read().Cooldown);
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unchanged, BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unchanged, BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 0));
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""blockedUntilUnixMs"":""soon""}");
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Invalid, store.Read().Status);
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable, BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_700_000_000_000L));
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable, BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        Assert.Equal(@"{""version"":1,""blockedUntilUnixMs"":""soon""}", File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void Record_methods_under_held_lease_are_unavailable_then_apply_after_release()
    {
        var store = Store();
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        Assert.NotNull(lease);
        Assert.Null(leaseError);
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable, BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_700_000_000_000L));
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable, BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        Assert.False(File.Exists(store.FullPath));
        lease.Dispose();
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied, BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1_700_000_000_000L));
        Assert.Equal(1_700_000_600_000L, store.Read().Cooldown!.BlockedUntilUnixMs);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}