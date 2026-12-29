namespace MyGardenWorld.Host;

/// <summary>Whether a catalogued file-backed state is a direct FileStore (probeable by path) or an adapter
/// over other stores that has no single file of its own.</summary>
public enum LedgerCatalogKind
{
    FileStore,
    FileStateSource
}

/// <summary>Single source of truth for every file-backed ledger in the game. Host registrations and the
/// read-only LedgerStatusScanner both consume this catalog; neither keeps its own list of stores.</summary>
public sealed record LedgerCatalogDescriptor(string Key, string DisplayName, string? FileName, Type StoreType, LedgerCatalogKind Kind, bool Probeable, string? NonProbeableReason)
{
    public static LedgerCatalogDescriptor FileStore<T>(string displayName, string fileName)
        where T : class
        => new(typeof(T).Name, displayName, fileName, typeof(T), LedgerCatalogKind.FileStore, true, null);
}

public static class LedgerCatalog
{
    public static IReadOnlyList<LedgerCatalogDescriptor> All { get; } =
    [
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerRack.FlowerRackSellAttemptFileStore>("FlowerRackSellAttempt", "flower-rack-sell-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerRack.FlowerRackMakeAttemptFileStore>("FlowerRackMakeAttempt", "flower-rack-make-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerRack.FlowerRackGoldCollectAttemptFileStore>("FlowerRackGoldCollectAttempt", "flower-rack-gold-collect-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.WeeklyRewards.WeeklyRewardRoundBudgetFileStore>("WeeklyRewardRoundBudget", "weekly-reward-round-budget.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerRack.FlowerArtFirstShareFileStore>("FlowerArtFirstShare", "flower-art-first-share.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.WeeklyRewards.WeeklyRewardClaimAttemptFileStore>("WeeklyRewardClaimAttempt", "weekly-reward-claim-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.WeeklyRewards.WeeklyRewardActionCooldownFileStore>("WeeklyRewardActionCooldown", "weekly-reward-action-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.CustomerOrders.CustomerOrderSubmitAttemptFileStore>("CustomerOrderSubmitAttempt", "customer-order-submit-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.CustomerOrders.CustomerOrderRejectCooldownFileStore>("CustomerOrderRejectCooldown", "customer-order-reject-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Waterwheel.WaterwheelBucketGenerationFileStore>("WaterwheelBucketGeneration", "waterwheel-bucket-generation.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.BenefitBox.BenefitBoxDrawAttemptFileStore>("BenefitBoxDrawAttempt", "benefit-box-draw-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Cultivation.CultivationCooldownFileStore>("CultivationCooldown", "cultivation-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Cultivation.CultivationAttemptFileStore>("CultivationAttempt", "cultivation-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.VipTiming.MonthFlowerAttemptFileStore>("MonthFlowerAttempt", "month-flower-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.CyclicStory.CyclicNoteAttemptFileStore>("CyclicNoteAttempt", "cyclic-note-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.ActivityRewards.YzCallAttemptFileStore>("YzCallAttempt", "yzcall-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.VideoRewards.VideoRewardAttemptFileStore>("VideoRewardAttempt", "video-reward-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.TeamOrders.TeamOrderPaidRenewAttemptFileStore>("TeamOrderPaidRenewAttempt", "team-order-paid-renew-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Mail.MailAttemptFileStore>("MailAttempt", "mail-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.GardenLand.GardenLandHarvestAttemptFileStore>("GardenLandHarvestAttempt", "garden-land-harvest-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.PalaceOrders.PalaceOrderShortageFileStore>("PalaceOrderShortage", "palace-order-shortage.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.GardenLand.GardenLandActionAttemptFileStore>("GardenLandActionAttempt", "garden-land-action-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.CyclicStory.CyclicNoteRewardEvidenceFileStore>("CyclicNoteRewardEvidence", "cyclic-note-reward-evidence.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.PalaceOrders.PalaceOrderReservationFileStore>("PalaceOrderReservation", "palace-order-reservation.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeAttemptFileStore>("FlowerUpgradeAttempt", "flower-upgrade-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.PalaceOrders.MainTaskRewardAttemptFileStore>("MainTaskRewardAttempt", "main-task-reward-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.GardenWater.WaterwheelBucketAttemptFileStore>("WaterwheelBucketAttempt", "waterwheel-bucket-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.CyclicStory.CyclicStoryAttemptFileStore>("CyclicStoryAttempt", "cyclic-story-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.PalaceOrders.MainTaskRewardRoundFileStore>("MainTaskRewardRound", "main-task-reward-round.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardLedgerFileStore>("FlowerUpgradeGuardLedger", "flower-upgrade-guard-ledger.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardCooldownFileStore>("FlowerUpgradeGuardCooldown", "flower-upgrade-guard-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.SpecialOrders.SpecialOrderVideoFailureCooldownFileStore>("SpecialOrderVideoFailureCooldown", "special-order-video-failure-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.GardenWater.FreeWaterAttemptFileStore>("FreeWaterAttempt", "free-water-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.SpecialOrders.SpecialOrderStockFreezeFileStore>("SpecialOrderStockFreeze", "special-order-stock-freeze.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.SpecialOrders.SpecialOrderHandinAttemptFileStore>("SpecialOrderHandinAttempt", "special-order-handin-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.MaterialShop.MaterialShopPurchaseAttemptFileStore>("MaterialShopPurchaseAttempt", "material-shop-purchase-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.MaterialShop.MaterialShopRefreshAttemptFileStore>("MaterialShopRefreshAttempt", "material-shop-refresh-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Pearl.PearlDailyFreeAttemptFileStore>("PearlDailyFreeAttempt", "pearl-daily-free-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.ResidentOrders.ResidentMilestoneAttemptFileStore>("ResidentMilestoneAttempt", "resident-milestone-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.ShareRewards.ShareRewardAttemptFileStore>("ShareRewardAttempt", "share-reward-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.ResidentOrders.ResidentOrderSubmitAttemptFileStore>("ResidentOrderSubmitAttempt", "resident-order-submit-attempt.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.ShareRewards.ShareRewardCultivationCooldownFileStore>("ShareRewardCultivationCooldown", "share-reward-cultivation-cooldown.json"),
        LedgerCatalogDescriptor.FileStore<MyGardenWorld.Game.Pearl.PearlHireAttemptFileStore>("PearlHireAttempt", "pearl-hire-attempt.json"),
        new LedgerCatalogDescriptor(typeof(MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardFileStateSource).Name, "FlowerUpgradeGuardFileStateSource", null, typeof(MyGardenWorld.Game.FlowerUpgrade.FlowerUpgradeGuardFileStateSource), LedgerCatalogKind.FileStateSource, false, "Adapter over FlowerUpgradeGuardLedgerFileStore and FlowerUpgradeGuardCooldownFileStore; no single file to probe."),
        new LedgerCatalogDescriptor(typeof(MyGardenWorld.Game.BenefitBox.BenefitBoxFailureCooldownStore).Name, "BenefitBoxFailureCooldown", null, typeof(MyGardenWorld.Game.BenefitBox.BenefitBoxFailureCooldownStore), LedgerCatalogKind.FileStore, false, "Caller-supplied path only; no canonical state-directory file name to probe."),
        new LedgerCatalogDescriptor(typeof(MyGardenWorld.Game.ExperienceGuard.ExperienceGuardFollowStateStore).Name, "ExperienceGuardFollowState", null, typeof(MyGardenWorld.Game.ExperienceGuard.ExperienceGuardFollowStateStore), LedgerCatalogKind.FileStore, false, "Caller-supplied path only; no canonical state-directory file name to probe."),
        new LedgerCatalogDescriptor(typeof(MyGardenWorld.Game.Waterwheel.WaterwheelBucketFailureStore).Name, "WaterwheelBucketFailure", null, typeof(MyGardenWorld.Game.Waterwheel.WaterwheelBucketFailureStore), LedgerCatalogKind.FileStore, false, "Caller-supplied path only; no canonical state-directory file name to probe.")
    ];

    /// <summary>Direct FileStores that the read-only scanner can probe by file name.</summary>
    public static IReadOnlyList<LedgerCatalogDescriptor> Probeable => All.Where(entry => entry.Probeable).ToArray();

    public static LedgerCatalogDescriptor? Find(Type storeType) => All.FirstOrDefault(entry => entry.StoreType == storeType);
}