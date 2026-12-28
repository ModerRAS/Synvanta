namespace MyGardenWorld.Rules.Session;

public sealed record SessionGateDecision(bool Allowed, string Reason);

/// <summary>
/// Pure startup gates for the account session (S-01/S-02/S-08). The server index must come from
/// the gateway login response (acc.lastGsIdx); there is no global default. Business writes are
/// allowed only after gateway login, gs.index.login and a full sync. Unknown in-flight requests
/// block dependent writes. Pure only: no connection, no request.
/// </summary>
public static class SessionServerIndexRules
{
    public const string ReasonOk = "session-server-index-ok";
    public const string ReasonMissing = "session-server-index-missing";
    public const string ReasonNonPositive = "session-server-index-non-positive";
    public const string ReasonListUnknown = "session-server-index-list-unknown";
    public const string ReasonNotListed = "session-server-index-not-listed";

    public static SessionGateDecision Evaluate(int? lastGsIdx, IReadOnlyCollection<int>? knownServerIndices)
    {
        if (lastGsIdx is null) return new(false, ReasonMissing);
        if (lastGsIdx.Value <= 0) return new(false, ReasonNonPositive);
        if (knownServerIndices is null || knownServerIndices.Count == 0) return new(false, ReasonListUnknown);
        if (!knownServerIndices.Contains(lastGsIdx.Value)) return new(false, ReasonNotListed);
        return new(true, ReasonOk);
    }
}

public enum SessionStartupPhase
{
    NotStarted = 0,
    GatewayLoggedIn = 1,
    GameLoggedIn = 2,
    FullSyncDone = 3,
}

public static class SessionStartupRules
{
    public const string ReasonOk = "session-startup-ok";
    public const string ReasonLoginIncomplete = "session-startup-login-incomplete";
    public const string ReasonFullSyncMissing = "session-startup-full-sync-missing";

    public static SessionGateDecision CanSendBusinessRequest(SessionStartupPhase phase)
    {
        return phase switch
        {
            SessionStartupPhase.FullSyncDone => new(true, ReasonOk),
            SessionStartupPhase.NotStarted or SessionStartupPhase.GatewayLoggedIn => new(false, ReasonLoginIncomplete),
            _ => new(false, ReasonFullSyncMissing),
        };
    }

    /// <summary>A snapshot is usable only while bound to the same account, server and connection generation.</summary>
    public static SessionGateDecision IsSnapshotUsable(
        string? snapshotProfileId, int snapshotServerIndex, long snapshotGeneration,
        string? currentProfileId, int currentServerIndex, long currentGeneration)
    {
        if (snapshotProfileId is null || currentProfileId is null || snapshotProfileId != currentProfileId)
            return new(false, "session-snapshot-profile-mismatch");
        if (snapshotServerIndex != currentServerIndex) return new(false, "session-snapshot-server-mismatch");
        if (snapshotGeneration != currentGeneration) return new(false, "session-snapshot-generation-stale");
        return new(true, ReasonOk);
    }
}

public enum SessionSendOutcome
{
    NotSent = 0,
    Unknown = 1,
    ConfirmedPersisted = 2,
}

/// <summary>
/// Send-outcome classification (S-03/S-08, section 6.1). Only a request that was never written
/// may be retried at connection establishment; once written, a missing or unpersisted response
/// is unknown and must never be auto-retried or treated as failure.
/// </summary>
public static class SessionSendOutcomeRules
{
    public static SessionSendOutcome Classify(bool sent, bool responseReceived, bool persisted)
    {
        if (!sent) return SessionSendOutcome.NotSent;
        if (responseReceived && persisted) return SessionSendOutcome.ConfirmedPersisted;
        return SessionSendOutcome.Unknown;
    }

    public static bool CanRetryEstablish(SessionSendOutcome outcome) => outcome == SessionSendOutcome.NotSent;

    public static SessionGateDecision CanSendDependentWrite(bool hasUnknownInflight, bool dependsOnUnknownPrerequisite)
    {
        if (hasUnknownInflight && dependsOnUnknownPrerequisite)
            return new(false, "session-inflight-unknown-blocks-dependent-write");
        return new(true, "session-inflight-ok");
    }
}

public sealed record LazySyncEntry(string Path, bool IsKnownSchemaField, bool HasNonNullValue);

public sealed record LazySyncMergeAudit(
    bool ApplyBatch,
    IReadOnlyList<string> AppliedPaths,
    IReadOnlyList<string> SkippedPaths,
    IReadOnlyList<string> Warnings,
    string Reason);

/// <summary>
/// Pure lazySync merge audit (S-04). Merge is per-path and missing paths never overwrite.
/// Unknown schema fields and null values (deletion semantics unverified) are skipped with a
/// warning, never applied. A stale epoch or an account/server mismatch discards the whole
/// batch. Read/verify only: no write, no request.
/// </summary>
public static class LazySyncMergeRules
{
    public const string ReasonOk = "lazy-sync-merge-ok";
    public const string ReasonStaleEpoch = "lazy-sync-merge-stale-epoch";
    public const string ReasonIdentityMismatch = "lazy-sync-merge-identity-mismatch";
    public const string ReasonInvalidBatch = "lazy-sync-merge-invalid-batch";

    public static LazySyncMergeAudit Audit(long currentEpoch, long incomingEpoch, bool serverMatches, bool accountMatches, IReadOnlyList<LazySyncEntry>? entries)
    {
        if (!serverMatches || !accountMatches)
            return new(false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), ReasonIdentityMismatch);
        if (incomingEpoch < currentEpoch)
            return new(false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), ReasonStaleEpoch);
        if (entries is null) return new(false, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), ReasonInvalidBatch);
        var applied = new List<string>();
        var skipped = new List<string>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path) || !seen.Add(entry.Path))
            { warnings.Add("lazy-sync-duplicate-or-invalid-path"); continue; }
            if (!entry.IsKnownSchemaField)
            { skipped.Add(entry.Path); warnings.Add("lazy-sync-unknown-field:" + entry.Path); continue; }
            if (!entry.HasNonNullValue)
            { skipped.Add(entry.Path); warnings.Add("lazy-sync-null-value-ambiguous:" + entry.Path); continue; }
            applied.Add(entry.Path);
        }
        return new(true, applied, skipped, warnings, ReasonOk);
    }
}