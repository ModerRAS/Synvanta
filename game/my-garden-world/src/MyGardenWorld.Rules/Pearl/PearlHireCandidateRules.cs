namespace MyGardenWorld.Rules.Pearl;

/// <summary>
/// Server-reported hire state for one recommended candidate. <see cref="HireEndUnixSeconds"/> is
/// the end of the candidate's previous hire, when known.
/// </summary>
public sealed record PearlHireCandidateState(long Uid, bool IsHired, long? HireEndUnixSeconds);

/// <summary>
/// Pure hire-candidate filter for the pearl hire line. It only selects the first recommended
/// candidate that is neither hired nor resting; it never fetches a recommendation list,
/// fabricates a UID, or dispatches a hire.
/// </summary>
public sealed record PearlHireCandidateDecision(
    long? SelectedUid,
    string Reason,
    IReadOnlyList<long> AvailableUids,
    IReadOnlyList<long> ExcludedUids);

public static class PearlHireCandidateRules
{
    public const string ReasonInvalidInput = "pearl-hire-candidate-invalid-input";
    public const string ReasonTimeUntrusted = "pearl-hire-time-untrusted";
    public const string ReasonNoRecommendations = "pearl-hire-no-recommendations";
    public const string ReasonNoAvailableCandidate = "pearl-hire-no-available-candidate";
    public const string ReasonSelected = "pearl-hire-candidate-selected";

    public static PearlHireCandidateDecision Evaluate(
        IReadOnlyList<long>? recommendedUids,
        IReadOnlyList<PearlHireCandidateState>? hireStates,
        int restSeconds,
        long? nowUnixSeconds)
    {
        if (restSeconds < 0 || nowUnixSeconds is < 0)
        {
            return new(null, ReasonInvalidInput, [], []);
        }

        if (nowUnixSeconds is null)
        {
            return new(null, ReasonTimeUntrusted, [], []);
        }

        if (recommendedUids is null || recommendedUids.Count == 0)
        {
            return new(null, ReasonNoRecommendations, [], []);
        }

        var statesByUid = new Dictionary<long, PearlHireCandidateState>();
        if (hireStates is not null)
        {
            foreach (var state in hireStates)
            {
                if (state is null || state.Uid <= 0)
                {
                    return new(null, ReasonInvalidInput, [], []);
                }

                if (statesByUid.TryGetValue(state.Uid, out var existing))
                {
                    // Conflicting reports for the same UID must not depend on which
                    // one arrives first; identical duplicates are harmless.
                    if (!existing.Equals(state))
                    {
                        return new(null, ReasonInvalidInput, [], []);
                    }

                    continue;
                }

                statesByUid.Add(state.Uid, state);
            }
        }

        var seen = new HashSet<long>();
        var available = new List<long>();
        var excluded = new List<long>();
        foreach (var uid in recommendedUids)
        {
            if (uid <= 0)
            {
                return new(null, ReasonInvalidInput, [], []);
            }

            if (!seen.Add(uid))
            {
                continue;
            }

            if (!statesByUid.TryGetValue(uid, out var state) || state.IsHired
                || (state.HireEndUnixSeconds is { } hireEnd && hireEnd > nowUnixSeconds.Value - restSeconds))
            {
                excluded.Add(uid);
                continue;
            }

            available.Add(uid);
        }

        return available.Count == 0
            ? new(null, ReasonNoAvailableCandidate, available, excluded)
            : new(available[0], ReasonSelected, available, excluded);
    }
}
