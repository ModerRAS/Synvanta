using System.Globalization;
using MyGardenWorld.Rules.CustomerOrders;
using MyGardenWorld.Rules.FlowerRack;
using MyGardenWorld.Rules.GardenLand;
using MyGardenWorld.Rules.MaterialShop;
using MyGardenWorld.Rules.ResidentOrders;
using MyGardenWorld.Rules.TeamOrders;
using MyGardenWorld.Rules.VideoRewards;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

/// <summary>
/// P1 regression: every bounded attempt ledger fails closed when full instead of dropping
/// the oldest entry. A Pending entry must stay settleable, a duplicate settle must add no
/// record, and a locked (Unknown) key must stay locked after 500 entries are recorded.
/// </summary>
public sealed class AttemptLedgerFullFailClosedTests
{
    private const string Day = "2026-12-28";

    // Distinct canonical day keys for fill entries; base 2025-01-01 keeps every
    // offset (2..501) clear of the Day constant used for the first entry.
    private static string FillDay(int i) => new DateOnly(2025, 1, 1).AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public void TeamOrderPaidRenew_full_ledger_fails_closed_and_pending_settles()
    {
        var state = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "challenge-1", 10, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = TeamOrderPaidRenewAttemptRules.Reserve(state, i, $"challenge-{i}", 10, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = TeamOrderPaidRenewAttemptRules.Reserve(state, 501, "challenge-501", 10, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = TeamOrderPaidRenewAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = TeamOrderPaidRenewAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(TeamOrderPaidRenewAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(confirmed.State, 999, "challenge-1", 10, 1000).Accepted);
    }

    [Fact]
    public void GardenLandAction_full_ledger_fails_closed_and_pending_settles()
    {
        var state = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, Day, GardenLandActionKind.Water, 1, 0, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = GardenLandActionAttemptRules.Reserve(state, i, Day, GardenLandActionKind.Water, i, 0, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = GardenLandActionAttemptRules.Reserve(state, 501, Day, GardenLandActionKind.Water, 501, 0, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = GardenLandActionAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandActionAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(GardenLandActionAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(GardenLandActionAttemptRules.Reserve(confirmed.State, 999, Day, GardenLandActionKind.Water, 1, 0, 1000).Accepted);
    }

    [Fact]
    public void GardenLandHarvest_full_ledger_fails_closed_and_pending_settles()
    {
        var state = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, Day, 1, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = GardenLandHarvestAttemptRules.Reserve(state, i, Day, i, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = GardenLandHarvestAttemptRules.Reserve(state, 501, Day, 501, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = GardenLandHarvestAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandHarvestAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(GardenLandHarvestAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(GardenLandHarvestAttemptRules.Reserve(confirmed.State, 999, Day, 1, 1000).Accepted);
    }

    [Fact]
    public void MaterialShopPurchase_full_ledger_fails_closed_and_pending_settles()
    {
        var state = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, Day, 1, 10, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = MaterialShopPurchaseAttemptRules.Reserve(state, i, Day, i, 10, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = MaterialShopPurchaseAttemptRules.Reserve(state, 501, Day, 501, 10, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = MaterialShopPurchaseAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = MaterialShopPurchaseAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(confirmed.State, 999, Day, 1, 10, 1000).Accepted);
    }

    [Fact]
    public void WeeklyRewardClaim_full_ledger_fails_closed_and_pending_settles()
    {
        var state = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "claim-1", 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = WeeklyRewardClaimAttemptRules.Reserve(state, i, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, $"claim-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = WeeklyRewardClaimAttemptRules.Reserve(state, 501, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "claim-501", 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = WeeklyRewardClaimAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = WeeklyRewardClaimAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(WeeklyRewardClaimAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(WeeklyRewardClaimAttemptRules.Reserve(confirmed.State, 999, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "claim-1", 1000).Accepted);
    }

    [Fact]
    public void ResidentMilestone_full_ledger_fails_closed_and_pending_settles()
    {
        var state = ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, Day, 1, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = ResidentMilestoneAttemptRules.Reserve(state, i, FillDay(i), 1, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = ResidentMilestoneAttemptRules.Reserve(state, 501, FillDay(501), 1, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = ResidentMilestoneAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = ResidentMilestoneAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(ResidentMilestoneAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(ResidentMilestoneAttemptRules.Reserve(confirmed.State, 999, Day, 1, 1000).Accepted);
    }

    [Fact]
    public void ResidentOrderSubmit_full_ledger_fails_closed_and_pending_settles()
    {
        var state = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, Day, 1, "order-1", 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = ResidentOrderSubmitAttemptRules.Reserve(state, i, Day, 1, $"order-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = ResidentOrderSubmitAttemptRules.Reserve(state, 501, Day, 1, "order-501", 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = ResidentOrderSubmitAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = ResidentOrderSubmitAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(ResidentOrderSubmitAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(ResidentOrderSubmitAttemptRules.Reserve(confirmed.State, 999, Day, 1, "order-1", 1000).Accepted);
    }

    [Fact]
    public void VideoReward_full_ledger_fails_closed_and_pending_settles()
    {
        var state = VideoRewardAttemptRules.Reserve(VideoRewardAttemptLedger.Empty, 1, Day, 11, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = VideoRewardAttemptRules.Reserve(state, i, FillDay(i), 11, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = VideoRewardAttemptRules.Reserve(state, 501, FillDay(501), 11, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = VideoRewardAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = VideoRewardAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(VideoRewardAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(VideoRewardAttemptRules.Reserve(confirmed.State, 1, Day, 11, 1000).Accepted);
    }

    [Fact]
    public void FlowerRackMake_full_ledger_fails_closed_and_pending_settles()
    {
        var state = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, Day, 1, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackMakeAttemptRules.Reserve(state, i, Day, i, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = FlowerRackMakeAttemptRules.Reserve(state, 501, Day, 501, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = FlowerRackMakeAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackMakeAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(FlowerRackMakeAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(FlowerRackMakeAttemptRules.Reserve(confirmed.State, 999, Day, 1, 1000).Accepted);
    }

    [Fact]
    public void FlowerRackGoldCollect_full_ledger_fails_closed_and_pending_settles()
    {
        var state = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, Day, "collect-1", 5, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackGoldCollectAttemptRules.Reserve(state, i, Day, $"collect-{i}", 5, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = FlowerRackGoldCollectAttemptRules.Reserve(state, 501, Day, "collect-501", 5, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = FlowerRackGoldCollectAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackGoldCollectAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(FlowerRackGoldCollectAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(FlowerRackGoldCollectAttemptRules.Reserve(confirmed.State, 999, Day, "collect-1", 5, 1000).Accepted);
    }

    [Fact]
    public void FlowerRackSell_full_ledger_fails_closed_and_pending_settles()
    {
        var state = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, Day, "sell-1", 1, 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackSellAttemptRules.Reserve(state, i, Day, $"sell-{i}", 1, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = FlowerRackSellAttemptRules.Reserve(state, 501, Day, "sell-501", 1, 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = FlowerRackSellAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackSellAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(FlowerRackSellAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(FlowerRackSellAttemptRules.Reserve(confirmed.State, 999, Day, "sell-1", 1, 1000).Accepted);
    }

    [Fact]
    public void FlowerArtFirstShare_full_ledger_fails_closed_and_pending_settles()
    {
        var state = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, Day, 1, 0).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerArtFirstShareRules.Reserve(state, i, FillDay(i), 300000 + i, 0); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = FlowerArtFirstShareRules.Reserve(state, 501, FillDay(501), 300501, 0);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = FlowerArtFirstShareRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerArtFirstShareRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(FlowerArtFirstShareRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(FlowerArtFirstShareRules.Reserve(confirmed.State, 999, Day, 1, 0).Accepted);
    }

    [Fact]
    public void CustomerOrderSubmit_full_ledger_fails_closed_and_pending_settles()
    {
        var state = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, Day, 1, "fingerprint-1", 1000).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = CustomerOrderSubmitAttemptRules.Reserve(state, i, Day, 1, $"fingerprint-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        var overflow = CustomerOrderSubmitAttemptRules.Reserve(state, 501, Day, 1, "fingerprint-501", 1000);
        Assert.False(overflow.Accepted);
        Assert.Contains("ledger-full", overflow.Reason);
        var pending = CustomerOrderSubmitAttemptRules.MarkPending(state, 1);
        Assert.True(pending.Accepted);
        var confirmed = CustomerOrderSubmitAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(500, confirmed.State!.Entries.Length);
        Assert.False(CustomerOrderSubmitAttemptRules.MarkConfirmed(confirmed.State, 1).Accepted);
        Assert.False(CustomerOrderSubmitAttemptRules.Reserve(confirmed.State, 999, Day, 1, "fingerprint-1", 1000).Accepted);
    }

    [Fact]
    public void TeamOrderPaidRenew_locked_unknown_key_stays_locked_when_full()
    {
        var state = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "challenge-lock", 10, 1000).State;
        state = TeamOrderPaidRenewAttemptRules.MarkPending(state, 1).State;
        state = TeamOrderPaidRenewAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = TeamOrderPaidRenewAttemptRules.Reserve(state, i, $"challenge-{i}", 10, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(state, 999, "challenge-lock", 10, 1000).Accepted);
    }

    [Fact]
    public void GardenLandAction_locked_unknown_key_stays_locked_when_full()
    {
        var state = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, Day, GardenLandActionKind.Water, 1, 0, 1000).State;
        state = GardenLandActionAttemptRules.MarkPending(state, 1).State;
        state = GardenLandActionAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = GardenLandActionAttemptRules.Reserve(state, i, Day, GardenLandActionKind.Water, i, 0, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(GardenLandActionAttemptRules.Reserve(state, 999, Day, GardenLandActionKind.Water, 1, 0, 1000).Accepted);
    }

    [Fact]
    public void GardenLandHarvest_locked_unknown_key_stays_locked_when_full()
    {
        var state = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, Day, 1, 1000).State;
        state = GardenLandHarvestAttemptRules.MarkPending(state, 1).State;
        state = GardenLandHarvestAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = GardenLandHarvestAttemptRules.Reserve(state, i, Day, i, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(GardenLandHarvestAttemptRules.Reserve(state, 999, Day, 1, 1000).Accepted);
    }

    [Fact]
    public void MaterialShopPurchase_locked_unknown_key_stays_locked_when_full()
    {
        var state = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, Day, 1, 10, 1000).State;
        state = MaterialShopPurchaseAttemptRules.MarkPending(state, 1).State;
        state = MaterialShopPurchaseAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = MaterialShopPurchaseAttemptRules.Reserve(state, i, Day, i, 10, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(state, 999, Day, 1, 10, 1000).Accepted);
    }

    [Fact]
    public void WeeklyRewardClaim_locked_unknown_key_stays_locked_when_full()
    {
        var state = WeeklyRewardClaimAttemptRules.Reserve(WeeklyRewardClaimAttemptLedger.Empty, 1, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "claim-lock", 1000).State;
        state = WeeklyRewardClaimAttemptRules.MarkPending(state, 1).State;
        state = WeeklyRewardClaimAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = WeeklyRewardClaimAttemptRules.Reserve(state, i, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, $"claim-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(WeeklyRewardClaimAttemptRules.Reserve(state, 999, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "claim-lock", 1000).Accepted);
    }

    [Fact]
    public void ResidentOrderSubmit_locked_unknown_key_stays_locked_when_full()
    {
        var state = ResidentOrderSubmitAttemptRules.Reserve(ResidentOrderSubmitAttemptLedger.Empty, 1, Day, 1, "order-lock", 1000).State;
        state = ResidentOrderSubmitAttemptRules.MarkPending(state, 1).State;
        state = ResidentOrderSubmitAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = ResidentOrderSubmitAttemptRules.Reserve(state, i, Day, 1, $"order-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(ResidentOrderSubmitAttemptRules.Reserve(state, 999, Day, 1, "order-lock", 1000).Accepted);
    }

    [Fact]
    public void FlowerRackMake_locked_unknown_key_stays_locked_when_full()
    {
        var state = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, Day, 1, 1000).State;
        state = FlowerRackMakeAttemptRules.MarkPending(state, 1).State;
        state = FlowerRackMakeAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackMakeAttemptRules.Reserve(state, i, Day, i, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(FlowerRackMakeAttemptRules.Reserve(state, 999, Day, 1, 1000).Accepted);
    }

    [Fact]
    public void FlowerRackGoldCollect_locked_unknown_key_stays_locked_when_full()
    {
        var state = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, Day, "collect-lock", 5, 1000).State;
        state = FlowerRackGoldCollectAttemptRules.MarkPending(state, 1).State;
        state = FlowerRackGoldCollectAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackGoldCollectAttemptRules.Reserve(state, i, Day, $"collect-{i}", 5, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(FlowerRackGoldCollectAttemptRules.Reserve(state, 999, Day, "collect-lock", 5, 1000).Accepted);
    }

    [Fact]
    public void FlowerRackSell_locked_unknown_key_stays_locked_when_full()
    {
        var state = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, Day, "sell-lock", 1, 1000).State;
        state = FlowerRackSellAttemptRules.MarkPending(state, 1).State;
        state = FlowerRackSellAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = FlowerRackSellAttemptRules.Reserve(state, i, Day, $"sell-{i}", 1, 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(FlowerRackSellAttemptRules.Reserve(state, 999, Day, "sell-lock", 1, 1000).Accepted);
    }

    [Fact]
    public void CustomerOrderSubmit_locked_unknown_key_stays_locked_when_full()
    {
        var state = CustomerOrderSubmitAttemptRules.Reserve(CustomerOrderSubmitAttemptLedger.Empty, 1, Day, 1, "fingerprint-lock", 1000).State;
        state = CustomerOrderSubmitAttemptRules.MarkPending(state, 1).State;
        state = CustomerOrderSubmitAttemptRules.MarkLockedUnknown(state, 1).State;
        for (var i = 2; i <= 500; i++)
        {
            var fill = CustomerOrderSubmitAttemptRules.Reserve(state, i, Day, 1, $"fingerprint-{i}", 1000); Assert.True(fill.Accepted); state = fill.State;
        }
        Assert.False(CustomerOrderSubmitAttemptRules.Reserve(state, 999, Day, 1, "fingerprint-lock", 1000).Accepted);
    }

}
