using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Rules.Mail;

/// <summary>Defaults are disabled. MaxActionsPerCycle is capped at 8; invalid values fall back to 8.</summary>
public sealed record MailClaimPreflightPolicy(
    bool Enabled,
    int MaxActionsPerCycle = MailClaimPreflightPlanner.DefaultMaxActionsPerCycle,
    double ExpiringSoonHours = MailClaimPreflightPlanner.DefaultExpiringSoonHours)
{
    public int EffectiveMaxActionsPerCycle =>
        MaxActionsPerCycle > 0 ? Math.Min(MailClaimPreflightPlanner.DefaultMaxActionsPerCycle, MaxActionsPerCycle)
            : MailClaimPreflightPlanner.DefaultMaxActionsPerCycle;

    public double EffectiveExpiringSoonHours =>
        double.IsFinite(ExpiringSoonHours) && ExpiringSoonHours >= 0
            ? ExpiringSoonHours
            : MailClaimPreflightPlanner.DefaultExpiringSoonHours;
}

public sealed record MailClaimPlannedRequest(long MsId, long AllId);

/// <summary>One locally unexcluded mail. Preflight-claimable is not a durable dispatch permit.</summary>
public sealed record MailClaimPreflightEntry(
    MailActionIdentity Identity,
    string Decision,
    string Reason,
    long? ExpiresAtUnixMs,
    string ExpirySource,
    bool ExpiringSoon,
    long? SecondsLeft,
    double EstimatedExperience,
    string ExperienceSource,
    ExperienceGuardDecision Guard);

/// <summary>
/// Pure snapshot preflight: sorts unexpired/expired unknown local candidates by known expiry, applies the
/// stateless experience guard to each estimate, and clips proposed requests to the policy budget.
/// It has no attempt ledger, per-mail cooldown, receipt verification, or dispatch authorization.
/// </summary>
public sealed record MailClaimPreflightReport(
    bool PreflightOnly,
    bool WritesSupported,
    bool DurableIntentSupported,
    bool ClaimPermitSupported,
    bool ListKnown,
    string Phase,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<MailClaimPreflightEntry> Entries,
    IReadOnlyList<MailClaimPlannedRequest> ProposedRequests,
    int EffectiveMaxActionsPerCycle);

public static class MailClaimPreflightPlanner
{
    public const int DefaultMaxActionsPerCycle = 8;
    public const double DefaultExpiringSoonHours = 24;
    public const string PhaseBlocked = "preflight-blocked";
    public const string PhaseIdle = "preflight-idle";
    public const string PhaseReady = "preflight-ready";
    public const string DecisionClaimable = "preflight-claimable";
    public const string DecisionDefer = "defer";

    public static MailClaimPreflightReport Plan(
        JsonNode? syncValue,
        MailTemplateConfig? config,
        MailClaimPreflightPolicy? policy,
        ExperienceGuardPolicy? guardPolicy,
        decimal? currentExperience,
        decimal? requiredExperience,
        long nowUnixMs)
    {
        var effectivePolicy = policy ?? new MailClaimPreflightPolicy(false);
        if (!effectivePolicy.Enabled)
        {
            return Blocked(false, [ "mail-claim-disabled" ], effectivePolicy.EffectiveMaxActionsPerCycle);
        }

        if (config is not { Available: true })
        {
            return Blocked(false, [ "mail-template-config-unavailable" ], effectivePolicy.EffectiveMaxActionsPerCycle);
        }

        if (nowUnixMs <= 0)
        {
            return Blocked(false, [ "mail-clock-invalid" ], effectivePolicy.EffectiveMaxActionsPerCycle);
        }

        var inventory = MailInventoryScanner.Scan(syncValue, config);
        if (!inventory.ListKnown || inventory.Phase != "scan-observed")
        {
            return Blocked(false, inventory.Reasons.Count == 0 ? [ "mail-inventory-blocked" ] : inventory.Reasons,
                effectivePolicy.EffectiveMaxActionsPerCycle);
        }

        var rawMails = ExtractRawMails(syncValue, inventory.LocallyNotExcludedIdentities, out var extractionError);
        if (extractionError is not null)
        {
            return Blocked(inventory.ListKnown, [ extractionError ], effectivePolicy.EffectiveMaxActionsPerCycle);
        }

        var ranked = new List<(int SourceIndex, MailClaimPreflightEntry Entry)>();
        var sourceIndex = 0;
        foreach (var identity in inventory.LocallyNotExcludedIdentities)
        {
            if (!rawMails.TryGetValue(identity, out var mail))
            {
                return Blocked(inventory.ListKnown, [ "mail-preflight-extraction-mismatch" ],
                    effectivePolicy.EffectiveMaxActionsPerCycle);
            }

            var expiry = MailExpiryResolver.Resolve(mail, config);
            var estimate = MailExperienceEstimator.Estimate(mail, config);
            var maxGain = TryToDecimal(estimate.EstimatedExperience);
            var guard = ExperienceGuardRules.Evaluate(guardPolicy, currentExperience, requiredExperience, maxGain);
            long? secondsLeft = expiry.Resolved
                ? Math.Max(0L, (long)Math.Round((expiry.ExpiresAtUnixMs!.Value - nowUnixMs) / 1000d,
                    MidpointRounding.AwayFromZero))
                : null;
            var expiringSoon = expiry.Resolved
                && expiry.ExpiresAtUnixMs!.Value - nowUnixMs <= effectivePolicy.EffectiveExpiringSoonHours * 60d * 60d * 1000d;
            var entry = new MailClaimPreflightEntry(
                identity,
                guard.Blocked ? DecisionDefer : DecisionClaimable,
                guard.Blocked ? "mail-experience-guard-deferred" : "mail-preflight-guard-allowed",
                expiry.ExpiresAtUnixMs,
                expiry.Source,
                expiringSoon,
                secondsLeft,
                estimate.EstimatedExperience,
                estimate.Source,
                guard);
            ranked.Add((sourceIndex++, entry));
        }

        var ordered = ranked
            .OrderBy(static item => item.Entry.ExpiresAtUnixMs ?? long.MaxValue)
            .ThenBy(static item => item.SourceIndex)
            .Select(static item => item.Entry)
            .ToArray();
        var proposed = ordered
            .Where(static entry => entry.Decision == DecisionClaimable)
            .Take(effectivePolicy.EffectiveMaxActionsPerCycle)
            .Select(static entry => new MailClaimPlannedRequest(entry.Identity.MsId, entry.Identity.AllId))
            .ToArray();
        return new MailClaimPreflightReport(
            true,
            false,
            false,
            false,
            true,
            proposed.Length > 0 ? PhaseReady : PhaseIdle,
            Array.Empty<string>(),
            ordered,
            proposed,
            effectivePolicy.EffectiveMaxActionsPerCycle);
    }

    private static MailClaimPreflightReport Blocked(bool listKnown, IReadOnlyList<string> reasons, int maxActions) =>
        new(true, false, false, false, listKnown, PhaseBlocked, reasons,
            Array.Empty<MailClaimPreflightEntry>(), Array.Empty<MailClaimPlannedRequest>(), maxActions);

    private static decimal? TryToDecimal(double value)
    {
        if (!double.IsFinite(value) || value < 0 || value > (double)decimal.MaxValue)
        {
            return null;
        }

        try
        {
            return checked((decimal)value);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>Re-walk the already validated canonical mail sources and keep the first leaf object per identity.</summary>
    private static Dictionary<MailActionIdentity, JsonObject> ExtractRawMails(
        JsonNode? syncValue,
        IReadOnlyList<MailActionIdentity> identities,
        out string? error)
    {
        error = null;
        var wanted = identities.ToHashSet();
        var result = new Dictionary<MailActionIdentity, JsonObject>();
        if (!MailInventoryScanner.TryGetMailTot(syncValue, out var tot, out var totError) || tot is null)
        {
            error = totError ?? "mail-list-shape-invalid";
            return result;
        }

        IEnumerable<JsonNode?> nodes;
        if (tot is JsonArray array)
        {
            nodes = array;
        }
        else if (tot is JsonObject obj)
        {
            var collected = new List<JsonNode?>();
            if (obj["list"] is JsonArray list) { collected.AddRange(list); }
            if (obj["mailAll"] is JsonArray mailAll) { collected.AddRange(mailAll); }
            if (obj["map"] is JsonObject map) { collected.AddRange(map.Select(static pair => pair.Value)); }
            nodes = collected;
        }
        else
        {
            error = "mail-list-shape-invalid";
            return result;
        }

        foreach (var node in nodes)
        {
            if (node is not JsonObject mail
                || !MailInventoryScanner.TryIdentity(mail, out var identity, out _)
                || !wanted.Contains(identity)
                || result.ContainsKey(identity))
            {
                continue;
            }

            result.Add(identity, mail);
        }

        // Validate every wanted identity against expected source ordering; missing entries fail closed above.
        if (result.Count != wanted.Count)
        {
            error = "mail-preflight-extraction-mismatch";
        }

        return result;
    }
}
