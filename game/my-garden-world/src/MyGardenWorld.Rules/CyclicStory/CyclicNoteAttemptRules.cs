using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>Caller-supplied batch/instance, authoritative period label and positive task ID. No server validation here.</summary>
public sealed record CyclicNoteAttemptKey(long BatchId, string PeriodKey, long TaskId);

public enum CyclicNoteAttemptPhase { Pending = 1, InFlight = 2, Confirmed = 3, BusinessRejected = 4, Unknown = 5, Abandoned = 6 }

public enum CyclicNoteAttemptOutcome { Confirmed = 1, BusinessRejected = 2, Unknown = 3 }

public sealed record CyclicNoteAttemptEntry(long AttemptId, CyclicNoteAttemptKey Key, CyclicNoteAttemptPhase Phase);

/// <summary>Immutable ordered note-attempt ledger with value equality/hash independent of array/key references.</summary>
public sealed record CyclicNoteAttemptLedger(ImmutableArray<CyclicNoteAttemptEntry> Entries)
{
    public static readonly CyclicNoteAttemptLedger Empty = new(ImmutableArray<CyclicNoteAttemptEntry>.Empty);

    public bool Equals(CyclicNoteAttemptLedger? other)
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

public sealed record CyclicNoteAttemptTransition(bool Accepted, string Reason, CyclicNoteAttemptLedger State);

/// <summary>
/// Pure local lifecycle for a future cyclic-note pure reward claim. At most one Pending/InFlight/Unknown attempt
/// globally, positive uniquely ordered attempt IDs, and at most one ever-recorded target key. No enter or natural
/// completion, recvMap observation, reward receipt, persistence, period reset or RPC is implemented here.
/// </summary>
public static class CyclicNoteAttemptRules
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public const int MaxKeptAttempts = 500;

    /// <summary>Per-period archive shard capacity. A shard holds terminal entries of one
    /// period key only; the live ledger keeps using <see cref="MaxKeptAttempts"/>.</summary>
    public const int MaxArchivedAttemptsPerPeriod = 500;

    public static bool IsValid(CyclicNoteAttemptLedger? state)
        => IsValid(state, MaxKeptAttempts);

    /// <summary>Validates a ledger against an explicit entry cap: the live ledger uses
    /// <see cref="MaxKeptAttempts"/>, per-period archive shards use
    /// <see cref="MaxArchivedAttemptsPerPeriod"/>.</summary>
    public static bool IsValid(CyclicNoteAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0; var unresolved = 0; var keys = new HashSet<CyclicNoteAttemptKey>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.Key is null || !IsValidKey(entry.Key)
                || entry.Phase is < CyclicNoteAttemptPhase.Pending or > CyclicNoteAttemptPhase.Abandoned) return false;
            if (!keys.Add(entry.Key)) return false;
            if (entry.Phase is CyclicNoteAttemptPhase.Pending or CyclicNoteAttemptPhase.InFlight or CyclicNoteAttemptPhase.Unknown) unresolved++;
            previousId = entry.AttemptId;
        }
        return unresolved <= 1;
    }

    private static bool IsValidKey(CyclicNoteAttemptKey? key) =>
        key is not null && key.BatchId > 0 && key.TaskId > 0 && !string.IsNullOrWhiteSpace(key.PeriodKey);

    public static CyclicNoteAttemptTransition Reserve(CyclicNoteAttemptLedger? state, long attemptId, CyclicNoteAttemptKey? key)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "cyclic-note-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "cyclic-note-attempt-id-invalid");
        if (!IsValidKey(key)) return Rejected(state, "cyclic-note-attempt-key-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "cyclic-note-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "cyclic-note-attempt-id-not-increasing");
        if (state.Entries.Any(e => Equals(e.Key, key))) return Rejected(state, "cyclic-note-attempt-target-already-recorded");
        if (state.Entries.Any(e => e.Phase is CyclicNoteAttemptPhase.Pending or CyclicNoteAttemptPhase.InFlight or CyclicNoteAttemptPhase.Unknown))
            return Rejected(state, "cyclic-note-attempt-unresolved-blocks");
        var next = state with { Entries = state.Entries.Add(new(attemptId, key!, CyclicNoteAttemptPhase.Pending)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        return new(true, "cyclic-note-attempt-reserved-in-memory", next);
    }

    public static CyclicNoteAttemptTransition MarkInFlight(CyclicNoteAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-note-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-note-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicNoteAttemptPhase.Pending) return Rejected(state, "cyclic-note-attempt-not-pending");
        return new(true, "cyclic-note-attempt-inflight", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = CyclicNoteAttemptPhase.InFlight }) });
    }

    /// <summary>
    /// Explicitly terminates only a still-Pending local intent that the caller confirms was never dispatched.
    /// Abandoned remains target-sticky and terminal forever; it is never counted as an outcome, confirmed or retriable.
    /// The caller attestation is required; this pure rule cannot prove that no external send occurred.
    /// </summary>
    public static CyclicNoteAttemptTransition AbandonPending(CyclicNoteAttemptLedger? state, long attemptId, bool neverDispatchedConfirmed)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-note-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-note-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicNoteAttemptPhase.Pending) return Rejected(state, "cyclic-note-attempt-not-pending");
        if (!neverDispatchedConfirmed) return Rejected(state, "cyclic-note-attempt-abandon-dispatch-unconfirmed");
        return new(true, "cyclic-note-attempt-abandoned", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = CyclicNoteAttemptPhase.Abandoned }) });
    }

    public static CyclicNoteAttemptTransition SettleInFlight(CyclicNoteAttemptLedger? state, long attemptId, CyclicNoteAttemptOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-note-attempt-id-invalid");
        var phase = PhaseFor(outcome); if (!Enum.IsDefined(phase)) return Rejected(state, "cyclic-note-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-note-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicNoteAttemptPhase.InFlight) return Rejected(state, "cyclic-note-attempt-not-inflight");
        return new(true, "cyclic-note-attempt-" + Suffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    /// <summary>Only explicit evidence may resolve Unknown; the target key is never reopened or removed.</summary>
    public static CyclicNoteAttemptTransition ResolveUnknown(CyclicNoteAttemptLedger? state, long attemptId, CyclicNoteAttemptOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "cyclic-note-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "cyclic-note-attempt-id-invalid");
        var phase = PhaseFor(outcome); if (!Enum.IsDefined(phase) || phase == CyclicNoteAttemptPhase.Unknown) return Rejected(state, "cyclic-note-attempt-outcome-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "cyclic-note-attempt-not-found");
        if (state!.Entries[i].Phase != CyclicNoteAttemptPhase.Unknown) return Rejected(state, "cyclic-note-attempt-not-unknown");
        return new(true, "cyclic-note-attempt-unknown-resolved-" + Suffix(phase), state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = phase }) });
    }

    /// <summary>
    /// The single legal-confirmation entry point shared by the verifier and receipt adoption.
    /// Both ledgers must be valid and the target key must exist in <paramref name="current"/>.
    /// A receipt equal to <paramref name="current"/> with a Confirmed target reports
    /// <paramref name="alreadyAdopted"/>; otherwise the receipt must be exactly the unique
    /// InFlight-&gt;Confirmed (<see cref="SettleInFlight"/>) or Unknown-&gt;Confirmed
    /// (<see cref="ResolveUnknown"/>) transition from <paramref name="current"/>.
    /// </summary>
    public static bool TryApplyReceiptConfirmation(CyclicNoteAttemptLedger? current, CyclicNoteAttemptLedger? receiptLedger, CyclicNoteAttemptKey? key,
        out CyclicNoteAttemptTransition transition, out bool alreadyAdopted)
    {
        alreadyAdopted = false;
        if (!IsValid(current) || !IsValid(receiptLedger) || !IsValidKey(key))
        {
            transition = Rejected(current, "cyclic-note-attempt-receipt-state-invalid");
            return false;
        }
        var target = current!.Entries.FirstOrDefault(entry => entry is not null && entry.Key.Equals(key));
        if (target is null)
        {
            transition = Rejected(current, "cyclic-note-attempt-not-found");
            return false;
        }
        if (receiptLedger!.Equals(current))
        {
            if (target.Phase != CyclicNoteAttemptPhase.Confirmed)
            {
                transition = Rejected(current, "cyclic-note-attempt-receipt-unchanged-unconfirmed");
                return false;
            }
            alreadyAdopted = true;
            transition = new(true, "cyclic-note-attempt-already-confirmed", current);
            return true;
        }
        transition = target.Phase switch
        {
            CyclicNoteAttemptPhase.InFlight => SettleInFlight(current, target.AttemptId, CyclicNoteAttemptOutcome.Confirmed),
            CyclicNoteAttemptPhase.Unknown => ResolveUnknown(current, target.AttemptId, CyclicNoteAttemptOutcome.Confirmed),
            _ => Rejected(current, "cyclic-note-attempt-not-confirmable"),
        };
        if (!transition.Accepted || !receiptLedger.Equals(transition.State))
        {
            transition = Rejected(current, "cyclic-note-attempt-receipt-ledger-mismatch");
            return false;
        }
        return true;
    }

    /// <summary>A period key is usable as an archive shard key only when it is a
    /// non-empty opaque string of 1..64 UTF-8 bytes. No date or period inference is made.</summary>
    public static bool IsValidPeriodKey(string? periodKey)
    {
        if (string.IsNullOrEmpty(periodKey)) return false;
        for (var i = 0; i < periodKey.Length; i++)
        {
            if (char.IsHighSurrogate(periodKey[i]))
            {
                if (i + 1 >= periodKey.Length || !char.IsLowSurrogate(periodKey[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(periodKey[i])) return false;
        }
        return StrictUtf8.GetByteCount(periodKey) is >= 1 and <= 64;
    }

    /// <summary>Validates a caller-declared set of closed period keys. The set must be
    /// non-null and every entry must be a valid period key; duplicates are tolerated.</summary>
    public static bool TryValidateClosedPeriodKeys(IReadOnlyCollection<string>? closedPeriodKeys, out HashSet<string> closed)
    {
        closed = new HashSet<string>(StringComparer.Ordinal);
        if (closedPeriodKeys is null) return false;
        foreach (var key in closedPeriodKeys)
        {
            if (!IsValidPeriodKey(key)) return false;
            closed.Add(key);
        }
        return true;
    }

    /// <summary>Splits a live ledger into entries kept live and entries archivable under an
    /// explicit caller-declared set of closed period keys. Only Confirmed, BusinessRejected
    /// or Abandoned entries whose PeriodKey is declared closed are archivable; Pending,
    /// InFlight and Unknown entries, and entries in undeclared periods, always stay live.
    /// Abandoned stays terminal-forever and is never counted as confirmed or retriable.</summary>
    public static bool TryPartition(CyclicNoteAttemptLedger? state, IReadOnlyCollection<string>? closedPeriodKeys,
        out CyclicNoteAttemptLedger? kept, out CyclicNoteAttemptLedger? archivable)
    {
        kept = null; archivable = null;
        if (!IsValid(state) || !TryValidateClosedPeriodKeys(closedPeriodKeys, out var closed)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<CyclicNoteAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<CyclicNoteAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if ((entry.Phase == CyclicNoteAttemptPhase.Confirmed
                    || entry.Phase == CyclicNoteAttemptPhase.BusinessRejected
                    || entry.Phase == CyclicNoteAttemptPhase.Abandoned) && closed.Contains(entry.Key.PeriodKey))
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new CyclicNoteAttemptLedger(keptEntries.ToImmutable());
        archivable = new CyclicNoteAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(CyclicNoteAttemptLedger? archive, IReadOnlyList<CyclicNoteAttemptEntry>? incoming, out CyclicNoteAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerPeriod, out merged);

    /// <summary>Merges incoming entries into one per-period archive shard. The shard and the
    /// result hold Confirmed, BusinessRejected or Abandoned entries of a single PeriodKey
    /// only, with AttemptIds globally unique and strictly increasing after sorting and
    /// (BatchId, PeriodKey, TaskId) keys unique. A completely identical entry is an
    /// idempotent retry and is skipped; any conflict, duplicate key, non-terminal entry,
    /// mixed PeriodKey or overflow of <paramref name="maxEntries"/> is rejected.</summary>
    public static bool TryMergeArchive(CyclicNoteAttemptLedger? archive, IReadOnlyList<CyclicNoteAttemptEntry>? incoming, int maxEntries, out CyclicNoteAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        string? shardPeriodKey = null;
        var byAttemptId = new Dictionary<long, CyclicNoteAttemptEntry>();
        var keys = new HashSet<CyclicNoteAttemptKey>();
        foreach (var entry in archive!.Entries)
        {
            if (!IsTerminal(entry)) return false;
            shardPeriodKey ??= entry.Key.PeriodKey;
            if (shardPeriodKey != entry.Key.PeriodKey) return false;
            if (!byAttemptId.TryAdd(entry.AttemptId, entry) || !keys.Add(entry.Key)) return false;
        }
        foreach (var entry in incoming)
        {
            if (!IsTerminal(entry)) return false;
            shardPeriodKey ??= entry.Key.PeriodKey;
            if (shardPeriodKey != entry.Key.PeriodKey) return false;
            if (byAttemptId.TryGetValue(entry.AttemptId, out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!keys.Add(entry.Key)) return false;
            byAttemptId.Add(entry.AttemptId, entry);
        }
        if (byAttemptId.Count > maxEntries) return false;
        var entries = byAttemptId.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        var candidate = new CyclicNoteAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static bool IsTerminal(CyclicNoteAttemptEntry? entry)
    {
        if (entry is null || entry.AttemptId <= 0 || entry.Key is null || !IsValidKey(entry.Key)) return false;
        return entry.Phase is CyclicNoteAttemptPhase.Confirmed
            or CyclicNoteAttemptPhase.BusinessRejected
            or CyclicNoteAttemptPhase.Abandoned;
    }

    private static CyclicNoteAttemptPhase PhaseFor(CyclicNoteAttemptOutcome outcome) => outcome switch
    {
        CyclicNoteAttemptOutcome.Confirmed => CyclicNoteAttemptPhase.Confirmed,
        CyclicNoteAttemptOutcome.BusinessRejected => CyclicNoteAttemptPhase.BusinessRejected,
        CyclicNoteAttemptOutcome.Unknown => CyclicNoteAttemptPhase.Unknown,
        _ => (CyclicNoteAttemptPhase)(-1),
    };

    private static string Suffix(CyclicNoteAttemptPhase phase) => phase switch
    {
        CyclicNoteAttemptPhase.Confirmed => "confirmed",
        CyclicNoteAttemptPhase.BusinessRejected => "business-rejected",
        CyclicNoteAttemptPhase.Unknown => "unknown",
        _ => "invalid",
    };

    private static int Find(CyclicNoteAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static CyclicNoteAttemptTransition Rejected(CyclicNoteAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : CyclicNoteAttemptLedger.Empty);
}
