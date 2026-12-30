using System.Collections.Immutable;
using System.Reflection;
using System.Text;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Rules.CyclicStory;
using MyGardenWorld.Rules.MaterialShop;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// Stage 0 safety net: a reflection-driven registry of every *AttemptRules and *FileStore in the game.
/// A new ledger/store type that is not added to the registries below fails these tests, so the
/// contract surface cannot grow without a conscious registration. Sample behavioural contracts
/// cover the three representative API families (TryRead/TryWrite, Read/Write, Rules-only).
/// </summary>
public sealed class LedgerContractRegistryTests
{
    private static readonly string[] ExpectedAttemptRules =
    [
        "MyGardenWorld.Rules.ActivityRewards.YzCallAttemptRules",
        "MyGardenWorld.Rules.BenefitBox.BenefitBoxDrawAttemptRules",
        "MyGardenWorld.Rules.Cultivation.CultivationAttemptRules",
        "MyGardenWorld.Rules.CustomerOrders.CustomerOrderSubmitAttemptRules",
        "MyGardenWorld.Rules.CyclicStory.CyclicNoteAttemptRules",
        "MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptRules",
        "MyGardenWorld.Rules.FlowerRack.FlowerRackGoldCollectAttemptRules",
        "MyGardenWorld.Rules.FlowerRack.FlowerRackMakeAttemptRules",
        "MyGardenWorld.Rules.FlowerRack.FlowerRackSellAttemptRules",
        "MyGardenWorld.Rules.FlowerUpgrade.FlowerUpgradeAttemptRules",
        "MyGardenWorld.Rules.GardenLand.GardenLandActionAttemptRules",
        "MyGardenWorld.Rules.GardenLand.GardenLandHarvestAttemptRules",
        "MyGardenWorld.Rules.GardenWater.FreeWaterAttemptRules",
        "MyGardenWorld.Rules.GardenWater.WaterwheelBucketAttemptRules",
        "MyGardenWorld.Rules.Mail.MailAttemptRules",
        "MyGardenWorld.Rules.MaterialShop.MaterialShopPurchaseAttemptRules",
        "MyGardenWorld.Rules.MaterialShop.MaterialShopRefreshAttemptRules",
        "MyGardenWorld.Rules.PalaceOrders.MainTaskRewardAttemptRules",
        "MyGardenWorld.Rules.Pearl.PearlDailyFreeAttemptRules",
        "MyGardenWorld.Rules.Pearl.PearlHireAttemptRules",
        "MyGardenWorld.Rules.ResidentOrders.ResidentMilestoneAttemptRules",
        "MyGardenWorld.Rules.ResidentOrders.ResidentOrderSubmitAttemptRules",
        "MyGardenWorld.Rules.ShareRewards.ShareRewardAttemptRules",
        "MyGardenWorld.Rules.SpecialOrders.SpecialOrderHandinAttemptRules",
        "MyGardenWorld.Rules.TeamOrders.TeamOrderPaidRenewAttemptRules",
        "MyGardenWorld.Rules.VideoRewards.VideoRewardAttemptRules",
        "MyGardenWorld.Rules.VipTiming.MonthFlowerAttemptRules",
        "MyGardenWorld.Rules.WeeklyRewards.WeeklyRewardClaimAttemptRules",
    ];

    private static readonly string[] ExpectedFileStores =
    [
        "MyGardenWorld.Game.ActivityRewards.YzCallAttemptFileStore",
        "MyGardenWorld.Game.BenefitBox.BenefitBoxDrawAttemptArchiveFileStore", "MyGardenWorld.Game.BenefitBox.BenefitBoxDrawAttemptFileStore",
        "MyGardenWorld.Game.Cultivation.CultivationAttemptFileStore",
        "MyGardenWorld.Game.Cultivation.CultivationCooldownFileStore",
        "MyGardenWorld.Game.CustomerOrders.CustomerOrderRejectCooldownFileStore",
        "MyGardenWorld.Game.CustomerOrders.CustomerOrderSubmitAttemptFileStore",
        "MyGardenWorld.Game.CyclicStory.CyclicNoteAttemptArchiveFileStore",
        "MyGardenWorld.Game.CyclicStory.CyclicNoteAttemptFileStore",
        "MyGardenWorld.Game.CyclicStory.CyclicNoteRewardEvidenceFileStore",
        "MyGardenWorld.Game.CyclicStory.CyclicStoryAttemptArchiveFileStore",
        "MyGardenWorld.Game.CyclicStory.CyclicStoryAttemptFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerArtFirstShareArchiveFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerArtFirstShareFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerRackGoldCollectAttemptFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerRackMakeAttemptArchiveFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerRackMakeAttemptFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerRackSellAttemptArchiveFileStore",
        "MyGardenWorld.Game.FlowerRack.FlowerRackSellAttemptFileStore",
        "MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeAttemptFileStore",
        "MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardCooldownFileStore",
        "MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardLedgerFileStore",
        "MyGardenWorld.Game.GardenLand.GardenLandActionAttemptArchiveFileStore",
        "MyGardenWorld.Game.GardenLand.GardenLandActionAttemptFileStore",
        "MyGardenWorld.Game.GardenLand.GardenLandHarvestAttemptArchiveFileStore",
        "MyGardenWorld.Game.GardenLand.GardenLandHarvestAttemptFileStore",
        "MyGardenWorld.Game.GardenWater.FreeWaterAttemptArchiveFileStore",
        "MyGardenWorld.Game.GardenWater.FreeWaterAttemptFileStore",
        "MyGardenWorld.Game.GardenWater.WaterwheelBucketAttemptFileStore",
        "MyGardenWorld.Game.Mail.MailAttemptFileStore",
        "MyGardenWorld.Game.MaterialShop.MaterialShopPurchaseAttemptArchiveFileStore",
        "MyGardenWorld.Game.MaterialShop.MaterialShopPurchaseAttemptFileStore",
        "MyGardenWorld.Game.MaterialShop.MaterialShopRefreshAttemptArchiveFileStore",
        "MyGardenWorld.Game.MaterialShop.MaterialShopRefreshAttemptFileStore",
        "MyGardenWorld.Game.PalaceOrders.MainTaskRewardAttemptFileStore",
        "MyGardenWorld.Game.PalaceOrders.MainTaskRewardRoundFileStore",
        "MyGardenWorld.Game.PalaceOrders.PalaceOrderReservationFileStore",
        "MyGardenWorld.Game.PalaceOrders.PalaceOrderShortageFileStore",
        "MyGardenWorld.Game.Pearl.PearlDailyFreeAttemptArchiveFileStore",
        "MyGardenWorld.Game.Pearl.PearlDailyFreeAttemptFileStore",
        "MyGardenWorld.Game.Pearl.PearlHireAttemptFileStore",
        "MyGardenWorld.Game.ResidentOrders.ResidentMilestoneAttemptArchiveFileStore",
        "MyGardenWorld.Game.ResidentOrders.ResidentMilestoneAttemptFileStore",
        "MyGardenWorld.Game.ResidentOrders.ResidentOrderSubmitAttemptArchiveFileStore",
        "MyGardenWorld.Game.ResidentOrders.ResidentOrderSubmitAttemptFileStore",
        "MyGardenWorld.Game.ShareRewards.ShareRewardAttemptFileStore",
        "MyGardenWorld.Game.ShareRewards.ShareRewardCultivationCooldownFileStore",
        "MyGardenWorld.Game.SpecialOrders.SpecialOrderHandinAttemptFileStore",
        "MyGardenWorld.Game.SpecialOrders.SpecialOrderStockFreezeFileStore",
        "MyGardenWorld.Game.SpecialOrders.SpecialOrderVideoFailureCooldownFileStore",
        "MyGardenWorld.Game.TeamOrders.TeamOrderPaidRenewAttemptFileStore",
        "MyGardenWorld.Game.VideoRewards.VideoRewardAttemptArchiveFileStore",
        "MyGardenWorld.Game.VideoRewards.VideoRewardAttemptFileStore",
        "MyGardenWorld.Game.VipTiming.MonthFlowerAttemptFileStore",
        "MyGardenWorld.Game.Waterwheel.WaterwheelBucketGenerationFileStore",
        "MyGardenWorld.Game.WeeklyRewards.WeeklyRewardActionCooldownFileStore",
        "MyGardenWorld.Game.WeeklyRewards.WeeklyRewardClaimAttemptArchiveFileStore",
        "MyGardenWorld.Game.WeeklyRewards.WeeklyRewardClaimAttemptFileStore",
        "MyGardenWorld.Game.WeeklyRewards.WeeklyRewardRoundBudgetFileStore",
        "MyGardenWorld.Game.ActivityRewards.YzCallAttemptArchiveFileStore",
    ];

    [Fact]
    public void AttemptRules_registry_matches_reflection_discovery()
    {
        var discovered = typeof(MaterialShopRefreshAttemptRules).Assembly.GetTypes()
            .Where(t => t.IsAbstract && t.IsSealed && t.Name.EndsWith("AttemptRules", StringComparison.Ordinal))
            .Select(t => t.FullName!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedAttemptRules.Length, discovered.Count);
        Assert.True(discovered.SetEquals(ExpectedAttemptRules), "Unregistered or stale AttemptRules: " + string.Join(", ", discovered.Except(ExpectedAttemptRules).Concat(ExpectedAttemptRules.Except(discovered)).OrderBy(x => x)));
    }

    [Fact]
    public void FileStore_registry_matches_reflection_discovery()
    {
        var discovered = typeof(MaterialShopRefreshAttemptFileStore).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.Name.EndsWith("FileStore", StringComparison.Ordinal))
            .Select(t => t.FullName!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(ExpectedFileStores.Length, discovered.Count);
        Assert.True(discovered.SetEquals(ExpectedFileStores), "Unregistered or stale FileStore: " + string.Join(", ", discovered.Except(ExpectedFileStores).Concat(ExpectedFileStores.Except(discovered)).OrderBy(x => x)));
    }

    [Fact]
    public void Every_attempt_rules_type_exposes_IsValid_and_every_store_takes_path_and_storage()
    {
        foreach (var name in ExpectedAttemptRules)
        {
            var type = typeof(MaterialShopRefreshAttemptRules).Assembly.GetType(name);
            Assert.NotNull(type);
            // FlowerUpgradeAttemptRules is a single-attempt, in-memory-only rule set with no ledger;
            // its Create guards replace a ledger IsValid, so it is the one documented exception.
            if (name == "MyGardenWorld.Rules.FlowerUpgrade.FlowerUpgradeAttemptRules") continue;
            Assert.Contains(type!.GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == "IsValid" && m.GetParameters().Length == 1);
        }
        foreach (var name in ExpectedFileStores)
        {
            var type = typeof(MaterialShopRefreshAttemptFileStore).Assembly.GetType(name);
            Assert.NotNull(type);
            Assert.Contains(type!.GetConstructors(), c => c.GetParameters().Length == 2 && c.GetParameters()[0].ParameterType == typeof(string) && c.GetParameters()[1].ParameterType == typeof(IAtomicLedgerStorage));
        }
    }

    private static string TempPath(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ledger-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    [Fact]
    public void MaterialShopRefresh_contract_capacity_duplicate_phase_and_codec_strictness()
    {
        var ledger = MaterialShopRefreshAttemptLedger.Empty;
        for (var refreshNo = 1; refreshNo <= MaterialShopRefreshAttemptRules.MaxKeptAttempts; refreshNo++)
        {
            Assert.True(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-29", refreshNo, 0, 0, out ledger, out _));
        }
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(ledger));
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-29", 501, 0, 0, out _, out var fullReason));
        Assert.Equal("material-shop-refresh-attempt-ledger-full", fullReason);
        var duplicate = new MaterialShopRefreshAttemptLedger(ImmutableArray.Create(
            new MaterialShopRefreshAttemptEntry("2026-12-29", 1, 0, 0, MaterialShopRefreshAttemptPhase.Reserved, null),
            new MaterialShopRefreshAttemptEntry("2026-12-29", 1, 0, 0, MaterialShopRefreshAttemptPhase.Reserved, null)));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(duplicate));
        var one = MaterialShopRefreshAttemptLedger.Empty;
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(one, "2026-12-29", 1, 0, 0, out one, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkConfirmed(one, "2026-12-29", 1, out _, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(one, "2026-12-29", 1, out one, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkConfirmed(one, "2026-12-29", 1, out one, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkRejected(one, "2026-12-29", 1, (MaterialShopRefreshRejection)999, out _, out _));
        var json = MaterialShopRefreshAttemptCodec.Serialize(one);
        Assert.True(MaterialShopRefreshAttemptCodec.TryDeserialize(json, out var roundTripped));
        Assert.Equal(one.Entries, roundTripped!.Entries);
        Assert.False(MaterialShopRefreshAttemptCodec.TryDeserialize(json[..^3], out _));
        Assert.False(MaterialShopRefreshAttemptCodec.TryDeserialize("{\"version\":1,\"version\":1,\"entries\":[]}", out _));
        Assert.False(MaterialShopRefreshAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-29\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":0,\"phase\":0,\"rejection\":null}]}", out _));
    }

    [Fact]
    public void MaterialShopRefresh_store_contract_missing_write_readback_lease_and_corrupt()
    {
        var path = TempPath("refresh.json");
        var store = new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Missing, store.TryRead(out _));
        var ledger = MaterialShopRefreshAttemptLedger.Empty;
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-29", 1, 0, 0, out ledger, out _));
        Assert.True(store.TryWrite(ledger));
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Ok, store.TryRead(out var readBack));
        Assert.Equal(ledger.Entries, readBack!.Entries);
        Assert.True(store.TryAcquireExclusiveLease(out var lease));
        Assert.False(store.TryAcquireExclusiveLease(out _));
        lease.Dispose();
        File.WriteAllText(path, "{broken", new UTF8Encoding(false));
        Assert.Equal(MaterialShopRefreshAttemptFileStoreReadStatus.Invalid, store.TryRead(out _));
        Assert.Equal("{broken", File.ReadAllText(path));
    }

    [Fact]
    public void YzCall_contract_attempt_id_increasing_unique_key_capacity_and_codec()
    {
        var ledger = YzCallAttemptLedger.Empty;
        for (long id = 1; id <= YzCallAttemptRules.MaxKeptAttempts; id++)
        {
            var transition = YzCallAttemptRules.Reserve(ledger, id, new YzCallAttemptKey(id, new DateOnly(2026, 12, 29)));
            Assert.True(transition.Accepted);
            ledger = transition.State;
        }
        Assert.False(YzCallAttemptRules.Reserve(ledger, 501, new YzCallAttemptKey(501, new DateOnly(2026, 12, 29))).Accepted);
        var first = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(1, new DateOnly(2026, 12, 29)));
        Assert.True(first.Accepted);
        Assert.False(YzCallAttemptRules.Reserve(first.State, 1, new YzCallAttemptKey(2, new DateOnly(2026, 12, 29))).Accepted);
        Assert.False(YzCallAttemptRules.Reserve(first.State, 2, new YzCallAttemptKey(1, new DateOnly(2026, 12, 29))).Accepted);
        Assert.False(YzCallAttemptRules.MarkAttempted(first.State, 2).Accepted);
        Assert.True(YzCallAttemptRules.MarkAttempted(first.State, 1).Accepted);
        var json = YzCallAttemptCodec.Serialize(first.State);
        Assert.True(YzCallAttemptCodec.TryDeserialize(json, out var roundTripped, out _));
        Assert.True(YzCallAttemptRules.IsValid(roundTripped));
        Assert.False(YzCallAttemptCodec.TryDeserialize(json[..^2], out _, out _));
    }

    [Fact]
    public void YzCall_store_contract_missing_write_read_lease_and_corrupt()
    {
        var path = TempPath("yzcall.json");
        var store = new YzCallAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(YzCallAttemptFileStatus.Missing, store.Read().Status);
        var ledger = YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(1, new DateOnly(2026, 12, 29))).State;
        store.Write(ledger);
        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        Assert.True(YzCallAttemptRules.IsValid(read.Ledger) && read.Ledger!.Equals(ledger));
        var lease = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(lease);
        Assert.Null(store.TryAcquireExclusiveLease(out _));
        lease!.Dispose();
        File.WriteAllText(path, "{broken", new UTF8Encoding(false));
        Assert.Equal(YzCallAttemptFileStatus.Invalid, store.Read().Status);
        Assert.Equal("{broken", File.ReadAllText(path));
    }

    [Fact]
    public void CyclicStory_contract_phase_pairs_and_settle_only_from_inflight()
    {
        var key = new CyclicStoryAttemptKey(77, "period-1", 3);
        var reserved = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, 1, key);
        Assert.True(reserved.Accepted);
        Assert.False(CyclicStoryAttemptRules.SettleInFlight(reserved.State, 1, CyclicStoryAttemptOutcome.Confirmed).Accepted);
        var inFlight = CyclicStoryAttemptRules.MarkInFlight(reserved.State, 1);
        Assert.True(inFlight.Accepted);
        var settled = CyclicStoryAttemptRules.SettleInFlight(inFlight.State, 1, CyclicStoryAttemptOutcome.Confirmed);
        Assert.True(settled.Accepted);
        Assert.Equal(CyclicStoryAttemptPhase.Confirmed, settled.State.Entries[0].Phase);
        Assert.False(CyclicStoryAttemptRules.ResolveUnknown(settled.State, 1, CyclicStoryAttemptOutcome.Confirmed).Accepted);
    }
}
