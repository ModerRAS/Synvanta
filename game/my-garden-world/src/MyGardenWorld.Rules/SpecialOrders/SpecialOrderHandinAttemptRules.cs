using System.Collections.Immutable;

namespace MyGardenWorld.Rules.SpecialOrders;

public enum SpecialOrderHandinAttemptPhase { Pending = 1, InFlight = 2, Confirmed = 3, BusinessRejected = 4, Unknown = 5 }

public enum SpecialOrderHandinOutcome { Confirmed = 1, BusinessRejected = 2, Unknown = 3 }

public sealed record SpecialOrderHandinAttemptEntry(long AttemptId, SpecialOrderKind Kind, SpecialOrderFingerprint Fingerprint, SpecialOrderHandinAttemptPhase Phase);

/// <summary>Immutable ordered attempt ledger snapshot. Equality compares keys by value, not array references.</summary>
public sealed record SpecialOrderHandinAttemptLedger(ImmutableArray<SpecialOrderHandinAttemptEntry> Entries)
{
    public static readonly SpecialOrderHandinAttemptLedger Empty = new(ImmutableArray<SpecialOrderHandinAttemptEntry>.Empty);

    public bool Equals(SpecialOrderHandinAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.Kind != b.Kind || a.Phase != b.Phase
                || !SpecialOrderStockFreezeRules.Matches(a.Fingerprint, b.Fingerprint)) return false;
        }
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        if (!Entries.IsDefault)
        {
            foreach (var entry in Entries)
            {
                hash.Add(entry.AttemptId); hash.Add(entry.Kind); hash.Add(entry.Phase);
                if (SpecialOrderStockFreezeRules.IsValidFingerprint(entry.Fingerprint))
                    foreach (var id in entry.Fingerprint.RequiredFlowerIds) hash.Add(id);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record SpecialOrderHandinAttemptTransition(bool Accepted, string Reason, SpecialOrderHandinAttemptLedger State);

/// <summary>
/// Pure local lifecycle for explicit non-video hand-in attempts. It never sends, observes receipts, reserves real
/// inventory or infers an outcome. Any Pending/InFlight/Unknown entry blocks new reservations globally, and the
/// same Kind + fingerprint can never be reserved again even after a terminal outcome.
/// </summary>
public static class SpecialOrderHandinAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(SpecialOrderHandinAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0; var unresolved = 0;
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || !Enum.IsDefined(entry.Kind)
                || !SpecialOrderStockFreezeRules.IsValidFingerprint(entry.Fingerprint)
                || entry.Phase is < SpecialOrderHandinAttemptPhase.Pending or > SpecialOrderHandinAttemptPhase.Unknown) return false;
            if (entry.Phase is SpecialOrderHandinAttemptPhase.Pending or SpecialOrderHandinAttemptPhase.InFlight or SpecialOrderHandinAttemptPhase.Unknown) unresolved++;
            for (var j = 0; j < i; j++)
            {
                var other = state.Entries[j];
                if (other.Kind == entry.Kind && SpecialOrderStockFreezeRules.Matches(other.Fingerprint, entry.Fingerprint)) return false;
            }
            previousId = entry.AttemptId;
        }
        return unresolved <= 1;
    }

    public static SpecialOrderHandinAttemptTransition Reserve(SpecialOrderHandinAttemptLedger? state, long attemptId, SpecialOrderKind kind, SpecialOrderFingerprint? fingerprint)
    {
        if (!IsValid(state)) return Rejected(state, "special-handin-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "special-handin-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "special-handin-attempt-id-invalid");
        if (!Enum.IsDefined(kind)) return Rejected(state, "special-handin-attempt-kind-invalid");
        if (!SpecialOrderStockFreezeRules.IsValidFingerprint(fingerprint)) return Rejected(state, "special-handin-attempt-fingerprint-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "special-handin-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "special-handin-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.Kind == kind && SpecialOrderStockFreezeRules.Matches(e.Fingerprint, fingerprint))) return Rejected(state, "special-handin-attempt-order-already-recorded");
        if (state.Entries.Any(e => e.Phase is SpecialOrderHandinAttemptPhase.Pending or SpecialOrderHandinAttemptPhase.InFlight or SpecialOrderHandinAttemptPhase.Unknown))
            return Rejected(state, "special-handin-attempt-unresolved-blocks");
        var next = state with { Entries = state.Entries.Add(new(attemptId, kind, fingerprint!, SpecialOrderHandinAttemptPhase.Pending)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "special-handin-attempt-state-invalid");
        return new(true, "special-handin-attempt-reserved-in-memory", next);
    }

    public static SpecialOrderHandinAttemptTransition MarkInFlight(SpecialOrderHandinAttemptLedger? state, long attemptId) =>
        Move(state, attemptId, SpecialOrderHandinAttemptPhase.Pending, SpecialOrderHandinAttemptPhase.InFlight, "special-handin-attempt-not-pending", "special-handin-attempt-inflight");

    public static SpecialOrderHandinAttemptTransition SettleInFlight(SpecialOrderHandinAttemptLedger? state, long attemptId, SpecialOrderHandinOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "special-handin-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "special-handin-attempt-id-invalid");
        var phase = outcome switch
        {
            SpecialOrderHandinOutcome.Confirmed => SpecialOrderHandinAttemptPhase.Confirmed,
            SpecialOrderHandinOutcome.BusinessRejected => SpecialOrderHandinAttemptPhase.BusinessRejected,
            SpecialOrderHandinOutcome.Unknown => SpecialOrderHandinAttemptPhase.Unknown,
            _ => (SpecialOrderHandinAttemptPhase)(-1),
        };
        if (!Enum.IsDefined(phase)) return Rejected(state, "special-handin-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "special-handin-attempt-not-found");
        if (state!.Entries[i].Phase != SpecialOrderHandinAttemptPhase.InFlight) return Rejected(state, "special-handin-attempt-not-inflight");
        return new(true, "special-handin-attempt-" + OutcomeSuffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    /// <summary>Explicitly settles an Unknown attempt after independent evidence. It never reinterprets as retryable.</summary>
    public static SpecialOrderHandinAttemptTransition ResolveUnknown(SpecialOrderHandinAttemptLedger? state, long attemptId, SpecialOrderHandinOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "special-handin-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "special-handin-attempt-id-invalid");
        var phase = outcome switch
        {
            SpecialOrderHandinOutcome.Confirmed => SpecialOrderHandinAttemptPhase.Confirmed,
            SpecialOrderHandinOutcome.BusinessRejected => SpecialOrderHandinAttemptPhase.BusinessRejected,
            _ => (SpecialOrderHandinAttemptPhase)(-1),
        };
        if (!Enum.IsDefined(phase)) return Rejected(state, "special-handin-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "special-handin-attempt-not-found");
        if (state!.Entries[i].Phase != SpecialOrderHandinAttemptPhase.Unknown) return Rejected(state, "special-handin-attempt-not-unknown");
        return new(true, "special-handin-attempt-unknown-resolved-" + OutcomeSuffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    private static SpecialOrderHandinAttemptTransition Move(SpecialOrderHandinAttemptLedger? state, long attemptId, SpecialOrderHandinAttemptPhase from, SpecialOrderHandinAttemptPhase to, string wrongPhaseReason, string acceptedReason)
    {
        if (!IsValid(state)) return Rejected(state, "special-handin-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "special-handin-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "special-handin-attempt-not-found");
        if (state!.Entries[i].Phase != from) return Rejected(state, wrongPhaseReason);
        return new(true, acceptedReason, state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = to }) });
    }

    private static string OutcomeSuffix(SpecialOrderHandinAttemptPhase phase) => phase switch
    {
        SpecialOrderHandinAttemptPhase.Confirmed => "confirmed",
        SpecialOrderHandinAttemptPhase.BusinessRejected => "business-rejected",
        SpecialOrderHandinAttemptPhase.Unknown => "unknown",
        _ => "invalid",
    };

    private static int Find(SpecialOrderHandinAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static SpecialOrderHandinAttemptTransition Rejected(SpecialOrderHandinAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : SpecialOrderHandinAttemptLedger.Empty);
}
