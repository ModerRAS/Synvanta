using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailClaimPreflightTests
{
    private const long NowMs = 1_700_000_000_000L;

    private static JsonObject Mail(long msId, long tmpId, double experience, double? eTimeSeconds = null,
        double? cTimeSeconds = null, long allId = 0)
    {
        var mail = new JsonObject
        {
            ["msId"] = msId,
            ["tmpId"] = tmpId,
            ["tmpKey"] = "$normal",
            ["items"] = new JsonArray(new JsonArray(JsonValue.Create(2), JsonValue.Create(experience))),
        };
        if (eTimeSeconds is not null) { mail["eTime"] = eTimeSeconds.Value; }
        if (cTimeSeconds is not null) { mail["cTime"] = cTimeSeconds.Value; }
        if (allId != 0) { mail["allId"] = allId; }
        return mail;
    }

    private static JsonObject Sync() => new()
    {
        ["mailTot"] = new JsonArray(
            Mail(1, 10, 20, cTimeSeconds: 1_700_000_000),
            Mail(2, 10, 100, eTimeSeconds: 1_700_007_200),
            Mail(3, 10, 20, eTimeSeconds: 1_700_003_600),
            Mail(4, 10, 20),
            Mail(999, 10, 20, eTimeSeconds: 1_700_036_000, allId: 55)),
    };

    private static MailTemplateConfig Config() => MailTemplateConfigReader.Create(
        [new JsonObject { ["id"] = 10, ["key"] = "$normal", ["hours"] = 24 }]);

    [Fact]
    public void Default_disabled_preflight_never_exposes_requests_even_with_valid_inputs()
    {
        var policy = new MailClaimPreflightPolicy(false);
        Assert.Equal(8, policy.EffectiveMaxActionsPerCycle);
        var disabled = MailClaimPreflightPlanner.Plan(Sync(), Config(), null,
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.True(disabled.PreflightOnly);
        Assert.False(disabled.WritesSupported);
        Assert.False(disabled.DurableIntentSupported);
        Assert.False(disabled.ClaimPermitSupported);
        Assert.Equal(MailClaimPreflightPlanner.PhaseBlocked, disabled.Phase);
        Assert.Equal(["mail-claim-disabled"], disabled.Reasons);
        Assert.Empty(disabled.Entries);
        Assert.Empty(disabled.ProposedRequests);

        Assert.Equal(8, new MailClaimPreflightPolicy(true, 0, double.NaN).EffectiveMaxActionsPerCycle);
        Assert.Equal(3, new MailClaimPreflightPolicy(true, 3).EffectiveMaxActionsPerCycle);
        Assert.Equal(24d, new MailClaimPreflightPolicy(true, 0, double.NaN).EffectiveExpiringSoonHours);
        Assert.Equal(0d, new MailClaimPreflightPolicy(true, 3, 0).EffectiveExpiringSoonHours);

        var missingConfig = MailClaimPreflightPlanner.Plan(Sync(), null, new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal("mail-template-config-unavailable", Assert.Single(missingConfig.Reasons));

        var invalidClock = MailClaimPreflightPlanner.Plan(Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, 0);
        Assert.Equal("mail-clock-invalid", Assert.Single(invalidClock.Reasons));

        var unknownList = MailClaimPreflightPlanner.Plan(new JsonObject(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, 900m, 1000m, NowMs);
        Assert.Equal(MailClaimPreflightPlanner.PhaseBlocked, unknownList.Phase);
        Assert.False(unknownList.ListKnown);
        Assert.NotEmpty(unknownList.Reasons);
        Assert.Empty(unknownList.ProposedRequests);
    }

    [Fact]
    public void Expiry_sort_defers_guard_blocked_mail_and_clips_proposed_requests_without_expiry_override()
    {
        var report = MailClaimPreflightPlanner.Plan(Sync(), Config(),
            new MailClaimPreflightPolicy(true, MaxActionsPerCycle: 2, ExpiringSoonHours: 4),
            new ExperienceGuardPolicy(ExperienceGuardMode.Protect, 0.5m), 900m, 1000m, NowMs);

        Assert.True(report.ListKnown);
        Assert.Equal(MailClaimPreflightPlanner.PhaseReady, report.Phase);
        Assert.Empty(report.Reasons);
        Assert.Equal(2, report.EffectiveMaxActionsPerCycle);
        Assert.Equal(["3:0", "2:0", "0:55", "1:0", "4:0"], report.Entries.Select(static entry => entry.Identity.Key));

        var expiringAllowed = report.Entries[0];
        Assert.Equal(MailClaimPreflightPlanner.DecisionClaimable, expiringAllowed.Decision);
        Assert.Equal("mail-preflight-guard-allowed", expiringAllowed.Reason);
        Assert.True(expiringAllowed.ExpiringSoon);
        Assert.Equal(3600L, expiringAllowed.SecondsLeft);
        Assert.Equal(20d, expiringAllowed.EstimatedExperience);
        Assert.Equal(MailExperienceEstimator.MailItemsSource, expiringAllowed.ExperienceSource);
        Assert.Equal(MailExpiryResolver.ServerTimeSource, expiringAllowed.ExpirySource);
        Assert.Equal(ExperienceGuardVerdict.Allowed, expiringAllowed.Guard.Verdict);

        var expiringDeferred = report.Entries[1];
        Assert.Equal(MailClaimPreflightPlanner.DecisionDefer, expiringDeferred.Decision);
        Assert.Equal("mail-experience-guard-deferred", expiringDeferred.Reason);
        Assert.True(expiringDeferred.ExpiringSoon);
        Assert.Equal(ExperienceGuardVerdict.Blocked, expiringDeferred.Guard.Verdict);
        Assert.Equal(ExperienceGuardRules.ReasonThresholdReached, expiringDeferred.Guard.Reason);

        var late = report.Entries[3];
        Assert.False(late.ExpiringSoon);
        Assert.Equal(86_400L, late.SecondsLeft);
        Assert.Equal(MailExpiryResolver.TemplateHoursSource, late.ExpirySource);

        var unknown = report.Entries[4];
        Assert.Equal(MailExpiryResolver.UnknownSource, unknown.ExpirySource);
        Assert.Null(unknown.ExpiresAtUnixMs);
        Assert.False(unknown.ExpiringSoon);
        Assert.Null(unknown.SecondsLeft);

        Assert.Equal([(3L, 0L), (0L, 55L)],
            report.ProposedRequests.Select(static request => (request.MsId, request.AllId)));
    }

    [Fact]
    public void Missing_experience_snapshot_defers_even_expiring_mail_and_empty_eligible_is_idle()
    {
        var report = MailClaimPreflightPlanner.Plan(Sync(), Config(), new MailClaimPreflightPolicy(true),
            ExperienceGuardPolicy.Default, null, null, NowMs);
        Assert.Equal(MailClaimPreflightPlanner.PhaseIdle, report.Phase);
        Assert.True(report.ListKnown);
        Assert.Empty(report.ProposedRequests);
        Assert.All(report.Entries, static entry =>
        {
            Assert.Equal(MailClaimPreflightPlanner.DecisionDefer, entry.Decision);
            Assert.True(entry.Guard.Blocked);
            Assert.Equal(ExperienceGuardRules.ReasonAccountUnknown, entry.Guard.Reason);
        });
        Assert.Contains(report.Entries, static entry => entry.ExpiringSoon);
        Assert.False(report.ClaimPermitSupported);
        Assert.False(report.WritesSupported);
    }
}
