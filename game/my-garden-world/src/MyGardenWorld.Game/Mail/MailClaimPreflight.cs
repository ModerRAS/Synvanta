using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Game.Mail;

/// <summary>
/// Read-only preflight that drops proposed requests already recorded in the local mail attempt ledger.
/// It never writes a reservation, sends a request or confirms a reward; a caller must explicitly reserve
/// through MailAttemptCoordinator before any future dispatch decision. An invalid attempt file fails
/// closed: every proposed request is dropped and the store error is reported.
/// </summary>
public static class MailClaimPreflight
{
    public sealed record PreflightResult(MailClaimPreflightReport Report, string? StoreError);

    public static PreflightResult Evaluate(IReadOnlyMailAttemptStore store, JsonNode? syncValue,
        MailTemplateConfig? config, MailClaimPreflightPolicy? policy, ExperienceGuardPolicy? guardPolicy,
        decimal? currentExperience, decimal? requiredExperience, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(store);
        var report = MailClaimPreflightPlanner.Plan(syncValue, config, policy, guardPolicy,
            currentExperience, requiredExperience, nowUnixMs);
        return FinishFromRead(report, store.Read());
    }

    /// <summary>
    /// Same read-only filtering as <see cref="Evaluate"/>, but the attempt file is read under the store's
    /// cooperative exclusive lease so a concurrent coordinator cannot interleave a write with the read.
    /// A busy lease fails closed exactly like an invalid file: every proposed request is dropped and the
    /// lock error is reported.
    /// </summary>
    public static PreflightResult EvaluateUnderLease(IMailAttemptStore store, JsonNode? syncValue,
        MailTemplateConfig? config, MailClaimPreflightPolicy? policy, ExperienceGuardPolicy? guardPolicy,
        decimal? currentExperience, decimal? requiredExperience, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(store);
        var report = MailClaimPreflightPlanner.Plan(syncValue, config, policy, guardPolicy,
            currentExperience, requiredExperience, nowUnixMs);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null)
            return new(WithProposed(report, Array.Empty<MailClaimPlannedRequest>()), leaseError ?? "mail-attempt-file-lock-unavailable");
        return FinishFromRead(report, store.Read());
    }

    private static PreflightResult FinishFromRead(MailClaimPreflightReport report, MailAttemptFileRead read)
    {
        if (read.Status == MailAttemptFileStatus.Invalid)
            return new(WithProposed(report, Array.Empty<MailClaimPlannedRequest>()), read.Error);
        var ledger = read.Ledger ?? MailAttemptLedger.Empty;
        var kept = report.ProposedRequests
            .Where(request => MailAttemptRules.Lookup(ledger, request.MsId, request.AllId) == MailAttemptState.NotAttempted)
            .ToArray();
        return new(WithProposed(report, kept), null);
    }

    private static MailClaimPreflightReport WithProposed(MailClaimPreflightReport report, MailClaimPlannedRequest[] proposed) =>
        report with
        {
            ProposedRequests = proposed,
            Phase = proposed.Length > 0 ? report.Phase
                : report.Phase == MailClaimPreflightPlanner.PhaseReady ? MailClaimPreflightPlanner.PhaseIdle : report.Phase,
        };
}