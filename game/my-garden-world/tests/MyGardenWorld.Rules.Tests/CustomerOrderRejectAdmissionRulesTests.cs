using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderRejectAdmissionRulesTests
{
    private const long Now = 1_800_000_000_000;
    private static readonly CustomerOrderRejectPolicy On = new(true, true);
    private static CustomerOrderRejectEvidence Ready(long npc = 5, long now = Now, CustomerOrderTriState safe = CustomerOrderTriState.Yes, bool pending = false, bool guards = true, bool writable = true, CustomerOrderRejectCooldownSnapshot? cooldowns = null) => new(npc, now, safe, pending, guards, writable, cooldowns ?? CustomerOrderRejectCooldownRules.Empty);
    private static CustomerOrderRejectAdmissionDecision Decide(CustomerOrderRejectPolicy? policy = null, CustomerOrderRejectEvidence? evidence = null) => CustomerOrderRejectAdmissionRules.Evaluate(policy ?? On, evidence ?? Ready());

    [Fact]
    public void Default_off_requires_explicit_enable_and_user_acknowledgement_of_irreversible_reject_before_evidence_is_used()
    {
        Assert.False(new CustomerOrderRejectPolicy().AutoRejectEnabled); Assert.False(new CustomerOrderRejectPolicy().UserExplicitlyConfirmedIrreversibleReject);
        Assert.Equal("customer-order-reject-policy-missing", CustomerOrderRejectAdmissionRules.Evaluate(null, Ready()).Reason);
        var disabled = CustomerOrderRejectAdmissionRules.Evaluate(new CustomerOrderRejectPolicy(), Ready()); Assert.False(disabled.Eligible); Assert.Equal("customer-order-reject-disabled", disabled.Reason);
        Assert.Equal("customer-order-reject-disabled", CustomerOrderRejectAdmissionRules.Evaluate(new CustomerOrderRejectPolicy(false, true), null).Reason);
        Assert.Equal("customer-order-reject-not-explicitly-confirmed", CustomerOrderRejectAdmissionRules.Evaluate(new CustomerOrderRejectPolicy(true, false), Ready()).Reason);
        Assert.Equal("customer-order-reject-evidence-missing", CustomerOrderRejectAdmissionRules.Evaluate(On, null).Reason);
        var ok = Decide(); Assert.True(ok.Eligible); Assert.Equal("customer-order-reject-admission-further-checks-candidate", ok.Reason);
    }

    [Fact]
    public void Explicit_safety_session_pending_ledger_and_cooldown_facts_block_candidate_without_performing_reject()
    {
        foreach (var (npc, now) in new[] { (0L, Now), (-1L, Now), (5L, 0L), (5L, -1L) }) { var d = CustomerOrderRejectAdmissionRules.Evaluate(On, Ready(npc, now)); Assert.False(d.Eligible); Assert.Equal("customer-order-reject-arguments-invalid", d.Reason); }
        Assert.Equal("customer-order-reject-session-or-guard-blocks", Decide(evidence: Ready(guards: false)).Reason);
        Assert.Equal("customer-order-reject-safety-unconfirmed", Decide(evidence: Ready(safe: CustomerOrderTriState.Unknown)).Reason);
        Assert.Equal("customer-order-reject-safety-unconfirmed", Decide(evidence: Ready(safe: CustomerOrderTriState.No)).Reason);
        Assert.Equal("customer-order-reject-safety-unconfirmed", Decide(evidence: Ready(safe: (CustomerOrderTriState)99)).Reason);
        Assert.Equal("customer-order-reject-pending-or-uncertain-blocks", Decide(evidence: Ready(pending: true)).Reason);
        Assert.Equal("customer-order-reject-cooldown-ledger-not-writable", Decide(evidence: Ready(writable: false)).Reason);
        var active = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(CustomerOrderRejectCooldownRules.Empty, 5, Now).Snapshot!;
        var blocked = Decide(evidence: Ready(cooldowns: active)); Assert.False(blocked.Eligible); Assert.Equal("customer-order-reject-cooldown-active", blocked.Reason);
        Assert.True(Decide(evidence: Ready(now: Now + 600_000, cooldowns: active)).Eligible); Assert.True(Decide(evidence: Ready(npc: 6, cooldowns: active)).Eligible);
        var missingCooldown = CustomerOrderRejectAdmissionRules.Evaluate(On, Ready() with { Cooldowns = null }); Assert.False(missingCooldown.Eligible); Assert.Equal("customer-order-reject-cooldown-unavailable", missingCooldown.Reason);
        var invalid = new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(5, 10), new CustomerOrderRejectCooldownEntry(5, 20) });
        var badSnapshot = Decide(evidence: Ready(cooldowns: invalid)); Assert.False(badSnapshot.Eligible); Assert.Equal("customer-order-reject-cooldown-unavailable", badSnapshot.Reason);
    }

    [Fact]
    public void Saturated_late_failure_blocks_only_before_long_max_and_candidate_is_never_a_reservation_or_send()
    {
        var last = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(CustomerOrderRejectCooldownRules.Empty, 5, long.MaxValue).Snapshot!;
        Assert.Equal(long.MaxValue, last.Entries.Single().BlockedUntilUnixMs);
        var blocked = Decide(evidence: Ready(now: long.MaxValue - 1, cooldowns: last)); Assert.False(blocked.Eligible); Assert.Equal("customer-order-reject-cooldown-active", blocked.Reason);
        Assert.True(Decide(evidence: Ready(now: long.MaxValue, cooldowns: last)).Eligible);
        var empty = CustomerOrderRejectCooldownRules.Empty; Assert.Empty(empty.Entries); Assert.Equal(600_000L, CustomerOrderRejectCooldownRules.FailureCooldownMilliseconds);
        var guardFacts = Ready(pending: true, guards: false, safe: CustomerOrderTriState.No, writable: false);
        Assert.Equal("customer-order-reject-session-or-guard-blocks", Decide(evidence: guardFacts).Reason);
        Assert.False(new CustomerOrderRejectPolicy().AutoRejectEnabled); Assert.True(On.AutoRejectEnabled); Assert.True(On.UserExplicitlyConfirmedIrreversibleReject);
    }
}