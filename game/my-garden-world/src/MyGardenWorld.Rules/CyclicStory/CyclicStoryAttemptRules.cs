using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Caller-supplied authoritative story period label. BatchId is the batch/instance identifier; PeriodKey is opaque and never inferred.</summary>
public sealed record CyclicStoryAttemptKey(long BatchId, string PeriodKey, long OrderIdx);

public enum CyclicStoryAttemptPhase { Pending = 1, InFlight = 2, Confirmed = 3, BusinessRejected = 4, Unknown = 5 }

public enum CyclicStoryAttemptOutcome { Confirmed = 1, BusinessRejected = 2, Unknown = 3 }

public sealed record CyclicStoryAttemptEntry(long AttemptId, CyclicStoryAttemptKey Key, CyclicStoryAttemptPhase Phase);

/// <summary>Content equality for the immutable ordered attempt ledger; arrays and keys are never compared by reference.</summary>
public sealed record CyclicStoryAttemptLedger(ImmutableArray<CyclicStoryAttemptEntry> Entries)
{
    public static readonly CyclicStoryAttemptLedger Empty = new(ImmutableArray<CyclicStoryAttemptEntry>.Empty);

    public bool Equals(CyclicStoryAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.Phase != b.Phase || !Equals(a.Key, b.Key)) return false;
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
                if (entry is null) continue;
                hash.Add(entry.AttemptId); hash.Add(entry.Phase); hash.Add(entry.Key);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record CyclicStoryAttemptTransition(bool Accepted, string Reason, CyclicStoryAttemptLedger State);

/// <summary>
/// Pure default-off local lifecycle for story order reward attempts. At most one Pending/InFlight/Unknown attempt
/// exists globally; every attempt ID is unique and a (batch, period, order) key is recorded at most once forever.
/// No enter/reward RPC, receipt observation, expiry, reset by local clock, persistence or roll is implemented here.
/// </summary>
public static class CyclicStoryAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(CyclicStoryAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0; var unresolved = 0; var keys = new HashSet<CyclicStoryAttemptKey>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.Key is null || !IsValidKey(entry.Key)
                || entry.Phase is < CyclicStoryAttemptPhase.Pending or > CyclicStoryAttemptPhase.Unknown) return false;
            if (!keys.Add(entry.Key)) return false;
            if (entry.Phase is CyclicStoryAttemptPhase.Pending or CyclicStoryAttemptPhase.InFlight or CyclicStoryAttemptPhase.Unknown) unresolved++;
            previousId = entry.AttemptId;
        }
        return unresolved <= 1;
    }

    private static bool IsValidKey(CyclicStoryAttemptKey? key) =>
        key is not null && key.BatchId > 0 && key.OrderIdx >= 0 && !string.IsNullOrWhiteSpace(key.PeriodKey);

    public static CyclicStoryAttemptTransition Reserve(CyclicStoryAttemptLedger? state, long attemptId, CyclicStoryAttemptKey? key)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-story-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "cyclic-story-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "cyclic-story-attempt-id-invalid");
        if (!IsValidKey(key)) return Rejected(state, "cyclic-story-attempt-key-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "cyclic-story-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "cyclic-story-attempt-id-not-increasing");
        if (state.Entries.Any(e => Equals(e.Key, key))) return Rejected(state, "cyclic-story-attempt-target-already-recorded");
        if (state.Entries.Any(e => e.Phase is CyclicStoryAttemptPhase.Pending or CyclicStoryAttemptPhase.InFlight or CyclicStoryAttemptPhase.Unknown))
            return Rejected(state, "cyclic-story-attempt-unresolved-blocks");
        var next = state with { Entries = state.Entries.Add(new(attemptId, key!, CyclicStoryAttemptPhase.Pending)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "cyclic-story-attempt-state-invalid");
        return new(true, "cyclic-story-attempt-reserved-in-memory", next);
    }

    public static CyclicStoryAttemptTransition MarkInFlight(CyclicStoryAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-story-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-story-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-story-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicStoryAttemptPhase.Pending) return Rejected(state, "cyclic-story-attempt-not-pending");
        return new(true, "cyclic-story-attempt-inflight", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = CyclicStoryAttemptPhase.InFlight }) });
    }

    public static CyclicStoryAttemptTransition SettleInFlight(CyclicStoryAttemptLedger? state, long attemptId, CyclicStoryAttemptOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-story-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-story-attempt-id-invalid");
        var phase = PhaseFor(outcome); if (!Enum.IsDefined(phase)) return Rejected(state, "cyclic-story-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-story-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicStoryAttemptPhase.InFlight) return Rejected(state, "cyclic-story-attempt-not-inflight");
        return new(true, "cyclic-story-attempt-" + Suffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    /// <summary>Only explicit evidence may resolve Unknown. It never reopens or clears the target key.</summary>
    public static CyclicStoryAttemptTransition ResolveUnknown(CyclicStoryAttemptLedger? state, long attemptId, CyclicStoryAttemptOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-story-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-story-attempt-id-invalid");
        var phase = PhaseFor(outcome); if (!Enum.IsDefined(phase) || phase == CyclicStoryAttemptPhase.Unknown) return Rejected(state, "cyclic-story-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-story-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicStoryAttemptPhase.Unknown) return Rejected(state, "cyclic-story-attempt-not-unknown");
        return new(true, "cyclic-story-attempt-unknown-resolved-" + Suffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    /// <summary>
    /// The single legal-confirmation entry point shared by the verifier and receipt adoption.
    /// Both ledgers must be valid and the target key must exist in <paramref name="current"/>.
    /// A receipt equal to <paramref name="current"/> with a Confirmed target reports
    /// <paramref name="alreadyAdopted"/>; otherwise the receipt must be exactly the unique
    /// InFlight-&gt;Confirmed (<see cref="SettleInFlight"/>) or Unknown-&gt;Confirmed
    /// (<see cref="ResolveUnknown"/>) transition from <paramref name="current"/>.
    /// </summary>
    public static bool TryApplyReceiptConfirmation(CyclicStoryAttemptLedger? current, CyclicStoryAttemptLedger? receiptLedger, CyclicStoryAttemptKey? key,
        out CyclicStoryAttemptTransition transition, out bool alreadyAdopted)
    {
        alreadyAdopted = false;
        if (!IsValid(current) || !IsValid(receiptLedger) || !IsValidKey(key))
        {
            transition = Rejected(current, "cyclic-story-attempt-receipt-state-invalid");
            return false;
        }
        var target = current!.Entries.FirstOrDefault(entry => entry is not null && entry.Key.Equals(key));
        if (target is null)
        {
            transition = Rejected(current, "cyclic-story-attempt-not-found");
            return false;
        }
        if (receiptLedger!.Equals(current))
        {
            if (target.Phase != CyclicStoryAttemptPhase.Confirmed)
            {
                transition = Rejected(current, "cyclic-story-attempt-receipt-unchanged-unconfirmed");
                return false;
            }
            alreadyAdopted = true;
            transition = new(true, "cyclic-story-attempt-already-confirmed", current);
            return true;
        }
        transition = target.Phase switch
        {
            CyclicStoryAttemptPhase.InFlight => SettleInFlight(current, target.AttemptId, CyclicStoryAttemptOutcome.Confirmed),
            CyclicStoryAttemptPhase.Unknown => ResolveUnknown(current, target.AttemptId, CyclicStoryAttemptOutcome.Confirmed),
            _ => Rejected(current, "cyclic-story-attempt-not-confirmable"),
        };
        if (!transition.Accepted || !receiptLedger.Equals(transition.State))
        {
            transition = Rejected(current, "cyclic-story-attempt-receipt-ledger-mismatch");
            return false;
        }
        return true;
    }

    private static CyclicStoryAttemptPhase PhaseFor(CyclicStoryAttemptOutcome outcome) => outcome switch
    {
        CyclicStoryAttemptOutcome.Confirmed => CyclicStoryAttemptPhase.Confirmed,
        CyclicStoryAttemptOutcome.BusinessRejected => CyclicStoryAttemptPhase.BusinessRejected,
        CyclicStoryAttemptOutcome.Unknown => CyclicStoryAttemptPhase.Unknown,
        _ => (CyclicStoryAttemptPhase)(-1),
    };

    private static string Suffix(CyclicStoryAttemptPhase phase) => phase switch
    {
        CyclicStoryAttemptPhase.Confirmed => "confirmed",
        CyclicStoryAttemptPhase.BusinessRejected => "business-rejected",
        CyclicStoryAttemptPhase.Unknown => "unknown",
        _ => "invalid",
    };

    private static int Find(CyclicStoryAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static CyclicStoryAttemptTransition Rejected(CyclicStoryAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : CyclicStoryAttemptLedger.Empty);
}
