using System.Collections.Immutable;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptArchiveCoordinatorTests
{
    private static MaterialShopPurchaseAttemptFakeStore LiveWith(params MaterialShopPurchaseAttemptEntry[] entries)
    {
        var store = new MaterialShopPurchaseAttemptFakeStore();
        store.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(entries)));
        return store;
    }

    private static MaterialShopPurchaseAttemptEntry E(long id, string day, long shop, MaterialShopPurchaseAttemptPhase phase, int rejection = -1) =>
        MaterialShopPurchaseAttemptArchiveTestData.Entry(id, day, shop, phase, rejection);

    [Fact]
    public void archive_moves_terminal_past_entries_by_month_and_keeps_the_rest()
    {
        var live = LiveWith(
            E(1, "2026-11-30", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            E(2, "2026-12-27", 2, MaterialShopPurchaseAttemptPhase.Rejected, (int)MaterialShopPurchaseRejectionCategory.ServerRejected),
            E(3, "2026-12-28", 3, MaterialShopPurchaseAttemptPhase.Confirmed),
            E(4, "2026-12-26", 4, MaterialShopPurchaseAttemptPhase.Reserved),
            E(5, "2026-12-29", 5, MaterialShopPurchaseAttemptPhase.Confirmed));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        var outcome = MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28");
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.StoreFor("2026-11").Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, resolver.StoreFor("2026-12").Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_is_noop()
    {
        var live = LiveWith(E(1, "2026-12-28", 1, MaterialShopPurchaseAttemptPhase.Reserved));
        var before = live.Ledger;
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.True(live.Ledger!.Equals(before));
        Assert.Equal(1, live.WriteCount);
    }

    [Fact]
    public void archive_rejects_bad_current_day_and_invalid_live_without_writing()
    {
        var live = LiveWith(E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-2-3"));
        Assert.Equal(1, live.WriteCount);
        live.ForceInvalid = true;
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
    }

    [Fact]
    public void archive_identical_duplicate_is_idempotent()
    {
        var entry = E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed);
        var live = LiveWith(entry);
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        resolver.Seed("2026-12", entry);
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, resolver.StoreFor("2026-12").Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_conflicting_shard_entry_is_unavailable_without_writes()
    {
        var live = LiveWith(E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        resolver.Seed("2026-12", E(2, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.Equal(1, live.WriteCount);
        Assert.Equal(1, resolver.StoreFor("2026-12").WriteCount);
    }

    [Fact]
    public void archive_busy_or_invalid_shard_is_unavailable_without_writes()
    {
        var live = LiveWith(E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        using var held = resolver.StoreFor("2026-12").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.Equal(1, live.WriteCount);
        held.Dispose();
        resolver.StoreFor("2026-12").ForceInvalid = true;
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.Equal(1, live.WriteCount);
    }

    [Fact]
    public void archive_full_month_shard_is_unavailable_without_writes()
    {
        var live = LiveWith(E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        var fill = Enumerable.Range(1, MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => E(i, "2026-12-01", i + 1, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray();
        resolver.Seed("2026-12", fill);
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, resolver.ForMonth, "2026-12-28"));
        Assert.Equal(1, live.WriteCount);
    }

    [Fact]
    public void archive_busy_live_is_unavailable()
    {
        var live = LiveWith(E(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            MaterialShopPurchaseAttemptArchiveCoordinator.Archive(live, new MaterialShopPurchaseAttemptFakeArchiveResolver().ForMonth, "2026-12-28"));
    }
}
