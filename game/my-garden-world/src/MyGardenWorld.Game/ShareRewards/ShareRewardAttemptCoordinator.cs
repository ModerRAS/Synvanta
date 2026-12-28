using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

public sealed record ShareRewardAttemptOperation(bool Accepted, string Reason, ShareRewardAttemptLedger? State);

/// <summary>
/// Coordinates explicit-file share attempt transitions under one exclusive lease. It never dispatches a share,
/// calls a platform SDK, selects rewards, or verifies that business outcomes are genuine.
/// </summary>
public sealed class ShareRewardAttemptCoordinator
{
    private readonly ShareRewardAttemptFileStore _store;

    public ShareRewardAttemptCoordinator(ShareRewardAttemptFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public ShareRewardAttemptOperation Read() => FromStoreRead(_store.Read());

    /// <summary>Reads the ledger under the store's cooperative exclusive lease so a concurrent
    /// coordinator cannot interleave a write with the read; a busy lease is not accepted.</summary>
    public ShareRewardAttemptOperation ReadUnderLease()
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(false, leaseError ?? "share-attempt-ledger-lock-unavailable", null);
        return FromStoreRead(_store.Read());
    }

    private static ShareRewardAttemptOperation FromStoreRead(ShareRewardAttemptFileRead read) =>
        read.Status == ShareRewardAttemptFileStatus.Invalid
            ? new(false, read.Error ?? "share-attempt-file-invalid", null)
            : new(true, read.Status == ShareRewardAttemptFileStatus.Missing ? "share-attempt-ledger-missing" : "share-attempt-ledger-valid", read.State);

    public ShareRewardAttemptOperation Reserve(ShareRewardKind kind, string dayKey, long targetId)
    {
        if (ShareRewardAttemptRules.DailyLimit(kind) == 0 || !ValidDay(dayKey))
            return new(false, "share-attempt-ledger-invalid", null);
        return Mutate(state => ShareRewardAttemptRules.Reserve(state ?? ShareRewardAttemptRules.CreateEmpty(kind, dayKey), kind, dayKey, targetId));
    }

    public ShareRewardAttemptOperation MarkInFlight() => Mutate(static state => state is null
        ? new(false, "share-attempt-ledger-unavailable", null) : ShareRewardAttemptRules.MarkInFlight(state));

    public ShareRewardAttemptOperation Settle(ShareRewardAttemptPhase outcome) => Mutate(state => state is null
        ? new(false, "share-attempt-ledger-unavailable", null) : ShareRewardAttemptRules.Settle(state, outcome));

    public ShareRewardAttemptOperation RollToDay(string newDayKey) => Mutate(state => state is null
        ? new(false, "share-attempt-ledger-unavailable", null) : ShareRewardAttemptRules.RollToDay(state, newDayKey));

    private ShareRewardAttemptOperation Mutate(Func<ShareRewardAttemptLedger?, ShareRewardAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(false, leaseError ?? "share-attempt-ledger-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == ShareRewardAttemptFileStatus.Invalid)
            return new(false, read.Error ?? "share-attempt-file-invalid", null);
        ShareRewardAttemptTransition result;
        try { result = transition(read.State); }
        catch (ArgumentOutOfRangeException) { return new(false, "share-attempt-ledger-invalid", null); }
        if (!result.Accepted) return ToOperation(result);
        try { _store.Write(result.State!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new(false, "share-attempt-ledger-write-failed", null);
        }
        return ToOperation(result);
    }

    private static ShareRewardAttemptOperation ToOperation(ShareRewardAttemptTransition transition) =>
        new(transition.Accepted, transition.Reason, transition.State);

    private static bool ValidDay(string? dayKey) => DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
}
