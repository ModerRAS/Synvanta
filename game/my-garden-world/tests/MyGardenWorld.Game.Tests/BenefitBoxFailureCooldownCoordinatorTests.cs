using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class BenefitBoxFailureCooldownCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-benefit-box-cooldown-" + Guid.NewGuid().ToString("N"));

    private BenefitBoxFailureCooldownStore Store() => new(Path.Combine(_directory, "cooldown.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Held_lease_makes_records_unavailable_without_writing()
    {
        var store = Store();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable,
            BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1000));
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Unavailable,
            BenefitBoxFailureCooldownCoordinator.RecordAuthoritativeSuccess(store));
        Assert.False(File.Exists(store.FullPath));
        held.Dispose();
        Assert.Equal(BenefitBoxFailureCooldownCoordinator.CoordinatorOutcome.Applied,
            BenefitBoxFailureCooldownCoordinator.RecordOrdinaryFailure(store, 1000));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
