using System.Collections.Immutable;

namespace MyGardenWorld.Rules.PalaceOrders;

public enum MainTaskAttemptPhase { Pending = 0, InFlight = 1, Confirmed = 2, BusinessRejected = 3, Unknown = 4 }

public sealed record MainTaskAttemptEntry(long TaskId, MainTaskAttemptPhase Phase);

public sealed record MainTaskRewardAttemptLedgerState(ImmutableArray<MainTaskAttemptEntry> Entries)
{
    public static readonly MainTaskRewardAttemptLedgerState Empty = new(ImmutableArray<MainTaskAttemptEntry>.Empty);

    public bool Equals(MainTaskRewardAttemptLedgerState? other) => other is not null
        && (Entries.IsDefault ? other.Entries.IsDefault : !other.Entries.IsDefault && Entries.SequenceEqual(other.Entries));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        if (!Entries.IsDefault) foreach (var entry in Entries) hash.Add(entry);
        return hash.ToHashCode();
    }
}

public sealed record MainTaskAttemptTransition(bool Accepted, string Reason, MainTaskRewardAttemptLedgerState State);

/// <summary>
/// Pure per-account round ledger with one entry per task ID. All settled, rejected or unknown task IDs stay
/// reserved until an explicit roll. No real round, clock, persistence or receipt evidence is represented here.
/// </summary>
public static class MainTaskRewardAttemptRules
{
    public static bool IsValid(MainTaskRewardAttemptLedgerState? state)
    {
        if (state is null || state.Entries.IsDefault || state.Entries.Length > MainTaskRewardRoundRules.DefaultMaxClaimsPerRound) return false;
        long previous = 0; int active = 0;
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.TaskId <= previous || entry.Phase is < MainTaskAttemptPhase.Pending or > MainTaskAttemptPhase.Unknown) return false;
            previous = entry.TaskId; if (entry.Phase is not (MainTaskAttemptPhase.Confirmed or MainTaskAttemptPhase.BusinessRejected)) active++;
        }
        return active <= 1;
    }

    public static MainTaskAttemptTransition Reserve(MainTaskRewardAttemptLedgerState? state, long taskId)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-attempt-state-invalid");
        if (taskId <= 0) return Rejected(state, "main-task-attempt-task-invalid");
        if (state!.Entries.Any(e => e.TaskId == taskId)) return Rejected(state, "main-task-attempt-task-already-recorded-this-round");
        if (state.Entries.Any(e => e.Phase is MainTaskAttemptPhase.Pending or MainTaskAttemptPhase.InFlight or MainTaskAttemptPhase.Unknown))
            return Rejected(state, "main-task-attempt-pending-or-unknown-blocks");
        if (state.Entries.Length >= MainTaskRewardRoundRules.DefaultMaxClaimsPerRound) return Rejected(state, "main-task-attempt-round-limit");
        var next = state with { Entries = state.Entries.Add(new(taskId, MainTaskAttemptPhase.Pending)).Sort((x, y) => x.TaskId.CompareTo(y.TaskId)) };
        return new(true, "main-task-attempt-reserved-in-memory", next);
    }

    public static MainTaskAttemptTransition MarkInFlight(MainTaskRewardAttemptLedgerState? state)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-attempt-state-invalid");
        var i = Find(state!, MainTaskAttemptPhase.Pending); if (i < 0) return Rejected(state, "main-task-attempt-not-pending");
        return new(true, "main-task-attempt-inflight", state! with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MainTaskAttemptPhase.InFlight }) });
    }

    public static MainTaskAttemptTransition Settle(MainTaskRewardAttemptLedgerState? state, MainTaskRewardRoundOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-attempt-state-invalid");
        var i = Find(state!, MainTaskAttemptPhase.InFlight); if (i < 0) return Rejected(state, "main-task-attempt-not-inflight");
        var phase = outcome switch
        {
            MainTaskRewardRoundOutcome.Confirmed => MainTaskAttemptPhase.Confirmed,
            MainTaskRewardRoundOutcome.BusinessRejected => MainTaskAttemptPhase.BusinessRejected,
            MainTaskRewardRoundOutcome.Unknown => MainTaskAttemptPhase.Unknown,
            _ => (MainTaskAttemptPhase)(-1),
        };
        if (!Enum.IsDefined(phase)) return Rejected(state, "main-task-attempt-outcome-invalid");
        return new(true, $"main-task-attempt-{phase.ToString().ToLowerInvariant()}", state! with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    public static MainTaskAttemptTransition RollToNextRound(MainTaskRewardAttemptLedgerState? state)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-attempt-state-invalid");
        if (state!.Entries.Any(e => e.Phase is MainTaskAttemptPhase.Pending or MainTaskAttemptPhase.InFlight or MainTaskAttemptPhase.Unknown))
            return Rejected(state, "main-task-attempt-unresolved-prevents-roll");
        return new(true, "main-task-attempt-round-rolled", MainTaskRewardAttemptLedgerState.Empty);
    }

    private static int Find(MainTaskRewardAttemptLedgerState state, MainTaskAttemptPhase phase)
    {
        for (int i = 0; i < state.Entries.Length; i++) if (state.Entries[i].Phase == phase) return i;
        return -1;
    }

    private static MainTaskAttemptTransition Rejected(MainTaskRewardAttemptLedgerState? state, string reason) => new(false, reason, IsValid(state) ? state! : MainTaskRewardAttemptLedgerState.Empty);
}
