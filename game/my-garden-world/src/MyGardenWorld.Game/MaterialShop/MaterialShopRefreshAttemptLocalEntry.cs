using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Manual local entry for the material-shop refresh attempt ledger. Disabled by default:
/// nothing calls it automatically and no timer is started. <see cref="Archive"/> and
/// <see cref="TryReserveChecked"/> are explicit, lease-guarded operations only.</summary>
public sealed class MaterialShopRefreshAttemptLocalEntry
{
    private readonly IMaterialShopRefreshAttemptStore _live;
    private readonly IMaterialShopRefreshAttemptArchiveResolver _resolver;

    public MaterialShopRefreshAttemptLocalEntry(IMaterialShopRefreshAttemptStore live, IMaterialShopRefreshAttemptArchiveResolver resolver)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
    }

    public MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey) =>
        MaterialShopRefreshAttemptArchiveCoordinator.Archive(_live, month => _resolver.ForMonth(month), currentDayKey);

    /// <summary>Reserves a refresh attempt only when the (DayKey, RefreshNo) key is absent from
    /// live and every known archive shard, all under one lease set. On success the live ledger
    /// is written and read back verified. Returns false with a reason and writes nothing otherwise.</summary>
    public bool TryReserveChecked(string? dayKey, int refreshNo, int expectedCostYuanbao, long expectedMrCountAfter, out string? reason)
    {
        reason = "material-shop-refresh-attempt-unavailable";
        if (!MaterialShopRefreshAttemptRules.IsValidDayKey(dayKey)) { reason = "material-shop-refresh-attempt-daykey-invalid"; return false; }
        if (refreshNo < 1 || expectedCostYuanbao < 0 || expectedMrCountAfter < 0)
        {
            reason = "material-shop-refresh-attempt-input-invalid";
            return false;
        }
        ILedgerLease? liveLease = null;
        try
        {
            if (!_live.TryAcquireExclusiveLease(out liveLease) || liveLease is null) return false;
            using (liveLease)
            {
                var acquired = new List<(IMaterialShopRefreshAttemptStore Store, ILedgerLease Lease)>();
                try
                {
                    foreach (var monthKey in _resolver.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
                    {
                        var shard = _resolver.ForMonth(monthKey);
                        if (shard is null || !shard.TryAcquireExclusiveLease(out var lease) || lease is null) return false;
                        acquired.Add((shard, lease));
                    }

                    var liveStatus = _live.TryRead(out var liveLedger);
                    if (liveStatus == MaterialShopRefreshAttemptFileStoreReadStatus.Invalid) return false;
                    if (liveStatus == MaterialShopRefreshAttemptFileStoreReadStatus.Missing) liveLedger = MaterialShopRefreshAttemptLedger.Empty;
                    if ((liveStatus != MaterialShopRefreshAttemptFileStoreReadStatus.Ok && liveStatus != MaterialShopRefreshAttemptFileStoreReadStatus.Missing) || !MaterialShopRefreshAttemptRules.IsValid(liveLedger)) return false;
                    if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.RefreshNo == refreshNo))
                    {
                        reason = "material-shop-refresh-attempt-duplicate-refresh-day";
                        return false;
                    }
                    foreach (var (shard, _) in acquired)
                    {
                        var status = shard.TryRead(out var shardLedger);
                        if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Invalid) return false;
                        if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Missing) shardLedger = MaterialShopRefreshAttemptLedger.Empty;
                        if ((status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok && status != MaterialShopRefreshAttemptFileStoreReadStatus.Missing) || !MaterialShopRefreshAttemptRules.IsValid(shardLedger, MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth)) return false;
                        if (shardLedger.Entries.Any(e => e.Phase is not (MaterialShopRefreshAttemptPhase.Confirmed or MaterialShopRefreshAttemptPhase.Rejected))) return false;
                        if (shardLedger.Entries.Any(e => e.DayKey == dayKey && e.RefreshNo == refreshNo))
                        {
                            reason = "material-shop-refresh-attempt-duplicate-refresh-day";
                            return false;
                        }
                    }

                    if (!MaterialShopRefreshAttemptRules.TryReserve(liveLedger, dayKey!, refreshNo, expectedCostYuanbao, expectedMrCountAfter, out var updated, out var reserveReason) || updated is null)
                    {
                        reason = reserveReason;
                        return false;
                    }
                    if (!_live.TryWrite(updated)) return false;
                    if (_live.TryRead(out var verify) != MaterialShopRefreshAttemptFileStoreReadStatus.Ok
                        || MaterialShopRefreshAttemptCodec.Serialize(verify) != MaterialShopRefreshAttemptCodec.Serialize(updated)) return false;
                    reason = null;
                    return true;
                }
                finally
                {
                    foreach (var (_, lease) in acquired) lease.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
