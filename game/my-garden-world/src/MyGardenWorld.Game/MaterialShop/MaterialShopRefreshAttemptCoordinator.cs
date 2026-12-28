using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Coordinates durable material-shop refresh attempts under an exclusive file lease. Missing files start from Empty; Invalid or a busy lease fails closed. Writes are re-read and verified before success.</summary>
public sealed class MaterialShopRefreshAttemptCoordinator
{
    private readonly MaterialShopRefreshAttemptFileStore _store;

    public MaterialShopRefreshAttemptCoordinator(MaterialShopRefreshAttemptFileStore store) => _store = store;

    public MaterialShopRefreshAttemptOperationResult Reserve(string dayKey, int refreshNo, int expectedCostYuanbao, long expectedMrCountAfter)
    {
        if (!_store.TryAcquireExclusiveLease(out var lease)) return Unavailable("material-shop-refresh-attempt-file-lock-busy");
        using (lease)
        {
            var status = _store.TryRead(out var ledger);
            if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Invalid) return Unavailable("material-shop-refresh-attempt-file-invalid");
            if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Missing) ledger = MaterialShopRefreshAttemptLedger.Empty;
            if (!MaterialShopRefreshAttemptRules.TryReserve(ledger, dayKey, refreshNo, expectedCostYuanbao, expectedMrCountAfter, out var updated, out var reason))
                return new MaterialShopRefreshAttemptOperationResult(false, MaterialShopRefreshAttemptOperationStatus.Rejected, reason, null);
            return WriteAndVerify(updated, reason);
        }
    }

    public MaterialShopRefreshAttemptOperationResult MarkPending(string dayKey, int refreshNo)
    {
        if (!_store.TryAcquireExclusiveLease(out var lease)) return Unavailable("material-shop-refresh-attempt-file-lock-busy");
        using (lease)
        {
            var status = _store.TryRead(out var ledger);
            if (status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok) return Unavailable("material-shop-refresh-attempt-file-unavailable");
            if (!MaterialShopRefreshAttemptRules.TryMarkPending(ledger, dayKey, refreshNo, out var updated, out var reason))
                return new MaterialShopRefreshAttemptOperationResult(false, MaterialShopRefreshAttemptOperationStatus.Rejected, reason, null);
            return WriteAndVerify(updated, reason);
        }
    }

    public MaterialShopRefreshAttemptOperationResult MarkConfirmed(string dayKey, int refreshNo)
    {
        if (!_store.TryAcquireExclusiveLease(out var lease)) return Unavailable("material-shop-refresh-attempt-file-lock-busy");
        using (lease)
        {
            var status = _store.TryRead(out var ledger);
            if (status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok) return Unavailable("material-shop-refresh-attempt-file-unavailable");
            if (!MaterialShopRefreshAttemptRules.TryMarkConfirmed(ledger, dayKey, refreshNo, out var updated, out var reason))
                return new MaterialShopRefreshAttemptOperationResult(false, MaterialShopRefreshAttemptOperationStatus.Rejected, reason, null);
            return WriteAndVerify(updated, reason);
        }
    }

    public MaterialShopRefreshAttemptOperationResult MarkLockedUnknown(string dayKey, int refreshNo)
    {
        if (!_store.TryAcquireExclusiveLease(out var lease)) return Unavailable("material-shop-refresh-attempt-file-lock-busy");
        using (lease)
        {
            var status = _store.TryRead(out var ledger);
            if (status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok) return Unavailable("material-shop-refresh-attempt-file-unavailable");
            if (!MaterialShopRefreshAttemptRules.TryMarkLockedUnknown(ledger, dayKey, refreshNo, out var updated, out var reason))
                return new MaterialShopRefreshAttemptOperationResult(false, MaterialShopRefreshAttemptOperationStatus.Rejected, reason, null);
            return WriteAndVerify(updated, reason);
        }
    }

    public MaterialShopRefreshAttemptOperationResult MarkRejected(string dayKey, int refreshNo, MaterialShopRefreshRejection rejection)
    {
        if (!_store.TryAcquireExclusiveLease(out var lease)) return Unavailable("material-shop-refresh-attempt-file-lock-busy");
        using (lease)
        {
            var status = _store.TryRead(out var ledger);
            if (status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok) return Unavailable("material-shop-refresh-attempt-file-unavailable");
            if (!MaterialShopRefreshAttemptRules.TryMarkRejected(ledger, dayKey, refreshNo, rejection, out var updated, out var reason))
                return new MaterialShopRefreshAttemptOperationResult(false, MaterialShopRefreshAttemptOperationStatus.Rejected, reason, null);
            return WriteAndVerify(updated, reason);
        }
    }

    private MaterialShopRefreshAttemptOperationResult WriteAndVerify(MaterialShopRefreshAttemptLedger updated, string reason)
    {
        try
        {
            _store.TryWrite(updated);
        }
        catch (IOException)
        {
            return Unavailable("material-shop-refresh-attempt-file-write-failed");
        }
        if (_store.TryRead(out var readBack) != MaterialShopRefreshAttemptFileStoreReadStatus.Ok
            || MaterialShopRefreshAttemptCodec.Serialize(readBack) != MaterialShopRefreshAttemptCodec.Serialize(updated))
            return Unavailable("material-shop-refresh-attempt-file-readback-mismatch");
        return new MaterialShopRefreshAttemptOperationResult(true, MaterialShopRefreshAttemptOperationStatus.Ok, reason, updated);
    }

    private static MaterialShopRefreshAttemptOperationResult Unavailable(string reason) =>
        new(false, MaterialShopRefreshAttemptOperationStatus.Unavailable, reason, null);
}

public enum MaterialShopRefreshAttemptOperationStatus
{
    Ok,
    Rejected,
    Unavailable,
}

public sealed record MaterialShopRefreshAttemptOperationResult(bool Success, MaterialShopRefreshAttemptOperationStatus Status, string Reason, MaterialShopRefreshAttemptLedger? Ledger);
